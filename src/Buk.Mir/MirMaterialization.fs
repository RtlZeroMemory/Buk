// What this file is:
// MirMaterialization owns raw generic type and function materialization.
// What it does:
// Substitutes existing application identities and produces effective raw MIR bodies.
// Why and how:
// Generic recipes are substituted into raw types and functions through explicit ID maps. The caller admits their results; materialization cannot certify its own output.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


// One materialization/verifier invocation owns these concrete catalogs and its
// associated-resolution guard. No substitution callback or partial result cache is stored.
type internal MirSubstitutionCatalog =
    { Applications: Map<TypeId, MirTypeApplication>
      ApplicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>
      Constructors: Map<TypeId, MirTypeConstructor>
      FixedArrays: Map<TypeId, MirFixedArray>
      FixedArraysByKey: Map<TypeId * uint64, TypeId>
      Callables: Map<TypeId, CallableContract>
      CallablesByKey: Map<CallableContract, TypeId>
      Tuples: Map<TypeId, TypeId list>
      TuplesByKey: Map<TypeId list, TypeId>
      Conformances: MirConformance list
      Definitions: Map<TypeId, MirTypeDefinition>
      AssociatedSlots: Map<TypeId, MirInterface * int>
      ActiveAssociated: HashSet<TypeId * TypeId list> }

