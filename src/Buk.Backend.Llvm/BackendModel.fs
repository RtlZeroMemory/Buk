// What this file is:
// The managed result of native backend emission.
// What it does:
// Carries an admitted ordered immutable object set and explicitly requested inspection text.
// Why and how:
// The artifact contains managed data rather than LLVM handles, so callers can retain it after the emission context and module are disposed.
// A BackendLimitFailure is a refusal that names its own diagnostic (LLVM003: an admitted backend limit or the recursive cleanup backstop), not an invariant break, so the module reports its message unchanged.
namespace Buk.Backend.Llvm

open Buk.Codegen

exception internal BackendLimitFailure of string

type BackendInspection =
    { RawLlvmText: string
      LlvmText: string }

type BackendArtifact =
    { Inspection: BackendInspection option
      // Actual module PrintToString calls, including linked inspection; ordinary emission is zero.
      LlvmTextRenderCount: int
      CodegenIdentity: string
      Objects: NativeObjectSet }
