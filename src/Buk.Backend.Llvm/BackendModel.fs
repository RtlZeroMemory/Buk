// What this file is:
// The managed result of native backend emission.
// What it does:
// Carries object-file bytes and explicitly requested inspection text to backend callers.
// Why and how:
// The artifact contains managed data rather than LLVM handles, so callers can retain it after the emission context and module are disposed.
namespace Buk.Backend.Llvm

type BackendInspection =
    { RawLlvmText: string
      LlvmText: string }

type BackendArtifact =
    { Inspection: BackendInspection option
      // Actual PrintToString calls in this emission; ordinary object production is zero.
      LlvmTextRenderCount: int
      CodegenIdentity: string
      ObjectBytes: byte array }
