namespace Buk.Backend.Llvm

open System
open System.IO
open Buk.Codegen
open Buk.Mir
open LLVMSharp.Interop

type BackendArtifact =
    { LlvmText: string
      ObjectBytes: byte array }

[<RequireQualifiedAccess>]
module Backend =
    let private initialize () =
        LLVM.InitializeX86TargetInfo()
        LLVM.InitializeX86Target()
        LLVM.InitializeX86TargetMC()
        LLVM.InitializeX86AsmPrinter()

    let private withModule unit action =
        if
            not (Buk.Project.Target.isAdmitted unit.Abi.Target)
            || unit.Layout.Target <> unit.Abi.Target
            || unit.Layout.TypeName <> "i32"
            || unit.Layout.Size <> 4
            || unit.Layout.Alignment <> 4
            || unit.Abi.Symbol <> "mainCRTStartup"
            || unit.Abi.ReturnType <> "i32"
            || unit.Abi.CallingConvention <> "win64"
        then
            Error $"LLVM001 unsupported target '{unit.Abi.Target.Triple}'"
        else
            try
                initialize ()
                use context = LLVMContextRef.Create()
                let mutable llvmModule = context.CreateModuleWithName unit.ModuleName

                try
                    use builder = context.CreateBuilder()
                    llvmModule.Target <- unit.Abi.Target.Triple
                    llvmModule.DataLayout <- unit.Abi.Target.DataLayout
                    let functionType = LLVMTypeRef.CreateFunction(context.Int32Type, Array.empty, false)
                    let functionValue = llvmModule.AddFunction(unit.Abi.Symbol, functionType)
                    let entry = context.AppendBasicBlock(functionValue, "entry")
                    builder.PositionAtEnd entry
                    let mir = Pipeline.value unit.Mir

                    match mir.Blocks with
                    | [ block ] ->
                        match block.Terminators with
                        | [ MirTerminator.ReturnI32 value ] ->
                            let constant =
                                LLVMValueRef.CreateConstInt(context.Int32Type, uint64 (uint32 value), false)

                            builder.BuildRet constant |> ignore
                        | _ -> invalidOp "verified CodegenReady MIR has an unsupported terminator"
                    | _ -> invalidOp "verified CodegenReady MIR has an unsupported CFG"

                    llvmModule.Verify LLVMVerifierFailureAction.LLVMReturnStatusAction
                    action llvmModule
                finally
                    llvmModule.Dispose()
            with problem ->
                Error $"LLVM002 {problem.Message}"

    let render unit =
        withModule unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let emitObject unit =
        withModule unit (fun llvmModule ->
            let root =
                Path.Combine(Path.GetTempPath(), "buk-object-" + Guid.NewGuid().ToString("N"))

            let path = Path.Combine(root, "module.obj")
            Directory.CreateDirectory root |> ignore
            let target = LLVMTargetRef.GetTargetFromTriple unit.Abi.Target.Triple

            let machine =
                target.CreateTargetMachine(
                    unit.Abi.Target.Triple,
                    "generic",
                    "",
                    LLVMCodeGenOptLevel.LLVMCodeGenLevelDefault,
                    LLVMRelocMode.LLVMRelocDefault,
                    LLVMCodeModel.LLVMCodeModelDefault
                )

            try
                machine.EmitToFile(llvmModule, path, LLVMCodeGenFileType.LLVMObjectFile)

                Ok
                    { LlvmText = llvmModule.PrintToString()
                      ObjectBytes = File.ReadAllBytes path }
            finally
                LLVM.DisposeTargetMachine machine

                let tempPrefix =
                    Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)
                    + string Path.DirectorySeparatorChar

                let resolved = Path.GetFullPath root

                if
                    resolved.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(resolved).StartsWith("buk-object-", StringComparison.Ordinal)
                then
                    Directory.Delete(resolved, true))
