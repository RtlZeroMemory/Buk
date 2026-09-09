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
    let plan target mir =
        AbiPlanning.plan target mir
        |> Result.bind (fun (layoutPlan, abiPlan) ->
            RuntimePlan.plan target layoutPlan abiPlan mir
            |> Result.map (fun runtime ->
                let body = Pipeline.value mir

                { ModuleName = body.ModuleName
                  Mir = mir
                  Builtins = Pipeline.builtins mir
                  Layout = layoutPlan
                  Abi = abiPlan
                  Runtime = runtime
                  CExports = body.CExports |> Map.ofList }))

    // Equality covers all derived plans, not merely the MIR or target identity supplied by the caller.
    let verify unit = plan unit.Abi.Target unit.Mir = Ok unit

    let admit unit =
        if verify unit then Some(VerifiedCodegenUnit unit) else None

    let value (VerifiedCodegenUnit unit) = unit
