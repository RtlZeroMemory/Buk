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
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

type MirBody<'phase> = private MirBody of BuiltinTypes * EventEffectAuthority * UncheckedMir
type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState>

module internal MirAdmission =
    let private bodyFingerprint (body: UncheckedMir) = StructuralFingerprint.ofValue body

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
    let private verifyDerivation phase builtins (authority: EventEffectAuthority) (verified: UncheckedMir) =
        if phase = SemanticGeneric then
            MirSummaryScheduler.verifyVerified builtins authority.ContractStates verified
            |> Result.map (fun () -> verified)
            |> Result.mapError InvariantViolation
        else
            Ok verified

    // P6's contract checks alone, for a view that may hold loan errors (checkedContracts).
    let private verifyContracts builtins (authority: EventEffectAuthority) body =
        MirAuthority.verifyEventEffectAuthority authority body
        |> Result.mapError InvariantViolation
        |> Result.bind (verifyDerivation SemanticGeneric builtins authority)
        |> Result.bind (verifyRefinement builtins authority)

    let private verifyWithWork checkWork phase builtins (authority: EventEffectAuthority) body =
        MirAuthority.verifyEventEffectAuthority authority body
        |> Result.mapError InvariantViolation
        |> Result.bind (fun authenticated ->
            if phase = SemanticGeneric then
                verifyRefinement builtins authority authenticated
            else
                Ok authenticated)
        |> Result.bind (
            MirVerification.verifyUncheckedWithWork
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
        |> Result.bind (verifyDerivation phase builtins authority)

    /// Lowers verified HIR and produces its body-derived contracts (P3, P3b, P3c and P5:
    /// the summary scheduler is their one producer, decision BA6); the authority keeps each
    /// contract's state for P6.
    let lower builtins verifiedHir : MirBody<SemanticGenericState> =
        let produced =
            MirSummaryScheduler.produce builtins (MirLowering.lower builtins verifiedHir)

        MirBody(
            builtins,
            MirAuthority.captureEventEffectAuthority builtins produced.States produced.Body,
            produced.Body
        )

    /// The body-derived contracts projection publishes (P8): each body-bearing function's
    /// and template's relation and access contracts with their states, and each conformance's associated
    /// relations, exactly as the summary scheduler left them. A host reads it only from a
    /// body it has admitted (instantiation verifies SemanticGeneric first); a host that
    /// does not compile the body uses verifiedContracts.
    let contracts (MirBody(_, authority, body): MirBody<SemanticGenericState>) : ContractTable =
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
    let verifiedContracts (MirBody(builtins, authority, body) as generic: MirBody<SemanticGenericState>) =
        verifyWithWork ignore SemanticGeneric builtins authority body
        |> Result.map (fun _ -> contracts generic)

    /// The contract table after P6's contract checks alone (re-derivation, SEM201, SEM356,
    /// SEM359),
    /// for a session's public view of a module whose bodies may still hold loan errors
    /// (explanation, API comparison): it publishes nothing, and a stated contract is shown
    /// as its source states it.
    let checkedContracts (MirBody(builtins, authority, body) as generic: MirBody<SemanticGenericState>) =
        verifyContracts builtins authority body
        |> Result.map (fun _ -> contracts generic)

    let instantiateWithWork
        checkWork
        (MirBody(builtins, authority, body): MirBody<SemanticGenericState>)
        : Result<MirBody<InstantiatedState>, MirRejection> =
        verifyWithWork checkWork SemanticGeneric builtins authority body
        |> Result.bind (fun _ ->
            MirTransforms.instantiateWithWork checkWork builtins body
            |> Result.mapError InvariantViolation
            |> Result.bind (fun instantiated ->
                let authority = MirAuthority.afterInstantiation authority instantiated

                verifyWithWork checkWork Instantiated builtins authority instantiated
                |> Result.map (fun verified -> MirBody(builtins, authority, verified))))

    let instantiate body = instantiateWithWork ignore body

    let private prepareSpecializationWithWork
        checkWork
        (MirBody(builtins, authority, body): MirBody<InstantiatedState>)
        =
        checkWork ()

        MirTransforms.prepareSpecializationWithWork checkWork builtins body
        |> Result.mapError InvariantViolation
        |> Result.map (fun (candidate, conflicts) -> builtins, authority, candidate, conflicts)

    let specializeWithWork checkWork body : Result<MirBody<SpecializedState>, MirRejection> =
        prepareSpecializationWithWork checkWork body
        |> Result.bind (fun (builtins, authority, specialized, conflicts) ->
            let authority = MirAuthority.afterInstantiation authority specialized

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
                MirVerification.verifyUncheckedWithWork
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
            )
            |> Result.map (fun verified -> MirBody(builtins, authority, verified)))

    let specialize body = specializeWithWork ignore body

    let primitiveWithWork
        checkWork
        (MirBody(builtins, authority, body): MirBody<SpecializedState>)
        : Result<MirBody<PrimitiveState>, MirRejection> =
        checkWork ()

        MirTransforms.primitiveWithWork checkWork builtins body
        |> Result.mapError InvariantViolation
        |> Result.bind (fun primitive ->
            let authority =
                { authority with
                    CleanupAuthority = MirAsync.cleanupAuthority primitive.Functions }

            verifyWithWork checkWork Primitive builtins authority primitive
            |> Result.map (fun verified -> MirBody(builtins, authority, verified)))

    let primitive body = primitiveWithWork ignore body

    let codegenReadyWithWork checkWork (MirBody(builtins, authority, body): MirBody<PrimitiveState>) =
        checkWork ()
        let ready = MirTransforms.codegenReadyWithWork checkWork body

        verifyWithWork checkWork CodegenReady builtins authority ready
        |> Result.map (fun verified -> VerifiedCodegenReady(MirBody(builtins, authority, verified)))

    let codegenReady body = codegenReadyWithWork ignore body
    let value (VerifiedCodegenReady(MirBody(_, _, body))) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _, _))) = builtins
    let nativeThreadTemplates (VerifiedCodegenReady(MirBody(_, authority, _))) = authority.NativeThreadTemplates

    let fingerprint (MirBody(_, authority, body)) =
        StructuralFingerprint.ofValue (authority, body)

    let verifiedFingerprint (VerifiedCodegenReady(MirBody(_, authority, body))) =
        StructuralFingerprint.ofValue (authority, body)

    let private boundaryConflicts checkWork select builtins contractStates (body: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        let materializedTypes, _, _ =
            MirMaterialization.materializeApplicationsWithWork checkWork builtins constantFailures false body

        let effectiveTypes = body.Types @ materializedTypes

        let typeDefinitions =
            effectiveTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let materialized, _, _, _ =
            MirMaterialization.materializeFunctionsWithWork checkWork builtins constantFailures false body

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

    let borrowConflictsWithWork checkWork (MirBody(builtins, authority, body): MirBody<SemanticGenericState>) =
        boundaryConflicts checkWork _.Borrows builtins authority.ContractStates body
        |> List.map (BorrowDiagnostics.sourcedBorrowConflict body)

    let borrowRelationExplanations (MirBody(_, _, body): MirBody<SemanticGenericState>) =
        BorrowDiagnostics.borrowRelationExplanations body

    let suspensionConflictsWithWork checkWork (MirBody(_, _, source) as body) =
        instantiateWithWork checkWork body
        |> Result.bind (prepareSpecializationWithWork checkWork)
        |> Result.map (fun (builtins, authority, prepared, crossingProblems) ->
            ((crossingProblems |> List.map fst)
             @ boundaryConflicts checkWork _.Suspensions builtins authority.ContractStates prepared)
            |> List.distinct
            |> List.map (BorrowDiagnostics.sourcedSuspensionConflict source))

    let locateSourceViolation (MirBody(_, _, generic): MirBody<SemanticGenericState>) violation =
        BorrowDiagnostics.locate generic violation

    let tryAdmitUnchecked builtins body =
        MirVerification.verifyUnchecked CodegenReady builtins Map.empty Map.empty body
        |> Result.mapError MirRejection.message
        |> Result.bind (fun _ -> Error "MIR064 unchecked CodegenReady admission requires verified authority")

    let tryAdmitSemanticGenericUnchecked forge (MirBody(builtins, authority, body): MirBody<SemanticGenericState>) =
        verifyWithWork ignore SemanticGeneric builtins authority (forge body)
        |> Result.mapError MirRejection.message
        |> Result.map ignore

    let tryAdmitInstantiatedUnchecked forge (MirBody(builtins, authority, body): MirBody<InstantiatedState>) =
        verifyWithWork ignore Instantiated builtins authority (forge body)
        |> Result.mapError MirRejection.message
        |> Result.map ignore

    // The authenticated content is fingerprinted here, before the forge runs, rather than at
    // admission: nothing else reads it, and a forge that mutates shared bytes in place is still
    // compared against the content it received.
    let tryAdmitCodegenReadyUnchecked forge (VerifiedCodegenReady(MirBody(builtins, authority, body))) =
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
