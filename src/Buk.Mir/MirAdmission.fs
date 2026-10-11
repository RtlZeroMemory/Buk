// What this file is:
// MirAdmission is the sole construction owner for the five accepted MIR phases.
// What it does:
// Checks source and output authority around raw workers, and exposes read-only
// accepted values plus hostile-mutation checks which never publish forged values.
// Why and how:
// The signature hides both representations from every later compilation unit.
// Initial SemanticGeneric is trusted VerifiedHir lowering; its admission performs
// the first full MIR check. The verification policy is an explicit parameter of every
// transition (decision VC1 as amended by ruling R70, amending WB3): Production verifies
// SemanticGeneric (authority, refinement, structure, borrow, flow, cleanup and P6 contract
// states), plus at Specialized the functions Selectable at SemanticGeneric that specialization
// resolved Suspending (R63, R68), and trusts the admitted transforms otherwise; Paranoid also
// verifies the Instantiated, Specialized, Primitive and CodegenReady bodies, fresh, with their
// exact phase and authority, plus P6 re-derivation (VC1-R); Shadow runs Production's route and
// those checks, recording their rejections. Verification is a pure predicate, so a transition
// verifies only the body it produces and never re-verifies its sealed input. Only
// SemanticGeneric admission reuses the previous candidate's certificates (never under
// Paranoid). Each transition retains the original sealed authority
// except for the exact metadata established by its existing phase producer. A rejected
// transition returns MirRejection: the borrow solver and the async planner classify their
// own rejections as source violations with located witnesses; every other failure is an
// invariant violation.
// Each immutable sealed root owns one lazy complete authority/body fingerprint;
// raw hostile admission still hashes its input independently before and after forging.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

// The SemanticGeneric admission products a retained session hands to its next candidate: the
// borrow and flow certificates of the admitted functions and the lowered bodies. Bounded,
// immutable and detached from queries, source sessions and mutable catalogs; their production
// owners recheck current inputs after fresh binding, and this value grants no phase authority.
// Only SemanticGeneric admission has them: the later phases are verified in Paranoid and Shadow
// only, and fresh (decision VC1).
type MirReuseFacts =
    private | MirReuseFacts of
        BorrowCertificates option *
        MirFlowVerification.FlowCertificates option *
        MirLowering.LoweredBodies option

type private MirPhaseFacts =
    { Structures: MirFunction -> MirFunctionStructure
      SourceMetadata: UncheckedMir -> MirContracts.SourceMetadata
      // The previous candidate's facts (ignored under Paranoid).
      Previous: MirReuseFacts option
      // Whether SemanticGeneric admission retains its facts for the next candidate.
      Retain: bool
      // The retained facts: set by SemanticGeneric admission, carried by the later phases.
      Completed: MirReuseFacts option
      PendingLowering: MirLowering.LoweredBodies option
      ReuseCounts: (string * int64) list
      // The rejections a Shadow transition recorded while producing this body (check, rejection).
      ShadowRejections: (string * MirRejection) list
      // The work of the transition that produced this body, by function (PERF-IDENTITY-001
      // T4.5); never part of the fingerprint.
      WorkTrace: MirWorkTrace }

type MirBody<'phase> =
    private | MirBody of BuiltinTypes * EventEffectAuthority * UncheckedMir * MirPhaseFacts * Lazy<ContentHash>

/// In Production, a VerifiedCodegenReady body was produced by admitted transforms from a verified
/// SemanticGeneric body, with the functions Selectable at SemanticGeneric that resolved Suspending
/// also verified at Specialized (decision VC1, rulings R63, R68, R70); in Paranoid every phase's
/// verifier also accepted it (Shadow records their rejections).
type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState>

