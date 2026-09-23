// What this file is:
// MirAdmission is the sole construction owner for the five accepted MIR phases.
// What it does:
// Checks source and output authority around raw workers, and exposes read-only
// accepted values plus hostile-mutation checks which never publish forged values.
// Why and how:
// The signature hides both representations from every later compilation unit.
// Initial SemanticGeneric is trusted VerifiedHir lowering; instantiation performs
// its first full MIR check. Each transition retains the original sealed authority
// except for the exact metadata established by its existing phase producer.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

type MirBody<'phase> = private MirBody of BuiltinTypes * EventEffectAuthority * UncheckedMir
type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState> * ContentHash

module internal MirAdmission =
    let private bodyFingerprint (body: UncheckedMir) =
        ContentHash.ofString (sprintf "%A" body)

    let private verifyWithWork checkWork phase builtins authority body =
        MirAuthority.verifyEventEffectAuthority authority body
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
        : Result<MirBody<InstantiatedState>, string> =
        verifyWithWork checkWork SemanticGeneric builtins authority body
        |> Result.bind (fun _ ->
            MirTransforms.instantiateWithWork checkWork builtins body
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

        verifyWithWork checkWork Instantiated builtins authority body
        |> Result.bind (fun _ ->
            MirTransforms.prepareSpecializationWithWork checkWork builtins body
            |> Result.map (fun (candidate, conflicts) -> builtins, authority, candidate, conflicts))

    let specializeWithWork checkWork body : Result<MirBody<SpecializedState>, string> =
        prepareSpecializationWithWork checkWork body
        |> Result.bind (fun (builtins, authority, specialized, conflicts) ->
            let authority = MirAuthority.afterInstantiation authority specialized

            (match conflicts with
             | (_, problem) :: _ -> Error problem
             | [] -> MirAuthority.verifyEventEffectAuthority authority specialized)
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
        : Result<MirBody<PrimitiveState>, string> =
        checkWork ()

        verifyWithWork checkWork Specialized builtins authority body
        |> Result.bind (fun _ ->
            MirTransforms.primitiveWithWork checkWork builtins body
            |> Result.bind (fun primitive ->
                let authority =
                    { authority with
                        CleanupAuthority = MirAsync.cleanupAuthority primitive.Functions }

                verifyWithWork checkWork Primitive builtins authority primitive
                |> Result.map (fun verified -> MirBody(builtins, authority, verified))))

    let primitive body = primitiveWithWork ignore body

    let codegenReadyWithWork checkWork (MirBody(builtins, authority, body): MirBody<PrimitiveState>) =
        checkWork ()

        verifyWithWork checkWork Primitive builtins authority body
        |> Result.bind (fun _ ->
            let ready = MirTransforms.codegenReadyWithWork checkWork body

            verifyWithWork checkWork CodegenReady builtins authority ready
            |> Result.map (fun verified ->
                VerifiedCodegenReady(MirBody(builtins, authority, verified), bodyFingerprint verified)))

    let codegenReady body = codegenReadyWithWork ignore body
    let value (VerifiedCodegenReady(MirBody(_, _, body), _)) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _, _), _)) = builtins
    let nativeThreadTemplates (VerifiedCodegenReady(MirBody(_, authority, _), _)) = authority.NativeThreadTemplates

    let fingerprint (MirBody(_, authority, body)) =
        ContentHash.ofString (sprintf "%A\n%A" authority body)

    let verifiedFingerprint (VerifiedCodegenReady(MirBody(_, authority, body), _)) =
        ContentHash.ofString (sprintf "%A\n%A" authority body)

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
        boundaryConflicts checkWork fst builtins body

    let borrowConflicts body = borrowConflictsWithWork ignore body

    let borrowRelationExplanations (MirBody(_, _, body): MirBody<SemanticGenericState>) =
        MirBorrow.borrowRelationExplanations body

    let borrowConflictOrigins (MirBody(_, _, body): MirBody<SemanticGenericState>) conflict =
        MirBorrow.borrowConflictOrigins body conflict

    let suspensionConflictsWithWork checkWork (MirBody(_, _, source) as body) =
        instantiateWithWork checkWork body
        |> Result.bind (prepareSpecializationWithWork checkWork)
        |> Result.map (fun (builtins, _, prepared, crossingProblems) ->
            ((crossingProblems |> List.map fst)
             @ boundaryConflicts checkWork snd builtins prepared)
            |> List.distinct
            |> List.map (fun conflict ->
                let _, localOrigin, sourcePoint = MirBorrow.sourceOrigins source conflict.FunctionId
                conflict, localOrigin conflict.Place.Root, sourcePoint true conflict.Location))

    let suspensionConflicts body = suspensionConflictsWithWork ignore body

    let tryAdmitUnchecked builtins body =
        MirVerification.verifyUnchecked CodegenReady builtins Map.empty Map.empty body
        |> Result.bind (fun _ -> Error "MIR064 unchecked CodegenReady admission requires verified authority")

    let tryAdmitSemanticGenericUnchecked forge (MirBody(builtins, authority, body): MirBody<SemanticGenericState>) =
        verifyWithWork ignore SemanticGeneric builtins authority (forge body)
        |> Result.map ignore

    let tryAdmitInstantiatedUnchecked forge (MirBody(builtins, authority, body): MirBody<InstantiatedState>) =
        verifyWithWork ignore Instantiated builtins authority (forge body)
        |> Result.map ignore

    let tryAdmitCodegenReadyUnchecked
        forge
        (VerifiedCodegenReady(MirBody(builtins, authority, body), expectedFingerprint))
        =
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
                |> Result.bind (fun verified ->
                    if bodyFingerprint forged <> expectedFingerprint then
                        Error "MIR064 CodegenReady body differs from authenticated content"
                    else
                        Ok verified))
        |> Result.map ignore
