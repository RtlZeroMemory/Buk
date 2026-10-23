// What this file is:
// The ratchet allowlists of the BA3 architecture gates (FactProducerGateTests).
// What it does:
// Lists, per file and nesting path (`outer/inner`), today's catch-all arms over IR forms in the
// core borrow producers and in the other fact producers (the MIR verifiers, transforms,
// contracts and provenance included, RR-35), and today's functions over the 150/60-line
// ceiling outside the Borrow* modules.
// Why and how:
// Each entry is (file, nesting path, count, reason). The reason states what the function's
// catch-all arms do (BORROW-FIX-G8A read each one, RR-34). "closed:" marks an arm that is
// exhaustive by design. "open:" marks a default that a new IR form would fall through
// silently; it stays allowlisted only so the ratchet holds, and it is a backlog item of the
// fix round. The gate fails on a new site and on an entry whose count is too high, so the
// lists only shrink.
namespace Buk.Tests

module internal FactProducerGateAllowlist =
    let private delegates =
        "closed: delegates every unlisted form to a total traversal or the general producer, so it is still visited"

    let private rejects =
        "closed: a validity check; an unlisted form is rejected (false, Error, a problem or invalidOp)"

    let private keeps =
        "closed: rewrites or resolves the named forms; every other form is passed on unchanged"

    let private selects =
        "closed: picks the named form out of a stream of instructions, values or terminators; other forms are not it"

    let private fallsBack =
        "closed: refines the named forms; any other form takes the general path (its input, its plain place, the general boundary or the default record)"

    let private byOther =
        "closed: a partial tuple arm decided by its named component; every form at the wildcard position gets that answer by design"

    let private typeGuarded =
        "closed: an earlier guard took every value whose type can carry the fact; the arm sees only values that cannot"

    let private narrowed =
        "closed: the enclosing arm admits only the forms named beside it; the catch-all is the remaining one of them"

    let private wording =
        "closed: chooses diagnostic wording only; an unlisted form gets the plain message"

    let private absent =
        "open: an unlisted form answers no fact (None, [], false, unit, Look or empty); a new form that carries the fact would be missed"

    let private leaves =
        "open: a hand-written traversal; unlisted forms count as leaves, so a new composite form would not be visited"

    let private accepts =
        "open: an unlisted form is accepted (true, Ok, not invalid, or an unchanged state) without the check the named forms get"

    let private failSafe =
        "closed: an unlisted form names no place or known case, so it proves no empty case and an update that needs the evidence is rejected (SEM203, HIR044)"

    let private successors =
        "open: re-lists terminator successors instead of using MirTerminator.successors; a new terminator would have none"

    let private all (reasons: string list) = String.concat "; " reasons

    let private inFile (file: string) (rows: (string * int * string) list) =
        rows |> List.map (fun (path, count, reason) -> file, path, count, reason)

    let private mir (name: string) = $"src/Buk.Mir/{name}.fs"

    // The core borrow producers' remaining catch-alls.
    let coreCatchAlls: (string * string * int * string) list =
        inFile
            (mir "BorrowAccesses")
            [ "unwrapped", 1, fallsBack
              "addEntryAccesses/readAddresses", 1, selects
              "indexedConsumer/indexed", 1, absent
              "indexedConsumer/changeConsumer", 1, absent
              "indexedConsumer/uses/allowed", 1, fallsBack
              "addIndexedReservations/childCarriersByPoint", 1, absent
              "addIndexedReservations/finalConsumer", 1, fallsBack
              "addStructuredChildReservations", 2, absent
              "argumentAccessPlace/passed", 1, fallsBack
              "addArgumentAccesses/kind", 2, byOther
              "addArgumentAccesses/lentToken", 1, absent
              "addArgumentAccesses", 1, absent
              "addThreadCaptureDemands", 1, absent
              "readArguments/modes", 1, absent
              "readArguments", 1, accepts
              "readValuePlaces/readValuePlaces", 1, fallsBack
              "readValuePlaces/descriptorReads", 1, delegates ]
        @ inFile
            (mir "BorrowAffine")
            [ "changedArgumentRoots/parameterIndex", 1, fallsBack
              "changedCallRootsInValue", 1, absent
              "changedRootsAfterTerminator", 1, absent
              "changedRootsInValue", 2, all [ delegates; absent ]
              "affineScope/addLoads", 1, delegates
              "collectAffineFacts/branchFacts", 2, absent
              "collectAffineFacts/factsAfterInstruction", 1, accepts
              "namesArgumentPlace", 3, all [ byOther; absent ] ]
        @ inFile
            (mir "BorrowArguments")
            [ "checkedElement", 1, absent
              "carriedFacts/resultCarrier/createdResult", 1, delegates
              "createdFacts/borrowingCallTemporary/holds", 1, fallsBack
              "lentPlace/evaluated", 1, fallsBack
              "transientPass", 1, absent
              "transientChildren", 1, delegates
              "lentFacts", 1, absent
              "callFacts/modes", 1, absent
              "callFacts/passed", 1, fallsBack ]
        @ inFile
            (mir "BorrowCalls")
            [ "compilerKnownLoan/projectedFieldView", 1, absent
              "compilerKnownLoanSource", 1, fallsBack
              "valueBoundaryAt/direct", 1, fallsBack
              "valueBoundaryAt", 1, fallsBack
              "staticBoundary/literal", 1, fallsBack
              "inferenceCall/isForeign", 1, absent
              "retainingCalls/unverifiedCall", 1, absent
              "retentionTargetPlace", 2, all [ absent; fallsBack ] ]
        @ inFile
            (mir "BorrowExports")
            [ "inferReturning", 1, keeps
              "verifyResultContract/returned", 1, absent
              "statedWitness/returns", 1, absent
              "returnedPlaces", 1, fallsBack
              "scanLocalBacking", 4, all [ byOther; delegates; typeGuarded ]
              "authenticateExits", 1, absent
              "callerOriginsOf", 1, absent ]
        @ inFile
            (mir "BorrowForwarding")
            [ "forwardStores/readPoint", 1, fallsBack
              "consumedByTakeAtTerminator/failureDischarges", 1, selects
              "closureSources", 1, absent
              "callDropsProvenance", 1, absent
              "rejectDroppedProvenance/ordinaryValue", 1, absent
              "rejectDroppedProvenance/ordinaryTerminator", 1, absent
              "unretained/storesDirectBorrow", 1, absent
              "materializedBorrowedCalls", 1, absent
              "scalarProjectionOf/reaches", 1, absent
              "directlyCarries", 2, all [ fallsBack; delegates ]
              "argumentsConsumeByLook", 1, absent
              "argumentsConsumeByLook/conflicts", 1, absent
              "exactMaterialization/returnedDirectly", 1, absent
              "exactMaterialization", 3, all [ byOther; fallsBack; absent ]
              "rejectEscapingStores/escapingStore", 1, absent ]
        @ inFile
            (mir "BorrowIssue")
            [ "closureCaptureDependencies/walk", 3, all [ delegates; typeGuarded; fallsBack ]
              "valueViews/viewed", 1, fallsBack // an invoke success that is no checked index reads the call's exclusive result relation
              "collectLoans/storeAt", 1, selects
              "rejectExitScratchBacking", 1, selects
              "loanIssueContext/canonicalDisjointSource", 1, absent
              "partitionNext/remainingCarrier", 1, absent
              "issuePartitionLoans", 3, absent
              "issueCompilerKnownLoans", 1, absent
              "retainedOwner", 1, keeps
              "issueCallResultLoans/initialized", 1, absent
              "issueStoredLoansWith", 3, all [ byOther; absent ]
              "collectLoans", 1, absent
              "carriesImportedLoan/detachedScalar", 1, absent ]
        @ inFile
            (mir "BorrowPlaces")
            [ "placeWith", 1, all [ fallsBack; delegates ] // the element arm delegates to the caller's element resolver
              "isStoredPlace", 1, selects ]
        @ inFile
            (mir "BorrowRecovery")
            [ "priorPayloadArguments", 1, selects
              "graphEnvironments", 1, absent
              "graphEnvironments/capturedEnvironments", 1, delegates
              "changedCapturePlaces", 1, absent
              "containsCallableCall", 1, delegates
              "valueProducerPoint", 1, fallsBack
              "recoverValue/constructedAggregate", 1, selects
              "stableOwnerSources/resolve", 1, fallsBack
              "stableOwnerSources/resolveAllocation", 1, fallsBack
              "resultCall", 1, fallsBack
              "elementStorageCore", 1, fallsBack
              "recoverAggregate", 1, fallsBack
              "callerView/captured", 1, byOther
              "recoverValue/evaluated", 1, byOther
              "recoverValue", 10, all [ byOther; fallsBack; selects; delegates; typeGuarded ]
              "callbackExits/matches", 1, selects
              "callbackExits/outcome", 2, selects
              "callbackReplaces", 1, selects
              "callbackReplaces/normalExits", 1, selects
              "callbackReplaces/success", 1, selects
              "callbackViewOrigins/view", 1, fallsBack
              "invokedClosure/callable", 2, all [ fallsBack; selects ]
              "invokedClosure/literal", 1, fallsBack
              "callbackStores/destination", 1, absent ]
        @ inFile
            (mir "BorrowSolve")
            [ "collectSharedClaims/retainedSource", 2, absent
              "collectSharedClaims", 2, absent ]
        @ inFile
            (mir "BorrowTokenReach")
            [ "binaryStep", 1, fallsBack
              "elementView/elementOperation", 1, absent
              "body/locals", 1, selects
              "writeUse", 1, delegates
              "firstSharedWrite/storeUse", 1, absent
              "firstSharedWrite/terminatorUse", 1, absent ]
        @ inFile
            (mir "MirBorrow")
            [ "argumentTemporaries", 1, absent
              "collectBoundaryLoans/originFacts", 1, selects
              "rejectUnmaterializedInitializers/success", 1, rejects
              "rejectUnmaterializedInitializers/materialized", 2, rejects
              "boundaryFunctions/mutableLocals", 1, selects ]
        @ inFile
            (mir "MirRelationInference")
            [ "inferFrom/tokenLocal", 1, selects
              "inferFrom/priorPayloadToken", 1, selects
              "inferFrom/priorPayloadTokens/count", 1, selects
              "inferFrom/priorPayloadTokens/stored", 1, selects
              "changeWriteFlowsWith/passed", 1, fallsBack
              "elementRootOf/elementRoots/unwrapped", 1, fallsBack
              "inferFrom/allocationFactsAt", 1, delegates
              "inferFrom/payloadObservation", 1, selects
              "retentionChangedAt", 1, selects
              "retentionConstantIndex/immutable", 1, selects
              "retentionInputsAt", 2, all [ fallsBack; delegates ]
              "mayChangeLocal", 2, selects
              "elementRootOf/elementRoots", 2, absent
              "storageView", 1, absent
              "inferFrom/derivedMode", 2, fallsBack
              "inferRetentions/wholeStores", 1, selects
              "flowInsensitiveRetentionInputs/inputs", 1, delegates
              "inferFrom/copiedRawDescriptor/projected", 1, absent
              "inferFrom", 2, absent
              "inferFrom/place", 1, fallsBack
              "inferFrom/storedValues", 1, selects
              "inferFrom/splitResult", 1, absent
              "inferFrom/origin", 1, fallsBack
              "inferFrom/owned", 1, absent
              "inferFrom/storeCounts", 1, selects
              "inferFrom/factsComposite", 1, absent
              "inferFrom/sourceFactsComposite", 1, absent
              "inferFrom/returned", 1, selects
              // BP-R175/R187: the Replace a template returns and the Take input it moves in.
              "inferFrom/replacingParameter", 1, selects
              "inferFrom/replacingParameter/count", 1, delegates
              "inferFrom/replacingParameter/moved", 1, selects
              // BP-R201: the structural every-return reading the scheduler and inference share.
              "everyReturnReaches/returned", 1, selects
              "everyReturnReaches/definitions", 1, selects
              "everyReturnReaches/reaches", 1, fallsBack ]
        @ inFile
            (mir "MirSummaryScheduler")
            [ "mutableLocals", 1, selects
              "hasReturnExit", 1, absent
              "forwardedContract/aliases", 1, selects
              "forwardedContract/origin", 1, absent
              "forwardedContract/descriptor", 1, delegates
              "forwardedContract", 1, absent
              "interfaceCalls/fromValue", 1, absent
              "interfaceCalls", 1, absent
              "witnessedAccesses/declared", 1, selects
              "witnessedAccesses/aliases", 1, selects
              "witnessedAccesses/places", 1, absent
              "witnessedAccesses/changedReceiver", 1, absent
              "witnessedAccesses/operands", 1, delegates
              "witnessedAccesses/placeOperands", 1, delegates
              "refinementViolations/unrefinedCoercion/coerced", 1, absent ]

    let private hir (name: string) = $"src/Buk.Semantics/Hir/{name}.fs"
    let private binding (name: string) = $"src/Buk.Semantics/Binding/{name}.fs"

    // The other fact producers' catch-alls: the MIR and HIR models and facts, the flow and
    // ownership verifiers and the binder.
    let private factCatchAlls =
        inFile
            (mir "MirModel")
            [ "isStaticConstant", 1, absent
              "typeOperands", 1, absent
              "valueEffect", 1, absent ]
        // PERF-VERIFY-001 T3.2: the cleanup-stack walk moved out of defer expansion
        // (primitiveWithWork/expandDefers/processSeed and its nested arms at efbff990).
        @ inFile
            (mir "MirDeferPlan")
            // T3.3: defer expansion's value and terminator rewrite moved here from
            // primitiveWithWork/expandDefers (rewriteValue's non-closure arms are rewriteNode).
            [ "rewritePasses", 1, rejects
              "rewriteNode", 1, leaves
              "evaluationKeepsTransfer", 1, absent
              "rewriteArguments", 1, leaves
              "rewriteStorageArguments", 1, delegates
              "rewriteTerminator", 1, leaves
              "successors", 1, successors
              "walkValue", 1, leaves
              "passArgument", 1, rejects
              "passArgument/nestedCleanup", 1, absent
              "walkRoots/stack", 1, rejects
              "walkTerminator", 2, all [ leaves; delegates ]
              "walkBlockTerminator/next", 1, delegates
              "walkBlockTerminator", 1, absent ]
        // T3.3: the reclaim plan moved out of primitiveWithWork/addReclaims, scopeEndLiveness and
        // MirCleanupVerification.borrowedLocals.
        @ inFile
            (mir "MirReclaimPlan")
            [ "borrowedProjectionRoot", 1, absent
              "borrowedLocals/localTypes", 1, selects
              "borrowedLocals/stores", 1, selects
              "retirements/visit", 1, delegates
              "valueReads", 1, delegates
              "terminatorEdges", 1, absent
              "instructionReclaims", 1, absent
              "terminatorReclaims", 1, absent
              "terminatorReclaims/available", 1, accepts
              "localTypes", 1, selects
              "declarationOrder", 1, selects
              "hasStorageOwners", 1, selects ]
        @ inFile
            (mir "MirFacts")
            [ "validIntrinsicCleanup", 1, rejects
              "mutablePlace", 1, absent
              "mutablePlaceOrScopedCallable", 1, absent
              "singleFieldRoot/rootAndPath", 1, absent
              "valueHasCheckedIndex", 1, leaves
              "checkedPredecessorValue", 2, absent
              "blockHasCheckedIndex/instruction", 1, absent
              "blockHasCheckedIndex/terminator", 1, absent
              "heldPlace", 1, absent
              "lendsHeldWriteToken", 1, absent
              "initializationDescriptor", 1, absent
              "snapshotSources", 1, selects
              "snapshotSource", 1, fallsBack
              "mutatorRetention", 1, absent
              "validDischargeAddress/discharge", 1, fallsBack
              "validDischargeAddress", 1, rejects
              "closureCaptureParameters/cleanupTarget", 1, absent
              "closureCaptureParameters", 3, absent
              "functionBodyEffectFacts/valueFacts", 1, absent
              "functionBodyEffectFacts/instructionFacts", 1, absent
              "functionBodyEffectFacts/terminatorFacts", 1, absent
              "unaryFunctionTargets", 1, absent
              "binaryFunctionTargets", 1, absent
              "valueFunctionTargetsWithCarrierIdentities/direct", 1, absent
              "instructionFunctionTargetsWithCarrierIdentities/direct", 1, absent
              "terminatorFunctionTargetsWithCarrierIdentities/direct", 1, absent ]
        @ inFile
            (mir "MirFlowVerification")
            [ "callAuthority/place", 1, absent
              "callAuthority", 1, absent
              "ownershipArguments/retiringOwner", 1, fallsBack
              "ownershipArguments", 5, all [ byOther; accepts; rejects ]
              "ownership", 3, all [ byOther; accepts ]
              "verifyWellFormed/validStorageDischarge/discharge", 1, fallsBack
              "verifyWellFormed/validStorageDischarge", 1, delegates
              "verifyWellFormed/suspendPoints", 1, selects
              "verifyWellFormed/provenanceTypes", 1, selects
              "verifyWellFormed/containsLoad", 1, leaves
              "verifyWellFormed/validOwnedLocal/stores", 1, selects
              "verifyWellFormed/validProvenanceInstruction", 5, all [ rejects; byOther; accepts ]
              "verifyWellFormed/validCleanupValue", 1, rejects
              "verifyWellFormed/validExpandedCleanupInstruction", 5, rejects
              "verifyWellFormed/panicContinuation", 1, delegates
              "verifyWellFormed/resolvedByCopyOnlyCase", 1, rejects // the owner stays unresolved and is reported
              "verifyWellFormed/hasUnauthenticatedPanicCall", 1, delegates
              "verifyWellFormed/hasUncheckedOperation", 1, leaves
              "verifyWellFormed/verifyFormWithMode/invalidDispatch", 1, accepts
              "verifyWellFormed/verifyInvokeArguments", 2, all [ absent; rejects ]
              "verifyWellFormed/usesLocal", 1, leaves
              "verifyWellFormed/validInitialization", 3, all [ byOther; rejects ]
              "verifyWellFormed/verifyStorageCreate/callback/captureModes", 1, absent
              "verifyWellFormed/verifyStorageCreate", 1, rejects
              "verifyWellFormed/verifyStorageCreate/verifiedCaptures", 1, rejects
              "verifyWellFormed/simulate/claimInvokeOwners/consumesLeft", 1, absent
              "verifyWellFormed/simulate/claimInvokeOwners", 1, delegates
              "verifyWellFormed/simulate/rootLocal", 1, absent
              "verifyWellFormed/simulate/changedRoots", 1, leaves
              "verifyWellFormed/simulate/factsAfterChanges/mayChangeEnvironment", 1, delegates
              "verifyWellFormed/simulate/dependsOnCasePayload", 1, absent
              "verifyWellFormed/simulate/dependsOnOtherCasePayload", 1, absent
              "verifyWellFormed/simulate/validAggregateRetirement/authenticatedProjection", 1, rejects
              "verifyWellFormed/simulate/checkInstruction", 4, all [ absent; rejects ]
              "verifyWellFormed/simulate/checkInstruction/inheritedFacts", 1, absent
              "outgoingOwnership", 1, accepts
              "verifyWellFormed/simulate/verifyControlledExit", 1, rejects
              "verifyWellFormed/simulate/checkTerminator", 5, all [ absent; fallsBack; rejects ]
              "verifyWellFormed/simulate/checkTerminator/passed", 2, fallsBack ]
        @ inFile
            (binding "FunctionSummaries")
            [ "summaryCalls", 2, leaves
              "summaryCalls/behavior", 1, absent
              "infallibleCore/expressionSafe", 1, accepts
              "infallibleCore/statementSafe", 1, accepts
              "bodyExitSafeCore/expressionSafe", 1, accepts
              "bodyExitSafeCore/statementSafe", 1, accepts
              "bodyEffectFactsCore/expressionFacts", 1, absent
              "bodyEffectFactsCore/statementFacts", 1, absent
              "effectSafeCore/expressionSafe", 1, accepts
              "effectSafeCore/statementSafe", 1, accepts ]
        @ inFile
            (binding "BoundFlow")
            [ "changedReceiver", 1, absent
              "emptyCasePlace", 1, failSafe
              "constructedCase", 1, failSafe
              "unprovenEmptyCaseUpdates/effects", 1, delegates
              "unprovenEmptyCaseUpdates/refine", 1, delegates
              "freshProjection/root", 1, rejects
              "placeRootNamed", 1, absent
              "throughIndex", 1, absent
              "expressionCalls/own", 1, selects
              "statementCalls/own", 1, selects
              "expressionInterfaceCalls/own", 1, selects
              "statementInterfaceCalls", 1, leaves
              "statementDeferredTargets/own", 1, selects
              "expressionDrainTargets", 1, delegates
              "statementDrainTargets", 1, leaves
              "expressionLocals", 1, leaves
              "capturedFailures", 1, leaves
              "mayExitBeforeStorage", 2, leaves
              "expressionDivergesWithFacts", 1, leaves
              "conditionCanReturnWithFacts", 1, delegates
              "applicationExpressionLocals", 1, delegates
              "applicationStatementLocals", 1, leaves
              "expandNoopEvidence/expand", 1, fallsBack
              "statementDivergesWithFacts", 1, leaves
              "retainedOwnerLocals", 1, leaves
              "transferRequirements", 3, all [ fallsBack; leaves ] ]
        @ inFile
            (binding "BodyBinding")
            [ "prepareDefinition/prepareOrdinary/knownBody", 1, fallsBack // no adoption: a call through the local needs a full reading (SEM357)
              "prepareDefinition/prepareOrdinary/bindExpressionCore/placeRoot", 1, fallsBack
              "prepareDefinition/prepareOrdinary/bindStatement/scratchBacking", 1, delegates
              "prepareDefinition/prepareOrdinary/coerceCallableArgument", 2, fallsBack
              "prepareDefinition/prepareOrdinary/negatedPatternLocals", 1, absent
              // a diagnostic range only: the borrowed join's verdict is borrowedJoinValue's
              "prepareDefinition/prepareOrdinary/borrowedJoinRange/mover", 1, fallsBack
              "prepareDefinition/prepareOrdinary/bindRepeatedCallback/statements", 2, all [ byOther; rejects ]
              "prepareDefinition/prepareOrdinary/bindCondition/borrowedSubject/isBorrowed", 1, absent
              "prepareDefinition/prepareOrdinary/bindExpression", 2, all [ fallsBack; absent ]
              "prepareDefinition/prepareOrdinary/bindBinary", 2, all [ rejects; fallsBack ]
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindRetainedCall", 1, rejects
              "prepareDefinition/prepareOrdinary/bindExpressionCore", 3, all [ fallsBack; absent ]
              "prepareDefinition/prepareOrdinary/bindExpressionCore/resultType", 1, rejects
              "prepareDefinition/prepareOrdinary/bindExpressionCore/functionId", 1, rejects
              "prepareDefinition/prepareOrdinary/bindExpressionCore/outgoing", 1, absent
              "prepareDefinition/prepareOrdinary/bindExpressionCore/ownsFreshResult", 1, accepts
              "prepareDefinition/prepareOrdinary/bindExpressionCore/boundSubject", 2, fallsBack
              "prepareDefinition/prepareOrdinary/bindOrdinaryTransferInto/externalFieldAuthority", 1, absent
              "prepareDefinition/prepareOrdinary/bindStatement", 7, all [ fallsBack; absent; rejects; accepts ]
              "prepareDefinition/prepareOrdinary/bindStatement/moved", 1, accepts
              "prepareDefinition/prepareOrdinary/bindStatement/elementLocals", 1, selects
              "prepareDefinition/prepareOrdinary/bindStatement/snapshotPlace", 1, fallsBack
              "prepareDefinition/prepareOrdinary/bindStatement/boundValue/payload", 1, fallsBack
              "prepareDefinition/prepareOrdinary/bindStatement/value", 1, fallsBack ]
        @ inFile
            (binding "ClosureBinding")
            [ "captureDemands/visit", 1, delegates
              "propagateFailure/propagateReturnedFailure/kind", 1, leaves
              "repeatableGeneration", 1, leaves ]
        @ inFile (hir "HirModel") [ "expressionEffect", 1, absent ]
        @ inFile
            (hir "HirOwnershipVerification")
            [ "emptyCasePlace", 1, absent
              "verifyEmptyCaseUpdatesWithFacts/effects", 1, delegates
              "verifyEmptyCaseUpdatesWithFacts/refine", 1, delegates
              "emptyCaseFieldUpdate/storedType", 1, fallsBack
              "constructedCase", 1, failSafe
              "hasCapturedExit", 1, absent
              "ownershipExpressionWithFacts/propagates", 1, absent
              "ownershipExpressionWithFacts/mayPanic", 1, delegates
              "ownershipExpressionCoreWithFacts/rootPlace/known", 1, absent
              "ownershipExpressionCoreWithFacts/rootPlace", 1, absent
              "ownershipExpressionCoreWithFacts/singleFieldRoot", 1, absent
              "ownershipExpressionCoreWithFacts/outgoing", 1, accepts
              "ownershipExpressionCoreWithFacts/authorityConflict", 1, absent
              "ownershipExpressionCoreWithFacts/arguments/retiringOwner", 1, fallsBack
              "ownershipExpressionCoreWithFacts/arguments", 5, all [ byOther; accepts; rejects ]
              "ownershipExpressionCoreWithFacts", 5, all [ byOther; accepts ]
              "cleanupOwnerUsedWithFacts", 1, leaves
              "singleFieldOwnerWithFacts", 1, absent
              "verifyCleanupExpressionCoreWithFacts/owner", 2, fallsBack
              "verifyCleanupExpressionCoreWithFacts", 1, accepts
              "verifyCleanupStatementsWithFacts/next", 1, accepts
              "verifyCleanupStatementsWithFacts", 1, accepts
              "verifyOwnershipStatementsWithFacts/next/directNegated", 1, absent
              "verifyOwnershipStatementsWithFacts/next/edgeAvailable", 1, selects
              "verifyOwnershipStatementsWithFacts/introduced", 1, absent
              "deferredReadsWithFacts", 1, leaves
              "retiredLocalsWithFacts", 1, delegates
              "verifyDeferredLivenessWithFacts/valueBlocks", 1, selects
              "verifyDeferredLivenessWithFacts/next", 1, accepts
              "negatedPatternOwners", 1, selects ]
        @ inFile
            (hir "HirBorrowedFacts")
            [ "subjectOrigin", 1, absent
              "stores", 1, leaves
              "borrowedPatternLocals", 1, absent ]

    // The MIR verifiers, transforms, contracts and provenance, scanned since RR-35.
    let private mirCatchAlls =
        inFile
            (mir "MirCleanupVerification")
            [ // ERROR-COMPOSE-001 (MIR086): the narrowing cast is picked out of the values,
              // an unlisted predecessor terminator is no selecting test (rejected), and
              // strip removes only the top transfer; the root is the canonical place root.
              "invalidFailureSetNarrowing/narrowing", 1, selects
              "invalidFailureSetNarrowing/selectedAt", 1, rejects
              "invalidFailureSetNarrowing/strip", 1, keeps
              "verifyCleanupFlow", 1, selects
              "verifyCleanupFlow/valueLocals", 1, leaves
              "verifyCleanupFlow/heldPlaces", 1, fallsBack
              "verifyCleanupFlow/retiredLocals", 1, leaves
              "verifyCleanupFlow/staticOwners", 1, selects
              "verifyCleanupFlow/completeCleanupOwnerCarrier/carriers", 1, absent
              "verifyCleanupFlow/completeCleanupOwnerCarrier", 1, absent
              "verifyCleanupFlow/disarm", 3, rejects
              "verifyCleanupFlow/evaluateValue", 2, all [ absent; accepts ]
              "verifyCleanupFlow/evaluateArguments/nestedCleanup", 1, absent
              "verifyCleanupFlow/evaluateArguments", 1, rejects
              "verifyCleanupFlow/evaluateInstruction", 1, accepts
              "verifyCleanupFlow/evaluateTerminator", 2, all [ delegates; accepts ]
              "verifyCleanupFlow/instructionRetirements", 1, absent
              "verifyCleanupFlow/terminatorRetirements", 1, absent
              "verifyCleanupFlow/drain/used", 2, absent
              "verifyCleanupFlow/drain", 4, all [ absent; rejects ]
              "verifyCleanupFlow/drain/rejectionStack", 1, delegates
              "verifyCleanupFlow/drain/successors", 1, successors
              "validTransferValue/containsTransfer", 1, leaves
              "validTransferValue/mayExit", 1, delegates
              "validTransferValue", 5, all [ byOther; rejects; delegates; accepts ]
              "projectionPath", 1, absent
              "projectionPair", 1, absent
              "validAggregateProjectionStore", 1, rejects
              "replaceLocalRoot", 1, absent
              "storageRoot/root", 1, absent
              "aggregateProjectionStoreLocations", 1, selects
              "invalidTransferPlacement/invalidTransferPlacement/validReturnSpill", 4, all [ rejects; accepts ]
              "invalidTransferPlacement/invalidTransferPlacement/validPatternTransfer", 1, rejects
              "invalidTransferPlacement/invalidTransferPlacement/validBorrowedPatternProjection", 1, rejects
              "invalidTransferPlacement/invalidTransferPlacement/validExplicitLocalTransfer", 1, rejects
              "invalidTransferPlacement/invalidTransferPlacement/validMatchResultHandoff", 3, rejects
              "invalidTransferPlacement/invalidTransferPlacement/validEmptyCaseDiscard", 4, rejects
              "invalidTransferPlacement/invalidTransferPlacement/validProductRetirementInitializer", 2, rejects
              "invalidTransferPlacement/invalidTransferPlacement/validProductRetirementDiscard", 1, rejects
              "rawOwnerConstituent/freshWriteTokenProjection/root", 1, fallsBack
              "rawOwnerConstituent/hasRawOwnerConstituent", 1, leaves
              "invalidTransferPlacement/invalidTransferPlacement/containsRetiringTransfer", 1, leaves
              "invalidTransferPlacement/invalidTransferPlacement/invalid", 2, accepts ]
        @ inFile
            (mir "MirValueVerification")
            [ "validDisjointResult", 2, all [ byOther; rejects ]
              // T3.11's shape pre-pass: only a sum construction has a payload arity; verifyValue
              // checks every form fully afterwards.
              "sumShapeHolds", 1, accepts
              "verifyValue/takeProjectionAllowed", 1, accepts
              "verifyValue/passedValue", 2, fallsBack
              "verifyValue/place", 1, absent
              "verifyValue/verifyObserved", 1, fallsBack
              "verifyValue/verify", 41, all [ byOther; rejects; absent; accepts; delegates ]
              "verifyValue/verify/captured", 1, absent
              "verifyValue/verify/capturesValid", 1, rejects
              "verifyValue/verify/expectedDischarged", 1, absent
              "verifyValue/verify/expectedReclaims", 1, absent
              "verifyValue/verify/admitted", 1, rejects
              "verifyValue/verify/expectedPayload", 2, absent
              "verifyValue/verify/owner", 3, fallsBack
              "verifyValue/verify/primitive", 1, narrowed
              "verifyValue/verify/validReceiver", 1, accepts
              "verifyValue/verify/validPrimitive", 1, fallsBack
              "verifyValue/verify/verifyConsumed", 1, rejects
              "verifyValue/verify/dischargeDetail", 1, wording
              "verifyValue/verify/orderValue/order", 1, fallsBack
              "verifyValue/verify/orderValue", 1, absent
              "verifyValue/verify/verifyArgument", 1, rejects
              "verifyValue/verify/arithmetic", 1, absent ]
        @ inFile
            (mir "MirTransforms")
            [ "interfaceRewriter/value", 1, leaves
              "interfaceRewriter/instruction", 1, leaves
              "interfaceRewriter/terminator", 1, leaves
              "panicReachingFunctions/blockPanics", 1, absent
              "panicReachingFunctions/reachesPanic", 1, absent
              "prunePanicExits/blocks/terminator", 1, leaves
              "functionHoldsResidualSite/instructionHoldsSite", 1, fallsBack
              "instantiateWithWork/instantiated/concreteValue", 1, accepts
              "instantiateWithWork/instantiated/concreteInstruction", 1, accepts
              "instantiateWithWork/instantiated/concreteTerminator", 1, accepts
              "instantiateWithWork/instantiated/valueUsesNativeThread", 1, delegates
              "primitiveWithWork/transferredPlace", 1, absent
              "primitiveWithWork/invokeOperands", 1, absent
              "primitiveWithWork/takenPlaces", 1, absent
              "primitiveWithWork/inlineClosureTakenLocals/captures", 2, absent
              "primitiveWithWork/inlineClosureTakenLocals", 1, absent
              "primitiveWithWork/expandDefers/localTypes", 1, selects
              "primitiveWithWork/expandDefers/linkedInvokeBlocks", 1, absent
              "primitiveWithWork/expandDefers/canonicalRollbackOrigins/candidate", 2, all [ rejects; absent ]
              "primitiveWithWork/expandDefers/canonicalRollbackOrigins/candidates", 1, absent
              "primitiveWithWork/expandDefers/rewriteValue/capturedFieldEntries", 1, rejects
              "primitiveWithWork/expandDefers/rewriteValue/takenCapturedLocals", 1, absent
              "primitiveWithWork/expandDefers/rewriteValue/cleanupIds", 1, absent
              "primitiveWithWork/expandDefers/rewriteValue/selectedCleanupIds", 1, absent
              "primitiveWithWork/expandDefers/rewriteValue/canonicalOrigins", 1, absent
              "primitiveWithWork/expandDefers/rewriteValue/cleanup", 1, absent
              "primitiveWithWork/expandDefers/rewriteValue", 1, leaves
              "primitiveWithWork/expandDefers/expandInstruction", 1, leaves
              "primitiveWithWork/expandDefers/invokes", 1, absent
              "primitiveWithWork/expandDefers/expandTerminator", 1, absent
              "primitiveWithWork/addReclaims/retiredByTerminator", 1, accepts
              "primitiveWithWork/addReclaims", 1, absent
              "primitiveWithWork/addReclaims/block", 1, absent
              "cancellationStorageReclaims/semanticReclaims", 1, absent
              "primitiveWithWork/validateDisjointTerminator", 1, accepts
              "primitiveWithWork/specializeFunction", 1, leaves
              "codegenReadyFunction/blocks/instructions", 1, leaves ]
        @ inFile
            (mir "MirContracts")
            [ "invalidSnapshots/writes", 1, selects
              "invalidSnapshots/invalid", 1, accepts
              "invalidSnapshots", 1, selects
              "invalidGenericMetadata/invalidTypeIdentities/expectedIdentityCount/closedTargetsValue", 1, absent
              "invalidGenericMetadata/invalidTypeIdentities/expectedIdentityCount/deferredParents", 2, absent
              "invalidGenericMetadata/invalidGenerativeCapture/value/nested", 1, leaves
              "invalidGenericMetadata/invalidGenerativeCapture/value", 1, accepts
              "invalidGenericMetadata/invalidGenerativeCapture/instruction", 1, accepts
              "invalidGenericMetadata/invalidGenerativeCapture/terminator", 1, accepts
              "hiddenMetadata/opaquePacks", 1, leaves
              "hiddenMetadata/invalidOpaquePackOrigins/validTerminator", 1, accepts
              "hiddenMetadata/invalidOpaquePackOrigins/validBlock/packed", 1, absent
              "hiddenMetadata/invalidOpaquePackOrigins/validBlock", 5, all [ accepts; rejects ]
              "hiddenMetadata/invalidOpaquePackOrigins", 2, accepts
              "hiddenMetadata/validErasedPackExpression/argument", 1, delegates
              "hiddenMetadata/validErasedPackExpression/noErasedPack", 1, leaves
              "hiddenMetadata/validErasedPackExpression", 1, delegates
              "hiddenMetadata/invalidErasedPackOrigins/arguments", 1, delegates
              "hiddenMetadata/invalidErasedPackOrigins", 2, accepts
              "invalidInterfaceMetadata/scalarConst", 1, absent
              "structuralMetadata/closureEnvironmentOwners/owners", 1, leaves
              "structuralMetadata/closureEnvironmentOwners/blockValues", 2, all [ selects; absent ]
              "structuralMetadata/retainedCallbackBoundary/boundaryValue", 3, absent
              "structuralMetadata/retainedCallbackBoundary/returns", 1, selects ]
        @ inFile
            (mir "MirCallContracts")
            [ "analyze/dispositionTakenLocal", 1, absent
              "analyze/analyzeTakeDisposition/captureInvocations", 1, absent
              "analyze/analyzeTakeDisposition/cleanupDispositionsByLocal", 1, selects
              "analyze/analyzeTakeDisposition/propagationTargets", 1, absent
              "analyze/analyzeTakeDisposition/analyzeValue", 2, all [ absent; leaves ]
              "analyze/analyzeTakeDisposition/instruction", 2, all [ delegates; absent ]
              "analyze/analyzeTakeDisposition/terminator", 1, absent
              "analyze/analyzeTakeDisposition/failurePayloadLocal", 1, absent
              "analyze/analyzeTakeDisposition/tryDisposition", 2, absent
              "analyze/summaryCalls/pushValue", 1, leaves
              "analyze/summaryCalls/instruction", 1, absent
              "analyze/summaryCalls/terminator", 1, absent
              "analyze/cleanupFunctionSafeCore/valueSafe", 1, accepts
              "analyze/cleanupFunctionSafeCore/instructionSafe", 1, accepts
              "analyze/cleanupFunctionSafeCore/terminatorSafe", 1, rejects
              "analyze/functionExitSafeCore/valueSafe", 1, accepts
              "analyze/functionExitSafeCore/instructionSafe", 1, accepts
              "analyze/functionExitSafeCore/terminatorSafe", 1, accepts
              "analyze/effectFunctionSafeCore/valueSafe", 1, accepts
              "analyze/effectFunctionSafeCore/instructionSafe", 1, accepts
              "analyze/effectFunctionSafeCore/terminatorSafe", 1, accepts
              "analyze/functionNonBlockingCore/valueSafe", 1, accepts
              "analyze/functionNonBlockingCore/instructionSafe", 1, accepts
              "panicSummary", 3, all [ absent; delegates ] ]
        @ inFile
            (mir "Provenance")
            [ "verifyFunction/rawPath/loop", 1, absent
              "verifyFunction/successors", 1, successors
              "verifyFunction/extentCovers", 2, all [ byOther; rejects ]
              "verifyFunction/factFor/extent", 1, absent
              "verifyFunction/factFor/remaining", 1, absent
              "verifyFunction/factFor/extentValue", 1, fallsBack
              "verifyFunction/factFor", 1, absent
              "verifyFunction/validateReconstruction/validate", 3, all [ rejects; delegates ]
              "verifyFunction/collect", 1, absent
              // The fallsBack arm (PR69, `| _ -> Map.empty`) fails closed: an unlisted instruction keeps no
              // snapshot facts, so extentValue stops at the snapshot load and an imported result proof whose
              // extent needed it gets no provenance fact; the reconstruction is rejected.
              "verifyFunction", 1, fallsBack
              "verifyFunction/changes", 1, selects ]
        @ inFile
            (mir "MirAuthority")
            [ "captureEventEffectAuthority/concurrencySignatures", 1, leaves
              "captureEventEffectAuthority/instructionSignatures", 1, absent
              "captureEventEffectAuthority/terminatorSignatures", 1, absent
              "refreshUnsafeEvidence/inValue", 1, absent
              "verifyEventEffectAuthority/unsafeTargetsInValue", 1, absent
              "verifyEventEffectAuthority/unsafeTargetsInInstruction", 1, absent
              "verifyEventEffectAuthority/unsafeTargetsInTerminator", 1, absent
              "unsafeLocations/valueTargets", 1, absent
              "unsafeLocations/directTerminatorTarget", 1, absent ]
        @ inFile
            (mir "MirMaterialization")
            [ "createSubstitutionCatalog/scalar", 1, absent
              "internConcreteConformanceMethods/interfaceValueCall", 1, absent
              "internConcreteConformanceMethods/terminatorCall", 1, absent
              "materializeFunctionsWithWork/tryMaterialize/snapshotAliases", 1, absent
              // ERROR-COMPOSE-001 set casts: a member projection that became a set cast, a
              // collapsed member case and a constant branch are refined; every other form
              // takes the general rewrite (fallsBack). Retirement markers of moved or
              // collapsed set owners are picked out of the block (selects).
              "materializeFunctionsWithWork/tryMaterialize/value/kind", 5, all [ leaves; fallsBack ]
              "materializeFunctionsWithWork/tryMaterialize/terminator", 2, all [ leaves; fallsBack ]
              "materializeFunctionsWithWork/tryMaterialize/castRetiredOwners", 2, selects
              "materializeFunctionsWithWork/tryMaterialize/collapsedSetRetirement", 1, selects ]

    /// The other fact producers' catch-alls.
    let catchAlls: (string * string * int * string) list = factCatchAlls @ mirCatchAlls

    let private oversized =
        "a pre-existing function over the 150/60-line ceiling; the ratchet lets it only shrink until it is split"

    let private oversizedIn (file: string) (paths: string list) =
        paths |> List.map (fun path -> file, path, 1, oversized)

    // Today's oversized functions outside the Borrow* modules and MirBorrow.
    let sizes: (string * string * int * string) list =
        oversizedIn (mir "MirModel") [ "classifyUnary"; "binaryClassification"; "unaryEffect" ]
        @ oversizedIn
            (mir "MirRelationInference")
            [ "inferFrom"
              "inferFrom/factsComposite"
              "inferFrom/sourceFactsComposite"
              "inferFrom/priorPayloadTokens" ]
        @ oversizedIn
            (mir "MirSummaryScheduler")
            [ "witnessedAccesses"; "produceWithBudgetAndWork"; "refinementViolations" ]
        @ oversizedIn
            (mir "MirFlowVerification")
            [ "verifyWellFormed"
              "verifyWellFormed/invokeValues"
              "verifyWellFormed/verifyFormWithMode"
              "verifyWellFormed/verifyStorageCreate"
              "verifyWellFormed/simulate"
              "verifyWellFormed/simulate/checkInstruction"
              "verifyWellFormed/simulate/checkInstruction/aggregateStoreAuthority"
              "verifyWellFormed/simulate/verifyControlledExit"
              "verifyWellFormed/simulate/checkTerminator" ]
        @ oversizedIn (binding "FunctionSummaries") [ "bodyEffectFactsCore/expressionFacts"; "analyzeTake" ]
        @ oversizedIn
            (binding "BodyBinding")
            [ "prepareDefinition"
              "prepareDefinition/prepareOrdinary"
              "prepareDefinition/prepareOrdinary/tryBindConstant"
              "prepareDefinition/prepareOrdinary/discoveryQueries"
              "prepareDefinition/prepareOrdinary/bindPattern"
              "prepareDefinition/prepareOrdinary/bindRepeatedCallback"
              "prepareDefinition/prepareOrdinary/bindRepeatedCallback/inferCaptures"
              "prepareDefinition/prepareOrdinary/bindCondition"
              "prepareDefinition/prepareOrdinary/bindPlace"
              "prepareDefinition/prepareOrdinary/bindBinary"
              "prepareDefinition/prepareOrdinary/bindRangeMember"
              "prepareDefinition/prepareOrdinary/bindSlice"
              "prepareDefinition/prepareOrdinary/bindExpressionCore"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/resolveConstructionType"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindArgumentsWithConstraints"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindArgumentsWithConstraints/bindArgumentCore"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindArgumentsWithConstraints/bindArgumentCore/bind"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindArgumentsWithConstraints/bindImplicit"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindRetainedCall"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindOrdinaryInferredCall"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/bindSelectedInterfaceCall"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/tryBindCompilerKnownReceiverMethod"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/tryBindCompilerKnownReceiverMethod/integerNamed"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/tryBindCompilerKnownReceiverMethod/flagsMember"
              "prepareDefinition/prepareOrdinary/bindExpressionCore/boundSubject"
              "prepareDefinition/prepareOrdinary/bindOrdinaryTransferInto"
              "prepareDefinition/prepareOrdinary/bindStatement" ]
        @ oversizedIn
            (binding "ClosureBinding")
            [ "rewriteCapturedLocals/rewrite"
              "rewriteCapturedLocals/rewrite/kind"
              "propagateFailure"
              "propagateFailure/propagateReturnedFailure"
              "propagateFailure/propagateReturnedFailure/kind" ]
        @ oversizedIn (hir "HirModel") [ "unaryEffect" ]
        @ oversizedIn
            (hir "HirOwnershipVerification")
            [ "ownershipExpressionCoreWithFacts"
              "verifyCleanupExpressionCoreWithFacts"
              "verifyCleanupStatementsWithFacts/next"
              "verifyOwnershipStatementsWithFacts"
              "verifyOwnershipStatementsWithFacts/next" ]
        @ oversizedIn
            (mir "MirCleanupVerification")
            [ "verifyCleanupFlow"
              "verifyCleanupFlow/drain"
              "invalidTransferPlacement"
              "invalidTransferPlacement/invalidTransferPlacement"
              "invalidTransferPlacement/invalidTransferPlacement/invalid" ]
        @ oversizedIn (mir "MirDeferPlan") [ "rewriteTerminator" ]
        @ oversizedIn (mir "MirValueVerification") [ "verifyValue"; "verifyValue/verify" ]
        @ oversizedIn
            (mir "MirTransforms")
            [ "interfaceRewriter"
              "interfaceRewriter/value"
              "interfaceRewriter/terminator"
              "instantiateWithWork"
              "instantiateWithWork/instantiated"
              "primitiveWithWork"
              "primitiveWithWork/expandDefers"
              "primitiveWithWork/expandDefers/canonicalRollbackOrigins"
              "primitiveWithWork/expandDefers/rewriteValue"
              "primitiveWithWork/addReclaims" ]
        @ oversizedIn
            (mir "MirContracts")
            [ "invalidGenericMetadata"
              "invalidGenericMetadata/validRecipe"
              "invalidGenericMetadata/invalidTypeIdentities"
              "invalidGenericMetadata/invalidTypeIdentities/expectedIdentityCount"
              "invalidGenericMetadata/invalidGenerativeTemplate"
              "invalidGenericMetadata/invalidGenerativeCapture"
              "invalidConformanceTarget"
              "invalidConformanceTarget/invalidSpecializedTarget"
              "hiddenMetadata"
              "hiddenMetadata/invalidOpaqueMetadata"
              "hiddenMetadata/invalidOpaquePackOrigins"
              "invalidInterfaceMetadata"
              "invalidInterfaceMetadata/scalarConst"
              "invalidInterfaceMetadata/invalidInterfaceMetadata"
              "invalidInterfaceMetadata/invalidInterfaceMetadata/invalidImplementationPrerequisites"
              "invalidInterfaceMetadata/bindingFailure"
              "structuralMetadata/closureEnvironmentOwners"
              "verifyProgramMetadata" ]
        @ oversizedIn
            (mir "MirCallContracts")
            [ "analyze"
              "analyze/analyzeTakeDisposition"
              "analyze/analyzeTakeDisposition/analyzeValue"
              "analyze/analyzeTakeDisposition/terminator"
              "analyze/invalidTakeDispositions"
              "analyze/summaryCalls"
              "analyze/cleanupFunctionSafeCore"
              "analyze/functionExitSafeCore"
              "analyze/effectFunctionSafeCore"
              "analyze/functionNonBlockingCore" ]
        @ oversizedIn
            (mir "Provenance")
            [ "verifyFunction"
              "verifyFunction/factFor"
              "verifyFunction/validateReconstruction" ]
        @ oversizedIn
            (mir "MirAuthority")
            [ "captureEventEffectAuthority"
              "captureEventEffectAuthority/concurrencySignatureRows"
              "verifyEventEffectAuthority" ]
        @ oversizedIn
            (mir "MirMaterialization")
            [ "createSubstitutionCatalog"
              "substituteWithCatalog"
              "substituteWithCatalog/substitute"
              "materializeApplicationsWithWork"
              "materializeApplicationsWithWork/builtin"
              "internConcreteConformanceMethods"
              "materializeFunctionsWithWork"
              "materializeFunctionsWithWork/tryMaterialize"
              "materializeFunctionsWithWork/tryMaterialize/value"
              "materializeFunctionsWithWork/tryMaterialize/value/kind"
              "materializeFunctionsWithWork/tryMaterialize/value/kind/cleanup"
              "materializeFunctionsWithWork/tryMaterialize/instruction"
              "materializeFunctionsWithWork/tryMaterialize/terminator"
              "materializeFunctionsWithWork/tryMaterialize/materialized"
              "materializeFunctionsWithWork/speculateMaterialize" ]
