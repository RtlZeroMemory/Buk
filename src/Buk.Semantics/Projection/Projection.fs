// What this file is:
// Projection is the public semantic projection facade.
// What it does:
// Authenticates the source/HIR pairing and delegates projection, bundle loading and human presentation.
// Why and how:
// Implementation owners have one route each; imported executable reconstruction requires an authenticated selected definition.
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

[<RequireQualifiedAccess>]
module Projection =

    // The admitted contracts cover exactly the verified bodies and templates (P8), every
    // relation and access contract produced (never Unavailable); a contract the source
    // states is published as stated, and every local conformance has its associated
    // relations. BKI225 otherwise.
    let private admittedContracts (hir: HirProgram) (boundModule: BoundModule) (contracts: ContractTable) =
        let bodies =
            (hir.Bodies
             |> List.map (fun (body: HirBody) -> body.FunctionId, (body.Relations, body.AccessSummary)))
            @ (hir.FunctionTemplates
               |> List.map (fun (template: HirFunctionTemplate) ->
                   template.Body.FunctionId, (template.Body.Relations, template.Body.AccessSummary)))

        // HIR bodies carry only stated facts: a non-empty relation or access summary.
        let stated (relations: RelationDescriptor, access: AccessSummary) (contract: AdmittedContract) =
            ((RelationDescriptor.relations relations).IsEmpty
             || contract.Relations = relations)
            && ((AccessSummary.accesses access).IsEmpty
                || (contract.AccessState = Explicit && contract.AccessSummary = access))

        let statedAssociated declared admitted =
            declared
            |> List.forall (fun (name, value) ->
                match value with
                | ExactRelation _ -> List.contains (name, value) admitted
                | ForwardedRelation -> admitted |> List.exists (fst >> (=) name))

        let hirConformances =
            hir.Conformances
            |> List.map (fun value -> value.ConformanceId, value.AssociatedRelations)
            |> Map.ofList

        let covered = Set.ofList (List.map fst bodies)
        let tabled = Set.ofSeq contracts.Functions.Keys

        let functionName functionId =
            $"function#{FunctionId.value functionId}"

        if covered <> tabled then
            Error(
                "the table does not cover exactly the verified bodies: missing "
                + (Set.difference covered tabled |> Seq.map functionName |> String.concat ",")
                + " extra "
                + (Set.difference tabled covered |> Seq.map functionName |> String.concat ",")
            )
        else
            match
                contracts.Functions
                |> Map.tryFindKey (fun _ contract ->
                    contract.RelationState = Unavailable || contract.AccessState = Unavailable),
                bodies
                |> List.tryFind (fun (functionId, declared) -> not (stated declared contracts.Functions[functionId])),
                boundModule.Conformances
                |> List.tryFind (fun conformance ->
                    match
                        Map.tryFind conformance.ConformanceId contracts.Conformances,
                        Map.tryFind conformance.ConformanceId hirConformances
                    with
                    | Some admitted, Some declared -> not (statedAssociated declared admitted)
                    | _ -> true)
            with
            | Some functionId, _, _ -> Error $"{functionName functionId} has no produced contract"
            | None, Some(functionId, _), _ ->
                Error $"{functionName functionId} publishes other than its stated contract"
            | None, None, Some conformance ->
                Error
                    $"conformance#{ConformanceId.value conformance.ConformanceId} has no admitted associated relations"
            | None, None, None -> Ok()

    let projectModuleWithClosureAndSymbols
        externalDeclarations
        externalGenerics
        externalRelations
        externalTypeApplications
        package
        cohort
        builtins
        (boundModule: BoundModule)
        (verified: VerifiedHir)
        (contracts: ContractTable)
        targets
        tooling
        native
        =
        let hir: HirProgram = Hir.value verified
        let panicFunctions, trapFunctions = Hir.exitFacts verified

        let reproduced = Some(Hir.lower { Module = boundModule; Main = None })

        let localTemplates =
            boundModule.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList

        let localHirTemplates =
            hir.FunctionTemplates
            |> List.filter (fun template -> localTemplates.Contains template.Body.FunctionId)

        let sameBody (left: HirBody) (right: HirBody) =
            { left with
                Relations = right.Relations } = right

        match reproduced with
        | None -> Error(VerificationFailed "BKI222 projection requires a verified semantic body")
        | Some reproduced when
            reproduced.Bodies.Length <> hir.Bodies.Length
            || not (List.forall2 sameBody reproduced.Bodies hir.Bodies)
            || reproduced.FunctionTemplates.Length <> localHirTemplates.Length
            || not (
                List.forall2
                    (fun (left: HirFunctionTemplate) (right: HirFunctionTemplate) ->
                        left.Parameters = right.Parameters
                        && left.Constraints = right.Constraints
                        && sameBody left.Body right.Body)
                    reproduced.FunctionTemplates
                    localHirTemplates
            )
            ->
            Error(VerificationFailed "BKI221 projection input does not match verified HIR")
        | Some _ ->
            match admittedContracts hir boundModule contracts with
            | Error problem ->
                Error(
                    VerificationFailed $"BKI225 projection contracts do not match the admitted MIR contracts: {problem}"
                )
            | Ok() ->
                let interfaces =
                    hir.Interfaces |> List.map (fun value -> value.InterfaceId, value) |> Map.ofList

                let normalizeFunction (function': BoundFunction) =
                    let contract = contracts.Functions[function'.FunctionId]

                    { function' with
                        Relations = contract.Relations
                        AccessSummary = contract.AccessSummary }

                let normalized =
                    { boundModule with
                        Functions = boundModule.Functions |> List.map normalizeFunction
                        FunctionTemplates =
                            boundModule.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Function = normalizeFunction template.Function })
                        Interfaces =
                            boundModule.Interfaces
                            |> List.map (fun interface' ->
                                let verifiedInterface = interfaces[interface'.InterfaceId]

                                let methods =
                                    verifiedInterface.Methods
                                    |> List.map (fun method' -> method'.FunctionId, method')
                                    |> Map.ofList

                                { interface' with
                                    AssociatedRelations = verifiedInterface.AssociatedRelations
                                    Methods =
                                        interface'.Methods
                                        |> List.map (fun method' ->
                                            let verifiedMethod = methods[method'.FunctionId]

                                            { method' with
                                                Relations = verifiedMethod.Relations
                                                RelationApplications = verifiedMethod.RelationApplications }) })
                        Conformances =
                            boundModule.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    AssociatedRelations = contracts.Conformances[conformance.ConformanceId] }) }

                ProjectionClosure.projectBoundModule
                    package
                    cohort
                    builtins
                    externalDeclarations
                    externalGenerics
                    externalRelations
                    externalTypeApplications
                    panicFunctions
                    trapFunctions
                    hir
                    normalized
                    targets
                    tooling
                    native

    let projectModuleWithClosure
        externalDeclarations
        externalGenerics
        externalRelations
        externalTypeApplications
        package
        cohort
        builtins
        boundModule
        verified
        contracts
        targets
        tooling
        native
        =
        projectModuleWithClosureAndSymbols
            externalDeclarations
            externalGenerics
            externalRelations
            externalTypeApplications
            package
            cohort
            builtins
            boundModule
            verified
            contracts
            targets
            tooling
            native
        |> Result.map fst

    let projectModule package cohort builtins boundModule verified contracts targets tooling native =
        projectModuleWithClosure
            []
            []
            []
            []
            package
            cohort
            builtins
            boundModule
            verified
            contracts
            targets
            tooling
            native


    // Dependency lists are for the admitted bundle/capsule graph. Raw tools use
    // the Result-returning traversal and preserve its BKI budget diagnostic.
    let scalarConstantDependencies = ProjectionIdentity.scalarConstantDependencies
    let tryScalarConstantDependencies = ProjectionIdentity.tryScalarConstantDependencies
    let constantDependencies = ProjectionIdentity.constantDependencies
    let extentDependencies = ProjectionIdentity.extentDependencies

    let scalarConstantKey = ProjectionIdentity.scalarConstantKey

    let fixedArrayKey = ProjectionIdentity.fixedArrayKey
    let typeApplicationKey = ProjectionIdentity.typeApplicationKey
    let typeConstructorKey = ProjectionIdentity.typeConstructorKey
    let tryParseFixedArrayLength = ProjectionIdentity.tryParseFixedArrayLength
    let codeSymbol = ProjectionIdentity.codeSymbol
    let ownedByPackage = ProjectionIdentity.ownedByPackage
    let declarationOwnedByPackage = ProjectionIdentity.declarationOwnedByPackage

    // The inherited-default application rows of these conformances, reconstructed from the
    // interfaces among `declarations` (decision CP2).
    let inheritedDefaultApplications (declarations: DeclarationContract list) (conformances: ConformanceContract list) =
        let interfaces =
            declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration shape -> Some(declaration.DeclarationKey, shape)
                | _ -> None)
            |> Map.ofList

        conformances
        |> List.collect (ProjectionIdentity.inheritedDefaultApplications interfaces)
        |> List.distinctBy _.ApplicationKey

    let realizedFixedArrayKeys = ProjectionTypeIndex.realizedFixedArrayKeys
    let tryPublicAbiTypeKeys = ProjectionTypeIndex.tryPublicAbiTypeKeys
    let trySymbolicTypeKeys = ProjectionTypeIndex.trySymbolicTypeKeys
    let publicAbiTypeKeys = ProjectionTypeIndex.publicAbiTypeKeys
    let internal tryResolvedTypeShape = ProjectionTypeIndex.tryResolvedTypeShape
    let internal validBoundaryPlacePaths = ProjectionIndexVerify.validBoundaryPlacePaths

    let genericDefinitionMatchesDeclaration =
        ProjectionConformanceVerify.genericDefinitionMatchesDeclaration

    let verifyConformanceSemantics =
        ProjectionConformanceVerify.verifyConformanceSemantics

    let conformanceVerificationContext =
        ProjectionConformanceVerify.conformanceVerificationContext

    let verifyConformanceInContext =
        ProjectionConformanceVerify.verifyConformanceInContext

    let relationSummary = ProjectionCompanions.relationSummary

    /// Whether an imported function or interface method publishes relations its signature's
    /// authority does not admit (RelationDescriptor.validateSignature): a source that cannot
    /// lend with the stated authority, a transfer or retention from the wrong mode, or a
    /// prior payload (FN2) of anything but one whole Change or Look write token. `descriptors` reads
    /// a relation companion; a directly held write token (MutView, MutableSpan) lends
    /// exclusive referent authority by Look. A callable type's facts are checked against its
    /// invocation mode the same way (C5, CENV1). The importer refuses such a bundle (BKI223).
    let relationSignatureMismatch
        (descriptors: ContentHash -> RelationDescriptor option)
        (typeApplications: TypeApplicationContract list)
        (contracts: DeclarationContract list)
        =
        let writeToken key =
            typeApplications
            |> List.tryFind (fun application -> application.TypeKey = key)
            |> Option.bind (fun application ->
                BuiltinTypeIdentity.tryParseStableKey (StableKey.value application.TemplateKey))
            |> Option.exists (function
                | BuiltinTypeIdentity.MutView
                | BuiltinTypeIdentity.MutableSpan -> true
                | _ -> false)

        // Decision FR1: a failure fact names a typed failure payload, so a boundary without a
        // failure type states none.
        let mismatch
            hasReceiver
            (parameters: ParameterContract list)
            (failure: StableKey option)
            (hashes: ContentHash list)
            =
            let atoms =
                hashes
                |> List.collect (fun hash ->
                    descriptors hash
                    |> Option.map RelationDescriptor.relations
                    |> Option.defaultValue [])

            match RelationDescriptor.create atoms with
            | Error _ -> true
            | Ok descriptor when
                failure.IsNone
                && RelationDescriptor.relations descriptor
                   |> List.exists (function
                       | FailureRelation _ -> true
                       | _ -> false)
                ->
                true
            | Ok descriptor ->
                RelationDescriptor.validateSignature
                    hasReceiver
                    (parameters |> List.map _.Mode)
                    (parameters |> List.map (_.TypeKey >> writeToken))
                    descriptor
                |> List.isEmpty
                |> not

        contracts
        |> List.exists (fun contract ->
            match contract.Shape with
            | FunctionDeclaration callable ->
                mismatch callable.HasReceiver callable.Parameters callable.FailureType contract.Relations
            | InterfaceDeclaration interface' ->
                interface'.Methods
                |> List.exists (fun method' ->
                    mismatch method'.HasReceiver method'.Parameters method'.FailureType method'.Relations)
            // C5 (b), CENV1: a callable type's facts obey its invocation mode (a retention into
            // the environment only on `func change`, BA8), as the binder's do.
            | TypeDeclaration { Kind = CallableTypeContract shape } ->
                let atoms =
                    shape.Relations
                    |> List.collect (fun hash ->
                        descriptors hash
                        |> Option.map RelationDescriptor.relations
                        |> Option.defaultValue [])

                match RelationDescriptor.create atoms with
                | Error _ -> true
                | Ok descriptor ->
                    RelationDescriptor.validateSignatureWithEnvironment
                        false
                        (Some shape.Invocation)
                        shape.ParameterModes
                        (shape.ParameterKeys |> List.map writeToken)
                        descriptor
                    |> List.isEmpty
                    |> not
            | _ -> false)

    /// The first function declaration whose published `Disjoint` names a place that is not one of
    /// its own exclusive result paths (row F3s, BP-R170): each place is result-rooted, has a
    /// non-empty path of non-empty field names that exists in the declared result type, and is
    /// the target of an exclusive borrow in the same contract, which is what a consumer's loans
    /// read it against. The importer refuses such a bundle (BKI255).
    let disjointPlaceMismatch
        (descriptors: ContentHash -> RelationDescriptor option)
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (contracts: DeclarationContract list)
        =
        contracts
        |> List.tryPick (fun contract ->
            match contract.Shape with
            | FunctionDeclaration callable ->
                let atoms =
                    contract.Relations
                    |> List.collect (fun hash ->
                        descriptors hash
                        |> Option.map RelationDescriptor.relations
                        |> Option.defaultValue [])

                let exclusiveTargets =
                    atoms
                    |> List.choose (function
                        | ExclusiveBorrow(target, _) -> Some target
                        | _ -> None)
                    |> Set.ofList

                let places =
                    atoms
                    |> List.collect (function
                        | Disjoint(left, right) -> [ left; right ]
                        | _ -> [])

                let validPlace (place: BoundaryPlace) =
                    place.Root = ResultRoot
                    && not place.Path.IsEmpty
                    && place.Path |> List.forall (String.IsNullOrEmpty >> not)
                    && exclusiveTargets.Contains place

                if
                    places |> List.forall validPlace
                    && (places.IsEmpty
                        || ProjectionIndexVerify.validResultPlacePaths
                            declarations
                            typeApplications
                            callable.ResultType
                            places)
                then
                    None
                else
                    Some contract.DeclarationKey
            | _ -> None)

    let rehashGenericCapsule = ProjectionCompanions.rehashGenericCapsule
    let executableGenericCapsule = ProjectionCompanions.executableGenericCapsule

    let targetOverlayWithAsyncContracts =
        ProjectionCompanions.targetOverlayWithAsyncContracts

    let asyncAbiAnchor = ProjectionCompanions.asyncAbiAnchor
    let nativeThreadAbiAnchor = ProjectionCompanions.nativeThreadAbiAnchor
    let targetOverlayWithAsyncAbis = ProjectionCompanions.targetOverlayWithAsyncAbis
    let targetOverlay = ProjectionCompanions.targetOverlay
    let toolingCompanion = ProjectionCompanions.toolingCompanion
    let nativeCompanion = ProjectionCompanions.nativeCompanion
    let inputPublicContract = ProjectionCompanions.inputPublicContract
    let emit = ProjectionBundle.emit
    let readImage = ProjectionBundle.readImage
    let imageLength = ProjectionBundle.imageLength
    let imageOfBytes = ProjectionBundle.imageOfBytes
    let imageBytes = ProjectionBundle.imageBytes
    let reseal = ProjectionBundle.reseal
    let openBundle = ProjectionBundle.openBundle
    let authenticate = ProjectionBundle.authenticate
    let verify = ProjectionBundle.verify
    let admission = ProjectionBundle.admission
    let admittedImageLength = ProjectionBundle.admittedImageLength
    let consume = ProjectionBundle.consume
    let admissionInputs = ProjectionBundle.admissionInputs
    let admissionIdentity = ProjectionBundle.admissionIdentity
    let admit = ProjectionBundle.admit
    let admittedIdentity = ProjectionBundle.admittedIdentity
    let observation = ProjectionBundle.observation
    let replay = ProjectionBundle.replay
    let declarations = ProjectionBundle.declarations
    let modules = ProjectionBundle.modules
    let opaqueRepresentations = ProjectionBundle.opaqueRepresentations
    let typeApplications = ProjectionBundle.typeApplications
    let fixedArrays = ProjectionBundle.fixedArrays
    let conformances = ProjectionBundle.conformances
    let conformanceIndex = ProjectionBundle.conformanceIndex
    let publicContract = ProjectionBundle.publicContract
    let interfaceVector = ProjectionBundle.interfaceVector
    let imageInterfaceVector = ProjectionBundle.imageInterfaceVector
    let package = ProjectionBundle.package
    let loadedSections = ProjectionBundle.loadedSections
    let targetHashes = ProjectionBundle.targetHashes
    let findDeclaration = ProjectionBundle.findDeclaration
    let relationSectionBytes = ProjectionBundle.relationSectionBytes
    let loadRelation = ProjectionBundle.loadRelation
    let loadGeneric = ProjectionBundle.loadGeneric
    let capsuleFacts = ProjectionBundle.capsuleFacts
    let selectDefinition = ProjectionBundle.selectDefinition
    let selectedDefinitionFacts = ProjectionBundle.selectedDefinitionFacts
    let loadTarget = ProjectionBundle.loadTarget
    let loadTooling = ProjectionBundle.loadTooling
    let loadNative = ProjectionBundle.loadNative
    let rehydrateGenericBody = ProjectionRehydration.rehydrateGenericBody
    let semanticDiff = ProjectionApiDiff.semanticDiff
    let semanticPackageDiff = ProjectionApiDiff.semanticPackageDiff
    let synthesizeDeclaration = ProjectionPresentation.synthesizeDeclaration
    let failureSets = ProjectionPresentation.failureSets
    let describeRelation = ProjectionPresentation.describeRelation
