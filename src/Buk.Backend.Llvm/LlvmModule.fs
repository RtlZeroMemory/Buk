// What this file is:
// LlvmModule is the native context, module and object-emission lifetime owner.
// What it does:
// Emits the sealed plan's ordered support/bucket modules and checks captured cleanup work
// before admitting their object set. Inspection links complete modules into verified LLVM IR.
// Why and how:
// The same lazy initialization fixes one Interop resolver and selected native handle.
// Borrowed image observations follow actual ordinary IAT addresses; delay inputs
// still refuse pending the complete R62/R63 binding/current witness.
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
open System.Runtime.CompilerServices
open System.Text
open System.Diagnostics
open Microsoft.FSharp.NativeInterop
open LLVMSharp.Interop
open Buk.Base
open Buk.Codegen
open Buk.Mir
open System.Collections.Generic
open LlvmLowering

module internal LlvmModule =
    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type private ModuleInformation =
        { Base: nativeint
          Size: uint32
          Entry: nativeint }

    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)>]
    extern uint32 private GetModuleFileNameW(nativeint image, StringBuilder path, uint32 capacity)

    [<DllImport("kernel32.dll", EntryPoint = "GetModuleHandleExW", SetLastError = true)>]
    extern bool private moduleAtAddress(uint32 flags, nativeint address, nativeint& image)

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool private K32GetModuleInformation(
        nativeint processHandle,
        nativeint image,
        ModuleInformation& information,
        uint32 size
    )

    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode)>]
    extern uint32 private GetSystemDirectoryW(StringBuilder path, uint32 capacity)

    let private loadedPath image =
        let path = StringBuilder(32768)
        let length = GetModuleFileNameW(image, path, uint32 path.Capacity)

        if length = 0u || length >= uint32 path.Capacity then
            Error "loaded image path is unavailable or truncated"
        else
            Ok(path.ToString())

    // These are Windows platform contracts, not all files installed in System32. In
    // particular the MSVC redistributables must enter the actual non-system closure.
    // Their transitive OS implementation is qualified by the Windows build cohort.
    let private systemImage (path: string) =
        let directory = StringBuilder(32768)
        let length = GetSystemDirectoryW(directory, uint32 directory.Capacity)

        length > 0u
        && length < uint32 directory.Capacity
        && String.Equals(Path.GetDirectoryName path, directory.ToString(), StringComparison.OrdinalIgnoreCase)
        && (match Path.GetFileName(path).ToLowerInvariant() with
            | "ntdll.dll"
            | "kernel32.dll"
            | "kernelbase.dll"
            | "advapi32.dll"
            | "sechost.dll"
            | "rpcrt4.dll"
            | "ucrtbase.dll" -> true
            | _ -> false)

    // Read the actual mapped PE import table and resolved IAT, never an on-disk
    // replacement or a basename-selected module. The OS-loaded image supplies the
    // bound, and every offset/table termination is checked before dereferencing it.
    let private importedImages image =
        use currentProcess = Process.GetCurrentProcess()
        let mutable information = Unchecked.defaultof<ModuleInformation>

        if
            not (
                K32GetModuleInformation(
                    currentProcess.Handle,
                    image,
                    &information,
                    uint32 (Marshal.SizeOf<ModuleInformation>())
                )
            )
        then
            Error "loaded image extent is unavailable"
        else
            let size = int64 information.Size
            let mutable refusal = None

            let require offset count =
                if
                    offset < 0L
                    || count < 0L
                    || offset > size - count
                    || offset > int64 Int32.MaxValue
                then
                    refusal <- Some "loaded image import table is out of bounds"
                    false
                else
                    true

            let word offset =
                if require offset 4L then
                    uint32 (Marshal.ReadInt32(image, int offset))
                else
                    0u

            let half offset =
                if require offset 2L then
                    uint16 (Marshal.ReadInt16(image, int offset))
                else
                    0us

            let pe = int64 (word 60L)
            let optional = pe + 24L
            let magic = half optional
            let directories = optional + (if magic = 0x20bus then 112L else 96L)
            let width = if magic = 0x20bus then 8L else 4L
            let imports = int64 (word (directories + 8L))
            let importBytes = int64 (word (directories + 12L))
            let delayed = word (directories + 104L)
            let results = ResizeArray<nativeint>()

            if
                half 0L <> 0x5a4dus
                || word pe <> 0x4550u
                || (magic <> 0x20bus && magic <> 0x10bus)
            then
                refusal <- Some "loaded native image has an unsupported PE header"
            elif width <> int64 IntPtr.Size then
                refusal <- Some "loaded native image has a different pointer width"
            elif delayed <> 0u then
                refusal <- Some "loaded non-system image has delay imports"
            elif imports = 0L && importBytes <> 0L then
                refusal <- Some "loaded native image has an invalid import directory"
            elif imports <> 0L && require imports importBytes then
                let mutable descriptor = imports
                let mutable finished = false

                while not finished && refusal.IsNone do
                    if descriptor > imports + importBytes - 20L then
                        refusal <- Some "loaded native image has an unterminated import directory"
                    else
                        let lookup = word descriptor
                        let name = word (descriptor + 12L)
                        let firstThunk = word (descriptor + 16L)

                        if lookup = 0u && name = 0u && firstThunk = 0u then
                            finished <- true
                        elif name = 0u || firstThunk = 0u then
                            refusal <- Some "loaded native image has an incomplete import descriptor"
                        else
                            let mutable thunk = int64 firstThunk
                            let mutable ended = false

                            while not ended && refusal.IsNone do
                                if require thunk width then
                                    let address = Marshal.ReadIntPtr(image, int thunk)

                                    if address = 0n then
                                        ended <- true
                                    else
                                        let mutable provider = 0n
                                        // FROM_ADDRESS | UNCHANGED_REFCOUNT: borrowed handles
                                        // belong to the selected LLVM image's import lifetime.
                                        if moduleAtAddress (6u, address, &provider) && provider <> 0n then
                                            results.Add provider
                                        else
                                            refusal <- Some "loaded native import has no address-selected image"

                                    thunk <- thunk + width

                        descriptor <- descriptor + 20L

            match refusal with
            | Some reason -> Error reason
            | None -> Ok(List.ofSeq results)

    let private nativeClosure image =
        let pending = Queue<nativeint>()
        let observed = HashSet<nativeint>()
        let files = ResizeArray<string * nativeint>()
        let mutable refusal = None
        pending.Enqueue image

        while pending.Count > 0 && refusal.IsNone do
            let current = pending.Dequeue()

            if observed.Add current then
                match loadedPath current with
                | Error reason -> refusal <- Some reason
                | Ok path ->
                    files.Add(path, current)

                    if not (systemImage path) then
                        match importedImages current with
                        | Error reason -> refusal <- Some(path + ": " + reason)
                        | Ok imports -> imports |> List.iter pending.Enqueue

        match refusal with
        | Some reason -> Error reason
        | None -> Ok(List.ofSeq files)

    let private llvmAlreadyLoaded () =
        use currentProcess = Process.GetCurrentProcess()

        currentProcess.Modules
        |> Seq.cast<ProcessModule>
        |> Seq.exists (fun image ->
            let mutable address = 0n
            NativeLibrary.TryGetExport(image.BaseAddress, "LLVMContextCreate", &address))

    let private initialization =
        lazy
            let key = "LLVMSharp.Interop.DisableResolveLibraryHook"
            let original = AppContext.GetData key

            let disabled =
                match original with
                | :? bool as value -> value
                | :? string as value ->
                    match Boolean.TryParse value with
                    | true, value -> value
                    | false, _ -> false
                | _ -> false

            let mutable image = 0n

            let mutable ownership =
                Error "native image resolver is not qualified on this platform"

            if OperatingSystem.IsWindows() then
                if llvmAlreadyLoaded () then
                    ownership <- Error "LLVM was loaded before Buk native initialization"
                else
                    AppContext.SetData(key, true)

                    try
                        try
                            // Force the vendor initializer before installing our resolver. If
                            // its resolver already owns this assembly, refusal leaves it intact.
                            RuntimeHelpers.RunClassConstructor typeof<LLVM>.TypeHandle
                            let gate = obj ()

                            let resolver =
                                DllImportResolver(fun name assembly search ->
                                    if name <> "libLLVM" then
                                        0n
                                    else
                                        lock gate (fun () ->
                                            if image = 0n then
                                                let alternatives = if disabled then [] else [ "LLVM-C.dll" ]

                                                for alternative in alternatives do
                                                    if image = 0n then
                                                        NativeLibrary.TryLoad(alternative, assembly, search, &image)
                                                        |> ignore

                                                if image = 0n then
                                                    image <- NativeLibrary.Load(name, assembly, search)

                                            image))

                            NativeLibrary.SetDllImportResolver(typeof<LLVM>.Assembly, resolver)

                            ownership <-
                                if llvmAlreadyLoaded () then
                                    Error "LLVM was loaded while Buk established resolver ownership"
                                else
                                    Ok()
                        with :? InvalidOperationException ->
                            ownership <- Error "LLVM assembly resolver was already owned"
                    finally
                        AppContext.SetData(key, original)

            LLVM.InitializeX86TargetInfo()
            LLVM.InitializeX86Target()
            LLVM.InitializeX86TargetMC()
            LLVM.InitializeX86AsmPrinter()
            ownership |> Result.map (fun () -> image)

    let withNativeImageFiles bind =
        initialization.Value
        |> Result.bind (fun image ->
            nativeClosure image
            |> Result.bind (fun files ->
                // LLVMSharp is the pinned managed facade even when its current native
                // calls use Interop directly; let the CLR resolve that actual assembly.
                let managed =
                    [ typeof<LLVM>.Assembly; Reflection.Assembly.Load "LLVMSharp" ]
                    |> List.map (fun assembly -> assembly.Location, Marshal.GetHINSTANCE assembly.ManifestModule)

                if
                    managed
                    |> List.exists (fun (path, address) ->
                        String.IsNullOrWhiteSpace path || address = 0n || address = -1n)
                then
                    Error "LLVM managed image backing is unavailable"
                else
                    bind (managed @ files)))

    let nativeImageFiles () =
        withNativeImageFiles (List.map fst >> Ok)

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
            initialization.Force() |> ignore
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

    // The plan holds the existing worker permit through every native context and inspection.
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
            withModuleCore
                verifyEachPass
                needsTargetMachine
                captureInspection
                plan
                partition
                cleanupState
                (action cleanupState)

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

    let private runPlan
        (workers: WorkerBudget)
        cancellation
        functionSymbols
        emitStartup
        provided
        required
        unit
        emit
        merge
        =
        workers.Run(
            cancellation,
            fun () ->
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
        )

    let private renderWith workers cancellation verifyEachPass functionSymbols emitStartup provided required unit =
        runPlan
            workers
            cancellation
            functionSymbols
            emitStartup
            provided
            required
            unit
            (fun plan partition ->
                withPartition verifyEachPass false false plan partition (fun _ _ _ _ renderText _ -> Ok(renderText ())))
            (fun _ texts -> linkInspection texts)

    let render workers cancellation verifyEachPass (unit: VerifiedCodegenUnit) =
        renderWith workers cancellation verifyEachPass (Abi.value unit).CExports true None [] unit

    let renderLibrary workers cancellation verifyEachPass functionSymbols unit =
        renderWith
            workers
            cancellation
            verifyEachPass
            functionSymbols
            false
            (Some (Abi.value unit).Runtime.AsyncAbiSymbol)
            []
            unit

    let renderWithAsyncAbiAnchors workers cancellation verifyEachPass required unit =
        renderWith workers cancellation verifyEachPass (Abi.value unit).CExports true None required unit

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

    let private emitObjectWith
        workers
        cancellation
        verifyEachPass
        captureInspection
        functionSymbols
        emitStartup
        provided
        required
        unit
        =
        runPlan
            workers
            cancellation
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
