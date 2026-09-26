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
            let bodyRelations =
                (hir.Bodies |> List.map (fun (body: HirBody) -> body.FunctionId, body.Relations))
                @ (hir.FunctionTemplates
                   |> List.map (fun (template: HirFunctionTemplate) ->
                       template.Body.FunctionId, template.Body.Relations))
                |> Map.ofList

            let interfaces =
                hir.Interfaces |> List.map (fun value -> value.InterfaceId, value) |> Map.ofList

            let conformances =
                hir.Conformances
                |> List.map (fun value -> value.ConformanceId, value)
                |> Map.ofList

            let normalizeFunction (function': BoundFunction) =
                { function' with
                    Relations = bodyRelations[function'.FunctionId] }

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
                                AssociatedRelations = conformances[conformance.ConformanceId].AssociatedRelations }) }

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
            targets
            tooling
            native
        |> Result.map fst

    let projectModule package cohort builtins boundModule verified targets tooling native =
        projectModuleWithClosure [] [] [] [] package cohort builtins boundModule verified targets tooling native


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
    let genericFunctionApplicationKey = ProjectionIdentity.genericFunctionApplicationKey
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
    let publicAbiTypeKeys = ProjectionTypeIndex.publicAbiTypeKeys
    let internal tryResolvedTypeShape = ProjectionTypeIndex.tryResolvedTypeShape
    let internal validBoundaryPlacePaths = ProjectionIndexVerify.validBoundaryPlacePaths

    let genericDefinitionMatchesDeclaration =
        ProjectionConformanceVerify.genericDefinitionMatchesDeclaration

    let verifyConformanceSemantics =
        ProjectionConformanceVerify.verifyConformanceSemantics

    let verifyConformanceSemanticsIndexed =
        ProjectionConformanceVerify.verifyConformanceSemanticsIndexed

    let relationSummary = ProjectionCompanions.relationSummary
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
    let consume = ProjectionBundle.consume
    let admissionInputs = ProjectionBundle.admissionInputs
    let admissionIdentity = ProjectionBundle.admissionIdentity
    let admit = ProjectionBundle.admit
    let declarations = ProjectionBundle.declarations
    let modules = ProjectionBundle.modules
    let opaqueRepresentations = ProjectionBundle.opaqueRepresentations
    let typeApplications = ProjectionBundle.typeApplications
    let fixedArrays = ProjectionBundle.fixedArrays
    let conformances = ProjectionBundle.conformances
    let conformanceIndex = ProjectionBundle.conformanceIndex
    let publicContract = ProjectionBundle.publicContract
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
    let describeRelation = ProjectionPresentation.describeRelation
