// What this file is:
// LlvmModule is the native context, module and object-emission lifetime owner.
// What it does:
// Lowers an admitted unit once, verifies LLVM IR and renders it or reads object bytes.
// Why and how:
// Nested cleanup scopes keep handles alive through their consumers and preserve an
// existing failure during disposal. Native failures stay distinct from admission.
namespace Buk.Backend.Llvm

open System
open System.IO
open LLVMSharp.Interop
open Buk.Codegen
open LlvmLowering

module internal LlvmModule =
    let private initialization =
        lazy
            LLVM.InitializeX86TargetInfo()
            LLVM.InitializeX86Target()
            LLVM.InitializeX86TargetMC()
            LLVM.InitializeX86AsmPrinter()

    // Each scope owns one successful acquisition. An Error or thrown exception is
    // already the primary outcome; a failing cleanup must not replace it. On Ok,
    // cleanup failure escapes to the native-owner classifier. The broad handler
    // here discards only a secondary cleanup exception, never a body exception.
    let private withCleanup cleanup action =
        let mutable completedSuccessfully = false

        try
            let result = action ()
            completedSuccessfully <- Result.isOk result
            result
        finally
            if completedSuccessfully then
                cleanup ()
            else
                try
                    cleanup ()
                with _ ->
                    ()

    let internal withModule
        functionSymbols
        emitStartup
        (providedAsyncAbiAnchor: string option)
        (requiredAsyncAbiAnchors: string list)
        unit
        action
        =
        let facts = Abi.value unit

        try
            initialization.Force()
            let mutable context = LLVMContextRef.Create()

            withCleanup (fun () -> context.Dispose()) (fun () ->
                let mutable llvmModule = context.CreateModuleWithName facts.ModuleName

                withCleanup (fun () -> llvmModule.Dispose()) (fun () ->
                    LlvmLowering.emit
                        functionSymbols
                        emitStartup
                        providedAsyncAbiAnchor
                        requiredAsyncAbiAnchors
                        unit
                        context
                        llvmModule

                    let mutable verificationError = ""

                    if llvmModule.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, &verificationError) then
                        action llvmModule
                    else
                        Error $"LLVM004 verification: {verificationError}"))
        // These are infrastructure/invariant categories, not source diagnostics.
        // Preserve ToString (including the invariant message, stack and inner cause).
        // Cancellation, OOM, native faults and other exceptions propagate unchanged.
        with
        | :? InvalidOperationException as problem -> Error $"LLVM002 invariant: {problem}"
        | :? NotSupportedException as problem -> Error $"LLVM007 unsupported native operation: {problem}"
        | :? IOException as problem -> Error $"LLVM005 native IO: {problem}"
        | :? UnauthorizedAccessException as problem -> Error $"LLVM005 native IO: {problem}"
        | :? DllNotFoundException as problem -> Error $"LLVM006 native library: {problem}"
        | :? EntryPointNotFoundException as problem -> Error $"LLVM006 native library: {problem}"
        | :? BadImageFormatException as problem -> Error $"LLVM006 native library: {problem}"

    let render (unit: VerifiedCodegenUnit) =
        withModule (Abi.value unit).CExports true None [] unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let renderLibrary functionSymbols unit =
        withModule functionSymbols false (Some (Abi.value unit).Runtime.AsyncAbiSymbol) [] unit (fun llvmModule ->
            Ok(llvmModule.PrintToString()))

    let renderWithAsyncAbiAnchors required unit =
        withModule (Abi.value unit).CExports true None required unit (fun llvmModule -> Ok(llvmModule.PrintToString()))

    let private emitObjectWith functionSymbols emitStartup provided required unit =
        withModule functionSymbols emitStartup provided required unit (fun llvmModule ->
            let root =
                Path.Combine(Path.GetTempPath(), "buk-object-" + Guid.NewGuid().ToString("N"))

            let path = Path.Combine(root, "module.obj")

            let tempPrefix =
                Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)
                + string Path.DirectorySeparatorChar

            let resolved = Path.GetFullPath root

            let cleanupDirectory () =
                if
                    resolved.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(resolved).StartsWith("buk-object-", StringComparison.Ordinal)
                    && Directory.Exists resolved
                then
                    Directory.Delete(resolved, true)

            // Establish cleanup before creation: a partial directory creation or a
            // later target lookup/machine failure must still leave this scope.
            withCleanup cleanupDirectory (fun () ->
                Directory.CreateDirectory root |> ignore
                let triple = (Abi.value unit).Abi.Target.Triple
                let mutable target = Unchecked.defaultof<LLVMTargetRef>
                let mutable targetError = ""

                if not (LLVMTargetRef.TryGetTargetFromTriple(triple.AsSpan(), &target, &targetError)) then
                    Error $"LLVM006 target: {targetError}"
                else
                    // The target is borrowed from LLVM's registry; only the created
                    // machine is owned here. LLVMSharp exposes native disposal for it.
                    let machine =
                        target.CreateTargetMachine(
                            triple,
                            "generic",
                            "",
                            LLVMCodeGenOptLevel.LLVMCodeGenLevelDefault,
                            LLVMRelocMode.LLVMRelocDefault,
                            LLVMCodeModel.LLVMCodeModelDefault
                        )

                    if machine.Handle = IntPtr.Zero then
                        Error "LLVM006 target machine creation returned no handle"
                    else
                        withCleanup (fun () -> LLVM.DisposeTargetMachine machine) (fun () ->
                            let mutable emissionError = ""

                            if
                                machine.TryEmitToFile(
                                    llvmModule,
                                    path,
                                    LLVMCodeGenFileType.LLVMObjectFile,
                                    &emissionError
                                )
                            then
                                // Copy native output while module/machine/directory are
                                // all live; no native handle escapes in this result.
                                Ok
                                    { LlvmText = llvmModule.PrintToString()
                                      ObjectBytes = File.ReadAllBytes path }
                            else
                                Error $"LLVM005 native object emission: {emissionError}")))

    let emitObject (unit: VerifiedCodegenUnit) =
        emitObjectWith (Abi.value unit).CExports true None [] unit

    let emitObjectWithAsyncAbiAnchors required unit =
        emitObjectWith (Abi.value unit).CExports true None required unit

    let emitLibraryObject functionSymbols unit =
        emitObjectWith functionSymbols false (Some (Abi.value unit).Runtime.AsyncAbiSymbol) [] unit

    let emitLibraryObjectWithAsyncAbiAnchors functionSymbols provided required unit =
        emitObjectWith functionSymbols false (Some provided) required unit
