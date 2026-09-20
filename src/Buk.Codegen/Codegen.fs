// What this file is:
// The public Codegen plan coordinator and exact-plan admission boundary.
// What it does:
// Composes physical ABI and runtime plans from admitted MIR, then exposes verification and a sealed admitted value.
// Why and how:
// Runtime planning follows successful physical planning. Admission replans against the recorded target and requires equality with the entire supplied unit before constructing its private wrapper.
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
    // The native route supplies this exact toolchain identity from the linker bytes.
    // Keeping the admission value pinned prevents a stale but well-shaped hash from qualifying O2.
    let private admittedToolchainPrefix = "dotnet-10.0.303|llvm-20.1.2|linker:"

    let private admittedToolchainIdentity =
        admittedToolchainPrefix
        + "89c1209acd8d69b83d7c1a95173c59f036890de4cce713b508270ec4ac71c795"

    let toolchainIdentity linkerHash = admittedToolchainPrefix + linkerHash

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

    let private policyForLoaderProfile loaderProfile target toolchainIdentity =
        if String.IsNullOrWhiteSpace toolchainIdentity then
            Error "CGN001 toolchain identity is empty"
        elif loaderProfile = "release" then
            Ok(baseline target toolchainIdentity)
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
                  Instrumentation = "none"
                  ToolchainIdentity = toolchainIdentity }
        else
            Error $"CGN002 unsupported compiler profile '{loaderProfile}'"

    let private validPolicy policy =
        let validToolchainIdentity (value: string) = value = admittedToolchainIdentity

        let stableFields =
            policy.TargetCpu = "generic"
            && policy.TargetFeatures = ""
            && policy.CodegenOptLevel = "default"
            && policy.RelocationModel = "default"
            && policy.SectionPolicy = "default"
            && policy.CodeModel = "default"
            && policy.DebugInfo = "none"
            && policy.Instrumentation = "none"

        let pipeline =
            match policy.Profile, policy.PassPipeline with
            | Baseline, None
            | O2, Some "default<O2>" -> true
            | _ -> false

        let toolchainBound =
            match policy.Profile, policy.ToolchainIdentity with
            | Baseline, "unbound" -> true
            | _, value -> validToolchainIdentity value

        not (String.IsNullOrWhiteSpace policy.ToolchainIdentity)
        && toolchainBound
        && Target.isAdmitted policy.Target
        && stableFields
        && pipeline

    let planWithPolicy policy mir =
        if not (validPolicy policy) then
            Error "CGN003 codegen policy does not match the admitted MIR target"
        else
            AbiPlanning.plan policy.Target mir
            |> Result.bind (fun (layoutPlan, abiPlan) ->
                RuntimePlan.plan policy.Target layoutPlan abiPlan mir
                |> Result.map (fun runtime ->
                    let body = Pipeline.value mir

                    { ModuleName = body.ModuleName
                      Mir = mir
                      Builtins = Pipeline.builtins mir
                      CExports = body.CExports |> Map.ofList
                      Layout = layoutPlan
                      Abi = abiPlan
                      Runtime = runtime
                      Policy = policy }))

    let plan target mir =
        planWithPolicy (baseline target "unbound") mir

    let loaderProfile (profile: string) =
        match profile.Trim().ToLowerInvariant() with
        | "baseline" -> Ok "release"
        | "o2" -> Ok "o2"
        | value -> Error $"CGN002 unsupported optimization profile '{value}'"

    let planForLoaderProfile loaderProfile target toolchainIdentity mir =
        policyForLoaderProfile loaderProfile target toolchainIdentity
        |> Result.bind (fun policy -> planWithPolicy policy mir)

    let verify unit =
        planWithPolicy unit.Policy unit.Mir = Ok unit

    let admit unit =
        if verify unit then Some(VerifiedCodegenUnit unit) else None

    let value (VerifiedCodegenUnit unit) = unit
