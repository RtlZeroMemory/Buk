// What this file is:
// ProjectionClosure completes public and private executable reachability.
// What it does:
// Runs the bounded generic worklists and assembles one projection input plus emitted-symbol map.
// Why and how:
// Source preparation follows the original type-demand order through declaration/body projection; completed identities are frozen before stable-key closure work. Mutable relation/closure state belongs to this one request.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionClosure =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex
    open ProjectionIndexVerify
    open ProjectionConformanceVerify
    open ProjectionCompanions

    let projectBoundModule
        package
        cohort
        builtins
        externalDeclarations
        externalGenerics
        externalRelations
        externalTypeApplications
        (panicFunctions: Set<FunctionId>)
        (trapFunctions: Set<FunctionId>)
        (hirProgram: HirProgram)
        (boundModule: BoundModule)
        targets
        tooling
        native
        =
        ProjectionSourceIndex.prepare package builtins externalDeclarations externalGenerics hirProgram boundModule
        |> Result.bind (fun source ->
            let prefix = ProjectionSourceIndex.aliasPrefix source.Prefixes
            let typeKeys = source.TypeKeys
            let externalDeclarationKeys = source.ExternalDeclarationKeys
            let importedFunctions = source.ImportedFunctions
            let foreignFunctionTypes = source.ForeignFunctionTypes
            let callableTypes = source.CallableTypes
            let tupleTypes = source.TupleTypes
            let builtinTypes = source.BuiltinTypes
            let applications = source.Applications
            let constructors = source.Constructors
            let typeDefinitions = source.TypeDefinitions
            let projectedTypeDefinitionIds = source.ProjectedTypeDefinitionIds
            let interfaceKeys = source.InterfaceKeys
            let projectedFunctions = source.ProjectedFunctions
            let functionKeys = source.FunctionKeys
            let emittedSymbols = source.EmittedSymbols
            let applicationContracts = source.ApplicationContracts
            let localApplicationsByKey = source.LocalApplicationsByKey
            let resolveType = ProjectionSourceIndex.resolveType source
            let stable = key

            let relationSummaries = Dictionary<ContentHash, RelationSummary>()

            let relationHash = ProjectionDeclarations.relationHash relationSummaries

            let typeDeclaration =
                ProjectionDeclarations.typeDeclaration source boundModule externalDeclarations relationSummaries

            let mutable genericCapsules = Map.empty<FunctionId, GenericCapsule>

            let statementFacts = ProjectionGenericBody.statementFacts

            let templatesById =
                boundModule.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template)
                |> Map.ofList

            let applicationTemplates =
                boundModule.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                |> Map.ofList

            let templateFunctionId functionId =
                Map.tryFind functionId applicationTemplates |> Option.defaultValue functionId

            let compileGenericDefinition =
                ProjectionGenericBody.compileGenericDefinition
                    source
                    builtins
                    hirProgram
                    panicFunctions
                    trapFunctions
                    relationSummaries

            let exportedTypeIds =
                [ yield! builtinTypes |> List.map fst
                  yield! boundModule.Types |> List.filter _.Exported |> List.map _.TypeId
                  yield!
                      boundModule.TypeTemplates
                      |> List.filter _.Definition.Exported
                      |> List.map _.Definition.TypeId ]
                |> Set.ofList

            let rec nominalTypeId typeId =
                match Map.tryFind typeId constructors, Map.tryFind typeId applications with
                | Some constructor, _ -> nominalTypeId constructor.TemplateTypeId
                | None, Some application -> nominalTypeId application.TemplateTypeId
                | None, None -> typeId

            let exportedInterfaceIds =
                boundModule.Interfaces
                |> List.filter _.Exported
                |> List.map _.InterfaceId
                |> Set.ofList

            let publicConformanceMethods =
                boundModule.Conformances
                |> List.filter (fun conformance ->
                    exportedInterfaceIds.Contains conformance.InterfaceId
                    && exportedTypeIds.Contains(nominalTypeId conformance.TargetTypeId))
                |> List.collect _.MethodBindings
                |> List.map (_.Target >> templateFunctionId)
                |> Set.ofList

            let publicInterfaceDefaults =
                boundModule.Interfaces
                |> List.filter _.Exported
                |> List.collect _.Methods
                |> List.choose _.DefaultImplementation
                |> Set.ofList

            let publicGenericRoots =
                boundModule.FunctionTemplates
                |> List.filter (fun template ->
                    template.Function.Exported
                    || (template.Function.OwnerTypeId
                        |> Option.exists (nominalTypeId >> exportedTypeIds.Contains))
                    || publicConformanceMethods.Contains template.Function.FunctionId
                    || publicInterfaceDefaults.Contains template.Function.FunctionId)
                |> List.map (fun template -> template.Function.FunctionId)
                |> Set.ofList

            // Directory inherits Iterator.Map. The default stays an imported
            // generic; its local application must still enter a consumer capsule
            // so BKI201 can name the binding.
            let importedConformanceTemplateIds =
                boundModule.FunctionApplications
                |> List.choose (fun application ->
                    if templatesById.ContainsKey application.TemplateFunctionId then
                        None
                    elif
                        boundModule.Conformances
                        |> List.exists (fun conformance ->
                            conformance.MethodBindings
                            |> List.exists (fun binding -> binding.Target = application.FunctionId))
                    then
                        Some application.TemplateFunctionId
                    else
                        None)
                |> Set.ofList

            let nativeThreadRuntimeClosure =
                importedFunctions
                |> List.choose (fun function' ->
                    function'.RuntimeLinkRole
                    |> Option.bind (fun _ -> stable function'.DeclarationKey |> Result.toOption))
                |> List.sortBy StableKey.value

            boundModule.FunctionTemplates
            |> List.map (fun template ->
                let referencedFunctions = HashSet<FunctionId>()
                let referencedTypes = HashSet<TypeId>()
                let visitedTemplates = HashSet<FunctionId>()
                let pendingTemplates = Queue<SemanticFunctionTemplate>()
                pendingTemplates.Enqueue template

                boundModule.Conformances
                |> List.collect _.MethodBindings
                |> List.map _.Target
                |> List.filter (fun target -> templateFunctionId target = template.Function.FunctionId)
                |> List.iter (fun target -> referencedFunctions.Add target |> ignore)

                while pendingTemplates.Count > 0 do
                    let current = pendingTemplates.Dequeue()

                    if visitedTemplates.Add current.Function.FunctionId then
                        let directFunctions = HashSet<FunctionId>()

                        current.Function.Body.Statements
                        |> List.iter (statementFacts directFunctions referencedTypes)

                        for functionId in directFunctions do
                            referencedFunctions.Add functionId |> ignore

                            let templateId = templateFunctionId functionId

                            match Map.tryFind templateId templatesById with
                            | Some nested -> pendingTemplates.Enqueue nested
                            | None -> ()

                let relationInputs =
                    if RelationDescriptor.relations template.Function.Relations |> List.isEmpty then
                        []
                    else
                        [ relationHash template.Function.Relations ]

                let definition = functionKeys[template.Function.FunctionId]

                let definitions =
                    visitedTemplates
                    |> Seq.choose (fun functionId -> Map.tryFind functionId templatesById)
                    |> Seq.distinctBy _.Function.FunctionId
                    |> Seq.map compileGenericDefinition
                    |> Seq.toList
                    |> collect

                let applications =
                    referencedFunctions
                    |> Seq.choose (fun functionId -> Map.tryFind functionId applicationContracts)
                    |> Seq.toList
                    |> List.distinctBy _.ApplicationKey

                definitions
                |> Result.map (fun definitions ->
                    let bodyShape =
                        definitions
                        |> List.find (_.DefinitionKey >> (=) definition)
                        |> _.Body
                        |> encodeGenericHir
                        |> hashText

                    let body =
                        stable $"{StableKey.value definition}/body/{ContentHash.value bodyShape}"
                        |> Result.defaultWith (fun _ -> invalidOp "invalid body key")

                    let capsule =
                        executableGenericCapsule
                            definition
                            body
                            (match template.Function.ConcurrencyPrimitive with
                             | Some RetainedCallbackStart
                             | Some RetainedCallbackFinish
                             | Some StructuredCallbackScope
                             | Some StructuredChildStart -> nativeThreadRuntimeClosure
                             | _ -> [])
                            relationInputs
                            cohort
                            definitions
                            applications

                    genericCapsules <- Map.add template.Function.FunctionId capsule genericCapsules

                    capsule))
            |> collect
            |> Result.bind (fun _ ->
                for templateId in importedConformanceTemplateIds do
                    match Map.tryFind templateId functionKeys with
                    | None -> ()
                    | Some templateKey ->
                        match
                            externalGenerics
                            |> List.tryFind (fun capsule -> capsule.DefinitionKey = templateKey)
                        with
                        | None -> ()
                        | Some external ->
                            let localApplications =
                                boundModule.FunctionApplications
                                |> List.filter (fun application -> application.TemplateFunctionId = templateId)
                                |> List.choose (fun application ->
                                    Map.tryFind application.FunctionId applicationContracts)

                            genericCapsules <-
                                Map.add
                                    templateId
                                    (rehashGenericCapsule
                                        { external with
                                            Cohort = cohort
                                            Applications =
                                                external.Applications @ localApplications
                                                |> List.distinctBy _.ApplicationKey })
                                    genericCapsules

                typeDefinitions
                |> List.map typeDeclaration
                |> collect
                |> Result.bind (fun rawTypeDeclarations ->
                    let declarationEntries = List.zip typeDefinitions rawTypeDeclarations

                    let typeDeclarations =
                        declarationEntries
                        |> List.choose (fun (definition, declaration) ->
                            if projectedTypeDefinitionIds.Contains definition.TypeId then
                                Some declaration
                            else
                                None)

                    let templateDefinitionIds =
                        boundModule.TypeTemplates
                        |> List.map (fun template -> template.Definition.TypeId)
                        |> Set.ofList

                    let closureTypeDeclarations =
                        declarationEntries
                        |> List.groupBy (snd >> _.DeclarationKey)
                        |> List.map (fun (_, entries) ->
                            entries
                            |> List.tryFind (fun (definition, _) ->
                                templateDefinitionIds.Contains definition.TypeId)
                            |> Option.defaultValue entries.Head
                            |> snd)

                    let aliasDeclarations = ProjectionDeclarations.projectAliases source boundModule

                    let constantKey = ProjectionDeclarations.constantKey source

                    let constantDeclarations =
                        ProjectionDeclarations.projectConstants source boundModule

                    let valueDeclarations =
                        ProjectionDeclarations.projectValues
                            source
                            boundModule
                            panicFunctions
                            trapFunctions
                            relationSummaries
                            genericCapsules

                    let valueDeclarations =
                        valueDeclarations
                        |> Result.bind (fun functions ->
                            constantDeclarations |> Result.map (fun constants -> functions @ constants))

                    valueDeclarations
                    |> Result.bind (fun valueDeclarations ->
                        let interfaceDeclarations =
                            ProjectionDeclarations.projectInterfaces source boundModule relationSummaries


                        interfaceDeclarations
                        |> Result.bind (fun interfaceDeclarations ->
                            ProjectionDeclarations.projectConformances source boundModule relationSummaries
                            |> Result.bind (fun conformances ->
                                let typeApplicationContracts =
                                    boundModule.TypeApplications
                                    |> List.map (fun (application: SemanticTypeApplication) ->
                                        resolveType application.TypeId
                                        |> Result.bind (fun typeKey ->
                                            resolveType application.TemplateTypeId
                                            |> Result.bind (fun templateKey ->
                                                application.Arguments
                                                |> List.map resolveType
                                                |> collect
                                                |> Result.map (fun argumentKeys ->
                                                    { TypeKey = typeKey
                                                      TemplateKey = templateKey
                                                      ArgumentKeys = argumentKeys
                                                      HoleIndexes = [] }))))

                                let typeConstructorContracts =
                                    boundModule.TypeConstructors
                                    |> List.map (fun (constructor: SemanticTypeConstructor) ->
                                        resolveType constructor.TypeId
                                        |> Result.bind (fun typeKey ->
                                            resolveType constructor.TemplateTypeId
                                            |> Result.bind (fun templateKey ->
                                                constructor.Arguments
                                                |> List.choose id
                                                |> List.map resolveType
                                                |> collect
                                                |> Result.map (fun argumentKeys ->
                                                    { TypeKey = typeKey
                                                      TemplateKey = templateKey
                                                      ArgumentKeys = argumentKeys
                                                      HoleIndexes =
                                                        constructor.Arguments
                                                        |> List.indexed
                                                        |> List.choose (fun (index, value) ->
                                                            if value.IsNone then Some index else None) }))))

                                typeApplicationContracts @ typeConstructorContracts
                                |> collect
                                |> Result.bind (fun typeApplications ->
                                    boundModule.FixedArrays
                                    |> List.map (fun array ->
                                        resolveType array.TypeId
                                        |> Result.bind (fun typeKey ->
                                            resolveType array.ElementTypeId
                                            |> Result.map (fun elementTypeKey ->
                                                { TypeKey = typeKey
                                                  ElementTypeKey = elementTypeKey
                                                  Length =
                                                    ProjectionSourceIndex.extentContract
                                                        (fun key ->
                                                            resolveType key
                                                            |> Result.defaultWith (fun error ->
                                                                invalidOp $"{error}"))
                                                        array.Length })))
                                    |> collect
                                    |> Result.map (fun fixedArrays -> typeApplications, fixedArrays))
                                |> Result.bind (fun (typeApplications, fixedArrays) ->
                                    let mutable projectionProblem = None

                                    let canonicalBy key description values =
                                        values
                                        |> List.groupBy key
                                        |> List.map (fun (_, copies) ->
                                            if copies |> List.forall ((=) copies.Head) then
                                                copies.Head
                                            else
                                                projectionProblem <-
                                                    Some(
                                                        VerificationFailed
                                                            $"BKI217 {description} disagree on a shared semantic identity"
                                                    )

                                                copies.Head)

                                    let typeApplications =
                                        externalTypeApplications @ typeApplications
                                        |> canonicalBy _.TypeKey "type applications"

                                    let fixedArrays = fixedArrays |> List.distinctBy _.TypeKey

                                    let expandedApplications = ResizeArray(typeApplications)

                                    let expandedFixedArrays = ResizeArray(fixedArrays)

                                    let applicationsByKey =
                                        Dictionary<StableKey, TypeApplicationContract>(
                                            typeApplications
                                            |> Seq.map (fun application ->
                                                KeyValuePair(application.TypeKey, application))
                                        )

                                    let applicationsByShape =
                                        Dictionary<StableKey * StableKey list, StableKey>(
                                            typeApplications
                                            |> Seq.map (fun application ->
                                                KeyValuePair(
                                                    (application.TemplateKey, application.ArgumentKeys),
                                                    application.TypeKey
                                                ))
                                        )

                                    let fixedArraysByKey =
                                        Dictionary<StableKey, FixedArrayContract>(
                                            fixedArrays
                                            |> Seq.map (fun array -> KeyValuePair(array.TypeKey, array))
                                        )

                                    let fixedArraysByShape =
                                        Dictionary<StableKey * ConstantExtentContract, StableKey>(
                                            fixedArrays
                                            |> Seq.map (fun array ->
                                                KeyValuePair(
                                                    (array.ElementTypeKey, array.Length),
                                                    array.TypeKey
                                                ))
                                        )

                                    let scalarDeclarations =
                                        externalDeclarations
                                        @ closureTypeDeclarations
                                        @ aliasDeclarations
                                        @ valueDeclarations
                                        @ interfaceDeclarations
                                        @ (source.ResolvedStructuralDeclarations.Values |> Seq.toList)

                                    let constantParameterTypes =
                                        (scalarDeclarations |> List.collect _.ConstantParameters)
                                        @ (conformances |> List.collect _.ConstantParameters)
                                        |> Map.ofList

                                    let mutable constantTerms =
                                        scalarDeclarations
                                        |> List.choose (fun declaration ->
                                            match declaration.Shape with
                                            | TypeDeclaration { Kind = ScalarConstantArgumentContract term } ->
                                                Some(declaration.DeclarationKey, term)
                                            | _ -> None)
                                        |> Map.ofList

                                    let scalarBudget = Meta.constantBudget ()

                                    let constantExtent key =
                                        match Map.tryFind key constantTerms with
                                        | Some { Kind = ScalarValueContract(UnsignedConstantContract length) } ->
                                            KnownExtentContract length
                                        | _ -> DependentExtentContract key

                                    let pendingApplications = Queue(typeApplications)

                                    let substituteApplication substitution root =
                                        let resolved = Dictionary<StableKey, StableKey>()

                                        let active = HashSet<StableKey>()
                                        let pending = Stack<StableKey * bool>()
                                        pending.Push(root, false)

                                        let value key =
                                            match resolved.TryGetValue key with
                                            | true, replacement -> replacement
                                            | false, _ -> key

                                        while pending.Count > 0 do
                                            let key, expanded = pending.Pop()

                                            match Map.tryFind key substitution with
                                            | Some replacement -> resolved[key] <- replacement
                                            | None when resolved.ContainsKey key -> ()
                                            | None when expanded ->
                                                active.Remove key |> ignore

                                                match
                                                    applicationsByKey.TryGetValue key,
                                                    fixedArraysByKey.TryGetValue key
                                                with
                                                | (false, _), (false, _) ->
                                                    match Map.tryFind key constantTerms with
                                                    | None -> resolved[key] <- key
                                                    | Some term ->
                                                        match
                                                            normalizeScalarConstant
                                                                scalarBudget
                                                                (fun hash ->
                                                                    match
                                                                        relationSummaries.TryGetValue hash
                                                                    with
                                                                    | true, summary -> Ok summary
                                                                    | _ ->
                                                                        Error(
                                                                            VerificationFailed
                                                                                "BKI202 relation companion is unavailable"
                                                                        ))
                                                                scalarDeclarations
                                                                (List.ofSeq expandedApplications)
                                                                (List.ofSeq expandedFixedArrays)
                                                                conformances
                                                                constantParameterTypes
                                                                substitution
                                                                constantTerms
                                                                term
                                                        with
                                                        | Error error ->
                                                            projectionProblem <- Some error
                                                            resolved[key] <- key
                                                        | Ok term ->
                                                            let normalized = scalarConstantKey term

                                                            constantTerms <-
                                                                Map.add normalized term constantTerms

                                                            let original =
                                                                scalarDeclarations
                                                                |> List.tryFind (fun declaration ->
                                                                    declaration.DeclarationKey = key)

                                                            original
                                                            |> Option.iter (fun declaration ->
                                                                match declaration.Shape with
                                                                | TypeDeclaration shape ->
                                                                    source.ResolvedStructuralDeclarations[normalized] <-
                                                                        { declaration with
                                                                            DeclarationKey = normalized
                                                                            Name =
                                                                                "Constant_"
                                                                                + ((StableKey.value normalized)
                                                                                      .Split('/')
                                                                                   |> Array.last)
                                                                            Shape =
                                                                                TypeDeclaration
                                                                                    { shape with
                                                                                        Kind =
                                                                                            ScalarConstantArgumentContract
                                                                                                term } }
                                                                | _ -> ())

                                                            resolved[key] <- normalized
                                                | (false, _), (true, array) ->
                                                    let element = value array.ElementTypeKey

                                                    let length =
                                                        match array.Length with
                                                        | KnownExtentContract _ -> array.Length
                                                        | DependentExtentContract key ->
                                                            constantExtent (value key)

                                                    match fixedArraysByShape.TryGetValue((element, length)) with
                                                    | true, existing -> resolved[key] <- existing
                                                    | false, _ ->
                                                        let typeKey = fixedArrayKey element length

                                                        let concrete =
                                                            { TypeKey = typeKey
                                                              ElementTypeKey = element
                                                              Length = length }

                                                        fixedArraysByKey[typeKey] <- concrete

                                                        fixedArraysByShape[(element, length)] <- typeKey

                                                        expandedFixedArrays.Add concrete
                                                        resolved[key] <- typeKey
                                                | (true, application), _ ->
                                                    let arguments = application.ArgumentKeys |> List.map value

                                                    match
                                                        applicationsByShape.TryGetValue(
                                                            (application.TemplateKey, arguments)
                                                        )
                                                    with
                                                    | true, existing -> resolved[key] <- existing
                                                    | false, _ ->
                                                        let typeKey =
                                                            typeApplicationKey application.TemplateKey arguments

                                                        let concrete =
                                                            { TypeKey = typeKey
                                                              TemplateKey = application.TemplateKey
                                                              ArgumentKeys = arguments
                                                              HoleIndexes = [] }

                                                        applicationsByKey[typeKey] <- concrete

                                                        applicationsByShape[(application.TemplateKey, arguments)] <-
                                                            typeKey

                                                        expandedApplications.Add concrete

                                                        pendingApplications.Enqueue concrete

                                                        resolved[key] <- typeKey
                                            | None when active.Add key ->
                                                pending.Push(key, true)

                                                match
                                                    applicationsByKey.TryGetValue key,
                                                    fixedArraysByKey.TryGetValue key
                                                with
                                                | (true, application), _ ->
                                                    application.ArgumentKeys
                                                    |> List.rev
                                                    |> List.iter (fun dependency ->
                                                        pending.Push(dependency, false))
                                                | (false, _), (true, array) ->
                                                    pending.Push(array.ElementTypeKey, false)

                                                    extentDependencies array.Length
                                                    |> List.iter (fun key -> pending.Push(key, false))
                                                | _ ->
                                                    Map.tryFind key constantTerms
                                                    |> Option.iter (fun term ->
                                                        scalarConstantDependencies term
                                                        |> List.iter (fun dependency ->
                                                            pending.Push(dependency, false)))
                                            | None -> resolved[key] <- key

                                        value root

                                    while pendingApplications.Count > 0 do
                                        let application = pendingApplications.Dequeue()

                                        typeDeclarations
                                        |> List.tryFind (fun declaration ->
                                            declaration.DeclarationKey = application.TemplateKey)
                                        |> Option.iter (fun declaration ->
                                            match declaration.Shape with
                                            | TypeDeclaration shape when
                                                shape.GenericParameters.Length = application.ArgumentKeys.Length
                                                ->
                                                let substitution =
                                                    List.zip
                                                        (shape.GenericParameters |> List.map snd)
                                                        application.ArgumentKeys
                                                    |> Map.ofList

                                                [ yield! shape.Fields |> List.map _.TypeKey
                                                  yield!
                                                      shape.Cases
                                                      |> List.collect (fun case' ->
                                                          case'.Fields |> List.map _.TypeKey) ]
                                                |> List.iter (substituteApplication substitution >> ignore)
                                            | _ -> ())

                                    let valueDeclarations =
                                        valueDeclarations
                                        |> List.map (fun declaration ->
                                            match declaration.Shape with
                                            | FunctionDeclaration shape ->
                                                typeApplications
                                                |> List.tryPick (fun application ->
                                                    let prefix =
                                                        StableKey.value application.TypeKey + "/member/"

                                                    if
                                                        (StableKey.value declaration.DeclarationKey)
                                                            .StartsWith(prefix, StringComparison.Ordinal)
                                                    then
                                                        typeDeclarations
                                                        |> List.tryPick (fun template ->
                                                            match template.Shape with
                                                            | TypeDeclaration type' when
                                                                template.DeclarationKey = application.TemplateKey
                                                                && type'.GenericParameters.Length = application.ArgumentKeys.Length
                                                                ->
                                                                Some(
                                                                    List.zip
                                                                        (type'.GenericParameters
                                                                         |> List.map snd)
                                                                        application.ArgumentKeys
                                                                    |> Map.ofList
                                                                )
                                                            | _ -> None)
                                                    else
                                                        None)
                                                |> Option.map (fun substitution ->
                                                    let replace = substituteApplication substitution

                                                    { declaration with
                                                        Shape =
                                                            FunctionDeclaration
                                                                { shape with
                                                                    Parameters =
                                                                        shape.Parameters
                                                                        |> List.map (fun parameter ->
                                                                            { parameter with
                                                                                TypeKey =
                                                                                    replace parameter.TypeKey })
                                                                    ResultType = replace shape.ResultType
                                                                    FailureType =
                                                                        shape.FailureType |> Option.map replace
                                                                    Constraints =
                                                                        shape.Constraints
                                                                        |> List.map (fun constraint' ->
                                                                            { constraint' with
                                                                                SubjectTypeKey =
                                                                                    replace
                                                                                        constraint'.SubjectTypeKey
                                                                                ArgumentTypeKeys =
                                                                                    constraint'.ArgumentTypeKeys
                                                                                    |> List.map replace }) } })
                                                |> Option.defaultValue declaration
                                            | _ -> declaration)

                                    let typeApplications =
                                        expandedApplications |> Seq.distinctBy _.TypeKey |> Seq.toList

                                    let fixedArrays =
                                        expandedFixedArrays |> Seq.distinctBy _.TypeKey |> Seq.toList

                                    let ffiDeclarations = ProjectionDeclarations.projectFfi source boundModule

                                    let exportedKeys =
                                        [ yield!
                                              boundModule.Constants
                                              |> List.filter (fun value -> value.Exported && not value.Imported)
                                              |> List.map (fun value ->
                                                  constantKey value
                                                  |> Result.defaultWith (fun _ ->
                                                      invalidOp "invalid constant key"))
                                          yield!
                                              typeDefinitions
                                              |> List.filter _.Exported
                                              |> List.map (fun definition -> typeKeys[definition.TypeId])
                                          yield!
                                              boundModule.TypeAliases
                                              |> List.filter _.Exported
                                              |> List.map (fun alias ->
                                                  stable $"{prefix alias.Name}/alias/{alias.Name}"
                                                  |> Result.defaultWith (fun _ -> invalidOp "invalid alias key"))
                                          yield!
                                              projectedFunctions
                                              |> List.filter _.Exported
                                              |> List.map (fun function' -> functionKeys[function'.FunctionId])
                                          yield! ffiDeclarations |> List.map _.DeclarationKey
                                          yield!
                                              boundModule.Interfaces
                                              |> List.filter _.Exported
                                              |> List.map (fun interface' ->
                                                  interfaceKeys[interface'.InterfaceId]) ]
                                        |> List.filter (externalDeclarationKeys.Contains >> not)
                                        |> Set.ofList

                                    let completedSource = ProjectionSourceIndex.complete source
                                    let typeKeys = completedSource.TypeKeys

                                    let resolvedStructuralDeclarations =
                                        completedSource.ResolvedStructuralDeclarations

                                    let availableTypeApplications =
                                        externalTypeApplications
                                        @ (externalGenerics |> List.collect _.PrivateTypeApplications)
                                        @ typeApplications
                                        |> canonicalBy _.TypeKey "type applications"

                                    let templateArities =
                                        availableTypeApplications
                                        |> List.groupBy _.TemplateKey
                                        |> List.map (fun (key, applications) ->
                                            let arities =
                                                applications
                                                |> List.map (fun application ->
                                                    application.ArgumentKeys.Length
                                                    + application.HoleIndexes.Length)
                                                |> List.distinct

                                            arities
                                            |> function
                                                | [ arity ] -> key, arity
                                                | _ ->
                                                    projectionProblem <-
                                                        Some(
                                                            VerificationFailed
                                                                "BKI217 type applications disagree on template arity"
                                                        )

                                                    key, arities.Head)
                                        |> Map.ofList

                                    let templateDeclarationArities =
                                        declarationEntries
                                        |> List.choose (fun (definition, declaration) ->
                                            if templateDefinitionIds.Contains definition.TypeId then
                                                Some(declaration.DeclarationKey, declaration)
                                            else
                                                None)
                                        |> List.groupBy fst
                                        |> List.map (fun (key, entries) ->
                                            let arities =
                                                entries
                                                |> List.choose (fun (_, declaration) ->
                                                    match declaration.Shape with
                                                    | TypeDeclaration type' ->
                                                        Some type'.GenericParameters.Length
                                                    | _ -> None)
                                                |> List.distinct

                                            match arities with
                                            | [ arity ] -> key, arity
                                            | _ ->
                                                projectionProblem <-
                                                    Some(
                                                        VerificationFailed
                                                            "BKI217 type template declarations disagree on arity"
                                                    )

                                                key, arities |> List.tryHead |> Option.defaultValue 0)
                                        |> Map.ofList

                                    let allDeclarations =
                                        externalDeclarations
                                        @ (externalGenerics |> List.collect _.PrivateDeclarations)
                                        @ (resolvedStructuralDeclarations |> Seq.toList)
                                        @ closureTypeDeclarations
                                        @ aliasDeclarations
                                        @ valueDeclarations
                                        @ ffiDeclarations
                                        @ interfaceDeclarations
                                        |> List.groupBy _.DeclarationKey
                                        |> List.map (fun (key, candidates) ->
                                            let expectedArity =
                                                Map.tryFind key templateArities
                                                |> Option.orElseWith (fun () ->
                                                    Map.tryFind key templateDeclarationArities)

                                            let exact =
                                                match expectedArity with
                                                | Some arity ->
                                                    candidates
                                                    |> List.filter (fun declaration ->
                                                        match declaration.Shape with
                                                        | TypeDeclaration type' ->
                                                            type'.GenericParameters.Length = arity
                                                        | _ -> false)
                                                | None -> candidates

                                            match exact with
                                            | [] ->
                                                projectionProblem <-
                                                    Some(
                                                        VerificationFailed
                                                            $"BKI201 no exact declaration matches template arity for '{StableKey.value key}'"
                                                    )

                                                candidates.Head
                                            | copies ->
                                                let semanticShape declaration =
                                                    let shape =
                                                        match declaration.Shape with
                                                        | TypeDeclaration({ Kind = OpaqueInlineContract } as type') ->
                                                            TypeDeclaration { type' with Fields = [] }
                                                        | shape -> shape

                                                    declaration.ModuleKey,
                                                    declaration.Name,
                                                    declaration.ConstructorParameters,
                                                    shape,
                                                    declaration.Relations

                                                let semanticCopies = copies |> List.distinctBy semanticShape

                                                if semanticCopies.Length > 1 then
                                                    projectionProblem <-
                                                        Some(
                                                            VerificationFailed
                                                                $"BKI217 declaration shapes for '{StableKey.value key}' disagree on a shared semantic identity"
                                                        )

                                                let capsules =
                                                    copies |> List.choose _.GenericCapsule |> List.distinct

                                                let symbols =
                                                    copies |> List.choose _.CodeSymbol |> List.distinct

                                                if capsules.Length > 1 || symbols.Length > 1 then
                                                    projectionProblem <-
                                                        Some(
                                                            VerificationFailed
                                                                $"BKI217 declaration enrichments for '{StableKey.value key}' disagree"
                                                        )

                                                let preferred =
                                                    copies
                                                    |> List.maxBy (fun declaration ->
                                                        match declaration.Shape with
                                                        | TypeDeclaration { Kind = OpaqueInlineContract
                                                                            Fields = fields } -> fields.Length
                                                        | _ -> 0)

                                                { preferred with
                                                    GenericCapsule = capsules |> List.tryHead
                                                    CodeSymbol = symbols |> List.tryHead })

                                    let generativeDomainKeys =
                                        [ yield!
                                              boundModule.FunctionApplications
                                              |> List.choose _.GenerativeDomain
                                              |> List.map (fun domain -> typeKeys[domain])
                                          yield!
                                              externalGenerics
                                              |> List.collect _.Applications
                                              |> List.choose _.GenerativeDomain ]
                                        |> Set.ofList

                                    // A generative template marker is a declared type variable in the
                                    // public signature. Only domains minted by applications are private;
                                    // treating the marker itself as a private domain removes the scoped
                                    // carrier type needed to authenticate the call.
                                    let generativeTemplateMarkers =
                                        allDeclarations
                                        |> List.choose (fun declaration ->
                                            match declaration.Shape with
                                            | FunctionDeclaration function' -> function'.GenerativeParameter
                                            | _ -> None)
                                        |> Set.ofList

                                    let privateGenerativeDomainKeys =
                                        Set.difference generativeDomainKeys generativeTemplateMarkers

                                    let structuralTypeReferences =
                                        typeKeys
                                        |> Seq.choose (fun pair ->
                                            let typeId = pair.Key
                                            let key = pair.Value

                                            match
                                                Map.tryFind typeId callableTypes,
                                                Map.tryFind typeId foreignFunctionTypes,
                                                Map.tryFind typeId tupleTypes
                                            with
                                            | Some contract, _, _ ->
                                                Some(
                                                    key,
                                                    contract.ParameterTypes
                                                    @ [ contract.ResultType ]
                                                    @ Option.toList contract.FailureType
                                                    |> List.map (fun referenced -> typeKeys[referenced])
                                                )
                                            | None, Some(_, parameters, result), _ ->
                                                Some(
                                                    key,
                                                    result :: parameters
                                                    |> List.map (fun referenced -> typeKeys[referenced])
                                                )
                                            | None, None, Some elements ->
                                                Some(
                                                    key,
                                                    elements
                                                    |> List.map (fun referenced -> typeKeys[referenced])
                                                )
                                            | _ -> None)
                                        |> Map.ofSeq

                                    let declarationsByKey =
                                        allDeclarations
                                        |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
                                        |> Map.ofList

                                    let typeReferences key =
                                        match
                                            applicationsByKey.TryGetValue key, fixedArraysByKey.TryGetValue key
                                        with
                                        | (true, application), _ ->
                                            application.TemplateKey :: application.ArgumentKeys
                                        | (false, _), (true, array) ->
                                            array.ElementTypeKey :: extentDependencies array.Length
                                        | _ ->
                                            let structural =
                                                Map.tryFind key structuralTypeReferences
                                                |> Option.defaultValue []

                                            match Map.tryFind key declarationsByKey with
                                            | Some { Shape = TypeDeclaration shape } ->
                                                let kind =
                                                    match shape.Kind with
                                                    | ScalarConstantArgumentContract term ->
                                                        scalarConstantDependencies term
                                                    | OpaqueContract payload -> [ payload ]
                                                    | OpaqueInlineContract -> []
                                                    | CFunctionPointerContract(_, parameters, result) ->
                                                        result :: parameters
                                                    | CallableTypeContract(_,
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
                                                                           _) ->
                                                        result :: Option.toList failure @ parameters
                                                    | _ -> []

                                                structural
                                                @ kind
                                                @ (shape.Fields |> List.map _.TypeKey)
                                                @ (shape.Cases
                                                   |> List.collect (fun case' ->
                                                       case'.Fields |> List.map _.TypeKey))
                                            | _ -> structural

                                    let reverseTypeReferences =
                                        let reverse = Dictionary<StableKey, ResizeArray<StableKey>>()

                                        let add child parent =
                                            match reverse.TryGetValue child with
                                            | true, parents -> parents.Add parent
                                            | false, _ ->
                                                let parents = ResizeArray<StableKey>()
                                                parents.Add parent
                                                reverse[child] <- parents

                                        let nodes =
                                            [ yield! applicationsByKey.Keys
                                              yield! fixedArraysByKey.Keys
                                              yield! declarationsByKey.Keys
                                              yield! Map.keys structuralTypeReferences ]
                                            |> Set.ofList

                                        let mutable edges = 0

                                        for node in nodes do
                                            for referenced in typeReferences node do
                                                edges <- edges + 1

                                                if edges <= 65536 then
                                                    add referenced node

                                        if nodes.Count > 16384 || edges > 65536 then
                                            projectionProblem <-
                                                Some(
                                                    VerificationFailed
                                                        "BKI504 projected type dependency graph exceeds the bounded projection budget"
                                                )

                                        reverse

                                    let dependencyClosure (seeds: Set<StableKey>) =
                                        let reached = HashSet<StableKey>(seeds)
                                        let pending = Queue<StableKey>(seeds)
                                        let mutable edges = 0

                                        while pending.Count > 0 && reached.Count <= 16384 && edges <= 65536 do
                                            let current = pending.Dequeue()

                                            match reverseTypeReferences.TryGetValue current with
                                            | true, parents ->
                                                edges <- edges + parents.Count

                                                if edges <= 65536 then
                                                    for parent in parents do
                                                        if reached.Add parent then
                                                            pending.Enqueue parent
                                            | false, _ -> ()

                                        if pending.Count > 0 || reached.Count > 16384 || edges > 65536 then
                                            projectionProblem <-
                                                Some(
                                                    VerificationFailed
                                                        "BKI504 projected type dependency closure exceeds the bounded projection budget"
                                                )

                                        reached

                                    let generativeTypeDependents = dependencyClosure privateGenerativeDomainKeys

                                    let exportedTypeOwners =
                                        let owners = HashSet<StableKey>(exportedKeys)
                                        let pending = Queue<StableKey>(exportedKeys)

                                        let applicationsByTemplate =
                                            typeApplications |> List.groupBy _.TemplateKey |> Map.ofList

                                        while pending.Count > 0 do
                                            let owner = pending.Dequeue()

                                            Map.tryFind owner applicationsByTemplate
                                            |> Option.defaultValue []
                                            |> List.iter (fun application ->
                                                if owners.Add application.TypeKey then
                                                    pending.Enqueue application.TypeKey)

                                        owners

                                    // A package publishes only the conformances it declares.
                                    // An imported conformance (for example the producer's
                                    // `conform i32 to Show`) stays owned by its producer's
                                    // bundle; consumers reach it through that dependency and
                                    // never republish it, or its member capsules, as their own.
                                    let importedConformanceKeys =
                                        boundModule.Conformances
                                        |> List.choose (fun conformance ->
                                            conformance.DeclarationKey
                                            |> Option.bind (stable >> Result.toOption))
                                        |> Set.ofList

                                    let publicConformances =
                                        conformances
                                        |> List.filter (fun conformance ->
                                            not (importedConformanceKeys.Contains conformance.ConformanceKey))
                                        |> List.filter (fun conformance ->
                                            (exportedTypeOwners.Contains conformance.TargetTypeKey
                                             || (BuiltinTypeIdentity.tryParseStableKey (
                                                     StableKey.value conformance.TargetTypeKey
                                                 )
                                                 |> Option.isSome))
                                            && (exportedKeys.Contains conformance.InterfaceKey
                                                || externalDeclarations
                                                   |> List.exists (fun declaration ->
                                                       declaration.DeclarationKey = conformance.InterfaceKey
                                                       && match declaration.Shape with
                                                          | InterfaceDeclaration _ -> true
                                                          | _ -> false))
                                            && not (generativeTypeDependents.Contains conformance.TargetTypeKey)
                                            && (conformance.InterfaceArguments
                                                |> List.forall (generativeTypeDependents.Contains >> not)))

                                    let publicConformanceKeys =
                                        publicConformances |> List.map _.ConformanceKey |> Set.ofList

                                    let publicKeys =
                                        publicConformances
                                        |> List.collect (fun conformance ->
                                            conformance.InterfaceKey
                                            :: (conformance.MemberBindings |> List.map _.Target))
                                        |> Set.ofList
                                        |> Set.union exportedKeys

                                    let nodeReferences nodes =
                                        let rec node (value: GenericHirNode) =
                                            value.NodeTypeKey :: value.Keys
                                            @ (value.Children |> List.collect node)

                                        nodes |> List.collect node

                                    let declarationReferences declaration =
                                        match declaration.Shape with
                                        | ConstantDeclaration(typeKey, value) ->
                                            typeKey :: constantDependencies value
                                        | TypeDeclaration shape ->
                                            (match shape.Kind with
                                             | ScalarConstantArgumentContract term ->
                                                 scalarConstantDependencies term
                                             | OpaqueContract key -> [ key ]
                                             | OpaqueInlineContract -> []
                                             | CFunctionPointerContract(_, parameters, result) ->
                                                 result :: parameters
                                             | CallableTypeContract(_,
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
                                                                    _) ->
                                                 result :: (failure |> Option.toList) @ parameters
                                             | _ -> [])
                                            @ (shape.GenericParameters |> List.map snd)
                                            @ (shape.Fields |> List.map _.TypeKey)
                                            @ (shape.Cases
                                               |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey))
                                            @ Option.toList shape.IntegerRepresentation
                                        | TypeAliasDeclaration shape ->
                                            shape.TargetTypeKey :: (shape.GenericParameters |> List.map snd)
                                        | FunctionDeclaration shape ->
                                            shape.ResultType :: (shape.FailureType |> Option.toList)
                                            @ (shape.GenericParameters |> List.map snd)
                                            @ (shape.Constraints
                                               |> List.collect (fun constraint' ->
                                                   constraint'.SubjectTypeKey
                                                   :: constraint'.InterfaceKey
                                                   :: constraint'.ArgumentTypeKeys))
                                            @ (shape.Parameters |> List.map _.TypeKey)
                                            @ (shape.TakeFailureDispositions
                                               |> List.collect (fun (_, dispositions) ->
                                                   dispositions
                                                   |> List.choose (function
                                                       | ReturnedContract -> None
                                                       | TransferredContract key
                                                       | DischargedContract key
                                                       | EnvironmentDischargedContract key
                                                       | CommittedContract key
                                                       | InvokedContract key -> Some key)))
                                        | InterfaceDeclaration shape ->
                                            shape.SelfTypeKey :: (shape.GenericParameters |> List.map snd)
                                            @ (shape.Constraints
                                               |> List.collect (fun constraint' ->
                                                   constraint'.SubjectTypeKey
                                                   :: constraint'.InterfaceKey
                                                   :: constraint'.ArgumentTypeKeys))
                                            @ (shape.AssociatedTypes
                                               |> List.collect (fun (_, key, value) ->
                                                   key :: Option.toList value))
                                            @ (shape.AssociatedConstructors
                                               |> List.collect (fun (_, key, _, value) ->
                                                   key :: Option.toList value))
                                            @ (shape.AssociatedConsts
                                               |> List.collect (fun (_, key, value) ->
                                                   key
                                                   :: (value
                                                       |> Option.map constantDependencies
                                                       |> Option.defaultValue [])))
                                            @ (shape.Methods
                                               |> List.collect (fun method' ->
                                                   method'.MemberKey
                                                   :: method'.ResultType
                                                   :: (method'.FailureType |> Option.toList)
                                                   @ (method'.DefaultImplementation |> Option.toList)
                                                   @ (method'.GenericParameters |> List.map snd)
                                                   @ (method'.Parameters |> List.map _.TypeKey)))

                                    let publicTypeReferences = HashSet<StableKey>()
                                    let pendingPublicTypes = Queue<StableKey>()

                                    let addPublicType key =
                                        if publicTypeReferences.Add key then
                                            pendingPublicTypes.Enqueue key

                                    publicKeys |> Seq.iter addPublicType

                                    for conformance in publicConformances do
                                        addPublicType conformance.TargetTypeKey

                                        conformance.InterfaceArguments |> List.iter addPublicType

                                        conformance.AssociatedItems
                                        |> List.iter (fun (_, item) ->
                                            match item with
                                            | AssociatedTypeContract key
                                            | AssociatedConstructorContract(_, key) -> addPublicType key
                                            | AssociatedRelationContract _ -> ()
                                            | AssociatedConstContract value ->
                                                constantDependencies value |> List.iter addPublicType)

                                    for application in typeApplications do
                                        let memberPrefix = StableKey.value application.TypeKey + "/member/"

                                        if
                                            publicKeys
                                            |> Seq.exists (fun key ->
                                                (StableKey.value key)
                                                    .StartsWith(memberPrefix, StringComparison.Ordinal))
                                        then
                                            addPublicType application.TypeKey

                                    let applicationsByType =
                                        typeApplications
                                        |> List.map (fun application -> application.TypeKey, application)
                                        |> Map.ofList

                                    let arraysByType =
                                        fixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

                                    let declarationsByType =
                                        allDeclarations
                                        |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
                                        |> Map.ofList

                                    while pendingPublicTypes.Count > 0 do
                                        let key = pendingPublicTypes.Dequeue()

                                        Map.tryFind key applicationsByType
                                        |> Option.iter (fun application ->
                                            addPublicType application.TemplateKey

                                            application.ArgumentKeys |> List.iter addPublicType

                                            Map.tryFind application.TemplateKey declarationsByType
                                            |> Option.iter (fun declaration ->
                                                match declaration.Shape with
                                                | TypeDeclaration shape when
                                                    shape.GenericParameters.Length = application.ArgumentKeys.Length
                                                    ->
                                                    let substitution =
                                                        List.zip
                                                            (shape.GenericParameters |> List.map snd)
                                                            application.ArgumentKeys
                                                        |> Map.ofList

                                                    [ yield! shape.Fields |> List.map _.TypeKey
                                                      yield!
                                                          shape.Cases
                                                          |> List.collect (fun case' ->
                                                              case'.Fields |> List.map _.TypeKey) ]
                                                    |> List.map (substituteApplication substitution)
                                                    |> List.iter addPublicType
                                                | _ -> ()))

                                        Map.tryFind key arraysByType
                                        |> Option.iter (fun array ->
                                            (array.ElementTypeKey :: extentDependencies array.Length)
                                            |> List.iter addPublicType)

                                        Map.tryFind key declarationsByType
                                        |> Option.iter (
                                            (fun declaration ->
                                                (declaration.ConstantParameters |> List.map snd)
                                                @ declarationReferences declaration)
                                            >> List.iter addPublicType
                                        )

                                    let privateGenericParameters =
                                        let publicFunctionParameterIds =
                                            boundModule.FunctionTemplates
                                            |> List.filter (fun template ->
                                                publicKeys.Contains functionKeys[template.Function.FunctionId])
                                            |> List.collect _.Parameters
                                            |> List.map _.TypeId
                                            |> Set.ofList

                                        let enclosingParameterIds =
                                            [ yield!
                                                  boundModule.TypeTemplates
                                                  |> List.collect _.Parameters
                                                  |> List.map _.TypeId
                                              yield!
                                                  boundModule.Interfaces
                                                  |> List.collect (fun interface' ->
                                                      [ yield interface'.SelfTypeId
                                                        yield! interface'.Parameters |> List.map _.TypeId
                                                        yield!
                                                            interface'.AssociatedTypes
                                                            |> List.map (fun (_, typeId, _) -> typeId)
                                                        yield!
                                                            interface'.AssociatedConstructors
                                                            |> List.map (fun (_, parameter, _) ->
                                                                parameter.TypeId)
                                                        yield!
                                                            interface'.Methods
                                                            |> List.collect (fun method' ->
                                                                method'.GenericParameters |> List.map _.TypeId) ]) ]
                                            |> Set.ofList

                                        let nonPrivateFunctionParameterIds =
                                            Set.union publicFunctionParameterIds enclosingParameterIds

                                        [ yield!
                                              boundModule.FunctionTemplates
                                              |> List.filter (fun template ->
                                                  not (
                                                      publicKeys.Contains
                                                          functionKeys[template.Function.FunctionId]
                                                  ))
                                              |> List.collect _.Parameters
                                              |> List.filter (fun parameter ->
                                                  not (nonPrivateFunctionParameterIds.Contains parameter.TypeId))
                                              |> List.map (fun parameter -> typeKeys[parameter.TypeId])
                                          yield!
                                              boundModule.TypeAliases
                                              |> List.filter (fun alias ->
                                                  not alias.Imported && not alias.Exported)
                                              |> List.collect _.Parameters
                                              |> List.map (fun parameter -> typeKeys[parameter.TypeId]) ]
                                        |> Set.ofList

                                    let mutable declarationDependencyEdges = 0

                                    for declaration in allDeclarations do
                                        let bound =
                                            match declaration.Shape with
                                            | TypeDeclaration type' ->
                                                type'.GenericParameters |> List.map snd |> Set.ofList
                                            | _ -> Set.empty

                                        for referenced in
                                            declarationReferences declaration
                                            |> List.filter (bound.Contains >> not) do
                                            declarationDependencyEdges <- declarationDependencyEdges + 1

                                            if declarationDependencyEdges <= 65536 then
                                                match reverseTypeReferences.TryGetValue referenced with
                                                | true, parents -> parents.Add declaration.DeclarationKey
                                                | false, _ ->
                                                    let parents = ResizeArray<StableKey>()

                                                    parents.Add declaration.DeclarationKey

                                                    reverseTypeReferences[referenced] <- parents

                                    if declarationDependencyEdges > 65536 then
                                        projectionProblem <-
                                            Some(
                                                VerificationFailed
                                                    "BKI504 declaration dependency graph exceeds the bounded projection budget"
                                            )

                                    let generativeDomainDependents =
                                        dependencyClosure privateGenerativeDomainKeys

                                    let privateGenericDependents = dependencyClosure privateGenericParameters

                                    let publicTypeApplications =
                                        typeApplications
                                        |> List.filter (fun application ->
                                            publicTypeReferences.Contains application.TypeKey
                                            && not (generativeDomainDependents.Contains application.TypeKey)
                                            && not (privateGenericDependents.Contains application.TypeKey))

                                    let privateGenericApplicationPrefixes =
                                        typeApplications
                                        |> List.filter (fun application ->
                                            privateGenericDependents.Contains application.TypeKey)
                                        |> List.map (fun application ->
                                            StableKey.value application.TypeKey + "/member/")

                                    let publicFixedArrays =
                                        fixedArrays
                                        |> List.filter (fun array ->
                                            publicTypeReferences.Contains array.TypeKey
                                            && not (generativeDomainDependents.Contains array.TypeKey)
                                            && not (privateGenericDependents.Contains array.TypeKey))

                                    let publicFixedArrayKeys =
                                        publicFixedArrays |> List.map _.TypeKey |> Set.ofList

                                    let publicTypeDeclarationKeys =
                                        allDeclarations
                                        |> List.choose (fun declaration ->
                                            match declaration.Shape with
                                            | TypeDeclaration _ when
                                                publicTypeReferences.Contains declaration.DeclarationKey
                                                && not (
                                                    generativeDomainDependents.Contains
                                                        declaration.DeclarationKey
                                                )
                                                && not (
                                                    privateGenericDependents.Contains declaration.DeclarationKey
                                                )
                                                ->
                                                Some declaration.DeclarationKey
                                            | _ -> None)
                                        |> Set.ofList

                                    let localDefinitionsByParameter =
                                        genericCapsules
                                        |> Map.values
                                        |> Seq.collect (fun (capsule: GenericCapsule) -> capsule.Definitions)
                                        |> Seq.collect (fun (definition: GenericDefinition) ->
                                            definition.GenericParameters
                                            |> Seq.map (fun parameter -> parameter, definition))
                                        |> Map.ofSeq

                                    let localDefinitionsByKey =
                                        genericCapsules
                                        |> Map.values
                                        |> Seq.collect (fun (capsule: GenericCapsule) -> capsule.Definitions)
                                        |> Seq.map (fun definition -> definition.DefinitionKey, definition)
                                        |> Map.ofSeq

                                    let emittedCapsuleKeys =
                                        publicGenericRoots
                                        |> Seq.choose (fun functionId -> Map.tryFind functionId functionKeys)
                                        |> Set.ofSeq

                                    let closeCapsule capsule =
                                        let references = HashSet<StableKey>()
                                        let pendingReferences = Queue<StableKey>()

                                        let addReference key =
                                            if references.Add key then
                                                pendingReferences.Enqueue key

                                        capsule.PrivateClosure |> List.iter addReference

                                        let definitions = Dictionary<StableKey, GenericDefinition>()

                                        let applications = Dictionary<StableKey, GenericFunctionApplication>()

                                        // A conformance reached through the closure contributes its
                                        // contract. A member of a concrete-head conformance whose own
                                        // capsule this bundle emits is reached through that capsule:
                                        // its body enters this capsule only when this capsule's own
                                        // definitions reach it. Members of generic conformances stay:
                                        // their definitions declare the conformance parameters that
                                        // the closure's target applications (MapIterator[I, …]) use.
                                        // Members without an emitted capsule stay as well.
                                        let conformanceMembers = HashSet<StableKey>()

                                        let includeDefinition (definition: GenericDefinition) =
                                            if
                                                not (conformanceMembers.Contains definition.DefinitionKey)
                                                && definitions.TryAdd(definition.DefinitionKey, definition)
                                            then
                                                addReference definition.DefinitionKey

                                                definition.GenericParameters |> List.iter addReference

                                                definition.Parameters
                                                |> List.iter (fun parameter -> addReference parameter.TypeKey)

                                                addReference definition.ResultType

                                                definition.FailureType |> Option.iter addReference

                                                definition.TakeFailureDispositions
                                                |> List.collect (fun (_, dispositions) ->
                                                    dispositions
                                                    |> List.choose (function
                                                        | ReturnedContract -> None
                                                        | TransferredContract key
                                                        | DischargedContract key
                                                        | EnvironmentDischargedContract key
                                                        | CommittedContract key
                                                        | InvokedContract key -> Some key))
                                                |> List.iter addReference

                                                definition.Constraints
                                                |> List.iter (fun constraint' ->
                                                    addReference constraint'.SubjectTypeKey

                                                    addReference constraint'.InterfaceKey

                                                    constraint'.ArgumentTypeKeys |> List.iter addReference)

                                                nodeReferences definition.Body |> List.iter addReference

                                        let closureDeclarations =
                                            capsule.PrivateDeclarations @ allDeclarations
                                            |> List.groupBy _.DeclarationKey
                                            |> List.map (fun (_, copies) ->
                                                let redacted declaration =
                                                    match declaration.Shape with
                                                    | TypeDeclaration({ Kind = OpaqueInlineContract } as shape) ->
                                                        { declaration with
                                                            Shape = TypeDeclaration { shape with Fields = [] } }
                                                    | _ -> declaration

                                                if
                                                    copies |> List.map redacted |> List.distinct |> List.length > 1
                                                then
                                                    projectionProblem <-
                                                        Some(
                                                            VerificationFailed
                                                                "BKI217 generic capsules disagree on a shared semantic identity"
                                                        )

                                                copies
                                                |> List.maxBy (fun declaration ->
                                                    match declaration.Shape with
                                                    | TypeDeclaration { Kind = OpaqueInlineContract
                                                                        Fields = fields } -> fields.Length
                                                    | _ -> 0))

                                        for definition in capsule.Definitions do
                                            includeDefinition definition

                                            definition.TakeFailureDispositions
                                            |> List.collect (fun (_, dispositions) ->
                                                dispositions
                                                |> List.choose (function
                                                    | ReturnedContract -> None
                                                    | TransferredContract key
                                                    | DischargedContract key
                                                    | EnvironmentDischargedContract key
                                                    | CommittedContract key
                                                    | InvokedContract key -> Some key))
                                            |> List.iter addReference

                                            for constraint' in definition.Constraints do
                                                addReference constraint'.SubjectTypeKey

                                                addReference constraint'.InterfaceKey

                                                constraint'.ArgumentTypeKeys |> List.iter addReference

                                            nodeReferences definition.Body |> List.iter addReference

                                        for application in capsule.Applications do
                                            applications[application.ApplicationKey] <- application

                                            addReference application.ApplicationKey

                                            addReference application.TemplateKey

                                            application.ArgumentKeys |> List.iter addReference

                                        let availableTypeApplicationsByKey =
                                            availableTypeApplications
                                            |> List.map (fun application -> application.TypeKey, application)
                                            |> Map.ofList

                                        let fixedArraysByKey =
                                            fixedArrays
                                            |> List.map (fun array -> array.TypeKey, array)
                                            |> Map.ofList

                                        let closureDeclarationsByKey =
                                            closureDeclarations
                                            |> List.map (fun declaration ->
                                                declaration.DeclarationKey, declaration)
                                            |> Map.ofList

                                        let conformancesByKey =
                                            conformances
                                            |> List.map (fun conformance ->
                                                conformance.ConformanceKey, conformance)
                                            |> Map.ofList

                                        let finiteConformancesByInterface =
                                            conformances
                                            |> List.filter (fun conformance ->
                                                not (
                                                    generativeDomainDependents.Contains
                                                        conformance.TargetTypeKey
                                                )
                                                && (conformance.InterfaceArguments
                                                    |> List.forall (generativeDomainDependents.Contains >> not)))
                                            |> List.groupBy _.InterfaceKey
                                            |> Map.ofList

                                        let ownerKeys =
                                            Seq.concat
                                                [ availableTypeApplicationsByKey |> Map.keys
                                                  closureDeclarationsByKey |> Map.keys
                                                  conformancesByKey |> Map.keys ]
                                            |> Seq.map (fun key -> StableKey.value key, key)
                                            |> Map.ofSeq

                                        let includeConformance conformance =
                                            addReference conformance.ConformanceKey
                                            addReference conformance.TargetTypeKey
                                            addReference conformance.InterfaceKey

                                            conformance.InterfaceArguments |> List.iter addReference

                                            conformance.Constraints
                                            |> List.iter (fun prerequisite ->
                                                addReference prerequisite.SubjectTypeKey

                                                addReference prerequisite.InterfaceKey

                                                prerequisite.ArgumentTypeKeys |> List.iter addReference)

                                            conformance.AssociatedItems
                                            |> List.iter (fun (_, item) ->
                                                match item with
                                                | AssociatedTypeContract key
                                                | AssociatedConstructorContract(_, key) -> addReference key
                                                | AssociatedRelationContract _ -> ()
                                                | AssociatedConstContract value ->
                                                    constantDependencies value |> List.iter addReference)

                                            conformance.MemberBindings
                                            |> List.iter (fun { Slot = contract; Target = bound } ->
                                                addReference contract

                                                if
                                                    conformance.GenericParameters.IsEmpty
                                                    && not (definitions.ContainsKey bound)
                                                    && emittedCapsuleKeys.Contains bound
                                                then
                                                    conformanceMembers.Add bound |> ignore

                                                addReference bound)

                                        while pendingReferences.Count > 0 do
                                            let key = pendingReferences.Dequeue()
                                            let value = StableKey.value key

                                            for index = 0 to value.Length - 1 do
                                                if value[index] = '/' then
                                                    Map.tryFind (value.Substring(0, index)) ownerKeys
                                                    |> Option.iter addReference

                                            Map.tryFind key localDefinitionsByKey
                                            |> Option.iter includeDefinition

                                            Map.tryFind key localDefinitionsByParameter
                                            |> Option.iter includeDefinition

                                            Map.tryFind key localApplicationsByKey
                                            |> Option.iter (fun application ->
                                                if applications.TryAdd(key, application) then
                                                    addReference application.TemplateKey

                                                    application.ArgumentKeys |> List.iter addReference)

                                            Map.tryFind key availableTypeApplicationsByKey
                                            |> Option.iter (fun application ->
                                                addReference application.TemplateKey

                                                application.ArgumentKeys |> List.iter addReference)

                                            Map.tryFind key fixedArraysByKey
                                            |> Option.iter (fun array ->
                                                (array.ElementTypeKey :: extentDependencies array.Length)
                                                |> List.iter addReference)

                                            Map.tryFind key closureDeclarationsByKey
                                            |> Option.iter (
                                                (fun declaration ->
                                                    (declaration.ConstantParameters |> List.map snd)
                                                    @ declarationReferences declaration)
                                                >> List.iter addReference
                                            )

                                            Map.tryFind key conformancesByKey |> Option.iter includeConformance

                                            Map.tryFind key finiteConformancesByInterface
                                            |> Option.iter (List.iter includeConformance)

                                        let privateDeclarations =
                                            let definitionKeys = definitions.Keys |> Seq.toList |> Set.ofList

                                            let retainedDefinitionContractKeys =
                                                definitions.Values
                                                |> Seq.choose (fun definition ->
                                                    if
                                                        definition.CompilerPrimitive.IsSome
                                                        || definition.ConcurrencyPrimitive.IsSome
                                                        || definition.RuntimeLinkRole.IsSome
                                                        || definition.EntersRuntimeHost
                                                        || definition.UnsafeCallerObligation
                                                        // GenericDefinition carries parameter identities only.
                                                        // Keep the source declaration as the authenticated
                                                        // ConstKind/value-type authority for private bodies.
                                                        || (Map.tryFind
                                                                definition.DefinitionKey
                                                                closureDeclarationsByKey
                                                            |> Option.exists (fun declaration ->
                                                                not declaration.ConstantParameters.IsEmpty))
                                                    then
                                                        Some definition.DefinitionKey
                                                    else
                                                        None)
                                                |> Set.ofSeq

                                            closureDeclarations
                                            |> List.map (fun declaration ->
                                                if
                                                    retainedDefinitionContractKeys.Contains
                                                        declaration.DeclarationKey
                                                then
                                                    { declaration with
                                                        GenericCapsule = None
                                                        CodeSymbol = None }
                                                else
                                                    declaration)
                                            |> List.filter (fun declaration ->
                                                let privateGenericMember =
                                                    privateGenericApplicationPrefixes
                                                    |> List.exists (fun prefix ->
                                                        (StableKey.value declaration.DeclarationKey)
                                                            .StartsWith(prefix, StringComparison.Ordinal))

                                                not (
                                                    match declaration.Shape with
                                                    | TypeDeclaration _ ->
                                                        publicTypeDeclarationKeys.Contains
                                                            declaration.DeclarationKey
                                                    | InterfaceDeclaration _ ->
                                                        (publicKeys.Contains declaration.DeclarationKey
                                                         || (externalDeclarationKeys.Contains
                                                                 declaration.DeclarationKey
                                                             && publicTypeReferences.Contains
                                                                 declaration.DeclarationKey))
                                                        && not privateGenericMember
                                                    | _ ->
                                                        publicKeys.Contains declaration.DeclarationKey
                                                        && not privateGenericMember
                                                )
                                                && (not (definitionKeys.Contains declaration.DeclarationKey)
                                                    || retainedDefinitionContractKeys.Contains
                                                        declaration.DeclarationKey)
                                                && references.Contains declaration.DeclarationKey)

                                        // Keep referenced type applications on the capsule even when
                                        // they are also in this package's public index. Iterator.Next
                                        // ResultType Option[Item] is public in Kernel; consumers that
                                        // re-emit the capsule do not have that public row.
                                        let privateTypeApplications =
                                            availableTypeApplications
                                            |> List.filter (fun application ->
                                                references.Contains application.TypeKey)

                                        let retainedGenerativeDomains =
                                            privateTypeApplications |> List.collect _.ArgumentKeys |> Set.ofList

                                        localApplicationsByKey
                                        |> Map.values
                                        |> Seq.filter (fun application ->
                                            application.GenerativeDomain
                                            |> Option.exists retainedGenerativeDomains.Contains)
                                        |> Seq.iter (fun application ->
                                            applications.TryAdd(application.ApplicationKey, application)
                                            |> ignore)

                                        let privateFixedArrays =
                                            ((externalGenerics |> List.collect _.PrivateFixedArrays)
                                             @ fixedArrays)
                                            |> List.distinctBy _.TypeKey
                                            |> List.filter (fun array ->
                                                references.Contains array.TypeKey
                                                && not (publicFixedArrayKeys.Contains array.TypeKey))

                                        let privateConformances =
                                            ((externalGenerics |> List.collect _.PrivateConformances)
                                             @ conformances)
                                            |> List.distinctBy _.ConformanceKey
                                            |> List.filter (fun conformance ->
                                                references.Contains conformance.ConformanceKey
                                                && not (
                                                    publicConformanceKeys.Contains conformance.ConformanceKey
                                                ))

                                        let value =
                                            let privateClosure =
                                                [ yield! privateDeclarations |> List.map _.DeclarationKey
                                                  yield! privateTypeApplications |> List.map _.TypeKey
                                                  yield! privateFixedArrays |> List.map _.TypeKey
                                                  yield! privateConformances |> List.map _.ConformanceKey
                                                  yield!
                                                      capsule.Definitions
                                                      |> List.choose (fun definition' ->
                                                          if
                                                              definition'.DefinitionKey = capsule.DefinitionKey
                                                          then
                                                              None
                                                          else
                                                              Some definition'.DefinitionKey)
                                                  yield! applications.Values |> Seq.map _.ApplicationKey ]
                                                |> List.distinct
                                                |> List.sort

                                            let privateRelationInputs =
                                                privateConformances
                                                |> List.collect (fun conformance ->
                                                    conformance.AssociatedItems
                                                    |> List.choose (function
                                                        | _, AssociatedRelationContract hash -> Some hash
                                                        | _ -> None))

                                            { capsule with
                                                Definitions = definitions.Values |> Seq.toList
                                                Applications = applications.Values |> Seq.toList
                                                PrivateClosure = privateClosure
                                                RelationInputs =
                                                    capsule.RelationInputs @ privateRelationInputs
                                                    |> List.distinct
                                                    |> List.sort
                                                PrivateDeclarations = privateDeclarations
                                                PrivateTypeApplications = privateTypeApplications
                                                PrivateFixedArrays = privateFixedArrays
                                                PrivateConformances = privateConformances }

                                        { value with
                                            Hash = encodeGeneric value |> ContentHash.ofBytes }

                                    let externalCapsulesByDefinition =
                                        externalGenerics
                                        |> List.collect (fun capsule ->
                                            capsule.Definitions
                                            |> List.map (fun definition -> definition.DefinitionKey, capsule))
                                        |> Map.ofList

                                    let closeExecutable capsule =
                                        let definitions = Dictionary<StableKey, GenericDefinition>()

                                        let applications = Dictionary<StableKey, GenericFunctionApplication>()

                                        let privateClosure = HashSet<StableKey>(capsule.PrivateClosure)

                                        let privateDeclarations = Dictionary<StableKey, DeclarationContract>()

                                        let privateTypeApplications =
                                            Dictionary<StableKey, TypeApplicationContract>()

                                        let privateFixedArrays = Dictionary<StableKey, FixedArrayContract>()

                                        let privateConformances = Dictionary<StableKey, ConformanceContract>()

                                        let pending = Queue<GenericFunctionApplication>()

                                        capsule.Definitions
                                        |> List.iter (fun definition ->
                                            definitions[definition.DefinitionKey] <- definition)

                                        capsule.Applications
                                        |> List.iter (fun application ->
                                            applications[application.ApplicationKey] <- application

                                            pending.Enqueue application)

                                        capsule.PrivateDeclarations
                                        |> List.iter (fun value ->
                                            privateDeclarations[value.DeclarationKey] <- value)

                                        capsule.PrivateTypeApplications
                                        |> List.iter (fun value ->
                                            privateTypeApplications[value.TypeKey] <- value)

                                        capsule.PrivateFixedArrays
                                        |> List.iter (fun value -> privateFixedArrays[value.TypeKey] <- value)

                                        capsule.PrivateConformances
                                        |> List.iter (fun value ->
                                            privateConformances[value.ConformanceKey] <- value)

                                        while pending.Count > 0 do
                                            let application = pending.Dequeue()

                                            match
                                                Map.tryFind application.TemplateKey externalCapsulesByDefinition
                                            with
                                            | Some external ->
                                                external.PrivateClosure
                                                |> List.iter (privateClosure.Add >> ignore)

                                                external.PrivateDeclarations
                                                |> List.iter (fun value ->
                                                    privateDeclarations[value.DeclarationKey] <- value)

                                                external.PrivateTypeApplications
                                                |> List.iter (fun value ->
                                                    privateTypeApplications[value.TypeKey] <- value)

                                                external.PrivateFixedArrays
                                                |> List.iter (fun value ->
                                                    privateFixedArrays[value.TypeKey] <- value)

                                                external.PrivateConformances
                                                |> List.iter (fun value ->
                                                    privateConformances[value.ConformanceKey] <- value)

                                                external.Definitions
                                                |> List.iter (fun definition ->
                                                    definitions.TryAdd(definition.DefinitionKey, definition)
                                                    |> ignore)

                                                external.Applications
                                                |> List.iter (fun nested ->
                                                    if not (applications.ContainsKey nested.ApplicationKey) then
                                                        applications[nested.ApplicationKey] <- nested

                                                        pending.Enqueue nested)
                                            | _ -> ()

                                        { capsule with
                                            Definitions = definitions.Values |> Seq.toList
                                            Applications = applications.Values |> Seq.toList
                                            PrivateClosure = privateClosure |> Seq.toList
                                            PrivateDeclarations = privateDeclarations.Values |> Seq.toList
                                            PrivateTypeApplications =
                                                privateTypeApplications.Values |> Seq.toList
                                            PrivateFixedArrays = privateFixedArrays.Values |> Seq.toList
                                            PrivateConformances = privateConformances.Values |> Seq.toList }

                                    let generics =
                                        genericCapsules
                                        |> Map.toList
                                        |> List.choose (fun (functionId, capsule) ->
                                            // Directory inherits Iterator.Map/Filter/Collect. The
                                            // default stays an imported generic, but Collect's
                                            // executable helpers (CollectIntoList and its List[I.Item]
                                            // applications) live in Kernel private collections.
                                            // closeExecutable copies those identities before the
                                            // consumer closure is rebuilt; stripping them first
                                            // makes isType fail and reports BKI229.
                                            if
                                                importedConformanceTemplateIds.Contains functionId
                                                || publicGenericRoots.Contains functionId
                                            then
                                                Some(closeExecutable capsule |> closeCapsule)
                                            else
                                                None)

                                    let genericHashes =
                                        generics
                                        |> List.map (fun capsule -> capsule.DefinitionKey, capsule.Hash)
                                        |> Map.ofList

                                    let genericParameterHashes =
                                        generics
                                        |> List.collect (fun capsule ->
                                            capsule.Definitions
                                            |> List.collect (fun definition ->
                                                definition.GenericParameters
                                                |> List.map (fun parameter -> parameter, capsule.Hash)))
                                        |> Map.ofList

                                    // Imported interface declarations authenticate the arity
                                    // of associated slots used by exported generic relays.
                                    // Retaining only their applications loses that authority.
                                    let publicDeclarations =
                                        allDeclarations
                                        |> List.filter (fun declaration ->
                                            not (
                                                privateGenericApplicationPrefixes
                                                |> List.exists (fun prefix ->
                                                    (StableKey.value declaration.DeclarationKey)
                                                        .StartsWith(prefix, StringComparison.Ordinal))
                                            )
                                            && (match declaration.Shape with
                                                | TypeDeclaration _ ->
                                                    publicTypeDeclarationKeys.Contains
                                                        declaration.DeclarationKey
                                                | _ -> true)
                                            && (publicKeys.Contains declaration.DeclarationKey
                                                || (match declaration.Shape with
                                                    | TypeDeclaration _
                                                    | FunctionDeclaration _ ->
                                                        publicTypeReferences.Contains declaration.DeclarationKey
                                                    | InterfaceDeclaration _ ->
                                                        externalDeclarationKeys.Contains
                                                            declaration.DeclarationKey
                                                        && publicTypeReferences.Contains
                                                            declaration.DeclarationKey
                                                    | _ -> false)))
                                        |> List.map (fun declaration ->
                                            let capsule =
                                                Map.tryFind declaration.DeclarationKey genericHashes
                                                |> Option.orElseWith (fun () ->
                                                    match declaration.Shape with
                                                    | TypeDeclaration shape ->
                                                        match shape.Kind with
                                                        | CallableTypeContract(_,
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
                                                                               _) ->
                                                            result :: (failure |> Option.toList) @ parameters
                                                            |> List.choose (fun key ->
                                                                Map.tryFind key genericParameterHashes)
                                                            |> List.distinct
                                                            |> function
                                                                | [ hash ] -> Some hash
                                                                | _ -> None
                                                        | _ -> None
                                                    | _ -> None)

                                            match capsule with
                                            | Some hash ->
                                                { declaration with
                                                    GenericCapsule = Some hash }
                                            | None -> declaration)

                                    let opaqueRepresentations =
                                        publicDeclarations
                                        |> List.filter (fun declaration ->
                                            (match declaration.Shape with
                                             | TypeDeclaration { Kind = OpaqueInlineContract } -> true
                                             | _ -> false))

                                    let publicDeclarations =
                                        publicDeclarations
                                        |> List.map (fun declaration ->
                                            match declaration.Shape with
                                            | TypeDeclaration({ Kind = OpaqueInlineContract } as shape) ->
                                                { declaration with
                                                    Shape = TypeDeclaration { shape with Fields = [] } }
                                            | _ -> declaration)

                                    let requiredGenericCapsules = HashSet<ContentHash>()

                                    let requireCapsules declarations =
                                        declarations
                                        |> List.choose _.GenericCapsule
                                        |> List.iter (requiredGenericCapsules.Add >> ignore)

                                    requireCapsules publicDeclarations

                                    generics |> List.collect _.PrivateDeclarations |> requireCapsules

                                    let mutable closureChanged = true

                                    while closureChanged do
                                        closureChanged <- false

                                        externalGenerics
                                        |> List.filter (fun capsule ->
                                            requiredGenericCapsules.Contains capsule.Hash)
                                        |> List.collect _.PrivateDeclarations
                                        |> List.choose _.GenericCapsule
                                        |> List.iter (fun hash ->
                                            closureChanged <- requiredGenericCapsules.Add hash || closureChanged)

                                    let generics =
                                        generics
                                        @ (externalGenerics
                                           |> List.filter (fun capsule ->
                                               requiredGenericCapsules.Contains capsule.Hash))
                                        |> List.distinctBy _.Hash

                                    match projectionProblem with
                                    | Some problem -> Error problem
                                    | None ->
                                        Ok(
                                            { Package = package
                                              Cohort = cohort
                                              Declarations = publicDeclarations
                                              OpaqueRepresentations = opaqueRepresentations
                                              TypeApplications = publicTypeApplications
                                              FixedArrays = publicFixedArrays
                                              Conformances = publicConformances
                                              Relations =
                                                externalRelations @ (relationSummaries.Values |> Seq.toList)
                                                |> List.distinctBy _.Hash
                                              Generics = generics
                                              Targets = targets
                                              Tooling = tooling
                                              Native = native },
                                            emittedSymbols
                                        ))))))))
