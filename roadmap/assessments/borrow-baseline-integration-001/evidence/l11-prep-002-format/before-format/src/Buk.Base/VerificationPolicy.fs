// What this file is:
// VerificationPolicy, the one owner of which MIR verifications a compilation runs (decisions
// VC1, VC1-R and CORPUS1).
// What it does:
// Names the three modes and parses the request setting that selects one: Production (the
// default), Paranoid (every verifier, fresh, plus per-pass LLVM verification) and Shadow,
// which runs Production's route plus every check Production skips and records (ShadowRecord)
// or fails on (ShadowAssert) a rejection that only a skipped check produces.
// Why and how:
// The setting is a request input (BUK_VERIFY) read only by BuildRequest and carried to the MIR
// admission owner as an explicit parameter, so one value decides every phase of one
// compilation and is part of every product key. An unknown setting is an error, never a
// silent default, so a mistyped setting cannot weaken verification.
namespace Buk.Base

/// What a Shadow compilation does with a rejection that only a check Production skips produces.
type ShadowMode =
    /// Record it and report Production's outcome.
    | ShadowRecord
    /// Fail the compilation.
    | ShadowAssert

type VerificationPolicy =
    | Production
    | Paranoid
    | Shadow of ShadowMode

[<RequireQualifiedAccess>]
module VerificationPolicy =
    /// The policy a BUK_VERIFY setting selects: absent or empty is Production; `paranoid`,
    /// `shadow` and `shadow-assert` select the others; any other value is an error.
    let ofSetting (setting: string) =
        match setting with
        | null
        | "" -> Ok Production
        | "paranoid" -> Ok Paranoid
        | "shadow" -> Ok(Shadow ShadowRecord)
        | "shadow-assert" -> Ok(Shadow ShadowAssert)
        | other -> Error $"BUK_VERIFY '{other}' is not one of paranoid, shadow, shadow-assert (absent: production)"

    /// The policy's stable name, used in product keys and records.
    let name =
        function
        | Production -> "production"
        | Paranoid -> "paranoid"
        | Shadow ShadowRecord -> "shadow"
        | Shadow ShadowAssert -> "shadow-assert"

    /// Whether the checks Production skips run (Paranoid and Shadow).
    let runsSkippedChecks =
        function
        | Production -> false
        | Paranoid
        | Shadow _ -> true

    /// Whether LLVM verifies the module after every optimization pass (Paranoid only: it checks
    /// the compiler's passes, not the source program).
    let verifiesEachLlvmPass =
        function
        | Paranoid -> true
        | Production
        | Shadow _ -> false