module internal MirMaterialization =
    open MirFacts
    open MirRelationInference

    let createSubstitutionCatalog
        (applications: Map<TypeId, MirTypeApplication>)
        (applicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>)
        (constructors: Map<TypeId, MirTypeConstructor>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fixedArraysByKey: Map<TypeId * uint64, TypeId>)
        (callables: Map<TypeId, CallableContract>)
        (callablesByKey: Map<CallableContract, TypeId>)
        (tuples: Map<TypeId, TypeId list>)
        (tuplesByKey: Map<TypeId list, TypeId>)
        (interfaces: MirInterface list)
        (conformances: MirConformance list)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        =
        let associatedSlots =
            interfaces
            |> List.collect (fun interface' ->
                interface'.AssociatedTypes
                |> List.mapi (fun index (slot, _) -> slot, (interface', index)))
            |> Map.ofList

        { Applications = applications
          ApplicationsByKey = applicationsByKey
          Constructors = constructors
          FixedArrays = fixedArrays
          FixedArraysByKey = fixedArraysByKey
          Callables = callables
          CallablesByKey = callablesByKey
          Tuples = tuples
          TuplesByKey = tuplesByKey
          Conformances = conformances
          Definitions = typeDefinitions
          AssociatedSlots = associatedSlots
          ActiveAssociated = HashSet<TypeId * TypeId list>() }

    // Each root substitution gets fresh resolved/active traversal tables. The shared
    // associated guard is removed in finally, including failed/cancelled work; only
    // existing application identities are selected and every original charge remains.
    let substituteWithCatalog (checkWork: unit -> unit) (catalog: MirSubstitutionCatalog) substitution root =
        let applications = catalog.Applications
        let applicationsByKey = catalog.ApplicationsByKey
        let constructors = catalog.Constructors
        let fixedArrays = catalog.FixedArrays
        let fixedArraysByKey = catalog.FixedArraysByKey
        let callables = catalog.Callables
        let callablesByKey = catalog.CallablesByKey
        let tuples = catalog.Tuples
        let tuplesByKey = catalog.TuplesByKey
        let conformances = catalog.Conformances
        let typeDefinitions = catalog.Definitions
        let associatedSlots = catalog.AssociatedSlots
        let activeAssociated = catalog.ActiveAssociated

        let rec substitute substitution root =
            let resolved = Dictionary<TypeId, TypeId>()
            let active = HashSet<TypeId>()
            let pending = Stack<TypeId * bool>()
            pending.Push(root, false)

            let value typeId =
                checkWork ()

                match resolved.TryGetValue typeId with
                | true, replacement -> replacement
                | false, _ -> typeId

            while pending.Count > 0 do
                checkWork ()
                let typeId, expanded = pending.Pop()

                match Map.tryFind typeId substitution with
                | Some replacement -> resolved[typeId] <- replacement
                | None when resolved.ContainsKey typeId -> ()
                | None when expanded ->
                    active.Remove typeId |> ignore

                    match Map.tryFind typeId tuples, Map.tryFind typeId callables with
                    | Some elements, _ ->
                        let replacement = elements |> List.map value

                        resolved[typeId] <-
                            if replacement = elements then
                                typeId
                            else
                                Map.tryFind replacement tuplesByKey |> Option.defaultValue typeId
                    | _, Some original ->
                        let replacement =
                            { original with
                                ParameterTypes = original.ParameterTypes |> List.map value
                                ResultType = value original.ResultType
                                FailureType = original.FailureType |> Option.map value }

                        resolved[typeId] <-
                            if replacement = original then
                                typeId
                            else
                                Map.tryFind replacement callablesByKey |> Option.defaultValue typeId
                    | _ ->
                        match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                        | None, None ->
                            resolved[typeId] <-
                                Map.tryFind typeId associatedSlots
                                |> Option.bind (fun (interface', _) ->
                                    Map.tryFind interface'.SelfTypeId substitution
                                    |> Option.bind (fun subject ->
                                        associated
                                            typeId
                                            (subject
                                             :: (interface'.Parameters
                                                 |> List.map (fun parameter ->
                                                     Map.tryFind parameter.TypeId substitution
                                                     |> Option.defaultValue parameter.TypeId)))))
                                |> Option.defaultValue typeId
                        | None, Some array ->
                            let element = value array.ElementTypeId

                            resolved[typeId] <-
                                if element = array.ElementTypeId then
                                    typeId
                                else
                                    Map.tryFind (element, array.Length) fixedArraysByKey
                                    |> Option.defaultValue typeId
                        | Some application, _ ->
                            let arguments = application.Arguments |> List.map value
                            let template = value application.TemplateTypeId

                            let template, arguments =
                                match Map.tryFind template constructors with
                                | Some constructor when
                                    (constructor.Arguments
                                     |> Seq.sumBy (fun argument ->
                                         checkWork ()
                                         if Option.isNone argument then 1 else 0)) = arguments.Length
                                    ->
                                    let supplied = System.Collections.Generic.Queue<TypeId>(arguments)

                                    constructor.TemplateTypeId,
                                    (constructor.Arguments
                                     |> List.map (function
                                         | Some fixedType -> value fixedType
                                         | None ->
                                             checkWork ()
                                             supplied.Dequeue()))
                                | _ -> template, arguments

                            resolved[typeId] <-
                                match associated template arguments with
                                | Some typeId -> typeId
                                | None when template = application.TemplateTypeId && arguments = application.Arguments ->
                                    typeId
                                | None ->
                                    applicationsByKey
                                    |> Map.tryFind (template, arguments)
                                    |> Option.map _.TypeId
                                    |> Option.defaultValue typeId
                | None when active.Add typeId ->
                    pending.Push(typeId, true)

                    match Map.tryFind typeId tuples, Map.tryFind typeId callables with
                    | Some elements, _ ->
                        elements
                        |> List.fold
                            (fun reversed dependency ->
                                checkWork ()
                                dependency :: reversed)
                            []
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | _, Some contract ->
                        (contract.ParameterTypes
                         @ [ contract.ResultType ]
                         @ (contract.FailureType |> Option.toList))
                        |> List.fold
                            (fun reversed dependency ->
                                checkWork ()
                                dependency :: reversed)
                            []
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | _ ->
                        match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                        | Some application, _ ->
                            pending.Push(application.TemplateTypeId, false)

                            application.Arguments
                            |> List.fold
                                (fun reversed dependency ->
                                    checkWork ()
                                    dependency :: reversed)
                                []
                            |> List.iter (fun dependency -> pending.Push(dependency, false))
                        | None, Some array -> pending.Push(array.ElementTypeId, false)
                        | _ -> ()
                | None -> resolved[typeId] <- typeId

            value root

        and associated slot arguments =
            match Map.tryFind slot associatedSlots, arguments with
            | Some(interface', index), subject :: interfaceArguments when activeAssociated.Add(slot, arguments) ->
                try
                    match
                        selectExactConformance
                            constructors
                            applications
                            typeDefinitions
                            fixedArrays
                            conformances
                            subject
                            interface'.InterfaceId
                            interfaceArguments
                    with
                    | ExactConformance(conformance, bindings) ->
                        conformance.AssociatedTypes
                        |> List.tryItem index
                        |> Option.map (substitute bindings)
                    | _ -> applicationsByKey |> Map.tryFind (slot, arguments) |> Option.map _.TypeId
                finally
                    activeAssociated.Remove(slot, arguments) |> ignore
            | _ -> None

        substitute substitution root

    let substituteStructuralType
        (checkWork: unit -> unit)
        (applications: Map<TypeId, MirTypeApplication>)
        (applicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>)
        (constructors: Map<TypeId, MirTypeConstructor>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fixedArraysByKey: Map<TypeId * uint64, TypeId>)
        (callables: Map<TypeId, CallableContract>)
        (callablesByKey: Map<CallableContract, TypeId>)
        (tuples: Map<TypeId, TypeId list>)
        (tuplesByKey: Map<TypeId list, TypeId>)
        (interfaces: MirInterface list)
        (conformances: MirConformance list)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        =
        let catalog =
            createSubstitutionCatalog
                applications
                applicationsByKey
                constructors
                fixedArrays
                fixedArraysByKey
                callables
                callablesByKey
                tuples
                tuplesByKey
                interfaces
                conformances
                typeDefinitions

        substituteWithCatalog checkWork catalog

    let internal structuralTypeSubstitutionWithWork checkWork (body: UncheckedMir) =
        let applications =
            body.TypeApplications
            |> mapWithWork checkWork (fun value -> value.TypeId, value)

        let applicationsByKey =
            body.TypeApplications
            |> mapWithWork checkWork (fun value -> (value.TemplateTypeId, value.Arguments), value)

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun value -> value.TypeId, value)

        let arrays =
            body.FixedArrays |> mapWithWork checkWork (fun value -> value.TypeId, value)

        let arraysByKey =
            body.FixedArrays
            |> mapWithWork checkWork (fun value -> (value.ElementTypeId, value.Length), value.TypeId)

        let callables =
            body.Types
            |> List.choose (fun value ->
                match value.Kind with
                | MirCallable contract -> Some(value.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let tuples =
            body.Types
            |> List.choose (fun value ->
                match value.Kind with
                | MirTuple elements -> Some(value.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        substituteStructuralType
            checkWork
            applications
            applicationsByKey
            constructors
            arrays
            arraysByKey
            callables
            (callables
             |> Map.toList
             |> List.map (fun (key, value) -> value, key)
             |> Map.ofList)
            tuples
            (tuples |> Map.toList |> List.map (fun (key, value) -> value, key) |> Map.ofList)
            body.Interfaces
            body.Conformances
            (body.Types |> mapWithWork checkWork (fun value -> value.TypeId, value))

    let internal resolveAppliedConformanceTarget
        (body: UncheckedMir)
        (substitute: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (conformance: MirConformance)
        (bindings: Map<TypeId, TypeId>)
        (method': MirInterfaceMethod)
        methodArguments
        target
        =
        let applications = body.FunctionApplications

        match
            applications
            |> List.tryFind (fun application -> application.FunctionId = target)
        with
        | None ->
            let arguments =
                (conformance.Parameters |> List.map (fun parameter -> bindings[parameter.TypeId]))
                @ methodArguments

            applications
            |> List.tryFind (fun application ->
                application.TemplateFunctionId = target && application.Arguments = arguments)
            |> Option.map _.FunctionId
            |> Option.defaultValue target
            |> Ok
        | Some recipe when method'.Parameters.Length = List.length methodArguments ->
            let bindings =
                List.zip method'.Parameters methodArguments
                |> List.fold (fun state (parameter, argument) -> Map.add parameter.TypeId argument state) bindings

            let arguments = recipe.Arguments |> List.map (substitute bindings)

            match
                applications
                |> List.tryFind (fun application ->
                    application.TemplateFunctionId = recipe.TemplateFunctionId
                    && application.Arguments = arguments
                    && application.Concrete)
            with
            | Some selected ->
                let owner = substitute bindings conformance.TargetTypeId

                match
                    body.Functions
                    |> List.tryFind (fun function' -> function'.FunctionId = selected.FunctionId)
                with
                | Some function' when function'.OwnerTypeId = Some owner -> Ok selected.FunctionId
                | _ -> Error "MIR031 conformance application has no exact owner implementation"
            | None -> Error "MIR031 conformance application has no concrete implementation"
        | Some _ -> Error "MIR031 conformance application method arity mismatch"

    let internal materializeApplicationsWithWork
        (checkWork: unit -> unit)
        (builtins: BuiltinTypes)
        concreteOnly
        (body: UncheckedMir)
        : MirTypeDefinition list =
        let templates: Map<TypeId, MirTypeTemplate> =
            body.TypeTemplates
            |> mapWithWork checkWork (fun template -> template.Definition.TypeId, template)

        let applications =
            body.TypeApplications
            |> mapWithWork checkWork (fun application -> application.TypeId, application)

        let applicationsByKey =
            body.TypeApplications
            |> mapWithWork checkWork (fun application ->
                (application.TemplateTypeId, application.Arguments), application)

        let fixedArrays =
            body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array)

        let fixedArraysByKey =
            body.FixedArrays
            |> mapWithWork checkWork (fun array -> (array.ElementTypeId, array.Length), array.TypeId)

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun constructor -> constructor.TypeId, constructor)

        let callables =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofSeq

        let callablesByKey =
            callables
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, contract) -> contract, typeId)

        let tuples =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofSeq

        let tuplesByKey =
            tuples
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, elements) -> elements, typeId)

        let substitute =
            substituteStructuralType
                checkWork
                applications
                applicationsByKey
                constructors
                fixedArrays
                fixedArraysByKey
                callables
                callablesByKey
                tuples
                tuplesByKey
                body.Interfaces
                body.Conformances
                (body.Types
                 |> List.map (fun definition -> definition.TypeId, definition)
                 |> Map.ofList)

        body.TypeApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            checkWork ()

            let builtin =
                if application.TemplateTypeId = builtins.Box && application.Arguments.Length = 1 then
                    Some("Box", MirBox application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.View && application.Arguments.Length = 1 then
                    Some("View", MirView application.Arguments.Head, false)
                elif
                    application.TemplateTypeId = builtins.MutView
                    && application.Arguments.Length = 1
                then
                    Some("MutView", MirMutView application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Span && application.Arguments.Length = 1 then
                    Some("Span", MirSpan application.Arguments.Head, false)
                elif
                    application.TemplateTypeId = builtins.MutableSpan
                    && application.Arguments.Length = 1
                then
                    Some("MutableSpan", MirMutableSpan application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.List && application.Arguments.Length = 1 then
                    Some("List", MirList application.Arguments.Head, true)
                elif
                    application.TemplateTypeId = builtins.SmallListIterator
                    && application.Arguments.Length = 1
                then
                    Some("<SmallList.IntoIter>", MirSmallListIterator application.Arguments.Head, true)
                elif
                    application.TemplateTypeId = builtins.OwnedArray
                    && application.Arguments.Length = 1
                then
                    Some("OwnedArray", MirOwnedArray application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Shared && application.Arguments.Length = 1 then
                    Some("Shared", MirShared application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Weak && application.Arguments.Length = 1 then
                    Some("Weak", MirWeak application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Atomic && application.Arguments.Length = 1 then
                    Some("Atomic", MirAtomic application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Ptr && application.Arguments.Length = 1 then
                    Some("Ptr", MirRawPointer(ReadPointer, application.Arguments.Head), false)
                elif application.TemplateTypeId = builtins.MutPtr && application.Arguments.Length = 1 then
                    Some("MutPtr", MirRawPointer(MutablePointer, application.Arguments.Head), false)
                elif
                    application.TemplateTypeId = builtins.NullablePtr
                    && application.Arguments.Length = 1
                then
                    Some("NullablePtr", MirRawPointer(NullableReadPointer, application.Arguments.Head), false)
                elif
                    application.TemplateTypeId = builtins.NullableMutPtr
                    && application.Arguments.Length = 1
                then
                    Some("NullableMutPtr", MirRawPointer(NullableMutablePointer, application.Arguments.Head), false)
                elif application.TemplateTypeId = builtins.Out && application.Arguments.Length = 1 then
                    Some("Out", MirRawPointer(OutValue, application.Arguments.Head), true)
                elif application.TemplateTypeId = builtins.OutPtr && application.Arguments.Length = 1 then
                    Some("OutPtr", MirRawPointer(OutPointer, application.Arguments.Head), true)
                elif application.TemplateTypeId = builtins.Uninit && application.Arguments.Length = 1 then
                    Some("Uninit", MirRawPointer(Uninitialized, application.Arguments.Head), true)
                elif
                    application.TemplateTypeId = builtins.SmallList
                    && application.Arguments.Length = 2
                then
                    body.FixedArrays
                    |> List.tryFind (fun array -> array.TypeId = application.Arguments[1])
                    |> Option.map (fun storage ->
                        "SmallList", MirSmallList(application.Arguments[0], storage.TypeId, storage.Length), true)
                else
                    None

            if builtin.IsSome then
                let name, kind, moveOnly = builtin.Value

                Some
                    { TypeId = application.TypeId
                      Name = name
                      Kind = kind
                      Representation = None
                      MoveOnlyRoot = moveOnly
                      MustDropRoot =
                        match kind with
                        | MirShared _
                        | MirWeak _ -> true
                        | _ -> false
                      NoSendRoot = false
                      NoSuspendRoot = false
                      Fields = []
                      Cases = [] }
            else
                templates
                |> Map.tryFind application.TemplateTypeId
                |> Option.bind (fun template ->
                    let fields =
                        Seq.append
                            template.Definition.Fields
                            (template.Definition.Cases
                             |> Seq.collect (fun case ->
                                 checkWork ()
                                 case.Fields))
                        |> Seq.map (fun field ->
                            checkWork ()
                            field.FieldId)
                        |> Set.ofSeq

                    let cases =
                        template.Definition.Cases
                        |> Seq.map (fun case ->
                            checkWork ()
                            case.CaseId)
                        |> Set.ofSeq

                    let fieldIds = application.FieldIds |> mapWithWork checkWork id
                    let caseIds = application.CaseIds |> mapWithWork checkWork id

                    if
                        application.Arguments.Length <> template.Parameters.Length
                        || fieldIds.Count <> fields.Count
                        || caseIds.Count <> cases.Count
                        || (fields |> Set.exists (fieldIds.ContainsKey >> not))
                        || (cases |> Set.exists (caseIds.ContainsKey >> not))
                    then
                        None
                    else
                        let substitution =
                            Seq.zip template.Parameters application.Arguments
                            |> mapWithWork checkWork (fun (parameter, argument) -> parameter.TypeId, argument)

                        let lowerField (field: MirFieldDefinition) =
                            checkWork ()

                            { field with
                                FieldId = fieldIds[field.FieldId]
                                Type = substitute substitution field.Type }

                        let kind =
                            match template.Definition.Kind with
                            | MirTuple elements -> MirTuple(elements |> List.map (substitute substitution))
                            | MirOpaque payload -> MirOpaque(substitute substitution payload)
                            | MirBox payload -> MirBox(substitute substitution payload)
                            | MirView payload -> MirView(substitute substitution payload)
                            | MirMutView payload -> MirMutView(substitute substitution payload)
                            | MirSpan payload -> MirSpan(substitute substitution payload)
                            | MirMutableSpan payload -> MirMutableSpan(substitute substitution payload)
                            | MirList payload -> MirList(substitute substitution payload)
                            | MirSmallList(payload, storage, capacity) ->
                                MirSmallList(
                                    substitute substitution payload,
                                    substitute substitution storage,
                                    capacity
                                )
                            | MirOwnedArray payload -> MirOwnedArray(substitute substitution payload)
                            | MirShared payload -> MirShared(substitute substitution payload)
                            | MirWeak payload -> MirWeak(substitute substitution payload)
                            | MirAtomic payload -> MirAtomic(substitute substitution payload)
                            | MirRawPointer(pointerKind, payload) ->
                                MirRawPointer(pointerKind, substitute substitution payload)
                            | MirCFunctionPointer(convention, parameters, result) ->
                                MirCFunctionPointer(
                                    convention,
                                    parameters |> List.map (substitute substitution),
                                    substitute substitution result
                                )
                            | MirCallable contract ->
                                MirCallable
                                    { contract with
                                        ParameterTypes = contract.ParameterTypes |> List.map (substitute substitution)
                                        ResultType = substitute substitution contract.ResultType
                                        FailureType = contract.FailureType |> Option.map (substitute substitution) }
                            | kind -> kind

                        let definition =
                            { template.Definition with
                                TypeId = application.TypeId
                                Kind = kind
                                Fields = template.Definition.Fields |> List.map lowerField
                                Cases =
                                    template.Definition.Cases
                                    |> List.map (fun case ->
                                        checkWork ()

                                        { case with
                                            CaseId = caseIds[case.CaseId]
                                            Fields = case.Fields |> List.map lowerField }) }

                        match definition.Kind with
                        | MirCallable contract ->
                            { definition with
                                MoveOnlyRoot = contract.Invocation = Take }
                        | _ -> definition
                        |> Some))

    let internal materializeApplications builtins concreteOnly body =
        materializeApplicationsWithWork ignore builtins concreteOnly body

    let internal materializeFunctionsWithWork (checkWork: unit -> unit) builtins concreteOnly (body: UncheckedMir) =
        let typeApplications =
            body.TypeApplications
            |> mapWithWork checkWork (fun application -> application.TypeId, application)

        let typeApplicationsByKey =
            body.TypeApplications
            |> mapWithWork checkWork (fun application ->
                (application.TemplateTypeId, application.Arguments), application)

        let functionTemplates =
            body.FunctionTemplates
            |> mapWithWork checkWork (fun template -> template.Function.FunctionId, template)

        let functionApplications =
            body.FunctionApplications
            |> mapWithWork checkWork (fun application -> application.FunctionId, application)

        let functionApplicationsByKey =
            body.FunctionApplications
            |> mapWithWork checkWork (fun application ->
                (application.TemplateFunctionId, application.Arguments), application)

        let fixedArrays =
            body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array)

        let fixedArraysByKey =
            body.FixedArrays
            |> mapWithWork checkWork (fun array -> (array.ElementTypeId, array.Length), array.TypeId)

        let constructors =
            body.TypeConstructors
            |> mapWithWork checkWork (fun constructor -> constructor.TypeId, constructor)

        let concreteTypes =
            (body.Types
             @ materializeApplicationsWithWork checkWork builtins concreteOnly body)
            |> mapWithWork checkWork (fun definition -> definition.TypeId, definition)

        let fieldOwners =
            seq {
                for definition in Seq.append body.Types (body.TypeTemplates |> Seq.map _.Definition) do
                    checkWork ()

                    for field in definition.Fields do
                        yield field.FieldId, definition.TypeId

                    for case in definition.Cases do
                        checkWork ()

                        for field in case.Fields do
                            yield field.FieldId, definition.TypeId

                for application in body.TypeApplications do
                    checkWork ()

                    for _, field in application.FieldIds do
                        yield field, application.TypeId
            }
            |> mapWithWork checkWork id

        let callables =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofSeq

        let callablesByKey =
            callables
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, contract) -> contract, typeId)

        let tuples =
            body.Types
            |> Seq.choose (fun definition ->
                checkWork ()

                match definition.Kind with
                | MirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofSeq

        let tuplesByKey =
            tuples
            |> Map.toSeq
            |> mapWithWork checkWork (fun (typeId, elements) -> elements, typeId)

        let substituteType =
            substituteStructuralType
                checkWork
                typeApplications
                typeApplicationsByKey
                constructors
                fixedArrays
                fixedArraysByKey
                callables
                callablesByKey
                tuples
                tuplesByKey
                body.Interfaces
                body.Conformances
                (body.Types
                 |> List.map (fun definition -> definition.TypeId, definition)
                 |> Map.ofList)

        let dispositionCopyCore =
            OwnershipObligations.isDispositionCopy
                (fun typeId ->
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.AllocError
                    || (FfiBinding.tryScalar builtins typeId |> Option.isSome))
                (fun typeId ->
                    match Map.tryFind typeId concreteTypes with
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ }
                    | Some { Kind = MirErasedInterface _ } -> Some DispositionStorageOwner
                    | Some { Kind = MirSmallList(payload, _, _) } ->
                        Some(DispositionAggregate(false, false, [ payload ]))
                    | Some definition ->
                        Some(
                            DispositionAggregate(
                                definition.MoveOnlyRoot,
                                definition.MustDropRoot,
                                (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                |> List.map _.Type
                            )
                        )
                    | None ->
                        Map.tryFind typeId fixedArrays
                        |> Option.map (fun array -> DispositionFixedArray(array.Length, array.ElementTypeId)))

        let dispositionCopy _ typeId = dispositionCopyCore typeId

        let intrinsicCleanup typeId =
            match Map.tryFind typeId concreteTypes with
            | Some { Kind = MirList _ }
            | Some { Kind = MirOwnedArray _ } -> Some MirListDischargeRemaining
            | Some { Kind = MirSmallList _ } -> Some MirSmallListDischargeRemaining
            | Some { Kind = MirShared _ } -> Some MirSharedRelease
            | Some { Kind = MirWeak _ } -> Some MirWeakRelease
            | Some { Kind = MirSmallListIterator _ } -> Some MirSmallListDischargeRemaining
            | _ -> None

        let substituteFunction substitution functionId =
            match Map.tryFind functionId functionApplications with
            | None ->
                match Map.tryFind functionId functionTemplates with
                | Some template ->
                    let arguments =
                        template.Parameters
                        |> List.map (fun parameter -> substituteType substitution parameter.TypeId)

                    functionApplicationsByKey
                    |> Map.tryFind (functionId, arguments)
                    |> Option.map _.FunctionId
                    |> Option.defaultValue functionId
                | None ->
                    functionApplicationsByKey
                    |> Map.toSeq
                    |> Seq.choose (fun ((template, _), application) ->
                        checkWork ()

                        if template = functionId && application.Concrete then
                            Some application.FunctionId
                        else
                            None)
                    |> Seq.distinct
                    |> Seq.tryExactlyOne
                    |> Option.defaultValue functionId
            | Some application ->
                let arguments = application.Arguments |> List.map (substituteType substitution)

                functionApplicationsByKey
                |> Map.tryFind (application.TemplateFunctionId, arguments)
                |> Option.map _.FunctionId
                |> Option.defaultValue functionId

        let rec substituteField originalOwner replacementOwner fieldId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement when
                (original.TemplateTypeId = builtins.View
                 || original.TemplateTypeId = builtins.MutView)
                && original.TemplateTypeId = replacement.TemplateTypeId
                && original.Arguments.Length = 1
                && replacement.Arguments.Length = 1
                ->
                substituteField original.Arguments.Head replacement.Arguments.Head fieldId
            | Some original, Some replacement ->
                original.FieldIds
                |> List.tryFind (snd >> (=) fieldId)
                |> Option.bind (fun (templateField, _) ->
                    replacement.FieldIds |> List.tryFind (fst >> (=) templateField))
                |> Option.map snd
                |> Option.defaultValue fieldId
            | _ ->
                match Map.tryFind originalOwner concreteTypes, Map.tryFind replacementOwner concreteTypes with
                | Some { Kind = MirTuple _
                         Fields = originalFields },
                  Some { Kind = MirTuple _
                         Fields = replacementFields } when originalFields.Length = replacementFields.Length ->
                    originalFields
                    |> List.tryFindIndex (fun field -> field.FieldId = fieldId)
                    |> Option.map (fun index -> replacementFields[index].FieldId)
                    |> Option.defaultValue fieldId
                | _ -> fieldId

        let rec substituteCase originalOwner replacementOwner caseId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement when
                (original.TemplateTypeId = builtins.View
                 || original.TemplateTypeId = builtins.MutView)
                && original.TemplateTypeId = replacement.TemplateTypeId
                && original.Arguments.Length = 1
                && replacement.Arguments.Length = 1
                ->
                substituteCase original.Arguments.Head replacement.Arguments.Head caseId
            | Some original, Some replacement ->
                original.CaseIds
                |> List.tryFind (snd >> (=) caseId)
                |> Option.bind (fun (templateCase, _) -> replacement.CaseIds |> List.tryFind (fst >> (=) templateCase))
                |> Option.map snd
                |> Option.defaultValue caseId
            | _ -> caseId

        body.FunctionApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            checkWork ()

            functionTemplates
            |> Map.tryFind application.TemplateFunctionId
            |> Option.bind (fun template ->
                if application.Arguments.Length <> template.Parameters.Length then
                    None
                else
                    let substitution =
                        Seq.zip template.Parameters application.Arguments
                        |> mapWithWork checkWork (fun (parameter, argument) -> parameter.TypeId, argument)

                    let locals = application.LocalIds |> mapWithWork checkWork id

                    let snapshotAliases =
                        template.Function.Blocks
                        |> instructionsWithWork checkWork
                        |> Seq.choose (function
                            | MirSnapshotLocal(destination, ({ Kind = MirLoadLocal source } as operand)) when
                                application.Concrete
                                && not (dispositionCopy Set.empty (substituteType substitution operand.Type))
                                ->
                                Some(destination, source)
                            | _ -> None)
                        |> Map.ofSeq

                    let rec alias visiting localId =
                        checkWork ()

                        match Map.tryFind localId snapshotAliases with
                        | Some source when not (Set.contains localId visiting) ->
                            alias (Set.add localId visiting) source
                        | _ -> localId

                    let local localId =
                        Map.tryFind localId locals |> Option.defaultValue localId

                    let rollbackPlace (place: MirRollbackPlace) : MirRollbackPlace =
                        { Root = local place.Root
                          FieldPath =
                            place.FieldPath
                            |> List.map (fun (owner, fieldId) ->
                                checkWork ()
                                let replacement = substituteType substitution owner
                                replacement, substituteField owner replacement fieldId)
                          Type = substituteType substitution place.Type }

                    let rec value (input: MirValue) =
                        checkWork ()
                        let replacementType = substituteType substitution input.Type

                        let kind =
                            match input.Kind with
                            | MirLoadLocal localId -> MirLoadLocal(local (alias Set.empty localId))
                            | MirFunctionAddress target -> MirFunctionAddress(substituteFunction substitution target)
                            | MirTransfer(retires, disarm, transferred) ->
                                MirTransfer(retires, disarm, value transferred)
                            | MirPass(index, mode, retires, disarm, passed) ->
                                MirPass(index, mode, retires, disarm, value passed)
                            | MirCall(functionId, arguments) ->
                                MirCall(substituteFunction substitution functionId, arguments |> List.map value)
                            | MirCallableCall(callable, arguments) ->
                                MirCallableCall(value callable, arguments |> List.map value)
                            | MirClosedThunk(functionId, captures, resultType, failureType, cleanup) ->
                                let field field =
                                    Map.tryFind field fieldOwners
                                    |> Option.map (fun owner ->
                                        substituteField owner (substituteType substitution owner) field)
                                    |> Option.defaultValue field

                                let cleanup: MirClosureCleanupPlan =
                                    { Origins =
                                        cleanup.Origins
                                        |> List.map (fun (origin, action) ->
                                            checkWork ()

                                            (match origin with
                                             | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                             | MirCanonicalLocalCleanup(localId, typeId) ->
                                                 MirCanonicalLocalCleanup(
                                                     local localId,
                                                     substituteType substitution typeId
                                                 )
                                             | MirCanonicalFieldCleanup(fieldId, typeId) ->
                                                 MirCanonicalFieldCleanup(
                                                     field fieldId,
                                                     substituteType substitution typeId
                                                 )
                                             | MirCanonicalPlaceCleanup place ->
                                                 MirCanonicalPlaceCleanup(rollbackPlace place)),
                                            match action with
                                            | MirClosureDeferredThunk(target, captures) ->
                                                MirClosureDeferredThunk(
                                                    substituteFunction substitution target,
                                                    captures
                                                    |> List.map (fun (capture, mode, typeId) ->
                                                        checkWork ()
                                                        field capture, mode, substituteType substitution typeId)
                                                )
                                            | MirClosureStaticCleanup(capture, typeId, target) ->
                                                MirClosureStaticCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    substituteFunction substitution target
                                                )
                                            | MirClosureIntrinsicCleanup(capture, typeId, operation) ->
                                                MirClosureIntrinsicCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    operation
                                                )
                                            | MirClosureCallableCleanup(capture, typeId) ->
                                                MirClosureCallableCleanup(
                                                    field capture,
                                                    substituteType substitution typeId
                                                ))
                                      Actions =
                                        cleanup.Actions
                                        |> List.map (function
                                            | MirClosureDeferredThunk(target, captures) ->
                                                MirClosureDeferredThunk(
                                                    substituteFunction substitution target,
                                                    captures
                                                    |> List.map (fun (capture, mode, typeId) ->
                                                        checkWork ()
                                                        field capture, mode, substituteType substitution typeId)
                                                )
                                            | MirClosureStaticCleanup(capture, typeId, target) ->
                                                MirClosureStaticCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    substituteFunction substitution target
                                                )
                                            | MirClosureIntrinsicCleanup(capture, typeId, operation) ->
                                                MirClosureIntrinsicCleanup(
                                                    field capture,
                                                    substituteType substitution typeId,
                                                    operation
                                                )
                                            | MirClosureCallableCleanup(capture, typeId) ->
                                                MirClosureCallableCleanup(
                                                    field capture,
                                                    substituteType substitution typeId
                                                ))
                                      Reclaims =
                                        cleanup.Reclaims
                                        |> List.map (fun (capture, typeId) ->
                                            checkWork ()
                                            field capture, substituteType substitution typeId) }

                                MirClosedThunk(
                                    substituteFunction substitution functionId,
                                    captures
                                    |> List.map (fun (field, capture) ->
                                        checkWork ()

                                        let replacement =
                                            Map.tryFind field fieldOwners
                                            |> Option.map (fun owner ->
                                                substituteField owner (substituteType substitution owner) field)
                                            |> Option.defaultValue field

                                        replacement, value capture),
                                    substituteType substitution resultType,
                                    failureType |> Option.map (substituteType substitution),
                                    cleanup
                                )
                            | MirInterfaceCall(subject, interfaceId, functionId, arguments, interfaceArguments) ->
                                MirInterfaceCall(
                                    substituteType substitution subject,
                                    interfaceId,
                                    substituteFunction substitution functionId,
                                    arguments |> List.map value,
                                    interfaceArguments |> List.map (substituteType substitution)
                                )
                            | MirUnary(MirRetainedCallbackFinish target, operand) ->
                                MirUnary(
                                    MirRetainedCallbackFinish(substituteFunction substitution target),
                                    value operand
                                )
                            | MirUnary(MirProcessArgumentCount target, operand) ->
                                MirUnary(
                                    MirProcessArgumentCount(substituteFunction substitution target),
                                    value operand
                                )
                            | MirUnary(MirProcessArgument target, operand) ->
                                MirUnary(MirProcessArgument(substituteFunction substitution target), value operand)
                            | MirUnary(operation, operand) -> MirUnary(operation, value operand)
                            | MirBinary(left, MirScopeSpawn target, right) ->
                                MirBinary(
                                    value left,
                                    MirScopeSpawn(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, MirRetainedCallbackStart target, right) ->
                                MirBinary(
                                    value left,
                                    MirRetainedCallbackStart(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, MirStructuredChildStart target, right) ->
                                MirBinary(
                                    value left,
                                    MirStructuredChildStart(substituteFunction substitution target),
                                    value right
                                )
                            | MirBinary(left, operation, right) -> MirBinary(value left, operation, value right)
                            | MirAtomicOperation(operation, plan, arguments) ->
                                MirAtomicOperation(operation, plan, arguments |> List.map value)
                            | MirStructuredCallbackScope(target, arguments) ->
                                MirStructuredCallbackScope(
                                    substituteFunction substitution target,
                                    arguments |> List.map value
                                )
                            | MirProduct(typeId, fields) ->
                                let owner = substituteType substitution typeId

                                MirProduct(
                                    owner,
                                    fields
                                    |> List.map (fun (fieldId, fieldValue) ->
                                        checkWork ()
                                        substituteField typeId owner fieldId, value fieldValue)
                                )
                            | MirFixedArrayValue values -> MirFixedArrayValue(values |> List.map value)
                            | MirFixedArrayRepeat(item, length) -> MirFixedArrayRepeat(value item, length)
                            | MirField(receiver, fieldId) ->
                                let replacement = value receiver
                                MirField(replacement, substituteField receiver.Type replacement.Type fieldId)
                            | MirSumCase(typeId, caseId, payload) ->
                                let owner = substituteType substitution typeId
                                MirSumCase(owner, substituteCase typeId owner caseId, payload |> List.map value)
                            | MirCaseTest(receiver, caseId) ->
                                let replacement = value receiver
                                MirCaseTest(replacement, substituteCase receiver.Type replacement.Type caseId)
                            | MirCasePayload(receiver, caseId, fieldId) ->
                                let replacement = value receiver

                                MirCasePayload(
                                    replacement,
                                    substituteCase receiver.Type replacement.Type caseId,
                                    substituteField receiver.Type replacement.Type fieldId
                                )
                            | MirOpaquePack(implementer, packed) ->
                                MirOpaquePack(substituteType substitution implementer, value packed)
                            | MirErasedPack(implementer, interfaceId, packed) ->
                                MirErasedPack(substituteType substitution implementer, interfaceId, value packed)
                            | MirAwait awaited -> MirAwait(value awaited)
                            | constant -> constant

                        { Kind = kind; Type = replacementType }

                    let instruction =
                        let cleanupAction =
                            function
                            | MirDeferredThunk(target, captures) ->
                                MirDeferredThunk(
                                    substituteFunction substitution target,
                                    captures
                                    |> List.map (fun (localId, mode, typeId, disarm) ->
                                        checkWork ()
                                        local localId, mode, substituteType substitution typeId, disarm)
                                )
                            | MirStaticCleanup(owner, ownerType, target) ->
                                MirStaticCleanup(
                                    local owner,
                                    substituteType substitution ownerType,
                                    substituteFunction substitution target
                                )
                            | MirIntrinsicCleanup(owner, ownerType, operation) ->
                                MirIntrinsicCleanup(local owner, substituteType substitution ownerType, operation)
                            | MirCallableCleanup(owner, ownerType) ->
                                MirCallableCleanup(local owner, substituteType substitution ownerType)
                            | MirStaticPlaceCleanup(place, target) ->
                                MirStaticPlaceCleanup(rollbackPlace place, substituteFunction substitution target)
                            | MirIntrinsicPlaceCleanup(place, operation) ->
                                MirIntrinsicPlaceCleanup(rollbackPlace place, operation)
                            | MirCallablePlaceCleanup place -> MirCallablePlaceCleanup(rollbackPlace place)

                        function
                        | MirDeclareLocal(localId, _, _) when snapshotAliases.ContainsKey localId ->
                            MirEvaluate
                                { Kind = MirUnitConstant
                                  Type = builtins.Unit }
                        | MirDeclareLocal(localId, mutable', typeId) ->
                            MirDeclareLocal(local localId, mutable', substituteType substitution typeId)
                        | MirSnapshotLocal(localId, _) when snapshotAliases.ContainsKey localId ->
                            MirEvaluate
                                { Kind = MirUnitConstant
                                  Type = builtins.Unit }
                        | MirSnapshotLocal(localId, stored) ->
                            let stored = value stored
                            MirSnapshotLocal(local localId, stored)
                        | MirStoreLocal(localId, stored) -> MirStoreLocal(local localId, value stored)
                        | MirStoreField(localId, path, stored) ->
                            MirStoreField(
                                local localId,
                                path
                                |> List.map (fun (owner, field) ->
                                    checkWork ()
                                    let replacement = substituteType substitution owner
                                    replacement, substituteField owner replacement field),
                                value stored
                            )
                        | MirEvaluate evaluated -> MirEvaluate(value evaluated)
                        | MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirDeferredThunk(
                                    substituteFunction substitution target,
                                    captures
                                    |> List.map (fun (localId, mode, typeId, disarm) ->
                                        checkWork ()
                                        local localId, mode, substituteType substitution typeId, disarm)
                                )
                            )
                        | MirRegisterCleanup(cleanupId, MirStaticCleanup(owner, ownerType, target)) ->
                            let ownerType = substituteType substitution ownerType

                            let action =
                                intrinsicCleanup ownerType
                                |> Option.map (fun operation ->
                                    MirIntrinsicCleanup(local owner, ownerType, operation))
                                |> Option.defaultValue (
                                    MirStaticCleanup(local owner, ownerType, substituteFunction substitution target)
                                )

                            MirRegisterCleanup(cleanupId, action)
                        | MirRegisterCleanup(cleanupId, MirIntrinsicCleanup(owner, ownerType, operation)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirIntrinsicCleanup(local owner, substituteType substitution ownerType, operation)
                            )
                        | MirRegisterCleanup(cleanupId, MirCallableCleanup(owner, ownerType)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirCallableCleanup(local owner, substituteType substitution ownerType)
                            )
                        | MirRegisterCleanup(cleanupId, (MirStaticPlaceCleanup _ as action))
                        | MirRegisterCleanup(cleanupId, (MirIntrinsicPlaceCleanup _ as action))
                        | MirRegisterCleanup(cleanupId, (MirCallablePlaceCleanup _ as action)) ->
                            MirRegisterCleanup(cleanupId, cleanupAction action)
                        | MirRunCleanups cleanupIds -> MirRunCleanups cleanupIds
                        | MirRetireLocal(localId, typeId) ->
                            MirRetireLocal(local localId, substituteType substitution typeId)
                        | MirStorageReclaim(localId, typeId) ->
                            MirStorageReclaim(local localId, substituteType substitution typeId)
                        | MirCancellationSnapshot(kind, origins, actions, reclaimOrigins, reclaims) ->
                            MirCancellationSnapshot(
                                kind,
                                origins
                                |> List.map (fun (origin, action) ->
                                    checkWork ()

                                    (match origin with
                                     | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                     | MirCanonicalLocalCleanup(localId, typeId) ->
                                         MirCanonicalLocalCleanup(local localId, substituteType substitution typeId)
                                     | MirCanonicalFieldCleanup(fieldId, typeId) ->
                                         MirCanonicalFieldCleanup(fieldId, substituteType substitution typeId)
                                     | MirCanonicalPlaceCleanup place ->
                                         MirCanonicalPlaceCleanup(rollbackPlace place)),
                                    cleanupAction action),
                                actions |> List.map cleanupAction,
                                reclaimOrigins |> List.map rollbackPlace,
                                reclaims |> List.map rollbackPlace
                            )
                        | MirSuspendPoint(point, invoke, locals, pending, cancellation, invokeCancellation) ->
                            let plan plan =
                                { Origins =
                                    plan.Origins
                                    |> List.map (fun (origin, action) ->
                                        checkWork ()

                                        (match origin with
                                         | MirRegisteredCleanup cleanupId -> MirRegisteredCleanup cleanupId
                                         | MirCanonicalLocalCleanup(localId, typeId) ->
                                             MirCanonicalLocalCleanup(
                                                 local localId,
                                                 substituteType substitution typeId
                                             )
                                         | MirCanonicalFieldCleanup(fieldId, typeId) ->
                                             MirCanonicalFieldCleanup(fieldId, substituteType substitution typeId)
                                         | MirCanonicalPlaceCleanup place ->
                                             MirCanonicalPlaceCleanup(rollbackPlace place)),
                                        cleanupAction action)
                                  Actions = plan.Actions |> List.map cleanupAction
                                  ReclaimOrigins = plan.ReclaimOrigins |> List.map rollbackPlace
                                  Reclaims = plan.Reclaims |> List.map rollbackPlace }

                            MirSuspendPoint(
                                point,
                                invoke,
                                locals |> List.map local,
                                pending |> List.map local,
                                plan cancellation,
                                invokeCancellation |> Option.map plan
                            )

                    let terminator =
                        function
                        | MirReturn returned -> MirReturn(value returned)
                        | MirFail failed -> MirFail(value failed)
                        | MirInvoke(target, arguments, success, failure) ->
                            MirInvoke(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirInvokeNoPanic(target, arguments, success) ->
                            MirInvokeNoPanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success
                            )
                        | MirInvokePanic(target, arguments, success, panic) ->
                            MirInvokePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                panic
                            )
                        | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                            MirInvokeFailurePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure,
                                panic
                            )
                        | MirInterfaceInvoke(subject,
                                             interfaceId,
                                             target,
                                             arguments,
                                             success,
                                             failure,
                                             interfaceArguments) ->
                            MirInterfaceInvoke(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                failure,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirInterfaceInvokeNoPanic(subject,
                                                    interfaceId,
                                                    target,
                                                    arguments,
                                                    success,
                                                    interfaceArguments) ->
                            MirInterfaceInvokeNoPanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirInterfaceInvokePanic(subject,
                                                  interfaceId,
                                                  target,
                                                  arguments,
                                                  success,
                                                  panic,
                                                  interfaceArguments) ->
                            MirInterfaceInvokePanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                panic,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirInterfaceInvokeFailurePanic(subject,
                                                         interfaceId,
                                                         target,
                                                         arguments,
                                                         success,
                                                         failure,
                                                         panic,
                                                         interfaceArguments) ->
                            MirInterfaceInvokeFailurePanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                failure,
                                panic,
                                interfaceArguments |> List.map (substituteType substitution)
                            )
                        | MirBoxCreate(payloadType, boxType, arguments, success, failure, initialization) ->
                            MirBoxCreate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure,
                                initialization
                                |> Option.map (fun plan ->
                                    { plan with
                                        Initializer = substituteFunction substitution plan.Initializer })
                            )
                        | MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure, initialization) ->
                            MirSystemBoxAllocate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure,
                                initialization
                                |> Option.map (fun plan ->
                                    { plan with
                                        Initializer = substituteFunction substitution plan.Initializer })
                            )
                        | MirListReserve(receiver, additional, success, failure) ->
                            MirListReserve(value receiver, value additional, success, failure)
                        | MirSystemListReserve(receiver, additional, success, failure) ->
                            MirSystemListReserve(value receiver, value additional, success, failure)
                        | MirSmallListAdd(receiver, added, success, failure) ->
                            MirSmallListAdd(value receiver, value added, success, failure)
                        | MirSmallListSet(receiver, index, replacement, success, failure) ->
                            MirSmallListSet(value receiver, value index, value replacement, success, failure)
                        | MirCheckedBinary(left, operation, right, resultType, success, panic) ->
                            MirCheckedBinary(
                                value left,
                                operation,
                                value right,
                                substituteType substitution resultType,
                                success,
                                panic
                            )
                        | MirCheckedRefCount(operation, operand, resultType, success, panic) ->
                            MirCheckedRefCount(
                                operation,
                                value operand,
                                substituteType substitution resultType,
                                success,
                                panic
                            )
                        | MirTryResult(result, okCase, success, errorCase, failure) ->
                            let replacement = value result

                            MirTryResult(
                                replacement,
                                substituteCase result.Type replacement.Type okCase,
                                success,
                                substituteCase result.Type replacement.Type errorCase,
                                failure
                            )
                        | MirCallableInvoke(callable, arguments, success, failure, panic) ->
                            MirCallableInvoke(value callable, arguments |> List.map value, success, failure, panic)
                        | MirBranch(condition, yes, no) -> MirBranch(value condition, yes, no)
                        | other -> other

                    let runtimeHostRoles =
                        template.Function.RuntimeHostRoles
                        |> Option.map (fun roles ->
                            let configType = substituteType substitution roles.ConfigType

                            let configRepresentationType =
                                substituteType substitution roles.ConfigRepresentationType

                            let runErrorType = substituteType substitution roles.RunErrorType
                            let capacityErrorType = substituteType substitution roles.CapacityErrorType

                            { ConfigType = configType
                              ConfigRepresentationType = configRepresentationType
                              ConfigRepresentationField =
                                substituteField roles.ConfigType configType roles.ConfigRepresentationField
                              WorkerCountField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.WorkerCountField
                              QueueCapacityField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.QueueCapacityField
                              FrameCapacityField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.FrameCapacityField
                              FrameBytesField =
                                substituteField
                                    roles.ConfigRepresentationType
                                    configRepresentationType
                                    roles.FrameBytesField
                              RunErrorType = runErrorType
                              StartErrorCase = substituteCase roles.RunErrorType runErrorType roles.StartErrorCase
                              StartErrorField = substituteField roles.RunErrorType runErrorType roles.StartErrorField
                              BodyErrorCase = substituteCase roles.RunErrorType runErrorType roles.BodyErrorCase
                              BodyErrorField = substituteField roles.RunErrorType runErrorType roles.BodyErrorField
                              CapacityErrorCase =
                                substituteCase roles.RunErrorType runErrorType roles.CapacityErrorCase
                              CapacityErrorField =
                                substituteField roles.RunErrorType runErrorType roles.CapacityErrorField
                              PanicErrorCase = substituteCase roles.RunErrorType runErrorType roles.PanicErrorCase
                              PanicErrorField = substituteField roles.RunErrorType runErrorType roles.PanicErrorField
                              CapacityErrorType = capacityErrorType
                              FrameSlotsExhaustedCase =
                                substituteCase
                                    roles.CapacityErrorType
                                    capacityErrorType
                                    roles.FrameSlotsExhaustedCase
                              FrameTooLargeCase =
                                substituteCase roles.CapacityErrorType capacityErrorType roles.FrameTooLargeCase })

                    let materialized: MirFunction =
                        { FunctionId = application.FunctionId
                          BodyId = application.BodyId
                          OwnerTypeId = template.Function.OwnerTypeId |> Option.map (substituteType substitution)
                          HasReceiver = template.Function.HasReceiver
                          IsCleanup = template.Function.IsCleanup
                          UnsafeCallerObligation = template.Function.UnsafeCallerObligation
                          Pure = template.Function.Pure
                          NoAlloc = template.Function.NoAlloc
                          NonBlocking = template.Function.NonBlocking
                          Effects = template.Function.Effects
                          Blocking = template.Function.Blocking
                          CompilerPrimitive = template.Function.CompilerPrimitive
                          ConcurrencyPrimitive = template.Function.ConcurrencyPrimitive
                          RuntimeHostRoles = runtimeHostRoles
                          RuntimeLinkRole = template.Function.RuntimeLinkRole
                          Execution = template.Function.Execution
                          PublishedExecution = template.Function.PublishedExecution
                          Frame = None
                          Relations = template.Function.Relations
                          AccessSummary = template.Function.AccessSummary
                          Parameters =
                            template.Function.Parameters
                            |> List.map (fun parameter ->
                                checkWork ()

                                { LocalId = local parameter.LocalId
                                  Role = parameter.Role
                                  Mode = parameter.Mode
                                  Type = substituteType substitution parameter.Type })
                          TakeFailureDispositions =
                            template.Function.TakeFailureDispositions
                            |> List.filter (fun (index, _) ->
                                template.Function.Parameters
                                |> List.tryItem index
                                |> Option.exists (fun parameter ->
                                    parameter.Mode = Take
                                    && not (dispositionCopy Set.empty (substituteType substitution parameter.Type))))
                            |> List.map (fun (index, dispositions) ->
                                checkWork ()

                                index,
                                dispositions
                                |> List.map (function
                                    | Transferred typeId -> Transferred(substituteType substitution typeId)
                                    | EnvironmentDischarged typeId ->
                                        EnvironmentDischarged(substituteType substitution typeId)
                                    | Discharged target -> Discharged(substituteFunction substitution target)
                                    | Committed target -> Committed(substituteFunction substitution target)
                                    | Invoked typeId -> Invoked(substituteType substitution typeId)
                                    | Returned -> Returned))
                          ResultType = substituteType substitution template.Function.ResultType
                          FailureType = template.Function.FailureType |> Option.map (substituteType substitution)
                          Blocks =
                            template.Function.Blocks
                            |> List.map (fun block ->
                                checkWork ()

                                { block with
                                    Instructions =
                                        block.Instructions
                                        |> List.map (fun item ->
                                            checkWork ()
                                            instruction item)
                                    Terminator =
                                        block.Terminator
                                        |> Option.map (fun item ->
                                            checkWork ()
                                            terminator item) }) }

                    let mutableLocals =
                        materialized.Blocks
                        |> instructionsWithWork checkWork
                        |> Seq.choose (function
                            | MirDeclareLocal(local, true, _) -> Some local
                            | _ -> None)
                        |> Set.ofSeq

                    let inferred =
                        if not (RelationDescriptor.relations materialized.Relations).IsEmpty then
                            None
                        else
                            inferWithWork
                                checkWork
                                builtins
                                concreteTypes
                                (body.FixedArrays |> mapWithWork checkWork (fun array -> array.TypeId, array))
                                mutableLocals
                                (fun _ -> None)
                                false
                                materialized
                            |> Option.bind (RelationDescriptor.create >> Result.toOption)

                    inferred
                    |> Option.map (fun relations ->
                        { materialized with
                            Relations = relations })
                    |> Option.defaultValue materialized
                    |> Some))

    let internal materializeFunctions builtins concreteOnly body =
        materializeFunctionsWithWork ignore builtins concreteOnly body


    let applicationSignatures
        checkWork
        (catalog: MirSubstitutionCatalog)
        (body: UncheckedMir)
        (functionTemplatesById: Map<FunctionId, MirFunctionTemplate>)
        =
        let substituteType = substituteWithCatalog checkWork catalog

        body.FunctionApplications
        |> List.choose (fun application ->
            Map.tryFind application.TemplateFunctionId functionTemplatesById
            |> Option.bind (fun template ->
                if template.Parameters.Length <> application.Arguments.Length then
                    None
                else
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    Some(
                        application.FunctionId,
                        (template.Function.Parameters |> List.map _.Mode,
                         template.Function.Parameters |> List.map (_.Type >> substituteType substitution),
                         substituteType substitution template.Function.ResultType,
                         template.Function.FailureType |> Option.map (substituteType substitution))
                    )))
