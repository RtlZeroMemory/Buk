// What this file is:
// The public Codegen plan coordinator and exact-plan admission boundary.
// What it does:
// Composes physical ABI and runtime plans from admitted MIR, then exposes verification and a sealed admitted value.
// Why and how:
// Runtime planning follows successful physical planning and the planner seals its completed product.
// Raw-input admission replans against the recorded target and requires complete equality.
namespace Buk.Codegen

open System
open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Project
open Buk.Mir
open Buk.Semantics

type VerifiedCodegenUnit = private VerifiedCodegenUnit of CodegenUnit

[<RequireQualifiedAccess>]
module Abi =
    let value (VerifiedCodegenUnit unit) = unit

    // The host supplies this identity from the selected linker bytes. The prefix is
    // compiler policy; the hash is an observed input, not a machine allowlist.
    let private admittedToolchainPrefix = "dotnet-10.0.303|llvm-20.1.2|linker:"

    let private isHex value =
        (value >= '0' && value <= '9') || (value >= 'a' && value <= 'f')

    let private validToolchainIdentity (value: string) =
        if
            String.IsNullOrWhiteSpace value
            || not (value.StartsWith(admittedToolchainPrefix, StringComparison.Ordinal))
        then
            false
        else
            let hash = value.Substring admittedToolchainPrefix.Length
            hash.Length = 64 && hash |> Seq.forall isHex

    let toolchainIdentity linkerHash = admittedToolchainPrefix + linkerHash

    let linkerIdentity (observation: ToolchainObservation) =
        let identity = ToolchainObservation.value observation

        if validToolchainIdentity identity then
            ContentHash.tryParse (identity.Substring admittedToolchainPrefix.Length)
        else
            None

    let private baseline target toolchainIdentity =
        { Profile = Baseline
          Target = target
          PassPipeline = None
          TargetCpu = "generic"
          TargetFeatures = ""
          CodegenOptLevel = "default"
          RelocationModel = "default"
          SectionPolicy = "default"
          CodeModel = "default"
          DebugInfo = "none"
          Instrumentation = "none"
          ToolchainIdentity = toolchainIdentity }

    let private policyForLoaderProfile instrumentation loaderProfile target toolchainIdentity =
        if instrumentation <> "none" && instrumentation <> "poison-quarantine-v1" then
            Error $"CGN004 unsupported native instrumentation '{instrumentation}'"
        elif String.IsNullOrWhiteSpace toolchainIdentity then
            Error "CGN001 toolchain identity is empty"
        elif loaderProfile = "release" then
            Ok { baseline target toolchainIdentity with Instrumentation = instrumentation }
        elif loaderProfile = "development" then
            Ok
                { baseline target toolchainIdentity with
                    Profile = Development
                    Instrumentation = instrumentation
                    CodegenOptLevel = "none" }
        elif loaderProfile = "o2" then
            Ok
                { Profile = O2
                  Target = target
                  PassPipeline = Some "default<O2>"
                  TargetCpu = "generic"
                  TargetFeatures = ""
                  CodegenOptLevel = "default"
                  RelocationModel = "default"
                  SectionPolicy = "default"
                  CodeModel = "default"
                  DebugInfo = "none"
                  Instrumentation = instrumentation
                  ToolchainIdentity = toolchainIdentity }
        elif loaderProfile = "o3" then
            Ok
                { Profile = O3
                  Target = target
                  PassPipeline = Some "default<O3>"
                  TargetCpu = "generic"
                  TargetFeatures = ""
                  CodegenOptLevel = "default"
                  RelocationModel = "default"
                  SectionPolicy = "default"
                  CodeModel = "default"
                  DebugInfo = "none"
                  Instrumentation = instrumentation
                  ToolchainIdentity = toolchainIdentity }
        elif loaderProfile = "size" then
            Ok
                { Profile = Size
                  Target = target
                  PassPipeline = Some "default<Os>"
                  TargetCpu = "generic"
                  TargetFeatures = ""
                  CodegenOptLevel = "default"
                  RelocationModel = "default"
                  SectionPolicy = "default"
                  CodeModel = "default"
                  DebugInfo = "none"
                  Instrumentation = instrumentation
                  ToolchainIdentity = toolchainIdentity }
        elif loaderProfile = "size-aggressive" then
            Ok
                { Profile = SizeAggressive
                  Target = target
                  PassPipeline = Some "default<Oz>"
                  TargetCpu = "generic"
                  TargetFeatures = ""
                  CodegenOptLevel = "default"
                  RelocationModel = "default"
                  SectionPolicy = "default"
                  CodeModel = "default"
                  DebugInfo = "none"
                  Instrumentation = instrumentation
                  ToolchainIdentity = toolchainIdentity }
        else
            Error $"CGN002 unsupported compiler profile '{loaderProfile}'"

    let private validPolicy observation policy =
        let stableFields =
            policy.TargetCpu = "generic"
            && policy.TargetFeatures = ""
            && policy.RelocationModel = "default"
            && policy.SectionPolicy = "default"
            && policy.CodeModel = "default"
            && policy.DebugInfo = "none"
            && (policy.Instrumentation = "none" || policy.Instrumentation = "poison-quarantine-v1")

        let pipeline =
            match policy.Profile, policy.PassPipeline, policy.CodegenOptLevel with
            | Development, None, "none"
            | Baseline, None, "default"
            | O2, Some "default<O2>", "default"
            | O3, Some "default<O3>", "default"
            | Size, Some "default<Os>", "default"
            | SizeAggressive, Some "default<Oz>", "default" -> true
            | _ -> false

        let toolchainBound =
            match observation, policy.Profile, policy.ToolchainIdentity with
            | None, Baseline, "unbound" -> true
            | Some observed, (Baseline | Development | O2 | O3 | Size | SizeAggressive), value ->
                validToolchainIdentity value && ToolchainObservation.value observed = value
            | _ -> false

        not (String.IsNullOrWhiteSpace policy.ToolchainIdentity)
        && toolchainBound
        && Target.isAdmitted policy.Target
        && stableFields
        && pipeline

    let private planWithObservation observation policy mir =
        if not (validPolicy observation policy) then
            Error(CodegenRejected "CGN003 codegen policy does not match the admitted MIR target")
        else
            AbiPlanning.plan policy.Target mir
            |> Result.mapError CodegenRejected
            |> Result.bind (fun (layoutPlan, abiPlan) ->
                RuntimePlan.plan policy.Target layoutPlan abiPlan mir
                |> Result.map (fun runtime ->
                    let body = Pipeline.value mir

                    VerifiedCodegenUnit
                        { ModuleName = body.ModuleName
                          Mir = mir
                          Builtins = Pipeline.builtins mir
                          CExports = body.CExports |> Map.ofList
                          Layout = layoutPlan
                          Abi = abiPlan
                          Runtime = runtime
                          Policy = policy
                          ToolchainObservation = observation }))

    let planVerified target mir =
        planWithObservation None (baseline target "unbound") mir
        |> Result.mapError CodegenFailure.message

    let plan target mir =
        planVerified target mir |> Result.map value

    let loaderProfile (profile: string) =
        match profile.Trim().ToLowerInvariant() with
        | "baseline" -> Ok "release"
        | "development" -> Ok "development"
        | "o2" -> Ok "o2"
        | "o3" -> Ok "o3"
        | "size" -> Ok "size"
        | "size-aggressive" -> Ok "size-aggressive"
        | value -> Error $"CGN002 unsupported optimization profile '{value}'"

    let planVerifiedForLoaderProfile instrumentation loaderProfile target observation mir =
        let toolchainIdentity = ToolchainObservation.value observation

        if not (validToolchainIdentity toolchainIdentity) then
            Error(CodegenRejected "CGN001 toolchain identity is missing or malformed")
        else
            policyForLoaderProfile instrumentation loaderProfile target toolchainIdentity
            |> Result.mapError CodegenRejected
            |> Result.bind (fun policy -> planWithObservation (Some observation) policy mir)

    let planForLoaderProfile instrumentation loaderProfile target observation mir =
        planVerifiedForLoaderProfile instrumentation loaderProfile target observation mir
        |> Result.map value

    /// Physical policy identity for authenticated artifact lookup, using the planner's policy owner.
    let identityForLoaderProfile instrumentation loaderProfile target observation =
        let toolchainIdentity = ToolchainObservation.value observation

        if not (validToolchainIdentity toolchainIdentity) then
            Error "CGN001 toolchain identity is missing or malformed"
        else
            policyForLoaderProfile instrumentation loaderProfile target toolchainIdentity
            |> Result.map CodegenPolicy.identity

    let verify unit =
        (planWithObservation unit.ToolchainObservation unit.Policy unit.Mir
         |> Result.map value) = Ok unit

    let admit unit =
        if verify unit then Some(VerifiedCodegenUnit unit) else None
