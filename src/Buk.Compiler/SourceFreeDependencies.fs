// What this file is:
// SourceFreeDependencies.
// What it does:
// Checked dependency identity selection, library import admission and lazy section loading
// Why and how:
// Rejects conflicting claims before map construction. Library imports admit through the session's
// ImportAdmission, which charges imported bytes once per distinct admission, from a bundle path
// (loadLibraryDependency) or from an image the caller already holds and retains (loadLibraryImage);
// lazy relation reads keep their own charged route.
// A bounded successful wire receipt skips repeated pure closure/merge solving;
// every hit replays the original section loads against current consumer handles.
// Each admission's selection index (BundleSelectionIndex: its declarations, representations,
// applications and fixed arrays by key, and the identity facts every closure round re-read: its
// symbolic claims, occupied identities, generic parameter keys and capsule-bearing declarations)
// is shared across the compiles of a process through the memo's import-facts role, keyed by
// admission identity and compiler build (selectionIndex). Each round verifies its conformances
// against one verification context, and a closure computes each capsule's public keys once.
namespace Buk.Compiler

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Json
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

module internal SourceFreeDependencies =
    open CompilationHost

    // Successful closure/merge products contain stable wire identities only. Exact
    // admissions and catalog membership guard all positive and negative reads;
    // consumer handles, dense IDs, contexts and callbacks never enter a receipt.
    [<NoEquality; NoComparison>]
    type private WireDependencyInput =
        { Admission: AdmittedBundle
          Cohort: string
          Required: StableKey list
          Membership: Set<StableKey>
          Authenticated: Set<StableKey> }

    [<NoEquality; NoComparison>]
    type private WireInput =
        { Dependencies: WireDependencyInput list
          Demand: MemberDemand }

    type private WireLoad =
        | RelationLoad of dependency: int * hash: ContentHash
        | GenericLoad of dependency: int * hash: ContentHash * cohort: string

    [<NoEquality; NoComparison>]
    type private WireReceipt =
        { Input: WireInput
          Compilation: SourceFreeCompilation
          Loads: WireLoad array
          AuthorityLoads: int list }

    /// One replaceable successful receipt, with independent input-image, load-recipe
    /// and output-row/node retention bounds. Bounds affect reuse only, never solving.
    type WireMemo =
        private
            { Lock: obj
              MaximumImageBytes: int64
              MaximumRecipeEntries: int
              MaximumOutputRows: int
              mutable Successful: WireReceipt option }

    let createWireMemo maximumImageBytes maximumRecipeEntries maximumOutputRows =
        if maximumImageBytes < 0L || maximumRecipeEntries < 0 || maximumOutputRows < 0 then
            invalidArg "bounds" "wire memo retention bounds cannot be negative"

        { Lock = obj ()
          MaximumImageBytes = maximumImageBytes
          MaximumRecipeEntries = maximumRecipeEntries
          MaximumOutputRows = maximumOutputRows
          Successful = None }

    // This recorder exists only during a miss. Crossing a retention bound drops its
    // collected handles and continues the original solver and all projection loads.
    type private WireRecording =
        { MaximumEntries: int
          Loads: ResizeArray<WireLoad>
          Authorities: Dictionary<VerifiedGenericCapsule, int>
          mutable Exceeded: bool }

    let private recordLoad recording load =
        match recording with
        | None -> -1
        | Some recording when recording.Exceeded -> -1
        | Some recording when recording.Loads.Count >= recording.MaximumEntries ->
            recording.Exceeded <- true
            recording.Loads.Clear()
            recording.Authorities.Clear()
            -1
        | Some recording ->
            let index = recording.Loads.Count
            recording.Loads.Add load
            index

    let private loadClosureRelation recording ordinal hash dependency =
        recordLoad recording (RelationLoad(ordinal, hash)) |> ignore
        Projection.loadRelation hash dependency.Bundle

    let private loadClosureGeneric recording ordinal hash (dependency: SourceFreeDependency) =
        let index = recordLoad recording (GenericLoad(ordinal, hash, dependency.Cohort))
        let result = Projection.loadGeneric hash dependency.Cohort dependency.Bundle

        match recording, result with
        | Some recording, Ok authority when index >= 0 -> recording.Authorities.Add(authority, index)
        | _ -> ()

        result

    // Callable relation hashes live inside the callable type contract rather than
    // the declaration's top-level relation list. Keep them in the authenticated
    // source-free closure so imported callable facts are available before catalog
    // rehydration resolves the embedded descriptors.
    let private callableRelationHashes (declarations: DeclarationContract list) =
        declarations
        |> List.collect (fun declaration ->
            match declaration.Shape with
            | TypeDeclaration { Kind = CallableTypeContract { Relations = relations } } -> relations
            | _ -> [])

    let nestedIdentityKey owner category name =
        StableKey.create $"{StableKey.value owner}/{category}/{name}" |> Result.toOption

    let productIdentityKeys owner (type': TypeDeclarationContract) =
        [ for field in type'.Fields do
              yield! nestedIdentityKey owner "field" field.Name |> Option.toList

          for case' in type'.Cases do
              match nestedIdentityKey owner "case" case'.Name with
              | None -> ()
              | Some caseKey ->
                  yield caseKey

                  for field in case'.Fields do
                      yield! nestedIdentityKey caseKey "field" field.Name |> Option.toList ]

    let declarationIdentityKeys (declaration: DeclarationContract) =
        declaration.DeclarationKey
        :: (match declaration.Shape with
            | ConstantDeclaration _ -> []
            | TypeDeclaration type' ->
                (type'.GenericParameters |> List.map snd)
                @ productIdentityKeys declaration.DeclarationKey type'
            | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
            | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
            | InterfaceDeclaration interface' ->
                interface'.SelfTypeKey
                :: ((interface'.GenericParameters |> List.map snd)
                    @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                    @ (interface'.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key))
                    @ (interface'.Methods
                       |> List.collect (fun method' -> method'.MemberKey :: (method'.GenericParameters |> List.map snd)))))

    let conformanceIdentityKeys (conformance: ConformanceContract) =
        conformance.ConformanceKey :: conformance.GenericParameters

    type SourceFreeIdentityClaim =
        | BuiltinIdentity
        | DeclarationIdentity of DeclarationContract
        | TypeApplicationIdentity of TypeApplicationContract
        | FixedArrayIdentity of FixedArrayContract
        | ConformanceIdentity of ConformanceContract
        | GenericDefinitionIdentity of GenericDefinition
        | GenericApplicationIdentity of GenericFunctionApplication
        | InterfaceMethodIdentity of StableKey * InterfaceMethodContract
        | SymbolicTypeIdentity of StableKey
        | ProductMemberIdentity of StableKey
        | GenerativeDomainIdentity of StableKey

    let productIdentityClaims owner (type': TypeDeclarationContract) =
        [ for field in type'.Fields do
              match nestedIdentityKey owner "field" field.Name with
              | Some key -> yield key, ProductMemberIdentity owner
              | None -> ()

          for case' in type'.Cases do
              match nestedIdentityKey owner "case" case'.Name with
              | None -> ()
              | Some caseKey ->
                  yield caseKey, ProductMemberIdentity owner

                  for field in case'.Fields do
                      match nestedIdentityKey caseKey "field" field.Name with
                      | Some key -> yield key, ProductMemberIdentity caseKey
                      | None -> () ]

    let symbolicIdentityOwner fallback key =
        [ "parameter"; "associated"; "generic" ]
        |> List.tryPick (fun kind -> StableKey.lastStep [ kind ] key |> Option.map (fun (owner, _, _) -> owner))
        |> Option.orElseWith (fun () -> StableKey.ownerOfLeaf "Self" key)
        |> Option.defaultValue fallback

    let declarationIdentityClaims (declaration: DeclarationContract) =
        let symbolic owner keys =
            keys
            |> List.map (fun key -> key, SymbolicTypeIdentity(symbolicIdentityOwner owner key))

        [ yield declaration.DeclarationKey, DeclarationIdentity declaration

          match declaration.Shape with
          | ConstantDeclaration _ -> ()
          | TypeDeclaration type' ->
              yield! type'.GenericParameters |> List.map snd |> symbolic declaration.DeclarationKey
              yield! productIdentityClaims declaration.DeclarationKey type'
          | TypeAliasDeclaration alias ->
              yield! alias.GenericParameters |> List.map snd |> symbolic declaration.DeclarationKey
          | FunctionDeclaration function' ->
              yield!
                  function'.GenericParameters
                  |> List.map snd
                  |> symbolic declaration.DeclarationKey
          | InterfaceDeclaration interface' ->
              yield!
                  interface'.SelfTypeKey
                  :: ((interface'.GenericParameters |> List.map snd)
                      @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                      @ (interface'.AssociatedConstructors |> List.map (fun (_, key, _, _) -> key)))
                  |> symbolic declaration.DeclarationKey

              for method' in interface'.Methods do
                  yield method'.MemberKey, InterfaceMethodIdentity(declaration.DeclarationKey, method')
                  yield! method'.GenericParameters |> List.map snd |> symbolic method'.MemberKey ]

    let typeApplicationIdentityClaims (contracts: DeclarationContract list) (application: TypeApplicationContract) =
        [ yield application.TypeKey, TypeApplicationIdentity application

          match
              contracts
              |> List.tryFind (fun declaration -> declaration.DeclarationKey = application.TemplateKey)
          with
          | Some { Shape = TypeDeclaration type' } -> yield! productIdentityClaims application.TypeKey type'
          | _ -> () ]

    // Validate claims across identity domains before publishing combined contracts.
    // Per-kind canonicalization alone cannot detect a type key reused as another
    // declaration kind; maps would otherwise hide the conflicting provenance.
    let sourceFreeIdentityAdmission
        (contracts: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        (relations: RelationSummary list)
        (generics: GenericCapsule list)
        (applications: GenericFunctionApplication list)
        =
        let definitions = generics |> List.collect _.Definitions |> List.distinct
        let domains = applications |> List.choose _.GenerativeDomain

        // Builtin type keys and the structural predicate keys are compiler-owned: no projected
        // declaration may claim one.
        let builtinKeys =
            (BuiltinTypeIdentity.all |> List.map (fst >> BuiltinTypeIdentity.stableKey))
            @ (BuiltinPredicateIdentity.all
               |> List.map (fst >> BuiltinPredicateIdentity.stableKey))
            |> List.choose (StableKey.create >> Result.toOption)

        let descriptors =
            relations
            |> List.map (fun relation -> relation.Hash, relation.Descriptor)
            |> Map.ofList

        let definitionMap =
            definitions
            |> List.map (fun definition -> definition.DefinitionKey, definition)
            |> Map.ofList

        let conformanceProblem =
            if conformances.IsEmpty then
                None
            else
                let contractsByKey =
                    contracts |> List.map (fun row -> row.DeclarationKey, row) |> Map.ofList

                let context =
                    Projection.conformanceVerificationContext
                        (fun hash -> Map.tryFind hash descriptors)
                        contractsByKey
                        typeApplications
                        fixedArrays
                        definitionMap
                        applications
                        conformances

                conformances
                |> List.tryPick (fun conformance ->
                    match Projection.verifyConformanceInContext context conformance with
                    | Ok() -> None
                    | Error problem -> Some problem)

        let claims =
            [ for key in builtinKeys do
                  yield key, BuiltinIdentity

              for declaration in contracts do
                  yield! declarationIdentityClaims declaration

              for application in typeApplications do
                  yield! typeApplicationIdentityClaims contracts application

              for array in fixedArrays do
                  yield array.TypeKey, FixedArrayIdentity array

              for conformance in conformances do
                  yield conformance.ConformanceKey, ConformanceIdentity conformance

                  for parameter in conformance.GenericParameters do
                      yield parameter, SymbolicTypeIdentity(symbolicIdentityOwner conformance.ConformanceKey parameter)

              for definition in definitions do
                  yield definition.DefinitionKey, GenericDefinitionIdentity definition

                  for parameter in definition.GenericParameters do
                      yield parameter, SymbolicTypeIdentity(symbolicIdentityOwner definition.DefinitionKey parameter)

              for application in applications do
                  yield application.ApplicationKey, GenericApplicationIdentity application

                  match application.GenerativeDomain with
                  | Some domain -> yield domain, GenerativeDomainIdentity application.ApplicationKey
                  | None -> () ]

        let validDefinitionAlias (declaration: DeclarationContract) (definition: GenericDefinition) =
            generics
            |> List.exists (fun capsule ->
                capsule.Definitions |> List.contains definition
                && Projection.genericDefinitionMatchesDeclaration
                    capsule.Hash
                    capsule.DefinitionKey
                    definition
                    declaration)

        let validMethodAlias boundKey (interfaceKey: StableKey) (method': InterfaceMethodContract) =
            conformances
            |> List.exists (fun conformance ->
                conformance.InterfaceKey = interfaceKey
                && conformance.MemberBindings
                   |> List.exists (fun binding -> binding.Slot = method'.MemberKey && binding.Target = boundKey))

        let validClaims ((_, values): StableKey * SourceFreeIdentityClaim list) =
            match values |> List.distinct with
            | [ _ ] -> true
            | values ->
                let declarations =
                    values
                    |> List.choose (function
                        | DeclarationIdentity declaration -> Some declaration
                        | _ -> None)

                let definitions =
                    values
                    |> List.choose (function
                        | GenericDefinitionIdentity definition -> Some definition
                        | _ -> None)

                let methods =
                    values
                    |> List.choose (function
                        | InterfaceMethodIdentity(interfaceKey, method') -> Some(interfaceKey, method')
                        | _ -> None)

                match declarations, definitions, methods with
                | [ declaration ], [ definition ], [] when values.Length = 2 ->
                    validDefinitionAlias declaration definition
                | [ declaration ], [], [ interfaceKey, method' ] when values.Length = 2 ->
                    validMethodAlias declaration.DeclarationKey interfaceKey method'
                | [], [ definition ], [ interfaceKey, method' ] when values.Length = 2 ->
                    validMethodAlias definition.DefinitionKey interfaceKey method'
                | [ declaration ], [ definition ], [ interfaceKey, method' ] when values.Length = 3 ->
                    validDefinitionAlias declaration definition
                    && validMethodAlias declaration.DeclarationKey interfaceKey method'
                | _ -> false

        let invalidClaim =
            claims
            |> List.groupBy (fun (key, _) -> key)
            |> List.map (fun (key, entries) -> key, entries |> List.map snd)
            |> List.tryFind (validClaims >> not)

        if not (ScopedRuntimeDomain.areFresh domains) then
            Error(VerificationFailed "BKI229 source-free dependencies reuse a generative domain")
        else
            match conformanceProblem with
            | Some problem -> Error problem
            | None when invalidClaim.IsSome ->
                Error(VerificationFailed "BKI217 source-free dependency semantic identities disagree")
            | None -> Ok()

    let combineSourceFreeCompilations (compilations: SourceFreeCompilation list) =
        let canonicalWith key (select: 'a list -> 'a option) values =
            values
            |> List.groupBy key
            |> List.map (fun (_, copies) ->
                match select copies with
                | Some value -> Ok value
                | None -> Error(VerificationFailed "BKI217 dependencies disagree on a shared semantic identity"))
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun item -> item :: accumulated)))
                (Ok [])
            |> Result.map (List.sortBy key)

        let canonical key values =
            canonicalWith
                key
                (fun copies ->
                    if copies |> List.forall ((=) copies.Head) then
                        Some copies.Head
                    else
                        None)
                values

        // A republished declaration of another package carries no capsule (decision CP2); the
        // owner's copy names it. Copies agree on everything else, and at most one capsule.
        let canonicalDeclarations values =
            canonicalWith
                (fun (value: DeclarationContract) -> value.DeclarationKey)
                (fun (copies: DeclarationContract list) ->
                    let capsules = copies |> List.choose _.GenericCapsule |> List.distinct

                    let shapes =
                        copies
                        |> List.map (fun copy -> { copy with GenericCapsule = None })
                        |> List.distinct

                    match shapes, capsules with
                    | [ shape ], [] -> Some shape
                    | [ shape ], [ capsule ] ->
                        Some
                            { shape with
                                GenericCapsule = Some capsule }
                    | _ -> None)
                values

        canonicalDeclarations (compilations |> List.collect _.Contracts)
        |> Result.bind (fun contracts ->
            canonical
                (fun (value: TypeApplicationContract) -> value.TypeKey)
                (compilations |> List.collect _.TypeApplications)
            |> Result.bind (fun typeApplications ->
                canonical
                    (fun (value: FixedArrayContract) -> value.TypeKey)
                    (compilations |> List.collect _.FixedArrays)
                |> Result.bind (fun fixedArrays ->
                    canonical
                        (fun (value: ConformanceContract) -> value.ConformanceKey)
                        (compilations |> List.collect _.Conformances)
                    |> Result.bind (fun conformances ->
                        canonical
                            (fun (value: RelationSummary) -> value.Hash)
                            (compilations |> List.collect _.Relations)
                        |> Result.bind (fun relations ->
                            canonical
                                (fun (value: GenericCapsule) -> value.Hash)
                                (compilations |> List.collect _.Generics)
                            |> Result.bind (fun generics ->
                                canonical (fun (value: GenericCapsule) -> value.DefinitionKey) generics
                                |> Result.bind (fun _ ->
                                    canonical
                                        (fun (value: GenericDefinition) -> value.DefinitionKey)
                                        (generics |> List.collect _.Definitions)
                                    |> Result.bind (fun _ ->
                                        canonical
                                            (fun (value: GenericFunctionApplication) -> value.ApplicationKey)
                                            (generics |> List.collect _.Applications)
                                        |> Result.bind (fun applications ->
                                            canonical
                                                (fun (value: GenericFunctionApplication) ->
                                                    value.TemplateKey, value.ArgumentKeys)
                                                applications
                                            |> Result.bind (fun _ ->
                                                canonicalDeclarations (
                                                    contracts
                                                    @ (generics |> List.collect _.PrivateDeclarations)
                                                )
                                                |> Result.bind (fun allContracts ->
                                                    canonical
                                                        (fun (value: TypeApplicationContract) ->
                                                            value.TypeKey)
                                                        (typeApplications
                                                         @ (generics
                                                            |> List.collect _.PrivateTypeApplications))
                                                    |> Result.bind (fun allTypeApplications ->
                                                        canonical
                                                            (fun (value: TypeApplicationContract) ->
                                                                value.TemplateKey,
                                                                value.ArgumentKeys,
                                                                value.HoleIndexes)
                                                            allTypeApplications
                                                        |> Result.bind (fun _ ->
                                                            canonical
                                                                (fun (value: FixedArrayContract) ->
                                                                    value.TypeKey)
                                                                (fixedArrays
                                                                 @ (generics
                                                                    |> List.collect _.PrivateFixedArrays))
                                                            |> Result.bind (fun allFixedArrays ->
                                                                canonical
                                                                    (fun (value: FixedArrayContract) ->
                                                                        value.ElementTypeKey,
                                                                        value.Length)
                                                                    allFixedArrays
                                                                |> Result.bind (fun _ ->
                                                                    canonical
                                                                        (fun (value: ConformanceContract) ->
                                                                            value.ConformanceKey)
                                                                        (conformances
                                                                         @ (generics
                                                                            |> List.collect
                                                                                _.PrivateConformances))
                                                                    |> Result.bind
                                                                        (fun allConformances ->
                                                                            (sourceFreeIdentityAdmission
                                                                                allContracts
                                                                                allTypeApplications
                                                                                allFixedArrays
                                                                                allConformances
                                                                                relations
                                                                                generics
                                                                                (applications
                                                                                 @ Projection.inheritedDefaultApplications
                                                                                     allContracts
                                                                                     allConformances
                                                                                 |> List.distinctBy
                                                                                     _.ApplicationKey))
                                                                            |> Result.map (fun () ->
                                                                                { Contracts = contracts
                                                                                  TypeApplications =
                                                                                    typeApplications
                                                                                  FixedArrays =
                                                                                    fixedArrays
                                                                                  Conformances =
                                                                                    conformances
                                                                                  Relations = relations
                                                                                  Generics = generics
                                                                                  GenericAuthorities =
                                                                                    compilations
                                                                                    |> List.collect
                                                                                        _.GenericAuthorities
                                                                                  PublicContract =
                                                                                    compilations
                                                                                    |> List.map (
                                                                                        _.PublicContract
                                                                                        >> ContentHash.value
                                                                                    )
                                                                                    |> List.distinct
                                                                                    |> List.sort
                                                                                    |> String.concat
                                                                                        "|"
                                                                                    |> ContentHash.ofString })))))))))))))))))

    // Every identity a selected dependency closure names: its contracts, its conformances and
    // everything its capsules reach (definitions, bodies, applications and private closure).
    let compilationReach (compilation: SourceFreeCompilation) =
        let applicationTemplate (key: StableKey) =
            StableKey.firstStepOf [ "application" ] key
            |> Option.map (fun (owner, _, _) -> owner)

        let rec nodeKeys nodes =
            nodes
            |> List.collect (fun node -> node.NodeTypeKey :: node.Keys @ nodeKeys node.Children)

        let conformanceKeys (conformance: ConformanceContract) =
            [ yield conformance.ConformanceKey
              yield conformance.TargetTypeKey
              yield conformance.InterfaceKey
              yield! conformance.InterfaceArguments
              for binding in conformance.MemberBindings do
                  yield binding.Slot
                  yield binding.Target
                  yield! applicationTemplate binding.Target |> Option.toList ]

        [ for contract in compilation.Contracts do
              yield contract.DeclarationKey
          for conformance in compilation.Conformances do
              yield! conformanceKeys conformance
          for capsule in compilation.Generics do
              yield capsule.DefinitionKey
              yield! capsule.PrivateClosure

              for definition in capsule.Definitions do
                  yield definition.DefinitionKey
                  yield! definition.Parameters |> List.map _.TypeKey
                  yield definition.ResultType
                  yield! definition.FailureType |> Option.toList

                  for constraint' in definition.Constraints do
                      yield constraint'.SubjectTypeKey
                      yield constraint'.InterfaceKey
                      yield! constraint'.ArgumentTypeKeys

                  yield! nodeKeys definition.Body

              for application in capsule.Applications do
                  yield application.ApplicationKey
                  yield application.TemplateKey
                  yield! application.ArgumentKeys

              yield! capsule.PrivateDeclarations |> List.map _.DeclarationKey

              for conformance in capsule.PrivateConformances do
                  yield! conformanceKeys conformance ]
        |> Set.ofList

    let rehydrateSourceFreeDependency initialContext cohort bundle =
        { Bundle = bundle
          Cohort = cohort
          Catalog = ImportedTypeCatalog.rehydrate initialContext (Projection.declarations bundle)
          AuthenticatedTypeKeys = Set.empty }

    let loadSourceFreeDependencyWithContext trustKey package cohort bundlePath context =
        Projection.readImage bundlePath
        |> Result.bind (Projection.admissionInputs trustKey package cohort >> Projection.admit)
        |> Result.map (Projection.consume >> rehydrateSourceFreeDependency context cohort)

    let loadSourceFreeDependency trustKey package cohort bundlePath =
        loadSourceFreeDependencyWithContext trustKey package cohort bundlePath (SemanticContext.create ())

    // Library imports admit through the session's ImportAdmission, so a bundle is decoded and
    // verified once per session and an aggregate session charges its bytes once per distinct
    // admission; each consumer still rehydrates the shared admission into its own context.
    let private importCharge work identity bytes =
        if work.BoundAggregateWork then
            work.Queries.ChargeDistinctWork("imported-bytes", work.Queries.Limits.MaxImportedBytes, identity, bytes)
            |> CompilerFailure.ofQueryResult
        else
            Ok()

    let loadLibraryDependency (work: CompilationWork) trustKey package cohort bundlePath context =
        work.Cancellation.ThrowIfCancellationRequested()

        ImportAdmission.admit work.Imports work.Queries (importCharge work) trustKey package cohort bundlePath
        |> Result.map (rehydrateSourceFreeDependency context cohort)

    // The same session admission for an image the caller already holds, so the bytes it
    // retains are exactly the bytes admitted.
    let loadLibraryImage (work: CompilationWork) trustKey package cohort image context =
        work.Cancellation.ThrowIfCancellationRequested()

        ImportAdmission.admitImage work.Imports work.Queries (importCharge work) trustKey package cohort image
        |> Result.map (rehydrateSourceFreeDependency context cohort)

    /// The per-bundle selection indexes of one admission: functions of its admitted declarations,
    /// opaque representations, type applications and fixed arrays only, so every consumer and
    /// every closure round of every consumer selects through the same maps. Declarations carry
    /// their opaque representation where the bundle has one, in the bundle's order.
    [<NoComparison>]
    type BundleSelectionIndex =
        { Templates: Map<StableKey, StableKey>
          Representations: Map<StableKey, DeclarationContract>
          Declarations: DeclarationContract list
          ApplicationsByKey: Map<StableKey, TypeApplicationContract>
          ApplicationsByTemplate: Map<StableKey, StableKey list>
          MembersByOwner: Map<string, StableKey list>
          CleanupByOwner: Map<StableKey, StableKey list>
          FixedArraysByKey: Map<StableKey, FixedArrayContract>
          // The admitted declarations by key, as the bundle lists them (the first of a key).
          AdmittedByKey: Map<StableKey, DeclarationContract>
          // `Declarations` by key (the first of a key).
          DeclarationsByKey: Map<StableKey, DeclarationContract>
          // Each capsule-bearing declaration of `Declarations` by its key text, with its position.
          CapsuleDeclarations: Map<string, int * StableKey>
          // Every symbolic identity `Declarations` claim: its position among the claimed keys and
          // the owners of its claims in claim order.
          SymbolicClaims: Map<StableKey, int * StableKey list>
          // The keys whose `Declarations` claims already name more than one owner.
          SymbolicConflicts: StableKey list
          // The identities the bundle's declarations, type applications, fixed arrays and
          // conformances occupy.
          OccupiedIdentities: Set<StableKey>
          // The generic parameter keys of the admitted declarations.
          GenericParameterKeys: Set<StableKey> }

    /// Content key of one admission's selection indexes: its admission identity and the compiler
    /// build, the only inputs the indexes read.
    let selectionIndexKey (compiler: string) admission =
        let text = StringBuilder()

        for field in [ "buk.import-selection-index.v1"; compiler; ContentHash.value admission ] do
            text.Append(field.Length).Append(':').Append(field).Append('\n') |> ignore

        ContentHash.ofString (text.ToString())

    // The first declaration of each key, as `List.tryFind` over the list finds it.
    let firstByKey (declarations: DeclarationContract list) =
        declarations
        |> List.rev
        |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
        |> Map.ofList

    // A declaration's symbolic identity claims: (claimed key, owner), in claim order.
    let private symbolicIdentityClaims declaration =
        declarationIdentityClaims declaration
        |> List.choose (function
            | key, SymbolicTypeIdentity owner -> Some(key, owner)
            | _ -> None)

    // Adds symbolic claims to `claims` in order: a new key takes the next position (the order
    // `List.groupBy` gives the claims of a list), an existing key appends the owner.
    let private symbolicClaims (claims: Map<StableKey, int * StableKey list>) (added: (StableKey * StableKey) list) =
        added
        |> List.fold
            (fun (claims: Map<StableKey, int * StableKey list>) (key, owner) ->
                match Map.tryFind key claims with
                | Some(position, owners) -> Map.add key (position, owners @ [ owner ]) claims
                | None -> Map.add key (claims.Count, [ owner ]) claims)
            claims

    // Each capsule-bearing declaration by its key text, with its position in `declarations`
    // (the first of a key).
    let capsuleDeclarations (declarations: DeclarationContract list) =
        declarations
        |> List.indexed
        |> List.filter (fun (_, declaration) -> declaration.GenericCapsule.IsSome)
        |> List.rev
        |> List.map (fun (position, declaration) ->
            StableKey.value declaration.DeclarationKey, (position, declaration.DeclarationKey))
        |> Map.ofList

    // The generic parameter keys a declaration introduces (source-free materialization's roots).
    let private genericParameterKeys (contract: DeclarationContract) =
        match contract.Shape with
        | ConstantDeclaration _ -> []
        | TypeDeclaration type' -> type'.GenericParameters |> List.map snd
        | TypeAliasDeclaration alias -> alias.GenericParameters |> List.map snd
        | FunctionDeclaration function' -> function'.GenericParameters |> List.map snd
        | InterfaceDeclaration interface' ->
            interface'.SelfTypeKey
            :: ((interface'.GenericParameters |> List.map snd)
                @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                @ (interface'.Methods
                   |> List.collect (fun method' -> method'.GenericParameters |> List.map snd)))

    let private computeSelectionIndex bundle =
        let representations =
            Projection.opaqueRepresentations bundle
            |> List.map (fun declaration -> declaration.DeclarationKey, declaration)
            |> Map.ofList

        let withRepresentation (declaration: DeclarationContract) : DeclarationContract =
            Map.tryFind declaration.DeclarationKey representations
            |> Option.defaultValue declaration

        let declarations = Projection.declarations bundle |> List.map withRepresentation

        let applicationsByKey =
            Projection.typeApplications bundle
            |> List.map (fun application -> application.TypeKey, application)
            |> Map.ofList

        let symbolicClaims =
            symbolicClaims Map.empty (declarations |> List.collect symbolicIdentityClaims)

        { Templates =
            Projection.typeApplications bundle
            |> List.map (fun application -> application.TypeKey, application.TemplateKey)
            |> Map.ofList
          Representations = representations
          Declarations = declarations
          ApplicationsByKey = applicationsByKey
          ApplicationsByTemplate =
            applicationsByKey
            |> Map.values
            |> Seq.groupBy _.TemplateKey
            |> Seq.map (fun (template, applications) -> template, applications |> Seq.map _.TypeKey |> Seq.toList)
            |> Map.ofSeq
          MembersByOwner =
            declarations
            |> List.choose (fun candidate ->
                match candidate.Shape with
                | FunctionDeclaration _
                | ConstantDeclaration _ ->
                    let key = StableKey.value candidate.DeclarationKey
                    let suffix = String.Concat("/member/", candidate.Name)

                    if key.EndsWith(suffix, StringComparison.Ordinal) then
                        Some(key.Substring(0, key.Length - suffix.Length), candidate.DeclarationKey)
                    else
                        None
                | _ -> None)
            |> List.groupBy fst
            |> List.map (fun (owner, members) -> owner, members |> List.map snd)
            |> Map.ofList
          CleanupByOwner =
            declarations
            |> List.choose (fun contract ->
                match contract.Shape with
                | FunctionDeclaration function' when function'.IsCleanup ->
                    function'.Parameters
                    |> List.tryHead
                    |> Option.map (fun parameter ->
                        let owner =
                            Map.tryFind parameter.TypeKey applicationsByKey
                            |> Option.map _.TemplateKey
                            |> Option.defaultValue parameter.TypeKey

                        owner, contract.DeclarationKey)
                | _ -> None)
            |> List.groupBy fst
            |> List.map (fun (owner, values) -> owner, values |> List.map snd)
            |> Map.ofList
          FixedArraysByKey =
            Projection.fixedArrays bundle
            |> List.map (fun array -> array.TypeKey, array)
            |> Map.ofList
          AdmittedByKey = firstByKey (Projection.declarations bundle)
          DeclarationsByKey = firstByKey declarations
          CapsuleDeclarations = capsuleDeclarations declarations
          SymbolicClaims = symbolicClaims
          SymbolicConflicts =
            symbolicClaims
            |> Map.toList
            |> List.filter (fun (_, (_, owners)) -> (owners |> List.distinct).Length > 1)
            |> List.map fst
          OccupiedIdentities =
            Set.unionMany
                [ Projection.declarations bundle
                  |> List.collect declarationIdentityKeys
                  |> Set.ofList
                  Projection.typeApplications bundle |> List.map _.TypeKey |> Set.ofList
                  Projection.fixedArrays bundle |> List.map _.TypeKey |> Set.ofList
                  Projection.conformances bundle
                  |> List.collect conformanceIdentityKeys
                  |> Set.ofList ]
          GenericParameterKeys =
            Projection.declarations bundle
            |> List.collect genericParameterKeys
            |> Set.ofList }

    /// Where selection obtains a bundle's indexes: the import-facts role's table of this process
    /// (shared by every consumer of an admission made by admit) or a computation per call.
    [<NoEquality; NoComparison>]
    type SelectionIndexes =
        { Table: (SingleFlightLru.Table<BundleSelectionIndex> * WorkerBudget) option
          Cancellation: Threading.CancellationToken }

    /// Selection that computes every bundle's indexes per call.
    let computedSelectionIndexes =
        { Table = None
          Cancellation = Threading.CancellationToken.None }

    let private selectionIndex (indexes: SelectionIndexes) (queries: QueryExecutor option) dependency =
        let admitted = Projection.admission dependency.Bundle

        let compute () =
            Ok(computeSelectionIndex dependency.Bundle)

        let measure name compute =
            match queries with
            | Some queries -> queries.Measure(name, compute)
            | None -> compute ()

        match indexes.Table, Projection.admittedIdentity admitted with
        | Some(table, workers), Some identity ->
            SingleFlightLru.obtain
                table
                indexes.Cancellation
                (fun wait -> measure "import-index-wait" (fun () -> workers.Await(indexes.Cancellation, wait)))
                (selectionIndexKey CompilerBuildIdentity.value.Value identity)
                (fun index -> measure "import-index-hit" (fun () -> Ok index))
                (fun () -> measure "import-index-miss" compute)
        | _ -> compute ()
        |> function
            | Ok index -> index
            | Error() -> invalidOp "selection indexes are total"

    // The first capsule-bearing declaration of `capsules` (`capsuleDeclarations`, in the bundle's
    // order) whose key followed by `/application/` begins `target`: each such key ends where
    // `target` has `/application/`.
    let capsuleApplicationOwner (capsules: Map<string, int * StableKey>) (target: string) =
        let marker = "/application/"

        let rec candidates from found =
            match target.IndexOf(marker, from, StringComparison.Ordinal) with
            | -1 -> found
            | at ->
                let found =
                    match Map.tryFind (target.Substring(0, at)) capsules with
                    | Some candidate -> candidate :: found
                    | None -> found

                candidates (at + 1) found

        match candidates 0 [] with
        | [] -> None
        | found -> found |> List.minBy fst |> snd |> Some

    // The public keys one capsule names (its private closure, its definitions' signatures,
    // constraints and bodies, and its private applications, arrays and conformances): a function of
    // the capsule's content, so one closure computes them once per capsule hash.
    let private capsulePublicKeys (cache: Dictionary<ContentHash, Set<StableKey>>) (capsule: GenericCapsule) =
        match cache.TryGetValue capsule.Hash with
        | true, keys -> keys
        | false, _ ->
            let rec nodeKeys nodes =
                nodes
                |> List.collect (fun node -> node.NodeTypeKey :: node.Keys @ nodeKeys node.Children)

            let keys =
                [ yield! capsule.PrivateClosure
                  yield!
                      capsule.Definitions
                      |> List.collect (fun definition ->
                          definition.GenericParameters
                          @ (definition.Parameters |> List.map _.TypeKey)
                          @ [ definition.ResultType ]
                          @ (definition.FailureType |> Option.toList)
                          @ (definition.Constraints
                             |> List.collect (fun constraint' ->
                                 constraint'.SubjectTypeKey
                                 :: constraint'.InterfaceKey
                                 :: constraint'.ArgumentTypeKeys))
                          @ (definition.Body |> nodeKeys)
                          @ (definition.TakeFailureDispositions
                             |> List.collect (fun (_, dispositions) ->
                                 dispositions
                                 |> List.choose (function
                                     | DischargedContract key
                                     | EnvironmentDischargedContract key
                                     | CommittedContract key -> Some key
                                     | ReturnedContract
                                     | TransferredContract _
                                     | InvokedContract _
                                     | ReclaimedContract _ -> None))))
                  for application in capsule.PrivateTypeApplications do
                      yield application.TypeKey
                      yield application.TemplateKey
                      yield! application.ArgumentKeys
                  for array in capsule.PrivateFixedArrays do
                      yield array.TypeKey
                      yield array.ElementTypeKey
                      yield! Projection.extentDependencies array.Length
                  for conformance in capsule.PrivateConformances do
                      yield conformance.ConformanceKey
                      yield conformance.TargetTypeKey
                      yield conformance.InterfaceKey
                      yield! conformance.GenericParameters
                      yield! conformance.InterfaceArguments

                      yield!
                          conformance.MemberBindings
                          |> List.collect (fun { Slot = slot; Target = bound } -> [ slot; bound ])

                      yield!
                          conformance.AssociatedItems
                          |> List.collect (function
                              | _, AssociatedTypeContract key
                              | _, AssociatedConstructorContract(_, key) -> [ key ]
                              | _, AssociatedRelationContract _ -> []
                              | _, AssociatedConstContract value -> Projection.constantDependencies value) ]
                |> Set.ofList

            cache[capsule.Hash] <- keys
            keys

    // `reached` holds every identity the consumer's selected closures reach across all
    // dependencies (decision CP1). A capsule dispatches through the conformances of the
    // types and interfaces it reaches, and a member call reaches any conformance whose member
    // it names (decisions MR5, MR6), so this bundle contributes, through its conformance index,
    // each conformance whose head is reached and whose interface is reached or whose member
    // the consumer's `demand` names, whether or not the consumer imported them.
    // A capsule is shared by its owner (decision CP2): a reached generic declaration this
    // package owns is loaded from this bundle, never from a dependent's copy.
    let private selectSourceFree
        (capsuleKeys: Dictionary<ContentHash, Set<StableKey>>)
        (index: BundleSelectionIndex)
        recording
        ordinal
        (demand: MemberDemand)
        (reached: Set<StableKey>)
        requiredDeclarations
        dependency
        =
        let package = Projection.package dependency.Bundle
        let templates = index.Templates

        let templateOf key = Map.tryFind key templates

        let requiredDeclarations =
            let explicit = Set.ofList requiredDeclarations

            let ownerDemands =
                reached
                |> Set.filter (fun key ->
                    not (explicit.Contains key)
                    && Projection.declarationOwnedByPackage templateOf package key
                    && ImportedTypeCatalog.contains key dependency.Catalog
                    && (Map.tryFind key index.AdmittedByKey |> Option.exists _.GenericCapsule.IsSome))
                |> Set.toList

            requiredDeclarations @ ownerDemands

        let representations = index.Representations

        let withRepresentation (declaration: DeclarationContract) : DeclarationContract =
            Map.tryFind declaration.DeclarationKey representations
            |> Option.defaultValue declaration

        let declarations = index.Declarations
        let applicationsByKey = index.ApplicationsByKey
        let applicationsByTemplate = index.ApplicationsByTemplate
        let membersByOwner = index.MembersByOwner
        let cleanupByOwner = index.CleanupByOwner

        let require key =
            match ImportedTypeCatalog.contains key dependency.Catalog, Map.tryFind key index.AdmittedByKey with
            | true, Some declaration -> Ok(withRepresentation declaration)
            | _ -> Error(MissingSection $"declaration/{StableKey.value key}")

        let requireAll keys =
            keys
            |> List.map require
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun contract -> contract :: accumulated)))
                (Ok [])
            |> Result.map List.rev

        let requireClosed preferred keys =
            preferred @ (Set.difference keys (Set.ofList preferred) |> Set.toList)
            |> List.distinct
            |> requireAll

        let fixedArraysByKey = index.FixedArraysByKey

        // One dependency demand shares this cumulative bound and completed-key cache.
        // The explicit stack detects active cycles; only completed closures are cached.
        // Companion bytes remain lazy and are loaded through the authenticated bundle.
        let mutable sourceFreeLoadWork = 0L

        let chargeSourceFreeLoad amount =
            sourceFreeLoadWork <- sourceFreeLoadWork + int64 amount

            if sourceFreeLoadWork > 1048576L then
                invalidOp "BND001 source-free dependency closure exceeds the admitted work budget"

        let declarationKeyCache =
            Collections.Generic.Dictionary<StableKey, StableKey list>()

        let declarationKeys key =
            let pending = Collections.Generic.Stack<StableKey * bool>()
            let active = Collections.Generic.HashSet<StableKey>()
            pending.Push(key, false)

            while pending.Count > 0 do
                let current, expanded = pending.Pop()
                chargeSourceFreeLoad 1

                if declarationKeyCache.ContainsKey current then
                    ()
                elif expanded then
                    active.Remove current |> ignore

                    let declarations =
                        if ImportedTypeCatalog.contains current dependency.Catalog then
                            [ current ]
                        else
                            match Map.tryFind current applicationsByKey, Map.tryFind current fixedArraysByKey with
                            | None, Some array -> declarationKeyCache[array.ElementTypeKey]
                            | Some application, _ ->
                                application.TemplateKey :: application.ArgumentKeys
                                |> List.collect (fun child -> declarationKeyCache[child])
                                |> List.distinct
                            | None, None -> []

                    chargeSourceFreeLoad declarations.Length
                    declarationKeyCache[current] <- declarations
                elif active.Add current then
                    pending.Push(current, true)

                    let children =
                        if ImportedTypeCatalog.contains current dependency.Catalog then
                            []
                        else
                            match Map.tryFind current applicationsByKey, Map.tryFind current fixedArraysByKey with
                            | None, Some array -> array.ElementTypeKey :: Projection.extentDependencies array.Length
                            | Some application, _ -> application.TemplateKey :: application.ArgumentKeys
                            | None, None -> []

                    for child in List.rev children do
                        if not (declarationKeyCache.ContainsKey child) then
                            pending.Push(child, false)
                else
                    invalidOp "BND001 cyclic source-free dependency type closure"

            declarationKeyCache[key]

        let closeInterfaces (seen: Set<StableKey>) (keys: StableKey list) =
            let seen = Collections.Generic.HashSet<StableKey>(seen)
            let pending = Collections.Generic.Queue<StableKey>(keys)
            let mutable failure = None

            while pending.Count > 0 && failure.IsNone do
                let key = pending.Dequeue()
                chargeSourceFreeLoad 1

                if seen.Add key then
                    match require key with
                    | Error error -> failure <- Some error
                    | Ok contract ->
                        let prerequisites =
                            match contract.Shape with
                            | ConstantDeclaration(typeKey, value) -> typeKey :: Projection.constantDependencies value
                            | TypeDeclaration type' ->
                                let memberOwners =
                                    contract.DeclarationKey
                                    :: (Map.tryFind contract.DeclarationKey applicationsByTemplate
                                        |> Option.defaultValue [])

                                (match type'.Kind with
                                 | ScalarConstantArgumentContract term -> Projection.scalarConstantDependencies term
                                 | OpaqueContract representation -> [ representation ]
                                 | _ -> [])
                                @ (type'.Fields |> List.map _.TypeKey)
                                @ (type'.Cases |> List.collect _.Fields |> List.map _.TypeKey)
                                @ (Map.tryFind contract.DeclarationKey cleanupByOwner |> Option.defaultValue [])
                                @ (memberOwners
                                   |> List.collect (
                                       StableKey.value
                                       >> fun owner -> Map.tryFind owner membersByOwner |> Option.defaultValue []
                                   ))
                            | TypeAliasDeclaration alias -> declarationKeys alias.TargetTypeKey
                            | FunctionDeclaration function' ->
                                function'.ResultType :: (function'.FailureType |> Option.toList)
                                @ (function'.Parameters |> List.map _.TypeKey)
                                @ (function'.TakeFailureDispositions
                                   |> List.collect (fun (_, dispositions) ->
                                       dispositions
                                       |> List.choose (function
                                           | TransferredContract key
                                           | DischargedContract key
                                           | EnvironmentDischargedContract key
                                           | CommittedContract key
                                           | InvokedContract key
                                           | ReclaimedContract key -> Some key
                                           | ReturnedContract -> None)))
                                @ (function'.Constraints
                                   |> List.collect (fun constraint' ->
                                       constraint'.InterfaceKey :: constraint'.ArgumentTypeKeys))
                            | InterfaceDeclaration interface' ->
                                (interface'.Constraints
                                 |> List.collect (fun constraint' ->
                                     constraint'.InterfaceKey :: constraint'.ArgumentTypeKeys))
                                @ (interface'.AssociatedTypes
                                   |> List.collect (fun (_, key, value) -> key :: Option.toList value))
                                @ (interface'.AssociatedConsts
                                   |> List.collect (fun (_, typeKey, value) ->
                                       typeKey
                                       :: (value
                                           |> Option.map Projection.constantDependencies
                                           |> Option.defaultValue [])))
                                @ (interface'.Methods
                                   |> List.collect (fun method' ->
                                       method'.ResultType :: (method'.FailureType |> Option.toList)
                                       @ (method'.DefaultImplementation |> Option.toList)
                                       @ (method'.Parameters |> List.map _.TypeKey)
                                       @ (method'.Constraints
                                          |> List.collect (fun constraint' ->
                                              constraint'.InterfaceKey :: constraint'.ArgumentTypeKeys))
                                       @ (method'.TakeFailureDispositions
                                          |> List.collect (fun (_, dispositions) ->
                                              dispositions
                                              |> List.choose (function
                                                  | TransferredContract key
                                                  | DischargedContract key
                                                  | EnvironmentDischargedContract key
                                                  | CommittedContract key
                                                  | InvokedContract key
                                                  | ReclaimedContract key -> Some key
                                                  | ReturnedContract -> None)))))

                        prerequisites
                        |> List.collect declarationKeys
                        |> List.distinct
                        |> List.iter pending.Enqueue

            match failure with
            | Some error -> Error error
            | None -> Ok(seen |> Set.ofSeq)

        closeInterfaces Set.empty requiredDeclarations
        |> Result.bind (requireClosed requiredDeclarations)
        |> Result.bind (fun contracts ->
            let required = contracts |> List.map _.DeclarationKey |> Set.ofList

            // The conformances the index selects (decision MR5): coherence makes a conformance a
            // global fact, so one whose head is reached (a builtin head always is, because every
            // consumer can name it) is admitted when its interface is reached, or when the
            // consumer's source names one of its members in member position. Nothing is admitted
            // for a head the consumer cannot reach or a member it never names.
            let indexed =
                Projection.conformanceIndex dependency.Bundle
                |> List.filter (fun entry ->
                    let head = StableKey.value entry.Head
                    let builtin = BuiltinTypeIdentity.tryParseStableKey head

                    (builtin.IsSome || reached.Contains entry.Head)
                    && (reached.Contains entry.Interface
                        || entry.Members
                           |> List.exists (fun name ->
                               demand.Names.Contains name
                               || (builtin
                                   |> Option.exists (fun identity -> demand.BuiltinStatic.Contains(identity, name))))))
                |> List.map _.Conformance
                |> Set.ofList

            let conformances =
                Projection.conformances dependency.Bundle
                |> List.filter (fun conformance ->
                    (declarationKeys conformance.TargetTypeKey |> List.exists required.Contains)
                    || required.Contains conformance.InterfaceKey
                    || indexed.Contains conformance.ConformanceKey
                    || conformance.MemberBindings |> List.exists (_.Target >> reached.Contains)
                    || conformance.MemberBindings
                       |> List.exists (fun { Slot = contract; Target = bound } ->
                           required.Contains contract || required.Contains bound))

            // An inherited default's application row is reconstructed from its
            // conformance and interface (decision CP6), so the binding needs the
            // default's declaration, whose capsule its owner publishes.
            let inheritedTemplates =
                Projection.inheritedDefaultApplications declarations conformances
                |> List.map (fun row -> row.ApplicationKey, row.TemplateKey)
                |> Map.ofList

            conformances
            |> List.collect (fun conformance ->
                [ conformance.InterfaceKey ]
                // A structural predicate prerequisite names a compiler-owned identity, no declaration.
                @ (conformance.Constraints
                   |> List.map _.InterfaceKey
                   |> List.filter (StableKey.value >> BuiltinPredicateIdentity.isPredicateKey >> not))
                @ (conformance.MemberBindings
                   |> List.map (fun { Target = target } ->
                       Map.tryFind target inheritedTemplates
                       |> Option.orElseWith (fun () ->
                           capsuleApplicationOwner index.CapsuleDeclarations (StableKey.value target))
                       |> Option.defaultValue target)))
            |> List.distinct
            |> closeInterfaces required
            |> Result.bind (Set.toList >> requireAll)
            |> Result.bind (fun conformanceContracts ->
                let contracts = contracts @ conformanceContracts |> List.distinctBy _.DeclarationKey

                let relationHashes =
                    (contracts |> List.collect _.Relations)
                    @ callableRelationHashes contracts
                    @ (conformances
                       |> List.collect (fun conformance ->
                           conformance.AssociatedItems
                           |> List.choose (function
                               | _, AssociatedRelationContract hash -> Some hash
                               | _ -> None)))

                relationHashes
                |> List.distinct
                |> List.map (fun hash -> loadClosureRelation recording ordinal hash dependency)
                |> List.fold
                    (fun state value ->
                        state
                        |> Result.bind (fun accumulated ->
                            value |> Result.map (fun relation -> relation :: accumulated)))
                    (Ok [])
                |> Result.bind (fun relations ->
                    let relations = List.rev relations

                    let descriptors =
                        relations |> List.map (fun value -> value.Hash, value.Descriptor) |> Map.ofList

                    // Inspection consumes copied facts, but later definition selection
                    // needs the original authenticated handles. Keep both after the
                    // same lazy load; combining raw records cannot mint authority.
                    let loadedGenerics =
                        lazy
                            (contracts
                             |> List.choose _.GenericCapsule
                             |> List.distinct
                             |> List.map (fun hash -> loadClosureGeneric recording ordinal hash dependency)
                             |> List.fold
                                 (fun state value ->
                                     state
                                     |> Result.bind (fun accumulated ->
                                         value |> Result.map (fun generic -> generic :: accumulated)))
                                 (Ok [])
                             |> Result.map (fun capsules -> capsules, capsules |> List.map Projection.capsuleFacts))

                    let invalidConformance =
                        match loadedGenerics.Value with
                        | Error problem -> Some problem
                        | Ok _ when conformances.IsEmpty -> None
                        | Ok(_, generics) ->
                            // One verification context serves every selected conformance.
                            let definitions =
                                generics
                                |> List.collect _.Definitions
                                |> List.map (fun definition -> definition.DefinitionKey, definition)
                                |> Map.ofList

                            let applications =
                                (generics |> List.collect _.Applications)
                                @ Projection.inheritedDefaultApplications contracts conformances
                                |> List.distinct

                            let byKey =
                                contracts |> List.map (fun value -> value.DeclarationKey, value) |> Map.ofList

                            let context =
                                Projection.conformanceVerificationContext
                                    (fun hash -> Map.tryFind hash descriptors)
                                    byKey
                                    (Projection.typeApplications dependency.Bundle)
                                    (Projection.fixedArrays dependency.Bundle)
                                    definitions
                                    applications
                                    conformances

                            conformances
                            |> List.tryPick (fun conformance ->
                                match Projection.verifyConformanceInContext context conformance with
                                | Ok() -> None
                                | Error problem -> Some problem)

                    let invalidCallable =
                        Projection.relationSignatureMismatch
                            (fun hash -> Map.tryFind hash descriptors)
                            (Projection.typeApplications dependency.Bundle)
                            contracts

                    let invalidDisjoint =
                        Projection.disjointPlaceMismatch
                            (fun hash -> Map.tryFind hash descriptors)
                            (Projection.declarations dependency.Bundle)
                            (Projection.typeApplications dependency.Bundle)
                            contracts

                    match invalidConformance with
                    | Some problem -> Error problem
                    | None when invalidCallable ->
                        Error(VerificationFailed "BKI223 imported relation/signature mismatch")
                    | None when invalidDisjoint.IsSome ->
                        Error(
                            VerificationFailed
                                $"BKI255 imported Disjoint names a place outside the exclusive results of {StableKey.value invalidDisjoint.Value}"
                        )
                    | None ->
                        loadedGenerics.Value
                        |> Result.bind (fun (genericAuthorities, generics) ->
                            let generics = List.rev generics
                            let privateContracts = generics |> List.collect _.PrivateDeclarations

                            let genericPublicKeys =
                                generics |> List.map (capsulePublicKeys capsuleKeys) |> Set.unionMany

                            let allTypeApplications =
                                Projection.typeApplications dependency.Bundle
                                @ (generics |> List.collect _.PrivateTypeApplications)

                            let allFixedArrays =
                                Projection.fixedArrays dependency.Bundle
                                @ (generics |> List.collect _.PrivateFixedArrays)

                            // The symbolic claims of the bundle's declarations, then of the
                            // selected capsules' private declarations, in claim order.
                            let symbolicOwnerGroups =
                                privateContracts
                                |> List.collect symbolicIdentityClaims
                                |> symbolicClaims index.SymbolicClaims

                            // Only a key the bundle already disagrees on or a private claim
                            // touches can disagree; the first in claim order is reported.
                            let conflictingSymbolicOwner =
                                index.SymbolicConflicts
                                @ (privateContracts |> List.collect symbolicIdentityClaims |> List.map fst)
                                |> List.distinct
                                |> List.choose (fun key ->
                                    let position, owners = symbolicOwnerGroups[key]
                                    let owners = owners |> List.distinct

                                    if owners.Length = 1 then
                                        None
                                    else
                                        Some(position, (key, owners)))
                                |> function
                                    | [] -> None
                                    | conflicts -> conflicts |> List.minBy fst |> snd |> Some

                            let symbolicOwner key =
                                Map.tryFind key symbolicOwnerGroups |> Option.map (snd >> List.head)

                            let canonical key values =
                                values
                                |> List.groupBy key
                                |> List.map (fun (_, copies) ->
                                    if copies |> List.forall ((=) copies.Head) then
                                        Ok copies.Head
                                    else
                                        Error(
                                            VerificationFailed
                                                "BKI217 generic capsules disagree on a shared semantic identity"
                                        ))
                                |> List.fold
                                    (fun state value ->
                                        state
                                        |> Result.bind (fun accumulated ->
                                            value |> Result.map (fun item -> item :: accumulated)))
                                    (Ok [])
                                |> Result.map List.rev

                            let canonicalApplications =
                                canonical
                                    (fun (value: GenericFunctionApplication) -> value.ApplicationKey)
                                    (generics |> List.collect _.Applications)

                            let aggregateOccupiedIdentities =
                                Set.unionMany
                                    [ index.OccupiedIdentities
                                      privateContracts |> List.collect declarationIdentityKeys |> Set.ofList
                                      generics
                                      |> List.collect _.PrivateTypeApplications
                                      |> List.map _.TypeKey
                                      |> Set.ofList
                                      generics
                                      |> List.collect _.PrivateFixedArrays
                                      |> List.map _.TypeKey
                                      |> Set.ofList
                                      generics
                                      |> List.collect _.PrivateConformances
                                      |> List.collect conformanceIdentityKeys
                                      |> Set.ofList
                                      generics
                                      |> List.collect (fun capsule ->
                                          (capsule.Definitions |> List.map _.DefinitionKey)
                                          @ (capsule.Definitions |> List.collect _.GenericParameters)
                                          @ (capsule.Applications |> List.map _.ApplicationKey))
                                      |> Set.ofList ]

                            let generativeAdmission =
                                match conflictingSymbolicOwner with
                                | Some(symbolicKey, owners) ->
                                    Error(
                                        VerificationFailed
                                            $"BKI217 declarations disagree on symbolic type ownership for '{StableKey.value symbolicKey}': {owners |> List.map StableKey.value}"
                                    )
                                | None ->
                                    canonicalApplications
                                    |> Result.bind (fun applications ->
                                        let domains = applications |> List.choose _.GenerativeDomain

                                        if not (ScopedRuntimeDomain.areFresh domains) then
                                            Error(
                                                VerificationFailed
                                                    "BKI229 source-free generic capsules reuse a generative domain"
                                            )
                                        elif
                                            not
                                                (Set.intersect (domains |> Set.ofList) aggregateOccupiedIdentities)
                                                    .IsEmpty
                                        then
                                            Error(
                                                VerificationFailed
                                                    "BKI217 source-free generative domain collides with a semantic identity"
                                            )
                                        else
                                            Ok())

                            let publicApplications =
                                allTypeApplications
                                |> List.map (fun value -> value.TypeKey, value)
                                |> Map.ofList

                            let publicArrays =
                                allFixedArrays |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

                            let genericPublicTypeKeys, genericTypesExceeded =
                                ImportedTypeCatalog.closeStableKeys genericPublicKeys (fun key ->
                                    [ match Map.tryFind key publicApplications with
                                      | Some application ->
                                          yield application.TemplateKey
                                          yield! application.ArgumentKeys
                                      | None -> ()
                                      match Map.tryFind key publicArrays with
                                      | Some array ->
                                          yield array.ElementTypeKey
                                          yield! Projection.extentDependencies array.Length
                                      | None -> ()
                                      yield! symbolicOwner key |> Option.toList ])

                            let genericPublicContracts =
                                declarations
                                |> List.filter (fun contract ->
                                    genericPublicTypeKeys.Contains contract.DeclarationKey)

                            (if genericTypesExceeded then
                                 Error(
                                     VerificationFailed "BKI504 source-free type closure exceeds the graph budget"
                                 )
                             else
                                 generativeAdmission)
                            |> Result.bind (fun () ->
                                canonical
                                    (fun (value: GenericDefinition) -> value.DefinitionKey)
                                    (generics |> List.collect _.Definitions))
                            |> Result.bind (fun _ ->
                                canonical
                                    (fun (value: DeclarationContract) -> value.DeclarationKey)
                                    (contracts @ genericPublicContracts @ privateContracts))
                            |> Result.bind (fun contracts ->
                                let typeRoots = Collections.Generic.HashSet<StableKey>()
                                let addType key = typeRoots.Add key |> ignore

                                // The first declaration of each key: the bundle's, then the
                                // selected capsules' private ones.
                                let availableDeclarationsByKey =
                                    privateContracts
                                    |> List.fold
                                        (fun (available: Map<StableKey, DeclarationContract>) declaration ->
                                            if available.ContainsKey declaration.DeclarationKey then
                                                available
                                            else
                                                Map.add declaration.DeclarationKey declaration available)
                                        index.DeclarationsByKey

                                let selectedDeclarations =
                                    Collections.Generic.Dictionary<StableKey, DeclarationContract>()

                                contracts
                                |> List.iter (fun declaration ->
                                    selectedDeclarations[declaration.DeclarationKey] <- declaration)

                                let declarationReferences declaration =
                                    match declaration.Shape with
                                    | ConstantDeclaration(typeKey, value) ->
                                        typeKey :: Projection.constantDependencies value
                                    | TypeDeclaration type' ->
                                        [ match type'.Kind with
                                          | ScalarConstantArgumentContract term ->
                                              yield! Projection.scalarConstantDependencies term
                                          | OpaqueContract key -> yield key
                                          | CFunctionPointerContract(_, parameters, result) ->
                                              yield result
                                              yield! parameters
                                          | CallableTypeContract { ParameterKeys = parameters
                                                                   ResultKey = result
                                                                   FailureKey = failure } ->
                                              yield result
                                              yield! failure |> Option.toList
                                              yield! parameters
                                          | TupleContract elements -> yield! elements
                                          | _ -> ()
                                          yield! type'.GenericParameters |> List.map snd
                                          yield! type'.Fields |> List.map _.TypeKey
                                          yield! type'.Cases |> List.collect _.Fields |> List.map _.TypeKey ]
                                    | TypeAliasDeclaration alias ->
                                        alias.TargetTypeKey :: (alias.GenericParameters |> List.map snd)
                                    | FunctionDeclaration function' ->
                                        [ yield function'.ResultType
                                          yield! function'.FailureType |> Option.toList
                                          yield! function'.GenericParameters |> List.map snd
                                          yield! function'.Parameters |> List.map _.TypeKey
                                          yield!
                                              function'.Constraints
                                              |> List.collect (fun constraint' ->
                                                  constraint'.SubjectTypeKey
                                                  :: constraint'.InterfaceKey
                                                  :: constraint'.ArgumentTypeKeys)
                                          yield!
                                              function'.TakeFailureDispositions
                                              |> List.collect (fun (_, dispositions) ->
                                                  dispositions
                                                  |> List.choose (function
                                                      | ReturnedContract -> None
                                                      | TransferredContract key
                                                      | DischargedContract key
                                                      | EnvironmentDischargedContract key
                                                      | CommittedContract key
                                                      | InvokedContract key
                                                      | ReclaimedContract key -> Some key)) ]
                                    | InterfaceDeclaration interface' ->
                                        [ yield interface'.SelfTypeKey
                                          yield! interface'.GenericParameters |> List.map snd
                                          yield!
                                              interface'.AssociatedConsts
                                              |> List.collect (fun (_, typeKey, value) ->
                                                  typeKey
                                                  :: (value
                                                      |> Option.map Projection.constantDependencies
                                                      |> Option.defaultValue []))
                                          yield!
                                              interface'.Constraints
                                              |> List.collect (fun constraint' ->
                                                  constraint'.SubjectTypeKey
                                                  :: constraint'.InterfaceKey
                                                  :: constraint'.ArgumentTypeKeys)
                                          yield!
                                              interface'.AssociatedTypes
                                              |> List.collect (fun (_, key, value) -> key :: Option.toList value)
                                          yield!
                                              interface'.Methods
                                              |> List.collect (fun method' ->
                                                  method'.MemberKey
                                                  :: method'.ResultType
                                                  :: ((method'.FailureType |> Option.toList)
                                                      @ (method'.DefaultImplementation |> Option.toList)
                                                      @ (method'.GenericParameters |> List.map snd)
                                                      @ (method'.Parameters |> List.map _.TypeKey)
                                                      @ (method'.Constraints
                                                         |> List.collect (fun constraint' ->
                                                             constraint'.SubjectTypeKey
                                                             :: constraint'.InterfaceKey
                                                             :: constraint'.ArgumentTypeKeys)))) ]

                                let applicationsByType =
                                    allTypeApplications
                                    |> List.map (fun application -> application.TypeKey, application)
                                    |> Map.ofList

                                let fixedArraysByType =
                                    allFixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

                                let genericTypeKeys =
                                    (contracts @ privateContracts)
                                    |> List.collect genericParameterKeys
                                    |> fun keys ->
                                        keys
                                        @ (generics
                                           |> List.collect (fun capsule ->
                                               capsule.Definitions |> List.collect _.GenericParameters))
                                    |> Set.ofList
                                    |> Set.union index.GenericParameterKeys

                                let symbolicDependents = Dictionary<StableKey, ResizeArray<StableKey>>()

                                let addSymbolicDependent source dependent =
                                    match symbolicDependents.TryGetValue source with
                                    | true, values -> values.Add dependent
                                    | false, _ -> symbolicDependents[source] <- ResizeArray([ dependent ])

                                for application in allTypeApplications do
                                    application.ArgumentKeys
                                    |> List.distinct
                                    |> List.iter (fun argument ->
                                        addSymbolicDependent argument application.TypeKey)

                                for array in allFixedArrays do
                                    addSymbolicDependent array.ElementTypeKey array.TypeKey

                                    Projection.extentDependencies array.Length
                                    |> List.iter (fun key -> addSymbolicDependent key array.TypeKey)

                                let _, symbolicExceeded =
                                    ImportedTypeCatalog.closeStableKeys genericTypeKeys (fun key ->
                                        match symbolicDependents.TryGetValue key with
                                        | true, values -> values :> seq<_>
                                        | false, _ -> Seq.empty)

                                let mutable materializationExceeded = symbolicExceeded

                                let selectedApplication (application: TypeApplicationContract) =
                                    typeRoots.Contains application.TypeKey

                                genericPublicKeys |> Set.iter addType

                                for contract in contracts do
                                    addType contract.DeclarationKey

                                    match contract.Shape with
                                    | ConstantDeclaration(typeKey, value) ->
                                        addType typeKey
                                        Projection.constantDependencies value |> List.iter addType
                                    | TypeDeclaration type' ->
                                        match type'.Kind with
                                        | OpaqueContract representation -> addType representation
                                        | _ -> ()

                                        type'.GenericParameters |> List.iter (snd >> addType)
                                        type'.Fields |> List.iter (_.TypeKey >> addType)
                                        type'.Cases |> List.collect _.Fields |> List.iter (_.TypeKey >> addType)
                                    | TypeAliasDeclaration alias ->
                                        alias.GenericParameters |> List.iter (snd >> addType)
                                        addType alias.TargetTypeKey
                                    | FunctionDeclaration function' ->
                                        function'.GenericParameters |> List.iter (snd >> addType)
                                        function'.Parameters |> List.iter (_.TypeKey >> addType)
                                        addType function'.ResultType
                                        function'.FailureType |> Option.iter addType
                                    | InterfaceDeclaration interface' ->
                                        addType interface'.SelfTypeKey
                                        interface'.GenericParameters |> List.iter (snd >> addType)

                                        interface'.AssociatedTypes
                                        |> List.iter (fun (_, key, value) ->
                                            addType key
                                            value |> Option.iter addType)

                                        interface'.AssociatedConsts
                                        |> List.iter (fun (_, typeKey, value) ->
                                            addType typeKey

                                            value
                                            |> Option.iter (Projection.constantDependencies >> List.iter addType))

                                        interface'.Methods
                                        |> List.iter (fun method' ->
                                            method'.GenericParameters |> List.iter (snd >> addType)
                                            method'.Parameters |> List.iter (_.TypeKey >> addType)
                                            addType method'.ResultType
                                            method'.FailureType |> Option.iter addType)

                                for conformance in conformances @ (generics |> List.collect _.PrivateConformances) do
                                    addType conformance.TargetTypeKey
                                    addType conformance.InterfaceKey
                                    conformance.GenericParameters |> List.iter addType
                                    conformance.InterfaceArguments |> List.iter addType

                                    conformance.AssociatedItems
                                    |> List.iter (fun (_, item) ->
                                        match item with
                                        | AssociatedTypeContract key
                                        | AssociatedConstructorContract(_, key) -> addType key
                                        | AssociatedRelationContract _ -> ()
                                        | AssociatedConstContract value ->
                                            Projection.constantDependencies value |> List.iter addType)

                                let typeClosure, typeClosureExceeded =
                                    ImportedTypeCatalog.closeStableKeys typeRoots (fun key ->
                                        [ match Map.tryFind key availableDeclarationsByKey with
                                          | Some declaration ->
                                              selectedDeclarations.TryAdd(key, declaration) |> ignore
                                              yield! declarationReferences declaration
                                          | None -> ()
                                          match Map.tryFind key applicationsByType with
                                          | Some application ->
                                              yield application.TemplateKey
                                              yield! application.ArgumentKeys
                                          | None -> ()
                                          match Map.tryFind key fixedArraysByType with
                                          | Some array ->
                                              yield array.ElementTypeKey
                                              yield! Projection.extentDependencies array.Length
                                          | None -> ()
                                          yield! symbolicOwner key |> Option.toList ])

                                materializationExceeded <- materializationExceeded || typeClosureExceeded
                                typeClosure |> Seq.iter (typeRoots.Add >> ignore)

                                let contracts = selectedDeclarations.Values |> Seq.toList

                                let selectedTypeApplications =
                                    allTypeApplications |> List.filter selectedApplication

                                let selectedFixedArrays =
                                    allFixedArrays |> List.filter (fun array -> typeRoots.Contains array.TypeKey)

                                (if materializationExceeded then
                                     Error(
                                         VerificationFailed
                                             "BKI504 source-free type materialization exceeds the graph budget"
                                     )
                                 else
                                     canonical
                                         (fun (value: TypeApplicationContract) -> value.TypeKey)
                                         selectedTypeApplications)
                                |> Result.bind (canonical (fun value -> value.TemplateKey, value.ArgumentKeys))
                                |> Result.bind (fun typeApplications ->
                                    canonical
                                        (fun (value: FixedArrayContract) -> value.TypeKey)
                                        selectedFixedArrays
                                    |> Result.bind (canonical (fun value -> value.ElementTypeKey, value.Length))
                                    |> Result.bind (fun fixedArrays ->
                                        canonical
                                            (fun (value: ConformanceContract) -> value.ConformanceKey)
                                            (conformances @ (generics |> List.collect _.PrivateConformances))
                                        |> Result.bind (fun conformances ->
                                            let relationHashes =
                                                (relations |> List.map _.Hash)
                                                @ callableRelationHashes contracts
                                                @ callableRelationHashes privateContracts
                                                @ (privateContracts |> List.collect _.Relations)
                                                @ (generics
                                                   |> List.collect (fun capsule ->
                                                       capsule.RelationInputs
                                                       @ (capsule.Definitions |> List.collect _.Relations)))

                                            relationHashes
                                            |> List.distinct
                                            |> List.map (fun hash ->
                                                loadClosureRelation recording ordinal hash dependency)
                                            |> List.fold
                                                (fun state value ->
                                                    state
                                                    |> Result.bind (fun accumulated ->
                                                        value
                                                        |> Result.map (fun relation ->
                                                            relation :: accumulated)))
                                                (Ok [])
                                            |> Result.bind (fun loadedRelations ->
                                                let loadedDescriptors =
                                                    loadedRelations
                                                    |> List.map (fun value -> value.Hash, value.Descriptor)
                                                    |> Map.ofList

                                                // A selected capsule's private declarations obey the same relation/signature
                                                // rules as the bundle's (BKI223, C5 F6): a forged callable fact is refused here too.
                                                if
                                                    Projection.relationSignatureMismatch
                                                        (fun hash -> Map.tryFind hash loadedDescriptors)
                                                        allTypeApplications
                                                        privateContracts
                                                then
                                                    Error(
                                                        VerificationFailed
                                                            "BKI223 imported relation/signature mismatch"
                                                    )
                                                else
                                                    Ok
                                                        { Contracts = contracts
                                                          TypeApplications = typeApplications
                                                          FixedArrays = fixedArrays
                                                          Conformances = conformances
                                                          Relations = loadedRelations |> List.distinctBy _.Hash
                                                          Generics = generics
                                                          GenericAuthorities = List.rev genericAuthorities
                                                          PublicContract =
                                                            Projection.publicContract dependency.Bundle })))))))))

    // Dispatch inside a selected capsule resolves through the capsule's closure, not the
    // consumer's imports (decision CP1). Each round selects every dependency's closure for
    // the identities the previous round reached; the reach only grows, so the rounds stop at
    // the first one that reaches nothing new. Results keep the dependencies' order.
    let private compileSourceFreeClosureCore
        indexes
        queries
        recording
        demand
        (dependencies: (StableKey list * SourceFreeDependency) list)
        =
        let bundleIndexes =
            dependencies |> List.map (snd >> selectionIndex indexes queries) |> List.toArray

        // Every round of the closure reads the public keys of the capsules it selects.
        let capsuleKeys = Dictionary<ContentHash, Set<StableKey>>()

        let compileRound reached =
            dependencies
            |> List.mapi (fun ordinal (required, dependency) ->
                selectSourceFree
                    capsuleKeys
                    bundleIndexes[ordinal]
                    recording
                    ordinal
                    demand
                    reached
                    required
                    dependency)
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated ->
                        value |> Result.map (fun compilation -> compilation :: accumulated)))
                (Ok [])
            |> Result.map List.rev

        let rec closeReach reached =
            compileRound reached
            |> Result.bind (fun compilations ->
                let next =
                    compilations
                    |> List.fold (fun keys compilation -> Set.union keys (compilationReach compilation)) reached

                if next.Count = reached.Count then
                    Ok compilations
                else
                    closeReach next)

        // A reached generic of another package names no capsule here; its owner's bundle must
        // be loaded to supply it (decisions CP2 and CP4).
        let requireOwners (compilations: SourceFreeCompilation list) =
            let packages = dependencies |> List.map (snd >> _.Bundle >> Projection.package)

            let templates =
                compilations
                |> List.collect (fun compilation ->
                    compilation.TypeApplications
                    @ (compilation.Generics |> List.collect _.PrivateTypeApplications))
                |> List.map (fun application -> application.TypeKey, application.TemplateKey)
                |> Map.ofList

            let owned key =
                packages
                |> List.exists (fun package ->
                    Projection.declarationOwnedByPackage (fun key -> Map.tryFind key templates) package key)

            compilations
            |> List.collect (fun compilation ->
                compilation.Contracts
                @ (compilation.Generics |> List.collect _.PrivateDeclarations))
            |> List.tryFind (fun declaration ->
                match declaration.Shape with
                | FunctionDeclaration function' ->
                    not function'.GenericParameters.IsEmpty
                    && declaration.GenericCapsule.IsNone
                    && declaration.CodeSymbol.IsNone
                    && not (owned declaration.DeclarationKey)
                | _ -> false)
            |> function
                | Some declaration ->
                    Error(
                        MissingSection
                            $"BKI244 the bundle of the package that owns generic '{StableKey.value declaration.DeclarationKey}' is not among the dependencies"
                    )
                | None -> Ok compilations

        closeReach Set.empty |> Result.bind requireOwners

    let compileSourceFreeClosure demand dependencies =
        compileSourceFreeClosureCore computedSelectionIndexes None None demand dependencies

    let private wireInput demand dependencies =
        { Demand = demand
          Dependencies =
            dependencies
            |> List.map (fun (required, dependency) ->
                { Admission = Projection.admission dependency.Bundle
                  Cohort = dependency.Cohort
                  Required = required
                  Membership = ImportedTypeCatalog.stableMembership dependency.Catalog
                  Authenticated = dependency.AuthenticatedTypeKeys }) }

    let private sameWireInput left right =
        let rec sameDependencies left right =
            match left, right with
            | [], [] -> true
            | left :: lefts, right :: rights ->
                obj.ReferenceEquals(left.Admission, right.Admission)
                && left.Cohort = right.Cohort
                && left.Required = right.Required
                && left.Membership = right.Membership
                && left.Authenticated = right.Authenticated
                && sameDependencies lefts rights
            | _ -> false

        left.Demand = right.Demand
        && sameDependencies left.Dependencies right.Dependencies

    let private wireImagesFit memo input =
        let seen = HashSet<AdmittedBundle>(HashIdentity.Reference)
        let mutable total = 0L

        input.Dependencies
        |> List.forall (fun dependency ->
            if seen.Add dependency.Admission then
                let bytes = Projection.admittedImageLength dependency.Admission

                if bytes > memo.MaximumImageBytes - total then
                    false
                else
                    total <- total + bytes
                    true
            else
                true)

    // Count retained top-level wire rows, capsule tables, definition rows and HIR
    // nodes. This is a row/node cap, not an estimate of decoded heap bytes.
    let private wireOutputFits maximum (compilation: SourceFreeCompilation) =
        let mutable rows = 0L
        let charge count = rows <- rows + int64 count
        charge compilation.Contracts.Length
        charge compilation.TypeApplications.Length
        charge compilation.FixedArrays.Length
        charge compilation.Conformances.Length
        charge compilation.Relations.Length
        charge compilation.Generics.Length
        let pending = Stack<GenericHirNode list>()

        for capsule in compilation.Generics do
            if rows <= int64 maximum then
                charge capsule.PrivateClosure.Length
                charge capsule.RelationInputs.Length
                charge capsule.Definitions.Length
                charge capsule.Applications.Length
                charge capsule.PrivateDeclarations.Length
                charge capsule.PrivateTypeApplications.Length
                charge capsule.PrivateFixedArrays.Length
                charge capsule.PrivateConformances.Length

                for definition in capsule.Definitions do
                    if rows <= int64 maximum then
                        pending.Push definition.Body

                        while rows <= int64 maximum && pending.Count > 0 do
                            match pending.Pop() with
                            | [] -> ()
                            | node :: remaining ->
                                charge 1

                                if rows <= int64 maximum then
                                    if not remaining.IsEmpty then
                                        pending.Push remaining

                                    if not node.Children.IsEmpty then
                                        pending.Push node.Children

        rows <= int64 maximum && pending.Count = 0

    let private replayWire (receipt: WireReceipt) dependencies =
        let current = dependencies |> List.map snd |> List.toArray
        let authorities = Dictionary<int, VerifiedGenericCapsule>()
        let mutable result = Ok()

        // Every original load, including duplicate loads and earlier closure rounds,
        // observes a current handle in its original order. No prior Loaded set returns.
        for index in 0 .. receipt.Loads.Length - 1 do
            let loaded =
                match receipt.Loads[index] with
                | RelationLoad(ordinal, hash) ->
                    Projection.loadRelation hash current[ordinal].Bundle |> Result.map ignore
                | GenericLoad(ordinal, hash, cohort) ->
                    Projection.loadGeneric hash cohort current[ordinal].Bundle
                    |> Result.map (fun authority -> authorities.Add(index, authority))

            match result, loaded with
            | Ok(), Error problem -> result <- Error problem
            | _ -> ()

        result
        |> Result.map (fun () ->
            { receipt.Compilation with
                GenericAuthorities = receipt.AuthorityLoads |> List.map (fun index -> authorities[index]) })

    /// Reuses only a completed stable closure/merge. Overlay admission, request work,
    /// current authority, names and semantic rehydration remain with their callers.
    let prepareWireCompilation memo indexes (queries: QueryExecutor) demand dependencies =
        let input = memo |> Option.map (fun _ -> wireInput demand dependencies)

        let receipt =
            match memo, input with
            | Some memo, Some input ->
                lock memo.Lock (fun () -> memo.Successful)
                |> Option.filter (fun receipt -> sameWireInput receipt.Input input)
            | _ -> None

        match receipt with
        | Some receipt ->
            queries.Measure("import-wire-hit", fun () -> ())

            queries.Measure("import-wire-closure", fun () -> replayWire receipt dependencies)
            |> Result.bind (fun compilation -> queries.Measure("import-wire-merge", fun () -> Ok compilation))
        | None ->
            let recording =
                memo
                |> Option.map (fun memo ->
                    { MaximumEntries = memo.MaximumRecipeEntries
                      Loads = ResizeArray()
                      Authorities = Dictionary(HashIdentity.Reference)
                      Exceeded = false })

            queries.Measure(
                "import-wire-closure",
                fun () -> compileSourceFreeClosureCore indexes (Some queries) recording demand dependencies
            )
            |> Result.map List.rev
            |> Result.bind (fun compilations ->
                queries.Measure("import-wire-merge", fun () -> combineSourceFreeCompilations compilations))
            |> Result.map (fun compilation ->
                match memo, input, recording with
                | Some memo, Some input, Some recording when
                    not recording.Exceeded
                    && wireImagesFit memo input
                    && wireOutputFits memo.MaximumOutputRows compilation
                    ->
                    let receipt =
                        { Input = input
                          Compilation =
                            { compilation with
                                GenericAuthorities = [] }
                          Loads = recording.Loads.ToArray()
                          AuthorityLoads =
                            compilation.GenericAuthorities
                            |> List.map (fun authority -> recording.Authorities[authority]) }

                    lock memo.Lock (fun () -> memo.Successful <- Some receipt)
                | _ -> ()

                compilation)

    let compileSourceFree requiredDeclarations dependency =
        compileSourceFreeClosure
            { Names = Set.empty
              BuiltinStatic = Set.empty }
            [ requiredDeclarations, dependency ]
        |> Result.map List.head

    let dependencyHover declaration dependency =
        let synthesize contract =
            Projection.synthesizeDeclaration
                (Projection.fixedArrays dependency.Bundle)
                (Projection.declarations dependency.Bundle)
                contract

        Projection.findDeclaration declaration dependency.Bundle
        |> Option.bind (fun contract ->
            contract.Relations
            |> List.map (fun hash -> Projection.loadRelation hash dependency.Bundle)
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun accumulated -> value |> Result.map (fun relation -> relation :: accumulated)))
                (Ok [])
            |> Result.toOption
            |> Option.map (fun relations ->
                let relation =
                    match relations with
                    | [] -> "independent"
                    | relations ->
                        relations
                        |> List.rev
                        |> List.map (_.Descriptor >> Projection.describeRelation)
                        |> String.concat "; "

                $"{synthesize contract}; relation={relation}"))

    let dependencyDefinition declaration toolingHash dependency =
        let synthesize contract =
            Projection.synthesizeDeclaration
                (Projection.fixedArrays dependency.Bundle)
                (Projection.declarations dependency.Bundle)
                contract

        Projection.findDeclaration declaration dependency.Bundle
        |> Option.map (fun contract ->
            match toolingHash with
            | None -> Ok(synthesize contract)
            | Some hash ->
                Projection.loadTooling hash dependency.Bundle
                |> Result.map (fun tooling ->
                    tooling.Declarations
                    |> List.tryFind (fst >> (=) declaration)
                    |> Option.map snd
                    |> Option.defaultValue (synthesize contract)))
        |> Option.defaultValue (Error(MissingSection $"declaration/{StableKey.value declaration}"))

    let dependencyLoadedSections dependency =
        Projection.loadedSections dependency.Bundle
