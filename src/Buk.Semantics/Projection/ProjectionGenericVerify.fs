// What this file is:
// ProjectionGenericVerify checks a decoded executable capsule.
// What it does:
// Checks private identity closure, executable contracts, unsafe evidence and generative metadata.
// Why and how:
// Explicit public/reference/relation facts remove archive coupling; success returns raw data and cannot mint authenticated provenance.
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

module internal ProjectionGenericVerify =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex
    open ProjectionIndexVerify
    open ProjectionConformanceVerify

    let verifyCapsule
        (package: StableKey)
        (bundleCohort: string)
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        (hasGeneric: ContentHash -> bool)
        (resolveRelation: ContentHash -> Result<RelationSummary, BkiError>)
        (hash: ContentHash)
        (expectedCohort: string)
        (capsule: GenericCapsule)
        =
        let rec nodes values =
            values |> List.collect (fun value -> value :: nodes value.Children)

        let nestedKey prefix category name =
            StableKey.create $"{StableKey.value prefix}/{category}/{name}"
            |> Result.toOption

        let declarationKeys (declaration: DeclarationContract) =
            let nested =
                match declaration.Shape with
                | ConstantDeclaration _ -> []
                | TypeDeclaration shape ->
                    [ yield! shape.GenericParameters |> List.map snd
                      match shape.Kind with
                      | OpaqueContract _ -> yield! nestedKey declaration.DeclarationKey "field" "Value" |> Option.toList
                      | _ -> ()
                      for field in shape.Fields do
                          yield! nestedKey declaration.DeclarationKey "field" field.Name |> Option.toList
                      for case' in shape.Cases do
                          match nestedKey declaration.DeclarationKey "case" case'.Name with
                          | None -> ()
                          | Some caseKey ->
                              yield caseKey

                              for field in case'.Fields do
                                  yield! nestedKey caseKey "field" field.Name |> Option.toList ]
                | TypeAliasDeclaration shape -> shape.GenericParameters |> List.map snd
                | InterfaceDeclaration shape ->
                    shape.SelfTypeKey :: (shape.GenericParameters |> List.map snd)
                    @ (shape.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                    @ (shape.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                    @ (shape.Methods
                       |> List.collect (fun method' -> method'.MemberKey :: (method'.GenericParameters |> List.map snd)))
                | FunctionDeclaration shape -> shape.GenericParameters |> List.map snd

            declaration.DeclarationKey :: nested

        let declarationReferences (declaration: DeclarationContract) =
            declaration.Relations |> ignore

            match declaration.Shape with
            | ConstantDeclaration(typeKey, _) -> [ typeKey ]
            | TypeDeclaration shape ->
                (match shape.Kind with
                 | OpaqueContract key -> [ key ]
                 | CFunctionPointerContract(_, parameters, result) -> result :: parameters
                 | CallableTypeContract(_, _, _, _, _, _, _, _, _, parameters, result, failure, _, _) ->
                     result :: (failure |> Option.toList) @ parameters
                 | _ -> [])
                @ (shape.Fields |> List.map _.TypeKey)
                @ (shape.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey))
            | TypeAliasDeclaration shape -> shape.TargetTypeKey :: (shape.GenericParameters |> List.map snd)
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
                shape.SelfTypeKey
                :: (shape.Constraints
                    |> List.collect (fun constraint' ->
                        constraint'.SubjectTypeKey
                        :: constraint'.InterfaceKey
                        :: constraint'.ArgumentTypeKeys))
                @ (shape.AssociatedTypes
                   |> List.collect (fun (_, key, value) -> key :: Option.toList value))
                @ (shape.AssociatedConstructors
                   |> List.collect (fun (_, key, _, value) -> key :: Option.toList value))
                @ (shape.AssociatedConsts |> List.map (fun (_, key, _) -> key))
                @ (shape.Methods
                   |> List.collect (fun method' ->
                       method'.ResultType :: (method'.FailureType |> Option.toList)
                       @ (method'.Parameters |> List.map _.TypeKey)))

        let allDeclarations = declarations @ capsule.PrivateDeclarations

        let allTypeApplications = (typeApplications @ capsule.PrivateTypeApplications)

        let allFixedArrays = fixedArrays @ capsule.PrivateFixedArrays

        let allTypeIndex =
            projectedTypeIndex allDeclarations allTypeApplications allFixedArrays

        let dispositionCopy =
            projectedDispositionCopy allDeclarations allTypeApplications allFixedArrays

        let allConformances = (conformances @ capsule.PrivateConformances)

        let duplicate key values =
            values |> List.countBy key |> List.exists (fun (_, count) -> count <> 1)

        let publicDeclarationKeys =
            declarations |> List.collect declarationKeys |> Set.ofList

        let publicSemanticKeys =
            Set.unionMany
                [ publicDeclarationKeys
                  typeApplications |> List.map _.TypeKey |> Set.ofList
                  fixedArrays |> List.map _.TypeKey |> Set.ofList
                  conformances
                  |> List.collect (fun conformance -> conformance.ConformanceKey :: conformance.GenericParameters)
                  |> Set.ofList ]

        let privateDeclarationKeys =
            capsule.PrivateDeclarations |> List.collect declarationKeys |> Set.ofList

        let privateRootDeclarationKeys =
            capsule.PrivateDeclarations |> List.map _.DeclarationKey |> Set.ofList

        let definitionKeys = capsule.Definitions |> List.map _.DefinitionKey |> Set.ofList

        let applicationKeys =
            capsule.Applications |> List.map _.ApplicationKey |> Set.ofList

        let generativeDomains = capsule.Applications |> List.choose _.GenerativeDomain

        let functionReferences =
            (capsule.Definitions
             |> List.collect (fun definition -> definition.Body |> nodes |> List.collect _.Keys))
            @ (allConformances |> List.collect _.MemberBindings |> List.map snd)
            |> Set.ofList

        let invalidUnreferencedApplication =
            capsule.Applications
            |> List.exists (fun application -> not (functionReferences.Contains application.ApplicationKey))

        let generativeDomainPrefix =
            allDeclarations
            |> List.tryFind (fun declaration -> declaration.DeclarationKey = capsule.DefinitionKey)
            |> Option.map (fun declaration -> StableKey.value declaration.ModuleKey + "/generative/")

        let invalidGenerativeDomainKey =
            generativeDomains
            |> List.exists (fun domain ->
                match generativeDomainPrefix with
                | None -> true
                | Some prefix ->
                    let value = StableKey.value domain

                    not (value.StartsWith(prefix, StringComparison.Ordinal))
                    || not (Regex.IsMatch(value.Substring(prefix.Length), "^(0|[1-9][0-9]*)$")))

        let invalidEscapingGenerativeCallable =
            allDeclarations
            |> List.exists (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration type' ->
                    match type'.Kind with
                    | CallableTypeContract(_, _, true, _, _, _, _, _, _, _, _, _, _, _) ->
                        generativeDomains
                        |> List.exists (fun domain ->
                            projectedTypeContainsIndexed allTypeIndex Map.empty domain declaration.DeclarationKey
                            |> fun (found, exceeded) -> found || exceeded)
                    | CFunctionPointerContract _ ->
                        generativeDomains
                        |> List.exists (fun domain ->
                            projectedTypeContainsIndexed allTypeIndex Map.empty domain declaration.DeclarationKey
                            |> fun (found, exceeded) -> found || exceeded)
                    | _ -> false
                | _ -> false)

        let occupiedIdentityKeys =
            Set.unionMany
                [ publicSemanticKeys
                  privateDeclarationKeys
                  capsule.PrivateTypeApplications |> List.map _.TypeKey |> Set.ofList
                  capsule.PrivateFixedArrays |> List.map _.TypeKey |> Set.ofList
                  capsule.PrivateConformances
                  |> List.collect (fun conformance -> conformance.ConformanceKey :: conformance.GenericParameters)
                  |> Set.ofList
                  definitionKeys
                  applicationKeys
                  capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList ]

        let invalidIdentity =
            duplicate (fun (value: GenericDefinition) -> value.DefinitionKey) capsule.Definitions
            || duplicate (fun (value: GenericFunctionApplication) -> value.ApplicationKey) capsule.Applications
            || duplicate (fun (value: DeclarationContract) -> value.DeclarationKey) capsule.PrivateDeclarations
            || duplicate (fun (value: TypeApplicationContract) -> value.TypeKey) capsule.PrivateTypeApplications
            || duplicate (fun (value: FixedArrayContract) -> value.TypeKey) capsule.PrivateFixedArrays
            || duplicate (fun (value: ConformanceContract) -> value.ConformanceKey) capsule.PrivateConformances
            || not (Set.intersect publicSemanticKeys privateRootDeclarationKeys).IsEmpty
            || capsule.PrivateTypeApplications
               |> List.exists (fun application ->
                   publicSemanticKeys.Contains application.TypeKey
                   || privateRootDeclarationKeys.Contains application.TypeKey)
            || capsule.PrivateFixedArrays
               |> List.exists (fun array ->
                   publicSemanticKeys.Contains array.TypeKey
                   || privateRootDeclarationKeys.Contains array.TypeKey)
            || capsule.PrivateConformances
               |> List.exists (fun conformance ->
                   publicSemanticKeys.Contains conformance.ConformanceKey
                   || privateRootDeclarationKeys.Contains conformance.ConformanceKey)
            || not (Set.intersect definitionKeys applicationKeys).IsEmpty
            || not (Set.intersect (generativeDomains |> Set.ofList) occupiedIdentityKeys).IsEmpty
            || invalidGenerativeDomainKey

        let referenced =
            (capsule.Definitions
             |> List.collect (fun definition ->
                 definition.DefinitionKey :: definition.GenericParameters
                 @ (definition.Parameters |> List.map _.TypeKey)
                 @ [ definition.ResultType ]
                 @ (definition.FailureType |> Option.toList)
                 @ (definition.Constraints
                    |> List.collect (fun constraint' ->
                        constraint'.SubjectTypeKey
                        :: constraint'.InterfaceKey
                        :: constraint'.ArgumentTypeKeys))
                 @ (definition.TakeFailureDispositions
                    |> List.collect (fun (_, dispositions) ->
                        dispositions
                        |> List.choose (function
                            | ReturnedContract -> None
                            | TransferredContract key
                            | DischargedContract key
                            | EnvironmentDischargedContract key
                            | CommittedContract key
                            | InvokedContract key -> Some key)))
                 @ (definition.Body
                    |> nodes
                    |> List.collect (fun node -> node.NodeTypeKey :: node.Keys))))
            @ (capsule.Applications
               |> List.collect (fun application ->
                   [ application.ApplicationKey; application.TemplateKey ]
                   @ application.ArgumentKeys
                   @ (application.GenerativeDomain |> Option.toList)))
            @ (capsule.PrivateDeclarations
               |> List.collect (fun declaration -> declarationKeys declaration @ declarationReferences declaration))
            @ (capsule.PrivateTypeApplications
               |> List.collect (fun application ->
                   application.TypeKey :: application.TemplateKey :: application.ArgumentKeys))
            @ (capsule.PrivateFixedArrays
               |> List.collect (fun array -> [ array.TypeKey; array.ElementTypeKey ]))
            @ (capsule.PrivateConformances
               |> List.collect (fun conformance ->
                   conformance.ConformanceKey
                   :: conformance.TargetTypeKey
                   :: conformance.InterfaceKey
                   :: conformance.InterfaceArguments
                   @ (conformance.Constraints
                      |> List.collect (fun prerequisite ->
                          prerequisite.SubjectTypeKey
                          :: prerequisite.InterfaceKey
                          :: prerequisite.ArgumentTypeKeys))
                   @ (conformance.MemberBindings
                      |> List.collect (fun (left, right) -> [ left; right ]))))
            |> Set.ofList

        let declarationsByKey =
            allDeclarations
            |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
            |> Map.ofList

        let allTypeApplicationsByKey =
            allTypeApplications
            |> List.map (fun application -> application.TypeKey, application)
            |> Map.ofList

        let allFixedArraysByKey =
            allFixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

        let typeOwnerKeys =
            Set.union
                (allDeclarations
                 |> List.choose (fun declaration ->
                     match declaration.Shape with
                     | TypeDeclaration _ -> Some declaration.DeclarationKey
                     | _ -> None)
                 |> Set.ofList)
                (allTypeApplicationsByKey.Keys |> Set.ofSeq)

        let genericParameterKeys =
            (capsule.Definitions |> List.collect _.GenericParameters)
            @ (allConformances |> List.collect _.GenericParameters)
            |> Set.ofList

        let allowed =
            let applicationKeys =
                allTypeApplications
                |> List.collect (fun application ->
                    Map.tryFind application.TemplateKey declarationsByKey
                    |> Option.map (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration shape ->
                            [ for field in shape.Fields do
                                  yield! nestedKey application.TypeKey "field" field.Name |> Option.toList
                              for case' in shape.Cases do
                                  match nestedKey application.TypeKey "case" case'.Name with
                                  | None -> ()
                                  | Some caseKey ->
                                      yield caseKey

                                      for field in case'.Fields do
                                          yield! nestedKey caseKey "field" field.Name |> Option.toList ]
                        | _ -> [])
                    |> Option.defaultValue [])

            Set.unionMany
                [ allDeclarations |> List.collect declarationKeys |> Set.ofList
                  (allTypeApplications |> List.map _.TypeKey) @ applicationKeys |> Set.ofList
                  allFixedArrays |> List.map _.TypeKey |> Set.ofList
                  allConformances
                  |> List.collect (fun conformance -> conformance.ConformanceKey :: conformance.GenericParameters)
                  |> Set.ofList
                  capsule.Definitions |> List.map _.DefinitionKey |> Set.ofList
                  capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList
                  capsule.Applications |> List.map _.ApplicationKey |> Set.ofList
                  capsule.Applications |> List.choose _.GenerativeDomain |> Set.ofList ]

        let definitions =
            capsule.Definitions
            |> List.map (fun definition -> definition.DefinitionKey, definition)
            |> Map.ofList

        let isType key =
            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) |> Option.isSome
            || allTypeApplicationsByKey.ContainsKey key
            || allFixedArraysByKey.ContainsKey key
            || genericParameterKeys.Contains key
            || (Map.tryFind key declarationsByKey
                |> Option.exists (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration _
                    | TypeAliasDeclaration _ -> true
                    | _ -> false))

        let isInfallibleFunction key =
            (Map.tryFind key declarationsByKey
             |> Option.exists (fun declaration ->
                 match declaration.Shape with
                 | FunctionDeclaration function' -> function'.FailureType.IsNone
                 | _ -> false))
            || (Map.tryFind key definitions |> Option.exists (_.FailureType.IsNone))

        let resolvedCapsuleTypeShape =
            resolvedTypeShapeTable allDeclarations allTypeApplications

        let isTakeCallable key =
            resolvedCapsuleTypeShape key
            |> Option.exists (fun shape ->
                match shape.Kind with
                | CallableTypeContract(_, _, _, _, _, _, _, Take, _, _, _, _, _, _) -> true
                | _ -> false)

        let invalidDefinitionContract (definition: GenericDefinition) =
            match Map.tryFind definition.DefinitionKey declarationsByKey with
            | Some declaration ->
                genericDefinitionMatchesDeclaration hash capsule.DefinitionKey definition declaration
                |> not
            | None ->
                definition.DefinitionKey = capsule.DefinitionKey
                || definition.CompilerPrimitive.IsSome
                || definition.ConcurrencyPrimitive.IsSome
                || definition.RuntimeLinkRole.IsSome
                || definition.EntersRuntimeHost
                || definition.UnsafeCallerObligation

        let invalidDefinitionContractKey =
            capsule.Definitions
            |> List.tryFind invalidDefinitionContract
            |> Option.map _.DefinitionKey

        let functionApplicationsByKey =
            capsule.Applications
            |> List.map (fun application -> application.ApplicationKey, application)
            |> Map.ofList

        let functionUnsafeCache = Dictionary<StableKey, bool option>()
        let mutable functionUnsafeWork = 0

        let functionUnsafe key =
            match functionUnsafeCache.TryGetValue key with
            | true, result -> result
            | _ ->
                let path = ResizeArray<StableKey>()
                let visiting = HashSet<StableKey>()
                let mutable current = Some key
                let mutable result = None
                let mutable done' = false

                while current.IsSome && not done' do
                    functionUnsafeWork <- functionUnsafeWork + 1

                    if functionUnsafeWork > 1048576 then
                        done' <- true
                    else
                        let candidate = current.Value

                        match functionUnsafeCache.TryGetValue candidate with
                        | true, cached ->
                            result <- cached
                            done' <- true
                        | _ when not (visiting.Add candidate) -> done' <- true
                        | _ ->
                            path.Add candidate

                            match Map.tryFind candidate definitions with
                            | Some definition ->
                                result <- Some definition.UnsafeCallerObligation
                                done' <- true
                            | None ->
                                match Map.tryFind candidate declarationsByKey with
                                | Some { Shape = FunctionDeclaration contract } ->
                                    result <- Some contract.UnsafeCallerObligation
                                    done' <- true
                                | _ ->
                                    current <-
                                        Map.tryFind candidate functionApplicationsByKey |> Option.map _.TemplateKey

                                    if current.IsNone then
                                        done' <- true

                for candidate in path do
                    functionUnsafeCache[candidate] <- result

                result

        let callableUnsafe key =
            resolvedCapsuleTypeShape key
            |> Option.bind (fun shape ->
                match shape.Kind with
                | CallableTypeContract(unsafe', _, _, _, _, _, _, _, _, _, _, _, _, _) -> Some unsafe'
                | _ -> None)

        let validUnsafeCallEvidence required owner target category (node: GenericHirNode) =
            match required, node.Numbers, node.Texts with
            | false, [], [] -> true
            | true, [ start; length ], [ evidenceOwner; evidenceTarget; evidenceCategory; reason ] ->
                start >= 0L
                && start <= int64 Int32.MaxValue
                && length >= 0L
                && length <= int64 Int32.MaxValue
                && evidenceOwner = StableKey.value owner
                && evidenceTarget = StableKey.value target
                && evidenceCategory = category
                && not (String.IsNullOrWhiteSpace reason)
            | _ -> false

        let invalidUnsafeCallEvidence =
            capsule.Definitions
            |> List.tryPick (fun definition ->
                definition.Body
                |> nodes
                |> List.tryFind (fun node ->
                    match node.Kind, node.Keys, node.Children with
                    | "call", target :: _, _
                    | "function.address", [ target ], _ ->
                        functionUnsafe target
                        |> Option.forall (fun required ->
                            not (validUnsafeCallEvidence required definition.DefinitionKey target "function" node))
                    | "callable.call", _, callable :: _ ->
                        callableUnsafe callable.NodeTypeKey
                        |> Option.forall (fun required ->
                            not (
                                validUnsafeCallEvidence
                                    required
                                    definition.DefinitionKey
                                    callable.NodeTypeKey
                                    "callable"
                                    node
                            ))
                    | _ -> false))

        let scopedTypeEscapes substitutions forbiddenTypes (definition: GenericDefinition) =
            let containsForbidden key =
                forbiddenTypes
                |> List.exists (fun marker ->
                    projectedTypeContainsIndexed allTypeIndex substitutions marker key
                    |> fun (found, exceeded) -> found || exceeded)

            definition.Body
            |> nodes
            |> List.exists (fun node ->
                if node.Kind = "closed-thunk.capture" then
                    node.Children |> List.exists (_.NodeTypeKey >> containsForbidden)
                elif node.Kind = "opaque-pack" || node.Kind = "erased-pack" then
                    node.Keys |> List.tryHead |> Option.exists containsForbidden
                else
                    false)

        let invalidGenerativeDefinition (definition: GenericDefinition) =
            let declaration = Map.tryFind definition.DefinitionKey declarationsByKey

            let constructorParameters =
                declaration |> Option.map _.ConstructorParameters |> Option.defaultValue []

            let exactOwner =
                declaration
                |> Option.bind (fun declaration ->
                    match declaration.Shape with
                    | FunctionDeclaration _ -> tryExactProjectedOwner typeOwnerKeys declaration
                    | _ -> None)

            let forbiddenScopedTypes =
                [ yield! generativeDomains
                  yield! definition.GenerativeParameter |> Option.toList ]
                |> List.distinct

            not (
                validProjectedGenerativeContract
                    allDeclarations
                    allTypeApplications
                    allFixedArrays
                    (Some allTypeIndex)
                    constructorParameters
                    exactOwner
                    definition.GenericParameters
                    definition.GenerativeParameter
                    definition.ConcurrencyPrimitive
                    definition.Parameters
                    definition.TakeFailureDispositions
                    definition.ResultType
                    definition.FailureType
                    definition.Constraints
            )
            || (definition.GenerativeParameter.IsSome && exactOwner.IsNone)
            || scopedTypeEscapes Map.empty forbiddenScopedTypes definition

        let invalidDefinitionAccess (definition: GenericDefinition) =
            let hasReceiver =
                definition.Parameters
                |> List.tryHead
                |> Option.exists (fun parameter -> parameter.Name = "self")

            let parameterArray = List.toArray definition.Parameters

            let mode place =
                match place.Root with
                | ReceiverRoot when hasReceiver && parameterArray.Length > 0 -> Some parameterArray[0].Mode
                | ParameterRoot index ->
                    let index = index + if hasReceiver then 1 else 0

                    if index >= 0 && index < parameterArray.Length then
                        Some parameterArray[index].Mode
                    else
                        None
                | _ -> None

            definition.Accesses
            <> (definition.Accesses |> AccessSummary.create |> AccessSummary.accesses)
            || not (
                validBoundaryPlacePaths
                    allDeclarations
                    allTypeApplications
                    hasReceiver
                    definition.Parameters
                    (definition.Accesses |> List.map _.Target)
            )
            || (definition.Accesses
                |> List.exists (fun access ->
                    match access.AccessKind, mode access.Target with
                    | AccessLook, Some _
                    | AccessRetain, Some _
                    | AccessChange, Some Change
                    | AccessChange, Some Take
                    | AccessInvalidate, Some Change
                    | AccessInvalidate, Some Take
                    | AccessTake, Some Take -> false
                    | _ -> true))

        let invalidDefinitionDispositions (definition: GenericDefinition) =
            let parameterArray = List.toArray definition.Parameters

            let takeIndices =
                definition.Parameters
                |> List.indexed
                |> List.choose (fun (index, parameter) ->
                    if parameter.Mode = Take && not (dispositionCopy parameter.TypeKey) then
                        Some index
                    else
                        None)

            let rows = definition.TakeFailureDispositions

            (if definition.FailureType.IsSome then
                 rows |> List.map fst <> takeIndices
             else
                 not rows.IsEmpty)
            || rows <> (rows |> List.distinct |> List.sort)
            || (rows
                |> List.exists (fun (index, dispositions) ->
                    if index < 0 || index >= parameterArray.Length then
                        true
                    else
                        let parameter = parameterArray[index]

                        dispositions.IsEmpty
                        || dispositions <> (dispositions |> List.distinct |> List.sort)
                        || (dispositions
                            |> List.exists (
                                validDispositionCategory
                                    isType
                                    isInfallibleFunction
                                    isTakeCallable
                                    false
                                    parameter.TypeKey
                                >> not
                            ))))

        let invalidDefinition =
            capsule.Definitions
            |> List.exists (fun definition ->
                definition.Body.IsEmpty
                || invalidGenerativeDefinition definition
                || invalidDefinitionAccess definition
                || invalidDefinitionDispositions definition
                || (definition.GenerativeParameter
                    |> Option.exists (fun marker -> definition.GenericParameters |> List.contains marker |> not))
                || ((definition.Parameters
                     |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                     |> List.length) > 1)
                || (definition.Parameters
                    |> List.exists (fun parameter ->
                        let builtin key =
                            BuiltinTypeIdentity.tryParseStableKey (StableKey.value key)

                        let allocator = builtin parameter.TypeKey = Some BuiltinTypeIdentity.Allocator

                        let constrainedAllocator =
                            definition.Constraints
                            |> List.exists (fun constraint' ->
                                constraint'.SubjectTypeKey = parameter.TypeKey
                                && builtin constraint'.InterfaceKey = Some BuiltinTypeIdentity.Allocator
                                && constraint'.ArgumentTypeKeys.IsEmpty)

                        match parameter.Role with
                        | Ordinary -> allocator && parameter.Mode <> Look
                        | UsingCapability -> allocator || parameter.Mode <> Look
                        | StorageDestination -> (not allocator && not constrainedAllocator) || parameter.Mode <> Look))
                || not (
                    let hasReceiver =
                        definition.Parameters
                        |> List.tryHead
                        |> Option.exists (fun parameter -> parameter.Name = "self")

                    validLockOrderPathsIndexed
                        declarationsByKey
                        allTypeApplicationsByKey
                        hasReceiver
                        definition.Parameters
                        definition.LockOrder
                ))

        let invalidGenerativeApplications =
            invalidEscapingGenerativeCallable
            || not (ScopedRuntimeDomain.areFresh generativeDomains)
            || (capsule.Applications
                |> List.exists (fun application ->
                    let marker =
                        Map.tryFind application.TemplateKey definitions
                        |> Option.bind _.GenerativeParameter
                        |> Option.orElseWith (fun () ->
                            Map.tryFind application.TemplateKey declarationsByKey
                            |> Option.bind (fun declaration ->
                                match declaration.Shape with
                                | FunctionDeclaration contract -> contract.GenerativeParameter
                                | _ -> None))

                    let parameters =
                        Map.tryFind application.TemplateKey definitions
                        |> Option.map _.GenericParameters
                        |> Option.orElseWith (fun () ->
                            Map.tryFind application.TemplateKey declarationsByKey
                            |> Option.bind (fun declaration ->
                                match declaration.Shape with
                                | FunctionDeclaration contract -> Some(contract.GenericParameters |> List.map snd)
                                | _ -> None))
                        |> Option.defaultValue []

                    let markerIndex =
                        marker
                        |> Option.bind (fun marker -> parameters |> List.tryFindIndex ((=) marker))

                    let expected =
                        markerIndex
                        |> Option.bind (fun index -> application.ArgumentKeys |> List.tryItem index)

                    let leakedDomain =
                        match markerIndex, application.GenerativeDomain with
                        | Some index, Some _ ->
                            application.ArgumentKeys
                            |> List.indexed
                            |> List.exists (fun (argumentIndex, argument) ->
                                argumentIndex <> index
                                && (generativeDomains
                                    |> List.exists (fun domain ->
                                        projectedTypeContainsIndexed allTypeIndex Map.empty domain argument
                                        |> fun (found, exceeded) -> found || exceeded)))
                        | None, None -> false
                        | _ -> true

                    let instantiatedScopedTypeEscape =
                        match Map.tryFind application.TemplateKey definitions with
                        | Some definition when definition.GenericParameters.Length = application.ArgumentKeys.Length ->
                            let substitutions =
                                List.zip definition.GenericParameters application.ArgumentKeys |> Map.ofList

                            scopedTypeEscapes substitutions generativeDomains definition
                        | _ -> false

                    application.ApplicationKey
                    <> genericFunctionApplicationKey application.TemplateKey application.ArgumentKeys
                    || application.GenerativeDomain <> expected
                    || leakedDomain
                    || instantiatedScopedTypeEscape))

        let invalidDefinitionRelations =
            capsule.Definitions
            |> List.exists (fun definition ->
                definition.Relations
                |> List.map (fun hash -> resolveRelation hash)
                |> collect
                |> Result.bind (
                    List.collect (_.Descriptor >> RelationDescriptor.relations)
                    >> RelationDescriptor.create
                    >> Result.map ignore
                    >> Result.mapError (fun _ -> VerificationFailed "BKI205 invalid generic relation composition")
                )
                |> Result.isError)

        let invalidPrimitiveDefinition =
            capsule.Definitions |> List.exists (_.CompilerPrimitive >> Option.isSome)

        let privateIndex =
            verifySemanticIndex
                (fun relation ->
                    match resolveRelation relation with
                    | Ok _ -> true
                    | Error _ -> false)
                (fun generic -> generic = hash || hasGeneric generic)
                (Set.union
                    (capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList)
                    (Set.union
                        (capsule.Applications |> List.choose _.GenerativeDomain |> Set.ofList)
                        (capsule.PrivateConformances |> List.collect _.GenericParameters |> Set.ofList)))
                (Set.ofList (
                    (capsule.Definitions |> List.map _.DefinitionKey)
                    @ (capsule.Applications |> List.map _.ApplicationKey)
                ))
                allDeclarations
                allTypeApplications
                allFixedArrays
                allConformances

        let invalidPrivateConformance =
            capsule.PrivateConformances
            |> List.map (
                verifyConformanceSemanticsIndexed
                    (fun relation -> resolveRelation relation |> Result.toOption |> Option.map _.Descriptor)
                    declarationsByKey
                    allTypeApplications
                    allFixedArrays
                    (capsule.Definitions
                     |> List.map (fun definition -> definition.DefinitionKey, definition)
                     |> Map.ofList)
                    capsule.Applications
                    allConformances
            )
            |> collect
            |> Result.map ignore

        if capsule.Cohort <> expectedCohort || capsule.Cohort <> bundleCohort then
            Error(WrongCohort "BKI405 generic capsule cohort mismatch")
        elif
            capsule.PrivateClosure |> List.distinct |> List.length
            <> capsule.PrivateClosure.Length
        then
            Error(VerificationFailed "BKI204 duplicate generic private closure identity")
        elif
            capsule.RelationInputs @ (capsule.Definitions |> List.collect _.Relations)
            |> List.distinct
            |> List.exists (fun relation ->
                match resolveRelation relation with
                | Ok _ -> false
                | Error _ -> true)
        then
            Error(VerificationFailed "BKI205 generic capsule references an unverified relation")
        elif capsule.PrivateClosure |> List.exists (referenced.Contains >> not) then
            Error(VerificationFailed "BKI208 generic capsule private closure is not closed by verified IR")
        elif
            not (definitions.ContainsKey capsule.DefinitionKey)
            || invalidDefinition
            || invalidPrimitiveDefinition
        then
            Error(VerificationFailed "BKI229 generic capsule has invalid executable definitions")
        elif invalidDefinitionContractKey.IsSome then
            Error(
                VerificationFailed
                    $"BKI229 generic public contract disagrees with its executable definition: {StableKey.value invalidDefinitionContractKey.Value}"
            )
        elif invalidUnsafeCallEvidence.IsSome then
            let node = invalidUnsafeCallEvidence.Value

            let target =
                node.Keys
                |> List.tryHead
                |> Option.map StableKey.value
                |> Option.defaultValue "<callable>"

            Error(VerificationFailed $"BKI229 generic HIR unsafe call evidence is invalid: {node.Kind}:{target}")
        elif invalidDefinitionRelations then
            Error(VerificationFailed "BKI205 generic capsule has invalid relation composition")
        elif invalidGenerativeApplications then
            Error(VerificationFailed "BKI229 generic capsule has invalid generative application metadata")
        elif invalidIdentity then
            Error(VerificationFailed "BKI217 generic capsule has duplicate or colliding semantic identity")
        elif invalidUnreferencedApplication then
            Error(VerificationFailed "BKI229 generic capsule contains an unreachable function application")
        elif Result.isError privateIndex then
            privateIndex
            |> Result.mapError (fun problem ->
                VerificationFailed $"{problem}: generic capsule '{StableKey.value capsule.DefinitionKey}'")
            |> Result.map (fun () -> capsule)
        elif Result.isError invalidPrivateConformance then
            invalidPrivateConformance |> Result.map (fun () -> capsule)
        elif
            referenced
            |> Set.exists (fun key ->
                not (allowed.Contains key)
                && not (BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) |> Option.isSome)
                && (StableKey.value key).StartsWith(StableKey.value package + "/", StringComparison.Ordinal))
        then
            let undeclared =
                referenced
                |> Set.filter (fun key ->
                    not (allowed.Contains key)
                    && not (BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) |> Option.isSome)
                    && (StableKey.value key).StartsWith(StableKey.value package + "/", StringComparison.Ordinal))
                |> Set.toList
                |> List.map StableKey.value
                |> String.concat ", "

            Error(VerificationFailed $"BKI217 generic capsule references undeclared semantic identity: {undeclared}")
        else
            Ok capsule
