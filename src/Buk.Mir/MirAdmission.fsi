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
    val lower: BuiltinTypes -> VerifiedHir -> MirBody<SemanticGenericState>

    val instantiateWithWork:
        (unit -> unit) -> MirBody<SemanticGenericState> -> Result<MirBody<InstantiatedState>, string>

    val instantiate: MirBody<SemanticGenericState> -> Result<MirBody<InstantiatedState>, string>
    val specializeWithWork: (unit -> unit) -> MirBody<InstantiatedState> -> Result<MirBody<SpecializedState>, string>
    val specialize: MirBody<InstantiatedState> -> Result<MirBody<SpecializedState>, string>
    val primitiveWithWork: (unit -> unit) -> MirBody<SpecializedState> -> Result<MirBody<PrimitiveState>, string>
    val primitive: MirBody<SpecializedState> -> Result<MirBody<PrimitiveState>, string>
    val codegenReadyWithWork: (unit -> unit) -> MirBody<PrimitiveState> -> Result<VerifiedCodegenReady, string>
    val codegenReady: MirBody<PrimitiveState> -> Result<VerifiedCodegenReady, string>
    val value: VerifiedCodegenReady -> UncheckedMir
    val builtins: VerifiedCodegenReady -> BuiltinTypes
    val nativeThreadTemplates: VerifiedCodegenReady -> NativeThreadTemplateAuthority
    val fingerprint: MirBody<'phase> -> ContentHash
    val verifiedFingerprint: VerifiedCodegenReady -> ContentHash
    val borrowConflictsWithWork: (unit -> unit) -> MirBody<SemanticGenericState> -> BorrowConflict list
    val borrowConflicts: MirBody<SemanticGenericState> -> BorrowConflict list
    val borrowRelationExplanations: MirBody<SemanticGenericState> -> string list
    val borrowConflictOrigins: MirBody<SemanticGenericState> -> BorrowConflict -> BorrowConflictOrigins

    val suspensionConflictsWithWork:
        (unit -> unit) ->
        MirBody<SemanticGenericState> ->
            Result<(SuspensionConflict * TextRange option * TextRange option) list, string>

    val suspensionConflicts:
        MirBody<SemanticGenericState> -> Result<(SuspensionConflict * TextRange option * TextRange option) list, string>

    val tryAdmitUnchecked: BuiltinTypes -> UncheckedMir -> Result<'value, string>

    val tryAdmitSemanticGenericUnchecked:
        (UncheckedMir -> UncheckedMir) -> MirBody<SemanticGenericState> -> Result<unit, string>

    val tryAdmitInstantiatedUnchecked:
        (UncheckedMir -> UncheckedMir) -> MirBody<InstantiatedState> -> Result<unit, string>

    val tryAdmitCodegenReadyUnchecked: (UncheckedMir -> UncheckedMir) -> VerifiedCodegenReady -> Result<unit, string>
