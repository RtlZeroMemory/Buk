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
            { AssociatedConstantSignatures: Dictionary<InterfaceId * string, int * TypeId>
              ConstantArgumentsById: Dictionary<TypeId, SemanticConstantArgument>
              ConstantArgumentsByTerm: Dictionary<ScalarConstantTerm, SemanticConstantArgument>
              ForeignByShape: Dictionary<CCallingConvention * TypeId list * TypeId, SemanticTypeDefinition>
              DefinitionsById: Dictionary<TypeId, SemanticTypeDefinition>
              ArraysById: Dictionary<TypeId, SemanticFixedArray>
              CallablesByShape: Dictionary<CallableContract, TypeId>
              CallablesById: Dictionary<TypeId, CallableContract>
              TuplesByShape: Dictionary<TypeId list, TypeId>
              TuplesById: Dictionary<TypeId, TypeId list>
              FailureSetsByShape: Dictionary<TypeId list, TypeId>
              FailureSetsById: Dictionary<TypeId, TypeId list>
              StableTypeKeys: Dictionary<TypeId, StableKey>
              StableInterfaceKeys: Dictionary<InterfaceId, StableKey>
              ArraysByShape: Dictionary<TypeId * ConstantExtent, SemanticFixedArray>
              ConstructorsById: Dictionary<TypeId, SemanticTypeConstructor>
              ConstructorsByShape: Dictionary<TypeId * TypeId option list, SemanticTypeConstructor>
              ApplicationsById: Dictionary<TypeId, Application>
              ApplicationsByShape: Dictionary<TypeId * TypeId list, TypeId>
              RepresentedApplications: Dictionary<TypeId, SemanticTypeApplication>
              GeneratedApplications: ResizeArray<Application>
              ParametersById: Dictionary<TypeId, SemanticGenericParameter>
              DeclaredTemplates: HashSet<TypeId>
              Foreign: ResizeArray<SemanticTypeDefinition>
              Callables: ResizeArray<SemanticTypeDefinition>
              Tuples: ResizeArray<SemanticTypeDefinition>
              FailureSets: ResizeArray<SemanticTypeDefinition>
              Arrays: ResizeArray<SemanticFixedArray>
              Constructors: ResizeArray<SemanticTypeConstructor> }

    let create
        (definitions: SemanticTypeDefinition list)
        (arrays: SemanticFixedArray list)
        (constructors: SemanticTypeConstructor list)
        =
        { AssociatedConstantSignatures = Dictionary()
          ConstantArgumentsById = Dictionary()
          ConstantArgumentsByTerm = Dictionary()
          DefinitionsById = Dictionary<_, _>(definitions |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
          ArraysById = Dictionary<_, _>(arrays |> Seq.map (fun value -> KeyValuePair(value.TypeId, value)))
          ForeignByShape =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | CFunctionPointerType(convention, parameters, result) ->
                        Some(KeyValuePair((convention, parameters, result), definition))
                    | _ -> None)
            )
          CallablesById =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> Some(KeyValuePair(definition.TypeId, contract))
                    | _ -> None)
            )
          TuplesById =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | TupleType elements -> Some(KeyValuePair(definition.TypeId, elements))
                    | _ -> None)
            )
          CallablesByShape =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> Some(KeyValuePair(contract, definition.TypeId))
                    | _ -> None)
            )
          TuplesByShape =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | TupleType elements -> Some(KeyValuePair(elements, definition.TypeId))
                    | _ -> None)
            )
          ArraysByShape =
            Dictionary<_, _>(
                arrays
                |> Seq.map (fun array -> KeyValuePair((array.ElementTypeId, array.Length), array))
            )
          FailureSetsById =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | FailureSetType members -> Some(KeyValuePair(definition.TypeId, members))
                    | _ -> None)
            )
          FailureSetsByShape =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | FailureSetType members -> Some(KeyValuePair(members, definition.TypeId))
                    | _ -> None)
            )
          StableTypeKeys = Dictionary()
          StableInterfaceKeys = Dictionary()
          ConstructorsById = Dictionary<_, _>(constructors |> Seq.map (fun value -> KeyValuePair(value.TypeId, value)))
          ConstructorsByShape =
            Dictionary<_, _>(
                constructors
                |> Seq.map (fun value -> KeyValuePair((value.TemplateTypeId, value.Arguments), value))
            )
          ApplicationsById = Dictionary()
          ApplicationsByShape = Dictionary()
          RepresentedApplications = Dictionary()
          GeneratedApplications = ResizeArray()
          ParametersById = Dictionary()
          DeclaredTemplates = HashSet()
          Foreign = ResizeArray()
          Callables = ResizeArray()
          Tuples = ResizeArray()
          FailureSets = ResizeArray()
          Arrays = ResizeArray(arrays)
          Constructors = ResizeArray(constructors) }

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

    let tryFailureSet catalog typeId =
        match catalog.FailureSetsById.TryGetValue typeId with
        | true, members -> Some members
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
        | true, contract -> Some contract
        | _ ->
            match catalog.DefinitionsById.TryGetValue typeId with
            | true, { Kind = CallableType contract } -> Some contract
            | _ -> None

    let tryTuple catalog typeId =
        match catalog.TuplesById.TryGetValue typeId with
        | true, elements -> Some elements
        | _ ->
            match catalog.DefinitionsById.TryGetValue typeId with
            | true, { Kind = TupleType elements } -> Some elements
            | _ -> None

    let tryFixedArray catalog typeId =
        match catalog.ArraysById.TryGetValue typeId with
        | true, array -> Some array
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

    let tryTemplate catalog builtins typeId =
        if catalog.DeclaredTemplates.Contains typeId then
            Some(DeclaredTemplate typeId)
        else
            match tryParameter catalog typeId with
            | Some({ Kind = ConstructorKind _ } as parameter) -> Some(ParameterTemplate parameter)
            | _ -> tryBuiltinTemplate builtins typeId

    let tryApplication catalog template arguments =
        match catalog.ApplicationsByShape.TryGetValue((template, arguments)) with
        | true, typeId -> Some typeId
        | _ -> None

    // Consume each pending representation once without removing its identity.
    let takeGeneratedApplications catalog =
        let applications = catalog.GeneratedApplications |> Seq.toList
        catalog.GeneratedApplications.Clear()
        applications

    let tryApplicationById catalog typeId =
        match catalog.ApplicationsById.TryGetValue typeId with
        | true, application -> Some application
        | _ -> None

    let registerRepresentation catalog (application: SemanticTypeApplication) =
        catalog.RepresentedApplications[application.TypeId] <- application

    let tryRepresentation catalog typeId =
        match catalog.RepresentedApplications.TryGetValue typeId with
        | true, application -> Some application
        | _ -> None

    let tryCallableByShape catalog contract =
        match catalog.CallablesByShape.TryGetValue contract with
        | true, identity -> Some identity
        | _ -> None

    let tryFixedArrayByShape catalog element length =
        match catalog.ArraysByShape.TryGetValue((element, length)) with
        | true, array -> Some array.TypeId
        | _ -> None

    // IR adapters already own these identities and need no fabricated source
    // definition. Source definitions remain in their existing publication table.
    let registerCallableIdentity catalog typeId contract =
        catalog.CallablesById[typeId] <- contract
        catalog.CallablesByShape[contract] <- typeId

    let registerTupleIdentity catalog typeId elements =
        catalog.TuplesById[typeId] <- elements
        catalog.TuplesByShape[elements] <- typeId

    // Represented imports already have definitions: keep their last-row indexes
    // without adding imported definitions to the generated publication sequences.
    // Source import construction retains its stricter duplicate-shape admission.
    let registerDefinition catalog (definition: SemanticTypeDefinition) =
        catalog.DefinitionsById[definition.TypeId] <- definition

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

    let requestApplication catalog context template arguments =
        match tryApplication catalog template arguments with
        | Some typeId -> typeId, context
        | None ->
            let typeId, context = SemanticContext.addType context

            let application =
                { TypeId = typeId
                  TemplateTypeId = template
                  Arguments = arguments }

            registerApplication catalog application
            catalog.GeneratedApplications.Add application

            typeId, context

    let tryConstructor catalog typeId =
        match catalog.ConstructorsById.TryGetValue typeId with
        | true, constructor -> Some constructor
        | _ -> None

    let requestConstructor catalog context templateTypeId arguments =
        match catalog.ConstructorsByShape.TryGetValue((templateTypeId, arguments)) with
        | true, constructor -> constructor.TypeId, context
        | _ ->
            let typeId, context = SemanticContext.addType context
            let constructor = Hkt.create typeId templateTypeId arguments
            catalog.Constructors.Add constructor
            catalog.ConstructorsById.Add(typeId, constructor)
            catalog.ConstructorsByShape.Add((templateTypeId, arguments), constructor)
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

    let requestForeignFunction catalog context convention parameters result =
        match catalog.ForeignByShape.TryGetValue((convention, parameters, result)) with
        | true, existing -> existing.TypeId, context
        | _ ->
            let typeId, context = SemanticContext.addType context

            let created =
                definition typeId "<extern-function>" (CFunctionPointerType(convention, parameters, result)) false []

            catalog.Foreign.Add created
            catalog.DefinitionsById.Add(typeId, created)
            catalog.ForeignByShape.Add((convention, parameters, result), created)
            typeId, context

    let requestCallable catalog context contract =
        match catalog.CallablesByShape.TryGetValue contract with
        | true, existing -> existing, context
        | _ ->
            let typeId, context = SemanticContext.addType context

            let created =
                definition typeId "<callable>" (CallableType contract) (contract.Invocation = Take) []

            catalog.Callables.Add created
            catalog.DefinitionsById.Add(typeId, created)
            registerCallableIdentity catalog typeId contract
            typeId, context

    let requestTuple catalog context elements =
        match catalog.TuplesByShape.TryGetValue elements with
        | true, existing -> existing, context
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

            let created = definition typeId "<tuple>" (TupleType elements) false fields
            catalog.Tuples.Add created
            catalog.DefinitionsById.Add(typeId, created)
            registerTupleIdentity catalog typeId elements
            typeId, context

    let requestFixedArray catalog context elementType length =
        match catalog.ArraysByShape.TryGetValue((elementType, length)) with
        | true, existing -> existing.TypeId, context
        | _ ->
            let typeId, context = SemanticContext.addType context

            let created =
                { TypeId = typeId
                  ElementTypeId = elementType
                  Length = length }

            catalog.Arrays.Add created
            catalog.ArraysById.Add(typeId, created)
            catalog.ArraysByShape.Add((elementType, length), created)
            typeId, context

    let constantArguments catalog =
        catalog.ConstantArgumentsById.Values |> Seq.map id

    let tryConstantArgument catalog typeId =
        match catalog.ConstantArgumentsById.TryGetValue typeId with
        | true, value -> Some value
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
            budget.Remaining <- budget.Remaining - 1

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
                  Notes = [] }
        else
            (match origin with
             | Some(fileId, range) -> Meta.normalizeConstantTerm budget builtins fileId range substitution term
             | None -> Meta.normalizeConstantTermUnlocated budget builtins substitution term)
            |> Result.bind (fun normalized ->
                match catalog.ConstantArgumentsByTerm.TryGetValue normalized with
                | true, existing -> Ok(existing.TypeId, context)
                | _ ->
                    let typeId, context = SemanticContext.addType context
                    let created = { TypeId = typeId; Term = normalized }
                    catalog.ConstantArgumentsById.Add(typeId, created)
                    catalog.ConstantArgumentsByTerm.Add(normalized, created)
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
    let private stableTypeKeyWithParameters catalog (parameters: Map<TypeId, StableKey>) root =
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
                        SemanticIdentity.typeApplicationKey
                            (resolve application.TemplateTypeId)
                            (List.map resolve application.Arguments)
                    | _, Some array, _ ->
                        let length =
                            match array.Length with
                            | KnownExtent value -> value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            | DependentExtent value -> "const:" + StableKey.value (resolve value)

                        SemanticIdentity.fixedArrayKey (resolve array.ElementTypeId) length
                    | _, _, Some constructor ->
                        SemanticIdentity.typeConstructorKey
                            (resolve constructor.TemplateTypeId)
                            (List.map (Option.map resolve) constructor.Arguments)
                    | _ ->
                        match
                            tryTuple catalog typeId,
                            tryCallable catalog typeId,
                            tryFailureSet catalog typeId,
                            tryConstantArgument catalog typeId
                        with
                        | Some elements, _, _, _ -> SemanticIdentity.tupleTypeKey (List.map resolve elements)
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
                                    [ SemanticIdentity.relationHash contract.Relations |> ContentHash.value ]

                            let identity =
                                SemanticIdentity.callableTypeIdentity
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
                                    (SemanticIdentity.effectIdentity domains contract.Blocking)
                                    relations
                                    (AccessSummary.accesses contract.AccessSummary)

                            StableKey.create $"buk.structural/type/callable/{identity}"
                            |> Result.defaultWith invalidOp
                        | _, _, Some members, _ -> SemanticIdentity.failureSetKey (List.map resolve members)
                        | _, _, _, Some argument ->
                            let rec tokens depth (term: ScalarConstantTerm) =
                                work <- work + 1

                                if work > 65536 || depth > 128 then
                                    invalidOp "BND001 stable scalar identity exceeds its finite budget"

                                let atom, children =
                                    match term.Expression with
                                    | ScalarValue value -> SemanticIdentity.Value(Some value), []
                                    | ScalarParameter value -> SemanticIdentity.Parameter(resolve value), []
                                    | ScalarAssociatedConstant value ->
                                        SemanticIdentity.Associated(
                                            resolve value.Subject,
                                            catalog.StableInterfaceKeys[value.Interface],
                                            List.map resolve value.Arguments,
                                            value.Name
                                        ),
                                        []
                                    | ScalarUnary(operator, value) -> SemanticIdentity.Unary operator, [ value ]
                                    | ScalarBinary(left, operator, right) ->
                                        SemanticIdentity.Binary operator, [ left; right ]

                                SemanticIdentity.scalarNodeTokens (resolve term.ValueType) atom
                                @ (children |> List.collect (tokens (depth + 1)))

                            tokens 0 argument.Term
                            |> String.concat ","
                            |> SemanticIdentity.scalarConstantKey
                        | _ ->
                            match catalog.DefinitionsById.TryGetValue typeId with
                            | true, { Kind = CFunctionPointerType(convention, parameters, result) } ->
                                SemanticIdentity.cFunctionPointerTypeKey
                                    convention
                                    (List.map resolve parameters)
                                    (resolve result)
                            | _ ->
                                let name =
                                    match tryParameter catalog typeId with
                                    | Some parameter -> parameter.Name
                                    | None -> string typeId

                                invalidOp $"BND001 semantic type '{name}' has no stable declaring owner"

                active.Remove typeId |> ignore
                memo[typeId] <- key

                if parameters.IsEmpty then
                    catalog.StableTypeKeys[typeId] <- key

                key

        resolve root

    let stableTypeKey catalog root =
        stableTypeKeyWithParameters catalog Map.empty root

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

        SemanticIdentity.conformanceKey
            prefix
            (stableTypeKeyWithParameters catalog positional target)
            catalog.StableInterfaceKeys[interfaceId]
            (List.map (stableTypeKeyWithParameters catalog positional) arguments)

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
        | true, identity -> Some identity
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
            | true, identity -> identity, context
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

                let created =
                    { definition typeId "<failure-set>" (FailureSetType members) false [] with
                        Cases = cases }

                catalog.FailureSets.Add created
                catalog.DefinitionsById[typeId] <- created
                registerFailureSetIdentity catalog typeId members

                catalog.StableTypeKeys[typeId] <-
                    SemanticIdentity.failureSetKey (List.map (stableTypeKey catalog) members)

                typeId, context
