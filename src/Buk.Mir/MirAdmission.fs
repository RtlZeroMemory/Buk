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

    let private verifyWithWork checkWork phase builtins authority body =
        MirAuthority.verifyEventEffectAuthority authority body
        |> Result.mapError InvariantViolation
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
        )

    let lower builtins verifiedHir : MirBody<SemanticGenericState> =
        let body = MirLowering.lower builtins verifiedHir
        MirBody(builtins, MirAuthority.captureEventEffectAuthority builtins body, body)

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

    let private boundaryConflicts checkWork select builtins (body: UncheckedMir) =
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

        let applications =
            materialized
            |> MirRelationInference.inferMaterializedRelationsWithWork checkWork builtins typeDefinitions body
            |> Result.defaultWith invalidOp

        let functions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ applications

        if constantFailures.Count > 0 then
            invalidOp "admitted MIR lost its normalized constant reconstruction facts"

        MirBorrow.boundaryConflicts checkWork select builtins body typeDefinitions functions

    let borrowConflictsWithWork checkWork (MirBody(builtins, _, body): MirBody<SemanticGenericState>) =
        boundaryConflicts checkWork _.Borrows builtins body
        |> List.map (BorrowDiagnostics.sourcedBorrowConflict body)

    let borrowRelationExplanations (MirBody(_, _, body): MirBody<SemanticGenericState>) =
        BorrowDiagnostics.borrowRelationExplanations body

    let suspensionConflictsWithWork checkWork (MirBody(_, _, source) as body) =
        instantiateWithWork checkWork body
        |> Result.bind (prepareSpecializationWithWork checkWork)
        |> Result.map (fun (builtins, _, prepared, crossingProblems) ->
            ((crossingProblems |> List.map fst)
             @ boundaryConflicts checkWork _.Suspensions builtins prepared)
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
