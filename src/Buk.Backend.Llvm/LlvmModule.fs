// What this file is:
// LlvmModule is the native context, module and object-emission lifetime owner.
// What it does:
// Emits the sealed plan's ordered support/bucket modules and checks captured cleanup work
// before admitting their object set. Inspection links complete modules into verified LLVM IR.
// Why and how:
// Nested cleanup scopes keep handles alive through their consumers and preserve an
// existing failure during disposal. Native failures stay distinct from admission.
// The whole module is verified before any pipeline and again after an optimization pipeline
// when one ran; without a pipeline the module is the verified one, so it is not verified twice.
// Per-pass verification multiplies optimized-build time, so it is opt-in: every entry takes
// verifyEachPass, which the compiler derives from its request's verification policy (Paranoid,
// BUK_VERIFY=paranoid, decision VC1) to verify after every pass; this assembly reads no environment.
// Objects are emitted into an LLVM memory buffer and copied out (no temporary file); a caller
// that asks for inspection receives both texts from that same emission.
#nowarn "9" // LLVMSharp's pass-builder/error pointers are the declared C API boundary.
namespace Buk.Backend.Llvm

open System
open System.IO
open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop
open LLVMSharp.Interop
open Buk.Base
open Buk.Codegen
open Buk.Mir
open System.Collections.Generic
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

    // verifyEachPass is the caller's request input (its Paranoid verification policy).
    let private optimize verifyEachPass llvmModule machine pipeline =
        let options = LLVM.CreatePassBuilderOptions()

        if NativePtr.isNullPtr options then
            Error "LLVM006 pass-builder options creation returned no handle"
        else
            withCleanup (fun () -> LLVM.DisposePassBuilderOptions options) (fun () ->
                LLVM.PassBuilderOptionsSetVerifyEach(options, (if verifyEachPass then 1 else 0))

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
        verifyEachPass
        needsTargetMachine
        captureInspection
        (plan: EmissionPlan)
        (partition: NativePartition)
        (cleanupState: LlvmState.CleanupState)
        action
        =
        let unit = EmissionPlan.unit plan
        let facts = Abi.value unit

        try
            initialization.Force()
            let mutable context = LLVMContextRef.Create()

            withCleanup (fun () -> context.Dispose()) (fun () ->
                let mutable llvmModule = context.CreateModuleWithName facts.ModuleName

                withCleanup (fun () -> llvmModule.Dispose()) (fun () ->
                    LlvmLowering.emit plan partition cleanupState context llvmModule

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
                            let act () =
                                action llvmModule machine rawLlvmText renderText (fun () -> renderCount)

                            match pipeline with
                            // No pass ran: the module is exactly the one verified above.
                            | None -> act ()
                            | Some value ->
                                optimize verifyEachPass llvmModule machine value
                                |> Result.bind (fun () ->
                                    let mutable postVerificationError = ""

                                    if
                                        llvmModule.TryVerify(
                                            LLVMVerifierFailureAction.LLVMReturnStatusAction,
                                            &postVerificationError
                                        )
                                    then
                                        act ()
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

    // This remains the existing gate until the coordinator's BUDGET prerequisite rebase.
    // The partition owner returns failed prefixes to the one global admission merge.
    let private withPartition verifyEachPass needsTargetMachine captureInspection plan partition action =
        let facts = EmissionPlan.unit plan |> Abi.value
        let mir = Pipeline.value facts.Mir
        let typeKeys = MirTypeKeys.ofProgram facts.Builtins mir

        let cleanupState: LlvmState.CleanupState =
            { EmissionWork = 0
              TypeKey = typeKeys
              Owners = ResizeArray<string>()
              Operations = Dictionary<string, ResizeArray<CleanupWorkOperation>>(StringComparer.Ordinal) }

        let result =
            lock nativeEmissionGate (fun () ->
                withModuleCore
                    verifyEachPass
                    needsTargetMachine
                    captureInspection
                    plan
                    partition
                    cleanupState
                    (action cleanupState))

        result, LlvmState.cleanupReceipt cleanupState

    /// Each inspection source is a complete verified LLVM module. Link them in one fresh
    /// context so the returned text is itself valid IR, including shared COMDAT definitions.
    let private linkInspection (texts: string list) =
        let mutable context = LLVMContextRef.Create()

        withCleanup (fun () -> context.Dispose()) (fun () ->
            let mutable linked = context.CreateModuleWithName "buk.inspection"

            withCleanup (fun () -> linked.Dispose()) (fun () ->
                let mutable failure = None

                for text in texts do
                    if failure.IsNone then
                        use source = new MarshaledString(text)
                        use name = new MarshaledString("partition")

                        let buffer =
                            LLVM.CreateMemoryBufferWithMemoryRangeCopy(
                                source.Value,
                                unativeint (System.Text.Encoding.UTF8.GetByteCount text),
                                name.Value
                            )

                        let mutable parsed = Unchecked.defaultof<LLVMModuleRef>
                        let mutable problem = ""

                        if
                            not (
                                context.TryParseIR(
                                    LLVMMemoryBufferRef(NativePtr.toNativeInt buffer),
                                    &parsed,
                                    &problem
                                )
                            )
                        then
                            failure <- Some $"LLVM004 inspection parse: {problem}"
                        elif LLVM.LinkModules2(linked, parsed) <> 0 then
                            // LinkModules2 consumes its source on both success and failure.
                            failure <- Some "LLVM004 inspection module link failed"

                match failure with
                | Some problem -> Error problem
                | None ->
                    let mutable problem = ""

                    if linked.TryVerify(LLVMVerifierFailureAction.LLVMReturnStatusAction, &problem) then
                        Ok(linked.PrintToString())
                    else
                        Error $"LLVM004 inspection verification: {problem}"))

    let private runPlan functionSymbols emitStartup provided required unit emit merge =
        EmissionPlan.create functionSymbols emitStartup provided required unit
        |> Result.bind (fun plan ->
            let results = ResizeArray<_>()
            let receipts = ResizeArray<CleanupWorkReceipt>()
            let mutable failure = None

            for partition in EmissionPlan.partitions plan do
                if failure.IsNone then
                    let result, receipt = emit plan partition
                    receipts.Add receipt

                    match EmissionPlan.checkCleanupWork (List.ofSeq receipts), result with
                    | Error problem, _
                    | Ok(), Error problem -> failure <- Some problem
                    | Ok(), Ok result -> results.Add result

            match failure with
            | Some problem -> Error problem
            | None -> merge plan (List.ofSeq results))

    let private renderWith verifyEachPass functionSymbols emitStartup provided required unit =
        runPlan
            functionSymbols
            emitStartup
            provided
            required
            unit
            (fun plan partition ->
                withPartition verifyEachPass false false plan partition (fun _ _ _ _ renderText _ -> Ok(renderText ())))
            (fun _ texts -> linkInspection texts)

    let render verifyEachPass (unit: VerifiedCodegenUnit) =
        renderWith verifyEachPass (Abi.value unit).CExports true None [] unit

    let renderLibrary verifyEachPass functionSymbols unit =
        renderWith verifyEachPass functionSymbols false (Some (Abi.value unit).Runtime.AsyncAbiSymbol) [] unit

    let renderWithAsyncAbiAnchors verifyEachPass required unit =
        renderWith verifyEachPass (Abi.value unit).CExports true None required unit

    // Emits the object into an LLVM memory buffer, copies it into managed bytes and disposes
    // the buffer; no native handle or temporary file escapes.
    let private emitObjectBytes (llvmModule: LLVMModuleRef) (machine: LLVMTargetMachineRef) =
        // Out slots on this frame; LLVM writes the message or the buffer handle into them.
        let messageSlot = NativePtr.stackalloc<nativeptr<sbyte>> 1
        let bufferSlot = NativePtr.stackalloc<nativeptr<LLVMOpaqueMemoryBuffer>> 1
        NativePtr.write messageSlot NativePtr.nullPtr
        NativePtr.write bufferSlot NativePtr.nullPtr

        let failed =
            LLVM.TargetMachineEmitToMemoryBuffer(
                LLVMTargetMachineRef.op_Implicit machine,
                LLVMModuleRef.op_Implicit llvmModule,
                LLVMCodeGenFileType.LLVMObjectFile,
                messageSlot,
                bufferSlot
            )

        let message = NativePtr.read messageSlot
        let buffer = NativePtr.read bufferSlot

        if failed <> 0 then
            let detail =
                if NativePtr.isNullPtr message then
                    "unknown LLVM object emission error"
                else
                    SpanExtensions.AsString message

            if not (NativePtr.isNullPtr message) then
                LLVM.DisposeMessage message

            Error $"LLVM005 native object emission: {detail}"
        elif NativePtr.isNullPtr buffer then
            Error "LLVM005 native object emission returned no buffer"
        else
            try
                let size = LLVM.GetBufferSize buffer

                if size > unativeint Int32.MaxValue then
                    Error $"LLVM005 native object of {size} bytes exceeds a managed array"
                else
                    let bytes = Array.zeroCreate<byte> (int size)

                    if bytes.Length > 0 then
                        Marshal.Copy(NativePtr.toNativeInt (LLVM.GetBufferStart buffer), bytes, 0, bytes.Length)

                    Ok bytes
            finally
                LLVM.DisposeMemoryBuffer buffer

    let private emitObjectWith verifyEachPass captureInspection functionSymbols emitStartup provided required unit =
        runPlan
            functionSymbols
            emitStartup
            provided
            required
            unit
            (fun plan partition ->
                withPartition
                    verifyEachPass
                    true
                    captureInspection
                    plan
                    partition
                    (fun cleanupState llvmModule machine rawLlvmText renderText renderCount ->
                        emitObjectBytes llvmModule machine
                        |> Result.map (fun bytes ->
                            let image = Buk.Base.ImmutableBytes.ofArray bytes

                            let object: NativePartitionObject =
                                { PartitionKey = EmissionPlan.partitionKey partition
                                  CodegenIdentity = EmissionPlan.codegenIdentity partition
                                  ImageIdentity = NativeObjects.imageIdentity image
                                  Image = image
                                  CleanupWork = LlvmState.cleanupReceipt cleanupState }

                            let inspection =
                                rawLlvmText
                                |> Option.map (fun raw ->
                                    { RawLlvmText = raw
                                      LlvmText = renderText () })

                            object, inspection, renderCount ())))
            (fun plan results ->
                EmissionPlan.admitObjects plan (results |> List.map (fun (object, _, _) -> object))
                |> Result.bind (fun objects ->
                    let inspection =
                        if captureInspection then
                            let texts = results |> List.map (fun (_, inspection, _) -> Option.get inspection)

                            linkInspection (texts |> List.map _.RawLlvmText)
                            |> Result.bind (fun raw ->
                                linkInspection (texts |> List.map _.LlvmText)
                                |> Result.map (fun text -> Some { RawLlvmText = raw; LlvmText = text }))
                        else
                            Ok None

                    inspection
                    |> Result.map (fun inspection ->
                        { Inspection = inspection
                          LlvmTextRenderCount =
                            (results |> List.sumBy (fun (_, _, count) -> count))
                            + (if captureInspection then 2 else 0)
                          CodegenIdentity = CodegenPolicy.identity (Abi.value unit).Policy
                          Objects = objects })))

    let emitObject workers cancellation verifyEachPass (unit: VerifiedCodegenUnit) =
        emitObjectWith workers cancellation verifyEachPass false (Abi.value unit).CExports true None [] unit

    let emitObjectWithAsyncAbiAnchors workers cancellation verifyEachPass required unit =
        emitObjectWith workers cancellation verifyEachPass false (Abi.value unit).CExports true None required unit

    let emitLibraryObject workers cancellation verifyEachPass functionSymbols unit =
        emitObjectWith
            workers
            cancellation
            verifyEachPass
            false
            functionSymbols
            false
            (Some (Abi.value unit).Runtime.AsyncAbiSymbol)
            []
            unit

    let emitLibraryObjectWithAsyncAbiAnchors
        workers
        cancellation
        verifyEachPass
        functionSymbols
        provided
        required
        unit
        =
        emitObjectWith workers cancellation verifyEachPass false functionSymbols false (Some provided) required unit

    // Explicit inspections use the same admitted emission and native lifetime.
    // Only managed strings and bytes survive the module, target machine and directory.
    let emitInspectedObject workers cancellation verifyEachPass (unit: VerifiedCodegenUnit) =
        emitObjectWith workers cancellation verifyEachPass true (Abi.value unit).CExports true None [] unit

    let emitInspectedObjectWithAsyncAbiAnchors workers cancellation verifyEachPass required unit =
        emitObjectWith workers cancellation verifyEachPass true (Abi.value unit).CExports true None required unit

    let emitInspectedLibraryObject workers cancellation verifyEachPass functionSymbols unit =
        emitObjectWith
            workers
            cancellation
            verifyEachPass
            true
            functionSymbols
            false
            (Some (Abi.value unit).Runtime.AsyncAbiSymbol)
            []
            unit

    let emitInspectedLibraryObjectWithAsyncAbiAnchors
        workers
        cancellation
        verifyEachPass
        functionSymbols
        provided
        required
        unit
        =
        emitObjectWith workers cancellation verifyEachPass true functionSymbols false (Some provided) required unit
