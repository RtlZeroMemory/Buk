// What this file is:
// MirVerification owns raw MIR verification sequencing.
// What it does:
// Checks candidate phase, contracts, ownership and control flow before admission.
// Why and how:
// The coordinator prepares effective generic bodies and shared facts, then runs contract, cleanup and function checks in diagnostic order. It returns raw checked data; admission owns accepted wrappers.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics


module internal MirVerification =
    open MirFacts
    open MirMaterialization
    open MirRelationInference
    open MirBorrow
    open MirValueVerification

    let internal verifyUncheckedWithWork
        (checkWork: unit -> unit)
        (expectedPhase: MirPhase)
        (builtins: BuiltinTypes)
        (concurrencyPrimitives: Map<FunctionId, ConcurrencyPrimitive option>)
        (concurrencySignatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (body: UncheckedMir)
        =
        let unresolvedSnapshotTypes =
            Set.ofList
                [ yield!
                      body.FunctionTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                  yield!
                      body.TypeTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                  yield!
                      body.TypeApplications
                      |> List.filter (fun application -> not application.Concrete)
                      |> List.map _.TypeId ]

        let genericParameterTypes =
            (body.FunctionTemplates
             |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            @ (body.TypeTemplates
               |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
            |> Set.ofList

        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let verifyCleanupFlow =
            MirCleanupVerification.verifyCleanupFlow expectedPhase builtins body typeDefinitions

        let invalidSnapshots = MirContracts.invalidSnapshots expectedPhase body

        if invalidSnapshots then
            Error "MIR015 invalid deferred Copy snapshot"
        elif body.Phase <> expectedPhase then
            Error $"MIR007 phase mismatch: expected {expectedPhase}, found {body.Phase}"
        elif body.ModuleName = "" then
            Error "MIR008 module has no name"
        elif body.Functions.IsEmpty && expectedPhase <> SemanticGeneric then
            Ok body
        else
            let effectiveTypes =
                if expectedPhase = SemanticGeneric then
                    body.Types @ materializeApplicationsWithWork checkWork builtins false body
                else
                    body.Types

            let effectiveTypeDefinitions =
                effectiveTypes
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let mutable relationInferenceProblem = None

            let effectiveFunctions =
                if expectedPhase = SemanticGeneric then
                    let applications = materializeFunctionsWithWork checkWork builtins false body

                    let applications =
                        match
                            inferMaterializedRelationsWithWork
                                checkWork
                                builtins
                                (effectiveTypes |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
                                body
                                applications
                        with
                        | Ok inferred -> inferred
                        | Error problem ->
                            relationInferenceProblem <- Some problem
                            []

                    body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ applications
                else
                    body.Functions

            let exactCleanupOwners =
                MirCleanupVerification.exactCleanupOwners body effectiveFunctions

            let retirementFacts: MirRetirementFacts =
                { Builtins = builtins
                  Definitions = effectiveTypeDefinitions
                  FixedArrays = body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList
                  ExactCleanupOwners = exactCleanupOwners }

            let invalidTransferPlacement =
                MirCleanupVerification.invalidTransferPlacement
                    expectedPhase
                    builtins
                    body
                    effectiveTypes
                    effectiveTypeDefinitions
                    effectiveFunctions
                    exactCleanupOwners
                    retirementFacts

            let invalidGenericMetadata =
                MirContracts.invalidGenericMetadata
                    checkWork
                    expectedPhase
                    builtins
                    body
                    genericParameterTypes
                    typeDefinitions

            let typeApplications =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let typeTemplates =
                body.TypeTemplates
                |> List.map (fun template -> template.Definition.TypeId, template)
                |> Map.ofList

            let typeApplicationsByKey =
                body.TypeApplications
                |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
                |> Map.ofList

            let fixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let crossingState =
                MirFacts.createCrossingFacts builtins effectiveTypeDefinitions fixedArrays

            let fixedArraysByKey =
                body.FixedArrays
                |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
                |> Map.ofList

            let constructors =
                body.TypeConstructors
                |> List.map (fun constructor -> constructor.TypeId, constructor)
                |> Map.ofList

            let callables =
                body.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirCallable contract -> Some(definition.TypeId, contract)
                    | _ -> None)
                |> Map.ofList

            let callablesByKey =
                callables
                |> Map.toList
                |> List.map (fun (typeId, contract) -> contract, typeId)
                |> Map.ofList

            let tuples =
                body.Types
                |> List.choose (fun definition ->
                    match definition.Kind with
                    | MirTuple elements -> Some(definition.TypeId, elements)
                    | _ -> None)
                |> Map.ofList

            let tuplesByKey =
                tuples
                |> Map.toList
                |> List.map (fun (typeId, elements) -> elements, typeId)
                |> Map.ofList

            let substitutionCatalog =
                createSubstitutionCatalog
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

            let validTypes = MirFacts.validTypeInventory builtins body effectiveTypes

            let typeDefinitions =
                effectiveTypes
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let boundaryApplicationTemplates =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                |> Map.ofList

            let boundaryConstructorTemplates =
                body.TypeConstructors
                |> List.map (fun constructor -> constructor.TypeId, constructor.TemplateTypeId)
                |> Map.ofList

            let boundaryTemplates =
                body.TypeTemplates
                |> List.map (fun template -> template.Definition.TypeId, template.Definition)
                |> Map.ofList

            let boundaryTypes: MirBoundaryTypeFacts =
                { Definitions = typeDefinitions
                  ApplicationTemplates = boundaryApplicationTemplates
                  ConstructorTemplates = boundaryConstructorTemplates
                  Templates = boundaryTemplates
                  FixedArrays = fixedArrays }

            let allocatorConstrainedTypes =
                body.FunctionTemplates
                |> List.collect _.Constraints
                |> List.choose (fun constraint' ->
                    if
                        constraint'.InterfaceId = BuiltinProtocolIdentity.allocatorInterfaceId
                        && constraint'.Arguments.IsEmpty
                    then
                        Some constraint'.Subject
                    else
                        None)
                |> Set.ofList

            let invalidAccessMetadata =
                MirContracts.invalidAccessMetadata body effectiveFunctions boundaryTypes

            let opaqueTypes =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.ImplementerTypeId)
                |> Map.ofList

            let opaqueInterfaces =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.InterfaceId)
                |> Map.ofList

            let fields =
                effectiveTypes
                |> List.collect (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
                |> Map.ofList

            let cases =
                effectiveTypes
                |> List.collect (fun definition ->
                    definition.Cases
                    |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
                |> Map.ofList

            let functionTemplatesById =
                body.FunctionTemplates
                |> List.map (fun template -> template.Function.FunctionId, template)
                |> Map.ofList

            let applicationSignatures =
                MirMaterialization.applicationSignatures checkWork substitutionCatalog body functionTemplatesById

            let signatures =
                (effectiveFunctions
                 |> List.map (fun function' ->
                     function'.FunctionId,
                     (function'.Parameters |> List.map _.Mode,
                      function'.Parameters |> List.map _.Type,
                      function'.ResultType,
                      function'.FailureType)))
                @ (body.ImportedFunctions
                   |> List.map (fun imported ->
                       imported.FunctionId,
                       (imported.ParameterModes, imported.ParameterTypes, imported.ResultType, imported.FailureType)))
                @ applicationSignatures
                |> Map.ofList

            let functionsById =
                effectiveFunctions
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            let compilerPrimitives =
                functionsById |> Map.map (fun _ function' -> function'.CompilerPrimitive)

            let closureCaptures = closureCaptureParameters checkWork body effectiveFunctions

            let importedFunctionsById =
                body.ImportedFunctions
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList

            let functionEffectApplicationsById =
                body.FunctionApplications
                |> List.map (fun application -> application.FunctionId, application)
                |> Map.ofList

            let invalidSourceMetadata =
                MirContracts.invalidSourceMetadata
                    expectedPhase
                    body
                    typeDefinitions
                    functionsById
                    importedFunctionsById

            let typeFacts =
                { Builtins = builtins
                  Body = body
                  ExpectedPhase = expectedPhase
                  Definitions = typeDefinitions
                  FixedArrays = fixedArrays
                  Constructors = constructors
                  TypeApplications = typeApplications
                  Functions = functionsById
                  Imports = importedFunctionsById
                  FunctionApplications = functionEffectApplicationsById
                  ValidTypes = validTypes
                  Fields = fields
                  EffectiveFunctions = effectiveFunctions
                  Signatures = signatures }

            let callFacts = MirCallContracts.analyze typeFacts
            let bodyIds = effectiveFunctions |> List.map _.BodyId |> Set.ofList

            let invalidCleanupRoles = MirContracts.invalidCleanupRoles typeFacts boundaryTypes

            let localIds =
                effectiveFunctions
                |> List.collect (fun function' ->
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect (fun block ->
                           block.Instructions
                           |> List.choose (function
                               | MirDeclareLocal(local, _, _) -> Some local
                               | _ -> None))))

            let interfaceIds = body.Interfaces |> List.map _.InterfaceId |> Set.ofList
            let conformanceIds = body.Conformances |> List.map _.ConformanceId |> Set.ofList

            let interfacesById =
                body.Interfaces
                |> List.map (fun value -> value.InterfaceId, value)
                |> Map.ofList

            let interfaceMethods =
                body.Interfaces
                |> List.collect (fun interface' ->
                    interface'.Methods
                    |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
                |> Map.ofList

            let hiddenFacts =
                MirContracts.hiddenMetadata typeFacts boundaryTypes effectiveTypes interfacesById opaqueTypes

            let dispatchFacts: MirDispatchFacts =
                { Types = typeFacts
                  Calls = callFacts
                  Substitution = substitutionCatalog
                  OpaqueTypes = opaqueTypes
                  InterfaceMethods = interfaceMethods }

            let invalidInterfaceMetadata =
                MirContracts.invalidInterfaceMetadata
                    checkWork
                    dispatchFacts
                    boundaryTypes
                    interfacesById
                    interfaceIds
                    conformanceIds
                    functionTemplatesById

            let structuralFacts = MirContracts.structuralMetadata typeFacts effectiveTypes
            let storageReachableTypes = structuralFacts.StorageReachableTypes

            let programChecks: MirProgramMetadataChecks =
                { RelationInferenceProblem = relationInferenceProblem
                  InvalidTransferPlacement = invalidTransferPlacement
                  InvalidGenericMetadata = invalidGenericMetadata
                  InvalidSourceMetadata = invalidSourceMetadata
                  InvalidAccessMetadata = invalidAccessMetadata
                  InvalidInterfaceMetadata = invalidInterfaceMetadata
                  InvalidCleanupRoles = invalidCleanupRoles }

            match
                MirContracts.verifyProgramMetadata
                    typeFacts
                    callFacts
                    structuralFacts
                    hiddenFacts
                    programChecks
                    effectiveTypes
                    cases
                    bodyIds.Count
                    localIds
            with
            | Error problem -> Error problem
            | Ok() ->
                let cleanupFlowResults =
                    effectiveFunctions
                    |> List.map (fun function' ->
                        verifyCleanupFlow function'
                        |> Result.map (fun protectedAtExit -> function'.FunctionId, protectedAtExit))

                let cleanupFlowProblem =
                    cleanupFlowResults
                    |> List.tryPick (function
                        | Error problem -> Some problem
                        | Ok _ -> None)

                let protectedOwnersByFunction =
                    cleanupFlowResults
                    |> List.choose (function
                        | Ok result -> Some result
                        | Error _ -> None)
                    |> Map.ofList

                let executionByFunction =
                    effectiveFunctions
                    |> List.map (fun function' -> function'.FunctionId, function'.Execution)
                    |> Map.ofList

                let functionFacts: MirFunctionVerificationFacts =
                    { Types = typeFacts
                      Calls = callFacts
                      Dispatch = dispatchFacts
                      BoundaryTypes = boundaryTypes
                      Crossing = crossingState
                      Cases = cases
                      CompilerPrimitives = compilerPrimitives
                      ClosureCaptures = closureCaptures
                      ConcurrencyPrimitives = concurrencyPrimitives
                      ConcurrencySignatures = concurrencySignatures
                      OpaqueInterfaces = opaqueInterfaces
                      GenericParameterTypes = genericParameterTypes
                      UnresolvedSnapshotTypes = unresolvedSnapshotTypes
                      StorageReachableTypes = storageReachableTypes
                      ExecutionByFunction = executionByFunction
                      ProtectedOwnersByFunction = protectedOwnersByFunction
                      Retirement = retirementFacts
                      ExactCleanupOwners = exactCleanupOwners
                      AllocatorConstrainedTypes = allocatorConstrainedTypes
                      TypeTemplates = typeTemplates }

                let verifyFunction = MirFlowVerification.verifyFunction checkWork functionFacts

                cleanupFlowProblem
                |> Option.map Error
                |> Option.defaultWith (fun () ->
                    effectiveFunctions
                    |> List.map verifyFunction
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok()))
                |> Result.map (fun () -> body)

    let internal verifyUnchecked phase builtins primitives signatures body =
        verifyUncheckedWithWork ignore phase builtins primitives signatures body
