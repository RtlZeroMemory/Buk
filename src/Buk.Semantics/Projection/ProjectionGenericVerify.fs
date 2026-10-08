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

    let private nestedKey prefix category name =
        StableKey.create $"{StableKey.value prefix}/{category}/{name}"
        |> Result.toOption

    let private declarationKeys (declaration: DeclarationContract) =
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


    // These are immutable public inputs, not verifier verdicts. Every capsule still
    // checks the combined raw rows and constructs fresh graph/normalization budgets.
    type PublicCapsuleFacts =
        private
            { Declarations: DeclarationContract list
              Applications: TypeApplicationContract list
              Arrays: FixedArrayContract list
              Conformances: ConformanceContract list
              DeclarationsByKey: Map<StableKey, DeclarationContract>
              ApplicationsByKey: Map<StableKey, TypeApplicationContract>
              ArraysByKey: Map<StableKey, FixedArrayContract>
              DeclarationKeys: Set<StableKey>
              SemanticKeys: Set<StableKey>
              AssociatedSlots: Set<StableKey> }

    let publicCapsuleFacts declarations applications arrays conformances =
        let declarationKeys = declarations |> List.collect declarationKeys |> Set.ofList

        { Declarations = declarations
          Applications = applications
          Arrays = arrays
          Conformances = conformances
          DeclarationsByKey =
            declarations
            |> List.map (fun value -> value.DeclarationKey, value)
            |> Map.ofList
          ApplicationsByKey =
            applications
            |> List.distinctBy _.TypeKey
            |> List.map (fun value -> value.TypeKey, value)
            |> Map.ofList
          ArraysByKey = arrays |> List.map (fun value -> value.TypeKey, value) |> Map.ofList
          DeclarationKeys = declarationKeys
          SemanticKeys =
            Set.unionMany
                [ declarationKeys
                  applications |> List.map _.TypeKey |> Set.ofList
                  arrays |> List.map _.TypeKey |> Set.ofList
                  conformances
                  |> List.collect (fun value -> value.ConformanceKey :: value.GenericParameters)
                  |> Set.ofList ]
          AssociatedSlots = ProjectionTypeIndex.associatedSlotKeys declarations }

    let private verifyCapsuleCore
        publicComparisons
        (publicFacts: PublicCapsuleFacts)
        (package: StableKey)
        (bundleCohort: string)
        (hasGeneric: ContentHash -> bool)
        (resolveRelation: ContentHash -> Result<RelationSummary, BkiError>)
        (hash: ContentHash)
        (expectedCohort: string)
        (capsule: GenericCapsule)
        =
        let declarations = publicFacts.Declarations
        let typeApplications = publicFacts.Applications
        let fixedArrays = publicFacts.Arrays
        let conformances = publicFacts.Conformances

        let rec nodes values =
            values |> List.collect (fun value -> value :: nodes value.Children)

        let declarationReferences (declaration: DeclarationContract) =
            declaration.Relations |> ignore

            match declaration.Shape with
            | ConstantDeclaration(typeKey, value) -> typeKey :: constantDependencies value
            | TypeDeclaration shape ->
                (match shape.Kind with
                 | ScalarConstantArgumentContract term -> scalarConstantDependencies term
                 | OpaqueContract key -> [ key ]
                 | CFunctionPointerContract(_, parameters, result) -> result :: parameters
                 | CallableTypeContract(_, _, _, _, _, _, _, _, _, parameters, result, failure, _, _, _, _) ->
                     result :: (failure |> Option.toList) @ parameters
                 | _ -> [])
                @ (shape.Constraints
                   |> List.collect (fun constraint' ->
                       constraint'.SubjectTypeKey
                       :: constraint'.InterfaceKey
                       :: constraint'.ArgumentTypeKeys))
                @ (shape.Fields |> List.map _.TypeKey)
                @ (shape.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey))
                @ Option.toList shape.IntegerRepresentation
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
                @ (shape.AssociatedConsts
                   |> List.collect (fun (_, key, value) ->
                       key :: (value |> Option.map constantDependencies |> Option.defaultValue [])))
                @ (shape.Methods
                   |> List.collect (fun method' ->
                       method'.ResultType :: (method'.FailureType |> Option.toList)
                       @ (method'.DefaultImplementation |> Option.toList)
                       @ (method'.Parameters |> List.map _.TypeKey)))

        let allDeclarations = declarations @ capsule.PrivateDeclarations

        let allTypeApplications =
            typeApplications @ capsule.PrivateTypeApplications |> List.distinctBy _.TypeKey

        let allFixedArrays = fixedArrays @ capsule.PrivateFixedArrays

        // Declaration/array overlays are last-wins. Application rows retain the first
        // public row, then the first private row only when public has no such key.
        let declarationIndex =
            capsule.PrivateDeclarations
            |> List.fold (fun index value -> Map.add value.DeclarationKey value index) publicFacts.DeclarationsByKey

        let applicationIndex =
            capsule.PrivateTypeApplications
            |> List.fold
                (fun index value ->
                    if Map.containsKey value.TypeKey index then
                        index
                    else
                        Map.add value.TypeKey value index)
                publicFacts.ApplicationsByKey

        let arrayIndex =
            capsule.PrivateFixedArrays
            |> List.fold (fun index value -> Map.add value.TypeKey value index) publicFacts.ArraysByKey

        let allTypeIndex =
            projectedTypeIndexIndexed declarationIndex applicationIndex arrayIndex

        let dispositionCopyUnder =
            projectedDispositionCopyIndexed allTypeIndex.Declarations allTypeIndex.Applications allTypeIndex.Arrays

        let dispositionCopy = dispositionCopyUnder CopyBounds.concrete

        let allConformances = (conformances @ capsule.PrivateConformances)

        // Take-failure rows are re-derived per definition, under the Copy rows of the
        // definition and of the conformances that bind it as a member (IE-04, BF-G5C).
        let definitionCopyBound = declarationCopyBound allConformances

        let duplicate key values =
            values |> List.countBy key |> List.exists (fun (_, count) -> count <> 1)

        let publicDeclarationKeys = publicFacts.DeclarationKeys
        let publicSemanticKeys = publicFacts.SemanticKeys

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
            @ (allConformances |> List.collect _.MemberBindings |> List.map _.Target)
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
                    | CallableTypeContract(_, _, true, _, _, _, _, _, _, _, _, _, _, _, _, _) ->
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
                   privateRootDeclarationKeys.Contains application.TypeKey
                   || (publicDeclarationKeys.Contains application.TypeKey))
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
               |> List.collect (fun declaration ->
                   declarationKeys declaration
                   @ (declaration.ConstantParameters |> List.map snd)
                   @ declarationReferences declaration))
            @ (capsule.PrivateTypeApplications
               |> List.collect (fun application ->
                   application.TypeKey :: application.TemplateKey :: application.ArgumentKeys))
            @ (capsule.PrivateFixedArrays
               |> List.collect (fun array -> array.TypeKey :: array.ElementTypeKey :: extentDependencies array.Length))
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
                   @ (conformance.AssociatedItems
                      |> List.collect (function
                          | _, AssociatedConstContract value -> constantDependencies value
                          | _ -> []))
                   @ (conformance.MemberBindings
                      |> List.collect (fun { Slot = left; Target = right } -> [ left; right ]))))
            |> Set.ofList

        let declarationsByKey = allTypeIndex.Declarations
        let allTypeApplicationsByKey = allTypeIndex.Applications

        let associatedSlotKeys =
            Set.union publicFacts.AssociatedSlots (ProjectionTypeIndex.associatedSlotKeys capsule.PrivateDeclarations)

        let allFixedArraysByKey = allTypeIndex.Arrays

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
                [ Set.union publicDeclarationKeys privateDeclarationKeys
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

        let applicationPrefixes =
            allTypeApplications
            |> List.sortByDescending (fun application -> (StableKey.value application.TypeKey).Length)

        let declarationShape key =
            Map.tryFind key declarationsByKey
            |> Option.bind (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration shape -> Some shape
                | _ -> None)

        let canonicalTypeKey key =
            allTypeApplicationsByKey
            |> Map.tryFind key
            |> Option.map _.TemplateKey
            |> Option.defaultValue key

        let canonicalFieldKey key =
            let value = StableKey.value key

            applicationPrefixes
            |> List.tryPick (fun application ->
                let prefix = StableKey.value application.TypeKey + "/"

                if value.StartsWith(prefix, StringComparison.Ordinal) then
                    StableKey.create (
                        StableKey.value application.TemplateKey
                        + value.Substring((StableKey.value application.TypeKey).Length)
                    )
                    |> Result.toOption
                else
                    None)
            |> Option.defaultValue key

        let boundaryOwner key =
            declarationShape key
            |> Option.exists (fun shape ->
                shape.Sealed
                || (match shape.Kind with
                    | OpaqueContract _
                    | OpaqueInlineContract -> true
                    | _ -> false))

        let receiverMode key =
            let templateKey =
                allTypeApplicationsByKey
                |> Map.tryFind key
                |> Option.map _.TemplateKey
                |> Option.defaultValue key

            match BuiltinTypeIdentity.tryParseStableKey (StableKey.value templateKey) with
            | Some BuiltinTypeIdentity.View -> OpaqueView
            | Some BuiltinTypeIdentity.MutView -> OpaqueMutView
            | _ -> OpaqueDirect

        // A field key's owner is the type before its first `case` or `field` step.
        let opaqueField key =
            let key = canonicalFieldKey key

            if not (StableKey.hasStep "field" key) then
                None
            else
                match StableKey.firstStepOf [ "case"; "field" ] key with
                | Some(owner, _, _) when boundaryOwner owner -> Some(owner, key)
                | _ -> None

        let rec opaqueFieldRoot node =
            match node.Kind, node.Keys with
            | "field-get", [ key ] ->
                match opaqueField key with
                | Some(owner, field) ->
                    let mode =
                        node.Children
                        |> List.tryHead
                        |> Option.map (fun receiver -> receiverMode receiver.NodeTypeKey)
                        |> Option.defaultValue OpaqueDirect

                    Some(owner, field, mode)
                | None -> node.Children |> List.tryPick opaqueFieldRoot
            | _ -> node.Children |> List.tryPick opaqueFieldRoot

        let mergeFacts
            (leftConstruction, leftFields, leftOperations)
            (rightConstruction, rightFields, rightOperations)
            =
            Set.union leftConstruction rightConstruction,
            Set.union leftFields rightFields,
            Set.union leftOperations rightOperations

        let addField operation (construction, fields, operations) node =
            match opaqueFieldRoot node with
            | Some(owner, field, mode) ->
                construction, Set.add (owner, field) fields, Set.add (owner, field, mode, operation) operations
            | None -> construction, fields, operations

        let rec takesPattern node =
            (node.Kind = "pattern.binding" && node.Flags = [ true ])
            || (node.Children |> List.exists takesPattern)

        let rec bindsPattern node =
            node.Kind = "pattern.binding" || (node.Children |> List.exists bindsPattern)

        let caseTakeFacts node =
            match node.Keys with
            | [ typeKey; caseKey ] ->
                let owner = canonicalTypeKey typeKey
                let caseKey = canonicalFieldKey caseKey

                match declarationShape owner with
                | Some shape when shape.Sealed ->
                    shape.Cases
                    |> List.tryFind (fun case' -> nestedKey owner "case" case'.Name = Some caseKey)
                    |> Option.filter (fun case' -> case'.Fields.Length = node.Children.Length)
                    |> Option.map (fun case' ->
                        List.zip case'.Fields node.Children
                        |> List.fold
                            (fun (construction, fields, operations) ((field: FieldContract), nested) ->
                                if
                                    takesPattern nested
                                    || (bindsPattern nested && not (dispositionCopy field.TypeKey))
                                then
                                    match nestedKey caseKey "field" field.Name with
                                    | Some fieldKey ->
                                        construction,
                                        Set.add (owner, fieldKey) fields,
                                        Set.add (owner, fieldKey, OpaqueDirect, AccessTake) operations
                                    | None -> construction, fields, operations
                                else
                                    construction, fields, operations)
                            (Set.empty, Set.empty, Set.empty))
                    |> Option.defaultValue (Set.empty, Set.empty, Set.empty)
                | _ -> Set.empty, Set.empty, Set.empty
            | _ -> Set.empty, Set.empty, Set.empty

        let rec patternCaseFacts node =
            let nested =
                node.Children
                |> List.map patternCaseFacts
                |> List.fold mergeFacts (Set.empty, Set.empty, Set.empty)

            if node.Kind = "pattern.case" then
                mergeFacts nested (caseTakeFacts node)
            else
                nested

        let rec subjectRoot node =
            match node.Kind, node.Numbers, node.Children with
            | "local", [ local ], _ -> Some local
            | "field-get", _, receiver :: _
            | "transfer", _, receiver :: _
            | "pass", _, receiver :: _ -> subjectRoot receiver
            | _ -> None

        let borrowedSubject (definition: GenericDefinition) node =
            receiverMode node.NodeTypeKey <> OpaqueDirect
            || (not (dispositionCopy node.NodeTypeKey)
                && subjectRoot node
                   |> Option.exists (fun local ->
                       local >= 0L
                       && local < int64 definition.Parameters.Length
                       && definition.Parameters[int local].Mode = Look))

        let rec opaqueFacts (definition: GenericDefinition) node =
            let nested =
                node.Children
                |> List.map (opaqueFacts definition)
                |> List.fold mergeFacts (Set.empty, Set.empty, Set.empty)

            let direct =
                match node.Kind, node.Keys, node.Flags, node.Texts, node.Children with
                | "product", [ typeKey ], _, _, _ ->
                    let owner = canonicalTypeKey typeKey

                    if boundaryOwner owner then
                        Set.singleton owner, Set.empty, Set.empty
                    else
                        Set.empty, Set.empty, Set.empty
                | "sum-case", typeKey :: _, _, _, _ ->
                    let owner = canonicalTypeKey typeKey

                    if boundaryOwner owner then
                        Set.singleton owner, Set.empty, Set.empty
                    else
                        Set.empty, Set.empty, Set.empty
                | "field-get", _, _, _, _ ->
                    let operation =
                        if receiverMode node.NodeTypeKey = OpaqueMutView then
                            AccessChange
                        else
                            AccessLook

                    addField operation (Set.empty, Set.empty, Set.empty) node
                | "pass", _, _, [ "change" ], child :: _ ->
                    addField AccessChange (Set.empty, Set.empty, Set.empty) child
                | "pass", _, _, [ "take" ], child :: _ -> addField AccessTake (Set.empty, Set.empty, Set.empty) child
                | "transfer", _, [ true ], _, child :: _ -> addField AccessTake (Set.empty, Set.empty, Set.empty) child
                | "statement.field-assign", _, _, _, target :: _ ->
                    addField AccessChange (Set.empty, Set.empty, Set.empty) target
                | "match", _, _, _, subject :: arms when not (borrowedSubject definition subject) ->
                    arms
                    |> List.choose (fun arm -> arm.Children |> List.tryHead)
                    |> List.map patternCaseFacts
                    |> List.fold mergeFacts (Set.empty, Set.empty, Set.empty)
                | "is", _, _, _, [ subject; pattern ] when not (borrowedSubject definition subject) ->
                    patternCaseFacts pattern
                | _ -> Set.empty, Set.empty, Set.empty

            mergeFacts nested direct

        let invalidDefinitionOpaqueAccess (definition: GenericDefinition) =
            let construction, fields, operations =
                definition.Body
                |> List.map (opaqueFacts definition)
                |> List.fold mergeFacts (Set.empty, Set.empty, Set.empty)

            let expected =
                if construction.IsEmpty && fields.IsEmpty && operations.IsEmpty then
                    None
                else
                    Some
                        { Construction = construction |> Set.toList
                          Fields = fields |> Set.toList
                          Operations = operations |> Set.toList }

            let definitionModule =
                let declared =
                    Map.tryFind definition.DefinitionKey declarationsByKey |> Option.map _.ModuleKey

                let capsuleModule =
                    Map.tryFind capsule.DefinitionKey declarationsByKey |> Option.map _.ModuleKey

                match StableKey.memberOf definition.DefinitionKey with
                | None -> declared
                | Some(applicationOwner, _) ->
                    (allTypeApplicationsByKey
                     |> Map.tryFind applicationOwner
                     |> Option.bind (fun application ->
                         if
                             not (
                                 (StableKey.value application.TemplateKey)
                                     .StartsWith(StableKey.value package + "/", StringComparison.Ordinal)
                             )
                         then
                             None
                         else
                             match Map.tryFind application.TemplateKey declarationsByKey with
                             | Some owner when capsuleModule = Some owner.ModuleKey -> Some owner.ModuleKey
                             | _ -> None))
                    |> Option.orElse declared

            let rec foreignPatternTake node =
                let foreignOwner =
                    match node.Kind, node.Keys with
                    | ("pattern.case" | "pattern.product"), typeKey :: _ when takesPattern node ->
                        let owner = canonicalTypeKey typeKey

                        if boundaryOwner owner then
                            match definitionModule, Map.tryFind owner declarationsByKey with
                            | Some moduleKey, Some declaration -> moduleKey <> declaration.ModuleKey
                            | _ -> true
                        else
                            false
                    | _ -> false

                foreignOwner || (node.Children |> List.exists foreignPatternTake)

            let rowMismatch = definition.OpaqueAccess <> expected

            let foreignConstruction =
                construction
                |> Set.exists (fun owner ->
                    match definitionModule, Map.tryFind owner declarationsByKey with
                    | Some moduleKey, Some declaration -> moduleKey <> declaration.ModuleKey
                    | _ -> true)

            let foreignTake =
                operations
                |> Set.exists (fun (owner, _, _, operation) ->
                    operation = AccessTake
                    && (match definitionModule, Map.tryFind owner declarationsByKey with
                        | Some moduleKey, Some declaration -> moduleKey <> declaration.ModuleKey
                        | _ -> true))

            let foreignPattern = definition.Body |> List.exists foreignPatternTake

            rowMismatch || foreignConstruction || foreignPattern || foreignTake

        let constantKeys =
            (allDeclarations
             |> List.collect (fun declaration ->
                 (declaration.ConstantParameters |> List.map fst)
                 @ (match declaration.Shape with
                    | TypeDeclaration { Kind = ScalarConstantArgumentContract _ } -> [ declaration.DeclarationKey ]
                    | _ -> [])))
            @ (allConformances
               |> List.collect (fun conformance -> conformance.ConstantParameters |> List.map fst))
            |> Set.ofList

        let constantParameterTypes =
            (allDeclarations |> List.collect _.ConstantParameters)
            @ (allConformances |> List.collect _.ConstantParameters)
            |> Map.ofList

        let scalarConstants =
            allDeclarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | TypeDeclaration { Kind = ScalarConstantArgumentContract term } ->
                    Some(declaration.DeclarationKey, term)
                | _ -> None)
            |> Map.ofList

        let constantValueType key =
            Map.tryFind key constantParameterTypes
            |> Option.orElseWith (fun () ->
                Map.tryFind key declarationsByKey
                |> Option.bind (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration { Kind = ScalarConstantArgumentContract term } -> Some term.ValueTypeKey
                    | _ -> None))

        let isType key =
            not (constantKeys.Contains key)
            && (BuiltinTypeIdentity.tryParseStableKey (StableKey.value key) |> Option.isSome
                || allTypeApplicationsByKey.ContainsKey key
                || allFixedArraysByKey.ContainsKey key
                || genericParameterKeys.Contains key
                || (Map.tryFind key declarationsByKey
                    |> Option.exists (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration _
                        | TypeAliasDeclaration _ -> true
                        | _ -> false)))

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
                | CallableTypeContract(_, _, _, _, _, _, _, Take, _, _, _, _, _, _, _, _) -> true
                | _ -> false)

        // A capsule is shared by its owner and never copied (decision CP2): every
        // definition and private conformance it carries belongs to this package.
        let ownedKey =
            let templates =
                allTypeApplications
                |> List.map (fun application -> application.TypeKey, application.TemplateKey)
                |> Map.ofList

            ProjectionIdentity.declarationOwnedByPackage (fun key -> Map.tryFind key templates) package

        let foreignCapsuleIdentity =
            (capsule.Definitions |> List.map _.DefinitionKey)
            @ (capsule.PrivateConformances |> List.map _.ConformanceKey)
            |> List.tryFind (ownedKey >> not)

        // Owned definitions have to agree with a public declaration, including
        // nested concurrency roles.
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

        // Implicit transport is a direct consuming operation, including inside a
        // private executable capsule. Rehydrated HIR separately checks the exact
        // substituted nominal selection against the source/destination types.
        // Generic Error: From[S] projects the From.From slot; a From constraint on
        // the same definition is the witness instead of a stored conformance.
        let validFailureConversionNode (constraints: ConstraintContract list) (node: GenericHirNode) =
            match node.Keys with
            | [ key ] when
                node.Numbers.IsEmpty
                && node.Flags.IsEmpty
                && node.Texts.IsEmpty
                && node.Children.IsEmpty
                ->
                let target =
                    Map.tryFind key functionApplicationsByKey
                    |> Option.map _.TemplateKey
                    |> Option.defaultValue key

                let selected =
                    allConformances
                    |> List.exists (fun conformance ->
                        (AuthenticatedProtocolIdentity.tryStableKey (StableKey.value conformance.InterfaceKey) = Some
                            FromProtocol)
                        && conformance.MemberBindings
                           |> List.exists (fun binding ->
                               let selectedTarget =
                                   Map.tryFind binding.Target functionApplicationsByKey
                                   |> Option.map _.TemplateKey
                                   |> Option.defaultValue binding.Target

                               selectedTarget = target))

                let constrainedWitness =
                    let fromMember =
                        allDeclarations
                        |> List.tryPick (fun declaration ->
                            match
                                declaration.Shape,
                                AuthenticatedProtocolIdentity.tryStableKey (StableKey.value declaration.DeclarationKey)
                            with
                            | InterfaceDeclaration shape, Some FromProtocol ->
                                shape.Methods |> List.tryFind (fun method' -> method'.MemberKey = target)
                            | _ -> None)

                    match fromMember with
                    | Some method' when
                        not method'.HasReceiver
                        && method'.FailureType.IsNone
                        && method'.Pure
                        && method'.NoAlloc
                        && method'.Execution = DirectContract
                        && (method'.Parameters |> List.map (fun parameter -> parameter.Role, parameter.Mode)) = [ Ordinary,
                                                                                                                  Take ]
                        && (constraints
                            |> List.exists (fun constraint' ->
                                AuthenticatedProtocolIdentity.tryStableKey (StableKey.value constraint'.InterfaceKey) = Some
                                    FromProtocol))
                        ->
                        true
                    | _ -> false

                let eligible parameters failure isPure noalloc panic trap execution unsafe =
                    (parameters
                     |> List.map (fun (parameter: ParameterContract) -> parameter.Role, parameter.Mode)) = [ Ordinary,
                                                                                                             Take ]
                    && selected
                    && failure = None
                    && isPure
                    && noalloc
                    && not panic
                    && not trap
                    && execution = DirectContract
                    && not unsafe

                match Map.tryFind target declarationsByKey with
                | Some { Shape = FunctionDeclaration contract } ->
                    eligible
                        contract.Parameters
                        contract.FailureType
                        contract.Pure
                        contract.NoAlloc
                        contract.MayPanic
                        contract.MayTrap
                        contract.Execution
                        contract.UnsafeCallerObligation
                | _ when constrainedWitness -> true
                | _ ->
                    Map.tryFind target definitions
                    |> Option.exists (fun contract ->
                        eligible
                            contract.Parameters
                            contract.FailureType
                            contract.Pure
                            contract.NoAlloc
                            contract.MayPanic
                            contract.MayTrap
                            contract.Execution
                            contract.UnsafeCallerObligation)
            | _ -> false

        let validFailureSetNode constraints (node: GenericHirNode) =
            let members typeKey =
                resolvedCapsuleTypeShape typeKey
                |> Option.bind (fun shape ->
                    match shape.Kind with
                    | FailureSetContract members -> Some members
                    | _ -> None)

            match node.Keys with
            | [ source; target ] when node.Numbers.IsEmpty && node.Flags.IsEmpty && node.Texts.IsEmpty ->
                let expected = members source |> Option.defaultValue [ source ]

                (node.Children |> List.map _.NodeTypeKey) = expected
                && (node.Children
                    |> List.forall (fun member' ->
                        member'.Kind = "failure.member"
                        && member'.Numbers.IsEmpty
                        && member'.Flags.IsEmpty
                        && member'.Texts.IsEmpty
                        && member'.Children.IsEmpty
                        && (match members target, member'.Keys with
                            | Some targetMembers, [] -> List.contains member'.NodeTypeKey targetMembers
                            | None, [] ->
                                (members source).IsSome
                                && (member'.NodeTypeKey = target
                                    || AuthenticatedTypeIdentity.tryStableKey (StableKey.value member'.NodeTypeKey) = Some
                                        NeverType)
                            | None, [ _ ] -> (members source).IsSome && validFailureConversionNode constraints member'
                            | _ -> false)))
            | _ -> false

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
                | CallableTypeContract(unsafe', _, _, _, _, _, _, _, _, _, _, _, _, _, _, _) -> Some unsafe'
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

            // A Look parameter whose type may become a write token may carry a Change (OD2b,
            // AccessSummary.instantiate).
            let undetermined =
                ProjectionTypeIndex.undeterminedKey
                    allTypeApplicationsByKey
                    (Set.union associatedSlotKeys (Set.ofList definition.GenericParameters))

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

            definition.Accesses
            <> (definition.Accesses |> AccessSummary.create |> AccessSummary.accesses)
            || not (
                validBoundaryPlacePathsIndexed
                    declarationsByKey
                    allTypeApplicationsByKey
                    hasReceiver
                    definition.Parameters
                    (definition.Accesses |> List.map _.Target)
            )
            || (definition.Accesses
                |> List.exists (fun access ->
                    parameter access.Target
                    |> Option.forall (fun parameter ->
                        not (
                            AccessSummary.admits
                                (ProjectionTypeIndex.writeTokenKey allTypeApplicationsByKey parameter.TypeKey
                                 || undetermined parameter.TypeKey)
                                parameter.Mode
                                access.AccessKind
                        ))))

        let invalidDefinitionDispositions (definition: GenericDefinition) =
            let parameterArray = List.toArray definition.Parameters

            let takeIndices =
                definition.Parameters
                |> List.map (fun parameter -> parameter.Mode, parameter.TypeKey)
                |> OwnershipObligations.takeFailureDispositionIndices
                    (dispositionCopyUnder (definitionCopyBound definition.DefinitionKey definition.Constraints))
                    definition.FailureType.IsSome

            let rows = definition.TakeFailureDispositions

            rows |> List.map fst <> takeIndices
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

        let associatedNodeBudget = Meta.constantBudget ()

        let validAssociatedNode (definition: GenericDefinition) (node: GenericHirNode) =
            match node.Keys, node.Texts with
            | interfaceKey :: subject :: arguments, [ name ] when
                node.Numbers.IsEmpty && node.Flags.IsEmpty && node.Children.IsEmpty
                ->
                let selection =
                    { SubjectTypeKey = subject
                      InterfaceKey = interfaceKey
                      ArgumentKeys = arguments
                      Name = name }

                let scalar =
                    { ValueTypeKey = node.NodeTypeKey
                      Kind = ScalarAssociatedConstantContract selection }

                let parameterArities =
                    allDeclarations |> List.collect _.ConstructorParameters |> Map.ofList

                let arity key =
                    Map.tryFind key parameterArities
                    |> Option.orElseWith (fun () ->
                        Map.tryFind key allTypeApplicationsByKey
                        |> Option.bind (fun value ->
                            if value.HoleIndexes.IsEmpty then
                                None
                            else
                                Some value.HoleIndexes.Length))

                let memberValid =
                    match Map.tryFind interfaceKey declarationsByKey with
                    | Some { Shape = InterfaceDeclaration shape } when
                        shape.GenericParameters.Length = arguments.Length
                        && isType subject
                        && (arity subject |> Option.isNone)
                        ->
                        List.zip (List.map snd shape.GenericParameters) arguments
                        |> List.forall (fun (parameter, argument) ->
                            match
                                Map.tryFind parameter parameterArities, Map.tryFind parameter constantParameterTypes
                            with
                            | Some expected, _ -> arity argument = Some expected
                            | _, Some expected -> constantValueType argument = Some expected
                            | _ -> isType argument && (arity argument |> Option.isNone))
                    | _ -> false

                let pending = Stack<StableKey>(subject :: arguments)
                let visited = HashSet<StableKey>()
                let mutable scoped = true
                let mutable work = 0

                while pending.Count > 0 && scoped do
                    work <- work + 1

                    if work > 65536 then
                        scoped <- false
                    else
                        let key = pending.Pop()

                        if visited.Add key then
                            if
                                genericParameterKeys.Contains key
                                && not (List.contains key definition.GenericParameters)
                            then
                                scoped <- false
                            else
                                match
                                    Map.tryFind key allTypeApplicationsByKey,
                                    Map.tryFind key allFixedArraysByKey,
                                    Map.tryFind key declarationsByKey
                                with
                                | Some application, _, _ -> application.ArgumentKeys |> List.iter pending.Push
                                | _, Some array, _ ->
                                    (array.ElementTypeKey :: extentDependencies array.Length)
                                    |> List.iter pending.Push
                                | _, _, Some { Shape = TypeDeclaration { Kind = ScalarConstantArgumentContract term } } ->
                                    scalarConstantDependencies term |> List.iter pending.Push
                                | _, _, Some { Shape = TypeDeclaration { Kind = TupleContract elements } } ->
                                    elements |> List.iter pending.Push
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
                                    (parameters @ [ result ] @ Option.toList failure) |> List.iter pending.Push
                                | _ -> ()

                let canonical () =
                    normalizeScalarConstantWithEvidenceIndexed
                        declarationsByKey
                        allTypeApplicationsByKey
                        allFixedArraysByKey
                        associatedNodeBudget
                        resolveRelation
                        allDeclarations
                        allTypeApplications
                        allFixedArrays
                        allConformances
                        constantParameterTypes
                        Map.empty
                        scalarConstants
                        scalar
                        (Some definition.Constraints)
                    |> function
                        | Ok normalized -> normalized = scalar
                        | Error _ -> false

                memberValid
                && scoped
                && validScalarConstantWithSelection
                    (scalarSelectionValueType allDeclarations)
                    (fun key -> Map.tryFind key constantParameterTypes)
                    scalar
                && canonical ()
            | _ -> false

        let definitionSelectionEvidence =
            signatureSelectionEvidenceIndexed
                declarationsByKey
                allTypeApplicationsByKey
                allFixedArraysByKey
                scalarConstants
                constantParameterTypes
                (Meta.constantBudget ())
                resolveRelation
                allDeclarations
                allTypeApplications
                allFixedArrays
                allConformances

        let validDefinitionSelectionEvidence (definition: GenericDefinition) =
            let roots =
                (definition.Parameters |> List.map _.TypeKey)
                @ [ definition.ResultType ]
                @ Option.toList definition.FailureType
                @ (definition.Constraints
                   |> List.collect (fun value -> value.SubjectTypeKey :: value.ArgumentTypeKeys))
                @ (definition.Body
                   |> nodes
                   |> List.collect (fun node -> node.NodeTypeKey :: node.Keys))

            definitionSelectionEvidence (Set.ofList definition.GenericParameters) definition.Constraints roots

        let definitionProblem (definition: GenericDefinition) =
            let invalidNode =
                definition.Body
                |> nodes
                |> List.tryFind (fun node ->
                    not (isType node.NodeTypeKey)
                    || (node.Kind = "failure.from"
                        && not (validFailureConversionNode definition.Constraints node))
                    || (node.Kind = "failure.set"
                        && not (validFailureSetNode definition.Constraints node))
                    || (node.Kind = "const-associated" && not (validAssociatedNode definition node))
                    || (node.Kind = "const-parameter"
                        && (match node.Keys with
                            | [ parameter ] ->
                                Map.tryFind parameter constantParameterTypes <> Some node.NodeTypeKey
                                || not node.Numbers.IsEmpty
                                || not node.Flags.IsEmpty
                                || not node.Texts.IsEmpty
                                || not node.Children.IsEmpty
                            | _ -> true)))

            let invalidStorageRole =
                definition.Parameters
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
                    | StorageDestination -> (not allocator && not constrainedAllocator) || parameter.Mode <> Look)

            let hasReceiver =
                definition.Parameters
                |> List.tryHead
                |> Option.exists (fun parameter -> parameter.Name = "self")

            if definition.Body.IsEmpty then
                Some "empty-body"
            elif not (validDefinitionSelectionEvidence definition) then
                Some "selection-evidence"
            elif not (isType definition.ResultType) then
                Some $"result-type {StableKey.value definition.ResultType}"
            elif definition.FailureType |> Option.exists (isType >> not) then
                Some "failure-type"
            elif
                definition.Parameters
                |> List.exists (fun parameter -> not (isType parameter.TypeKey))
            then
                Some "parameter-type"
            elif invalidNode.IsSome then
                let node = invalidNode.Value

                if not (isType node.NodeTypeKey) then
                    Some $"node-type {node.Kind} {StableKey.value node.NodeTypeKey}"
                elif node.Kind = "failure.from" then
                    Some "failure-from"
                elif node.Kind = "const-associated" then
                    Some "const-associated"
                else
                    Some $"node {node.Kind}"
            elif invalidGenerativeDefinition definition then
                Some "generative"
            elif invalidDefinitionOpaqueAccess definition then
                Some "opaque-access"
            elif invalidDefinitionAccess definition then
                Some "access"
            elif invalidDefinitionDispositions definition then
                Some "dispositions"
            elif
                definition.GenerativeParameter
                |> Option.exists (fun marker -> definition.GenericParameters |> List.contains marker |> not)
            then
                Some "generative-parameter"
            elif
                (definition.Parameters
                 |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                 |> List.length) > 1
            then
                Some "multiple-storage"
            elif invalidStorageRole then
                Some "storage-role"
            elif
                not (
                    validLockOrderPathsIndexed
                        declarationsByKey
                        allTypeApplicationsByKey
                        hasReceiver
                        definition.Parameters
                        definition.LockOrder
                )
            then
                Some "lock-order"
            else
                None

        let invalidDefinition =
            capsule.Definitions
            |> List.tryPick (fun definition ->
                definitionProblem definition
                |> Option.map (fun reason -> definition.DefinitionKey, reason))

        let methodParameters =
            allDeclarations
            |> List.collect (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration shape ->
                    shape.Methods
                    |> List.map (fun method' -> method'.MemberKey, List.map snd method'.GenericParameters)
                | _ -> [])
            |> Map.ofList

        let constructorParameterArities =
            (allDeclarations |> List.collect _.ConstructorParameters)
            @ (allConformances |> List.collect _.ConstructorParameters)
            |> Map.ofList

        let argumentConstructorArity key =
            Map.tryFind key constructorParameterArities
            |> Option.orElseWith (fun () ->
                Map.tryFind key allTypeApplicationsByKey
                |> Option.bind (fun application ->
                    if application.HoleIndexes.IsEmpty then
                        None
                    else
                        Some application.HoleIndexes.Length))

        // Every capsule application instantiates a Copy-bound parameter with a structurally
        // Copy argument, or with a parameter a Copy row of the capsule itself bounds
        // (decision GC4); a forged row that attaches the bound to a non-Copy argument is refused.
        let invalidCopyBoundApplications =
            let isCopyRow = isProjectedCopyRow

            let capsuleCopyBound =
                (capsule.Definitions |> List.collect _.Constraints)
                @ (capsule.PrivateConformances |> List.collect _.Constraints)
                |> projectedCopyBound

            let copies = dispositionCopyUnder capsuleCopyBound

            capsule.Applications
            |> List.exists (fun application ->
                let signature =
                    Map.tryFind application.TemplateKey definitions
                    |> Option.map (fun definition -> definition.GenericParameters, definition.Constraints)
                    |> Option.orElseWith (fun () ->
                        Map.tryFind application.TemplateKey declarationsByKey
                        |> Option.bind (fun declaration ->
                            match declaration.Shape with
                            | FunctionDeclaration contract ->
                                Some(contract.GenericParameters |> List.map snd, contract.Constraints)
                            | _ -> None))
                    // A bodyless generic interface member states its bounds on the interface.
                    |> Option.orElseWith (fun () ->
                        allDeclarations
                        |> List.tryPick (fun declaration ->
                            match declaration.Shape with
                            | InterfaceDeclaration shape ->
                                shape.Methods
                                |> List.tryFind (fun method' -> method'.MemberKey = application.TemplateKey)
                                |> Option.map (fun method' ->
                                    List.map snd method'.GenericParameters, method'.Constraints)
                            | _ -> None))

                match signature with
                | Some(parameters, constraints) when parameters.Length = application.ArgumentKeys.Length ->
                    let arguments = List.zip parameters application.ArgumentKeys |> Map.ofList

                    constraints
                    |> List.filter isCopyRow
                    |> List.exists (fun row ->
                        match Map.tryFind row.SubjectTypeKey arguments with
                        | Some argument -> not (copies argument)
                        | None -> true)
                | _ -> false)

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
                        // Bodyless generic interface members have their exact
                        // signature inside the interface, not a function row.
                        |> Option.orElseWith (fun () -> Map.tryFind application.TemplateKey methodParameters)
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

                    (match parameters with
                     | parameters when parameters.Length = application.ArgumentKeys.Length ->
                         List.zip parameters application.ArgumentKeys
                         |> List.exists (fun (parameter, argument) ->
                             match
                                 Map.tryFind parameter constantParameterTypes,
                                 Map.tryFind parameter constructorParameterArities
                             with
                             | Some expected, _ -> constantValueType argument <> Some expected
                             | _, Some expected ->
                                 (constantValueType argument |> Option.isSome)
                                 || argumentConstructorArity argument <> Some expected
                             | _ ->
                                 (constantValueType argument |> Option.isSome)
                                 || (argumentConstructorArity argument |> Option.isSome))
                     | _ -> true)
                    || application.ApplicationKey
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
            verifySemanticIndexIndexed
                declarationsByKey
                allTypeApplicationsByKey
                allFixedArraysByKey
                publicComparisons
                package
                resolveRelation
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
                    @ (conformances |> List.collect _.MemberBindings |> List.map _.Target)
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
        elif foreignCapsuleIdentity.IsSome then
            Error(
                VerificationFailed
                    $"BKI243 generic capsule carries an identity another package declares: {StableKey.value foreignCapsuleIdentity.Value}"
            )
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
        elif not (definitions.ContainsKey capsule.DefinitionKey) then
            Error(
                VerificationFailed
                    $"BKI229 generic capsule has invalid executable definitions: missing {StableKey.value capsule.DefinitionKey}"
            )
        elif invalidPrimitiveDefinition then
            Error(VerificationFailed "BKI229 generic capsule has invalid executable definitions: compiler primitive")
        elif invalidDefinition.IsSome then
            let key, reason = invalidDefinition.Value

            Error(
                VerificationFailed
                    $"BKI229 generic capsule has invalid executable definitions: {StableKey.value key} ({reason})"
            )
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
        elif invalidCopyBoundApplications then
            Error(VerificationFailed "BKI250 generic capsule instantiates a Copy bound with a non-Copy argument")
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

    let verifyCapsuleIndexed
        publicComparisons
        (publicFacts: PublicCapsuleFacts)
        package
        bundleCohort
        hasGeneric
        resolveRelation
        hash
        expectedCohort
        (capsule: GenericCapsule)
        =
        scalarDeclarationBudget (publicFacts.Declarations @ capsule.PrivateDeclarations)
        |> Result.bind (fun () ->
            verifyCapsuleCore
                publicComparisons
                publicFacts
                package
                bundleCohort
                hasGeneric
                resolveRelation
                hash
                expectedCohort
                capsule)
