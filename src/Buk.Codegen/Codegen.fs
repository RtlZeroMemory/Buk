namespace Buk.Codegen

open System
open System.IO
open Buk.Project
open Buk.Mir

type LayoutPlan =
    { TypeName: string
      Size: int
      Alignment: int
      Target: TargetIdentity }

type AbiPlan =
    { Symbol: string
      ReturnType: string
      CallingConvention: string
      Target: TargetIdentity }

type CodegenUnit =
    { ModuleName: string
      Mir: VerifiedCodegenReady
      Layout: LayoutPlan
      Abi: AbiPlan }

type LinkPlan =
    { Target: TargetIdentity
      LinkerPath: string
      ObjectPath: string
      OutputPath: string
      EntrySymbol: string
      Arguments: string list }

type VerifiedLinkPlan = private VerifiedLinkPlan of LinkPlan

[<RequireQualifiedAccess>]
module Abi =
    let plan target mir =
        if not (Target.isAdmitted target) then
            Error $"ABI001 unsupported target '{target.Triple}'"
        else
            Ok
                { ModuleName = "Main"
                  Mir = mir
                  Layout =
                    { TypeName = "i32"
                      Size = 4
                      Alignment = 4
                      Target = target }
                  Abi =
                    { Symbol = "mainCRTStartup"
                      ReturnType = "i32"
                      CallingConvention = "win64"
                      Target = target } }

[<RequireQualifiedAccess>]
module LinkPlan =
    let create target linkerPath objectPath outputPath =
        { Target = target
          LinkerPath = Path.GetFullPath linkerPath
          ObjectPath = Path.GetFullPath objectPath
          OutputPath = Path.GetFullPath outputPath
          EntrySymbol = "mainCRTStartup"
          Arguments =
            [ "/nologo"
              "/nodefaultlib"
              "/machine:x64"
              "/subsystem:console"
              "/entry:mainCRTStartup"
              $"/out:{Path.GetFullPath outputPath}"
              Path.GetFullPath objectPath ] }

    let verify plan =
        let linkerName = Path.GetFileName plan.LinkerPath
        let expected = create plan.Target plan.LinkerPath plan.ObjectPath plan.OutputPath

        if not (Target.isAdmitted plan.Target) then
            Error "LNK001 unsupported target"
        elif plan.EntrySymbol <> "mainCRTStartup" then
            Error "LNK002 invalid entry symbol"
        elif
            not (
                linkerName.Equals("lld-link", StringComparison.OrdinalIgnoreCase)
                || linkerName.Equals("lld-link.exe", StringComparison.OrdinalIgnoreCase)
            )
        then
            Error "LNK003 target requires lld-link"
        elif not (File.Exists plan.LinkerPath) then
            Error "LNK004 linker does not exist"
        elif not (File.Exists plan.ObjectPath) then
            Error "LNK005 object file does not exist"
        elif plan <> expected then
            Error "LNK006 link plan differs from the canonical plan"
        else
            Ok(VerifiedLinkPlan plan)

    let value (VerifiedLinkPlan plan) = plan
