namespace Buk.Backend.Llvm

module Semantics =
    type TrustedPrimitiveId = Buk.Semantics.TrustedPrimitiveId

type BackendArtifact =
    { LlvmText: string
      ObjectBytes: byte array }
