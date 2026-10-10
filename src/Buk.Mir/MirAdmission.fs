// What this file is:
// MirAdmission is the sole construction owner for the five accepted MIR phases.
// What it does:
// Checks source and output authority around raw workers, and exposes read-only
// accepted values plus hostile-mutation checks which never publish forged values.
// Why and how:
// The signature hides both representations from every later compilation unit.
// Initial SemanticGeneric is trusted VerifiedHir lowering; instantiation performs
// its first full MIR check. Every later sealed MirBody was verified, with its exact
// phase and authority, by the transition that constructed it; verification is a pure
// predicate over those, so a transition verifies only the body it produces and never
// re-verifies its sealed input. Each transition retains the original sealed authority
// except for the exact metadata established by its existing phase producer. A rejected
// transition returns MirRejection: the borrow solver and the async planner classify their
// own rejections as source violations with located witnesses; every other failure is an
// invariant violation.
// Each immutable sealed root owns one lazy complete authority/body fingerprint;
// raw hostile admission still hashes its input independently before and after forging.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

// Bounded immutable lowering products and admitted function proofs, detached from
// queries, source sessions and mutable catalogs. Their respective production owners
// recheck current inputs after fresh binding; this value grants no phase authority.
type MirReuseFacts =
    private | MirReuseFacts of
        Map<MirPhase, BorrowCertificates> *
        Map<MirPhase, MirFlowVerification.FlowCertificates> *
        MirLowering.LoweredBodies option

type private MirPhaseFacts =
    { Structures: MirFunction -> MirFunctionStructure
      SourceMetadata: UncheckedMir -> MirContracts.SourceMetadata
      BorrowCertificates: BorrowCertificates option
      Previous: MirReuseFacts option
      Completed: MirReuseFacts option
      PendingLowering: MirLowering.LoweredBodies option
      ReuseCounts: (string * int64) list
      // The rejections a Shadow transition recorded while producing this body (check, rejection).
      ShadowRejections: (string * MirRejection) list }

type MirBody<'phase> =
    private | MirBody of BuiltinTypes * EventEffectAuthority * UncheckedMir * MirPhaseFacts * Lazy<ContentHash>

type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState>

