// What this file is:
// The physical Codegen admission boundary.
// What it does:
// Exposes planner-sealed products and exact raw-plan admission while hiding the constructor.
// Why and how:
// Backend callers retain raw plans for inspection and mutation tests; native
// lifetime owners require the token created by successful planning or exact raw-plan admission.
namespace Buk.Codegen

open Buk.Project
open Buk.Mir

type VerifiedCodegenUnit

[<RequireQualifiedAccess>]
module Abi =
    val plan: TargetIdentity -> VerifiedCodegenReady -> Result<CodegenUnit, string>
    val planVerified: TargetIdentity -> VerifiedCodegenReady -> Result<VerifiedCodegenUnit, string>
    val toolchainIdentity: string -> string
    val internal linkerIdentity: ToolchainObservation -> Buk.Base.ContentHash option
    val loaderProfile: string -> Result<string, string>

    val planForLoaderProfile:
        string ->
        string ->
        TargetIdentity ->
        ToolchainObservation ->
        VerifiedCodegenReady ->
            Result<CodegenUnit, CodegenFailure>

    val planVerifiedForLoaderProfile:
        string ->
        string ->
        TargetIdentity ->
        ToolchainObservation ->
        VerifiedCodegenReady ->
            Result<VerifiedCodegenUnit, CodegenFailure>

    val verify: CodegenUnit -> bool
    val identityForLoaderProfile: string -> string -> TargetIdentity -> ToolchainObservation -> Result<string, string>
    val admit: CodegenUnit -> VerifiedCodegenUnit option
    val value: VerifiedCodegenUnit -> CodegenUnit
