// What this file is:
// The physical Codegen admission boundary.
// What it does:
// Exposes raw planning and exact-plan admission while hiding the accepted constructor.
// Why and how:
// Backend callers retain raw plans for inspection and mutation tests; native
// lifetime owners require the token created by one existing-boundary check.
namespace Buk.Codegen

open Buk.Project
open Buk.Mir

type VerifiedCodegenUnit

[<RequireQualifiedAccess>]
module Abi =
    val plan: TargetIdentity -> VerifiedCodegenReady -> Result<CodegenUnit, string>
    val toolchainIdentity: string -> string
    val loaderProfile: string -> Result<string, string>
    val planWithPolicy: CodegenPolicy -> VerifiedCodegenReady -> Result<CodegenUnit, string>
    val planForLoaderProfile: string -> TargetIdentity -> string -> VerifiedCodegenReady -> Result<CodegenUnit, string>
    val verify: CodegenUnit -> bool
    val admit: CodegenUnit -> VerifiedCodegenUnit option
    val value: VerifiedCodegenUnit -> CodegenUnit
