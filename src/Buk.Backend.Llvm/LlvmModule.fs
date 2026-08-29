namespace Buk.Backend.Llvm

open System
open System.IO
open LLVMSharp.Interop
open Buk.Codegen
open LlvmLowering

module internal LlvmModule =
    let render (unit: CodegenUnit) =
        withModule unit.CExports Map.empty true unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let renderLibrary functionSymbols unit =
        withModule functionSymbols Map.empty false unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let private emitObjectWith functionSymbols trustedPrimitives emitStartup unit =
        withModule functionSymbols trustedPrimitives emitStartup unit (fun llvmModule ->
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

    let emitObject (unit: CodegenUnit) =
        emitObjectWith unit.CExports Map.empty true unit

    let emitLibraryObject functionSymbols unit =
        emitObjectWith functionSymbols Map.empty false unit

    let emitTrustedLibraryObject functionSymbols trustedPrimitives unit =
        emitObjectWith functionSymbols trustedPrimitives false unit
