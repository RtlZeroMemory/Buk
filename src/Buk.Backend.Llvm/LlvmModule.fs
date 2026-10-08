// What this file is:
// LlvmModule is the native context, module and object-emission lifetime owner.
// What it does:
// Lowers an admitted unit once, verifies LLVM IR and renders it or reads object bytes.
// Why and how:
// Nested cleanup scopes keep handles alive through their consumers and preserve an
// existing failure during disposal. Native failures stay distinct from admission.
// The whole module is verified before and after an optimization pipeline. Per-pass
// verification multiplies optimized-build time, so it is opt-in: set the environment
// variable BUK_LLVM_VERIFY_EACH=1 to verify after every pass while diagnosing a pass bug.
#nowarn "9" // LLVMSharp's pass-builder/error pointers are the declared C API boundary.
namespace Buk.Backend.Llvm

open System
open System.IO
open Microsoft.FSharp.NativeInterop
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

    // ponytail: one native-emission gate; use isolated compiler processes if throughput matters.
    let private nativeEmissionGate = obj ()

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

    let private targetMachine unit =
        let facts = Abi.value unit
        let policy = facts.Policy
        let mutable target = Unchecked.defaultof<LLVMTargetRef>
        let mutable targetError = ""

        if not (LLVMTargetRef.TryGetTargetFromTriple(facts.Abi.Target.Triple.AsSpan(), &target, &targetError)) then
            Error $"LLVM006 target: {targetError}"
        else
            let optLevel =
                match policy.CodegenOptLevel with
                | "default" -> Ok LLVMCodeGenOptLevel.LLVMCodeGenLevelDefault
                | "none" -> Ok LLVMCodeGenOptLevel.LLVMCodeGenLevelNone
                | "less" -> Ok LLVMCodeGenOptLevel.LLVMCodeGenLevelLess
                | "aggressive" -> Ok LLVMCodeGenOptLevel.LLVMCodeGenLevelAggressive
                | value -> Error $"LLVM007 unsupported codegen level '{value}'"

            let reloc =
                match policy.RelocationModel with
                | "default" -> Ok LLVMRelocMode.LLVMRelocDefault
                | "static" -> Ok LLVMRelocMode.LLVMRelocStatic
                | "pic" -> Ok LLVMRelocMode.LLVMRelocPIC
                | value -> Error $"LLVM007 unsupported relocation model '{value}'"

            let codeModel =
                match policy.CodeModel with
                | "default" -> Ok LLVMCodeModel.LLVMCodeModelDefault
                | "small" -> Ok LLVMCodeModel.LLVMCodeModelSmall
                | "large" -> Ok LLVMCodeModel.LLVMCodeModelLarge
                | value -> Error $"LLVM007 unsupported code model '{value}'"

            optLevel
            |> Result.bind (fun optLevel ->
                reloc
                |> Result.bind (fun reloc ->
                    codeModel
                    |> Result.map (fun codeModel ->
                        target.CreateTargetMachine(
                            facts.Abi.Target.Triple,
                            policy.TargetCpu,
                            policy.TargetFeatures,
                            optLevel,
                            reloc,
                            codeModel
                        ))))
            |> Result.bind (fun machine ->
                if machine.Handle = IntPtr.Zero then
                    Error "LLVM006 target machine creation returned no handle"
                else
                    Ok machine)

    // Read per pipeline run so one diagnosing process can toggle it without a rebuild.
    let private verifyEachPass () =
        Environment.GetEnvironmentVariable "BUK_LLVM_VERIFY_EACH" = "1"

    let private optimize llvmModule machine pipeline =
        let options = LLVM.CreatePassBuilderOptions()

        if NativePtr.isNullPtr options then
            Error "LLVM006 pass-builder options creation returned no handle"
        else
            withCleanup (fun () -> LLVM.DisposePassBuilderOptions options) (fun () ->
                LLVM.PassBuilderOptionsSetVerifyEach(options, (if verifyEachPass () then 1 else 0))

                use passName = new MarshaledString(pipeline: string)

                let error =
                    LLVM.RunPasses(
                        LLVMModuleRef.op_Implicit llvmModule,
                        passName.Value,
                        LLVMTargetMachineRef.op_Implicit machine,
                        options
                    )

                if NativePtr.isNullPtr error then
                    Ok()
                else
                    let message = LLVM.GetErrorMessage error

                    let detail =
                        if NativePtr.isNullPtr message then
                            "unknown LLVM pass-pipeline error"
                        else
                            SpanExtensions.AsString message

                    if not (NativePtr.isNullPtr message) then
                        LLVM.DisposeErrorMessage message

                    Error $"LLVM007 pass pipeline '{pipeline}': {detail}")

    let private withModuleCore
        functionSymbols
        emitStartup
        (providedAsyncAbiAnchor: string option)
        (requiredAsyncAbiAnchors: string list)
        needsTargetMachine
        captureInspection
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

                    if
                        not (
                            llvmModule.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, &verificationError)
                        )
                    then
                        Error $"LLVM004 verification: {verificationError}"
                    else
                        let mutable renderCount = 0

                        let renderText () =
                            renderCount <- renderCount + 1
                            llvmModule.PrintToString()

                        let rawLlvmText = if captureInspection then Some(renderText ()) else None
                        let pipeline = (Abi.value unit).Policy.PassPipeline

                        let run machine =
                            let passes =
                                match pipeline with
                                | None -> Ok()
                                | Some value -> optimize llvmModule machine value

                            passes
                            |> Result.bind (fun () ->
                                let mutable postVerificationError = ""

                                if
                                    llvmModule.TryVerify(
                                        LLVMVerifierFailureAction.LLVMReturnStatusAction,
                                        &postVerificationError
                                    )
                                then
                                    action llvmModule machine rawLlvmText renderText (fun () -> renderCount)
                                else
                                    Error $"LLVM004 post-pass verification: {postVerificationError}")

                        if needsTargetMachine || pipeline.IsSome then
                            targetMachine unit
                            |> Result.bind (fun machine ->
                                withCleanup (fun () -> LLVM.DisposeTargetMachine machine) (fun () -> run machine))
                        else
                            run Unchecked.defaultof<LLVMTargetMachineRef>))
        // These are infrastructure/invariant categories, not source diagnostics.
        // Preserve ToString (including the invariant message, stack and inner cause).
        // Cancellation, OOM, native faults and other exceptions propagate unchanged.
        with
        | BackendLimitFailure message -> Error message
        | :? InvalidOperationException as problem -> Error $"LLVM002 invariant: {problem}"
        | :? NotSupportedException as problem -> Error $"LLVM007 unsupported native operation: {problem}"
        | :? IOException as problem -> Error $"LLVM005 native IO: {problem}"
        | :? UnauthorizedAccessException as problem -> Error $"LLVM005 native IO: {problem}"
        | :? DllNotFoundException as problem -> Error $"LLVM006 native library: {problem}"
        | :? EntryPointNotFoundException as problem -> Error $"LLVM006 native library: {problem}"
        | :? BadImageFormatException as problem -> Error $"LLVM006 native library: {problem}"

    let internal withModule
        functionSymbols
        emitStartup
        (providedAsyncAbiAnchor: string option)
        (requiredAsyncAbiAnchors: string list)
        needsTargetMachine
        captureInspection
        unit
        action
        =
        lock nativeEmissionGate (fun () ->
            withModuleCore
                functionSymbols
                emitStartup
                providedAsyncAbiAnchor
                requiredAsyncAbiAnchors
                needsTargetMachine
                captureInspection
                unit
                action)

    let render (unit: VerifiedCodegenUnit) =
        withModule (Abi.value unit).CExports true None [] false false unit (fun _ _ _ renderText _ -> Ok(renderText ()))

    let renderLibrary functionSymbols unit =
        withModule
            functionSymbols
            false
            (Some (Abi.value unit).Runtime.AsyncAbiSymbol)
            []
            false
            false
            unit
            (fun _ _ _ renderText _ -> Ok(renderText ()))

    let renderWithAsyncAbiAnchors required unit =
        withModule (Abi.value unit).CExports true None required false false unit (fun _ _ _ renderText _ ->
            Ok(renderText ()))

    let private emitObjectWith captureInspection functionSymbols emitStartup provided required unit =
        withModule
            functionSymbols
            emitStartup
            provided
            required
            true
            captureInspection
            unit
            (fun llvmModule machine rawLlvmText renderText renderCount ->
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
                    let mutable emissionError = ""

                    if
                        machine.TryEmitToFile(llvmModule, path, LLVMCodeGenFileType.LLVMObjectFile, &emissionError)
                    then
                        // Copy native output while module/machine/directory are all live;
                        // no native handle escapes in this result.
                        let inspection =
                            rawLlvmText
                            |> Option.map (fun raw ->
                                { RawLlvmText = raw
                                  LlvmText = renderText () })

                        Ok
                            { Inspection = inspection
                              LlvmTextRenderCount = renderCount ()
                              CodegenIdentity = CodegenPolicy.identity (Abi.value unit).Policy
                              ObjectBytes = File.ReadAllBytes path }
                    else
                        Error $"LLVM005 native object emission: {emissionError}"))

    let emitObject (unit: VerifiedCodegenUnit) =
        emitObjectWith false (Abi.value unit).CExports true None [] unit

    let emitObjectWithAsyncAbiAnchors required unit =
        emitObjectWith false (Abi.value unit).CExports true None required unit

    let emitLibraryObject functionSymbols unit =
        emitObjectWith false functionSymbols false (Some (Abi.value unit).Runtime.AsyncAbiSymbol) [] unit

    let emitLibraryObjectWithAsyncAbiAnchors functionSymbols provided required unit =
        emitObjectWith false functionSymbols false (Some provided) required unit

    // Explicit inspections use the same admitted emission and native lifetime.
    // Only managed strings and bytes survive the module, target machine and directory.
    let emitInspectedObject (unit: VerifiedCodegenUnit) =
        emitObjectWith true (Abi.value unit).CExports true None [] unit

    let emitInspectedObjectWithAsyncAbiAnchors required unit =
        emitObjectWith true (Abi.value unit).CExports true None required unit

    let emitInspectedLibraryObject functionSymbols unit =
        emitObjectWith true functionSymbols false (Some (Abi.value unit).Runtime.AsyncAbiSymbol) [] unit

    let emitInspectedLibraryObjectWithAsyncAbiAnchors functionSymbols provided required unit =
        emitObjectWith true functionSymbols false (Some provided) required unit
