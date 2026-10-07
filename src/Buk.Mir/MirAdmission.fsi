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
type MirReuseFacts

module internal MirAdmission =
    val lower: BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>
    val lowerWithReuse: MirReuseFacts option -> BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>
    val lowerWithWork: (unit -> unit) -> BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>

    val lowerWithReuseWithWork:
        (unit -> unit) -> MirReuseFacts option -> BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>

    val contracts: MirBody<SemanticGenericState> -> ContractTable
    val verifiedContracts: MirBody<SemanticGenericState> -> Result<ContractTable, MirRejection>
    val checkedContracts: MirBody<SemanticGenericState> -> Result<ContractTable, MirRejection>

    val instantiateWithWork:
        (unit -> unit) -> MirBody<SemanticGenericState> -> Result<MirBody<InstantiatedState>, MirRejection>

    val instantiate: MirBody<SemanticGenericState> -> Result<MirBody<InstantiatedState>, MirRejection>

    val specializeWithWork:
        (unit -> unit) -> MirBody<InstantiatedState> -> Result<MirBody<SpecializedState>, MirRejection>

    val specialize: MirBody<InstantiatedState> -> Result<MirBody<SpecializedState>, MirRejection>
    val primitiveWithWork: (unit -> unit) -> MirBody<SpecializedState> -> Result<MirBody<PrimitiveState>, MirRejection>
    val primitive: MirBody<SpecializedState> -> Result<MirBody<PrimitiveState>, MirRejection>
    val codegenReadyWithWork: (unit -> unit) -> MirBody<PrimitiveState> -> Result<VerifiedCodegenReady, MirRejection>
    val codegenReady: MirBody<PrimitiveState> -> Result<VerifiedCodegenReady, MirRejection>
    val value: VerifiedCodegenReady -> UncheckedMir
    val builtins: VerifiedCodegenReady -> BuiltinTypes
    val nativeThreadTemplates: VerifiedCodegenReady -> NativeThreadTemplateAuthority
    val fingerprint: MirBody<'phase> -> ContentHash
    val verifiedFingerprint: VerifiedCodegenReady -> ContentHash
    val reuseCounts: MirBody<'phase> -> (string * int64) list
    val verifiedReuseCounts: VerifiedCodegenReady -> (string * int64) list
    val reuseFacts: MirBody<'phase> -> MirReuseFacts option
    val verifiedReuseFacts: VerifiedCodegenReady -> MirReuseFacts option
    val borrowConflictsWithWork: (unit -> unit) -> MirBody<SemanticGenericState> -> SourcedBorrowConflict list
    val borrowRelationExplanations: MirBody<SemanticGenericState> -> string list

    val suspensionConflictsWithWork:
        (unit -> unit) -> MirBody<SemanticGenericState> -> Result<SourcedSuspensionConflict list, MirRejection>

    /// Locates a source violation of any phase against the SemanticGeneric body it came from.
    val locateSourceViolation: MirBody<SemanticGenericState> -> MirSourceViolation -> LocatedSourceViolation

    val tryAdmitUnchecked: BuiltinTypes -> UncheckedMir -> Result<'value, string>

    val tryAdmitSemanticGenericUnchecked:
        (UncheckedMir -> UncheckedMir) -> MirBody<SemanticGenericState> -> Result<unit, string>

    val tryAdmitInstantiatedUnchecked:
        (UncheckedMir -> UncheckedMir) -> MirBody<InstantiatedState> -> Result<unit, string>

    val tryAdmitCodegenReadyUnchecked: (UncheckedMir -> UncheckedMir) -> VerifiedCodegenReady -> Result<unit, string>
