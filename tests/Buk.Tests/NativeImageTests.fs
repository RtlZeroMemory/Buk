// What this file is:
// Isolated startup and held-backing proofs for the fixed LLVM image cohort.
// What it does:
// Runs actual default/disabled/prior/custom/late resolver paths in fresh processes,
// checks every observed image through the owning lease, and compares emitted bytes.
// Why and how:
// An assembly resolver is process-once state. Each child uses its own actual LLVM
// toolchain copy so replacement probes never change another test's loaded files.
namespace Buk.Tests

open System
open System.Diagnostics
open System.Collections.Generic
open System.IO
open System.Runtime.InteropServices
open System.Text
open System.Threading
open System.Threading.Tasks
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open LLVMSharp.Interop
open Xunit

// The isolated fixture temporarily writes one actual mapped slot and restores
// its original bytes/protection before another LLVM call can consume it.
module private NativeImageMutation =
    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool VirtualProtect(nativeint address, unativeint size, uint32 protection, uint32& previous)


[<Trait("Slice", "backend"); Trait("Category", "NativeImages")>]
type NativeImageTests() =
    static member private ChangeMapped(address: nativeint, replacement: byte array, action: unit -> 'T) =
        let original = Array.zeroCreate<byte> replacement.Length
        Marshal.Copy(address, original, 0, original.Length)
        let mutable protection = 0u
        Assert.True(NativeImageMutation.VirtualProtect(address, unativeint replacement.Length, 0x4u, &protection))

        try
            Marshal.Copy(replacement, 0, address, replacement.Length)
            action ()
        finally
            Marshal.Copy(original, 0, address, original.Length)
            let mutable discarded = 0u
            Assert.True(NativeImageMutation.VirtualProtect(address, unativeint original.Length, protection, &discarded))

    static member private ChangeSlot
        (observation: NativeImageObservation, sourcePath: string, rva: uint32, address: nativeint, action: unit -> 'T)
        =
        let source = observation.Files |> List.find (fun file -> file.Path = sourcePath)
        let slot = source.Address + nativeint rva

        let replacement =
            if IntPtr.Size = 8 then
                BitConverter.GetBytes(address.ToInt64())
            else
                BitConverter.GetBytes(address.ToInt32())

        NativeImageTests.ChangeMapped(slot, replacement, action)

    static member private Emit() =
        let bound =
            Helpers.bind "module Main; func Answer(): i32 { return 42; } export func Main(): i32 { return Answer(); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let ready =
            Pipeline.lower builtins hir
            |> Pipeline.instantiate
            |> Result.bind Pipeline.specialize
            |> Result.bind Pipeline.primitive
            |> Result.bind Pipeline.codegenReady
            |> Helpers.get

        let unit = Abi.planVerified Helpers.target ready |> Helpers.get

        Backend.emitVerifiedObject Buk.Base.WorkerBudget.shared System.Threading.CancellationToken.None false unit
        |> Helpers.get

    // This child changes only its own mapped LLVM copy. Malformed initial inputs
    // must refuse before the loader follows them; current checks never repair.
    member _.HostileProbe(mode: string, _directory: string) =
        let first = NativeImageTests.Emit()

        if mode = "api-unavailable" then
            use currentProcess = Process.GetCurrentProcess()

            let image =
                currentProcess.Modules
                |> Seq.cast<ProcessModule>
                |> Seq.find (fun image -> Path.GetFileName(image.FileName) = "libLLVM.dll")

            let mutable export = 0n
            Assert.False(NativeLibrary.TryGetExport(image.BaseAddress, "GetModuleFileNameW", &export))
            // A real mapped image without the required platform export exercises
            // EntryPointNotFound at the native observation boundary only.
            NativeLibrary.SetDllImportResolver(
                typeof<BackendArtifact>.Assembly,
                DllImportResolver(fun name _ _ -> if name = "kernel32.dll" then image.BaseAddress else 0n)
            )

            let mutable entered = 0
            let result = Backend.withNativeImageObservation (fun _ -> entered <- entered + 1)
            Assert.True(result.IsError)
            Assert.Equal(0, entered)
        else
            Backend.withNativeImageObservation (fun observation ->
                use lease = ToolchainFileLease.hold ()
                Assert.True((CompilerBuildIdentity.nativeImageFor lease observation).IsOk)

                let source =
                    observation.Files
                    |> List.find (fun file -> Path.GetFileName file.Path = "libLLVM.dll")

                let read offset =
                    uint32 (Marshal.ReadInt32(source.Address + nativeint offset))

                let pe = read 60u
                let optional = pe + 24u
                Assert.Equal(0x20bus, uint16 (Marshal.ReadInt16(source.Address + nativeint optional)))
                let directory = optional + 112u + 13u * 8u
                let descriptor = read directory
                let fields = Array.init 8 (fun index -> read (descriptor + uint32 index * 4u))
                Assert.Equal(1u, fields[0])
                Assert.NotEqual(0u, fields[5])
                Assert.Equal(0n, Marshal.ReadIntPtr(source.Address + nativeint fields[5]))
                Assert.Equal(0n, Marshal.ReadIntPtr(source.Address + nativeint fields[5] + nativeint IntPtr.Size))
                Assert.Equal(0u, fields[6])
                Assert.Equal(0u, fields[7])

                let binding =
                    observation.Bindings |> List.find (fun row -> row.Kind = NativeImportKind.Delay)

                let provider =
                    observation.Files |> List.find (fun file -> file.Path = binding.ProviderPath)

                let actual = provider.Address + nativeint binding.TargetRva

                let rejected initial =
                    Assert.True(observation.IsCurrent().IsError)
                    Assert.True((CompilerBuildIdentity.nativeImageFor lease observation).IsError)

                    if initial then
                        let mutable entered = 0
                        let result = Backend.withNativeImageObservation (fun _ -> entered <- entered + 1)
                        Assert.True(result.IsError)
                        Assert.Equal(0, entered)

                let word rva value initial =
                    NativeImageTests.ChangeMapped(
                        source.Address + nativeint rva,
                        BitConverter.GetBytes(value: uint32),
                        fun () -> rejected initial
                    )

                match mode with
                | "biat-populated" ->
                    NativeImageTests.ChangeSlot(observation, source.Path, fields[5], actual, fun () -> rejected true)
                | "biat-terminator" ->
                    NativeImageTests.ChangeSlot(
                        observation,
                        source.Path,
                        fields[5] + uint32 IntPtr.Size,
                        actual,
                        fun () -> rejected true
                    )
                | "biat-short" ->
                    use currentProcess = Process.GetCurrentProcess()

                    let image =
                        currentProcess.Modules
                        |> Seq.cast<ProcessModule>
                        |> Seq.find (fun image -> image.BaseAddress = source.Address)

                    let last = uint32 (image.ModuleMemorySize - IntPtr.Size)

                    NativeImageTests.ChangeSlot(
                        observation,
                        source.Path,
                        last,
                        0n,
                        fun () -> word (descriptor + 20u) last true
                    )
                | "biat-out-of-bounds" -> word (descriptor + 20u) UInt32.MaxValue true
                | "biat-unreadable" ->
                    let address = source.Address + nativeint fields[5]
                    let mutable protection = 0u
                    Assert.True(NativeImageMutation.VirtualProtect(address, unativeint IntPtr.Size, 0x1u, &protection))

                    try
                        rejected true
                    finally
                        let mutable ignored = 0u

                        Assert.True(
                            NativeImageMutation.VirtualProtect(address, unativeint IntPtr.Size, protection, &ignored)
                        )
                | "attributes" -> word descriptor 2u true
                | "timestamp" -> word (descriptor + 28u) 1u true
                | "unload" -> word (descriptor + 24u) fields[3] true
                | "module-slot-out-of-bounds" -> word (descriptor + 8u) UInt32.MaxValue true
                | "module-self" ->
                    NativeImageTests.ChangeSlot(
                        observation,
                        source.Path,
                        fields[2],
                        source.Address,
                        fun () -> rejected false
                    )
                | "lookup-out-of-bounds" -> word (descriptor + 16u) UInt32.MaxValue true
                | "lookup-ordinal" ->
                    NativeImageTests.ChangeSlot(
                        observation,
                        source.Path,
                        fields[4],
                        nativeint 0x8000000000010001UL,
                        fun () -> rejected true
                    )
                | "iat-terminator" ->
                    NativeImageTests.ChangeSlot(
                        observation,
                        source.Path,
                        fields[3] + uint32 IntPtr.Size,
                        actual,
                        fun () -> rejected true
                    )
                | "delay-directory-short" -> word (directory + 4u) 16u true
                | "delay-directory-unterminated" -> word (directory + 4u) 32u true
                | "same-provider" ->
                    let other = NativeLibrary.GetExport(provider.Address, "SHGetFolderPathW")
                    Assert.NotEqual(actual, other)

                    NativeImageTests.ChangeSlot(
                        observation,
                        binding.SourcePath,
                        binding.IatRva,
                        other,
                        fun () -> rejected false
                    )
                | "unresolved" ->
                    NativeImageTests.ChangeSlot(
                        observation,
                        binding.SourcePath,
                        binding.IatRva,
                        1n,
                        fun () -> rejected false
                    )
                | "delay-local-stub" ->
                    NativeImageTests.ChangeSlot(
                        observation,
                        binding.SourcePath,
                        binding.IatRva,
                        source.Address,
                        fun () -> rejected false
                    )
                | "same-files-module-swap" ->
                    Assert.Equal(2, observation.ModuleBindings.Length)
                    let row = observation.ModuleBindings[0]
                    let other = observation.ModuleBindings[1]
                    Assert.NotEqual<string>(row.ModulePath, other.ModulePath)

                    let moduleImage =
                        observation.Files |> List.find (fun file -> file.Path = other.ModulePath)

                    NativeImageTests.ChangeSlot(
                        observation,
                        row.SourcePath,
                        row.SlotRva,
                        moduleImage.Address,
                        fun () -> rejected false
                    )
                | "delay-unresolved-module" ->
                    let name =
                        Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N").Substring(0, 7) + ".dll\000")

                    NativeImageTests.ChangeMapped(
                        source.Address + nativeint fields[1],
                        name,
                        fun () ->
                            NativeImageTests.ChangeSlot(
                                observation,
                                source.Path,
                                fields[2],
                                0n,
                                fun () ->
                                    rejected false
                                    let mutable entered = 0
                                    let result = Backend.withNativeImageObservation (fun _ -> entered <- entered + 1)

                                    match result with
                                    | Error reason ->
                                        printfn "NATIVE-DELAY-FAILURE:%s" reason
                                        Assert.Contains("no valid mapped module handle", reason)
                                    | Ok _ -> failwith "missing delay provider gained observation authority"

                                    Assert.Equal(0, entered)
                            )
                    )
                | _ -> failwith "unknown mapped native attack"

                Assert.True(observation.IsCurrent().IsError))
            |> Helpers.get

            Backend.withNativeImageObservation (fun observation -> Assert.Equal(Ok(), observation.IsCurrent()))
            |> Helpers.get

        let second = NativeImageTests.Emit()
        Assert.Equal(NativeObjects.identity first.Objects, NativeObjects.identity second.Objects)
        Assert.Equal(first.CodegenIdentity, second.CodegenIdentity)
        printfn "NATIVE-IMAGE-PROBE:%s" (NativeObjects.identity second.Objects |> ContentHash.value)

    member _.LibraryQueryProbe(_mode: string, directory: string) =
        // Prior native use is an actual refused cohort in both guarded and final
        // candidates, so this negative oracle remains controlling after R75 ends.
        let context = LLVMContextRef.Create()
        context.Dispose()
        let root = Path.Combine(directory, "physical-query")

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "lib/buk.toml" "[package]\nname = \"query-native-lib\"\nkind = \"library\"\nroot = \"src\"\n"
        write "lib/src/lib.buk" "module Native.Image; export func Answer(): i32 { return 42; }"

        write
            "buk.toml"
            "[package]\nname = \"query-native-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nimage = { path = \"lib\" }\n"

        write "src/main.buk" "module Main; import Native.Image.{Answer}; export func Main(): i32 { return Answer(); }"

        let request =
            { BuildRequest.ofProcess () with
                UserStore = false }

        let session, _ =
            PackageCompilation.createSessionWithPolicyMeasured
                request
                QueryLimits.defaults
                (Path.Combine(root, "buk.toml"))
                true
            |> Helpers.get

        let work =
            CompilationHost.compilationWorkMeasured request QueryLimits.defaults true
            |> Helpers.get

        let work = { work with BoundAggregateWork = true }

        let memo = LibraryCompilationMemo.create 64
        let staging = Path.Combine(root, "staging")
        Directory.CreateDirectory staging |> ignore
        let library = session.Snapshot.Dependencies |> List.exactlyOne |> snd
        let authorities = PackageCompilation.captureAuthorities work session.Snapshot

        let run () =
            // A new build-local materialization table and the SAME query identity
            // expose an erroneously retained outer physical result across requests.
            let _, _, compile =
                PackageCompilation.libraryCompiler memo work session.Snapshot staging authorities

            CompilerBuildIdentity.withNativeImages work.NativeImages (fun status ->
                Assert.True(status.IsError)
                compile library |> Helpers.get)

        let calls name =
            work.Queries.PhaseRecords()
            |> List.filter (fun row -> row.Name = name)
            |> List.sumBy _.CallCount

        let first = run ()
        Assert.Equal(1L, calls "llvm-emit")
        Assert.True(work.NativeImages.Value.IsNone)
        let firstBundle = File.ReadAllBytes first.BundlePath

        let firstImages =
            first.ObjectPaths |> List.map (File.ReadAllBytes >> ContentHash.ofBytes)

        let firstWork = work.Queries.RequestWorkTotal "mir-work"
        work.Queries.BeginRequest()
        let second = run ()
        Assert.Equal(2L, calls "llvm-emit")
        Assert.Equal(0, LibraryCompilationMemo.count memo)
        Assert.Equal<string list>(first.ObjectPaths, second.ObjectPaths)
        Assert.Equal<byte>(firstBundle, File.ReadAllBytes second.BundlePath)

        Assert.Equal<ContentHash list>(
            firstImages,
            second.ObjectPaths |> List.map (File.ReadAllBytes >> ContentHash.ofBytes)
        )

        Assert.True(work.NativeImages.Value.IsNone)

        let physical =
            work.Queries.Records()
            |> List.filter (fun row -> row.Key.StartsWith("LibraryCompilation:", StringComparison.Ordinal))

        Assert.Single(physical) |> ignore
        Assert.NotEqual(CacheDisposition.Hit, physical[0].Disposition)
        let secondWork = work.Queries.RequestWorkTotal "mir-work"
        printfn "NATIVE-LIBRARY-WORK:%d/%d" firstWork secondWork
        Assert.True(firstWork > 0L)
        Assert.Equal(firstWork, secondWork)

        Assert.True(
            work.Queries.Records()
            |> List.exists (fun row ->
                row.Key.StartsWith("Bind:", StringComparison.Ordinal)
                && row.Disposition = CacheDisposition.Hit)
        )

        printfn "NATIVE-IMAGE-PROBE:%s" (NativeImageTests.Emit().Objects |> NativeObjects.identity |> ContentHash.value)

    // This public method is called only by the isolated FSI child below. It is
    // deliberately not another discovered test or production initialization API.
    member _.Probe(mode: string, directory: string) =
        let observedIdentity scope =
            Backend.withNativeImageObservation (CompilerBuildIdentity.nativeImageFor scope)
            |> Result.bind id

        let key = "LLVMSharp.Interop.DisableResolveLibraryHook"

        let original: obj =
            match mode with
            | "disabled"
            | "disabled-alternative"
            | "owner" -> box true
            | "disabled-string" -> box "TrUe"
            | "false-string" -> box "false"
            | "invalid-data" -> box "unknown"
            | _ -> null

        AppContext.SetData(key, original)
        let callbacks = ref 0

        let handler =
            DllImportResolver(fun name assembly search ->
                callbacks.Value <- callbacks.Value + 1

                if mode = "conditional" && callbacks.Value > 4 then
                    NativeLibrary.Load(name, assembly, search)
                else
                    0n)

        match mode with
        | "prior" ->
            let context = LLVMContextRef.Create()
            context.Dispose()
        | "owner" -> NativeLibrary.SetDllImportResolver(typeof<LLVM>.Assembly, DllImportResolver(fun _ _ _ -> 0n))
        | "handler"
        | "conditional" -> LLVM.add_ResolveLibrary handler
        | _ -> ()

        let qualified =
            mode <> "prior" && mode <> "owner" && mode <> "handler" && mode <> "conditional"

        let observations =
            if mode = "concurrent" then
                Array.init 8 (fun _ -> Task.Run(fun () -> Backend.nativeImageFiles ()))
                |> Task.WhenAll
                |> fun tasks -> tasks.GetAwaiter().GetResult()
            else
                [| Backend.nativeImageFiles () |]

        Assert.Same(original, AppContext.GetData key)

        for observation in observations do
            let reason =
                match observation with
                | Ok _ -> "unexpected qualified cohort"
                | Error reason -> reason

            Assert.True((qualified = Result.isOk observation), reason)

        if qualified then
            let files = observations[0] |> Helpers.get
            Assert.Contains(files, fun path -> Path.GetFileName path = "LLVMSharp.Interop.dll")
            Assert.Contains(files, fun path -> Path.GetFileName path = "LLVMSharp.dll")
            let selected = if mode = "alternative" then "LLVM-C.dll" else "libLLVM.dll"
            Assert.Contains(files, fun path -> Path.GetFileName path = selected)

            Assert.Contains(
                files,
                fun path -> Path.GetFileName(path).Equals("MSVCP140.dll", StringComparison.OrdinalIgnoreCase)
            )

            Assert.Contains(
                files,
                fun path -> Path.GetFileName(path).Equals("VCRUNTIME140.dll", StringComparison.OrdinalIgnoreCase)
            )

            Assert.Contains(
                files,
                fun path -> Path.GetFileName(path).Equals("VCRUNTIME140_1.dll", StringComparison.OrdinalIgnoreCase)
            )

            use scope = ToolchainFileLease.hold ()
            let identity = observedIdentity scope |> Helpers.get
            let again = observedIdentity scope |> Helpers.get
            Assert.Equal(identity, again)

            let captured = ref None
            let mutable calls = 0

            let domain =
                Backend.withNativeImageObservation (fun observation ->
                    calls <- calls + 1
                    captured.Value <- Some observation
                    Assert.Equal(Ok(), observation.IsCurrent())

                    let delayed =
                        observation.Bindings
                        |> List.filter (fun binding -> binding.Kind = NativeImportKind.Delay)

                    Assert.Equal(2, delayed.Length)

                    for binding in delayed do
                        let provider =
                            observation.Files |> List.find (fun file -> file.Path = binding.ProviderPath)

                        Assert.Equal(NativeImageCohort.WindowsSystem, provider.Cohort)

                        let name =
                            if
                                Path
                                    .GetFileName(provider.Path)
                                    .Equals("shell32.dll", StringComparison.OrdinalIgnoreCase)
                            then
                                "SHGetKnownFolderPath"
                            else
                                "CoTaskMemFree"

                        Assert.Equal(
                            provider.Address + nativeint binding.TargetRva,
                            NativeLibrary.GetExport(provider.Address, name)
                        )

                        Assert.True((scope.LoadedIdentity(provider.Path, provider.Address)).IsOk)

                    Error "callback domain outcome")

            Assert.Equal<Result<Result<unit, string>, string>>(Ok(Error "callback domain outcome"), domain)
            Assert.Equal(1, calls)
            Assert.True(captured.Value.Value.IsCurrent().IsError)

            for error in
                [ IOException("observation action") :> exn
                  OperationCanceledException("observation action") :> exn ] do
                let mutable entered = 0

                let thrown =
                    Record.Exception(fun () ->
                        Backend.withNativeImageObservation (fun observation ->
                            entered <- entered + 1
                            captured.Value <- Some observation
                            raise error)
                        |> ignore)

                Assert.Same(error, thrown)
                Assert.Equal(1, entered)
                Assert.True(captured.Value.Value.IsCurrent().IsError)

            // Real IAT mutations use an unused delay slot and restore it before any
            // fresh LLVM call. The live witness must observe the change without repair.
            for attack in [ "same-provider"; "other-provider"; "unresolved" ] do
                Backend.withNativeImageObservation (fun observation ->
                    let binding =
                        observation.Bindings |> List.find (fun row -> row.Kind = NativeImportKind.Delay)

                    let provider =
                        observation.Files |> List.find (fun file -> file.Path = binding.ProviderPath)

                    let replacement =
                        match attack with
                        | "same-provider" -> NativeLibrary.GetExport(provider.Address, "SHGetFolderPathW")
                        | "other-provider" ->
                            observation.Files
                            |> List.pick (fun file ->
                                let mutable address = 0n

                                if
                                    file.Cohort = NativeImageCohort.WindowsSystem
                                    && NativeLibrary.TryGetExport(file.Address, "GetTickCount", &address)
                                then
                                    Some address
                                else
                                    None)
                        | _ -> 1n

                    Assert.NotEqual(provider.Address + nativeint binding.TargetRva, replacement)

                    if attack = "same-provider" then
                        use currentProcess = Process.GetCurrentProcess()

                        let image =
                            currentProcess.Modules
                            |> Seq.cast<ProcessModule>
                            |> Seq.find (fun image -> image.BaseAddress = provider.Address)

                        Assert.InRange(
                            int64 replacement - int64 provider.Address,
                            0L,
                            int64 image.ModuleMemorySize - 1L
                        )

                    NativeImageTests.ChangeSlot(
                        observation,
                        binding.SourcePath,
                        binding.IatRva,
                        replacement,
                        fun () ->
                            Assert.True(observation.IsCurrent().IsError)

                            let source =
                                observation.Files |> List.find (fun file -> file.Path = binding.SourcePath)

                            Assert.Equal(replacement, Marshal.ReadIntPtr(source.Address + nativeint binding.IatRva))
                    )

                    Assert.True(observation.IsCurrent().IsError))
                |> Helpers.get

            let current = ref None

            CompilerBuildIdentity.withNativeImages current (fun status ->
                Assert.True(status.IsOk)

                Backend.withNativeImageObservation (fun observation ->
                    let binding =
                        observation.Bindings |> List.find (fun row -> row.Kind = NativeImportKind.Delay)

                    let provider =
                        observation.Files |> List.find (fun file -> file.Path = binding.ProviderPath)

                    let replacement = NativeLibrary.GetExport(provider.Address, "SHGetFolderPathW")

                    NativeImageTests.ChangeSlot(
                        observation,
                        binding.SourcePath,
                        binding.IatRva,
                        replacement,
                        fun () -> Assert.True((CompilerBuildIdentity.nativeCurrent current).IsError)
                    )

                    Assert.True((CompilerBuildIdentity.nativeCurrent current).IsError))
                |> Helpers.get)

            Backend.withNativeImageObservation (fun observation ->
                Assert.Equal(2, observation.ModuleBindings.Length)
                let first = observation.ModuleBindings[0]
                let second = observation.ModuleBindings[1]
                Assert.NotEqual<string>(first.ModulePath, second.ModulePath)

                let other =
                    observation.Files |> List.find (fun file -> file.Path = second.ModulePath)

                NativeImageTests.ChangeSlot(
                    observation,
                    first.SourcePath,
                    first.SlotRva,
                    other.Address,
                    fun () -> Assert.True(observation.IsCurrent().IsError)
                )

                Assert.True(observation.IsCurrent().IsError))
            |> Helpers.get

        if mode = "late" then
            LLVM.add_ResolveLibrary handler

        let first = NativeImageTests.Emit()
        let second = NativeImageTests.Emit()
        Assert.Equal(NativeObjects.identity first.Objects, NativeObjects.identity second.Objects)
        Assert.Equal(first.CodegenIdentity, second.CodegenIdentity)
        Assert.Equal(0, first.LlvmTextRenderCount)
        Assert.Equal(0, second.LlvmTextRenderCount)

        if mode = "late" then
            Assert.Equal(0, callbacks.Value)

        if mode = "handler" || mode = "conditional" then
            Assert.True(callbacks.Value > 4)

        if mode = "replacement" then
            let files = Backend.nativeImageFiles () |> Helpers.get
            let native = files |> List.find (fun path -> Path.GetFileName path = "libLLVM.dll")
            Assert.Equal(directory, Path.GetDirectoryName native)
            let moved = native + ".moved"
            File.Move(native, moved)
            File.Copy(moved, native)

            try
                use scope = ToolchainFileLease.hold ()
                Assert.True((observedIdentity scope).IsError)

                Assert.Equal(
                    NativeObjects.identity first.Objects,
                    NativeImageTests.Emit().Objects |> NativeObjects.identity
                )
            finally
                File.Delete native
                File.Move(moved, native)

            use scope = ToolchainFileLease.hold ()
            Assert.True((observedIdentity scope).IsOk)

        let root = Path.Combine(directory, "program")

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "lib/buk.toml" "[package]\nname = \"native-image-lib\"\nkind = \"library\"\nroot = \"src\"\n"
        write "lib/src/lib.buk" "module Native.Image; export func Answer(): i32 { return 42; }"

        write
            "buk.toml"
            "[package]\nname = \"native-image-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nimage = { path = \"lib\" }\n"

        write "src/main.buk" "module Main; import Native.Image.{Answer}; export func Main(): i32 { return Answer(); }"
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        let cache = Path.Combine(root, "private-cache")
        variables["BUK_CACHE_DIR"] <- cache
        variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, "private-keys")

        let request =
            { request with
                UserStore = true
                Environment =
                    variables
                    |> Seq.map (fun pair -> pair.Key, pair.Value)
                    |> BuildRequest.environment
                    |> Helpers.get }

        let memo = LibraryCompilationMemo.create 64

        let build () =
            NativeBuild.buildWithSessionMeasured
                memo
                { Inspect = false }
                (PackageCompilation.createSessionWithPolicyMeasured
                    request
                    QueryLimits.defaults
                    (Path.Combine(root, "buk.toml"))
                    true)
                true
                (Path.Combine(root, "out"))
                WorkMeasure.Measured
            |> Helpers.get

        let cold, coldWork = build ()
        let warm, warmWork = build ()

        let emissionCalls (queries: QueryExecutor) =
            queries.PhaseRecords()
            |> List.filter (fun phase -> phase.Name = "llvm-emit")
            |> List.sumBy _.CallCount

        Assert.Equal(2L, emissionCalls coldWork)
        Assert.Equal((if qualified then 0L else 2L), emissionCalls warmWork)
        Assert.Equal(coldWork.RequestWorkTotal "mir-work", warmWork.RequestWorkTotal "mir-work")
        Assert.Equal((if qualified then 2 else 0), LibraryCompilationMemo.count memo)
        let entries = LibraryArtifactStore.entriesDirectory cache

        let published =
            if Directory.Exists entries then
                Directory.GetFiles(entries, "*.entry").Length
            else
                0

        Assert.Equal(qualified, published > 0)

        Assert.Equal(
            ContentHash.ofBytes (File.ReadAllBytes cold.ExecutablePath),
            ContentHash.ofBytes (File.ReadAllBytes warm.ExecutablePath)
        )

        use execution =
            Process.Start(ProcessStartInfo(warm.ExecutablePath, UseShellExecute = false, CreateNoWindow = true))

        Assert.True(execution.WaitForExit 10000)
        Assert.Equal(42, execution.ExitCode)

        let held = Path.Combine(root, "scope.bin")
        File.WriteAllBytes(held, [| 1uy |])
        let current = ref None
        let captured: ToolchainFileLease.Scope option ref = ref None

        let underScope action =
            CompilerBuildIdentity.withNativeImages current (fun status ->
                let observed = CompilerBuildIdentity.nativeCurrent current
                let scope = current.Value.Value.Lease
                captured.Value <- Some scope
                Assert.Equal(status, observed)
                scope.Identity held |> ignore

                Assert.Throws<IOException>(fun () ->
                    use writer = File.Open(held, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)
                    ())
                |> ignore

                action ())

        let released () =
            Assert.True(current.Value.IsNone)

            Assert.Throws<ObjectDisposedException>(fun () -> captured.Value.Value.Identity held |> ignore)
            |> ignore

            use writer = File.Open(held, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)
            ()

        Assert.Equal<Result<unit, string>>(Error "primary refusal", underScope (fun () -> Error "primary refusal"))
        released ()
        let failure = IOException "primary native failure"

        let observed =
            Assert.Throws<IOException>(fun () -> underScope (fun () -> raise failure) |> ignore)

        Assert.Same(failure, observed)
        released ()
        let cancellation = OperationCanceledException "primary native cancellation"

        let canceled =
            Assert.Throws<OperationCanceledException>(fun () -> underScope (fun () -> raise cancellation) |> ignore)

        Assert.Same(cancellation, canceled)
        released ()

        printfn "NATIVE-IMAGE-PROBE:%s" (NativeObjects.identity first.Objects |> ContentHash.value)

    static member private RunIsolated(probe: string, mode: string) =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "native-image"
            let directory = Path.GetDirectoryName typeof<LLVM>.Assembly.Location

            for name in [ "LLVMSharp.Interop.dll"; "LLVMSharp.dll"; "libLLVM.dll" ] do
                File.Copy(Path.Combine(directory, name), Path.Combine(root, name))

            if mode = "alternative" || mode = "disabled-alternative" then
                File.Copy(Path.Combine(root, "libLLVM.dll"), Path.Combine(root, "LLVM-C.dll"))

            let script = Path.Combine(root, "probe.fsx")

            let references =
                [ "Buk.Base.dll"
                  "Buk.SourceSyntax.dll"
                  "Buk.Project.dll"
                  "Buk.Semantics.dll"
                  "Buk.Mir.dll"
                  "Buk.Codegen.dll"
                  "Buk.Backend.Llvm.dll"
                  "bukc-host.dll"
                  "xunit.assert.dll"
                  "xunit.core.dll"
                  "xunit.abstractions.dll" ]
                |> List.map (fun name ->
                    File.Copy(Path.Combine(directory, name), Path.Combine(root, name))
                    "#r @\"" + Path.Combine(root, name) + "\"\n")
                |> String.concat ""

            let tests = Path.Combine(root, "Buk.Tests.dll")
            File.Copy(typeof<NativeImageTests>.Assembly.Location, tests)

            File.WriteAllText(
                script,
                "#r @\""
                + Path.Combine(root, "LLVMSharp.Interop.dll")
                + "\"\n"
                + "#r @\""
                + Path.Combine(root, "LLVMSharp.dll")
                + "\"\n"
                + references
                + "#r @\""
                + tests
                + "\"\n"
                + "Buk.Tests.NativeImageTests()."
                + probe
                + " (\""
                + mode
                + "\", @\""
                + root
                + "\")\n"
            )

            let start =
                ProcessStartInfo("dotnet", UseShellExecute = false, CreateNoWindow = true)

            start.ArgumentList.Add "fsi"
            start.ArgumentList.Add "--exec"
            start.ArgumentList.Add script
            start.WorkingDirectory <- Helpers.repositoryRoot AppContext.BaseDirectory
            start.RedirectStandardOutput <- true
            start.RedirectStandardError <- true
            use child = Process.Start start
            let output = child.StandardOutput.ReadToEndAsync()
            let errors = child.StandardError.ReadToEndAsync()

            if not (child.WaitForExit 60000) then
                child.Kill true
                child.WaitForExit()
                failwith "isolated native image probe exceeded 60 seconds"

            let observed = output.GetAwaiter().GetResult()
            Assert.True(child.ExitCode = 0, observed + errors.GetAwaiter().GetResult())
            printf "%s" observed

            let expected =
                NativeImageTests.Emit().Objects |> NativeObjects.identity |> ContentHash.value

            Assert.Contains("NATIVE-IMAGE-PROBE:" + expected, observed)
        else
            Assert.True((Backend.nativeImageFiles ()).IsError)

    [<Theory;
      InlineData("default");
      InlineData("disabled");
      InlineData("disabled-string");
      InlineData("false-string");
      InlineData("invalid-data");
      InlineData("alternative");
      InlineData("disabled-alternative");
      InlineData("concurrent");
      InlineData("prior");
      InlineData("owner");
      InlineData("handler");
      InlineData("conditional");
      InlineData("late");
      InlineData("replacement")>]
    member _.``actual isolated LLVM startup preserves bytes and qualifies only owned backing``(mode: string) =
        NativeImageTests.RunIsolated("Probe", mode)

    [<Theory;
      InlineData("biat-populated");
      InlineData("biat-terminator");
      InlineData("biat-short");
      InlineData("biat-out-of-bounds");
      InlineData("biat-unreadable");
      InlineData("attributes");
      InlineData("timestamp");
      InlineData("unload");
      InlineData("module-slot-out-of-bounds");
      InlineData("module-self");
      InlineData("lookup-out-of-bounds");
      InlineData("lookup-ordinal");
      InlineData("iat-terminator");
      InlineData("delay-directory-short");
      InlineData("delay-directory-unterminated");
      InlineData("same-provider");
      InlineData("unresolved");
      InlineData("delay-local-stub");
      InlineData("same-files-module-swap");
      InlineData("delay-unresolved-module");
      InlineData("api-unavailable")>]
    member _.``actual mapped native attacks refuse before callback and remain sticky after restore``(mode: string) =
        NativeImageTests.RunIsolated("HostileProbe", mode)

    [<Fact>]
    member _.``refused native library query recomputes physical envelope and retains semantic siblings``() =
        NativeImageTests.RunIsolated("LibraryQueryProbe", "prior")
