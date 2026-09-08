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
            { ForeignByShape: Dictionary<CCallingConvention * TypeId list * TypeId, SemanticTypeDefinition>
              DefinitionsById: Dictionary<TypeId, SemanticTypeDefinition>
              ArraysById: Dictionary<TypeId, SemanticFixedArray>
              CallablesByShape: Dictionary<CallableContract, SemanticTypeDefinition>
              TuplesByShape: Dictionary<TypeId list, SemanticTypeDefinition>
              ArraysByShape: Dictionary<TypeId * uint64, SemanticFixedArray>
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
              Arrays: ResizeArray<SemanticFixedArray>
              Constructors: ResizeArray<SemanticTypeConstructor> }

    let create
        (definitions: SemanticTypeDefinition list)
        (arrays: SemanticFixedArray list)
        (constructors: SemanticTypeConstructor list)
        =
        { DefinitionsById = Dictionary<_, _>(definitions |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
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
          CallablesByShape =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | CallableType contract -> Some(KeyValuePair(contract, definition))
                    | _ -> None)
            )
          TuplesByShape =
            Dictionary<_, _>(
                definitions
                |> Seq.choose (fun definition ->
                    match definition.Kind with
                    | TupleType elements -> Some(KeyValuePair(elements, definition))
                    | _ -> None)
            )
          ArraysByShape =
            Dictionary<_, _>(
                arrays
                |> Seq.map (fun array -> KeyValuePair((array.ElementTypeId, array.Length), array))
            )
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
          Arrays = ResizeArray(arrays)
          Constructors = ResizeArray(constructors) }

    // These live read-only sequences preserve demand discovery. A body may intern
    // more types after its declaration input is prepared; freezing here loses them.
    let foreignDefinitions catalog = catalog.Foreign |> Seq.map id
    let callableDefinitions catalog = catalog.Callables |> Seq.map id
    let tupleDefinitions catalog = catalog.Tuples |> Seq.map id
    let fixedArrays catalog = catalog.Arrays |> Seq.map id

    let knownCallables catalog =
        catalog.CallablesByShape.Values |> Seq.map id

    let knownTuples catalog =
        catalog.TuplesByShape.Values |> Seq.map id

    let tryCallable catalog typeId =
        match catalog.DefinitionsById.TryGetValue typeId with
        | true, { Kind = CallableType contract } -> Some contract
        | _ -> None

    let tryTuple catalog typeId =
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
        | true, definition -> Some definition.TypeId
        | _ -> None

    let tryFixedArrayByShape catalog element length =
        match catalog.ArraysByShape.TryGetValue((element, length)) with
        | true, array -> Some array.TypeId
        | _ -> None

    // Represented imports already have definitions: keep their last-row indexes
    // without adding imported definitions to the generated publication sequences.
    // Source import construction retains its stricter duplicate-shape admission.
    let registerDefinition catalog (definition: SemanticTypeDefinition) =
        catalog.DefinitionsById[definition.TypeId] <- definition

        match definition.Kind with
        | CallableType contract -> catalog.CallablesByShape[contract] <- definition
        | TupleType elements -> catalog.TuplesByShape[elements] <- definition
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
          Kind = kind
          Representation = None
          MoveOnlyRoot = moveOnly
          MustDropRoot = false
          NoSendRoot = false
          NoSuspendRoot = false
          Fields = fields
          Cases = []
          Origin = TextRange.create 0 0 }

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
        | true, existing -> existing.TypeId, context
        | _ ->
            let typeId, context = SemanticContext.addType context

            let created =
                definition typeId "<callable>" (CallableType contract) (contract.Invocation = Take) []

            catalog.Callables.Add created
            catalog.DefinitionsById.Add(typeId, created)
            catalog.CallablesByShape.Add(contract, created)
            typeId, context

    let requestTuple catalog context elements =
        match catalog.TuplesByShape.TryGetValue elements with
        | true, existing -> existing.TypeId, context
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
                      Origin = TextRange.create 0 0 })

            let created = definition typeId "<tuple>" (TupleType elements) false fields
            catalog.Tuples.Add created
            catalog.DefinitionsById.Add(typeId, created)
            catalog.TuplesByShape.Add(elements, created)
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
