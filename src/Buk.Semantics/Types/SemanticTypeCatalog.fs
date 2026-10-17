// What this file is:
// SemanticTypeCatalog owns structural type interning for one semantic compilation.
// What it does:
// Reuses imported callable, foreign-pointer, tuple, constructor, application and
// array identities, and owns semantic parameter/template lookup for later requests.
// Why and how:
// Shape keys describe types without source syntax or projected wire identities.
// SemanticContext alone allocates IDs; every request returns its updated context.
// Generated definitions remain separate from imported lookup facts so publication
// keeps the existing discovery order and does not emit an imported type twice.
// Prepared whole-closure imports freeze the initial structural maps and ordered imported
// lists once; fresh consumer wrappers copy their backing only on a declaration/body write.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

// Template identity is semantic; source ranges and headers stay in the binder.
type TypeApplicationTemplate =
    | DeclaredTemplate of TypeId
    | BuiltinTemplate of BuiltinTypeTemplate
    | ParameterTemplate of SemanticGenericParameter
    | AssociatedTemplate of TypeId

and BuiltinTypeTemplate =
    | BuiltinBox
    | BuiltinView
    | BuiltinMutView
    | BuiltinSpan
    | BuiltinMutableSpan
    | BuiltinList
    | BuiltinSmallList
    | BuiltinSmallListIterator
    | BuiltinOwnedArray
    | BuiltinShared
    | BuiltinWeak
    | BuiltinAtomic
    | BuiltinPtr
    | BuiltinMutPtr
    | BuiltinNullablePtr
    | BuiltinNullableMutPtr
    | BuiltinOut
    | BuiltinOutPtr
    | BuiltinUninit

