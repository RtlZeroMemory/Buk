// What this file is:
// The representation boundary for accepted MIR phases.
// What it does:
// Exposes phase transitions and observations while hiding both constructors.
// Why and how:
// Raw workers compile before these abstract types. Later callers can only obtain
// an initial trusted-lowering witness or a checked transition from this owner.
namespace Buk.Mir

open Buk.Base
open Buk.Semantics

type MirBody<'phase>
type VerifiedCodegenReady

module internal MirAdmission =
    /// Lowering whose bodies are MirLowered(function) products of `work`'s families (T4.8).
    val lowerWithWork: MirWork -> BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>
    val lower: BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>

    /// Lowering under a verification policy: Paranoid lowers every body fresh (decision VC1).
    val lowerUnderPolicy: VerificationPolicy -> MirWork -> BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>

    val contracts: MirBody<SemanticGenericState> -> ContractTable

    /// SemanticGeneric admission's contract table; P6 re-derivation runs under Paranoid only.
    val verifiedContracts: VerificationPolicy -> MirBody<SemanticGenericState> -> Result<ContractTable, MirRejection>

    /// P6's contract checks alone; re-derivation runs under Paranoid only.
    val checkedContracts: VerificationPolicy -> MirBody<SemanticGenericState> -> Result<ContractTable, MirRejection>

    /// The transitions under an explicit verification policy (decision VC1) and a request's work
    /// capability (`MirWork`, ruling R52): `CheckVerify` charges the checks Production skips
    /// (`verify-work`), `Check` the compilation's own work (`mir-work`); each transition records its
    /// work trace by function (`workTrace`). Production verifies SemanticGeneric and, at Specialized, the
    /// functions Selectable at SemanticGeneric that specialization resolved Suspending (R63, R68,
    /// R70); Instantiated is verified under Paranoid only. Paranoid runs the whole Instantiated, Specialized,
    /// Primitive and CodegenReady verifiers and P6 re-derivation, fresh; Shadow runs them and
    /// records their rejections. The policy-less forms below are for tests and tools: they verify every phase
    /// (Paranoid) and charge no work.
    val instantiateWithWork:
        VerificationPolicy ->
        MirWork ->
        MirBody<SemanticGenericState> ->
            Result<MirBody<InstantiatedState>, MirRejection>

    val instantiate: MirBody<SemanticGenericState> -> Result<MirBody<InstantiatedState>, MirRejection>

    /// One check Production skips, `check` naming it, over the body `verify` would return: Production
    /// keeps `unverified` unchecked; Paranoid returns `verify`'s outcome; Shadow keeps `unverified` and
    /// records a rejection (a verifier exception other than cancellation or work capacity is recorded as
    /// an invariant rejection). Every later-phase transition and P6 re-derivation go through it; the
    /// mechanism tests call it directly with synthetic checks.
    val skippedCheck:
        VerificationPolicy ->
        string ->
        (unit -> Result<'body, MirRejection>) ->
        'body ->
            Result<'body * (string * MirRejection) list, MirRejection>

    val specializeWithWork:
        VerificationPolicy -> MirWork -> MirBody<InstantiatedState> -> Result<MirBody<SpecializedState>, MirRejection>

    val specialize: MirBody<InstantiatedState> -> Result<MirBody<SpecializedState>, MirRejection>

    val primitiveWithWork:
        VerificationPolicy -> MirWork -> MirBody<SpecializedState> -> Result<MirBody<PrimitiveState>, MirRejection>

    val primitive: MirBody<SpecializedState> -> Result<MirBody<PrimitiveState>, MirRejection>

    /// The ready chain after Primitive: each registered pass (MirPhaseChain), then its Paranoid
    /// verification hook at the pass's phase (decision VC1, rulings R73, R102).
    val codegenReadyWithChain:
        MirChainPass list ->
        VerificationPolicy ->
        MirWork ->
        MirBody<PrimitiveState> ->
            Result<VerifiedCodegenReady, MirRejection>

    val codegenReadyWithWork:
        VerificationPolicy -> MirWork -> MirBody<PrimitiveState> -> Result<VerifiedCodegenReady, MirRejection>

    val codegenReady: MirBody<PrimitiveState> -> Result<VerifiedCodegenReady, MirRejection>
    val value: VerifiedCodegenReady -> UncheckedMir
    val builtins: VerifiedCodegenReady -> BuiltinTypes
    val nativeThreadTemplates: VerifiedCodegenReady -> NativeThreadTemplateAuthority
    val fingerprint: MirBody<'phase> -> ContentHash
    val verifiedFingerprint: VerifiedCodegenReady -> ContentHash
    val declarationFingerprint: MirBody<'phase> -> ContentHash
    val verifiedDeclarationFingerprint: VerifiedCodegenReady -> ContentHash
    val reuseCounts: MirBody<'phase> -> (string * int64) list

    /// The work of the transition that produced this body: its whole trace and its segments by
    /// function and program product, in the transition's canonical order (PERF-IDENTITY-001 T4.5).
    val workTrace: MirBody<'phase> -> MirWorkTrace

    val verifiedWorkTrace: VerifiedCodegenReady -> MirWorkTrace
    val verifiedReuseCounts: VerifiedCodegenReady -> (string * int64) list

    /// The rejections a Shadow transition recorded while producing this body: the check that
    /// rejected (a phase name, or `SemanticGeneric-derivation`) and its rejection.
    val shadowRejections: MirBody<'phase> -> (string * MirRejection) list

    val verifiedShadowRejections: VerifiedCodegenReady -> (string * MirRejection) list

    /// Every rejection of the build's SemanticGeneric admission (instantiateWithWork's verification
    /// and its policy's derivation check) in report order, decision DS1, whose head the build
    /// reports: the one producer of `explain borrow` (EXPLAIN-BORROW-QUERY-001, ruling BP-R97).
    /// Empty when admission accepts.
    val semanticGenericRejectionsWithWork:
        VerificationPolicy -> MirWork -> MirBody<SemanticGenericState> -> MirRejection list

    val borrowRelationExplanations: MirBody<SemanticGenericState> -> string list

    val suspensionConflictsWithWork:
        VerificationPolicy ->
        (unit -> unit) ->
        (unit -> unit) ->
        MirBody<SemanticGenericState> ->
            Result<SourcedSuspensionConflict list, MirRejection>

    /// Locates a source violation of any phase against the SemanticGeneric body it came from.
    val locateSourceViolation: MirBody<SemanticGenericState> -> MirSourceViolation -> LocatedSourceViolation

    val tryAdmitUnchecked: BuiltinTypes -> UncheckedMir -> Result<'value, string>

    val tryAdmitSemanticGenericUnchecked:
        (UncheckedMir -> UncheckedMir) -> MirBody<SemanticGenericState> -> Result<unit, string>

    /// The C12 verifier's MIR090 findings over a SemanticGeneric body the caller transforms
    /// (CO-R144): each is one published result contract that does not cover a body origin.
    val resultOriginsProblems: (UncheckedMir -> UncheckedMir) -> MirBody<SemanticGenericState> -> string list

    val tryAdmitInstantiatedUnchecked:
        (UncheckedMir -> UncheckedMir) -> MirBody<InstantiatedState> -> Result<unit, string>

    val tryAdmitSpecializedUnchecked:
        (UncheckedMir -> UncheckedMir) -> MirBody<SpecializedState> -> Result<unit, string>

    val tryAdmitPrimitiveUnchecked: (UncheckedMir -> UncheckedMir) -> MirBody<PrimitiveState> -> Result<unit, string>

    val tryAdmitCodegenReadyUnchecked: (UncheckedMir -> UncheckedMir) -> VerifiedCodegenReady -> Result<unit, string>