module internal MirAdmission =
    let private bodyFingerprint (body: UncheckedMir) = StructuralFingerprint.ofValue body

    // Facts contain lineage callbacks, so the digest belongs to this sealed root,
    // not a facts record copied into the next phase. Preserve the canonical pair.
    let private createBody (builtins, authority, body, facts) : MirBody<'phase> =
        MirBody(builtins, authority, body, facts, lazy (StructuralFingerprint.ofValue (authority, body)))

    let private borrowReuse phase facts =
        let previous =
            facts.Previous
            |> Option.bind (fun (MirReuseFacts(phases, _, _)) -> Map.tryFind phase phases)

        MirBorrow.borrowReuseFrom true (Option.toList facts.BorrowCertificates @ Option.toList previous)

    let private flowReuse phase facts =
        facts.Completed
        |> Option.map (fun _ ->
            facts.Previous
            |> Option.bind (fun (MirReuseFacts(_, phases, _)) -> Map.tryFind phase phases)
            |> MirFlowVerification.flowReuse)

    let private flowCounts reuse =
        reuse
        |> Option.map MirFlowVerification.flowReuseCounts
        |> Option.defaultValue []

    let private completedVerification phase reuse flow facts =
        let certificates = MirBorrow.borrowCertificates reuse
        let flowCertificates = flow |> Option.bind MirFlowVerification.flowCertificates

        let update phase certificates phases =
            match certificates with
            | Some certificates -> Map.add phase certificates phases
            | None -> Map.remove phase phases

        { facts with
            BorrowCertificates = certificates
            Completed =
                facts.Completed
                |> Option.map (fun (MirReuseFacts(borrows, flows, lowered)) ->
                    MirReuseFacts(
                        update phase certificates borrows,
                        update phase flowCertificates flows,
                        (if phase = SemanticGeneric then
                             facts.PendingLowering
                         else
                             lowered)
                    ))
            PendingLowering = None
            ReuseCounts = MirBorrow.borrowReuseCounts reuse @ flowCounts flow }

    // P6's refinement check at SemanticGeneric: a contract that does not refine what its
    // source states is the program's error, which dominates the verifier's invariant for
    // the same refinement.
    let private verifyRefinement builtins (authority: EventEffectAuthority) authenticated =
        match MirSummaryScheduler.refinementViolations builtins authority.ContractStates authenticated with
        | [] -> Ok authenticated
        | rules ->
            Error(
                BorrowDiagnostics.rejection
                    "MIR062 a contract does not refine its stated contract"
                    { Borrows = []
                      Suspensions = []
                      Rules = rules }
            )

    // P6's re-derivation at SemanticGeneric: every Verified contract re-derives from its
    // body (MIR062). It runs after the structural verifier, because inference presumes a
    // well-formed body; an accepted body passes both, so the order only decides which
    // invariant a forged body reports first.
    let private verifyDerivation checkWork phase builtins (authority: EventEffectAuthority) (verified: UncheckedMir) =
        if phase = SemanticGeneric then
            MirSummaryScheduler.verifyVerifiedWithWork checkWork builtins authority.ContractStates verified
            |> Result.map (fun () -> verified)
            |> Result.mapError InvariantViolation
        else
            Ok verified

    // P6's contract checks alone, for a view that may hold loan errors (checkedContracts).
    let private verifyContracts builtins (authority: EventEffectAuthority) body =
        MirAuthority.verifyEventEffectAuthority authority body
        |> Result.mapError InvariantViolation
        |> Result.bind (verifyDerivation ignore SemanticGeneric builtins authority)
        |> Result.bind (verifyRefinement builtins authority)

    let private verifyCore
        structureFor
        sourceMetadataFor
        borrowReuse
        flowReuse
        checkWork
        phase
        builtins
        (authority: EventEffectAuthority)
        body
        =
        MirAuthority.verifyEventEffectAuthority authority body
        |> Result.mapError InvariantViolation
        |> Result.bind (fun authenticated ->
            if phase = SemanticGeneric then
                verifyRefinement builtins authority authenticated
            else
                Ok authenticated)
        |> Result.bind (
            MirVerification.verifyUncheckedWithStructures
                structureFor
                sourceMetadataFor
                borrowReuse
                flowReuse
                checkWork
                phase
                builtins
                authority.ConcurrencyPrimitives
                authority.ConcurrencySignatures
                authority.ImportedOpaqueBodyIds
                authority.OpaqueAccessRows
                authority.ImportedFunctionIds
                authority.FieldProjectionFunctionIds
                authority.OpaqueOwnerRows
                authority.OpaqueOwnedTypes
                authority.SealedTypes
                authority.SealedOwnedTypes
                authority.ContractStates
        )

    let private verifyWithReuse
        structureFor
        sourceMetadataFor
        borrowReuse
        flowReuse
        checkWork
        phase
        builtins
        (authority: EventEffectAuthority)
        body
        =
        verifyCore structureFor sourceMetadataFor borrowReuse flowReuse checkWork phase builtins authority body
        |> Result.bind (verifyDerivation checkWork phase builtins authority)

    // A check after SemanticGeneric admission (a later phase's verifier, P6 re-derivation). Shadow
    // records its rejection and continues with the unverified body (PERF-VERIFY-001 T3.1); the other
    // policies reject.
    let private laterCheck policy check (verify: unit -> Result<UncheckedMir, MirRejection>) unverified =
        match policy, verify () with
        | _, Ok verified -> Ok(verified, [])
        | Shadow _, Error rejection -> Ok(unverified, [ check, rejection ])
        | (Production | Paranoid), Error rejection -> Error rejection

    // Facts of a body whose check was rejected under Shadow: nothing it collected is published.
    let private uncertified rejections facts =
        if List.isEmpty rejections then
            facts
        else
            { facts with
                BorrowCertificates = None
                Completed = None
                PendingLowering = None }

    let private verifyWithWork facts =
        verifyWithReuse facts.Structures facts.SourceMetadata None None

    /// Lowers verified HIR and produces its body-derived contracts (P3, P3b, P3c and P5:
    /// the summary scheduler is their one producer, decision BA6); the authority keeps each
    /// contract's state for P6.
    let private lowerWithFacts checkWork previous retain builtins verifiedHir : MirBody<SemanticGenericState> =
        let previousLowering =
            previous |> Option.bind (fun (MirReuseFacts(_, _, lowered)) -> lowered)

        let lowered, pending, counts =
            MirLowering.lowerWithReuseWithWork checkWork previousLowering retain builtins verifiedHir

        let produced = MirSummaryScheduler.produceWithWork checkWork builtins lowered

        createBody (
            builtins,
            MirAuthority.captureEventEffectAuthority builtins produced.States produced.Body,
            produced.Body,
            { Structures = MirFacts.functionStructures ()
              SourceMetadata = MirContracts.sourceMetadata ()
              BorrowCertificates = None
              Previous = previous
              Completed =
                if retain then
                    Some(MirReuseFacts(Map.empty, Map.empty, None))
                else
                    None
              PendingLowering = pending
              ReuseCounts = counts @ produced.Counts
              ShadowRejections = [] }
        )

    let lowerWithWork checkWork builtins verifiedHir =
        lowerWithFacts checkWork None false builtins verifiedHir

    let lower builtins verifiedHir =
        lowerWithWork ignore builtins verifiedHir

    let lowerWithReuseWithWork checkWork previous builtins verifiedHir =
        lowerWithFacts checkWork previous true builtins verifiedHir

    let lowerWithReuse previous builtins verifiedHir =
        lowerWithReuseWithWork ignore previous builtins verifiedHir

    /// The body-derived contracts projection publishes (P8): each body-bearing function's
    /// and template's relation and access contracts with their states, and each conformance's associated
    /// relations, exactly as the summary scheduler left them. A host reads it only from a
    /// body it has admitted (instantiation verifies SemanticGeneric first); a host that
    /// does not compile the body uses verifiedContracts.
    let contracts (MirBody(_, authority, body, _, _): MirBody<SemanticGenericState>) : ContractTable =
        { Functions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function)
            |> List.choose (fun function' ->
                Map.tryFind function'.FunctionId authority.ContractStates
                |> Option.map (fun states ->
                    function'.FunctionId,
                    { RelationState = states.RelationState
                      Relations = function'.Relations
                      AccessState = states.AccessState
                      AccessSummary = function'.AccessSummary }))
            |> Map.ofList
          Conformances =
            body.Conformances
            |> List.map (fun conformance -> conformance.ConformanceId, conformance.AssociatedRelations)
            |> Map.ofList }

    /// The contract table of a body that passes SemanticGeneric admission: a host that
    /// publishes an interface without compiling the body reads its contracts through this,
    /// so it never publishes a contract that verification rejects (P6, P8).
    let verifiedContracts (MirBody(builtins, authority, body, facts, _) as generic: MirBody<SemanticGenericState>) =
        verifyWithWork facts ignore SemanticGeneric builtins authority body
        |> Result.map (fun _ -> contracts generic)

    /// The contract table after P6's contract checks alone (re-derivation, SEM201, SEM356,
    /// SEM359),
    /// for a session's public view of a module whose bodies may still hold loan errors
    /// (explanation, API comparison): it publishes nothing, and a stated contract is shown
    /// as its source states it.
    let checkedContracts (MirBody(builtins, authority, body, _, _) as generic: MirBody<SemanticGenericState>) =
        verifyContracts builtins authority body
        |> Result.map (fun _ -> contracts generic)

    let instantiateWithWork
        policy
        checkWork
        (MirBody(builtins, authority, body, facts, _): MirBody<SemanticGenericState>)
        : Result<MirBody<InstantiatedState>, MirRejection> =
        let genericReuse = borrowReuse SemanticGeneric facts
        let genericFlow = flowReuse SemanticGeneric facts
        let loweringCounts = facts.ReuseCounts

        verifyCore
            facts.Structures
            facts.SourceMetadata
            (Some genericReuse)
            genericFlow
            checkWork
            SemanticGeneric
            builtins
            authority
            body
        |> Result.bind (fun _ ->
            laterCheck
                policy
                "SemanticGeneric-derivation"
                (fun () -> verifyDerivation checkWork SemanticGeneric builtins authority body)
                body)
        |> Result.bind (fun (_, derivationRejections) ->
            let genericFacts =
                completedVerification SemanticGeneric genericReuse genericFlow facts
                |> uncertified derivationRejections

            MirTransforms.instantiateWithWork checkWork builtins body
            |> Result.mapError InvariantViolation
            |> Result.bind (fun instantiated ->
                let authority = MirAuthority.afterInstantiation authority instantiated
                let reuse = borrowReuse Instantiated genericFacts
                let flow = flowReuse Instantiated genericFacts

                laterCheck
                    policy
                    "Instantiated"
                    (fun () ->
                        verifyWithReuse
                            facts.Structures
                            facts.SourceMetadata
                            (Some reuse)
                            flow
                            checkWork
                            Instantiated
                            builtins
                            authority
                            instantiated)
                    instantiated
                |> Result.map (fun (verified, rejections) ->
                    let facts =
                        completedVerification Instantiated reuse flow genericFacts
                        |> uncertified rejections

                    createBody (
                        builtins,
                        authority,
                        verified,
                        { facts with
                            ReuseCounts =
                                loweringCounts
                                @ ((MirBorrow.borrowReuseCounts genericReuse @ flowCounts genericFlow)
                                   |> List.map (fun (name, amount) -> "generic-" + name, amount))
                                @ facts.ReuseCounts
                            ShadowRejections = derivationRejections @ rejections }
                    ))))

    let instantiate body =
        instantiateWithWork Paranoid ignore body

    let private prepareSpecializationWithWork
        checkWork
        (MirBody(builtins, authority, body, facts, _): MirBody<InstantiatedState>)
        =
        checkWork ()

        MirTransforms.prepareSpecializationWithWork checkWork builtins body
        |> Result.mapError InvariantViolation
        |> Result.map (fun (candidate, conflicts) -> builtins, authority, candidate, conflicts, facts)

    let specializeWithWork policy checkWork body : Result<MirBody<SpecializedState>, MirRejection> =
        prepareSpecializationWithWork checkWork body
        |> Result.bind (fun (builtins, authority, specialized, conflicts, facts) ->
            let authority = MirAuthority.afterInstantiation authority specialized
            let reuse = borrowReuse Specialized facts
            let flow = flowReuse Specialized facts

            laterCheck
                policy
                "Specialized"
                (fun () ->
                    // A value live across a suspension is the source program's error; the async
                    // planner's conflicts are the witnesses of that classification.
                    (match conflicts with
                     | (_, problem) :: _ ->
                         Error(
                             BorrowDiagnostics.rejection
                                 problem
                                 { Borrows = []
                                   Suspensions = conflicts |> List.map fst
                                   Rules = [] }
                         )
                     | [] ->
                         MirAuthority.verifyEventEffectAuthority authority specialized
                         |> Result.mapError InvariantViolation)
                    |> Result.bind (
                        MirVerification.verifyUncheckedWithStructures
                            facts.Structures
                            facts.SourceMetadata
                            (Some reuse)
                            flow
                            checkWork
                            Specialized
                            builtins
                            authority.ConcurrencyPrimitives
                            authority.ConcurrencySignatures
                            authority.ImportedOpaqueBodyIds
                            authority.OpaqueAccessRows
                            authority.ImportedFunctionIds
                            authority.FieldProjectionFunctionIds
                            authority.OpaqueOwnerRows
                            authority.OpaqueOwnedTypes
                            authority.SealedTypes
                            authority.SealedOwnedTypes
                            authority.ContractStates
                    ))
                specialized
            |> Result.map (fun (verified, rejections) ->
                let facts =
                    completedVerification Specialized reuse flow facts |> uncertified rejections

                createBody (
                    builtins,
                    authority,
                    verified,
                    { facts with
                        ShadowRejections = rejections }
                )))

    let specialize body = specializeWithWork Paranoid ignore body

    let primitiveWithWork
        policy
        checkWork
        (MirBody(builtins, authority, body, facts, _): MirBody<SpecializedState>)
        : Result<MirBody<PrimitiveState>, MirRejection> =
        checkWork ()

        MirTransforms.primitiveWithWork checkWork builtins body
        |> Result.mapError InvariantViolation
        |> Result.bind (fun (primitive, origins) ->
            // Source points are keyed by the Specialized layout; MirAsync moved the
            // instructions of suspending functions, so a rejection is located back
            // through the origins it reported.
            let origins =
                origins
                |> List.map (fun (functionId, blockId, index, origin) -> (functionId, blockId, index), origin)
                |> Map.ofList

            let relocate functionId (blockId, index) =
                blockId, Map.tryFind (functionId, blockId, index) origins |> Option.defaultValue index

            let relocated =
                function
                | SourceViolation violation when not origins.IsEmpty ->
                    SourceViolation
                        { violation with
                            Borrows =
                                violation.Borrows
                                |> List.map (fun conflict ->
                                    let relocate = relocate conflict.FunctionId

                                    { conflict with
                                        IssuedLocation = relocate conflict.IssuedLocation
                                        WitnessUseLocation = conflict.WitnessUseLocation |> Option.map relocate
                                        ConflictLocation = relocate conflict.ConflictLocation })
                            Suspensions =
                                violation.Suspensions
                                |> List.map (fun conflict ->
                                    { conflict with
                                        Location = relocate conflict.FunctionId conflict.Location })
                            Rules =
                                violation.Rules
                                |> List.map (fun rule ->
                                    { rule with
                                        Location = rule.Location |> Option.map (relocate rule.FunctionId) }) }
                | rejection -> rejection

            let authority =
                { authority with
                    CleanupAuthority = MirAsync.cleanupAuthority primitive.Functions }

            let reuse = borrowReuse Primitive facts
            let flow = flowReuse Primitive facts

            laterCheck
                policy
                "Primitive"
                (fun () ->
                    verifyWithReuse
                        facts.Structures
                        facts.SourceMetadata
                        (Some reuse)
                        flow
                        checkWork
                        Primitive
                        builtins
                        authority
                        primitive
                    |> Result.mapError relocated)
                primitive
            |> Result.map (fun (verified, rejections) ->
                let facts =
                    completedVerification Primitive reuse flow facts |> uncertified rejections

                createBody (
                    builtins,
                    authority,
                    verified,
                    { facts with
                        ShadowRejections = rejections }
                )))

    let primitive body = primitiveWithWork Paranoid ignore body

    let codegenReadyWithWork policy checkWork (MirBody(builtins, authority, body, facts, _): MirBody<PrimitiveState>) =
        checkWork ()
        let ready = MirTransforms.codegenReadyWithWork checkWork body

        let reuse =
            if facts.Completed.IsSome then
                borrowReuse CodegenReady facts
            else
                MirBorrow.borrowReuse false facts.BorrowCertificates

        let flow = flowReuse CodegenReady facts

        laterCheck
            policy
            "CodegenReady"
            (fun () ->
                verifyWithReuse
                    facts.Structures
                    facts.SourceMetadata
                    (Some reuse)
                    flow
                    checkWork
                    CodegenReady
                    builtins
                    authority
                    ready)
            ready
        |> Result.map (fun (verified, rejections) ->
            let completed =
                completedVerification CodegenReady reuse flow facts |> uncertified rejections

            VerifiedCodegenReady(
                createBody (
                    builtins,
                    authority,
                    verified,
                    { completed with
                        BorrowCertificates = None
                        ShadowRejections = rejections }
                )
            ))

    let codegenReady body =
        codegenReadyWithWork Paranoid ignore body

    let value (VerifiedCodegenReady(MirBody(_, _, body, _, _))) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _, _, _, _))) = builtins
    let nativeThreadTemplates (VerifiedCodegenReady(MirBody(_, authority, _, _, _))) = authority.NativeThreadTemplates
    let reuseCounts (MirBody(_, _, _, facts, _)) = facts.ReuseCounts
    let verifiedReuseCounts (VerifiedCodegenReady body) = reuseCounts body
    let reuseFacts (MirBody(_, _, _, facts, _)) = facts.Completed
    let shadowRejections (MirBody(_, _, _, facts, _)) = facts.ShadowRejections
    let verifiedShadowRejections (VerifiedCodegenReady body) = shadowRejections body
    let verifiedReuseFacts (VerifiedCodegenReady body) = reuseFacts body

    let fingerprint (MirBody(_, _, _, _, digest)) = digest.Value

    let verifiedFingerprint (VerifiedCodegenReady body) = fingerprint body

    let private boundaryConflicts checkWork select builtins contractStates (body: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        let materializedApplications =
            MirMaterialization.materializedApplicationsWithWork checkWork builtins constantFailures false body

        let effectiveTypes = body.Types @ materializedApplications.Types

        let typeDefinitions =
            effectiveTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let materialized, _, _, _ =
            MirMaterialization.materializeFunctionsWithWork
                checkWork
                builtins
                constantFailures
                false
                AllApplications
                (Some materializedApplications)
                body

        let functions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ materialized

        let retirementFacts: MirRetirementFacts =
            { Builtins = builtins
              Definitions = typeDefinitions
              FixedArrays = body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList
              ExactCleanupOwners = MirCleanupVerification.exactCleanupOwners body functions
              CopyBound = MirFacts.copyBoundTypes body }

        let aggregateProjectionStores =
            functions
            |> List.map (fun function' ->
                function'.FunctionId,
                MirCleanupVerification.aggregateProjectionStoreLocations body.Phase retirementFacts function')
            |> Map.ofList

        if constantFailures.Count > 0 then
            invalidOp "admitted MIR lost its normalized constant reconstruction facts"

        MirBorrow.boundaryConflicts
            checkWork
            select
            builtins
            contractStates
            body
            typeDefinitions
            functions
            aggregateProjectionStores

    let borrowConflictsWithWork checkWork (MirBody(builtins, authority, body, _, _): MirBody<SemanticGenericState>) =
        boundaryConflicts checkWork _.Borrows builtins authority.ContractStates body
        |> List.map (BorrowDiagnostics.sourcedBorrowConflict body)

    let borrowRelationExplanations (MirBody(_, _, body, _, _): MirBody<SemanticGenericState>) =
        BorrowDiagnostics.borrowRelationExplanations body

    let suspensionConflictsWithWork policy checkWork (MirBody(_, _, source, _, _) as body) =
        instantiateWithWork policy checkWork body
        |> Result.bind (prepareSpecializationWithWork checkWork)
        |> Result.map (fun (builtins, authority, prepared, crossingProblems, _) ->
            ((crossingProblems |> List.map fst)
             @ boundaryConflicts checkWork _.Suspensions builtins authority.ContractStates prepared)
            |> List.distinct
            |> List.map (BorrowDiagnostics.sourcedSuspensionConflict source))

    let locateSourceViolation (MirBody(_, _, generic, _, _): MirBody<SemanticGenericState>) violation =
        BorrowDiagnostics.locate generic violation

    let tryAdmitUnchecked builtins body =
        MirVerification.verifyUnchecked CodegenReady builtins Map.empty Map.empty body
        |> Result.mapError MirRejection.message
        |> Result.bind (fun _ -> Error "MIR064 unchecked CodegenReady admission requires verified authority")

    let tryAdmitSemanticGenericUnchecked
        forge
        (MirBody(builtins, authority, body, _, _): MirBody<SemanticGenericState>)
        =
        verifyWithReuse
            (MirFacts.functionStructures ())
            (MirContracts.sourceMetadata ())
            None
            None
            ignore
            SemanticGeneric
            builtins
            authority
            (forge body)
        |> Result.mapError MirRejection.message
        |> Result.map ignore

    let tryAdmitInstantiatedUnchecked forge (MirBody(builtins, authority, body, _, _): MirBody<InstantiatedState>) =
        verifyWithReuse
            (MirFacts.functionStructures ())
            (MirContracts.sourceMetadata ())
            None
            None
            ignore
            Instantiated
            builtins
            authority
            (forge body)
        |> Result.mapError MirRejection.message
        |> Result.map ignore

    // This raw body-only comparison is independent of the sealed authority/body digest.
    // Hash before the forge runs so it is compared against the actual content it received.
    let tryAdmitCodegenReadyUnchecked forge (VerifiedCodegenReady(MirBody(builtins, authority, body, _, _))) =
        let expectedFingerprint = bodyFingerprint body
        let forged = forge body

        MirAuthority.verifyEventEffectAuthority authority forged
        |> Result.bind (fun authenticated ->
            if
                MirAuthority.unsafeLocations authority forged
                <> MirAuthority.unsafeLocations authority body
            then
                Error "MIR064 unsafe call site identity differs from authenticated CodegenReady input"
            else
                MirVerification.verifyUnchecked
                    CodegenReady
                    builtins
                    authority.ConcurrencyPrimitives
                    authority.ConcurrencySignatures
                    authenticated
                |> Result.mapError MirRejection.message
                |> Result.bind (fun verified ->
                    if bodyFingerprint forged <> expectedFingerprint then
                        Error "MIR064 CodegenReady body differs from authenticated content"
                    else
                        Ok verified))
        |> Result.map ignore
