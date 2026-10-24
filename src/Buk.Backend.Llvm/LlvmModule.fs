// What this file is:
// LlvmModule is the native context, module and object-emission lifetime owner.
// What it does:
// Emits the sealed plan's ordered support/bucket modules and checks captured cleanup work
// before admitting their object set. Inspection links complete modules into verified LLVM IR.
// Why and how:
// The same lazy initialization fixes one Interop resolver and selected native handle.
// Callback-scoped image observations follow actual ordinary/delay IAT targets.
// Initial delay completion uses the importing image; current checks never repair slots.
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
open System.Threading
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

[<RequireQualifiedAccess>]
type NativeImageCohort =
    | Managed
    | NativeDependency
    | WindowsSystem

[<RequireQualifiedAccess>]
type NativeImportKind =
    | Ordinary
    | Delay

type NativeImageFile =
    { Path: string
      Address: nativeint
      Cohort: NativeImageCohort }

type NativeImportBinding =
    { SourcePath: string
      IatRva: uint32
      ProviderPath: string
      TargetRva: uint32
      Kind: NativeImportKind }

type NativeDelayModuleBinding =
    { SourcePath: string
      SlotRva: uint32
      ModulePath: string }

/// Actual mapped imports borrowed for one callback. A refusal is permanent for
/// that observation, including after its callback ends; it grants no file identity.
[<Sealed>]
type NativeImageObservation
    internal
    (
        files: NativeImageFile list,
        bindings: NativeImportBinding list,
        moduleBindings: NativeDelayModuleBinding list,
        check: unit -> Result<unit, string>
    ) =
    let mutable live = 1
    let mutable refusal: string = null

    member _.Files = files
    member _.Bindings = bindings
    member _.ModuleBindings = moduleBindings

    member _.IsCurrent() =
        if System.Threading.Volatile.Read(&live) = 0 then
            Error "native image observation is closed"
        elif not (isNull (System.Threading.Volatile.Read(&refusal))) then
            Error refusal
        else
            match check () with
            | Error reason ->
                System.Threading.Interlocked.CompareExchange(&refusal, reason, null) |> ignore
                Error refusal
            | Ok() when System.Threading.Volatile.Read(&live) = 0 -> Error "native image observation is closed"
            | Ok() when not (isNull (System.Threading.Volatile.Read(&refusal))) -> Error refusal
            | Ok() -> Ok()

    member internal _.Close() =
        System.Threading.Interlocked.Exchange(&live, 0) |> ignore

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

    [<DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")>]
    extern nativeint private currentProcessHandle()

    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode)>]
    extern uint32 private GetSystemDirectoryW(StringBuilder path, uint32 capacity)

    [<DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)>]
    extern int private ResolveDelayLoadsFromDll(nativeint parent, string name, uint32 flags)

    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type private MemoryInformation =
        { Base: nativeint
          AllocationBase: nativeint
          AllocationProtect: uint32
          RegionSize: unativeint
          State: uint32
          Protect: uint32
          Kind: uint32 }

    [<DllImport("kernel32.dll")>]
    extern unativeint private VirtualQuery(nativeint address, MemoryInformation& information, unativeint length)

    // An ordinary-length path is read into a small buffer first; only a path that fills it
    // is read again at the full long-path capacity, whose truncation still refuses.
    let private loadedPath image =
        let read capacity =
            let path = StringBuilder(capacity: int)
            GetModuleFileNameW(image, path, uint32 path.Capacity), path

        let length, path =
            match read 520 with
            | length, _ when length >= 520u -> read 32768
            | short -> short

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
            | "ucrtbase.dll"
            // The shipped LLVM delay imports use the Windows shell/COM contracts.
            // CoTaskMemFree may forward from ole32 to combase on the current OS.
            | "shell32.dll"
            | "ole32.dll"
            | "combase.dll" -> true
            | _ -> false)

    // Read the actual mapped PE import table and resolved IAT, never an on-disk
    // replacement or a basename-selected module. The OS-loaded image supplies the
    // bound, and every offset/table termination is checked before dereferencing it.
    // How many committed-memory region queries import-table walks made on this thread: the
    // observable cost of one native observation (INT-4), read by tests only.
    let private regionQueries = new ThreadLocal<int64>()

    let regionQueryCount () = regionQueries.Value

    // The current-process pseudo handle (GetCurrentProcess) names this process without
    // opening a Process object per query; the observation itself is unchanged.
    let private imageExtent image =
        let mutable information = Unchecked.defaultof<ModuleInformation>

        if
            not (
                K32GetModuleInformation(
                    currentProcessHandle (),
                    image,
                    &information,
                    uint32 (Marshal.SizeOf<ModuleInformation>())
                )
            )
        then
            Error "loaded image extent is unavailable"
        elif information.Base <> image || information.Size = 0u then
            Error "loaded image extent does not match its base"
        else
            Ok information

    // One PE/IAT reader supplies both initial completion and read-only current
    // observations. Every read also checks committed readable mapped pages: an
    // in-range RVA can still name an inaccessible gap in a malformed image.
    let private importedImages completeDelay path image =
        imageExtent image
        |> Result.bind (fun information ->
            let size = int64 information.Size
            let mutable refusal = None
            // The last region this walk found committed, readable and owned by the image.
            // A read inside it needs no second query: the walk reads the table bytes one
            // name character or slot at a time, and each query returns the whole region.
            let mutable readableStart = 0L
            let mutable readableFinish = 0L
            // Many slots resolve to one provider; this walk reads its path and extent once.
            let providers =
                Dictionary<nativeint, Result<string, string> * Result<ModuleInformation, string>>()

            let providerImage provider =
                match providers.TryGetValue provider with
                | true, observed -> observed
                | false, _ ->
                    let observed = loadedPath provider, imageExtent provider
                    providers[provider] <- observed
                    observed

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
                    let mutable cursor = int64 image + offset
                    let finish = cursor + count

                    if cursor >= readableStart && finish <= readableFinish then
                        cursor <- finish

                    while cursor < finish && refusal.IsNone do
                        let mutable page = Unchecked.defaultof<MemoryInformation>

                        regionQueries.Value <- regionQueries.Value + 1L

                        if
                            VirtualQuery(nativeint cursor, &page, unativeint (Marshal.SizeOf<MemoryInformation>())) = 0un
                            || page.State <> 0x1000u
                            || page.Protect &&& 0x101u <> 0u
                            || not (List.contains (page.Protect &&& 0xffu) [ 0x2u; 0x4u; 0x8u; 0x20u; 0x40u; 0x80u ])
                            || page.AllocationBase <> image
                            || int64 page.Base + int64 page.RegionSize <= cursor
                        then
                            refusal <- Some "loaded image import table is not readable mapped memory"
                        else
                            readableStart <- int64 page.Base
                            readableFinish <- int64 page.Base + int64 page.RegionSize
                            cursor <- min finish readableFinish

                    refusal.IsNone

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

            // Validates the printable, terminated, nonempty name; its text is built only when
            // the caller reads it (import names are validated and discarded).
            let asciiLength offset =
                let mutable length = 0
                let mutable cursor = offset
                let mutable ended = false

                while not ended && refusal.IsNone && length < 32768 do
                    if require cursor 1L then
                        let value = Marshal.ReadByte(image, int cursor)

                        if value = 0uy then
                            ended <- true
                        elif value < 32uy || value > 126uy then
                            refusal <- Some "loaded image import name is not ASCII"
                        else
                            length <- length + 1

                        cursor <- cursor + 1L

                if not ended || length = 0 then
                    refusal <- Some "loaded image import name is empty or unterminated"

                length

            let ascii offset =
                let length = asciiLength offset

                if refusal.IsNone then
                    Marshal.PtrToStringAnsi(nativeint (int64 image + offset), length)
                else
                    ""

            let pe = int64 (word 60L)
            let optional = pe + 24L
            let magic = half optional
            let directories = optional + (if magic = 0x20bus then 112L else 96L)
            let width = if magic = 0x20bus then 8L else 4L
            let optionalBytes = int64 (half (pe + 20L))
            let directoryCount = word (directories - 4L)
            let results = ResizeArray<NativeImportBinding * nativeint>()
            let delayedModules = ResizeArray<NativeDelayModuleBinding * nativeint>()

            let directory index =
                if uint32 index >= directoryCount then
                    0L, 0L
                elif directories + int64 (index + 1) * 8L > optional + optionalBytes then
                    refusal <- Some "loaded image directory exceeds its optional header"
                    0L, 0L
                else
                    int64 (word (directories + int64 index * 8L)), int64 (word (directories + int64 index * 8L + 4L))

            let targets kind lookup firstThunk =
                let mutable slot = int64 firstThunk
                let mutable source = int64 lookup
                let mutable ended = false

                while not ended && refusal.IsNone do
                    if require slot width && (source = 0L || require source width) then
                        let address = Marshal.ReadIntPtr(image, int slot)

                        let symbol =
                            if source = 0L then
                                address
                            else
                                Marshal.ReadIntPtr(image, int source)

                        if address = 0n then
                            if symbol <> 0n then
                                refusal <- Some "loaded image import tables terminate at different slots"

                            ended <- true
                        elif symbol = 0n then
                            refusal <- Some "loaded image import lookup ended before its IAT"
                        else
                            if source <> 0L then
                                let bits = uint64 symbol
                                let ordinal = if width = 8L then 0x8000000000000000UL else 0x80000000UL

                                if bits &&& ordinal = 0UL then
                                    if bits > uint64 UInt32.MaxValue then
                                        refusal <- Some "loaded image import name RVA is invalid"
                                    elif require (int64 bits) 2L then
                                        asciiLength (int64 bits + 2L) |> ignore
                                elif bits &&& ~~~(ordinal ||| 0xffffUL) <> 0UL then
                                    refusal <- Some "loaded image import ordinal is invalid"

                            if refusal.IsNone then
                                let mutable provider = 0n
                                // FROM_ADDRESS | UNCHANGED_REFCOUNT: this is borrowed
                                // import lifetime, never a comparison load or FreeLibrary.
                                if
                                    not (moduleAtAddress (6u, address, &provider))
                                    || provider = 0n
                                    || provider = image
                                then
                                    refusal <- Some "loaded native import is unresolved or has no actual provider"
                                else
                                    match providerImage provider with
                                    | Ok providerPath, Ok extent ->
                                        let target = int64 address - int64 provider

                                        if target < 0L || target >= int64 extent.Size then
                                            refusal <- Some "loaded native import target is outside its provider"
                                        else
                                            results.Add(
                                                { SourcePath = path
                                                  IatRva = uint32 slot
                                                  ProviderPath = providerPath
                                                  TargetRva = uint32 target
                                                  Kind = kind },
                                                provider
                                            )
                                    | Error reason, _
                                    | _, Error reason -> refusal <- Some reason

                        slot <- slot + width

                        if source <> 0L then
                            source <- source + width

            let imports, importBytes = directory 1
            let delayed, delayBytes = directory 13

            if
                half 0L <> 0x5a4dus
                || word pe <> 0x4550u
                || (magic <> 0x20bus && magic <> 0x10bus)
            then
                refusal <- Some "loaded native image has an unsupported PE header"
            elif width <> int64 IntPtr.Size then
                refusal <- Some "loaded native image has a different pointer width"
            elif optionalBytes < directories - optional || directoryCount > 16u then
                refusal <- Some "loaded native image has an invalid optional header"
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

                        if
                            [ 0L; 4L; 8L; 12L; 16L ]
                            |> List.forall (fun offset -> word (descriptor + offset) = 0u)
                        then
                            finished <- true
                        elif name = 0u || firstThunk = 0u then
                            refusal <- Some "loaded native image has an incomplete import descriptor"
                        else
                            asciiLength (int64 name) |> ignore
                            targets NativeImportKind.Ordinary lookup firstThunk

                        descriptor <- descriptor + 20L

            if (delayed = 0L) <> (delayBytes = 0L) then
                refusal <- Some "loaded native image has an invalid delay directory"
            elif delayed <> 0L && require delayed delayBytes then
                let mutable descriptor = delayed
                let mutable finished = false

                while not finished && refusal.IsNone do
                    if descriptor > delayed + delayBytes - 32L then
                        refusal <- Some "loaded native image has an unterminated delay directory"
                    else
                        let fields = Array.init 8 (fun index -> word (descriptor + int64 index * 4L))

                        if fields |> Array.forall ((=) 0u) then
                            finished <- true
                        elif fields[0] <> 1u || fields[6] <> 0u || fields[7] <> 0u then
                            refusal <-
                                Some "loaded native image has unsupported delay attributes, binding or unload state"
                        elif fields[1] = 0u || fields[2] = 0u || fields[3] = 0u || fields[4] = 0u then
                            refusal <- Some "loaded native image has an incomplete delay descriptor"
                        else
                            let name = ascii (int64 fields[1])
                            // Validate BOTH complete mapped tables before the platform loader
                            // can follow them. Initial slots may still point to local stubs.
                            let mutable index = 0L
                            let mutable ended = false

                            while not ended && refusal.IsNone do
                                let iat = int64 fields[3] + index * width
                                let lookup = int64 fields[4] + index * width

                                if require iat width && require lookup width then
                                    let target = Marshal.ReadIntPtr(image, int iat)
                                    let symbol = Marshal.ReadIntPtr(image, int lookup)
                                    ended <- symbol = 0n

                                    // LLVM ships an optional, entirely empty BIAT with
                                    // timestamp zero. It supplies no bound target; any
                                    // populated/short/out-of-bounds table remains refused.
                                    if fields[5] <> 0u then
                                        let bound = int64 fields[5] + index * width

                                        if require bound width && Marshal.ReadIntPtr(image, int bound) <> 0n then
                                            refusal <- Some "loaded image has a populated bound delay import table"

                                    if (target = 0n) <> ended then
                                        refusal <- Some "loaded image delay tables terminate at different slots"
                                    elif not ended then
                                        let bits = uint64 symbol
                                        let ordinal = if width = 8L then 0x8000000000000000UL else 0x80000000UL

                                        if bits &&& ordinal = 0UL then
                                            if bits > uint64 UInt32.MaxValue then
                                                refusal <- Some "loaded image delay name RVA is invalid"
                                            elif require (int64 bits) 2L then
                                                asciiLength (int64 bits + 2L) |> ignore
                                        elif bits &&& ~~~(ordinal ||| 0xffffUL) <> 0UL then
                                            refusal <- Some "loaded image delay ordinal is invalid"

                                    index <- index + 1L

                            if refusal.IsNone && require (int64 fields[2]) width then
                                if completeDelay then
                                    let status = ResolveDelayLoadsFromDll(image, name, 0u)

                                    if status <> 0 then
                                        refusal <- Some $"loaded image delay completion failed with status {status}"

                                if refusal.IsNone then
                                    let dependency = Marshal.ReadIntPtr(image, int fields[2])

                                    // NULL means unresolved, not the executable: Windows
                                    // module-name APIs accept NULL as the current process.
                                    let moduleImage =
                                        if dependency = 0n || dependency = -1n || dependency = image then
                                            Error "loaded delay import has no valid mapped module handle"
                                        else
                                            imageExtent dependency |> Result.bind (fun _ -> loadedPath dependency)

                                    match moduleImage with
                                    | Ok modulePath ->
                                        delayedModules.Add(
                                            { SourcePath = path
                                              SlotRva = fields[2]
                                              ModulePath = modulePath },
                                            dependency
                                        )
                                    | Error reason -> refusal <- Some reason

                                    targets NativeImportKind.Delay fields[4] fields[3]

                        descriptor <- descriptor + 32L

            match refusal with
            | Some reason -> Error reason
            | None -> Ok(List.ofSeq results, List.ofSeq delayedModules))

    let private nativeClosure completeDelay image =
        let pending = Queue<nativeint>()
        let observed = HashSet<nativeint>()
        let files = ResizeArray<NativeImageFile>()
        let bindings = ResizeArray<NativeImportBinding>()
        let moduleBindings = ResizeArray<NativeDelayModuleBinding>()
        let mutable refusal = None
        pending.Enqueue image

        while pending.Count > 0 && refusal.IsNone do
            let current = pending.Dequeue()

            if observed.Add current then
                match loadedPath current with
                | Error reason -> refusal <- Some reason
                | Ok path ->
                    let cohort =
                        if systemImage path then
                            NativeImageCohort.WindowsSystem
                        else
                            NativeImageCohort.NativeDependency

                    files.Add
                        { Path = path
                          Address = current
                          Cohort = cohort }

                    if not (systemImage path) then
                        match importedImages completeDelay path current with
                        | Error reason -> refusal <- Some(path + ": " + reason)
                        | Ok(imports, delayedModules) ->
                            for binding, provider in imports do
                                bindings.Add binding
                                pending.Enqueue provider

                            for binding, provider in delayedModules do
                                moduleBindings.Add binding
                                pending.Enqueue provider

        match refusal with
        | Some reason -> Error reason
        | None ->
            Ok(
                files
                |> Seq.sortWith (fun left right -> StringComparer.Ordinal.Compare(left.Path, right.Path))
                |> List.ofSeq,
                // Ordinal path then RVA: the order F# structural comparison gives these keys,
                // without boxing a tuple comparison per pair.
                bindings
                |> Seq.sortWith (fun left right ->
                    match String.CompareOrdinal(left.SourcePath, right.SourcePath) with
                    | 0 -> compare left.IatRva right.IatRva
                    | order -> order)
                |> List.ofSeq,
                moduleBindings
                |> Seq.sortWith (fun left right ->
                    match String.CompareOrdinal(left.SourcePath, right.SourcePath) with
                    | 0 -> compare left.SlotRva right.SlotRva
                    | order -> order)
                |> List.ofSeq
            )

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

    let withNativeImageObservation bind =
        // Classify preparation only. The callback's domain Error, exception or
        // cancellation is its original outcome and never permission to rerun it.
        let prepared =
            try
                initialization.Value
                |> Result.bind (fun image ->
                    nativeClosure true image
                    |> Result.bind (fun (files, bindings, moduleBindings) ->
                        // LLVMSharp is the pinned managed facade even when its current native
                        // calls use Interop directly; let the CLR resolve that actual assembly.
                        let managed =
                            [ typeof<LLVM>.Assembly; Reflection.Assembly.Load "LLVMSharp" ]
                            |> List.map (fun assembly ->
                                { Path = assembly.Location
                                  Address = Marshal.GetHINSTANCE assembly.ManifestModule
                                  Cohort = NativeImageCohort.Managed })

                        if
                            managed
                            |> List.exists (fun file ->
                                String.IsNullOrWhiteSpace file.Path || file.Address = 0n || file.Address = -1n)
                        then
                            Error "LLVM managed image backing is unavailable"
                        else
                            let check () =
                                nativeClosure false image
                                |> Result.bind (fun (currentFiles, currentBindings, currentModules) ->
                                    if
                                        currentFiles <> files
                                        || currentBindings <> bindings
                                        || currentModules <> moduleBindings
                                    then
                                        Error "native image files or import bindings changed"
                                    elif managed |> List.exists (fun file -> not (File.Exists file.Path)) then
                                        Error "LLVM managed image backing is unavailable"
                                    else
                                        Ok())

                            Ok(NativeImageObservation(managed @ files, bindings, moduleBindings, check))))
            with
            | :? DllNotFoundException as problem -> Error problem.Message
            | :? EntryPointNotFoundException as problem -> Error problem.Message
            | :? IOException as problem -> Error problem.Message
            | :? UnauthorizedAccessException as problem -> Error problem.Message

        match prepared with
        | Error reason -> Error reason
        | Ok observation ->
            try
                Ok(bind observation)
            finally
                observation.Close()

    let withNativeImageFiles bind =
        withNativeImageObservation (fun observation ->
            observation.Files |> List.map (fun file -> file.Path, file.Address) |> bind)
        |> Result.bind id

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

    // Native target machines created and not yet disposed (test instrumentation).
    let mutable private liveMachines = 0

    let liveTargetMachines () = Volatile.Read(&liveMachines)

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
                    Interlocked.Increment(&liveMachines) |> ignore
                    Ok machine)

    // A machine is reused per target/policy identity; machines of one key are configuration-
    // identical, so which one a partition rents never changes its bytes (T5.5). Retained counts
    // only the machines parked in Machines.
    type private MachineSlot =
        { Machines: System.Collections.Concurrent.ConcurrentStack<LLVMTargetMachineRef>
          mutable Retained: int }

    // One process pool, not per-thread state: a partition rents a machine on its emitting thread
    // and returns it afterwards, and at most the process worker ceiling stays parked per key; the
    // surplus is disposed. Retired worker threads therefore strand no native machine in the
    // long-lived compile host. Creation failures are not pooled.
    let private machinePool =
        System.Collections.Concurrent.ConcurrentDictionary<string, MachineSlot>(StringComparer.Ordinal)

    let private machineRetention = WorkerBudget.shared.Capacity

    let private disposeMachine (machine: LLVMTargetMachineRef) =
        Interlocked.Decrement(&liveMachines) |> ignore
        LLVM.DisposeTargetMachine(LLVMTargetMachineRef.op_Implicit machine)

    let private withTargetMachine unit (action: LLVMTargetMachineRef -> Result<'T, string>) =
        let facts = Abi.value unit
        let policy = facts.Policy

        let key =
            String.concat
                "\n"
                [ facts.Abi.Target.Triple
                  policy.TargetCpu
                  policy.TargetFeatures
                  policy.CodegenOptLevel
                  policy.RelocationModel
                  policy.CodeModel ]

        let slot =
            machinePool.GetOrAdd(
                key,
                fun _ ->
                    { Machines = System.Collections.Concurrent.ConcurrentStack()
                      Retained = 0 }
            )

        let rented =
            match slot.Machines.TryPop() with
            | true, machine ->
                Interlocked.Decrement(&slot.Retained) |> ignore
                Ok machine
            | false, _ -> targetMachine unit

        rented
        |> Result.bind (fun machine ->
            try
                action machine
            finally
                // The count is reserved before the push, so parked machines never exceed it.
                if Interlocked.Increment(&slot.Retained) <= machineRetention then
                    slot.Machines.Push machine
                else
                    Interlocked.Decrement(&slot.Retained) |> ignore
                    disposeMachine machine)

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

                            // An oracle build poisons dead stack frames after the pipeline
                            // (LlvmStorage.poisonDeadFrames); a Production build never runs it.
                            let oracle = LlvmStorage.oracleEnabled facts

                            match pipeline with
                            // No pass ran: the module is exactly the one verified above.
                            | None when not oracle -> act ()
                            | _ ->
                                (match pipeline with
                                 | Some value -> optimize verifyEachPass llvmModule machine value
                                 | None -> Ok())
                                |> Result.map (fun () ->
                                    if oracle then
                                        LlvmStorage.poisonDeadFrames llvmModule)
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
                            withTargetMachine unit run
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

    // Partitions emit in parallel under the budget (one context/module per
    // partition, one pooled target machine per worker); outcomes land in
    // plan-indexed slots. The canonical merge replays the serial semantics
    // exactly: in plan order, the global cleanup check over each prefix and
    // the partition's own result, first failure wins, and merge (admission)
    // runs only after the complete check passes.
    let private runPlan
        (workers: WorkerBudget)
        jobs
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
                    let partitions = EmissionPlan.partitions plan |> List.toArray

                    let outcomes =
                        workers.Map(jobs, cancellation, partitions, fun partition -> emit plan partition)

                    let results = ResizeArray<_>()
                    let receipts = ResizeArray<CleanupWorkReceipt>()
                    let mutable failure = None

                    for result, receipt in outcomes do
                        if failure.IsNone then
                            receipts.Add receipt

                            match EmissionPlan.checkCleanupWork (List.ofSeq receipts), result with
                            | Error problem, _
                            | Ok(), Error problem -> failure <- Some problem
                            | Ok(), Ok result -> results.Add result

                    match failure with
                    | Some problem -> Error problem
                    | None -> merge plan (List.ofSeq results))
        )

    let private renderWith workers jobs cancellation verifyEachPass functionSymbols emitStartup provided required unit =
        runPlan
            workers
            jobs
            cancellation
            functionSymbols
            emitStartup
            provided
            required
            unit
            (fun plan partition ->
                withPartition verifyEachPass false false plan partition (fun _ _ _ _ renderText _ -> Ok(renderText ())))
            (fun _ texts -> linkInspection texts)

    let render workers jobs cancellation verifyEachPass (unit: VerifiedCodegenUnit) =
        renderWith workers jobs cancellation verifyEachPass (Abi.value unit).CExports true None [] unit

    let renderLibrary workers jobs cancellation verifyEachPass functionSymbols unit =
        renderWith
            workers
            jobs
            cancellation
            verifyEachPass
            functionSymbols
            false
            (Some (Abi.value unit).Runtime.AsyncAbiSymbol)
            []
            unit

    let renderWithAsyncAbiAnchors workers jobs cancellation verifyEachPass required unit =
        renderWith workers jobs cancellation verifyEachPass (Abi.value unit).CExports true None required unit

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
        jobs
        (partitionCache: NativePartitionCache option)
        cancellation
        verifyEachPass
        captureInspection
        functionSymbols
        emitStartup
        provided
        required
        unit
        =
        // Inspection is an explicit diagnostic route: it always emits fresh
        // (a cached object carries no LLVM text) and never publishes.
        let cache = if captureInspection then None else partitionCache

        runPlan
            workers
            jobs
            cancellation
            functionSymbols
            emitStartup
            provided
            required
            unit
            (fun plan partition ->
                let cached =
                    cache
                    |> Option.bind (fun cache -> cache.Load(EmissionPlan.codegenIdentity partition))
                    |> Option.filter (fun object ->
                        object.PartitionKey = EmissionPlan.partitionKey partition
                        && object.CodegenIdentity = EmissionPlan.codegenIdentity partition
                        && object.ImageIdentity = NativeObjects.imageIdentity object.Image)

                match cached with
                | Some object -> Ok(object, None, 0, false), object.CleanupWork
                | None ->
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

                                object, inspection, renderCount (), true)))
            (fun plan results ->
                EmissionPlan.admitObjects plan (results |> List.map (fun (object, _, _, _) -> object))
                |> Result.bind (fun objects ->
                    // Fresh leaves publish only now: the complete set has
                    // passed canonical cleanup admission, so no leaf of a
                    // refused set reaches the cache.
                    match cache with
                    | Some cache ->
                        for object, _, _, fresh in results do
                            if fresh then
                                cache.Publish object
                    | None -> ()

                    let inspection =
                        if captureInspection then
                            let texts = results |> List.map (fun (_, inspection, _, _) -> Option.get inspection)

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
                            (results |> List.sumBy (fun (_, _, count, _) -> count))
                            + (if captureInspection then 2 else 0)
                          CodegenIdentity = CodegenPolicy.identity (Abi.value unit).Policy
                          Objects = objects })))

    let emitObject workers jobs cache cancellation verifyEachPass (unit: VerifiedCodegenUnit) =
        emitObjectWith workers jobs cache cancellation verifyEachPass false (Abi.value unit).CExports true None [] unit

    let emitObjectWithAsyncAbiAnchors workers jobs cache cancellation verifyEachPass required unit =
        emitObjectWith
            workers
            jobs
            cache
            cancellation
            verifyEachPass
            false
            (Abi.value unit).CExports
            true
            None
            required
            unit

    let emitLibraryObject workers jobs cache cancellation verifyEachPass functionSymbols unit =
        emitObjectWith
            workers
            jobs
            cache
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
        jobs
        cache
        cancellation
        verifyEachPass
        functionSymbols
        provided
        required
        unit
        =
        emitObjectWith
            workers
            jobs
            cache
            cancellation
            verifyEachPass
            false
            functionSymbols
            false
            (Some provided)
            required
            unit

    // Explicit inspections use the same admitted emission and native lifetime.
    // Only managed strings and bytes survive the module, target machine and directory.
    let emitInspectedObject workers jobs cache cancellation verifyEachPass (unit: VerifiedCodegenUnit) =
        emitObjectWith workers jobs cache cancellation verifyEachPass true (Abi.value unit).CExports true None [] unit

    let emitInspectedObjectWithAsyncAbiAnchors workers jobs cache cancellation verifyEachPass required unit =
        emitObjectWith
            workers
            jobs
            cache
            cancellation
            verifyEachPass
            true
            (Abi.value unit).CExports
            true
            None
            required
            unit

    let emitInspectedLibraryObject workers jobs cache cancellation verifyEachPass functionSymbols unit =
        emitObjectWith
            workers
            jobs
            cache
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
        jobs
        cache
        cancellation
        verifyEachPass
        functionSymbols
        provided
        required
        unit
        =
        emitObjectWith
            workers
            jobs
            cache
            cancellation
            verifyEachPass
            true
            functionSymbols
            false
            (Some provided)
            required
            unit
