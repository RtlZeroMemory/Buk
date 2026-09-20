// What this file is:
// The managed result of native backend emission.
// What it does:
// Carries rendered LLVM text and object-file bytes to backend callers.
// Why and how:
// The artifact contains managed data rather than LLVM handles, so callers can retain it after the emission context and module are disposed.
namespace Buk.Backend.Llvm

type BackendArtifact =
    { RawLlvmText: string
      LlvmText: string
      CodegenIdentity: string
      ObjectBytes: byte array }
