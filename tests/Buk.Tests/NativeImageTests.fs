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

        Backend.emitVerifiedObject
            Buk.Base.WorkerBudget.shared
            1
            None
            System.Threading.CancellationToken.None
            false
            unit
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

    // Consumer-gate fixture (S5-R80): the before-check observer records the
    // actual gate sequence and, at one chosen site, mutates one real delay slot
    // only while it latches the live scope through that scope's own CheckCurrent.
    // The original bytes and protection are restored before the observer returns,
    // so later fresh LLVM work never consumes the mutation; the refusal itself
    // must stay sticky. Expectations branch on whether this source grants native
    // authority at all, so the same fixture qualifies the guarded tree (site
    // firing, latching, inertness) and the one unguarded candidate (outcomes).
    static member private ConsumerProgram(root: string, broken: bool) =
        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "lib/buk.toml" "[package]\nname = \"consumer-native-lib\"\nkind = \"library\"\nroot = \"src\"\n"
        write "lib/src/lib.buk" "module Native.Image; export func Answer(): i32 { return 42; }"

        write
            "buk.toml"
            "[package]\nname = \"consumer-native-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nimage = { path = \"lib\" }\n"

        write
            "src/main.buk"
            (if broken then
                 "module Main; import Native.Image.{Answer}; export func Main(): i32 { return Answer() + Missing(); }"
             else
                 "module Main; import Native.Image.{Answer}; export func Main(): i32 { return Answer(); }")

    static member private ConsumerRequest
        (root: string, cacheName: string, userStore: bool, extra: (string * string) list)
        =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        variables["BUK_CACHE_DIR"] <- Path.Combine(root, cacheName)
        variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, cacheName + "-keys")

        for name, value in extra do
            variables[name] <- value

        { request with
            UserStore = userStore
            Environment =
                variables
                |> Seq.map (fun pair -> pair.Key, pair.Value)
                |> BuildRequest.environment
                |> Helpers.get }

    static member private ConsumerBuild(memo, request: BuildRequest, root: string) =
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

    static member private ConsumerEmissions(queries: QueryExecutor) =
        queries.PhaseRecords()
        |> List.filter (fun phase -> phase.Name = "llvm-emit")
        |> List.sumBy _.CallCount

    static member private ConsumerEntries(root: string, cacheName: string) =
        let entries = LibraryArtifactStore.entriesDirectory (Path.Combine(root, cacheName))

        if Directory.Exists entries then
            Directory.GetFiles(entries, "*.entry").Length
        else
            0

    static member private ConsumerSlot() =
        Backend.withNativeImageObservation (fun observation ->
            let binding =
                observation.Bindings |> List.find (fun row -> row.Kind = NativeImportKind.Delay)

            let source =
                observation.Files |> List.find (fun file -> file.Path = binding.SourcePath)

            let provider =
                observation.Files |> List.find (fun file -> file.Path = binding.ProviderPath)

            let replacement = NativeLibrary.GetExport(provider.Address, "SHGetFolderPathW")
            Assert.NotEqual(provider.Address + nativeint binding.TargetRva, replacement)
            source.Address + nativeint binding.IatRva, replacement)
        |> Helpers.get

    static member private ConsumerObserver
        (slot: nativeint, replacement: nativeint, target: (string * int) option, throwing: exn option)
        =
        let sites = ResizeArray<string>()
        let counts = Dictionary<string, int>()
        let gate = obj ()
        let mutable poisoned = 0
        let previous = CompilerBuildIdentity.getBeforeCheckObserver ()

        let observe (site: string) (scope: NativeImageScope) =
            let ordinal =
                lock gate (fun () ->
                    sites.Add site

                    let next =
                        match counts.TryGetValue site with
                        | true, seen -> seen + 1
                        | false, _ -> 1

                    counts[site] <- next
                    next)

            match target with
            | Some(wanted, at) when site = wanted && ordinal = at ->
                match throwing with
                | Some failure -> raise failure
                | None ->
                    Interlocked.Increment(&poisoned) |> ignore

                    let bytes =
                        if IntPtr.Size = 8 then
                            BitConverter.GetBytes(replacement.ToInt64())
                        else
                            BitConverter.GetBytes(replacement.ToInt32())

                    NativeImageTests.ChangeMapped(slot, bytes, fun () -> Assert.True((scope.CheckCurrent()).IsError))

                    Assert.True((scope.CheckCurrent()).IsError)
            | _ -> ()

        CompilerBuildIdentity.setBeforeCheckObserver (Some observe)

        let restore =
            { new IDisposable with
                member _.Dispose() =
                    CompilerBuildIdentity.setBeforeCheckObserver previous }

        restore, sites, (fun () -> Volatile.Read(&poisoned))

    static member private ConsumerQualified() =
        CompilerBuildIdentity.withNativeImages (ref None) (fun status -> status.IsOk)

    static member private ConsumerRun42(path: string) =
        use execution =
            Process.Start(ProcessStartInfo(path, UseShellExecute = false, CreateNoWindow = true))

        Assert.True(execution.WaitForExit 10000)
        Assert.Equal(42, execution.ExitCode)

    member _.ConsumerProbe(mode: string, directory: string) =
        let slot, replacement = NativeImageTests.ConsumerSlot()
        let qualified = NativeImageTests.ConsumerQualified()
        let root = Path.Combine(directory, "consumer")
        let broken = mode = "source-error"
        NativeImageTests.ConsumerProgram(root, broken)

        let expect qualifiedValue guardedValue =
            if qualified then qualifiedValue else guardedValue

        let build memo cacheName =
            NativeImageTests.ConsumerBuild(memo, NativeImageTests.ConsumerRequest(root, cacheName, true, []), root)
            |> Helpers.get

        let hashOf (artifact: BuildArtifact) =
            ContentHash.ofBytes (File.ReadAllBytes artifact.ExecutablePath)

        // Partitions of one tiny package (support plus one bucket), from the
        // same emission the isolated runner compares at the end of every probe.
        let leaves = (NativeObjects.entries (NativeImageTests.Emit().Objects)).Length

        let oracle =
            lazy
                (let memo = LibraryCompilationMemo.create 64
                 let artifact, work = build memo "oracle-cache"

                 {| Hash = hashOf artifact
                    Work = work.RequestWorkTotal "mir-work"
                    Entries = NativeImageTests.ConsumerEntries(root, "oracle-cache")
                    Count = LibraryCompilationMemo.count memo |})

        let countLinks action =
            let links = [| 0 |]

            NativeBuild.linkHook <-
                fun event _ ->
                    if event = "linked" then
                        Interlocked.Increment(&links[0]) |> ignore

            try
                action ()
                links[0]
            finally
                NativeBuild.linkHook <- fun _ _ -> ()

        // One poisoned cold build against the unpoisoned oracle. Entries and
        // memo counts are the exact published prefix before the poisoned gate;
        // after it the request only emits fresh and publishes nothing further.
        let cold
            (site: string, ordinal: int)
            firesGuarded
            entriesQualified
            memoQualified
            linksQualified
            checkSites
            (followup: (LibraryCompilationMemo.LibraryMemo -> unit) option)
            =
            let oracle = oracle.Value
            let memo = LibraryCompilationMemo.create 64

            let restore, sites, poisoned =
                NativeImageTests.ConsumerObserver(slot, replacement, Some(site, ordinal), None)

            use _ = restore

            let links =
                countLinks (fun () ->
                    let artifact, work = build memo "case-cache"
                    printfn "SITES-%s:%s" mode (String.concat "," sites)
                    Assert.Equal(expect 1 (if firesGuarded then 1 else 0), poisoned ())
                    Assert.Equal(2L, NativeImageTests.ConsumerEmissions work)
                    Assert.Equal(oracle.Hash, hashOf artifact)
                    Assert.Equal(oracle.Work, work.RequestWorkTotal "mir-work")

                    Assert.Equal(expect entriesQualified 0, NativeImageTests.ConsumerEntries(root, "case-cache"))

                    Assert.Equal(expect memoQualified 0, LibraryCompilationMemo.count memo)
                    checkSites (List.ofSeq sites)
                    NativeImageTests.ConsumerRun42 artifact.ExecutablePath)

            // The link hook fires only on the receipt-publishing route, which
            // a latched scope (or the guard) never takes.
            Assert.Equal(expect linksQualified 0, links)
            followup |> Option.iter (fun check -> check memo)

        // Cold population without an observer, then one poisoned warm build.
        // Disk rows use a fresh memo over the populated store; memo rows reuse
        // the populating memo. Emissions count the warm build only.
        let warm
            freshMemo
            (site: string, ordinal: int)
            firesGuarded
            emissionsQualified
            entriesAfter
            memoAfter
            checkSites
            =
            let oracle = oracle.Value
            let memo = LibraryCompilationMemo.create 64
            let coldArtifact, coldWork = build memo "case-cache"
            Assert.Equal(2L, NativeImageTests.ConsumerEmissions coldWork)
            Assert.Equal(oracle.Hash, hashOf coldArtifact)
            let entriesBefore = NativeImageTests.ConsumerEntries(root, "case-cache")
            let memo = if freshMemo then LibraryCompilationMemo.create 64 else memo

            let restore, sites, poisoned =
                NativeImageTests.ConsumerObserver(slot, replacement, Some(site, ordinal), None)

            use _ = restore

            let artifact, work = build memo "case-cache"
            printfn "SITES-%s:%s" mode (String.concat "," sites)
            Assert.Equal(expect 1 (if firesGuarded then 1 else 0), poisoned ())
            Assert.Equal(expect emissionsQualified 2L, NativeImageTests.ConsumerEmissions work)
            Assert.Equal(oracle.Hash, hashOf artifact)
            Assert.Equal(oracle.Work, work.RequestWorkTotal "mir-work")
            Assert.Equal(expect entriesAfter entriesBefore, NativeImageTests.ConsumerEntries(root, "case-cache"))
            Assert.Equal(expect memoAfter 0, LibraryCompilationMemo.count memo)
            checkSites (List.ofSeq sites)
            NativeImageTests.ConsumerRun42 artifact.ExecutablePath
            memo

        match mode with
        | "observe-only" ->
            let memo = LibraryCompilationMemo.create 64
            let cold, coldWork = build memo "oracle-cache"
            let oracleEntries = NativeImageTests.ConsumerEntries(root, "oracle-cache")
            let oracleCount = LibraryCompilationMemo.count memo
            Assert.Equal(2L, NativeImageTests.ConsumerEmissions coldWork)
            let memo = LibraryCompilationMemo.create 64

            let restore, sites, poisoned =
                NativeImageTests.ConsumerObserver(slot, replacement, None, None)

            use _ = restore

            let seen, seenWork = build memo "seen-cache"
            printfn "SITES-COLD:%s" (String.concat "," sites)
            Assert.Equal(0, poisoned ())
            Assert.Equal(2L, NativeImageTests.ConsumerEmissions seenWork)
            Assert.Equal(oracleEntries, NativeImageTests.ConsumerEntries(root, "seen-cache"))
            Assert.Equal(oracleCount, LibraryCompilationMemo.count memo)

            Assert.Equal(
                ContentHash.ofBytes (File.ReadAllBytes cold.ExecutablePath),
                ContentHash.ofBytes (File.ReadAllBytes seen.ExecutablePath)
            )

            Assert.Equal(coldWork.RequestWorkTotal "mir-work", seenWork.RequestWorkTotal "mir-work")
            sites.Clear()
            let warm, warmWork = build memo "seen-cache"
            printfn "SITES-WARM:%s" (String.concat "," sites)

            Assert.Equal(expect 0L 2L, NativeImageTests.ConsumerEmissions warmWork)

            Assert.Equal(
                ContentHash.ofBytes (File.ReadAllBytes cold.ExecutablePath),
                ContentHash.ofBytes (File.ReadAllBytes warm.ExecutablePath)
            )

            Assert.Equal(coldWork.RequestWorkTotal "mir-work", warmWork.RequestWorkTotal "mir-work")
            sites.Clear()
            let diskMemo = LibraryCompilationMemo.create 64
            let _, diskWork = build diskMemo "seen-cache"
            printfn "SITES-DISK:%s" (String.concat "," sites)

            Assert.Equal(expect 0L 2L, NativeImageTests.ConsumerEmissions diskWork)

            Assert.Equal(coldWork.RequestWorkTotal "mir-work", diskWork.RequestWorkTotal "mir-work")
            NativeImageTests.ConsumerRun42 warm.ExecutablePath
        | "cold-entry" -> cold ("entry", 1) true 0 0 0 ignore None
        | "cold-memo-key" -> cold ("memo-key", 1) true 0 0 0 ignore None
        | "cold-leaf-emit" -> cold ("leaf-emit", 1) true 0 0 0 ignore None
        | "cold-driver-backend" -> cold ("driver-emit-backend", 1) true (leaves + 1) 1 0 ignore None
        | "cold-executable-reuse" -> cold ("memo-executable-reuse", 1) true (leaves + 1) 1 0 ignore None
        | "cold-publish-leaf" -> cold ("memo-publish-leaf", 2) false 1 0 0 ignore None
        | "cold-publish-root" ->
            cold
                ("memo-publish-root", 1)
                false
                leaves
                0
                0
                ignore
                (Some(fun memo ->
                    // Leaves without their root receipt serve nothing: the
                    // next build compiles both packages again and completes
                    // the store exactly as the oracle did.
                    let artifact, work = build memo "case-cache"
                    Assert.Equal(2L, NativeImageTests.ConsumerEmissions work)
                    Assert.Equal(oracle.Value.Hash, hashOf artifact)
                    Assert.Equal(oracle.Value.Entries, NativeImageTests.ConsumerEntries(root, "case-cache"))))
        | "cold-retain" ->
            // Retainability is decided before any store publication: a
            // latched memo-retain publishes no leaf or root at all.
            cold
                ("memo-retain", 1)
                true
                0
                0
                0
                (fun sites ->
                    Assert.DoesNotContain("memo-publish-leaf", sites)
                    Assert.DoesNotContain("memo-publish-root", sites))
                None
        | "cold-retained" ->
            cold
                ("memo-retained", 1)
                false
                (leaves + 1)
                0
                0
                ignore
                (Some(fun memo ->
                    // The completely published library prefix is genuinely
                    // servable: only the root emits again, then both retain.
                    let artifact, work = build memo "case-cache"
                    Assert.Equal(expect 1L 2L, NativeImageTests.ConsumerEmissions work)
                    Assert.Equal(oracle.Value.Hash, hashOf artifact)
                    Assert.Equal(oracle.Value.Entries, NativeImageTests.ConsumerEntries(root, "case-cache"))
                    Assert.Equal(expect 2 0, LibraryCompilationMemo.count memo)))
        | "cold-link-store" ->
            cold
                ("memo-link-store", 1)
                true
                (oracle.Value.Entries - 1)
                2
                0
                (fun sites ->
                    Assert.DoesNotContain("link-select", sites)
                    Assert.DoesNotContain("link-publish", sites))
                None
        | "cold-link-select" ->
            cold
                ("link-select", 1)
                false
                (oracle.Value.Entries - 1)
                2
                0
                (fun sites -> Assert.DoesNotContain("link-publish", sites))
                None
        | "cold-link-publish" ->
            cold
                ("link-publish", 1)
                false
                (oracle.Value.Entries - 1)
                2
                1
                ignore
                (Some(fun memo ->
                    // No receipt was published, so the next build links again
                    // (served objects, no emission) and publishes it then.
                    let links =
                        countLinks (fun () ->
                            let artifact, work = build memo "case-cache"
                            Assert.Equal(expect 0L 2L, NativeImageTests.ConsumerEmissions work)
                            Assert.Equal(oracle.Value.Hash, hashOf artifact))

                    Assert.Equal(expect 1 0, links)
                    Assert.Equal(oracle.Value.Entries, NativeImageTests.ConsumerEntries(root, "case-cache"))))
        | "cold-throw" ->
            let oracle = oracle.Value
            let memo = LibraryCompilationMemo.create 64
            let failure = IOException "consumer observer failure"

            let thrown =
                let restore, sites, _ =
                    NativeImageTests.ConsumerObserver(slot, replacement, Some("leaf-emit", 1), Some failure)

                use _ = restore

                let outcome =
                    NativeImageTests.ConsumerBuild(
                        memo,
                        NativeImageTests.ConsumerRequest(root, "case-cache", true, []),
                        root
                    )

                printfn "SITES-%s:%s" mode (String.concat "," sites)
                sites, outcome

            // The build converts the observer's exception once into its
            // ordinary infrastructure failure naming the exact exception, and
            // the recorded single leaf-emit site proves no fresh rerun.
            let thrownSites, thrownOutcome = thrown
            Assert.Equal(1, thrownSites |> Seq.filter ((=) "leaf-emit") |> Seq.length)

            match thrownOutcome with
            | Error(InfrastructureFailure message, _) ->
                Assert.StartsWith("CMP001 System.IO.IOException: consumer observer failure", message)
                Assert.Contains("CompilerBuildIdentity.nativeCurrent", message)
            | _ -> failwith "unexpected thrown build outcome"

            Assert.Equal(0, NativeImageTests.ConsumerEntries(root, "case-cache"))
            // The gate and scope released: the same memo builds cleanly after.
            let artifact, work = build memo "case-cache"
            Assert.Equal(expect 2L 2L, NativeImageTests.ConsumerEmissions work)
            Assert.Equal(oracle.Hash, hashOf artifact)
            Assert.Equal(oracle.Entries, NativeImageTests.ConsumerEntries(root, "case-cache"))
            NativeImageTests.ConsumerRun42 artifact.ExecutablePath
        | "source-error" ->
            let render result =
                match result with
                | Ok _ -> failwith "broken consumer program built"
                | Error(Helpers.Diagnosed diagnostics, _)
                | Error(PackageDiagnostics(_, diagnostics), _) ->
                    diagnostics |> List.map Diagnostics.render |> String.concat "\n"
                | Error(InfrastructureFailure message, _) -> "infrastructure:" + message
                | Error(CompilerInvariantFailure message, _) -> "invariant:" + message
                | Error(CompilationCancelled, _) -> "cancelled"
                | Error(CompilationCapacity _, _) -> "capacity"

            let oracleDiagnostics =
                NativeImageTests.ConsumerBuild(
                    LibraryCompilationMemo.create 64,
                    NativeImageTests.ConsumerRequest(root, "oracle-cache", true, []),
                    root
                )
                |> render

            let memo = LibraryCompilationMemo.create 64

            let restore, sites, poisoned =
                NativeImageTests.ConsumerObserver(slot, replacement, Some("entry", 1), None)

            use _ = restore

            let diagnostics =
                NativeImageTests.ConsumerBuild(
                    memo,
                    NativeImageTests.ConsumerRequest(root, "case-cache", true, []),
                    root
                )
                |> render

            printfn "SITES-%s:%s" mode (String.concat "," sites)
            Assert.Equal(1, poisoned ())
            Assert.Equal(oracleDiagnostics, diagnostics)
            Assert.Equal(0, NativeImageTests.ConsumerEntries(root, "case-cache"))
            Assert.Equal(0, LibraryCompilationMemo.count memo)
        | "warm-serve" ->
            warm false ("memo-serve", 1) false 2L oracle.Value.Entries 2 (fun sites ->
                Assert.DoesNotContain("memo-replay", sites))
            |> ignore
        | "warm-replay" ->
            warm false ("memo-replay", 1) false 2L oracle.Value.Entries 2 (fun sites ->
                if qualified then
                    Assert.Contains("memo-serve", sites))
            |> ignore
        | "warm-produce" ->
            warm true ("memo-produce", 1) false 2L oracle.Value.Entries 0 (fun sites ->
                Assert.DoesNotContain("memo-store-lookup", sites))
            |> ignore
        | "warm-store-lookup" ->
            warm true ("memo-store-lookup", 1) false 2L oracle.Value.Entries 0 ignore
            |> ignore
        | "warm-store-leaf" ->
            warm true ("memo-store-leaf", 2) false 2L oracle.Value.Entries 0 ignore
            |> ignore
        | "warm-store-serve" ->
            let memo = warm true ("memo-store-serve", 1) false 1L oracle.Value.Entries 0 ignore
            // The store still serves both packages to this same memo once the
            // poisoned request is over; only then are they retained.
            let artifact, work = build memo "case-cache"
            Assert.Equal(expect 0L 2L, NativeImageTests.ConsumerEmissions work)
            Assert.Equal(oracle.Value.Hash, hashOf artifact)
            Assert.Equal(expect 2 0, LibraryCompilationMemo.count memo)
        | "warm-publish-served" ->
            let oracle = oracle.Value
            let memo = LibraryCompilationMemo.create 64
            let _, coldWork = build memo "store-a"
            Assert.Equal(2L, NativeImageTests.ConsumerEmissions coldWork)
            Assert.Equal(oracle.Entries, NativeImageTests.ConsumerEntries(root, "store-a"))

            let restore, sites, poisoned =
                NativeImageTests.ConsumerObserver(slot, replacement, Some("memo-publish-served", 1), None)

            use _ = restore

            let artifact, work = build memo "store-b"
            printfn "SITES-%s:%s" mode (String.concat "," sites)
            Assert.Equal(expect 1 0, poisoned ())
            // The latch at the library's publish-served gate poisons the one
            // held scope for the rest of this build, so the root's reuse is
            // refused too and it re-emits once; nothing reaches store-b.
            Assert.Equal(expect 1L 2L, NativeImageTests.ConsumerEmissions work)
            Assert.Equal(oracle.Hash, hashOf artifact)
            Assert.Equal(0, NativeImageTests.ConsumerEntries(root, "store-b"))
            // Unpoisoned, the same memo hit fills a third store completely.
            let filled, filledWork = build memo "store-c"
            Assert.Equal(expect 0L 2L, NativeImageTests.ConsumerEmissions filledWork)
            Assert.Equal(oracle.Hash, hashOf filled)
            Assert.Equal(oracle.Entries, NativeImageTests.ConsumerEntries(root, "store-c"))
            NativeImageTests.ConsumerRun42 artifact.ExecutablePath
        | "warm-link-lookup" ->
            // Force the oracle outside the link count: the counted links are
            // the cold population link and the poisoned warm relink.
            let _ = oracle.Value

            let links =
                countLinks (fun () -> warm false ("link-lookup", 1) false 0L oracle.Value.Entries 2 ignore |> ignore)

            Assert.Equal(expect 2 0, links)
        | "warm-link-current" ->
            let _ = oracle.Value

            let links =
                countLinks (fun () -> warm false ("link-current", 1) false 0L oracle.Value.Entries 2 ignore |> ignore)

            Assert.Equal(expect 2 0, links)
        | _ -> failwith "unknown consumer mode"

        printfn "NATIVE-IMAGE-PROBE:%s" (NativeImageTests.Emit().Objects |> NativeObjects.identity |> ContentHash.value)

    // Retained-query gates: the outer physical LibraryCompilation envelope, the
    // driver Emit product and the ExecutableCompilation product each refuse a
    // hit or a retention when the mapped mutation latches at their own current
    // or publish predicate, while semantic siblings keep hitting on the same
    // executor and fresh results stay byte- and work-identical.
    member _.QueryProbe(mode: string, directory: string) =
        let slot, replacement = NativeImageTests.ConsumerSlot()
        let qualified = NativeImageTests.ConsumerQualified()

        let expect qualifiedValue guardedValue =
            if qualified then qualifiedValue else guardedValue

        let root = Path.Combine(directory, "consumer")
        NativeImageTests.ConsumerProgram(root, false)

        let dispositions (queries: QueryExecutor) (prefix: string) =
            queries.Records()
            |> List.filter (fun row -> row.Key.StartsWith(prefix, StringComparison.Ordinal))
            |> List.map _.Disposition

        match mode with
        | "library-publish"
        | "library-current" ->
            let runCase suffix poisonFirst poisonSecond =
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
                let staging = Path.Combine(root, "staging-" + suffix)
                Directory.CreateDirectory staging |> ignore
                let library = session.Snapshot.Dependencies |> List.exactlyOne |> snd
                let authorities = PackageCompilation.captureAuthorities work session.Snapshot

                let compileOnce poison =
                    let restore, sites, poisoned =
                        NativeImageTests.ConsumerObserver(slot, replacement, poison, None)

                    use _ = restore

                    let _, _, compile =
                        PackageCompilation.libraryCompiler memo work session.Snapshot staging authorities

                    let compiled =
                        CompilerBuildIdentity.withNativeImages work.NativeImages (fun status ->
                            Assert.Equal(qualified, status.IsOk)
                            compile library |> Helpers.get)

                    compiled, List.ofSeq sites, poisoned ()

                let emissions () =
                    work.Queries.PhaseRecords()
                    |> List.filter (fun row -> row.Name = "llvm-emit")
                    |> List.sumBy _.CallCount

                let first, _, firstPoisoned = compileOnce poisonFirst
                Assert.Equal(1L, emissions ())
                Assert.True(work.NativeImages.Value.IsNone)
                let firstWork = work.Queries.RequestWorkTotal "mir-work"
                work.Queries.BeginRequest()
                let second, sites, secondPoisoned = compileOnce poisonSecond
                printfn "SITES-%s-%s:%s" mode suffix (String.concat "," sites)
                let secondWork = work.Queries.RequestWorkTotal "mir-work"
                Assert.True(firstWork > 0L)
                Assert.Equal(firstWork, secondWork)

                {| Emissions = emissions ()
                   Hits =
                    dispositions work.Queries "LibraryCompilation:"
                    |> List.contains CacheDisposition.Hit
                   BindHit = dispositions work.Queries "Bind:" |> List.contains CacheDisposition.Hit
                   Bundle = File.ReadAllBytes second.BundlePath
                   BundleFirst = File.ReadAllBytes first.BundlePath
                   Images = second.ObjectPaths |> List.map (File.ReadAllBytes >> ContentHash.ofBytes)
                   ImagesFirst = first.ObjectPaths |> List.map (File.ReadAllBytes >> ContentHash.ofBytes)
                   FirstPoisoned = firstPoisoned
                   SecondPoisoned = secondPoisoned
                   MemoCount = LibraryCompilationMemo.count memo |}

            let oracle = runCase "oracle" None None
            Assert.Equal(expect 1L 2L, oracle.Emissions)
            Assert.Equal(qualified, oracle.Hits)
            Assert.True oracle.BindHit

            let poison, onFirst =
                if mode = "library-publish" then
                    Some("library-publish", 1), true
                else
                    Some("library-current", 1), false

            let case =
                if onFirst then
                    runCase "case" poison None
                else
                    runCase "case" None poison

            // A publish-predicate latch lands after the memo already retained
            // the artifact under its own then-current checks, so the second
            // demand serves it (one emission total); a current-predicate
            // latch refuses the serve itself and emits again. Either way the
            // outer physical query never hits.
            Assert.Equal(expect (if onFirst then 1L else 2L) 2L, case.Emissions)
            Assert.False case.Hits
            Assert.True case.BindHit

            Assert.Equal(
                expect 1 (if onFirst then 1 else 0),
                if onFirst then case.FirstPoisoned else case.SecondPoisoned
            )

            Assert.Equal<byte>(oracle.Bundle, case.Bundle)
            Assert.Equal<byte>(case.BundleFirst, case.Bundle)
            Assert.Equal<ContentHash list>(oracle.Images, case.Images)
            Assert.Equal<ContentHash list>(case.ImagesFirst, case.Images)
            Assert.Equal(expect 1 0, case.MemoCount)
        | "driver-publish"
        | "driver-current"
        | "executable-publish"
        | "executable-replay" ->
            let build memo cacheName =
                NativeImageTests.ConsumerBuild(memo, NativeImageTests.ConsumerRequest(root, cacheName, true, []), root)
                |> Helpers.get

            let retainedMemo () =
                let memo = LibraryCompilationMemo.create 0
                LibraryCompilationMemo.retainWorkspaces memo 4
                memo

            let hashOf (artifact: BuildArtifact) =
                ContentHash.ofBytes (File.ReadAllBytes artifact.ExecutablePath)

            let runCase cacheName poisonFirst poisonSecond =
                let memo = retainedMemo ()

                let once poison =
                    let restore, sites, poisoned =
                        NativeImageTests.ConsumerObserver(slot, replacement, poison, None)

                    use _ = restore
                    let artifact, work = build memo cacheName

                    {| Hash = hashOf artifact
                       Emissions = NativeImageTests.ConsumerEmissions work
                       Work = work.RequestWorkTotal "mir-work"
                       Emit = dispositions work "Emit:"
                       Executable = dispositions work "ExecutableCompilation:"
                       Failed =
                        work.Records()
                        |> List.filter (fun row -> row.Disposition = CacheDisposition.FailedRun)
                        |> List.length
                       BindHit = dispositions work "Bind:" |> List.contains CacheDisposition.Hit
                       Sites = List.ofSeq sites
                       Poisoned = poisoned () |}

                let first = once poisonFirst
                let second = once poisonSecond
                first, second

            let oracleFirst, oracleSecond = runCase "oracle-cache" None None
            Assert.Equal(2L, oracleFirst.Emissions)
            Assert.Equal(expect 0L 2L, oracleSecond.Emissions)
            Assert.Equal(oracleFirst.Hash, oracleSecond.Hash)
            Assert.Equal(oracleFirst.Work, oracleSecond.Work)

            if qualified then
                // The ExecutableCompilation query is a per-request Demand
                // query: its records are swept with the request, so gated
                // reuse is evidenced by the recorded gate sites and the zero
                // emission count above, not by a retained query Hit.
                Assert.Contains("memo-store-serve", oracleSecond.Sites)
                Assert.Contains("executable-publish", oracleSecond.Sites)
                Assert.Contains("link-current", oracleSecond.Sites)

            let firstPoison, secondPoison =
                match mode with
                | "driver-publish" -> Some("driver-emit-publish", 1), None
                | "driver-current" -> Some("executable-publish", 1), Some("driver-emit-current", 2)
                | "executable-publish" -> Some("executable-publish", 1), None
                // The ExecutableCompilation Demand entry is swept at request
                // completion, so its current predicate has no retained entry
                // to accept on a later build; the operative current check on
                // the cross-request serve route is memo-replay (the root's is
                // the second replay, after the library's).
                | _ -> None, Some("memo-replay", 2)

            let first, second = runCase "case-cache" firstPoison secondPoison
            printfn "SITES-%s-1:%s" mode (String.concat "," first.Sites)
            printfn "SITES-%s-2:%s" mode (String.concat "," second.Sites)
            Assert.Equal(oracleFirst.Hash, first.Hash)
            Assert.Equal(oracleFirst.Hash, second.Hash)
            Assert.Equal(oracleFirst.Work, second.Work)

            // The strict semantic-sibling Hit claim is carried by the
            // library modes (same executor, no completion sweep between
            // demands). Here a poisoned first build's uncacheable physical
            // product makes the workspace completion sweep recompute Bind
            // fail-closed on the next build, so its disposition may differ
            // from the oracle's; the charged work (asserted equal above)
            // and the failure count may not.
            Assert.Equal(oracleSecond.Failed, second.Failed)
            Assert.Equal(0, second.Failed)

            match mode with
            | "driver-publish" ->
                Assert.Equal(expect 1 0, first.Poisoned)
                Assert.Equal(expect 1L 2L, second.Emissions)
                Assert.DoesNotContain(CacheDisposition.Hit, second.Emit)
            | "driver-current" ->
                Assert.Equal(expect 1 0, first.Poisoned)
                Assert.Equal(expect 1 0, second.Poisoned)
                Assert.Equal(expect 1L 2L, second.Emissions)
                Assert.DoesNotContain(CacheDisposition.Hit, second.Emit)
            | "executable-publish" ->
                Assert.Equal(expect 1 0, first.Poisoned)
                // The latch precedes the memo-retain check, so the root was
                // never published to the store; but the driver Emit product
                // was already retained under its own then-current publish
                // check, so the second build hits it and emits nothing.
                Assert.Equal(expect 0L 2L, second.Emissions)

                if qualified then
                    Assert.Contains("executable-publish", first.Sites)
                    // The retained Emit is accepted through its current gate
                    // with no backend emission; its Hit record itself is
                    // swept by the completion sweep, so the sites and the
                    // zero emission count are the reuse evidence.
                    Assert.Contains("driver-emit-current", second.Sites)
                    Assert.DoesNotContain("driver-emit-backend", second.Sites)
            | _ ->
                // executable-replay: the latched root replay refuses the
                // served executable product, so only the root re-emits.
                Assert.Equal(expect 1 0, second.Poisoned)
                Assert.Equal(expect 1L 2L, second.Emissions)
                Assert.DoesNotContain(CacheDisposition.Hit, second.Emit)
        | _ -> failwith "unknown query mode"

        printfn "NATIVE-IMAGE-PROBE:%s" (NativeImageTests.Emit().Objects |> NativeObjects.identity |> ContentHash.value)

    // The direct session ObjectFile consumer: its own current/publish gates and
    // the backend call refuse retention after a latched mutation, and a
    // cancellation raised at the backend gate stays the request's outcome.
    member _.SessionProbe(mode: string, directory: string) =
        let slot, replacement = NativeImageTests.ConsumerSlot()
        let qualified = NativeImageTests.ConsumerQualified()

        let expect qualifiedValue guardedValue =
            if qualified then qualifiedValue else guardedValue

        let root = Path.Combine(directory, "consumer")
        NativeImageTests.ConsumerProgram(root, false)

        let newSession (request: BuildRequest) =
            PackageCompilation.createSessionWithPolicyMeasured
                request
                QueryLimits.defaults
                (Path.Combine(root, "buk.toml"))
                true
            |> Helpers.get
            |> fst

        let plainRequest () =
            { BuildRequest.ofProcess () with
                UserStore = false }

        let identityOf (artifact: BackendArtifact) =
            NativeObjects.identity artifact.Objects, artifact.CodegenIdentity

        let oracleSession = newSession (plainRequest ())
        let oracle = oracleSession.ObjectFile() |> Helpers.get |> identityOf

        match mode with
        | "session-backend"
        | "session-publish"
        | "session-current" ->
            let demandTwice poisonFirst poisonSecond =
                let session = newSession (plainRequest ())

                let demand poison =
                    let restore, sites, poisoned =
                        NativeImageTests.ConsumerObserver(slot, replacement, poison, None)

                    use _ = restore
                    let artifact = session.ObjectFile() |> Helpers.get

                    // The physical ObjectFile product and the semantic
                    // ObjectFileInput envelope are distinct queries: under
                    // refusal only the envelope may hit.
                    let hit prefix =
                        session.Queries.Records()
                        |> List.filter (fun row -> row.Key.StartsWith(prefix, StringComparison.Ordinal))
                        |> List.exists (fun row -> row.Disposition = CacheDisposition.Hit)

                    let hits = hit "ObjectFile:", hit "ObjectFileInput:"

                    identityOf artifact, hits, List.ofSeq sites, poisoned ()

                let first = demand poisonFirst
                session.Queries.BeginRequest()
                let second = demand poisonSecond
                first, second

            let oracleFirst, oracleSecond = demandTwice None None
            Assert.Equal(oracle, oracleFirst |> (fun (identity, _, _, _) -> identity))
            Assert.Equal(qualified, oracleSecond |> (fun (_, (physical, _), _, _) -> physical))
            Assert.Equal(not qualified, oracleSecond |> (fun (_, (_, input), _, _) -> input))

            let poisonFirst, poisonSecond, firstFires, secondFires =
                match mode with
                | "session-backend" -> Some("session-backend", 1), None, true, false
                | "session-publish" -> Some("session-publish", 1), None, false, false
                | _ -> None, Some("session-current", 1), false, false

            let first, second = demandTwice poisonFirst poisonSecond
            let firstIdentity, _, firstSites, firstPoisoned = first
            let secondIdentity, secondHits, secondSites, secondPoisoned = second
            printfn "SITES-%s-1:%s" mode (String.concat "," firstSites)
            printfn "SITES-%s-2:%s" mode (String.concat "," secondSites)
            Assert.Equal(oracle, firstIdentity)
            Assert.Equal(oracle, secondIdentity)
            Assert.False(fst secondHits)
            Assert.Equal(not qualified, snd secondHits)
            Assert.Equal(expect (if poisonFirst.IsSome then 1 else 0) (if firstFires then 1 else 0), firstPoisoned)

            Assert.Equal(expect (if poisonSecond.IsSome then 1 else 0) (if secondFires then 1 else 0), secondPoisoned)
        | "session-cancel" ->
            use cancellation = new CancellationTokenSource()

            let request = BuildRequest.withCancellation cancellation.Token (plainRequest ())

            let session = newSession request
            let previous = CompilerBuildIdentity.getBeforeCheckObserver ()

            let mutable fired = 0

            CompilerBuildIdentity.setBeforeCheckObserver (
                Some(fun site _ ->
                    if site = "session-backend" && Interlocked.Increment(&fired) = 1 then
                        cancellation.Cancel())
            )

            let first =
                try
                    session.ObjectFile()
                finally
                    CompilerBuildIdentity.setBeforeCheckObserver previous

            Assert.Equal(1, Volatile.Read(&fired))

            match first with
            | Error CompilationCancelled -> ()
            | Ok artifact -> Assert.Equal(oracle, identityOf artifact)
            | Error failure -> failwith $"unexpected session failure {failure}"

            // The cancelled token remains this session's outcome on redemand;
            // a fresh session emits the identical object set afterwards.
            Assert.Equal(Error CompilationCancelled, session.ObjectFile())
            let retry = newSession (plainRequest ())
            Assert.Equal(oracle, retry.ObjectFile() |> Helpers.get |> identityOf)
        | _ -> failwith "unknown session mode"

        printfn "NATIVE-IMAGE-PROBE:%s" (NativeImageTests.Emit().Objects |> NativeObjects.identity |> ContentHash.value)

    // Check/latch/lifetime linearizability of the one scope-owned gate, plus
    // the allocation-free None observer branch on a latched scope.
    member _.ConcurrentProbe(_mode: string, _directory: string) =
        let slot, replacement = NativeImageTests.ConsumerSlot()

        let replacementBytes =
            if IntPtr.Size = 8 then
                BitConverter.GetBytes(replacement.ToInt64())
            else
                BitConverter.GetBytes(replacement.ToInt32())

        let runAll (scope: NativeImageScope) rounds =
            Array.init 8 (fun _ -> Task.Run(fun () -> Array.init rounds (fun _ -> scope.CheckCurrent())))
            |> Task.WhenAll
            |> fun tasks -> tasks.GetAwaiter().GetResult()
            |> Array.concat

        let captured: NativeImageScope option ref = ref None
        let current = ref None

        CompilerBuildIdentity.withNativeImages current (fun _ ->
            let scope = current.Value.Value
            captured.Value <- Some scope
            Assert.True((runAll scope 3 |> Array.forall Result.isOk))

            NativeImageTests.ChangeMapped(
                slot,
                replacementBytes,
                fun () -> Assert.True((runAll scope 1 |> Array.forall Result.isError))
            )

            Assert.True((runAll scope 2 |> Array.forall Result.isError))

            // Allocation: the latched check on this live scope must not grow
            // when an observer is installed, and constructs nothing when None.
            let measure () =
                for _ in 1..100 do
                    CompilerBuildIdentity.nativeCurrent "alloc" current |> ignore

                let before = GC.GetAllocatedBytesForCurrentThread()

                for _ in 1..10000 do
                    CompilerBuildIdentity.nativeCurrent "alloc" current |> ignore

                GC.GetAllocatedBytesForCurrentThread() - before

            // One sample can include JIT or tiering allocations on this thread; the check's own
            // allocation is the minimum over a few samples, against the unchanged bound.
            let sample () =
                Seq.init 3 (fun _ -> measure ()) |> Seq.min

            let withoutObserver = sample ()
            let previous = CompilerBuildIdentity.getBeforeCheckObserver ()
            CompilerBuildIdentity.setBeforeCheckObserver (Some(fun _ _ -> ()))

            let withObserver =
                try
                    sample ()
                finally
                    CompilerBuildIdentity.setBeforeCheckObserver previous

            Assert.InRange(withoutObserver, 0L, 1024L)
            Assert.Equal(withoutObserver, withObserver))
        |> ignore

        Assert.True(current.Value.IsNone)
        let closed = captured.Value.Value
        Assert.True((runAll closed 2 |> Array.forall Result.isError))

        // Race net on a fresh scope: once any check has returned the latched
        // refusal, no check started after that return may report Ok.
        let raceCurrent = ref None

        CompilerBuildIdentity.withNativeImages raceCurrent (fun _ ->
            let scope = raceCurrent.Value.Value
            let results = System.Collections.Concurrent.ConcurrentQueue<int64 * int64 * bool>()
            let mutable sequence = 0L
            let mutable firstErrorEnd = Int64.MaxValue
            let mutable completed = 0

            let workers =
                Array.init 8 (fun _ ->
                    Helpers.dedicatedAction (fun () ->
                        for _ in 1..24 do
                            let started = Interlocked.Increment(&sequence)
                            let outcome = scope.CheckCurrent()
                            let ended = Interlocked.Increment(&sequence)
                            results.Enqueue(started, ended, Result.isOk outcome)

                            if Result.isError outcome then
                                let mutable seen = Volatile.Read(&firstErrorEnd)

                                while ended < seen
                                      && Interlocked.CompareExchange(&firstErrorEnd, ended, seen) <> seen do
                                    seen <- Volatile.Read(&firstErrorEnd)

                            Interlocked.Increment(&completed) |> ignore))

            // Mutate once some checks are in flight, restore once the latch
            // has been observed; both bounds keep the child finite.
            let mutable spins = 0

            while Volatile.Read(&completed) < 8 && spins < 2000000 do
                spins <- spins + 1
                Thread.SpinWait 64

            Assert.True(Volatile.Read(&completed) >= 8)

            NativeImageTests.ChangeMapped(
                slot,
                replacementBytes,
                fun () ->
                    let mutable waits = 0

                    while Volatile.Read(&firstErrorEnd) = Int64.MaxValue && waits < 2000000 do
                        waits <- waits + 1
                        Thread.SpinWait 64

                    Assert.True(Volatile.Read(&firstErrorEnd) < Int64.MaxValue)
            )

            Task.WhenAll(workers).GetAwaiter().GetResult() |> ignore
            let firstError = Volatile.Read(&firstErrorEnd)
            Assert.True(firstError < Int64.MaxValue)

            for started, _, ok in results do
                Assert.False(ok && started > firstError)

            Assert.True((scope.CheckCurrent()).IsError))
        |> ignore

        // Restoration is per scope: a fresh scope over the restored mapping is
        // healthy again while the latched ones above stay refused.
        let fresh = ref None

        CompilerBuildIdentity.withNativeImages fresh (fun _ -> Assert.Equal(Ok(), fresh.Value.Value.CheckCurrent()))
        |> ignore

        Assert.True((closed.CheckCurrent()).IsError)

        printfn "NATIVE-IMAGE-PROBE:%s" (NativeImageTests.Emit().Objects |> NativeObjects.identity |> ContentHash.value)

    // The actual after-wait gate: the owner's observer holds its compile
    // inside the memo gate at the leaf-emit site while a second request waits
    // on the same key; the waiter's own serve/replay check then decides.
    member _.AfterWaitProbe(mode: string, directory: string) =
        let slot, replacement = NativeImageTests.ConsumerSlot()
        let qualified = NativeImageTests.ConsumerQualified()
        let root = Path.Combine(directory, "consumer")
        NativeImageTests.ConsumerProgram(root, false)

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

        let memo = LibraryCompilationMemo.create 64
        let library = session.Snapshot.Dependencies |> List.exactlyOne |> snd

        let newWork () =
            let work =
                CompilationHost.compilationWorkMeasured request QueryLimits.defaults true
                |> Helpers.get

            { work with BoundAggregateWork = true }

        // Each request stages into its own directory, as production builds do;
        // the two requests contend only on the memo gate under test.
        let compileWith (work: CompilationHost.CompilationWork) (stagingName: string) =
            let authorities = PackageCompilation.captureAuthorities work session.Snapshot
            let staging = Path.Combine(root, stagingName)
            Directory.CreateDirectory staging |> ignore

            let _, _, compile =
                PackageCompilation.libraryCompiler memo work session.Snapshot staging authorities

            CompilerBuildIdentity.withNativeImages work.NativeImages (fun _ -> compile library)

        let emissions (work: CompilationHost.CompilationWork) =
            work.Queries.PhaseRecords()
            |> List.filter (fun row -> row.Name = "llvm-emit")
            |> List.sumBy _.CallCount

        let started = new ManualResetEventSlim(false)
        let release = new ManualResetEventSlim(false)
        let failure = IOException "after-wait observer failure"
        let waiterSites = ResizeArray<string>()
        let ownerWork = newWork ()
        let waiterWork = newWork ()

        let owner =
            Helpers.dedicated (fun () ->
                let previous = CompilerBuildIdentity.getBeforeCheckObserver ()

                CompilerBuildIdentity.setBeforeCheckObserver (
                    Some(fun site _ ->
                        if site = "leaf-emit" && not started.IsSet then
                            started.Set()
                            Assert.True(release.Wait(TimeSpan.FromSeconds 30.0)))
                )

                try
                    compileWith ownerWork "staging-owner"
                finally
                    CompilerBuildIdentity.setBeforeCheckObserver previous)

        try
            Assert.True(started.Wait(TimeSpan.FromSeconds 30.0))

            let waiter =
                Helpers.dedicated (fun () ->
                    let restore, sites, poisoned =
                        NativeImageTests.ConsumerObserver(
                            slot,
                            replacement,
                            Some("memo-replay", 1),
                            if mode = "throw" then Some failure else None
                        )

                    use _ = restore

                    let outcome =
                        try
                            Ok(compileWith waiterWork "staging-waiter")
                        with problem ->
                            Error problem

                    lock waiterSites (fun () -> waiterSites.AddRange sites)
                    outcome, poisoned ())

            if qualified then
                // The waiter cannot finish while the owner holds the gate;
                // after a bounded settle it must still be waiting, and its
                // recorded memo-replay site proves the after-wait serve path.
                for _ in 1..200000 do
                    Thread.SpinWait 256

                Assert.False waiter.IsCompleted

            release.Set()
            let ownerResult = owner.GetAwaiter().GetResult() |> Helpers.get
            let waiterOutcome, waiterPoisoned = waiter.GetAwaiter().GetResult()
            printfn "SITES-after-wait-%s:%s" mode (String.concat "," waiterSites)
            Assert.Equal(1L, emissions ownerWork)

            match mode with
            | "throw" ->
                match waiterOutcome with
                | Error problem -> Assert.Same(failure, problem)
                | Ok(Error(InfrastructureFailure message)) -> Assert.Contains("after-wait observer failure", message)
                | Ok _ when not qualified -> ()
                | Ok _ -> failwith "throwing after-wait observer was swallowed"

                // The acquired gate released despite the throw: a third
                // request obtains the owner's product without emitting.
                let thirdWork = newWork ()
                let third = compileWith thirdWork "staging-third" |> Helpers.get
                Assert.Equal((if qualified then 0L else 1L), emissions thirdWork)

                Assert.Equal<byte>(File.ReadAllBytes ownerResult.BundlePath, File.ReadAllBytes third.BundlePath)
            | _ ->
                let waiterResult =
                    match waiterOutcome with
                    | Ok result -> result |> Helpers.get
                    | Error problem -> raise problem

                Assert.Equal((if qualified then 1 else 0), waiterPoisoned)
                Assert.Equal(1L, emissions waiterWork)

                Assert.Equal<byte>(File.ReadAllBytes ownerResult.BundlePath, File.ReadAllBytes waiterResult.BundlePath)

                Assert.Equal<ContentHash list>(
                    ownerResult.ObjectPaths |> List.map (File.ReadAllBytes >> ContentHash.ofBytes),
                    waiterResult.ObjectPaths |> List.map (File.ReadAllBytes >> ContentHash.ofBytes)
                )

                Assert.Equal(
                    ownerWork.Queries.RequestWorkTotal "mir-work",
                    waiterWork.Queries.RequestWorkTotal "mir-work"
                )
        finally
            release.Set()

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
                        fun () -> Assert.True((CompilerBuildIdentity.nativeCurrent "test-probe" current).IsError)
                    )

                    Assert.True((CompilerBuildIdentity.nativeCurrent "test-probe" current).IsError))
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
                let observed = CompilerBuildIdentity.nativeCurrent "test-probe" current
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

    [<Theory;
      InlineData("observe-only");
      InlineData("cold-entry");
      InlineData("cold-memo-key");
      InlineData("cold-leaf-emit");
      InlineData("cold-driver-backend");
      InlineData("cold-executable-reuse");
      InlineData("cold-publish-leaf");
      InlineData("cold-publish-root");
      InlineData("cold-retain");
      InlineData("cold-retained");
      InlineData("cold-link-store");
      InlineData("cold-link-select");
      InlineData("cold-link-publish");
      InlineData("cold-throw");
      InlineData("source-error");
      InlineData("warm-serve");
      InlineData("warm-replay");
      InlineData("warm-produce");
      InlineData("warm-store-lookup");
      InlineData("warm-store-leaf");
      InlineData("warm-store-serve");
      InlineData("warm-publish-served");
      InlineData("warm-link-lookup");
      InlineData("warm-link-current")>]
    member _.``actual native consumer gates refuse only after a latched mapped mutation``(mode: string) =
        NativeImageTests.RunIsolated("ConsumerProbe", mode)

    [<Theory;
      InlineData("library-publish");
      InlineData("library-current");
      InlineData("driver-publish");
      InlineData("driver-current");
      InlineData("executable-publish");
      InlineData("executable-replay")>]
    member _.``actual native query gates refuse hits and retention after a latched mapped mutation``(mode: string) =
        NativeImageTests.RunIsolated("QueryProbe", mode)

    [<Theory;
      InlineData("session-backend");
      InlineData("session-publish");
      InlineData("session-current");
      InlineData("session-cancel")>]
    member _.``actual native session gates refuse retention after a latched mapped mutation``(mode: string) =
        NativeImageTests.RunIsolated("SessionProbe", mode)

    // INT-5 (S5-R128): a gate check inside a held scope compares every loaded base with its
    // held file again but reuses the identity the scope first observed (the held stream cannot
    // change), so repeated checks perform no file observation.
    [<Fact>]
    member _.``native gate checks in a held scope reobserve no held file``() =
        let current = ref None

        CompilerBuildIdentity.withNativeImages current (fun status ->
            Assert.True(status.IsOk)
            let before = ToolchainFileLease.observationsOnThread ()

            for _ in 1..3 do
                Assert.True((CompilerBuildIdentity.nativeCurrent "int5-probe" current).IsOk)

            Assert.Equal(before, ToolchainFileLease.observationsOnThread ()))

    // REV-LLVM F1 (S5-R131): a reused held-file identity still re-reads the file tuple; a
    // tuple that differs from the one recorded at first observation (a write through a
    // mapping created before the scope) is refused.
    [<Fact>]
    member _.``a held loaded image whose file tuple changed is refused``() =
        let files = Backend.nativeImageFiles () |> Helpers.get

        Backend.withNativeImageFiles (fun loaded ->
            use scope = ToolchainFileLease.hold ()
            let path, address = loaded |> List.find (fun (path, _) -> path = List.head files)
            let first = scope.LoadedIdentity(path, address)
            Assert.True(first.IsOk)
            Assert.Equal(first, scope.LoadedIdentity(path, address))
            Assert.True(scope.PerturbRecordedTuple path)
            Assert.True(scope.LoadedIdentity(path, address).IsError)
            Ok())
        |> Helpers.get

    // INT-4 (S5-R124): every native gate rechecks the observation, so one check must stay
    // cheap. The import-table walk validates readable memory per region, not per table byte
    // (it queried before every name character: ~54 ms per check, seconds per warm build).
    [<Fact>]
    member _.``one native observation check queries readable regions not every import table byte``() =
        Backend.withNativeImageObservation (fun observation ->
            let before = Backend.nativeRegionQueryCount ()
            Assert.Equal(Ok(), observation.IsCurrent())
            let queries = Backend.nativeRegionQueryCount () - before
            Assert.True(queries > 0L)
            Assert.True(observation.Bindings.Length > 100)

            Assert.True(
                queries < int64 observation.Bindings.Length,
                $"{queries} region queries for {observation.Bindings.Length} bindings"
            ))
        |> Helpers.get

    [<Fact>]
    member _.``native image scope check latch and closure are linearizable``() =
        NativeImageTests.RunIsolated("ConcurrentProbe", "concurrent")

    [<Theory; InlineData("poison"); InlineData("throw")>]
    member _.``actual after-wait native gate decides on the waiting request``(mode: string) =
        NativeImageTests.RunIsolated("AfterWaitProbe", mode)