[<RequireQualifiedAccess>]
module SemanticTypeCatalog =
    /// Expected unavailable identity owners; budgets, cycles and other invariants still throw.
    type OwnerRefusal =
        | MissingTypeOwner of TypeId
        | UnsupportedTypeOwner of TypeId
        | MissingInterfaceOwner of InterfaceId

    exception private OwnerRefused of OwnerRefusal

    let templateId (builtins: BuiltinTypes) =
        function
        | DeclaredTemplate template -> template
        | ParameterTemplate parameter -> parameter.TypeId
        | AssociatedTemplate slot -> slot
        | BuiltinTemplate BuiltinBox -> builtins.Box
        | BuiltinTemplate BuiltinView -> builtins.View
        | BuiltinTemplate BuiltinMutView -> builtins.MutView
        | BuiltinTemplate BuiltinSpan -> builtins.Span
        | BuiltinTemplate BuiltinMutableSpan -> builtins.MutableSpan
        | BuiltinTemplate BuiltinList -> builtins.List
        | BuiltinTemplate BuiltinSmallList -> builtins.SmallList
        | BuiltinTemplate BuiltinSmallListIterator -> builtins.SmallListIterator
        | BuiltinTemplate BuiltinOwnedArray -> builtins.OwnedArray
        | BuiltinTemplate BuiltinShared -> builtins.Shared
        | BuiltinTemplate BuiltinWeak -> builtins.Weak
        | BuiltinTemplate BuiltinAtomic -> builtins.Atomic
        | BuiltinTemplate BuiltinPtr -> builtins.Ptr
        | BuiltinTemplate BuiltinMutPtr -> builtins.MutPtr
        | BuiltinTemplate BuiltinNullablePtr -> builtins.NullablePtr
        | BuiltinTemplate BuiltinNullableMutPtr -> builtins.NullableMutPtr
        | BuiltinTemplate BuiltinOut -> builtins.Out
        | BuiltinTemplate BuiltinOutPtr -> builtins.OutPtr
        | BuiltinTemplate BuiltinUninit -> builtins.Uninit

    let tryBuiltinTemplate (builtins: BuiltinTypes) typeId =
        if typeId = builtins.Box then
            Some(BuiltinTemplate BuiltinBox)
        elif typeId = builtins.View then
            Some(BuiltinTemplate BuiltinView)
        elif typeId = builtins.MutView then
            Some(BuiltinTemplate BuiltinMutView)
        elif typeId = builtins.Span then
            Some(BuiltinTemplate BuiltinSpan)
        elif typeId = builtins.MutableSpan then
            Some(BuiltinTemplate BuiltinMutableSpan)
        elif typeId = builtins.List then
            Some(BuiltinTemplate BuiltinList)
        elif typeId = builtins.SmallList then
            Some(BuiltinTemplate BuiltinSmallList)
        elif typeId = builtins.SmallListIterator then
            Some(BuiltinTemplate BuiltinSmallListIterator)
        elif typeId = builtins.OwnedArray then
            Some(BuiltinTemplate BuiltinOwnedArray)
        elif typeId = builtins.Shared then
            Some(BuiltinTemplate BuiltinShared)
        elif typeId = builtins.Weak then
            Some(BuiltinTemplate BuiltinWeak)
        elif typeId = builtins.Atomic then
            Some(BuiltinTemplate BuiltinAtomic)
        elif typeId = builtins.Ptr then
            Some(BuiltinTemplate BuiltinPtr)
        elif typeId = builtins.MutPtr then
            Some(BuiltinTemplate BuiltinMutPtr)
        elif typeId = builtins.NullablePtr then
            Some(BuiltinTemplate BuiltinNullablePtr)
        elif typeId = builtins.NullableMutPtr then
            Some(BuiltinTemplate BuiltinNullableMutPtr)
        elif typeId = builtins.Out then
            Some(BuiltinTemplate BuiltinOut)
        elif typeId = builtins.OutPtr then
            Some(BuiltinTemplate BuiltinOutPtr)
        elif typeId = builtins.Uninit then
            Some(BuiltinTemplate BuiltinUninit)
        else
            None

    type Application =
        { TypeId: TypeId
          TemplateTypeId: TypeId
          Arguments: TypeId list }

    type Catalog =
        private
            { Layers: LayerScope
              AssociatedConstantSignatures: LayerMap<InterfaceId * string, int * TypeId>
              ConstantArgumentsById: LayerMap<TypeId, SemanticConstantArgument>
              ConstantArgumentsByTerm: LayerMap<ScalarConstantTerm, SemanticConstantArgument>
              ForeignByShape: LayerMap<CCallingConvention * TypeId list * TypeId, SemanticTypeDefinition>
              DefinitionsById: LayerMap<TypeId, SemanticTypeDefinition>
              BorrowTypes: LayerMap<TypeId, BorrowTypeView<TypeId>>
              ArraysById: LayerMap<TypeId, SemanticFixedArray>
              CallablesByShape: LayerMap<CallableContract, TypeId>
              CallablesById: LayerMap<TypeId, CallableContract>
              TuplesByShape: LayerMap<TypeId list, TypeId>
              TuplesById: LayerMap<TypeId, TypeId list>
              FailureSetsByShape: LayerMap<TypeId list, TypeId>
              FailureSetsById: LayerMap<TypeId, TypeId list>
              StableTypeKeys: LayerMap<TypeId, StableKey>
              StableInterfaceKeys: LayerMap<InterfaceId, StableKey>
              ArraysByShape: LayerMap<TypeId * ConstantExtent, SemanticFixedArray>
              ConstructorsById: LayerMap<TypeId, SemanticTypeConstructor>
              ConstructorsByShape: LayerMap<TypeId * TypeId option list, SemanticTypeConstructor>
              ApplicationsById: LayerMap<TypeId, Application>
              ApplicationsByShape: LayerMap<TypeId * TypeId list, TypeId>
              RepresentedApplications: LayerMap<TypeId, SemanticTypeApplication>
              GeneratedApplications: LayerList<Application>
              ParametersById: LayerMap<TypeId, SemanticGenericParameter>
              DeclaredTemplates: LayerSet<TypeId>
              TemplateParameters: LayerMap<TypeId, TypeId list>
              PendingCallables: LayerSet<TypeId>
              Foreign: LayerList<SemanticTypeDefinition>
              Callables: LayerList<SemanticTypeDefinition>
              Tuples: LayerList<SemanticTypeDefinition>
              FailureSets: LayerList<SemanticTypeDefinition>
              Arrays: LayerList<SemanticFixedArray>
              Constructors: LayerList<SemanticTypeConstructor> }

    /// A catalog whose writes the binder's frames journal (`LayerScope`).
    let createIn
        (scope: LayerScope)
        (definitions: SemanticTypeDefinition list)
        (arrays: SemanticFixedArray list)
        (constructors: SemanticTypeConstructor list)
        =
        { Layers = scope
          AssociatedConstantSignatures = LayerMap(scope)
          ConstantArgumentsById = LayerMap(scope)
          ConstantArgumentsByTerm = LayerMap(scope)
          DefinitionsById =
            LayerMap<_, _>(scope, definitions |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
          BorrowTypes =
            LayerMap<_, _>(
                scope,
                definitions
                |> List.map (fun value -> value.TypeId, SemanticBorrowTypes.describe value)
                |> Map.ofList
            )
          ArraysById = LayerMap<_, _>(scope, arrays |> Seq.map (fun value -> KeyValuePair(value.TypeId, value)))
          ForeignByShape =
            LayerMap<_, _>(
                scope,
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | CFunctionPointerType(convention, parameters, result) ->
                        Some(KeyValuePair((convention, parameters, result), definition))
                    | _ -> None)
            )
          CallablesById =
            LayerMap<_, _>(
                scope,
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> Some(KeyValuePair(definition.TypeId, contract))
                    | _ -> None)
            )
          TuplesById =
            LayerMap<_, _>(
                scope,
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | TupleType elements -> Some(KeyValuePair(definition.TypeId, elements))
                    | _ -> None)
            )
          CallablesByShape =
            LayerMap<_, _>(
                scope,
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> Some(KeyValuePair(contract, definition.TypeId))
                    | _ -> None)
            )
          TuplesByShape =
            LayerMap<_, _>(
                scope,
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | TupleType elements -> Some(KeyValuePair(elements, definition.TypeId))
                    | _ -> None)
            )
          ArraysByShape =
            LayerMap<_, _>(
                scope,
                arrays
                |> Seq.map (fun array -> KeyValuePair((array.ElementTypeId, array.Length), array))
            )
          FailureSetsById =
            LayerMap<_, _>(
                scope,
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | FailureSetType members -> Some(KeyValuePair(definition.TypeId, members))
                    | _ -> None)
            )
          FailureSetsByShape =
            LayerMap<_, _>(
                scope,
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | FailureSetType members -> Some(KeyValuePair(members, definition.TypeId))
                    | _ -> None)
            )
          StableTypeKeys = LayerMap(scope)
          StableInterfaceKeys = LayerMap(scope)
          ConstructorsById =
            LayerMap<_, _>(scope, constructors |> Seq.map (fun value -> KeyValuePair(value.TypeId, value)))
          ConstructorsByShape =
            LayerMap<_, _>(
                scope,
                constructors
                |> Seq.map (fun value -> KeyValuePair((value.TemplateTypeId, value.Arguments), value))
            )
          ApplicationsById = LayerMap(scope)
          ApplicationsByShape = LayerMap(scope)
          RepresentedApplications = LayerMap(scope)
          // A queue each body drains: its writes are the body's own (see ILayerStore).
          GeneratedApplications = LayerList(scope).Owned()
          ParametersById = LayerMap(scope)
          DeclaredTemplates = LayerSet(scope)
          TemplateParameters = LayerMap(scope)
          PendingCallables = LayerSet(scope)
          Foreign = LayerList(scope)
          Callables = LayerList(scope)
          Tuples = LayerList(scope)
          FailureSets = LayerList(scope)
          Arrays = LayerList(scope, arrays)
          Constructors = LayerList(scope, constructors) }

    /// A catalog outside any package binding's frames.
    let create definitions arrays constructors =
        createIn (LayerScope()) definitions arrays constructors

    /// The closed imported type stores, without a consumer scope, cursor, diagnostics or
    /// completion state. The closure captures only frozen dictionaries and lists; every
    /// consumer registers fresh store wrappers in the same order as createIn.
    type ImportLayer = private ImportLayer of (LayerScope -> Catalog)

    let prepareImports definitions arrays constructors =
        let catalog = create definitions arrays constructors
        let definitions = catalog.DefinitionsById.Share()
        let borrows = catalog.BorrowTypes.Share()
        let arraysById = catalog.ArraysById.Share()
        let foreign = catalog.ForeignByShape.Share()
        let callablesById = catalog.CallablesById.Share()
        let tuplesById = catalog.TuplesById.Share()
        let callablesByShape = catalog.CallablesByShape.Share()
        let tuplesByShape = catalog.TuplesByShape.Share()
        let arraysByShape = catalog.ArraysByShape.Share()
        let failureSetsById = catalog.FailureSetsById.Share()
        let failureSetsByShape = catalog.FailureSetsByShape.Share()
        let constructorsById = catalog.ConstructorsById.Share()
        let constructorsByShape = catalog.ConstructorsByShape.Share()
        let arrays = catalog.Arrays.Share()
        let constructors = catalog.Constructors.Share()

        ImportLayer(fun scope ->
            { Layers = scope
              AssociatedConstantSignatures = LayerMap(scope)
              ConstantArgumentsById = LayerMap(scope)
              ConstantArgumentsByTerm = LayerMap(scope)
              DefinitionsById = LayerMap(scope, definitions)
              BorrowTypes = LayerMap(scope, borrows)
              ArraysById = LayerMap(scope, arraysById)
              ForeignByShape = LayerMap(scope, foreign)
              CallablesById = LayerMap(scope, callablesById)
              TuplesById = LayerMap(scope, tuplesById)
              CallablesByShape = LayerMap(scope, callablesByShape)
              TuplesByShape = LayerMap(scope, tuplesByShape)
              ArraysByShape = LayerMap(scope, arraysByShape)
              FailureSetsById = LayerMap(scope, failureSetsById)
              FailureSetsByShape = LayerMap(scope, failureSetsByShape)
              StableTypeKeys = LayerMap(scope)
              StableInterfaceKeys = LayerMap(scope)
              ConstructorsById = LayerMap(scope, constructorsById)
              ConstructorsByShape = LayerMap(scope, constructorsByShape)
              ApplicationsById = LayerMap(scope)
              ApplicationsByShape = LayerMap(scope)
              RepresentedApplications = LayerMap(scope)
              GeneratedApplications = LayerList(scope).Owned()
              ParametersById = LayerMap(scope)
              DeclaredTemplates = LayerSet(scope)
              TemplateParameters = LayerMap(scope)
              PendingCallables = LayerSet(scope)
              Foreign = LayerList(scope)
              Callables = LayerList(scope)
              Tuples = LayerList(scope)
              FailureSets = LayerList(scope)
              Arrays = LayerList(scope, arrays)
              Constructors = LayerList(scope, constructors) })

    let createFromImports scope (ImportLayer create) = create scope

    /// The worker-private catalog over the canonical catalog's forked stores (T5.2): every
    /// store is its `LayerScope.Fork` counterpart in `scope`, so interning in the private
    /// catalog logs the same writes at the same locators without touching the canonical one.
    let fork (scope: LayerScope) (catalog: Catalog) : Catalog =
        { Layers = scope
          AssociatedConstantSignatures = scope.Forked catalog.AssociatedConstantSignatures
          ConstantArgumentsById = scope.Forked catalog.ConstantArgumentsById
          ConstantArgumentsByTerm = scope.Forked catalog.ConstantArgumentsByTerm
          ForeignByShape = scope.Forked catalog.ForeignByShape
          DefinitionsById = scope.Forked catalog.DefinitionsById
          BorrowTypes = scope.Forked catalog.BorrowTypes
          ArraysById = scope.Forked catalog.ArraysById
          CallablesByShape = scope.Forked catalog.CallablesByShape
          CallablesById = scope.Forked catalog.CallablesById
          TuplesByShape = scope.Forked catalog.TuplesByShape
          TuplesById = scope.Forked catalog.TuplesById
          FailureSetsByShape = scope.Forked catalog.FailureSetsByShape
          FailureSetsById = scope.Forked catalog.FailureSetsById
          StableTypeKeys = scope.Forked catalog.StableTypeKeys
          StableInterfaceKeys = scope.Forked catalog.StableInterfaceKeys
          ArraysByShape = scope.Forked catalog.ArraysByShape
          ConstructorsById = scope.Forked catalog.ConstructorsById
          ConstructorsByShape = scope.Forked catalog.ConstructorsByShape
          ApplicationsById = scope.Forked catalog.ApplicationsById
          ApplicationsByShape = scope.Forked catalog.ApplicationsByShape
          RepresentedApplications = scope.Forked catalog.RepresentedApplications
          GeneratedApplications = scope.Forked catalog.GeneratedApplications
          ParametersById = scope.Forked catalog.ParametersById
          DeclaredTemplates = scope.Forked catalog.DeclaredTemplates
          TemplateParameters = scope.Forked catalog.TemplateParameters
          PendingCallables = scope.Forked catalog.PendingCallables
          Foreign = scope.Forked catalog.Foreign
          Callables = scope.Forked catalog.Callables
          Tuples = scope.Forked catalog.Tuples
          FailureSets = scope.Forked catalog.FailureSets
          Arrays = scope.Forked catalog.Arrays
          Constructors = scope.Forked catalog.Constructors }

    /// A private copy-on-write fork of `catalog` for speculative read-mostly work
    /// (PERF-PARALLEL-001 T5.3): every map and list wrapper shares the original's frozen
    /// backing until its first write, the two sets are copied, and all fork writes journal
    /// in the fork's own scope (the original is never written). The returned predicate
    /// reports whether the fork has written anything at all, a stable-key Offer included:
    /// a caller that accepts only hit-only speculation discards a written fork whole. The
    /// fork's scope records no body frame, exactly like a catalog from `create`.
    let forkSpeculative (catalog: Catalog) : Catalog * (unit -> bool) =
        let scope = LayerScope()
        scope.Push()

        let map (value: LayerMap<'K, 'V>) = LayerMap(scope, value.Share())
        let list (value: LayerList<'T>) = LayerList(scope, value.Share())
        let set (value: LayerSet<'T>) = LayerSet(scope, HashSet<'T>(value))

        { Layers = scope
          AssociatedConstantSignatures = map catalog.AssociatedConstantSignatures
          ConstantArgumentsById = map catalog.ConstantArgumentsById
          ConstantArgumentsByTerm = map catalog.ConstantArgumentsByTerm
          ForeignByShape = map catalog.ForeignByShape
          DefinitionsById = map catalog.DefinitionsById
          BorrowTypes = map catalog.BorrowTypes
          ArraysById = map catalog.ArraysById
          CallablesByShape = map catalog.CallablesByShape
          CallablesById = map catalog.CallablesById
          TuplesByShape = map catalog.TuplesByShape
          TuplesById = map catalog.TuplesById
          FailureSetsByShape = map catalog.FailureSetsByShape
          FailureSetsById = map catalog.FailureSetsById
          StableTypeKeys = map catalog.StableTypeKeys
          StableInterfaceKeys = map catalog.StableInterfaceKeys
          ArraysByShape = map catalog.ArraysByShape
          ConstructorsById = map catalog.ConstructorsById
          ConstructorsByShape = map catalog.ConstructorsByShape
          ApplicationsById = map catalog.ApplicationsById
          ApplicationsByShape = map catalog.ApplicationsByShape
          RepresentedApplications = map catalog.RepresentedApplications
          GeneratedApplications = (list catalog.GeneratedApplications).Owned()
          ParametersById = map catalog.ParametersById
          DeclaredTemplates = set catalog.DeclaredTemplates
          TemplateParameters = map catalog.TemplateParameters
          PendingCallables = set catalog.PendingCallables
          Foreign = list catalog.Foreign
          Callables = list catalog.Callables
          Tuples = list catalog.Tuples
          FailureSets = list catalog.FailureSets
          Arrays = list catalog.Arrays
          Constructors = list catalog.Constructors },
        fun () -> scope.JournalCount > 0

    /// Opens a write watch on `catalog`: its writes journal until `endWatch`, and the
    /// returned predicate reports (and forgets) whether any write landed since the last
    /// call. A speculative consumer uses it to learn that a serial step changed the
    /// catalog its outstanding speculations were forked from.
    let watchWrites (catalog: Catalog) : unit -> bool =
        catalog.Layers.Push()
        let mutable seen = 0

        fun () ->
            let count = catalog.Layers.JournalCount
            let changed = count <> seen
            seen <- count
            changed

    /// Closes the frame `watchWrites` opened, keeping every watched write.
    let endWatch (catalog: Catalog) = catalog.Layers.Commit()

    // These live read-only sequences preserve demand discovery. A body may intern
    // more types after its declaration input is prepared; freezing here loses them.
    let foreignDefinitions catalog = catalog.Foreign |> Seq.map id
    let callableDefinitions catalog = catalog.Callables |> Seq.map id
    let tupleDefinitions catalog = catalog.Tuples |> Seq.map id
    let failureSetDefinitions catalog = catalog.FailureSets |> Seq.map id

    let aggregateDefinitions catalog =
        Seq.append (tupleDefinitions catalog) (failureSetDefinitions catalog)

    let registerStableTypeKey catalog typeId key = catalog.StableTypeKeys[typeId] <- key

    let registerStableInterfaceKey catalog interfaceId key =
        catalog.StableInterfaceKeys[interfaceId] <- key

    let stableInterfaceKey catalog interfaceId =
        catalog.StableInterfaceKeys[interfaceId]

    let stableTypeKeys catalog =
        catalog.StableTypeKeys
        |> Seq.map (fun pair -> pair.Key, pair.Value)
        |> Map.ofSeq

    // Every structural shape a body interns or reuses is one touch of its body frame (R67):
    // a hit reads the shape past the declaration layer, a miss creates it. Every read API
    // below records its hit here too, at the read site, so a body's touch sequence holds every
    // overlay shape it reaches in first-touch order, however it reaches it (R83).
    let private readShape catalog typeId =
        catalog.Layers.Read(IdentityClaim.ofType typeId)
        typeId

    let private readHit catalog typeId value =
        readShape catalog typeId |> ignore
        Some value

    let tryFailureSet catalog typeId =
        match catalog.FailureSetsById.TryGetValue typeId with
        | true, members -> readHit catalog typeId members
        | _ -> None

    let registerFailureSetIdentity catalog typeId members =
        catalog.FailureSetsById[typeId] <- members
        catalog.FailureSetsByShape[members] <- typeId

    let fixedArrays catalog = catalog.Arrays |> Seq.map id

    let knownCallables catalog =
        catalog.CallablesByShape.Values
        |> Seq.choose (fun identity ->
            match catalog.DefinitionsById.TryGetValue identity with
            | true, definition -> Some definition
            | _ -> None)

    let knownTuples catalog =
        catalog.TuplesByShape.Values
        |> Seq.choose (fun identity ->
            match catalog.DefinitionsById.TryGetValue identity with
            | true, definition -> Some definition
            | _ -> None)

    let tryCallable catalog typeId =
        match catalog.CallablesById.TryGetValue typeId with
        | true, contract -> readHit catalog typeId contract
        | _ ->
            match catalog.DefinitionsById.TryGetValue typeId with
            | true, { Kind = CallableType contract } -> readHit catalog typeId contract
            | _ -> None

    let tryTuple catalog typeId =
        match catalog.TuplesById.TryGetValue typeId with
        | true, elements -> readHit catalog typeId elements
        | _ ->
            match catalog.DefinitionsById.TryGetValue typeId with
            | true, { Kind = TupleType elements } -> readHit catalog typeId elements
            | _ -> None

    let tryFixedArray catalog typeId =
        match catalog.ArraysById.TryGetValue typeId with
        | true, array -> readHit catalog typeId array
        | _ -> None

    let constructors catalog = catalog.Constructors |> Seq.map id

    let registerParameter catalog (parameter: SemanticGenericParameter) =
        catalog.ParametersById[parameter.TypeId] <- parameter

    let parameters catalog =
        catalog.ParametersById.Values |> Seq.map id

    let tryParameter catalog typeId =
        match catalog.ParametersById.TryGetValue typeId with
        | true, parameter -> Some parameter
        | _ -> None

    let registerDeclaredTemplate catalog typeId =
        catalog.DeclaredTemplates.Add typeId |> ignore

    // A declared template's parameters, in order: the virtual-substitution adapter binds
    // them to an unmaterialized application's arguments (CALLABLE-IDENTITY-EL1-001).
    let registerTemplateParameters catalog typeId (parameters: TypeId list) =
        catalog.TemplateParameters[typeId] <- parameters

    let tryTemplate catalog builtins typeId =
        if catalog.DeclaredTemplates.Contains typeId then
            Some(DeclaredTemplate typeId)
        else
            match tryParameter catalog typeId with
            | Some({ Kind = ConstructorKind _ } as parameter) -> Some(ParameterTemplate parameter)
            | _ -> tryBuiltinTemplate builtins typeId

    let tryApplication catalog template arguments =
        match catalog.ApplicationsByShape.TryGetValue((template, arguments)) with
        | true, typeId -> readHit catalog typeId typeId
        | _ -> None

    // Consume each pending representation once without removing its identity.
    let takeGeneratedApplications catalog =
        let applications = catalog.GeneratedApplications |> Seq.toList
        catalog.GeneratedApplications.Clear()
        applications

    let tryApplicationById catalog typeId =
        match catalog.ApplicationsById.TryGetValue typeId with
        | true, application -> readHit catalog typeId application
        | _ -> None

    let registerRepresentation catalog (application: SemanticTypeApplication) =
        catalog.RepresentedApplications[application.TypeId] <- application

    let tryRepresentation catalog typeId =
        match catalog.RepresentedApplications.TryGetValue typeId with
        | true, application -> readHit catalog typeId application
        | _ -> None

    /// The binder's frames over this catalog's stores.
    let layers catalog = catalog.Layers

    // Layer adapters publish their existing authenticated type views. A missing
    // nominal/application view remains unknown until its owner completes it;
    // it must not be mistaken for a field-less scalar during callable interning.
    let registerBorrowType catalog typeId view = catalog.BorrowTypes[typeId] <- view

    // The one virtual-substitution classifier behind callable identity: registered views
    // (a builtin application reads its builtin view), an application without a view
    // through its declared template's view and parameters, and a type with none of these
    // that is no builtin is not known yet (a generic parameter, or a nominal still being
    // completed), never a field-less scalar.
    let private callableClassifier catalog (builtins: BuiltinTypes) borrowType fixedArray application =
        SemanticBorrowTypes.virtualCatalog
            builtins
            catalog.ParametersById.ContainsKey
            borrowType
            (fun typeId ->
                fixedArray typeId
                |> Option.map (fun (array: SemanticFixedArray) ->
                    array.ElementTypeId, ConstantExtent.isZero array.Length))
            (fun typeId ->
                application typeId
                |> Option.map (fun (application: Application) -> application.TemplateTypeId, application.Arguments))
            (fun typeId ->
                match catalog.TemplateParameters.TryGetValue typeId with
                | true, parameters -> borrowType typeId |> Option.map (fun view -> parameters, view)
                | _ -> None)
        |> BorrowClassifier.createVirtual

    let private callableClassifierOf catalog builtins =
        let borrowType typeId =
            match catalog.BorrowTypes.TryGetValue typeId with
            | true, view -> Some view
            | _ -> None

        callableClassifier catalog builtins borrowType (tryFixedArray catalog) (tryApplicationById catalog)

    let completedCallable catalog builtins contract =
        CallableContract.identity (callableClassifierOf catalog builtins) contract

    // The callables whose stored contract is not its own identity key: interned by spelling
    // while a nominal they name had no view yet (provisional). Reconciliation
    // (completeIdentities) settles them. A pending callable whose reading becomes known
    // leaves the pending set; one over a generic parameter stays pending and settled.
    let unsettledCallables catalog builtins =
        let classifier = callableClassifierOf catalog builtins

        catalog.PendingCallables
        |> Seq.toList
        |> List.choose (fun typeId ->
            match catalog.CallablesById.TryGetValue typeId with
            | true, contract ->
                if CallableContract.identity classifier contract <> contract then
                    Some typeId
                else
                    if not (CallableContract.identityPending classifier contract) then
                        catalog.PendingCallables.Remove typeId |> ignore

                    None
            | _ ->
                catalog.PendingCallables.Remove typeId |> ignore
                None)

    // Callable identity is keyed by the completed contract: an unannotated callable and its
    // equivalent annotated spelling are one type (EL1, RE3). A reading that is missing or
    // still undetermined keeps the spelling (EL1 rule 3).
    let tryCallableByShape catalog builtins contract =
        match catalog.CallablesByShape.TryGetValue(completedCallable catalog builtins contract) with
        | true, identity -> readHit catalog identity identity
        | _ -> None

    let tryFixedArrayByShape catalog element length =
        match catalog.ArraysByShape.TryGetValue((element, length)) with
        | true, array -> readHit catalog array.TypeId array.TypeId
        | _ -> None

    // IR adapters already own these identities and need no fabricated source
    // definition. Source definitions remain in their existing publication table.
    let registerCallableIdentity catalog typeId contract =
        registerBorrowType catalog typeId (BorrowLender None)
        catalog.CallablesById[typeId] <- contract
        catalog.CallablesByShape[contract] <- typeId

    let registerTupleIdentity catalog typeId elements =
        registerBorrowType
            catalog
            typeId
            (BorrowComposite(false, false, elements |> List.mapi (fun index value -> string index, value), [], elements))

        catalog.TuplesById[typeId] <- elements
        catalog.TuplesByShape[elements] <- typeId

    // Represented imports already have definitions: keep their last-row indexes
    // without adding imported definitions to the generated publication sequences.
    // Source import construction retains its stricter duplicate-shape admission.
    let registerDefinition catalog (definition: SemanticTypeDefinition) =
        catalog.DefinitionsById[definition.TypeId] <- definition
        registerBorrowType catalog definition.TypeId (SemanticBorrowTypes.describe definition)

        match definition.Kind with
        | CallableType contract -> registerCallableIdentity catalog definition.TypeId contract
        | TupleType elements -> registerTupleIdentity catalog definition.TypeId elements
        | FailureSetType members -> registerFailureSetIdentity catalog definition.TypeId members
        | CFunctionPointerType(convention, parameters, result) ->
            catalog.ForeignByShape[(convention, parameters, result)] <- definition
        | _ -> ()

    // Projection adapters reserve canonical keys before registering their shape.
    // Registration reuses that semantic ID and preserves last-row selection.
    let registerFixedArray catalog (array: SemanticFixedArray) =
        catalog.ArraysById[array.TypeId] <- array
        catalog.ArraysByShape[(array.ElementTypeId, array.Length)] <- array
        catalog.Arrays.Add array

    // Imported nominal applications select the last represented shape, whereas
    // structural aliases retain the first canonical identity. Both identities
    // remain available by ID; neither registration allocates a semantic ID.
    let registerApplication catalog application =
        catalog.ApplicationsById[application.TypeId] <- application
        catalog.ApplicationsByShape[(application.TemplateTypeId, application.Arguments)] <- application.TypeId

    let registerApplicationAlias catalog application =
        catalog.ApplicationsById[application.TypeId] <- application

        catalog.ApplicationsByShape.TryAdd((application.TemplateTypeId, application.Arguments), application.TypeId)
        |> ignore

    let private openShape catalog claims =
        catalog.Layers.Open ShapeKey

        for claim in claims do
            catalog.Layers.Claim claim

    // Closes the shape entry `openShape` opened, after every write that registers the shape, so
    // the writes belong to the entry: a replay applies them exactly when it creates the shape.
    let private closeShape catalog = catalog.Layers.Close()

    let requestApplication catalog context template arguments =
        match tryApplication catalog template arguments with
        | Some typeId -> readShape catalog typeId, context
        | None ->
            let typeId, context = SemanticContext.addType context
            openShape catalog [ IdentityClaim.ofType typeId ]

            let application =
                { TypeId = typeId
                  TemplateTypeId = template
                  Arguments = arguments }

            registerApplication catalog application
            catalog.GeneratedApplications.Add application

            closeShape catalog
            typeId, context

    let tryConstructor catalog typeId =
        match catalog.ConstructorsById.TryGetValue typeId with
        | true, constructor -> readHit catalog typeId constructor
        | _ -> None

    let requestConstructor catalog context templateTypeId arguments =
        match catalog.ConstructorsByShape.TryGetValue((templateTypeId, arguments)) with
        | true, constructor -> readShape catalog constructor.TypeId, context
        | _ ->
            let typeId, context = SemanticContext.addType context
            openShape catalog [ IdentityClaim.ofType typeId ]
            let constructor = Hkt.create typeId templateTypeId arguments
            catalog.Constructors.Add constructor
            catalog.ConstructorsById.Add(typeId, constructor)
            catalog.ConstructorsByShape.Add((templateTypeId, arguments), constructor)
            closeShape catalog
            typeId, context

    let private definition typeId name kind moveOnly fields =
        { TypeId = typeId
          Name = name
          Exported = false
          Sealed = false
          InlineOpaque = false
          ModuleOwned = false
          Kind = kind
          Representation = None
          MoveOnlyRoot = moveOnly
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          Fields = fields
          Cases = []
          FiniteScalar = None
          Origin = Buk.SourceSyntax.SyntheticOrigin.range }

    /// Registers an already-allocated foreign-pointer shape from a raw phase schema.
    let registerForeignIdentity catalog typeId convention parameters result =
        definition typeId "<extern-function>" (CFunctionPointerType(convention, parameters, result)) false []
        |> registerDefinition catalog

    let requestForeignFunction catalog context convention parameters result =
        match catalog.ForeignByShape.TryGetValue((convention, parameters, result)) with
        | true, existing -> readShape catalog existing.TypeId, context
        | _ ->
            let typeId, context = SemanticContext.addType context
            openShape catalog [ IdentityClaim.ofType typeId ]

            let created =
                definition typeId "<extern-function>" (CFunctionPointerType(convention, parameters, result)) false []

            catalog.Foreign.Add created
            catalog.DefinitionsById.Add(typeId, created)
            registerBorrowType catalog typeId (SemanticBorrowTypes.describe created)
            catalog.ForeignByShape.Add((convention, parameters, result), created)
            closeShape catalog
            typeId, context

    let requestCallable catalog context contract =
        let classifier = callableClassifierOf catalog (SemanticContext.builtins context)
        let contract = CallableContract.identity classifier contract

        match catalog.CallablesByShape.TryGetValue contract with
        | true, existing -> readShape catalog existing, context
        | _ ->
            let typeId, context = SemanticContext.addType context
            openShape catalog [ IdentityClaim.ofType typeId ]

            let created =
                { definition typeId "<callable>" (CallableType contract) (CallableContract.moveOnlyRoot contract) [] with
                    MustDropRoot = CallableContract.mustDropRoot contract }

            catalog.Callables.Add created
            catalog.DefinitionsById.Add(typeId, created)
            registerBorrowType catalog typeId (SemanticBorrowTypes.describe created)
            registerCallableIdentity catalog typeId contract

            if CallableContract.identityPending classifier contract then
                catalog.PendingCallables.Add typeId |> ignore

            closeShape catalog
            typeId, context

    let requestTuple catalog context elements =
        match catalog.TuplesByShape.TryGetValue elements with
        | true, existing -> readShape catalog existing, context
        | _ ->
            // Allocate the tuple identity before its fields, in source element
            // order. Consumers share this context rather than deriving field IDs.
            let typeId, next = SemanticContext.addType context
            let mutable context = next

            let fields =
                elements
                |> List.mapi (fun index element ->
                    let fieldId, next = SemanticContext.addField context
                    context <- next

                    { FieldId = fieldId
                      Name = string index
                      Type = element
                      Origin = Buk.SourceSyntax.SyntheticOrigin.range })

            openShape
                catalog
                (IdentityClaim.ofType typeId
                 :: (fields |> List.map (fun field -> IdentityClaim.ofField field.FieldId)))

            let created = definition typeId "<tuple>" (TupleType elements) false fields
            catalog.Tuples.Add created
            catalog.DefinitionsById.Add(typeId, created)
            registerBorrowType catalog typeId (SemanticBorrowTypes.describe created)
            registerTupleIdentity catalog typeId elements
            closeShape catalog
            typeId, context

    let requestFixedArray catalog context elementType length =
        match catalog.ArraysByShape.TryGetValue((elementType, length)) with
        | true, existing -> readShape catalog existing.TypeId, context
        | _ ->
            let typeId, context = SemanticContext.addType context
            openShape catalog [ IdentityClaim.ofType typeId ]

            let created =
                { TypeId = typeId
                  ElementTypeId = elementType
                  Length = length }

            catalog.Arrays.Add created
            catalog.ArraysById.Add(typeId, created)
            catalog.ArraysByShape.Add((elementType, length), created)
            closeShape catalog
            typeId, context

    let constantArguments catalog =
        catalog.ConstantArgumentsById.Values |> Seq.map id

    let tryConstantArgument catalog typeId =
        match catalog.ConstantArgumentsById.TryGetValue typeId with
        | true, value -> readHit catalog typeId value
        | _ -> None

    // The component identities of a catalogued type for the instantiation-growth measure
    // (GR1): application arguments, tuple elements, fixed-array elements, callable members
    // and the parameters and selections a constant recipe names.
    let growthComponents catalog typeId =
        match catalog.ApplicationsById.TryGetValue typeId with
        | true, application -> application.Arguments
        | _ ->
            match tryTuple catalog typeId, tryFixedArray catalog typeId, tryCallable catalog typeId with
            | Some elements, _, _ -> elements
            | _, Some array, _ -> [ array.ElementTypeId ]
            | _, _, Some contract ->
                contract.ResultType :: contract.ParameterTypes
                @ Option.toList contract.FailureType
            | _ ->
                match tryFailureSet catalog typeId, tryConstantArgument catalog typeId with
                | Some members, _ -> members
                | _, Some argument ->
                    let rec terms (term: ScalarConstantTerm) =
                        match term.Expression with
                        | ScalarValue _ -> []
                        | ScalarParameter parameter -> [ parameter ]
                        | ScalarAssociatedConstant selection -> selection.Subject :: selection.Arguments
                        | ScalarUnary(_, value) -> terms value
                        | ScalarBinary(left, _, right) -> terms left @ terms right

                    terms argument.Term
                | _, None -> []

    // An identity weighs 1, and a constant value also weighs its magnitude, so a chain of
    // growing constant arguments (`N + 1`) grows the measure as nested types do.
    let growthWeight catalog typeId =
        let magnitude =
            match tryConstantArgument catalog typeId with
            | Some { Term = { Expression = ScalarValue value } } ->
                match value with
                | ScalarInt32 value -> abs (int64 value)
                | ScalarInt64 value when value = System.Int64.MinValue -> System.Int64.MaxValue / 2L
                | ScalarInt64 value -> min (abs value) (System.Int64.MaxValue / 2L)
                | ScalarUnsigned value -> int64 (min value (uint64 (System.Int64.MaxValue / 2L)))
                | ScalarFloatBits _
                | ScalarBoolean _ -> 0L
            | _ -> 0L

        1L + magnitude

    // Interface registration authenticates member spelling, arity and scalar type.
    // Values remain with conformance normalization; the catalog stores no resolver.
    let registerAssociatedConstantSignature catalog interfaceId name arity valueType =
        catalog.AssociatedConstantSignatures[(interfaceId, name)] <- arity, valueType

    let validAssociatedConstantSelection catalog (selection: AssociatedConstantSelection) valueType =
        match catalog.AssociatedConstantSignatures.TryGetValue((selection.Interface, selection.Name)) with
        | true, (arity, expected) -> arity = selection.Arguments.Length && expected = valueType
        | _ -> false

    // Only normalized, kind-checked recipes enter the identity table. Failed
    // normalization allocates nothing and publishes no partial success. Parameter
    // references must denote this catalog's exact ConstKind, not a runtime type.
    let private requestConstantArgumentAt
        catalog
        context
        (budget: ConstantEvaluationBudget)
        builtins
        (origin: (SourceFileId * TextRange) option)
        (substitution: Map<TypeId, ScalarConstantTerm>)
        term
        =
        let mutable limitExceeded = false

        let rec parameters depth (current: ScalarConstantTerm) =
            Meta.visitConstantWork budget

            if budget.Remaining < 0 || depth > 128 then
                limitExceeded <- true
                false
            else
                match current.Expression with
                | ScalarValue _ -> true
                | ScalarAssociatedConstant selection ->
                    validAssociatedConstantSelection catalog selection current.ValueType
                | ScalarParameter id ->
                    match catalog.ParametersById.TryGetValue id with
                    | true, parameter -> parameter.Kind = ConstKind current.ValueType
                    | _ -> false
                | ScalarUnary(_, operand) -> parameters (depth + 1) operand
                | ScalarBinary(left, _, right) -> parameters (depth + 1) left && parameters (depth + 1) right

        let inputsValid =
            parameters 0 term
            && (substitution
                |> Map.forall (fun id replacement ->
                    match catalog.ParametersById.TryGetValue id with
                    | true, parameter -> parameter.Kind = ConstKind replacement.ValueType && parameters 0 replacement
                    | _ -> false))

        if not inputsValid then
            Error
                { Id = (if limitExceeded then "SEM324" else "SEM282")
                  Category = Semantic
                  Stage = "binding"
                  FileId = origin |> Option.map fst
                  Range = origin |> Option.map snd
                  Message = "constant argument exceeds its budget or references an invalid constant parameter"
                  Related = []
                  Fixes = []
                  Notes = [] }
        else
            (match origin with
             | Some(fileId, range) -> Meta.normalizeConstantTerm budget builtins fileId range substitution term
             | None -> Meta.normalizeConstantTermUnlocated budget builtins substitution term)
            |> Result.bind (fun normalized ->
                match catalog.ConstantArgumentsByTerm.TryGetValue normalized with
                | true, existing -> Ok(readShape catalog existing.TypeId, context)
                | _ ->
                    let typeId, context = SemanticContext.addType context
                    openShape catalog [ IdentityClaim.ofType typeId ]
                    let created = { TypeId = typeId; Term = normalized }
                    catalog.ConstantArgumentsById.Add(typeId, created)
                    catalog.ConstantArgumentsByTerm.Add(normalized, created)
                    closeShape catalog
                    Ok(typeId, context))

    let requestConstantArgument catalog context budget builtins fileId range substitution term =
        requestConstantArgumentAt catalog context budget builtins (Some(fileId, range)) substitution term

    let requestConstantArgumentUnlocated catalog context budget builtins substitution term =
        requestConstantArgumentAt catalog context budget builtins None substitution term

    // A normalized scalar becomes a concrete extent; remaining parameter-dependent
    // scalar recipes retain their identity. Wrong kinds never acquire an array shape.
    let constantExtent catalog builtins typeId =
        match tryConstantArgument catalog typeId with
        | Some argument when argument.Term.ValueType = builtins.USize ->
            match argument.Term.Expression with
            | ScalarValue(ScalarUnsigned value) -> Some(KnownExtent value)
            | ScalarValue _ -> None
            | _ -> Some(DependentExtent typeId)
        | _ ->
            match catalog.ParametersById.TryGetValue typeId with
            | true, { Kind = ConstKind valueType } when valueType = builtins.USize -> Some(DependentExtent typeId)
            | _ -> None

    let constantArgumentCount catalog = catalog.ConstantArgumentsById.Count

    // Imported recipe admission happens before registration. Reserved semantic
    // identities enter both indexes without allocating an alternate identity.
    let registerConstantArgument catalog (argument: SemanticConstantArgument) =
        catalog.ConstantArgumentsById[argument.TypeId] <- argument
        catalog.ConstantArgumentsByTerm.TryAdd(argument.Term, argument) |> ignore

    // Stable shape identity is independent of allocation order. Nominal and
    // parameter leaves come from their declaring owner or authenticated import;
    // structural nodes reuse the same byte-stable builders as projection.
    let private stableTypeKeyWithParameters catalog (parameters: Map<TypeId, StableKey>) refuseOwners root =
        let active = HashSet<TypeId>()
        let memo = Dictionary<TypeId, StableKey>()
        let mutable work = 0

        let structural typeId =
            (tryApplicationById catalog typeId).IsSome
            || (tryFixedArray catalog typeId).IsSome
            || (tryConstructor catalog typeId).IsSome
            || (tryTuple catalog typeId).IsSome
            || (tryCallable catalog typeId).IsSome
            || (tryFailureSet catalog typeId).IsSome
            || (tryConstantArgument catalog typeId).IsSome
            || (match catalog.DefinitionsById.TryGetValue typeId with
                | true, { Kind = CFunctionPointerType _ } -> true
                | _ -> false)

        let rec resolve typeId =
            work <- work + 1

            if work > 65536 || active.Count > 128 then
                invalidOp "BND001 stable semantic type identity exceeds its finite budget"

            match Map.tryFind typeId parameters, memo.TryGetValue typeId, catalog.StableTypeKeys.TryGetValue typeId with
            | Some key, _, _
            | _, (true, key), _ -> key
            | _, _, (true, key) when parameters.IsEmpty || not (structural typeId) -> key
            | _ ->
                if not (active.Add typeId) then
                    invalidOp "BND001 cyclic stable semantic type shape"

                let key =
                    match
                        tryApplicationById catalog typeId, tryFixedArray catalog typeId, tryConstructor catalog typeId
                    with
                    | Some application, _, _ ->
                        StableIdentity.typeApplicationKey
                            (resolve application.TemplateTypeId)
                            (List.map resolve application.Arguments)
                    | _, Some array, _ ->
                        let length =
                            match array.Length with
                            | KnownExtent value -> value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            | DependentExtent value -> "const:" + StableKey.value (resolve value)

                        StableIdentity.fixedArrayKey (resolve array.ElementTypeId) length
                    | _, _, Some constructor ->
                        StableIdentity.typeConstructorKey
                            (resolve constructor.TemplateTypeId)
                            (List.map (Option.map resolve) constructor.Arguments)
                    | _ ->
                        match
                            tryTuple catalog typeId,
                            tryCallable catalog typeId,
                            tryFailureSet catalog typeId,
                            tryConstantArgument catalog typeId
                        with
                        | Some elements, _, _, _ -> StableIdentity.tupleTypeKey (List.map resolve elements)
                        | _, Some contract, _, _ ->
                            let referenced =
                                contract.ParameterTypes
                                @ [ contract.ResultType ]
                                @ Option.toList contract.FailureType
                                |> List.map resolve

                            let domains =
                                EffectDomain.all
                                |> List.choose (fun (domain, _) ->
                                    if contract.Effects.Contains domain then
                                        Some domain
                                    else
                                        None)

                            let relations =
                                if RelationDescriptor.isUnspecified contract.Relations then
                                    []
                                else
                                    [ StableIdentity.relationHash contract.Relations |> ContentHash.value ]

                            let identity =
                                StableIdentity.callableTypeIdentity
                                    (CallableIdentityFlags.ofContract contract)
                                    contract.Invocation
                                    contract.ParameterModes
                                    referenced
                                    (string contract.Execution)
                                    (StableIdentity.effectIdentity domains contract.Blocking)
                                    relations
                                    (AccessSummary.accesses contract.AccessSummary)

                            StableKey.create $"buk.structural/type/callable/{identity}"
                            |> Result.defaultWith invalidOp
                        | _, _, Some members, _ -> StableIdentity.failureSetKey (List.map resolve members)
                        | _, _, _, Some argument ->
                            let rec tokens depth (term: ScalarConstantTerm) =
                                work <- work + 1

                                if work > 65536 || depth > 128 then
                                    invalidOp "BND001 stable scalar identity exceeds its finite budget"

                                let atom, children =
                                    match term.Expression with
                                    | ScalarValue value -> StableIdentity.Value(Some value), []
                                    | ScalarParameter value -> StableIdentity.Parameter(resolve value), []
                                    | ScalarAssociatedConstant value ->
                                        let interfaceKey =
                                            match catalog.StableInterfaceKeys.TryGetValue value.Interface with
                                            | true, key -> key
                                            | _ ->
                                                if refuseOwners then
                                                    raise (OwnerRefused(MissingInterfaceOwner value.Interface))

                                                catalog.StableInterfaceKeys[value.Interface]

                                        StableIdentity.Associated(
                                            resolve value.Subject,
                                            interfaceKey,
                                            List.map resolve value.Arguments,
                                            value.Name
                                        ),
                                        []
                                    | ScalarUnary(operator, value) -> StableIdentity.Unary operator, [ value ]
                                    | ScalarBinary(left, operator, right) ->
                                        StableIdentity.Binary operator, [ left; right ]

                                StableIdentity.scalarNodeTokens (resolve term.ValueType) atom
                                @ (children |> List.collect (tokens (depth + 1)))

                            tokens 0 argument.Term |> String.concat "," |> StableIdentity.scalarConstantKey
                        | _ ->
                            match catalog.DefinitionsById.TryGetValue typeId with
                            | true, { Kind = CFunctionPointerType(convention, parameters, result) } ->
                                StableIdentity.cFunctionPointerTypeKey
                                    convention
                                    (List.map resolve parameters)
                                    (resolve result)
                            | _ ->
                                if refuseOwners then
                                    let refusal =
                                        if
                                            catalog.DefinitionsById.ContainsKey typeId
                                            || catalog.ParametersById.ContainsKey typeId
                                        then
                                            UnsupportedTypeOwner typeId
                                        else
                                            MissingTypeOwner typeId

                                    raise (OwnerRefused refusal)

                                let name =
                                    match tryParameter catalog typeId with
                                    | Some parameter -> parameter.Name
                                    | None -> string typeId

                                invalidOp $"BND001 semantic type '{name}' has no stable declaring owner"

                active.Remove typeId |> ignore
                memo[typeId] <- key

                // A memo of a content key: first wins, and a replay offers it again.
                if parameters.IsEmpty then
                    catalog.StableTypeKeys.Offer(typeId, key)

                key

        resolve root

    let stableTypeKey catalog root =
        stableTypeKeyWithParameters catalog Map.empty false root

    /// Uses the same key walker, refusing only its explicit unavailable-owner leaves.
    let tryStableTypeKey catalog root =
        try
            Ok(stableTypeKeyWithParameters catalog Map.empty true root)
        with OwnerRefused refusal ->
            Error refusal

    /// Freezes every registered domain on the caller. Speculation restores key offers and
    /// memo writes in the supplied catalog; the returned map has no mutable backing.
    let identitySnapshot catalog =
        if catalog.Layers.Recording then
            invalidOp "BND002 stable identity preparation inside an active body frame"

        catalog.Layers.Speculate(fun () ->
            [ (catalog.StableTypeKeys.Keys :> seq<TypeId>)
              (catalog.DefinitionsById.Keys :> seq<TypeId>)
              (catalog.ArraysById.Keys :> seq<TypeId>)
              (catalog.CallablesById.Keys :> seq<TypeId>)
              (catalog.TuplesById.Keys :> seq<TypeId>)
              (catalog.FailureSetsById.Keys :> seq<TypeId>)
              (catalog.ConstructorsById.Keys :> seq<TypeId>)
              (catalog.ApplicationsById.Keys :> seq<TypeId>)
              (catalog.ConstantArgumentsById.Keys :> seq<TypeId>)
              (catalog.ParametersById.Keys :> seq<TypeId>) ]
            |> Seq.collect id
            |> Set.ofSeq
            |> Seq.map (fun identity -> identity, tryStableTypeKey catalog identity)
            |> Map.ofSeq)

    /// A stable type key whose listed identities spell as the given keys (a body's owned
    /// types, named by role and ordinal at a replay commit).
    let stableTypeKeyWith catalog (overrides: Map<TypeId, StableKey>) root =
        stableTypeKeyWithParameters catalog overrides false root

    // Positional parameter identities make the head independent of parameter
    // names and allocation order. The same structural walker owns source and
    // projection heads; actual parameter keys remain owned by the resulting head.
    let conformanceKey catalog prefix interfaceId target arguments (parameters: SemanticGenericParameter list) =
        let positional =
            parameters
            |> List.mapi (fun index parameter ->
                let kind =
                    match parameter.Kind with
                    | ConcreteTypeKind -> "type"
                    | ConstructorKind arity -> $"constructor_{arity}"
                    | ConstKind valueType ->
                        "const_"
                        + (stableTypeKey catalog valueType
                           |> StableKey.value
                           |> ContentHash.ofString
                           |> ContentHash.value)

                parameter.TypeId,
                (StableKey.create $"buk.shape/parameter/{index}_{kind}"
                 |> Result.defaultWith invalidOp))
            |> Map.ofList

        StableIdentity.conformanceKey
            prefix
            (stableTypeKeyWithParameters catalog positional false target)
            catalog.StableInterfaceKeys[interfaceId]
            (List.map (stableTypeKeyWithParameters catalog positional false) arguments)

    let normalizeFailureMembers catalog never members =
        let pending =
            Stack<TypeId * bool>(members |> List.rev |> List.map (fun member' -> member', false))

        let flattened = HashSet<TypeId>()
        let expanded = HashSet<TypeId>()
        let active = HashSet<TypeId>()
        let mutable work = 0

        while pending.Count > 0 do
            work <- work + 1

            if work > 65536 || active.Count > 128 then
                invalidOp "BND001 failure-set normalization exceeds its finite budget"

            let member', finished = pending.Pop()

            if finished then
                active.Remove member' |> ignore
                expanded.Add member' |> ignore
            elif Some member' <> never then
                match tryFailureSet catalog member' with
                | Some _ when active.Contains member' -> invalidOp "BND001 cyclic failure-set member graph"
                | Some _ when expanded.Contains member' -> ()
                | Some nested ->
                    active.Add member' |> ignore
                    pending.Push(member', true)
                    nested |> List.rev |> List.iter (fun member' -> pending.Push(member', false))
                | None -> flattened.Add member' |> ignore

        flattened
        |> Seq.map (fun member' -> stableTypeKey catalog member', member')
        |> Seq.sortWith (fun (left, _) (right, _) ->
            System.StringComparer.Ordinal.Compare(StableKey.value left, StableKey.value right))
        |> Seq.map snd
        |> Seq.toList

    let tryFailureSetByShape catalog members =
        match catalog.FailureSetsByShape.TryGetValue members with
        | true, identity -> readHit catalog identity identity
        | _ -> None

    // Verification and lowering read the canonical normalization product without
    // allocating a new identity. Missing products remain a producer failure.
    let tryNormalizedFailureType catalog never members =
        match normalizeFailureMembers catalog never members with
        | [] -> never
        | [ member' ] -> Some member'
        | members -> tryFailureSetByShape catalog members

    let requestFailureSet catalog context never members =
        let members = normalizeFailureMembers catalog never members

        match members with
        | [] ->
            (never
             |> Option.defaultWith (fun () -> invalidOp "BND001 empty failure set has no canonical Never owner")),
            context
        | [ member' ] -> member', context
        | _ ->
            match catalog.FailureSetsByShape.TryGetValue members with
            | true, identity -> readShape catalog identity, context
            | _ ->
                let typeId, next = SemanticContext.addType context
                let mutable context = next

                let cases =
                    members
                    |> List.mapi (fun index member' ->
                        let caseId, next = SemanticContext.addCase context
                        let fieldId, next = SemanticContext.addField next
                        context <- next

                        { CaseId = caseId
                          Name = $"Member{index}"
                          Fields =
                            [ { FieldId = fieldId
                                Name = "Value"
                                Type = member'
                                Origin = Buk.SourceSyntax.SyntheticOrigin.range } ]
                          DiscriminantBits = None
                          FlagsRole = OrdinaryEnumCase
                          Origin = Buk.SourceSyntax.SyntheticOrigin.range })

                openShape
                    catalog
                    (IdentityClaim.ofType typeId
                     :: (cases
                         |> List.collect (fun case ->
                             IdentityClaim.ofCase case.CaseId
                             :: (case.Fields |> List.map (fun field -> IdentityClaim.ofField field.FieldId)))))

                let created =
                    { definition typeId "<failure-set>" (FailureSetType members) false [] with
                        Cases = cases }

                catalog.FailureSets.Add created
                catalog.DefinitionsById[typeId] <- created
                registerFailureSetIdentity catalog typeId members

                catalog.StableTypeKeys[typeId] <-
                    StableIdentity.failureSetKey (List.map (stableTypeKey catalog) members)

                closeShape catalog
                typeId, context

    // Declarations may intern a callable before its nominal inputs are complete.
    // Close those readings without forcing a definition, then merge the structural
    // parents whose keys changed. The transient forest is discarded after every
    // catalog index is rebuilt; callers must rewrite their owned references with
    // the returned representative maps before resuming declaration/body work.
    let internal completeIdentities catalog builtins checkWork =
        let parents = Dictionary<TypeId, TypeId>()

        let root value =
            let mutable current = value
            let path = ResizeArray<TypeId>()

            while parents.ContainsKey current do
                checkWork ()
                path.Add current
                current <- parents[current]

            for item in path do
                parents[item] <- current

            current

        let maps () =
            { SemanticIdentity.empty with
                Types =
                    parents.Keys
                    |> Seq.toList
                    |> List.map (fun value -> value, root value)
                    |> Map.ofList }

        let merge left right =
            let left, right = root left, root right

            if left = right then
                false
            else
                // Imported IDs are reserved before source IDs. Keeping the first
                // identity preserves that already authenticated representative.
                let first, later = min left right, max left right
                parents[later] <- first
                true

        let callableRows =
            catalog.CallablesById
            |> Seq.map (fun (KeyValue(id, value)) -> id, value)
            |> Seq.toList

        let tupleRows =
            catalog.TuplesById
            |> Seq.map (fun (KeyValue(id, value)) -> id, value)
            |> Seq.toList

        let definitions = catalog.DefinitionsById.Values |> Seq.toList
        let arrays = catalog.ArraysById.Values |> Seq.toList
        let constructors = catalog.ConstructorsById.Values |> Seq.toList
        let applications = catalog.ApplicationsById.Values |> Seq.toList
        let constants = catalog.ConstantArgumentsById.Values |> Seq.toList
        let selectedForeign = catalog.ForeignByShape.Values |> Seq.toList
        let selectedArrays = catalog.ArraysByShape.Values |> Seq.toList
        let selectedConstructors = catalog.ConstructorsByShape.Values |> Seq.toList
        let selectedApplications = catalog.ApplicationsByShape.Values |> Seq.toList
        let selectedConstants = catalog.ConstantArgumentsByTerm.Values |> Seq.toList

        // Failure sets are structural identities over their member list (ERROR-COMPOSE-001):
        // a set whose member identities merge is the same set, so completion owns them too.
        let failureSetRows =
            catalog.FailureSetsById
            |> Seq.map (fun (KeyValue(id, members)) -> id, members)
            |> Seq.toList

        let classifier maps =
            let views =
                catalog.BorrowTypes
                |> Seq.map (fun (KeyValue(id, value)) ->
                    SemanticIdentity.typeId maps id, SemanticIdentity.borrowView maps value)
                |> Map.ofSeq

            let arrays =
                arrays
                |> List.map (SemanticIdentity.array maps)
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let applications =
                applications
                |> List.map (fun value ->
                    SemanticIdentity.typeId maps value.TypeId,
                    { TypeId = SemanticIdentity.typeId maps value.TypeId
                      TemplateTypeId = SemanticIdentity.typeId maps value.TemplateTypeId
                      Arguments = List.map (SemanticIdentity.typeId maps) value.Arguments })
                |> Map.ofList

            callableClassifier
                catalog
                builtins
                (fun typeId -> Map.tryFind typeId views)
                (fun typeId -> Map.tryFind typeId arrays)
                (fun typeId -> Map.tryFind typeId applications)

        // Existing represented aliases retain their established selection unless
        // EL1 completion changes a component key. This pass replaces identities
        // created by incomplete readings, not unrelated import alias policy.
        let mutable changedIdentity = false

        let group changed (rows: (TypeId * 'Shape * bool) list) =
            rows
            |> List.groupBy (fun (_, shape, _) -> shape)
            |> List.iter (fun (_, entries) ->
                if changed || entries |> List.exists (fun (_, _, changed) -> changed) then
                    match entries with
                    | (first, _, _) :: rest ->
                        for later, _, _ in rest do
                            if merge first later then
                                changedIdentity <- true
                    | [] -> ())

        let mutable repeat = true

        // ponytail: scan the finite catalog after each merge round; shared inference
        // work accounting bounds this simple closure, without a second graph owner.
        while repeat do
            changedIdentity <- false
            let current = maps ()
            let classifier = classifier current
            let mapType = SemanticIdentity.typeId current

            group
                true
                (callableRows
                 |> List.map (fun (id, contract) ->
                     checkWork ()

                     id,
                     SemanticIdentity.callable current contract
                     |> CallableContract.identity classifier,
                     true))

            group
                false
                (tupleRows
                 |> List.map (fun (id, elements) ->
                     checkWork ()
                     let shape = List.map mapType elements
                     id, shape, shape <> elements))

            group
                false
                (definitions
                 |> List.choose (fun value ->
                     checkWork ()

                     match value.Kind with
                     | CFunctionPointerType(convention, parameters, result) ->
                         let shape = convention, List.map mapType parameters, mapType result
                         Some(value.TypeId, shape, shape <> (convention, parameters, result))
                     | _ -> None))

            group
                false
                (arrays
                 |> List.map (fun value ->
                     checkWork ()
                     let mapped = SemanticIdentity.array current value
                     let shape = mapped.ElementTypeId, mapped.Length
                     value.TypeId, shape, shape <> (value.ElementTypeId, value.Length)))

            group
                false
                (constructors
                 |> List.map (fun value ->
                     checkWork ()
                     let mapped = SemanticIdentity.constructor current value
                     let shape = mapped.TemplateTypeId, mapped.Arguments
                     value.TypeId, shape, shape <> (value.TemplateTypeId, value.Arguments)))

            group
                false
                (applications
                 |> List.map (fun value ->
                     checkWork ()
                     let shape = mapType value.TemplateTypeId, List.map mapType value.Arguments
                     value.TypeId, shape, shape <> (value.TemplateTypeId, value.Arguments)))

            group
                false
                (constants
                 |> List.map (fun value ->
                     checkWork ()
                     let shape = SemanticIdentity.scalarTerm current value.Term
                     value.TypeId, shape, shape <> value.Term))

            group
                false
                (failureSetRows
                 |> List.map (fun (id, members) ->
                     checkWork ()
                     let shape = List.map mapType members
                     id, shape, shape <> members))

            repeat <- changedIdentity

        let current = maps ()
        let fields = Dictionary<FieldId, FieldId>()
        let cases = Dictionary<CaseId, CaseId>()

        let definitionsById =
            definitions |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let pairFields (left: SemanticField list) (right: SemanticField list) =
            if
                List.map (fun (value: SemanticField) -> value.Name) left
                <> List.map (fun (value: SemanticField) -> value.Name) right
            then
                invalidOp "callable identity completion changed a represented field shape"

            List.iter2
                (fun (left: SemanticField) (right: SemanticField) ->
                    if
                        SemanticIdentity.typeId current left.Type
                        <> SemanticIdentity.typeId current right.Type
                    then
                        invalidOp "callable identity completion changed a represented field type"

                    if left.FieldId <> right.FieldId then
                        fields[left.FieldId] <- right.FieldId)
                left
                right

        for definition in definitions do
            checkWork ()
            let canonical = SemanticIdentity.typeId current definition.TypeId

            if canonical <> definition.TypeId then
                match Map.tryFind canonical definitionsById with
                | Some target ->
                    pairFields definition.Fields target.Fields

                    if
                        List.map (fun (value: SemanticCase) -> value.Name) definition.Cases
                        <> List.map (fun (value: SemanticCase) -> value.Name) target.Cases
                    then
                        invalidOp "callable identity completion changed a represented case shape"

                    List.iter2
                        (fun (left: SemanticCase) (right: SemanticCase) ->
                            cases[left.CaseId] <- right.CaseId
                            pairFields left.Fields right.Fields)
                        definition.Cases
                        target.Cases
                | None when definition.Fields.IsEmpty && definition.Cases.IsEmpty -> ()
                | None -> invalidOp "callable identity completion lost a represented parent"

        let current =
            { current with
                Fields = fields |> Seq.map (fun (KeyValue(id, value)) -> id, value) |> Map.ofSeq
                Cases = cases |> Seq.map (fun (KeyValue(id, value)) -> id, value) |> Map.ofSeq }

        let classifier = classifier current

        let complete contract =
            SemanticIdentity.callable current contract
            |> CallableContract.identity classifier

        let current =
            { current with
                CallableContracts =
                    callableRows
                    |> List.map (fun (id, value) -> SemanticIdentity.typeId current id, complete value)
                    |> Map.ofList }

        let definition value =
            SemanticIdentity.definition current value

        let representatives getId values =
            values
            |> Seq.filter (fun value -> SemanticIdentity.typeId current (getId value) = getId value)
            |> Seq.toList

        let replace (table: LayerMap<'Key, 'Value>) rows =
            table.Clear()

            for key, value in rows do
                checkWork ()
                table[key] <- value

        let replaceValues (values: LayerList<'Value>) getId rewrite =
            let rows = representatives getId values |> List.map rewrite
            values.Clear()
            values.AddRange rows

        replace
            catalog.DefinitionsById
            (representatives (fun (value: SemanticTypeDefinition) -> value.TypeId) definitions
             |> List.map (fun value -> value.TypeId, definition value))

        replace
            catalog.BorrowTypes
            (catalog.BorrowTypes
             |> Seq.toList
             |> representatives (fun (KeyValue(id, _)) -> id)
             |> List.map (fun (KeyValue(id, value)) -> id, SemanticIdentity.borrowView current value))

        replace
            catalog.CallablesById
            (representatives fst callableRows
             |> List.map (fun (id, value) -> id, complete value))

        replace
            catalog.CallablesByShape
            (catalog.CallablesById
             |> Seq.map (fun (KeyValue(id, value)) -> value, id)
             |> Seq.toList)

        replace
            catalog.TuplesById
            (representatives fst tupleRows
             |> List.map (fun (id, values) -> id, List.map (SemanticIdentity.typeId current) values))

        replace
            catalog.TuplesByShape
            (catalog.TuplesById
             |> Seq.map (fun (KeyValue(id, values)) -> values, id)
             |> Seq.toList)

        replace
            catalog.ForeignByShape
            (selectedForeign
             |> List.map (fun value -> catalog.DefinitionsById[SemanticIdentity.typeId current value.TypeId])
             |> Seq.choose (fun value ->
                 match value.Kind with
                 | CFunctionPointerType(convention, parameters, result) ->
                     Some((convention, parameters, result), value)
                 | _ -> None)
             |> Seq.toList)

        let arrays =
            representatives (fun (value: SemanticFixedArray) -> value.TypeId) arrays
            |> List.map (SemanticIdentity.array current)

        replace catalog.ArraysById (arrays |> List.map (fun value -> value.TypeId, value))

        replace
            catalog.ArraysByShape
            (selectedArrays
             |> List.map (fun value -> catalog.ArraysById[SemanticIdentity.typeId current value.TypeId])
             |> List.map (fun value -> (value.ElementTypeId, value.Length), value))

        let constructors =
            representatives (fun (value: SemanticTypeConstructor) -> value.TypeId) constructors
            |> List.map (SemanticIdentity.constructor current)

        replace catalog.ConstructorsById (constructors |> List.map (fun value -> value.TypeId, value))

        replace
            catalog.ConstructorsByShape
            (selectedConstructors
             |> List.map (fun value -> catalog.ConstructorsById[SemanticIdentity.typeId current value.TypeId])
             |> List.map (fun value -> (value.TemplateTypeId, value.Arguments), value))

        let application (value: Application) =
            { TypeId = SemanticIdentity.typeId current value.TypeId
              TemplateTypeId = SemanticIdentity.typeId current value.TemplateTypeId
              Arguments = List.map (SemanticIdentity.typeId current) value.Arguments }

        let applications =
            representatives (fun (value: Application) -> value.TypeId) applications
            |> List.map application

        replace catalog.ApplicationsById (applications |> List.map (fun value -> value.TypeId, value))

        replace
            catalog.ApplicationsByShape
            (selectedApplications
             |> List.map (fun value -> catalog.ApplicationsById[SemanticIdentity.typeId current value])
             |> List.map (fun value -> (value.TemplateTypeId, value.Arguments), value.TypeId))

        replace
            catalog.RepresentedApplications
            (catalog.RepresentedApplications.Values
             |> Seq.toList
             |> representatives (fun (value: SemanticTypeApplication) -> value.TypeId)
             |> List.map (SemanticIdentity.application current)
             |> List.map (fun value -> value.TypeId, value))

        let constants =
            representatives (fun (value: SemanticConstantArgument) -> value.TypeId) constants
            |> List.map (SemanticIdentity.constantArgument current)

        replace catalog.ConstantArgumentsById (constants |> List.map (fun value -> value.TypeId, value))

        replace
            catalog.ConstantArgumentsByTerm
            (selectedConstants
             |> List.map (fun value -> catalog.ConstantArgumentsById[SemanticIdentity.typeId current value.TypeId])
             |> List.map (fun value -> value.Term, value))

        replace
            catalog.ParametersById
            (catalog.ParametersById.Values
             |> Seq.toList
             |> List.map (SemanticIdentity.parameter current)
             |> List.map (fun value -> value.TypeId, value))

        replace
            catalog.AssociatedConstantSignatures
            (catalog.AssociatedConstantSignatures
             |> Seq.toList
             |> List.map (fun (KeyValue(key, (arity, valueType))) ->
                 key, (arity, SemanticIdentity.typeId current valueType)))

        replaceValues catalog.Foreign (fun (value: SemanticTypeDefinition) -> value.TypeId) definition
        replaceValues catalog.Callables (fun (value: SemanticTypeDefinition) -> value.TypeId) definition
        replaceValues catalog.Tuples (fun (value: SemanticTypeDefinition) -> value.TypeId) definition
        replaceValues catalog.Arrays (fun (value: SemanticFixedArray) -> value.TypeId) (SemanticIdentity.array current)

        replaceValues
            catalog.Constructors
            (fun (value: SemanticTypeConstructor) -> value.TypeId)
            (SemanticIdentity.constructor current)

        replaceValues catalog.GeneratedApplications (fun (value: Application) -> value.TypeId) application

        let failureSets =
            representatives fst failureSetRows
            |> List.map (fun (id, members) ->
                let mapped = List.map (SemanticIdentity.typeId current) members

                if List.distinct mapped <> mapped then
                    invalidOp "EL1 identity completion merged two members of one failure set"

                id, mapped)

        replace catalog.FailureSetsById failureSets
        replace catalog.FailureSetsByShape (failureSets |> List.map (fun (id, members) -> members, id))
        replaceValues catalog.FailureSets (fun (value: SemanticTypeDefinition) -> value.TypeId) definition

        // A memoized structural key was computed from the incomplete reading; it is
        // recomputed from the completed identities on its next use. Declared nominal
        // and parameter keys stay, as do the keys of identities that survive unchanged.
        let structural =
            (callableRows |> List.map fst)
            @ (tupleRows |> List.map fst)
            @ (arrays |> List.map _.TypeId)
            @ (constructors |> List.map _.TypeId)
            @ (applications |> List.map _.TypeId)
            @ (constants |> List.map _.TypeId)
            @ (failureSetRows |> List.map fst)
            @ (definitions
               |> List.choose (fun value ->
                   match value.Kind with
                   | CFunctionPointerType _ -> Some value.TypeId
                   | _ -> None))
            |> Set.ofList

        replace
            catalog.StableTypeKeys
            (catalog.StableTypeKeys
             |> Seq.toList
             |> List.filter (fun (KeyValue(id, _)) ->
                 SemanticIdentity.typeId current id = id && not (structural.Contains id))
             |> List.map (fun (KeyValue(id, key)) -> id, key))

        // A failure set's member order is the stable-key order of its members; completion
        // fails closed rather than reorder the cases of an identity already in use.
        for _, members in failureSets do
            checkWork ()
            let keys = members |> List.map (stableTypeKey catalog >> StableKey.value)

            if
                keys
                <> List.sortWith (fun left right -> System.StringComparer.Ordinal.Compare(left, right)) keys
            then
                invalidOp "EL1 identity completion changed the member order of a failure set"

        current