module internal MirAdmission =
    let private bodyFingerprint (body: UncheckedMir) = StructuralFingerprint.ofValue body

    // Facts contain lineage callbacks, so the digest belongs to this sealed root,
    // not a facts record copied into the next phase. Preserve the canonical pair.
    let private createBody (builtins, authority, body, facts) : MirBody<'phase> =
        MirBody(builtins, authority, body, facts, lazy (StructuralFingerprint.ofValue (authority, body)))

    // A transition's body with the work trace of the transition that produced it.
    let private withWorkTrace trace (MirBody(builtins, authority, body, facts, digest): MirBody<'phase>) =
        MirBody(builtins, authority, body, { facts with WorkTrace = trace }, digest)

    // One transition under `work`: its result with the transition's work trace.
    let private transition work (step: MirWorkRecorder -> Result<MirBody<'phase>, 'error>) =
        let result, trace = MirWork.phase work step
        result |> Result.map (withWorkTrace trace)

    // A function's verification as its own work segment (T4.5, ruling R53).
    let private functionSegment recorder functionId verify =
        MirWork.segment recorder (FunctionWork functionId) verify

    // Verification outside a transition's recorder (contract tables, forged inputs, explanations).
    let private unsegmented (_: FunctionId) (verify: unit -> Result<unit, MirRejection>) = verify ()

    // SemanticGeneric admission's reuse: the previous candidate's certificates under Production
    // and Shadow; none under Paranoid, which verifies fresh (decision VC1).
    let private genericReuse policy facts =
        match policy with
        | Paranoid -> None, None
        | Production
        | Shadow _ ->
            let borrows =
                facts.Previous |> Option.bind (fun (MirReuseFacts(borrows, _, _)) -> borrows)

            let flows =
                facts.Previous |> Option.bind (fun (MirReuseFacts(_, flows, _)) -> flows)

            Some(MirBorrow.borrowReuseFrom (Option.toList borrows)),
            (if facts.Retain then
                 Some(MirFlowVerification.flowReuse flows)
             else
                 None)

    let private flowCounts reuse =
        reuse
        |> Option.map MirFlowVerification.flowReuseCounts
        |> Option.defaultValue []

    let private completedGeneric reuse flow facts =
        { facts with
            Completed =
                if facts.Retain then
                    Some(
                        MirReuseFacts(
                            reuse |> Option.bind MirBorrow.borrowCertificates,
                            flow |> Option.bind MirFlowVerification.flowCertificates,
                            facts.PendingLowering
                        )
                    )
                else
                    None
            PendingLowering = None
            ReuseCounts =
                (reuse |> Option.map MirBorrow.borrowReuseCounts |> Option.defaultValue [])
                @ flowCounts flow }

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

    // P6 at SemanticGeneric in every policy: contract-state coverage, no Unavailable access
    // contract, imported capsule templates' contracts cover their bodies (MIR062). It runs after
    // the structural verifier, because inference presumes a well-formed body.
    let private verifyContractStates checkWork builtins (authority: EventEffectAuthority) (verified: UncheckedMir) =
        MirSummaryScheduler.verifyContractStatesWithWork checkWork builtins authority.ContractStates verified
        |> Result.map (fun () -> verified)
        |> Result.mapError InvariantViolation

    // P6's re-derivation (decision VC1-R): every Verified contract this compile produced equals
    // its body's re-derivation (MIR062). A check Production skips.
    let private verifyRederivation verifyWork builtins (authority: EventEffectAuthority) (verified: UncheckedMir) =
        MirSummaryScheduler.verifyRederivationWithWork verifyWork builtins authority.ContractStates verified
        |> Result.map (fun () -> verified)
        |> Result.mapError InvariantViolation

    // A check Production skips (decision VC1, ruling R70): the Instantiated verifier, the
    // Specialized verifier outside the resolved-Suspending functions, the Primitive or
    // CodegenReady verifier, or P6 re-derivation.
    // Paranoid runs it and rejects; Shadow runs it, records its rejection and continues with the
    // unverified body (PERF-VERIFY-001 T3.1). Its work is charged to `verify` (verify-work).
    // Under Shadow a verifier exception is a finding too (recorded, or failing under assert), so
    // Production's outcome survives it; cancellation and work capacity are request outcomes and
    // propagate.
    let skippedCheck policy (check: string) (verify: unit -> Result<'body, MirRejection>) (unverified: 'body) =
        match policy with
        | Production -> Ok(unverified, [])
        | Paranoid -> verify () |> Result.map (fun verified -> verified, [])
        | Shadow _ ->
            let outcome =
                try
                    verify ()
                with
                | :? System.OperationCanceledException -> reraise ()
                | error when QueryWork.isCapacityExceeded error -> reraise ()
                | error -> Error(InvariantViolation $"verifier exception in {check}: {error.Message}")

            match outcome with
            | Ok verified -> Ok(verified, [])
            | Error rejection -> Ok(unverified, [ check, rejection ])

    let private verifyScopedCore
        (scope: Set<FunctionId> option)
        structureFor
        sourceMetadataFor
        borrowReuse
        flowReuse
        checkWork
        segment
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
            MirVerification.verifyScopedWithStructures
                scope
                structureFor
                sourceMetadataFor
                borrowReuse
                flowReuse
                checkWork
                segment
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
        |> Result.bind (fun verified ->
            if phase = SemanticGeneric then
                verifyContractStates checkWork builtins authority verified
            else
                Ok verified)

    let private verifyCore
        structureFor
        sourceMetadataFor
        borrowReuse
        flowReuse
        checkWork
        segment
        phase
        builtins
        authority
        body
        =
        verifyScopedCore
            None
            structureFor
            sourceMetadataFor
            borrowReuse
            flowReuse
            checkWork
            segment
            phase
            builtins
            authority
            body

    // A phase's whole verification, fresh: what a later phase's skipped check and every
    // forged-input entry run.
    let private verifyFresh structureFor sourceMetadataFor verifyWork segment phase builtins authority body =
        verifyCore structureFor sourceMetadataFor None None verifyWork segment phase builtins authority body
        |> Result.bind (fun verified ->
            if phase = SemanticGeneric then
                verifyRederivation verifyWork builtins authority verified
            else
                Ok verified)

    // The Specialized verifier as Production keeps it (rulings R63, R68, R70): every policy
    // verifies `scope`, the functions Selectable at SemanticGeneric that specialization resolved
    // Suspending, fresh as the compilation's own work (`checkWork`, mir-work); their suspension
    // facts first exist there. The functions outside it are a check Production skips (Paranoid
    // verifies the whole body fresh, Shadow records what it rejects; `verifyWork`). The scope
    // filters only the per-function loop; body-wide checks run with it. An empty scope verifies
    // nothing in Production.
    let private verifyRewritten
        policy
        (check: string)
        facts
        verifyWork
        checkWork
        segment
        phase
        builtins
        authority
        (body, scope: Set<FunctionId>)
        =
        (if not scope.IsEmpty then
             verifyScopedCore
                 (Some scope)
                 facts.Structures
                 facts.SourceMetadata
                 None
                 None
                 checkWork
                 segment
                 phase
                 builtins
                 authority
                 body
         else
             Ok body)
        |> Result.bind (fun verified ->
            skippedCheck
                policy
                check
                (fun () ->
                    verifyFresh facts.Structures facts.SourceMetadata verifyWork segment phase builtins authority body)
                verified)

    // Facts of a SemanticGeneric body whose re-derivation Shadow recorded: nothing is retained.
    let private uncertified rejections facts =
        if List.isEmpty rejections then
            facts
        else
            { facts with Completed = None }

    /// Lowers verified HIR and produces its body-derived contracts (P3, P3b, P3c and P5:
    /// the summary scheduler is their one producer, decision BA6); the authority keeps each
    /// contract's state for P6.
    let private lowerWithFacts (work: MirWork) previous retain builtins verifiedHir : MirBody<SemanticGenericState> =
        let previousLowering =
            previous |> Option.bind (fun (MirReuseFacts(_, _, lowered)) -> lowered)

        let lowerAndInfer recorder =
            let lowered, pending, counts =
                MirLowering.lowerWithReuseWithWork recorder previousLowering retain builtins verifiedHir

            // Contract inference is one program segment until it runs per SCC (T4.11(a)).
            let produced =
                MirWork.segment recorder (ProgramWork "contracts") (fun () ->
                    MirSummaryScheduler.produceWithWork work.Check builtins lowered)

            createBody (
                builtins,
                MirAuthority.captureEventEffectAuthority builtins produced.States produced.Body,
                produced.Body,
                { Structures = MirFacts.functionStructures ()
                  SourceMetadata = MirContracts.sourceMetadata ()
                  Previous = previous
                  Retain = retain
                  Completed = None
                  PendingLowering = pending
                  ReuseCounts = counts @ produced.Counts
                  ShadowRejections = []
                  WorkTrace = MirWork.empty }
            )

        let body, trace = MirWork.phase work lowerAndInfer
        withWorkTrace trace body

    let lowerWithWork work builtins verifiedHir =
        lowerWithFacts work None false builtins verifiedHir

    let lower builtins verifiedHir =
        lowerWithWork (MirWork.unmetered ignore ignore) builtins verifiedHir

    /// Lowering that retains its products for the next candidate and reuses the previous
    /// candidate's, except under Paranoid, which lowers and verifies fresh (decision VC1).
    let lowerWithReuseWithWork policy work previous builtins verifiedHir =
        let previous =
            match policy with
            | Paranoid -> None
            | Production
            | Shadow _ -> previous

        lowerWithFacts work previous true builtins verifiedHir

    let lowerWithReuse policy previous builtins verifiedHir =
        lowerWithReuseWithWork policy (MirWork.unmetered ignore ignore) previous builtins verifiedHir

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
    /// so it never publishes a contract that verification rejects (P6, P8). Re-derivation runs
    /// under Paranoid; Shadow follows Production here (it has no driver to record to; a build
    /// re-derives the same contracts at instantiation).
    let verifiedContracts
        policy
        (MirBody(builtins, authority, body, facts, _) as generic: MirBody<SemanticGenericState>)
        =
        verifyCore
            facts.Structures
            facts.SourceMetadata
            None
            None
            ignore
            unsegmented
            SemanticGeneric
            builtins
            authority
            body
        |> Result.bind (fun verified ->
            match policy with
            | Paranoid -> verifyRederivation ignore builtins authority verified
            | Production
            | Shadow _ -> Ok verified)
        |> Result.map (fun _ -> contracts generic)

    /// The contract table after P6's contract checks alone (state coverage, re-derivation under
    /// Paranoid, SEM201, SEM356, SEM359), for a session's public view of a module whose bodies may
    /// still hold loan errors (explanation, API comparison): it publishes nothing, and a stated
    /// contract is shown as its source states it.
    let checkedContracts policy (MirBody(builtins, authority, body, _, _) as generic: MirBody<SemanticGenericState>) =
        MirAuthority.verifyEventEffectAuthority authority body
        |> Result.mapError InvariantViolation
        |> Result.bind (verifyContractStates ignore builtins authority)
        |> Result.bind (fun verified ->
            match policy with
            | Paranoid -> verifyRederivation ignore builtins authority verified
            | Production
            | Shadow _ -> Ok verified)
        |> Result.bind (verifyRefinement builtins authority)
        |> Result.map (fun _ -> contracts generic)

    let instantiateWithWork
        policy
        (work: MirWork)
        (MirBody(builtins, authority, body, facts, _): MirBody<SemanticGenericState>)
        : Result<MirBody<InstantiatedState>, MirRejection> =
        let reuse, flow = genericReuse policy facts
        let loweringCounts = facts.ReuseCounts

        transition work (fun recorder ->
            let segment = functionSegment recorder

            verifyCore
                facts.Structures
                facts.SourceMetadata
                reuse
                flow
                work.Check
                segment
                SemanticGeneric
                builtins
                authority
                body
            |> Result.bind (fun _ ->
                skippedCheck
                    policy
                    "SemanticGeneric-derivation"
                    (fun () -> verifyRederivation work.CheckVerify builtins authority body)
                    body)
            |> Result.bind (fun (_, derivationRejections) ->
                let facts = completedGeneric reuse flow facts |> uncertified derivationRejections

                MirWork.segment recorder (ProgramWork "instantiate") (fun () ->
                    MirTransforms.instantiateWithWork work.Check builtins body)
                |> Result.mapError InvariantViolation
                |> Result.bind (fun instantiated ->
                    let authority = MirAuthority.afterInstantiation authority instantiated

                    // Production verifies MIR once, at SemanticGeneric (VC1, ruling R70).
                    skippedCheck
                        policy
                        "Instantiated"
                        (fun () ->
                            verifyFresh
                                facts.Structures
                                facts.SourceMetadata
                                work.CheckVerify
                                segment
                                Instantiated
                                builtins
                                authority
                                instantiated)
                        instantiated
                    |> Result.map (fun (verified, instantiatedRejections) ->
                        createBody (
                            builtins,
                            authority,
                            verified,
                            { facts with
                                ReuseCounts =
                                    loweringCounts
                                    @ (facts.ReuseCounts
                                       |> List.map (fun (name, amount) -> "generic-" + name, amount))
                                ShadowRejections = derivationRejections @ instantiatedRejections }
                        )))))

    let instantiate body =
        instantiateWithWork Paranoid (MirWork.unmetered ignore ignore) body

    let private prepareSpecializationWithWork
        checkWork
        (MirBody(builtins, authority, body, facts, _): MirBody<InstantiatedState>)
        =
        checkWork ()

        MirTransforms.prepareSpecializationWithWork checkWork builtins body
        |> Result.mapError InvariantViolation
        |> Result.map (fun ((candidate, conflicts), resolvedSuspending) ->
            builtins, authority, candidate, resolvedSuspending, conflicts, facts)

    let specializeWithWork policy (work: MirWork) body : Result<MirBody<SpecializedState>, MirRejection> =
        transition work (fun recorder ->
            MirWork.segment recorder (ProgramWork "specialize") (fun () ->
                prepareSpecializationWithWork work.Check body)
            |> Result.bind (fun (builtins, authority, specialized, resolvedSuspending, conflicts, facts) ->
                let authority = MirAuthority.afterInstantiation authority specialized

                // A value live across a suspension is the source program's error; the async planner's
                // conflicts are the witnesses of that classification. It is the transform's own output,
                // so every policy reports it (ruling R38).
                match conflicts with
                | (_, problem) :: _ ->
                    Error(
                        BorrowDiagnostics.rejection
                            problem
                            { Borrows = []
                              Suspensions = conflicts |> List.map fst
                              Rules = [] }
                    )
                | [] ->
                    // Functions Selectable at SemanticGeneric took no suspension demands there; the
                    // ones specialization resolved Suspending are verified here in every policy (R63).
                    verifyRewritten
                        policy
                        "Specialized"
                        facts
                        work.CheckVerify
                        work.Check
                        (functionSegment recorder)
                        Specialized
                        builtins
                        authority
                        (specialized, resolvedSuspending)
                    |> Result.map (fun (verified, rejections) ->
                        createBody (
                            builtins,
                            authority,
                            verified,
                            { facts with
                                ReuseCounts = []
                                ShadowRejections = rejections }
                        ))))

    let specialize body =
        specializeWithWork Paranoid (MirWork.unmetered ignore ignore) body

    let primitiveWithWork
        policy
        (work: MirWork)
        (MirBody(builtins, authority, body, facts, _): MirBody<SpecializedState>)
        : Result<MirBody<PrimitiveState>, MirRejection> =
        transition work (fun recorder ->
            MirWork.segment recorder (ProgramWork "primitive") (fun () ->
                work.Check()
                MirTransforms.primitiveWithWork work.Check builtins body)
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

                skippedCheck
                    policy
                    "Primitive"
                    (fun () ->
                        verifyFresh
                            facts.Structures
                            facts.SourceMetadata
                            work.CheckVerify
                            (functionSegment recorder)
                            Primitive
                            builtins
                            authority
                            primitive
                        |> Result.mapError relocated)
                    primitive
                |> Result.map (fun (verified, rejections) ->
                    createBody (
                        builtins,
                        authority,
                        verified,
                        { facts with
                            ReuseCounts = []
                            ShadowRejections = rejections }
                    ))))

    let primitive body =
        primitiveWithWork Paranoid (MirWork.unmetered ignore ignore) body

    let codegenReadyWithWork
        policy
        (work: MirWork)
        (MirBody(builtins, authority, body, facts, _): MirBody<PrimitiveState>)
        =
        let ready, trace =
            MirWork.phase work (fun recorder ->
                let ready =
                    MirWork.segment recorder (ProgramWork "codegen-ready") (fun () ->
                        work.Check()
                        MirTransforms.codegenReadyWithWork work.Check body)

                skippedCheck
                    policy
                    "CodegenReady"
                    (fun () ->
                        verifyFresh
                            facts.Structures
                            facts.SourceMetadata
                            work.CheckVerify
                            (functionSegment recorder)
                            CodegenReady
                            builtins
                            authority
                            ready)
                    ready)

        ready
        |> Result.map (fun (verified, rejections) ->
            VerifiedCodegenReady(
                createBody (
                    builtins,
                    authority,
                    verified,
                    { facts with
                        ReuseCounts = []
                        ShadowRejections = rejections
                        WorkTrace = trace }
                )
            ))

    let codegenReady body =
        codegenReadyWithWork Paranoid (MirWork.unmetered ignore ignore) body

    let value (VerifiedCodegenReady(MirBody(_, _, body, _, _))) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _, _, _, _))) = builtins
    let nativeThreadTemplates (VerifiedCodegenReady(MirBody(_, authority, _, _, _))) = authority.NativeThreadTemplates
    let reuseCounts (MirBody(_, _, _, facts, _)) = facts.ReuseCounts
    let workTrace (MirBody(_, _, _, facts, _)) = facts.WorkTrace
    let verifiedWorkTrace (VerifiedCodegenReady body) = workTrace body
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

    // Explain-only (`explain execution`; builds never call it), ruling R73: T3.4 and R63 moved the
    // await facts to SemanticGeneric, so SemanticGeneric admission now rejects a crossing that this
    // route used to read from specialization.
    // Every suspension crossing of the source, for explanations: SemanticGeneric's (complete there
    // for every function Suspending at SemanticGeneric, PERF-VERIFY-001 T3.4) and the ones
    // specialization finds (applications and the functions it resolves Suspending, R63, R68).
    // When SemanticGeneric rejects the source for suspension crossings alone, the transforms
    // still take it, as they did before those facts moved to SemanticGeneric, so the report
    // lists the crossings of both phases; any other rejection is the report's outcome.
    let suspensionConflictsWithWork
        policy
        verifyWork
        checkWork
        (MirBody(builtins, authority, source, facts, _) as body)
        =
        let specialized instantiated =
            instantiated
            |> Result.bind (prepareSpecializationWithWork checkWork)
            |> Result.map (fun (builtins, authority, prepared, _, crossingProblems, _) ->
                (crossingProblems |> List.map fst)
                @ boundaryConflicts checkWork _.Suspensions builtins authority.ContractStates prepared)

        let conflicts =
            match instantiateWithWork policy (MirWork.unmetered checkWork verifyWork) body with
            | Error(SourceViolation violation) when
                violation.Borrows.IsEmpty
                && violation.Rules.IsEmpty
                && not violation.Suspensions.IsEmpty
                ->
                let semantic =
                    boundaryConflicts checkWork _.Suspensions builtins authority.ContractStates source

                MirTransforms.instantiateWithWork checkWork builtins source
                |> Result.mapError InvariantViolation
                |> Result.map (fun instantiated ->
                    createBody (builtins, MirAuthority.afterInstantiation authority instantiated, instantiated, facts))
                |> specialized
                |> Result.map (fun later -> semantic @ later)
            | instantiated -> specialized instantiated

        conflicts
        |> Result.map (List.distinct >> List.map (BorrowDiagnostics.sourcedSuspensionConflict source))

    let locateSourceViolation (MirBody(_, _, generic, _, _): MirBody<SemanticGenericState>) violation =
        BorrowDiagnostics.locate generic violation

    let tryAdmitUnchecked builtins body =
        MirVerification.verifyUnchecked CodegenReady builtins Map.empty Map.empty body
        |> Result.mapError MirRejection.message
        |> Result.bind (fun _ -> Error "MIR064 unchecked CodegenReady admission requires verified authority")

    // A forged body is verified fresh, with every check of its phase, in every policy.
    let private tryAdmitForged phase forge builtins authority body =
        verifyFresh
            (MirFacts.functionStructures ())
            (MirContracts.sourceMetadata ())
            ignore
            unsegmented
            phase
            builtins
            authority
            (forge body)
        |> Result.mapError MirRejection.message
        |> Result.map ignore

    let tryAdmitSemanticGenericUnchecked
        forge
        (MirBody(builtins, authority, body, _, _): MirBody<SemanticGenericState>)
        =
        tryAdmitForged SemanticGeneric forge builtins authority body

    let tryAdmitInstantiatedUnchecked forge (MirBody(builtins, authority, body, _, _): MirBody<InstantiatedState>) =
        tryAdmitForged Instantiated forge builtins authority body

    let tryAdmitSpecializedUnchecked forge (MirBody(builtins, authority, body, _, _): MirBody<SpecializedState>) =
        tryAdmitForged Specialized forge builtins authority body

    let tryAdmitPrimitiveUnchecked forge (MirBody(builtins, authority, body, _, _): MirBody<PrimitiveState>) =
        tryAdmitForged Primitive forge builtins authority body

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
