// What this file is:
// The HirVerification sole admission owner.
// What it does:
// Orders authority, normalization, structural and body checks before constructing opaque VerifiedHir.
// Why and how:
// Earlier workers return raw facts or rejection information. Only this file can construct the wrapper, and executable/library policy and diagnostic precedence remain explicit.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

type VerifiedHir = private VerifiedHir of bool * HirProgram

/// Why HIR admission rejected a program. A source-level rejection names the
/// declaration a driver reports as a located user diagnostic.
type HirRejection =
    /// A conformance member (origin and name) whose relations do not refine its
    /// interface slot's (SEM356).
    | ConformanceRelationMismatch of TextRange * string
    /// A return of a body whose stated result relation does not cover the backing it
    /// returns (SEM358), located at that return.
    | PinnedRelationMismatch of TextRange
    /// A known body coerced to a callable type whose relations it does not refine
    /// (SEM359), located at the coercion.
    | CallableRelationMismatch of TextRange
    /// A compiler invariant failure.
    | HirInvariant of string

[<RequireQualifiedAccess>]
module HirVerification =
    open HirFacts

    let private verifyCore requireExecutableEntry (builtins: BuiltinTypes) (program: HirProgram) =
        let authorityFacts = HirAuthority.checkAuthority (builtins, program)
        let allBodies = authorityFacts.AllBodies
        let primitiveRows = authorityFacts.PrimitiveRows
        let invalidPrimitiveAuthority = authorityFacts.InvalidPrimitiveAuthority

        let invalidAuthenticatedIdentityAuthority =
            authorityFacts.InvalidAuthenticatedIdentityAuthority

        let concurrencyPrimitiveRows = authorityFacts.ConcurrencyPrimitiveRows

        let invalidConcurrencyPrimitiveAuthority =
            authorityFacts.InvalidConcurrencyPrimitiveAuthority

        let invalidRuntimeLinkAuthority = authorityFacts.InvalidRuntimeLinkAuthority
        let cExports = authorityFacts.CExports
        let invalidCExportAuthority = authorityFacts.InvalidCExportAuthority
        let primitiveTemplateIds = authorityFacts.PrimitiveTemplateIds

        let invalidConcurrencyPrimitiveShape =
            authorityFacts.InvalidConcurrencyPrimitiveShape

        let invalidRuntimeLinkShape = authorityFacts.InvalidRuntimeLinkShape
        let invalidCExportContract = authorityFacts.InvalidCExportContract
        let functions = authorityFacts.Functions

        let preliminaryTypes, activeAssociatedSubstitutions =
            HirTypes.prepareTypes (allBodies, builtins, cExports, primitiveTemplateIds, program)

        let templates = preliminaryTypes.Templates
        let applications = preliminaryTypes.Applications
        let applicationsByKey = preliminaryTypes.ApplicationsByKey
        let constructors = preliminaryTypes.Constructors
        let fixedArrays = preliminaryTypes.FixedArrays
        let fixedArraysByKey = preliminaryTypes.FixedArraysByKey
        let associatedSlots = preliminaryTypes.AssociatedSlots
        let validApplicationMetadata = preliminaryTypes.ValidApplicationMetadata
        let callableTypesById = preliminaryTypes.CallableTypesById
        let callableTypesByShape = preliminaryTypes.CallableTypesByShape
        let tupleTypesById = preliminaryTypes.TupleTypesById
        let tupleTypesByShape = preliminaryTypes.TupleTypesByShape
        let declaredTypeDefinitions = preliminaryTypes.DeclaredTypeDefinitions
        let programTypes = preliminaryTypes.ProgramTypes
        let typeDefinitions = preliminaryTypes.TypeDefinitions
        let invalidPrimitiveShape = preliminaryTypes.InvalidPrimitiveShape
        let viewTypes = preliminaryTypes.ViewTypes
        let relationTypes = preliminaryTypes.RelationTypes
        let fieldNames = preliminaryTypes.FieldNames
        let cases = preliminaryTypes.Cases

        let typeParameters = HirFacts.typeParameters program

        // A function application's substituted signature, for its relation contract.
        let substitute =
            HirTypes.substituteWithFacts (
                activeAssociatedSubstitutions,
                applications,
                applicationsByKey,
                associatedSlots,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fixedArrays,
                fixedArraysByKey,
                program,
                tupleTypesById,
                tupleTypesByShape
            )

        let relationsFacts =
            HirRelations.normalizeProgram (
                applications,
                builtins,
                cases,
                constructors,
                fieldNames,
                fixedArrays,
                program,
                relationTypes,
                substitute,
                typeParameters,
                typeDefinitions,
                viewTypes
            )

        let invalidInferredRelations = relationsFacts.InvalidInferredRelations
        let invalidInferredRelationDetails = relationsFacts.InvalidInferredRelationDetails
        let program = relationsFacts.Program

        let normalizedTypes =
            HirTypes.indexNormalized (
                applications,
                builtins,
                constructors,
                fixedArrays,
                program,
                programTypes,
                typeDefinitions
            )

        let allBodies = normalizedTypes.AllBodies
        let userTypes = normalizedTypes.UserTypes
        let typeIdentityCount = normalizedTypes.TypeIdentityCount
        let declaredTypeNames = normalizedTypes.DeclaredTypeNames
        let typeDefinitions = normalizedTypes.TypeDefinitions
        let boundaryApplicationTemplates = normalizedTypes.BoundaryApplicationTemplates
        let allocatorConstrainedTypes = normalizedTypes.AllocatorConstrainedTypes
        let fields = normalizedTypes.Fields
        let cases = normalizedTypes.Cases
        let invalidFixedArrays = normalizedTypes.InvalidFixedArrays
        let interfaceIds = normalizedTypes.InterfaceIds
        let conformanceIds = normalizedTypes.ConformanceIds
        let interfacesById = normalizedTypes.InterfacesById
        let opaqueByType = normalizedTypes.OpaqueByType
        let erasedByType = normalizedTypes.ErasedByType
        let interfaceMethods = normalizedTypes.InterfaceMethods
        let bodySignatures = normalizedTypes.BodySignatures
        let bodyGenericParameters = normalizedTypes.BodyGenericParameters
        let bodiesById = normalizedTypes.BodiesById
        let invalidOpaqueMetadata = normalizedTypes.InvalidOpaqueMetadata
        let invalidErasedMetadata = normalizedTypes.InvalidErasedMetadata
        let invalidErasedTypePositions = normalizedTypes.InvalidErasedTypePositions
        let invalidErasedPackOrigins = normalizedTypes.InvalidErasedPackOrigins
        let invalidOpaquePackOrigins = normalizedTypes.InvalidOpaquePackOrigins
        let invalidHiddenInterfaceMetadata = normalizedTypes.InvalidHiddenInterfaceMetadata
        let invalidOpaqueTypePositions = normalizedTypes.InvalidOpaqueTypePositions
        let applicationTemplates = normalizedTypes.ApplicationTemplates
        let functionApplicationsById = normalizedTypes.FunctionApplicationsById

        let callsFacts =
            HirCallContracts.analyzeCalls (
                activeAssociatedSubstitutions,
                allBodies,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                bodyGenericParameters,
                bodySignatures,
                boundaryApplicationTemplates,
                builtins,
                callableTypesById,
                callableTypesByShape,
                conformanceIds,
                constructors,
                declaredTypeDefinitions,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                interfaceIds,
                interfaceMethods,
                interfacesById,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions,
                userTypes
            )

        let importedFunctionsById = callsFacts.ImportedFunctionsById
        let cleanupBodySafeCache = callsFacts.CleanupBodySafeCache
        let bodyExitSafeCache = callsFacts.BodyExitSafeCache
        let bodyNonBlockingCache = callsFacts.BodyNonBlockingCache
        let effectBodySafeCache = callsFacts.EffectBodySafeCache
        let invalidTakeFailureDispositions = callsFacts.InvalidTakeFailureDispositions
        let bodyRoles = callsFacts.BodyRoles
        let callRelations = callsFacts.CallRelations
        let callAccessSummaries = callsFacts.CallAccessSummaries
        let callSignatures = callsFacts.CallSignatures
        let invalidCallExecutionMetadata = callsFacts.InvalidCallExecutionMetadata
        let callExecutions = callsFacts.CallExecutions
        let callUnsafeObligations = callsFacts.CallUnsafeObligations
        let callRuntimeHostEntries = callsFacts.CallRuntimeHostEntries
        let invalidEffectMetadata = callsFacts.InvalidEffectMetadata
        let invalidInterfaceMetadata = callsFacts.InvalidInterfaceMetadata

        let metadataFacts =
            HirCallContracts.checkApplications (
                activeAssociatedSubstitutions,
                allBodies,
                allocatorConstrainedTypes,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                boundaryApplicationTemplates,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions,
                userTypes
            )

        let validFunctionApplicationMetadata =
            metadataFacts.ValidFunctionApplicationMetadata

        let validImportedFunctions = metadataFacts.ValidImportedFunctions
        let bodyIds = metadataFacts.BodyIds
        let localDefinitions = metadataFacts.LocalDefinitions
        let cleanupDefinitions = metadataFacts.CleanupDefinitions
        let exactCleanupOwners = metadataFacts.ExactCleanupOwners

        let transferFacts =
            HirTypes.checkTransfers (allBodies, builtins, exactCleanupOwners, fields, fixedArrays, typeDefinitions)

        let invalidTransferPlacement = transferFacts.InvalidTransferPlacement

        let expressionFacts = HirExpressionVerification.prepareExpressionFacts ()
        let crossingState = expressionFacts.CrossingState

        let ownershipFacts = HirOwnershipVerification.prepareOwnershipFacts (program)
        let genericParameterTypes = ownershipFacts.GenericParameterTypes

        let gatesFacts =
            HirCallContracts.checkExecution (
                activeAssociatedSubstitutions,
                allBodies,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                boundaryApplicationTemplates,
                builtins,
                callExecutions,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                invalidCallExecutionMetadata,
                program,
                programTypes,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let valueCycles = gatesFacts.ValueCycles
        let boxReachableTypes = gatesFacts.BoxReachableTypes
        let closureEnvironmentOwners = gatesFacts.ClosureEnvironmentOwners
        let invalidScopedCallableEscape = gatesFacts.InvalidScopedCallableEscape
        let invalidExecutionMetadata = gatesFacts.InvalidExecutionMetadata
        let invalidNestedRuntimeHost = gatesFacts.InvalidNestedRuntimeHost
        let invalidAwaitSemantics = gatesFacts.InvalidAwaitSemantics

        let context: HirBodyVerificationContext =
            { ActiveAssociatedSubstitutions = activeAssociatedSubstitutions
              AllocatorConstrainedTypes = allocatorConstrainedTypes
              CopyBoundTypes = normalizedTypes.CopyBoundTypes
              TypeParameters = typeParameters
              ApplicationTemplates = applicationTemplates
              Applications = applications
              ApplicationsByKey = applicationsByKey
              AssociatedSlots = associatedSlots
              BodiesById = bodiesById
              BodyExitSafeCache = bodyExitSafeCache
              BodyNonBlockingCache = bodyNonBlockingCache
              BodyRoles = bodyRoles
              BoundaryApplicationTemplates = boundaryApplicationTemplates
              Builtins = builtins
              CallExecutions = callExecutions
              CallRuntimeHostEntries = callRuntimeHostEntries
              CallRelations = callRelations
              CallAccessSummaries = callAccessSummaries
              CallSignatures = callSignatures
              CallUnsafeObligations = callUnsafeObligations
              CallableTypesById = callableTypesById
              CallableTypesByShape = callableTypesByShape
              Cases = cases
              CleanupBodySafeCache = cleanupBodySafeCache
              ConcurrencyPrimitiveRows = concurrencyPrimitiveRows
              Constructors = constructors
              CrossingState = crossingState
              CallableRelationMismatches = ResizeArray()
              DeclaredTypeDefinitions = declaredTypeDefinitions
              EffectBodySafeCache = effectBodySafeCache
              ErasedByType = erasedByType
              ExactCleanupOwners = exactCleanupOwners
              Fields = fields
              FixedArrays = fixedArrays
              FixedArraysByKey = fixedArraysByKey
              FunctionApplicationsById = functionApplicationsById
              GenericParameterTypes = genericParameterTypes
              ImportedFunctionsById = importedFunctionsById
              InterfaceMethods = interfaceMethods
              OpaqueByType = opaqueByType
              OpaqueAccessRows = authorityFacts.OpaqueAccessRows
              OpaqueOwnerRows = authorityFacts.OpaqueOwnerRows
              OpaqueOwnedTypes = authorityFacts.OpaqueOwnedTypes
              SealedTypes = authorityFacts.SealedTypes
              SealedOwnedTypes = authorityFacts.SealedOwnedTypes
              PrimitiveRows = primitiveRows
              Program = program
              Templates = templates
              TupleTypesById = tupleTypesById
              TupleTypesByShape = tupleTypesByShape
              TypeDefinitions = typeDefinitions
              UserTypes = userTypes
              ViewTypes = viewTypes }

        let bodyEffectFacts =
            HirCallContracts.bodyEffectFactsWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let bodyNonBlocking =
            HirCallContracts.bodyNonBlockingWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                bodyNonBlockingCache,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let containsBox = HirTypes.containsBoxWithFacts (boxReachableTypes)

        let effectBodySafe =
            HirCallContracts.effectBodySafeWithFacts (
                activeAssociatedSubstitutions,
                applicationTemplates,
                applications,
                applicationsByKey,
                associatedSlots,
                bodiesById,
                builtins,
                callableTypesById,
                callableTypesByShape,
                constructors,
                declaredTypeDefinitions,
                effectBodySafeCache,
                fields,
                fixedArrays,
                fixedArraysByKey,
                functionApplicationsById,
                importedFunctionsById,
                interfaceMethods,
                program,
                tupleTypesById,
                tupleTypesByShape,
                typeDefinitions
            )

        let invalidTypeDefinition =
            HirTypes.invalidTypeDefinitionWithFacts (
                boxReachableTypes,
                builtins,
                closureEnvironmentOwners,
                fixedArrays,
                userTypes
            )

        let isMustDrop = HirTypes.isMustDropWithFacts (fixedArrays, typeDefinitions)
        let validBlocking = HirCallContracts.validBlocking

        let validBoundaryDescriptor =
            HirTypes.validBoundaryDescriptorWithFacts (boundaryApplicationTemplates, typeDefinitions)

        let signatureProblems (body: HirBody) =
            RelationDescriptor.validateSignature
                body.HasReceiver
                (body.Parameters |> List.map _.Mode)
                (HirTypeDefinition.writeTokens typeDefinitions (body.Parameters |> List.map _.Type))
                body.Relations

        let invalidBoundary (body: HirBody) =
            not (signatureProblems body).IsEmpty
            || not (
                validBoundaryDescriptor
                    body.HasReceiver
                    (body.Parameters |> List.map _.Type)
                    body.ResultType
                    body.Relations
            )

        let validType = HirTypes.validTypeWithFacts (builtins, userTypes)

        let invariant message = Error(HirInvariant message)

        if program.ModuleName = "" || (requireExecutableEntry && allBodies.IsEmpty) then
            invariant "HIR005 program is empty"
        elif invalidPrimitiveAuthority || invalidAuthenticatedIdentityAuthority then
            invariant "HIR055 compiler primitive authority mismatch"
        elif invalidPrimitiveShape then
            invariant "HIR055 compiler primitive structural contract mismatch"
        elif invalidConcurrencyPrimitiveAuthority || invalidConcurrencyPrimitiveShape then
            invariant "HIR080 concurrency primitive authority mismatch"
        elif invalidRuntimeLinkAuthority || invalidRuntimeLinkShape then
            invariant "HIR081 runtime link authority mismatch"
        elif invalidCExportAuthority || invalidCExportContract then
            invariant "HIR061 invalid C export authority or execution contract"
        elif invalidExecutionMetadata then
            invariant "HIR054 invalid execution metadata"
        elif invalidNestedRuntimeHost then
            invariant "HIR083 nested RuntimeHost entry from a suspending activation"
        elif invalidAwaitSemantics then
            invariant "HIR082 invalid await execution contract"
        elif not validApplicationMetadata then
            invariant $"HIR023 invalid generic type application metadata: {preliminaryTypes.ApplicationMetadataFailure}"
        elif not validFunctionApplicationMetadata then
            invariant "HIR025 invalid generic function application metadata"
        elif not validImportedFunctions then
            invariant "HIR052 invalid imported function contract"
        elif invalidTransferPlacement then
            invariant "HIR048 invalid storage transfer placement"
        elif invalidTakeFailureDispositions then
            invariant "HIR049 invalid fallible Take disposition"
        elif invalidScopedCallableEscape then
            invariant "HIR084 scoped callable escapes through a result or durable field"
        elif declaredTypeNames |> List.exists (fst >> Option.isNone) then
            invariant "HIR011 a named type has no declaring module"
        elif (declaredTypeNames |> Set.ofList |> Set.count) <> declaredTypeNames.Length then
            invariant "HIR011 duplicate type name in one module"
        elif invalidFixedArrays then
            invariant "HIR012 invalid fixed-array type"
        elif
            userTypes.Count <> typeIdentityCount
            || (Set.intersect
                    userTypes
                    (BuiltinTypeIdentity.all
                     |> List.map (fst >> BuiltinTypes.id builtins)
                     |> Set.ofList)
                |> Set.isEmpty
                |> not)
        then
            invariant "HIR011 duplicate type identity"
        elif
            bodyIds.Count <> allBodies.Length + program.FunctionApplications.Length
            || (localDefinitions |> Set.ofList |> Set.count) <> localDefinitions.Length
            || (cleanupDefinitions |> Set.ofList |> Set.count) <> cleanupDefinitions.Length
        then
            invariant "HIR020 duplicate semantic identity"
        elif
            fields.Count
            <> (programTypes
                |> List.sumBy (fun definition ->
                    definition.Fields.Length
                    + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
            || cases.Count
               <> (programTypes |> List.sumBy (fun definition -> definition.Cases.Length))
        then
            invariant
                $"HIR012 invalid type definition identity count (fields {fields.Count}, expected {programTypes
                                                                                                  |> List.sumBy (fun definition ->
                                                                                                      definition.Fields.Length
                                                                                                      + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length)))}; cases {cases.Count}, expected {programTypes |> List.sumBy (fun definition -> definition.Cases.Length)})"
        elif programTypes |> List.exists invalidTypeDefinition then
            let definition = programTypes |> List.find invalidTypeDefinition

            invariant
                $"HIR012 invalid type definition '{definition.Name}' type={TypeId.value definition.TypeId} move={definition.MoveOnlyRoot} drop={definition.MustDropRoot} kind={definition.Kind} fields={definition.Fields
                                                                                                                                                                                                        |> List.map (fun field -> field.Name, TypeId.value field.Type, validType field.Type, containsBox Set.empty field.Type)}"
        elif
            programTypes
            |> List.exists (fun definition -> valueCycles.Contains definition.TypeId)
        then
            invariant "HIR012 cyclic type definition"
        elif invalidOpaqueTypePositions then
            invariant "HIR050 invalid opaque static type position"
        elif invalidHiddenInterfaceMetadata then
            invariant "HIR052 hidden type in interface or conformance metadata"
        elif relationsFacts.PinnedRelationMismatches.Count > 0 then
            Error(PinnedRelationMismatch relationsFacts.PinnedRelationMismatches[0])
        elif invalidInferredRelations then
            invariant (
                "HIR053 invalid inferred relation summary ("
                + String.concat "; " invalidInferredRelationDetails
                + ")"
            )
        elif allBodies |> List.exists invalidBoundary then
            let body = allBodies |> List.find invalidBoundary

            invariant
                $"HIR022 invalid function boundary relation on function#{FunctionId.value body.FunctionId} at {body.Origin.Start}: {RelationDescriptor.relations body.Relations} ({signatureProblems body})"
        elif invalidInterfaceMetadata then
            match callsFacts.ConformanceRelationMismatches, callsFacts.InvalidInterfaceMetadataDetail with
            | (origin, name) :: _, _ -> Error(ConformanceRelationMismatch(origin, name))
            | [], Some detail -> invariant $"HIR022 invalid interface or conformance identity: {detail}"
            | [], None -> invariant "HIR022 invalid interface or conformance identity"
        elif invalidOpaqueMetadata then
            invariant "HIR050 invalid opaque static metadata"
        elif invalidEffectMetadata then
            match
                allBodies
                |> List.tryFind (fun body ->
                    not (validBlocking body.NonBlocking body.Blocking)
                    || not (
                        EffectFacts.within
                            { Domains = body.Effects
                              Blocking = body.Blocking }
                            (bodyEffectFacts body.FunctionId)
                    ))
            with
            | Some body ->
                invariant
                    $"HIR051 invalid finite effect or Blocking metadata on function#{FunctionId.value body.FunctionId}: declared={body.Effects}/{body.Blocking}, actual={bodyEffectFacts body.FunctionId}, statements={body.Statements}"
            | None -> invariant "HIR051 invalid finite effect or Blocking metadata on an imported callable contract"
        elif invalidOpaquePackOrigins then
            invariant "HIR050 invalid opaque static pack origin"
        elif invalidErasedMetadata then
            invariant "HIR052 invalid erased interface metadata"
        elif invalidErasedPackOrigins then
            invariant "HIR052 invalid erased interface pack origin"
        elif invalidErasedTypePositions then
            invariant "HIR052 invalid erased interface type position"
        elif
            allBodies
            |> List.tryFind (fun body ->
                (body.Pure && not body.NoAlloc)
                || ((body.Pure || body.NoAlloc)
                    && not (effectBodySafe body.Pure Set.empty body.FunctionId))
                || (body.NonBlocking && not (bodyNonBlocking Set.empty body.FunctionId)))
            |> Option.isSome
        then
            let body =
                allBodies
                |> List.find (fun body ->
                    (body.Pure && not body.NoAlloc)
                    || ((body.Pure || body.NoAlloc)
                        && not (effectBodySafe body.Pure Set.empty body.FunctionId))
                    || (body.NonBlocking && not (bodyNonBlocking Set.empty body.FunctionId)))

            invariant
                $"HIR051 function#{FunctionId.value body.FunctionId} at {body.Origin.Start} exceeds declared effect ceiling (pure={body.Pure}, noalloc={body.NoAlloc}, nonblocking={body.NonBlocking}, statements={body.Statements})"
        elif
            (allBodies
             |> List.exists (fun body ->
                 body.IsCleanup
                 && (body.OwnerTypeId |> Option.exists (isMustDrop Set.empty) |> not)))
            || (allBodies
                |> List.filter _.IsCleanup
                |> List.choose _.OwnerTypeId
                |> List.countBy id
                |> List.exists (fun (_, count) -> count <> 1))
        then
            invariant "HIR045 invalid cleanup role"
        elif
            functions.Count
            <> allBodies.Length
               + program.FunctionApplications.Length
               + program.ImportedFunctions.Length
               + (program.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
            || (match requireExecutableEntry, program.MainFunctionId with
                | false, None -> false
                | false, Some _
                | true, None -> true
                | true, Some main ->
                    not (functions.Contains main)
                    || match program.Bodies |> List.tryFind (fun body -> body.FunctionId = main) with
                       | Some body when body.ResultType = builtins.I32 && body.FailureType.IsNone ->
                           match body.Parameters with
                           | [] -> false
                           | [ parameter ] ->
                               not (
                                   parameter.Role = StorageDestination
                                   && parameter.Mode = Look
                                   && parameter.Type = builtins.Allocator
                               )
                           | _ -> true
                       | _ -> true)
        then
            invariant "HIR006 invalid function identity"
        else
            allBodies
            |> List.map (HirOwnershipVerification.verifyBody context)
            |> List.tryFind Result.isError
            |> Option.defaultValue (Ok())
            |> Result.mapError (fun message ->
                if context.CallableRelationMismatches.Count > 0 then
                    CallableRelationMismatch context.CallableRelationMismatches[0]
                else
                    HirInvariant message)
            |> Result.bind (fun () ->
                if activeAssociatedSubstitutions.Failures.Count = 0 then
                    Ok(VerifiedHir(requireExecutableEntry, program))
                else
                    activeAssociatedSubstitutions.Failures
                    |> Seq.map (fun problem -> $"{problem.Id} {problem.Message}")
                    |> String.concat "\n"
                    |> invariant)

    let private message rejection =
        match rejection with
        | ConformanceRelationMismatch(_, name) ->
            $"HIR022 conformance member '{name}' does not refine its interface slot's relations"
        | PinnedRelationMismatch _ -> "HIR053 a return lies outside its function's stated result relation"
        | CallableRelationMismatch _ -> "HIR060 a function does not refine the callable type it is coerced to"
        | HirInvariant message -> message

    let verifyClassified requireExecutableEntry builtins program =
        verifyCore requireExecutableEntry builtins program

    let verify builtins program =
        verifyCore true builtins program |> Result.mapError message

    let verifyLibrary builtins program =
        verifyCore false builtins program |> Result.mapError message

    let value (VerifiedHir(_, program)) = program
    let requiresExecutableEntry (VerifiedHir(required, _)) = required
