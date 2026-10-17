// What this file is:
// Persistent library cache tests (COMPILER-CACHE-001, decision OD4). `LibraryArtifactCacheTests` is one xUnit class.
// What it does:
// Drives the real bukc host in separate processes against a private cache and key directory per
// test (BUK_CACHE_DIR, BUK_CACHE_KEY_DIR) and checks fresh-process reuse with native execution,
// corruption, interface/object substitution, foreign and rotated keys, changed inputs and authority,
// concurrent and interrupted writes, the key store's failure modes, eviction and `bukc cache clean`.
// In-process cases pin the Linux permission decision, bundle resealing, the producer's retention of
// exactly the verified image and the separation of cache trust from any bundle trust.
// Why and how:
// A cache hit is only a trust source: every cell must show that a damaged, substituted or
// mismatched entry is rejected with a recorded reason and rebuilt, and that a reused build is
// byte-identical to and behaves like a cold one. `bukc build --report` reports the store's spans and
// reason counters; the executable runs separately as the runtime oracle.
namespace Buk.Tests

open System
open System.Diagnostics
open System.Collections.Generic
open System.IO
open System.Reflection.Metadata
open System.Reflection.PortableExecutable
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Semantics
open Xunit

module private CacheFixture =
    let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    // cache-app -> cache-mid -> cache-base covers the leaf and dependent library routes.
    let create () =
        let root = Helpers.testArtifactRoot "library-cache"
        write root "base/buk.toml" "[package]\nname = \"cache-base\"\nkind = \"library\"\nroot = \"src\"\n"

        write
            root
            "base/src/base.buk"
            "module Cache.Base; import Cache.Detail.{Offset}; func Keep[T](value: T): T requires T: Copy { return value; } export func Base(): i32 { return Keep(40) + Offset(); }"

        // A second member module: the library package has two source files.
        write root "base/src/detail.buk" "module Cache.Detail; internal func Offset(): i32 { return 0; }"

        write
            root
            "mid/buk.toml"
            "[package]\nname = \"cache-mid\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nbase = { path = \"../base\" }\n"

        write
            root
            "mid/src/mid.buk"
            "module Cache.Mid; import Cache.Base.{Base}; export func Mid(): i32 { return Base() + 2; }"

        write
            root
            "app/buk.toml"
            "[package]\nname = \"cache-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmid = { path = \"../mid\" }\n"

        write root "app/src/main.buk" "module Main; import Cache.Mid.{Mid}; export func Main(): i32 { return Mid(); }"
        root

    let manifest root = Path.Combine(root, "app", "buk.toml")

    let rootOnly source =
        let root = create ()

        write
            root
            "app/buk.toml"
            "[package]\nname = \"cache-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"

        write root "app/src/main.buk" source
        root

    /// A CLI request whose persistent store and key directory lie under `root` (memo-cache,
    /// memo-keys): the store a memo-level test's builds use.
    let storeRequest root =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        variables["BUK_CACHE_DIR"] <- Path.Combine(root, "memo-cache")
        variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, "memo-keys")
        variables.Remove "BUK_CACHE_MAX_BYTES" |> ignore

        { request with
            Environment =
                BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                |> Helpers.get
            UserStore = true }

    let buildWith memo (request: BuildRequest) limits root output =
        NativeBuild.buildWithSessionMeasured
            memo
            { Inspect = false }
            (PackageCompilation.createSessionWithPolicyMeasured request limits (manifest root) true)
            true
            (Path.Combine(root, output))
            WorkMeasure.Measured

    let calls name (queries: QueryExecutor) =
        queries.PhaseRecords()
        |> List.filter (fun phase -> phase.Name = name)
        |> List.sumBy _.CallCount

    /// A private store and key directory for one test.
    type Environment =
        { Cache: string
          Keys: string
          Settings: (string * string) list }

    let environment root =
        let cache = Path.Combine(root, "cache")
        let keys = Path.Combine(root, "keys")

        { Cache = cache
          Keys = keys
          Settings = [ "BUK_CACHE_DIR", cache; "BUK_CACHE_KEY_DIR", keys ] }

    let withSetting name value (environment: Environment) =
        { environment with
            Settings = (name, value) :: (environment.Settings |> List.filter (fst >> (<>) name)) }

    let entries (environment: Environment) =
        let directory = LibraryArtifactStore.entriesDirectory environment.Cache

        if Directory.Exists directory then
            Directory.GetFiles(directory, "*.entry")
            |> Array.filter (fun path -> Path.GetFileNameWithoutExtension(path).Length = 64)
            |> Array.sort
        else
            [||]

    let bundle (entry: LibraryArtifactStore.Entry) =
        match entry.Receipt with
        | LibraryArtifactStore.LibraryInterface bytes -> bytes
        | _ -> failwith "expected a library receipt"

    let temporaries (environment: Environment) =
        let directory = LibraryArtifactStore.entriesDirectory environment.Cache

        if Directory.Exists directory then
            Directory.GetFiles(directory, "*.tmp")
        else
            [||]

    let compiler () = Helpers.compilerPath ()

    // Runs the real bukc host with the environment's settings. Standard input is a closed pipe,
    // so a measured executable never waits on the test host's input.
    let bukcWith compilerPath (environment: Environment) (arguments: string list) =
        let start =
            ProcessStartInfo(
                compilerPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetTempPath()
            )

        arguments |> List.iter start.ArgumentList.Add

        for name, value in environment.Settings do
            start.Environment[name] <- value

        use child = Process.Start start
        child.StandardInput.Close()
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()
        child.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult()

    let bukcIn environment arguments =
        bukcWith (compiler ()) environment arguments

    /// One measured build: spans by name with call counts, counters, the executed exit code and
    /// the executable's bytes.
    type Sample =
        { Spans: Map<string, int64>
          Counters: Map<string, int64>
          ExitCode: int
          Executable: byte array
          Error: string }

    let measureWith compilerPath (environment: Environment) manifest (buildOut: string) =
        let sample = Path.Combine(buildOut + "-sample", "sample.json")

        let exitCode, _, error =
            bukcWith compilerPath environment [ "build"; manifest; "--out"; buildOut; "--report"; sample ]

        Assert.True((exitCode = 0), $"bukc measure failed ({exitCode}): {error}")
        use document = JsonDocument.Parse(File.ReadAllText sample)
        let json = document.RootElement

        let named (property: string) (value: string) =
            json.GetProperty(property).EnumerateArray()
            |> Seq.map (fun item -> item.GetProperty("name").GetString(), item.GetProperty(value).GetInt64())
            |> Map.ofSeq

        // The one executable among the outputs (on Linux beside its `.o` object and `.bki`
        // interfaces, so a name prefix is not enough): `.exe` on Windows, no extension elsewhere.
        let executable =
            Directory.GetFiles buildOut
            |> Array.filter (fun path ->
                if OperatingSystem.IsWindows() then
                    path.EndsWith(".exe", StringComparison.Ordinal)
                else
                    String.IsNullOrEmpty(Path.GetExtension path))
            |> Array.exactlyOne

        let start =
            ProcessStartInfo(executable, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true)

        use child = Process.Start start
        child.StandardInput.Close()
        child.WaitForExit()
        Assert.Equal(JsonValueKind.Null, json.GetProperty("executionExitCode").ValueKind)
        Assert.Equal(0, json.GetProperty("measuredRawLlvmChars").GetInt32())
        Assert.Equal(0, json.GetProperty("measuredLlvmChars").GetInt32())

        { Spans = named "phases" "callCount"
          Counters = named "counters" "value"
          ExitCode = child.ExitCode
          Executable = File.ReadAllBytes executable
          Error = error }

    let measure environment manifest buildOut =
        measureWith (compiler ()) environment manifest buildOut

    let span name (sample: Sample) =
        sample.Spans |> Map.tryFind name |> Option.defaultValue 0L

    let counter name (sample: Sample) =
        sample.Counters |> Map.tryFind name |> Option.defaultValue 0L

    // The library compiler's own spans: absent when every library came from the store.
    let compiledLibraries (sample: Sample) =
        span "leaf-bind" sample + span "final-projection" sample

    // Entry layout (LibraryArtifactStore): magic 8, key id 32, library key 64, three i32 lengths,
    // then bundle, object and trace, then a 32-byte HMAC.
    let headerLength = 8 + 32 + 64 + 12

    let regions (bytes: byte array) =
        let length offset = BitConverter.ToInt32(bytes, offset)
        let bundle = length 104
        let object = length 108
        let trace = length 112
        bundle, object, trace

    let flip (path: string) offset =
        let bytes = File.ReadAllBytes path
        bytes[offset] <- bytes[offset] ^^^ 0x5Auy
        File.WriteAllBytes(path, bytes)

open CacheFixture

[<Trait("Slice", "native"); Trait("Category", "LibraryCache")>]
type LibraryArtifactCacheTests() =

    [<Fact>]
    member _.``loaded compiler physical images have verified backing on Windows``() =
        if OperatingSystem.IsWindows() then
            Assert.DoesNotContain("unavailable:", CompilerBuildIdentity.physicalImage.Value)

            let assembly = typeof<CompilerFailure>.Assembly

            let expected =
                assembly.GetName().Name
                + "="
                + (ContentHash.ofBytes (File.ReadAllBytes assembly.Location) |> ContentHash.value)

            Assert.Equal(expected, CompilerBuildIdentity.physicalImageFor [ assembly ])

    [<Fact>]
    member _.``unlocated compiler images disable physical equality without changing authority identity``() =
        let authority = CompilerBuildIdentity.value.Value

        let image =
            Reflection.Assembly.Load(File.ReadAllBytes typeof<CompilerFailure>.Assembly.Location)

        Assert.Equal("", image.Location)
        let first = CompilerBuildIdentity.physicalImageFor [ image ]
        let second = CompilerBuildIdentity.physicalImageFor [ image ]
        Assert.StartsWith("unavailable:", first)
        Assert.NotEqual<string>(first, second)
        Assert.Equal(authority, CompilerBuildIdentity.value.Value)

    // PERF-VERIFY-001 R48: the host joins APP_CONTEXT_DEPS_FILES with ';' on every platform.
    // Splitting on Path.PathSeparator made every Linux process's library key unique.
    [<Fact>]
    member _.``host dependency manifests are listed by the host's semicolon separator on every platform``() =
        let listed =
            CompilerBuildIdentity.depsFiles (box "/fx/Microsoft.NETCore.App.deps.json;;/app/bukc.deps.json;")

        Assert.Equal<string array>([| "/app/bukc.deps.json"; "/fx/Microsoft.NETCore.App.deps.json" |], listed)

        Assert.Empty(CompilerBuildIdentity.depsFiles null)
        Assert.Empty(CompilerBuildIdentity.depsFiles (box 42))

    [<Fact>]
    member _.``readable host dependency manifests yield a stable identity and unobservable ones fail closed``() =
        let root = Directory.CreateTempSubdirectory "buk-host-deps-"

        try
            let first = Path.Combine(root.FullName, "app.deps.json")
            let second = Path.Combine(root.FullName, "fx.deps.json")
            File.WriteAllText(first, "{\"app\": 1}")
            File.WriteAllText(second, "{\"fx\": 2}")

            let listed = CompilerBuildIdentity.depsFiles (box (second + ";" + first))

            let identity = CompilerBuildIdentity.hostDependenciesOf listed
            Assert.DoesNotContain("unavailable:", identity)
            Assert.Equal(identity, CompilerBuildIdentity.hostDependenciesOf listed)

            File.WriteAllText(second, "{\"fx\": 3}")
            Assert.NotEqual<string>(identity, CompilerBuildIdentity.hostDependenciesOf listed)

            let missing = [| first; Path.Combine(root.FullName, "absent.deps.json") |]
            let unreadable = CompilerBuildIdentity.hostDependenciesOf missing
            Assert.StartsWith("unavailable:", unreadable)
            Assert.NotEqual<string>(unreadable, CompilerBuildIdentity.hostDependenciesOf missing)

            let unlisted = CompilerBuildIdentity.hostDependenciesOf [||]
            Assert.StartsWith("unavailable:", unlisted)
            Assert.NotEqual<string>(unlisted, CompilerBuildIdentity.hostDependenciesOf [||])
        finally
            root.Delete true

    // The Linux regression: under the real .NET host (here the test host) the listed
    // manifests are readable, so the process's host identity is a content identity.
    [<Fact>]
    member _.``the running host's dependency manifests yield a content identity``() =
        let listed =
            CompilerBuildIdentity.depsFiles (AppContext.GetData "APP_CONTEXT_DEPS_FILES")

        Assert.NotEmpty listed
        Assert.All(listed, fun path -> Assert.True(File.Exists path, path))
        Assert.DoesNotContain("unavailable:", CompilerBuildIdentity.hostDependencies.Value)
        Assert.Equal(CompilerBuildIdentity.hostDependenciesOf listed, CompilerBuildIdentity.hostDependencies.Value)

    [<Fact; Trait("Category", "Native")>]
    member _.``ReadyToRun preserves IL module identity but isolates physical compilation caches``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        let user = Helpers.compilerPath ()

        let jit =
            Path.Combine(
                Helpers.repositoryRoot AppContext.BaseDirectory,
                "src",
                "Buk.Compiler",
                "bin",
                "Release",
                "net10.0",
                (if OperatingSystem.IsWindows() then
                     "win-x64"
                 else
                     "linux-x64"),
                (if OperatingSystem.IsWindows() then
                     "bukc-host.exe"
                 else
                     "bukc-host")
            )

        let mvid assembly =
            use stream = File.OpenRead assembly
            use image = new PEReader(stream)
            let metadata = image.GetMetadataReader()
            metadata.GetGuid(metadata.GetModuleDefinition().Mvid)

        for name in [ "bukc-host.dll"; "Buk.Semantics.dll"; "Buk.Mir.dll" ] do
            let left = Path.Combine(Path.GetDirectoryName jit, name)
            let right = Path.Combine(Path.GetDirectoryName user, name)
            Assert.Equal(mvid left, mvid right)
            Assert.NotEqual(ContentHash.ofBytes (File.ReadAllBytes left), ContentHash.ofBytes (File.ReadAllBytes right))

        let ilOutput = Path.Combine(root, "il")
        let userOutput = Path.Combine(root, "ready-to-run")
        let il = measureWith jit environment manifest ilOutput
        let native = measureWith user environment manifest userOutput
        Assert.Equal(2L, span "library-store-miss" il)
        Assert.Equal(2L, span "library-store-miss" native)
        Assert.Equal(1L, span "executable-store-miss" native)
        Assert.Equal(0L, span "library-store-hit" native)
        Assert.Equal(0L, span "executable-store-hit" native)
        Assert.Equal(42, il.ExitCode)
        Assert.Equal(il.ExitCode, native.ExitCode)

        let artifacts output =
            Directory.GetFiles output
            |> Array.filter (fun path -> not (path.EndsWith(".bki", StringComparison.Ordinal)))
            |> Array.map (fun path -> Path.GetFileName path, File.ReadAllBytes path)
            |> Map.ofArray

        let left = artifacts ilOutput
        let right = artifacts userOutput
        Assert.Equal<string list>(left |> Map.keys |> Seq.toList, right |> Map.keys |> Seq.toList)

        for KeyValue(name, bytes) in left do
            Assert.Equal<byte>(bytes, right[name])

        let warm = measureWith user environment manifest (Path.Combine(root, "warm"))
        Assert.Equal(2L, span "library-store-hit" warm)
        Assert.Equal(1L, span "executable-store-hit" warm)
        Assert.Equal(0L, span "llvm-emit" warm)
        Assert.Equal<byte>(native.Executable, warm.Executable)
        Assert.Equal(42, warm.ExitCode)

    [<Fact>]
    member _.``executable receipts are bounded before encoding and cannot enter the library role``() =
        let root = create ()

        let key =
            LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
            |> Result.mapError _.Message
            |> Helpers.get

        let directory = Path.Combine(root, "store")

        let store =
            LibraryArtifactStore.open' directory key LibraryArtifactStore.defaultMaxBytes

        let hash = ContentHash.ofString "role-and-bounds"

        let receipt raw =
            LibraryArtifactStore.ExecutableCompilation { CodegenIdentity = raw }

        let product raw : LibraryArtifactStore.Entry =
            { Receipt = receipt raw
              Objects = []
              Object = [||]
              Work = [] }

        let exact = String('x', LibraryArtifactStore.maxExecutableReceiptBytes - 4)

        Assert.Equal(
            int64 LibraryArtifactStore.maxExecutableReceiptBytes,
            LibraryArtifactStore.receiptEncodedBytes (receipt exact)
        )

        Assert.True((LibraryArtifactStore.encode store hash (product exact)).IsSome)

        let utf8Exact =
            String('\u00e9', (LibraryArtifactStore.maxExecutableReceiptBytes - 4) / 2)

        Assert.Equal(
            int64 LibraryArtifactStore.maxExecutableReceiptBytes,
            LibraryArtifactStore.receiptEncodedBytes (receipt utf8Exact)
        )

        Assert.True((LibraryArtifactStore.encode store hash (product utf8Exact)).IsSome)
        Assert.True((LibraryArtifactStore.encode store hash (product (utf8Exact + "\u00e9"))).IsNone)
        let allocated = GC.GetAllocatedBytesForCurrentThread()
        Assert.True((LibraryArtifactStore.encode store hash (product (exact + "x"))).IsNone)
        // The caller's new string is the only large allocation; no serialized image is built.
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < int64 exact.Length * 3L)
        let small = product "é"
        LibraryArtifactStore.publish store hash small |> Helpers.get

        let executable =
            Directory.GetFiles(directory, "executable-*.entry") |> Array.exactlyOne

        File.Copy(executable, Path.Combine(directory, ContentHash.value hash + ".entry"))

        match LibraryArtifactStore.lookup store LibraryArtifactStore.Library hash with
        | LibraryArtifactStore.Rejected "role" -> ()
        | other -> failwithf "an executable receipt entered the library role: %A" other

        match LibraryArtifactStore.lookup store LibraryArtifactStore.Executable hash with
        | LibraryArtifactStore.Hit entry -> Assert.Equal(small, entry)
        | other -> failwithf "an executable receipt failed round-trip: %A" other

    [<Fact; Trait("Category", "Native")>]
    member _.``a fresh process reuses every library and builds the identical executable``() =
        let root = create ()
        let environment = environment root
        let cold = measure environment (manifest root) (Path.Combine(root, "cold"))

        Assert.Equal(2L, span "library-store-miss" cold)
        Assert.Equal(2L, span "library-store-publish" cold)
        Assert.Equal(1L, span "executable-store-miss" cold)
        Assert.Equal(1L, span "executable-store-publish" cold)
        Assert.True(compiledLibraries cold > 0L)
        Assert.Equal(2, (entries environment).Length)
        Assert.Empty(temporaries environment)

        let warm = measure environment (manifest root) (Path.Combine(root, "warm"))
        Assert.Equal(2L, span "library-store-hit" warm)
        Assert.Equal(0L, span "library-store-miss" warm)
        Assert.Equal(1L, span "executable-store-hit" warm)
        Assert.Equal(0L, span "compile-consumer" warm)
        Assert.Equal(0L, compiledLibraries warm)
        Assert.Equal<byte>(cold.Executable, warm.Executable)
        Assert.Equal(42, cold.ExitCode)
        Assert.Equal(42, warm.ExitCode)

    [<Fact; Trait("Category", "NativePartitions")>]
    member _.``partition receipts authenticate image identity work bounds and role separately from roots``() =
        let root = Helpers.testArtifactRoot "partition-store-protocol"

        let key =
            LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
            |> Result.mapError _.Message
            |> Helpers.get

        let directory = Path.Combine(root, "store")

        let store =
            LibraryArtifactStore.open' directory key LibraryArtifactStore.defaultMaxBytes

        let identity = ContentHash.ofString "partition-store"
        let image = [| 1uy; 2uy; 3uy |]

        let receipt count : LibraryArtifactStore.PartitionReceipt =
            { PartitionKey = "support"
              CodegenIdentity = identity
              ImageIdentity = ContentHash.ofBytes image
              CleanupWork =
                [ { Owner = "stable-owner"
                    Operations = List.replicate count { TypeKey = "stable-type" } } ] }

        let entry count : LibraryArtifactStore.Entry =
            { Receipt = LibraryArtifactStore.NativePartition(receipt count)
              Objects = []
              Object = image
              Work = [] }

        let exact = entry EmissionPlan.CleanupWorkLimit
        let encoded = LibraryArtifactStore.encode store identity exact |> Option.get

        match LibraryArtifactStore.decode store identity encoded with
        | LibraryArtifactStore.Hit decoded -> Assert.Equal(exact, decoded)
        | other -> failwithf "an exact-bound partition failed round-trip: %A" other

        Assert.True((LibraryArtifactStore.encode store identity (entry (EmissionPlan.CleanupWorkLimit + 1))).IsNone)
        Assert.True((LibraryArtifactStore.encode store identity { exact with Object = [| 4uy |] }).IsNone)

        let conflicting =
            { receipt 1 with
                CleanupWork = [ (receipt 1).CleanupWork.Head; (receipt 2).CleanupWork.Head ] }

        Assert.True(
            (LibraryArtifactStore.encode
                store
                identity
                { exact with
                    Receipt = LibraryArtifactStore.NativePartition conflicting })
                .IsNone
        )

        let damaged = Array.copy encoded
        damaged[headerLength] <- damaged[headerLength] ^^^ 1uy

        Assert.Equal(LibraryArtifactStore.Rejected "authentication", LibraryArtifactStore.decode store identity damaged)

        let older = Array.copy encoded
        older[7] <- byte '3'
        Assert.Equal(LibraryArtifactStore.Rejected "malformed", LibraryArtifactStore.decode store identity older)
        LibraryArtifactStore.publish store identity exact |> Helpers.get

        let partitionPath =
            Path.Combine(directory, "partition-" + ContentHash.value identity + ".entry")

        File.Copy(partitionPath, Path.Combine(directory, ContentHash.value identity + ".entry"))

        Assert.Equal(
            LibraryArtifactStore.Rejected "role",
            LibraryArtifactStore.lookup store LibraryArtifactStore.Library identity
        )

        let objects = NativeSupport.syntheticObjects image |> NativeObjects.references

        let rootEntry: LibraryArtifactStore.Entry =
            { Receipt = LibraryArtifactStore.LibraryInterface [| 7uy |]
              Objects = objects
              Object = [||]
              Work = [] }

        let rootBytes = LibraryArtifactStore.encode store identity rootEntry |> Option.get

        match LibraryArtifactStore.decode store identity rootBytes with
        | LibraryArtifactStore.Hit decoded -> Assert.Equal(rootEntry, decoded)
        | other -> failwithf "an ordered root failed round-trip: %A" other

        Assert.True(
            (LibraryArtifactStore.encode
                store
                identity
                { rootEntry with
                    Objects = List.rev objects })
                .IsNone
        )

        Assert.True((LibraryArtifactStore.encode store identity { rootEntry with Object = image }).IsNone)

    // PERF-PRODUCTS-001 T2.2 (ruling R6): the projection signer is created on the first seal,
    // reseal or admission, once per process. A fresh process that builds a root without
    // dependencies seals nothing and creates none; a producing build and a build that reseals
    // store hits each create exactly one.
    [<Fact; Trait("Category", "Native")>]
    member _.``a process creates its projection signer only when a request seals and then once``() =
        let lone = rootOnly "module Main; export func Main(): i32 { return 42; }"

        let loneSample =
            measure (environment lone) (manifest lone) (Path.Combine(lone, "out"))

        Assert.Equal(42, loneSample.ExitCode)
        Assert.Equal(0L, counter "projection-signer-created" loneSample)

        let root = create ()
        let environment = environment root
        let cold = measure environment (manifest root) (Path.Combine(root, "cold"))
        Assert.Equal(2L, span "library-store-publish" cold)
        Assert.Equal(1L, counter "projection-signer-created" cold)

        // Store hits are resealed (CC1a is not adopted), so the warm process creates one too.
        let warm = measure environment (manifest root) (Path.Combine(root, "warm"))
        Assert.Equal(2L, span "library-store-hit" warm)
        Assert.Equal(1L, counter "projection-signer-created" warm)
        Assert.Equal<byte>(cold.Executable, warm.Executable)

    [<Fact; Trait("Category", "Native")>]
    member _.``a second build served from the in-memory memo creates no projection signer``() =
        let root = create ()
        let memo = LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity

        let signers (queries: QueryExecutor) =
            queries.Counters()
            |> List.filter (fun (name, _) -> name = "projection-signer-created")
            |> List.sumBy snd

        let build output =
            buildWith memo (BuildRequest.ofProcess ()) QueryLimits.defaults root output
            |> Helpers.get

        let first, firstQueries = build "first"
        Assert.True(signers firstQueries <= 1L)
        let second, secondQueries = build "second"
        Assert.Equal(2L, calls "library-cache-hit" secondQueries)
        Assert.Equal(0L, signers secondQueries)
        Assert.True(CompilationHost.projectionSignerCreated ())
        Assert.Equal(1, CompilationHost.projectionSignerCreations ())
        Assert.Equal<byte>(File.ReadAllBytes first.ExecutablePath, File.ReadAllBytes second.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``an executable receipt is rejected on corruption and edits invalidate it independently``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        let cold = measure environment manifest (Path.Combine(root, "cold"))

        let entry =
            Directory.GetFiles(LibraryArtifactStore.entriesDirectory environment.Cache, "executable-*.entry")
            |> Array.exactlyOne

        flip entry headerLength
        let rejected = measure environment manifest (Path.Combine(root, "rejected"))
        Assert.Equal(2L, span "library-store-hit" rejected)
        Assert.Equal(1L, span "executable-store-rejected" rejected)
        Assert.Equal(1L, span "compile-consumer" rejected)
        Assert.Equal<byte>(cold.Executable, rejected.Executable)

        write
            root
            "app/src/main.buk"
            "module Main; import Cache.Mid.{Mid}; export func Main(): i32 { return Mid() + 1; }"

        let edited = measure environment manifest (Path.Combine(root, "edited"))
        Assert.Equal(2L, span "library-store-hit" edited)
        Assert.Equal(1L, span "executable-store-miss" edited)
        Assert.Equal(43, edited.ExitCode)

    [<Fact; Trait("Category", "Native")>]
    member _.``Paranoid products are keyed apart from Production's and reused under Paranoid``() =
        // The verification policy is one more key field (ruling R6): a Paranoid build never reuses a
        // Production product, its own products are stored and reused, and its outputs are identical.
        let root = create ()
        let environment = environment root
        let cold = measure environment (manifest root) (Path.Combine(root, "cold"))
        let paranoid = withSetting "BUK_VERIFY" "paranoid" environment
        let first = measure paranoid (manifest root) (Path.Combine(root, "paranoid-first"))

        Assert.Equal(0L, span "library-store-hit" first)
        Assert.Equal(0L, span "executable-store-hit" first)
        Assert.Equal(1L, span "compile-consumer" first)
        Assert.True(compiledLibraries first > 0L)
        Assert.Equal<byte>(cold.Executable, first.Executable)

        let second =
            measure paranoid (manifest root) (Path.Combine(root, "paranoid-second"))

        Assert.Equal(2L, span "library-store-hit" second)
        Assert.Equal(1L, span "executable-store-hit" second)
        Assert.Equal(0L, compiledLibraries second)
        Assert.Equal<byte>(cold.Executable, second.Executable)

    [<Fact; Trait("Category", "Native")>]
    member _.``damaged or truncated entries are rejected with a reason and rebuilt``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        let cold = measure environment manifest (Path.Combine(root, "cold"))

        let pristine =
            entries environment |> Array.map (fun path -> path, File.ReadAllBytes path)

        let restore () =
            for path, bytes in pristine do
                File.WriteAllBytes(path, bytes)

        // Each damage applies to both entries; the region offsets come from each entry's header.
        let damages: (string * string * (string -> unit)) list =
            [ "bundle byte", "authentication", (fun path -> flip path headerLength)
              "object reference byte",
              "authentication",
              (fun path ->
                  let bundle, _, _ = regions (File.ReadAllBytes path)
                  flip path (headerLength + bundle - 1))
              "trace byte",
              "authentication",
              (fun path ->
                  let bundle, object, _ = regions (File.ReadAllBytes path)
                  flip path (headerLength + bundle + object))
              "authentication code", "authentication", (fun path -> flip path ((File.ReadAllBytes path).Length - 1))
              "library key", "authentication", (fun path -> flip path 40)
              "length field", "malformed", (fun path -> flip path 107)
              "truncation",
              "truncated",
              (fun path ->
                  let bytes = File.ReadAllBytes path
                  File.WriteAllBytes(path, bytes[.. bytes.Length / 2]))
              "magic", "malformed", (fun path -> flip path 0) ]

        for name, reason, damage in damages do
            restore ()

            for path, _ in pristine do
                damage path

            let sample =
                measure environment manifest (Path.Combine(root, "damaged-" + name.Replace(' ', '-')))

            Assert.True((2L = counter ("library-store-rejected:" + reason) sample), $"{name}: {sample.Counters}")
            Assert.Equal(0L, span "library-store-hit" sample)
            Assert.Equal(2L, span "library-store-publish" sample)
            Assert.True(compiledLibraries sample > 0L, name)
            Assert.Equal<byte>(cold.Executable, sample.Executable)
            Assert.Equal(42, sample.ExitCode)

        // The rebuilt entries are complete and valid again.
        let warm = measure environment manifest (Path.Combine(root, "rebuilt"))
        Assert.Equal(2L, span "library-store-hit" warm)

    [<Fact; Trait("Category", "Native")>]
    member _.``an interface or object from another validly signed entry never pairs with this one``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        let cold = measure environment manifest (Path.Combine(root, "cold"))

        let first, second =
            match entries environment with
            | [| a; b |] -> a, b
            | other -> failwithf "%A" other

        let firstBytes = File.ReadAllBytes first
        let secondBytes = File.ReadAllBytes second

        let parts (bytes: byte array) =
            let bundle, object, trace = regions bytes
            let header = bytes[.. headerLength - 1]
            let bundleBytes = bytes[headerLength .. headerLength + bundle - 1]
            let objectBytes = bytes[headerLength + bundle .. headerLength + bundle + object - 1]

            let traceBytes =
                bytes[headerLength + bundle + object .. headerLength + bundle + object + trace - 1]

            header, bundleBytes, objectBytes, traceBytes, bytes[bytes.Length - 32 ..]

        let assemble (header: byte array) (bundle: byte array) (object: byte array) (trace: byte array) mac =
            let header = Array.copy header
            BitConverter.GetBytes(bundle.Length).CopyTo(header, 104)
            BitConverter.GetBytes(object.Length).CopyTo(header, 108)
            BitConverter.GetBytes(trace.Length).CopyTo(header, 112)
            Array.concat [ header; bundle; object; trace; mac ]

        let h1, b1, o1, t1, m1 = parts firstBytes
        let h2, b2, o2, t2, m2 = parts secondBytes

        let store =
            LibraryArtifactStore.open'
                (LibraryArtifactStore.entriesDirectory environment.Cache)
                (LibraryCacheKey.obtainIn environment.Keys
                 |> Result.mapError _.Message
                 |> Helpers.get)
                LibraryArtifactStore.defaultMaxBytes

        let partition (rootEntry: string) =
            let key =
                Path.GetFileNameWithoutExtension rootEntry |> ContentHash.tryParse |> Option.get

            match LibraryArtifactStore.lookup store LibraryArtifactStore.Library key with
            | LibraryArtifactStore.Hit entry ->
                let reference = entry.Objects.Head

                Path.Combine(
                    LibraryArtifactStore.entriesDirectory environment.Cache,
                    "partition-" + ContentHash.value reference.CodegenIdentity + ".entry"
                )
            | other -> failwithf "expected a complete root receipt: %A" other

        let firstPartition = partition first
        let secondPartition = partition second
        let firstPartitionBytes = File.ReadAllBytes firstPartition
        let secondPartitionBytes = File.ReadAllBytes secondPartition
        let ph1, pb1, po1, pt1, pm1 = parts firstPartitionBytes
        let ph2, pb2, po2, pt2, pm2 = parts secondPartitionBytes

        let substitutions =
            [ "second's object in first",
              firstPartition,
              assemble ph1 pb1 po2 pt1 pm1,
              secondPartition,
              assemble ph2 pb2 po1 pt2 pm2,
              "native-authentication"
              "second's interface in first",
              first,
              assemble h1 b2 o1 t1 m1,
              second,
              assemble h2 b1 o2 t2 m2,
              "authentication"
              // Each whole entry is validly signed, but it names the other library key.
              "swapped entries", first, secondBytes, second, firstBytes, "key-mismatch" ]

        for name, firstPath, forFirst, secondPath, forSecond, reason in substitutions do
            for path, bytes in
                [ first, firstBytes
                  second, secondBytes
                  firstPartition, firstPartitionBytes
                  secondPartition, secondPartitionBytes ] do
                File.WriteAllBytes(path, bytes)

            File.WriteAllBytes(firstPath, forFirst)
            File.WriteAllBytes(secondPath, forSecond)

            let sample =
                measure environment manifest (Path.Combine(root, name.Replace(' ', '-').Replace("'", "")))

            Assert.True((2L = counter ("library-store-rejected:" + reason) sample), $"{name}: {sample.Counters}")
            Assert.Equal(0L, span "library-store-hit" sample)
            Assert.Equal<byte>(cold.Executable, sample.Executable)
            Assert.Equal(42, sample.ExitCode)

    [<Fact; Trait("Category", "Native")>]
    member _.``entries signed by another or a rotated key are rejected and rebuilt``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        measure environment manifest (Path.Combine(root, "cold")) |> ignore

        // Another user's key: a different key directory over the same store.
        let foreign =
            environment
            |> withSetting "BUK_CACHE_KEY_DIR" (Path.Combine(root, "other-keys"))

        let other = measure foreign manifest (Path.Combine(root, "foreign"))
        Assert.Equal(2L, counter "library-store-rejected:foreign-key" other)
        Assert.Equal(2L, span "library-store-publish" other)

        // The original key now meets entries the other key signed.
        let back = measure environment manifest (Path.Combine(root, "back"))
        Assert.Equal(2L, counter "library-store-rejected:foreign-key" back)

        // Rotation deletes the key and every entry; entries kept aside meet the new key.
        let kept =
            entries environment |> Array.map (fun path -> path, File.ReadAllBytes path)

        let stored =
            Directory.GetFiles(LibraryArtifactStore.entriesDirectory environment.Cache, "*.entry").Length

        let exitCode, output, error =
            bukcIn environment [ "cache"; "clean"; "--rotate-key" ]

        Assert.True((exitCode = 0), error)
        // Rotation removes every physical role, including the root's referenced partitions.
        Assert.True(stored > kept.Length)
        Assert.Contains($"removed {stored} compilation cache entries", output)
        Assert.Contains("deleted the cache key", output)
        Assert.Empty(entries environment)
        Assert.Empty(Directory.GetFiles(LibraryArtifactStore.entriesDirectory environment.Cache, "*.entry"))
        Assert.False(File.Exists(Path.Combine(environment.Keys, "library-cache.key")))

        for path, bytes in kept do
            File.WriteAllBytes(path, bytes)

        let rotated = measure environment manifest (Path.Combine(root, "rotated"))
        Assert.Equal(2L, counter "library-store-rejected:foreign-key" rotated)
        Assert.Equal(42, rotated.ExitCode)
        Assert.True(File.Exists(Path.Combine(environment.Keys, "library-cache.key")))

    [<Fact; Trait("Category", "Native")>]
    member _.``changed sources, manifests, dependencies and profiles miss exactly the affected libraries``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        measure environment manifest (Path.Combine(root, "cold")) |> ignore

        // A root executable compile binds its closure's admitted images, not their sources, so
        // it hits whenever every dependency's image is unchanged (decision ECUT1); the build
        // still relinks the fresh dependency objects.
        let expect name hits misses rootHit =
            let sample = measure environment manifest (Path.Combine(root, name))
            Assert.True((hits = span "library-store-hit" sample), $"{name} hits: {sample.Spans}")
            Assert.True((misses = span "library-store-miss" sample), $"{name} misses: {sample.Spans}")

            if rootHit then
                Assert.Equal(1L, span "executable-store-hit" sample)
                Assert.Equal(0L, span "compile-consumer" sample)
            else
                Assert.Equal(1L, span "executable-store-miss" sample)
                Assert.Equal(0L, span "executable-store-hit" sample)
                Assert.Equal(1L, span "compile-consumer" sample)

            sample

        // One private source byte of the dependent library: the leaf hits, and so does the
        // root, whose key binds the dependent's unchanged image.
        write
            root
            "mid/src/mid.buk"
            "module Cache.Mid; import Cache.Base.{Base}; export func Mid(): i32 { return Base() + 3; }"

        Assert.Equal(43, (expect "mid-source" 1L 1L true).ExitCode)

        // One private source byte of the leaf changes its own key only: its image, which is all
        // the dependent's key binds of it, is unchanged (OC11 as amended by ECUT1: full source
        // identity of the compiled package).
        write
            root
            "base/src/base.buk"
            "module Cache.Base; import Cache.Detail.{Offset}; func Keep[T](value: T): T requires T: Copy { return value; } export func Base(): i32 { return Keep(41) + Offset(); }"

        Assert.Equal(44, (expect "base-source" 1L 1L true).ExitCode)

        // A byte of the leaf's second member module.
        write root "base/src/detail.buk" "module Cache.Detail; internal func Offset(): i32 { return 1; }"
        Assert.Equal(45, (expect "base-member" 1L 1L true).ExitCode)

        // A manifest byte (a comment) of the leaf.
        write root "base/buk.toml" "# edited\n[package]\nname = \"cache-base\"\nkind = \"library\"\nroot = \"src\"\n"
        expect "base-manifest" 1L 1L true |> ignore

        // A changed dependency edge: mid gains a second dependency on an identical copy.
        write root "extra/buk.toml" "[package]\nname = \"cache-extra\"\nkind = \"library\"\nroot = \"src\"\n"
        write root "extra/src/extra.buk" "module Cache.Extra; export func Extra(): i32 { return 0; }"

        write
            root
            "mid/buk.toml"
            "[package]\nname = \"cache-mid\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nbase = { path = \"../base\" }\nextra = { path = \"../extra\" }\n"

        expect "mid-dependency" 1L 2L false |> ignore

        // Another optimization profile is another key for every library.
        for profile in [ "o2"; "development" ] do
            let sample = Path.Combine(root, profile + "-sample", "sample.json")

            let exitCode, _, error =
                bukcIn
                    environment
                    [ "measure"
                      "native"
                      manifest
                      "--profile"
                      profile
                      "--out"
                      sample
                      "--build-out"
                      Path.Combine(root, profile) ]

            Assert.True((exitCode = 0), error)
            let text = File.ReadAllText sample
            Assert.Contains("\"library-store-miss\"", text)
            Assert.DoesNotContain("\"library-store-hit\"", text)
            use document = JsonDocument.Parse text

            let count name =
                document.RootElement.GetProperty("phases").EnumerateArray()
                |> Seq.filter (fun phase -> phase.GetProperty("name").GetString() = name)
                |> Seq.sumBy (fun phase -> phase.GetProperty("callCount").GetInt64())

            Assert.Equal(1L, count "executable-store-miss")
            Assert.Equal(0L, count "executable-store-hit")
            Assert.Equal(1L, count "compile-consumer")

            // The same policy's ordinary receipt hit reproduces the diagnostic
            // cold object's executable without requesting or caching inspection.
            let warm = Path.Combine(root, profile + "-warm")
            let warmSample = Path.Combine(root, profile + "-warm.json")

            let warmExit, _, warmError =
                bukcIn
                    environment
                    [ "build"
                      manifest
                      "--profile"
                      profile
                      "--out"
                      warm
                      "--report"
                      warmSample ]

            Assert.True((warmExit = 0), warmError)
            use warmDocument = JsonDocument.Parse(File.ReadAllText warmSample)
            let warmPhases = warmDocument.RootElement.GetProperty("phases").EnumerateArray()
            Assert.Contains(warmPhases, fun phase -> phase.GetProperty("name").GetString() = "executable-store-hit")
            Assert.Equal(0, warmDocument.RootElement.GetProperty("measuredRawLlvmChars").GetInt32())
            Assert.Equal(0, warmDocument.RootElement.GetProperty("measuredLlvmChars").GetInt32())

            Assert.Equal(
                45,
                Helpers.run (
                    Path.Combine(
                        warm,
                        (if OperatingSystem.IsWindows() then
                             "cache-app.exe"
                         else
                             "cache-app")
                    )
                )
            )

            for file in Directory.EnumerateFiles(Path.Combine(root, profile)) do
                if not (file.EndsWith(".bki", StringComparison.Ordinal)) then
                    let reused = Path.Combine(warm, Path.GetFileName file)
                    Assert.Equal<byte>(File.ReadAllBytes file, File.ReadAllBytes reused)

        // Unchanged inputs hit again, also with the in-process memo turned off.
        expect "unchanged" 3L 0L true |> ignore

        let noMemo =
            measure
                (environment |> withSetting "BUK_LIBRARY_CACHE_ENTRIES" "0")
                manifest
                (Path.Combine(root, "no-memo"))

        Assert.Equal(3L, span "library-store-hit" noMemo)
        Assert.Equal(3L, span "library-cache-disabled" noMemo)

    [<Fact; Trait("Category", "Native"); Trait("Category", "FFI")>]
    member _.``grant scopes key entries and each consumer applies its own authority``() =
        let root = Helpers.testArtifactRoot "library-cache-authority"
        write root "trusted/buk.toml" "[package]\nname = \"cache-trusted\"\nkind = \"library\"\nroot = \"src\"\n"

        write
            root
            "trusted/src/trusted.buk"
            "module Cache.Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

        write root "plain/buk.toml" "[package]\nname = \"cache-plain\"\nkind = \"library\"\nroot = \"src\"\n"
        write root "plain/src/plain.buk" "module Cache.Plain; export func Plain(): i32 { return 42; }"

        let app name =
            write
                root
                $"{name}/buk.toml"
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nplain = {{ path = \"../plain\" }}\ntrusted = {{ path = \"../trusted\" }}\n"

            write
                root
                $"{name}/src/main.buk"
                "module Main; import Cache.Plain.{Plain}; import Cache.Trusted.{Boundary}; export func Main(): i32 { return Plain(); }"

            Path.Combine(root, name, "buk.toml")

        let granted = app "granted-app"
        let other = app "other-app"
        let ungranted = app "ungranted-app"
        let environment = environment root

        for manifest in [ granted; other ] do
            Service.grantResolvedAuthority manifest [ "cache-trusted" ]
            |> Helpers.get
            |> ignore

        let grantedSample = measure environment granted (Path.Combine(root, "granted-out"))
        Assert.Equal(2L, span "library-store-publish" grantedSample)

        // Another root whose grant authorizes the same scope shares both entries.
        let otherSample = measure environment other (Path.Combine(root, "other-out"))
        Assert.Equal(2L, span "library-store-hit" otherSample)

        // A root without the grant shares the grant-free library's entry (declared first, so it
        // is obtained before the trusted one), but the trusted library's key names no authority:
        // it misses, is compiled under no authority and fails this consumer's own check, exactly
        // as without the cache. No entry is added, replaced or lent.
        let before =
            entries environment |> Array.map (fun path -> path, File.ReadAllBytes path)

        let fresh = environment |> withSetting "BUK_CACHE_MAX_BYTES" "0"

        let expectedExit, _, expectedError =
            bukcIn fresh [ "build"; ungranted; "--out"; Path.Combine(root, "fresh") ]

        let actualExit, _, actualError =
            bukcIn environment [ "build"; ungranted; "--out"; Path.Combine(root, "ungranted-out") ]

        Assert.Equal(1, expectedExit)
        Assert.Equal(1, actualExit)
        Assert.Contains("PRJ032", expectedError)
        Assert.Contains("PRJ032", actualError)
        Assert.Contains("cache-trusted", actualError)

        let after =
            entries environment |> Array.map (fun path -> path, File.ReadAllBytes path)

        Assert.Equal(before.Length, after.Length)

        for (path, bytes), (path', bytes') in Array.zip before after do
            Assert.Equal(path, path')
            Assert.Equal<byte>(bytes, bytes')

        // Granting that root adds the scope to its key: it now shares the granted entries and
        // passes its own authority check.
        Service.grantResolvedAuthority ungranted [ "cache-trusted" ]
        |> Helpers.get
        |> ignore

        let nowGranted =
            measure environment ungranted (Path.Combine(root, "now-granted-out"))

        Assert.Equal(2L, span "library-store-hit" nowGranted)
        Assert.Equal(42, nowGranted.ExitCode)

    [<Fact; Trait("Category", "Native")>]
    member _.``concurrent writers of one key both succeed and leave one complete entry``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root

        let builds =
            [ 1..3 ]
            |> List.map (fun index ->
                Task.Run(fun () -> measure environment manifest (Path.Combine(root, $"concurrent-{index}"))))
            |> Array.ofList

        Task.WaitAll(builds |> Array.map (fun task -> task :> Task))

        for build in builds do
            Assert.Equal(42, build.Result.ExitCode)

        // Whether the processes overlapped is up to the scheduler; the store-level race test
        // forces overlap. Every build either published or hit each library.
        for build in builds do
            Assert.Equal(
                2L,
                span "library-store-publish" build.Result
                + span "library-store-hit" build.Result
            )

        Assert.Equal(2, (entries environment).Length)
        Assert.Empty(temporaries environment)

        let warm = measure environment manifest (Path.Combine(root, "after"))
        Assert.Equal(2L, span "library-store-hit" warm)
        Assert.Equal<byte>(builds[0].Result.Executable, warm.Executable)

    [<Fact; Trait("Category", "Native")>]
    member _.``an interrupted write leaves no visible entry and the next build publishes normally``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        measure environment manifest (Path.Combine(root, "cold")) |> ignore

        // A writer killed between writing and renaming leaves its private temporary file (here a
        // partial copy of a real entry) and no entry under the key.
        let entry = entries environment |> Array.head
        let bytes = File.ReadAllBytes entry
        let temporary = entry.Replace(".entry", "." + Guid.NewGuid().ToString("N") + ".tmp")
        File.WriteAllBytes(temporary, bytes[.. bytes.Length / 3])
        File.Delete entry

        let next = measure environment manifest (Path.Combine(root, "next"))
        Assert.Equal(1L, span "library-store-miss" next)
        Assert.Equal(1L, span "library-store-hit" next)

        Assert.Equal(
            0L,
            next.Counters
            |> Map.filter (fun name _ -> name.StartsWith "library-store-rejected")
            |> Map.count
            |> int64
        )

        Assert.True(File.Exists entry)

        // Entries are not byte-reproducible (each producer signs its interface with its own
        // ephemeral key); the republished entry is valid and complete.
        let reused = measure environment manifest (Path.Combine(root, "reused"))
        Assert.Equal(2L, span "library-store-hit" reused)

        // A stale orphan is removed by the next store-wide pass (an index rebuild or compaction,
        // PERF-PRODUCTS-001 T2.6; publications no longer enumerate the store); a young
        // one may belong to a live writer. Removing the index forces the rebuild.
        File.SetLastWriteTimeUtc(temporary, DateTime.UtcNow.AddHours -2.0)
        File.Delete entry
        File.Delete(Path.Combine(LibraryArtifactStore.entriesDirectory environment.Cache, "index"))
        measure environment manifest (Path.Combine(root, "cleanup")) |> ignore
        Assert.False(File.Exists temporary)
        Assert.Equal(2, (entries environment).Length)

    [<Fact; Trait("Category", "Native")>]
    member _.``an unusable key store disables the cache for the build and never falls back to unsigned entries``() =
        let root = create ()
        let manifest = manifest root

        // The key directory cannot be created: a file occupies its path.
        let blocked =
            environment root
            |> withSetting "BUK_CACHE_KEY_DIR" (Path.Combine(root, "blocked"))

        File.WriteAllText(Path.Combine(root, "blocked"), "not a directory")
        let sample = measure blocked manifest (Path.Combine(root, "blocked-out"))
        Assert.Equal(2L, counter "library-store-disabled:key-unwritable" sample)
        Assert.Equal(0L, span "library-store-lookup" sample)
        Assert.Empty(entries blocked)
        Assert.Equal(42, sample.ExitCode)

        let exitCode, _, error =
            bukcIn blocked [ "build"; manifest; "--out"; Path.Combine(root, "blocked-build") ]

        Assert.Equal(0, exitCode)
        Assert.Contains("warning: persistent library cache disabled (key-unwritable)", error)

        // A malformed key is reported and left untouched, never silently replaced.
        let malformed = environment root
        Directory.CreateDirectory malformed.Keys |> ignore

        // On Linux the key store is user-only (PERF-PRODUCTS-001 R51): a 0755 directory or a
        // 0644 key would be refused for its permissions before its content is read.
        let userOnly (path: string) mode =
            if not (OperatingSystem.IsWindows()) then
                File.SetUnixFileMode(path, mode)

        userOnly malformed.Keys (UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)
        let keyPath = Path.Combine(malformed.Keys, "library-cache.key")
        // Without the magic the file is malformed; with it, a blob this user cannot unprotect
        // (Windows) or of the wrong length (Linux) is reported as such.
        for content, reason in
            [ "garbage"B, "key-malformed"
              "BUKCKEY1garbage"B,
              (if OperatingSystem.IsWindows() then
                   "key-unreadable"
               else
                   "key-malformed") ] do
            File.WriteAllBytes(keyPath, content)
            userOnly keyPath (UnixFileMode.UserRead ||| UnixFileMode.UserWrite)

            let damaged =
                measure malformed manifest (Path.Combine(root, "malformed-out-" + reason))

            Assert.True((2L = counter ("library-store-disabled:" + reason) damaged), $"{damaged.Counters}")
            Assert.Empty(entries malformed)
            Assert.Equal<byte>(content, File.ReadAllBytes keyPath)

        // BUK_CACHE_MAX_BYTES=0 is the off switch: nothing is read or written and no warning.
        let off = environment root |> withSetting "BUK_CACHE_MAX_BYTES" "0"
        let offSample = measure off manifest (Path.Combine(root, "off-out"))
        Assert.Equal(2L, counter "library-store-disabled:disabled-by-setting" offSample)

        let offExit, _, offError =
            bukcIn off [ "build"; manifest; "--out"; Path.Combine(root, "off-build") ]

        Assert.Equal(0, offExit)
        Assert.DoesNotContain("warning", offError)

    [<Fact; Trait("Category", "Native")>]
    member _.``the size cap evicts whole least recently used entries``() =
        let root = create ()
        let manifest = manifest root
        let measureEnvironment = environment root
        measure measureEnvironment manifest (Path.Combine(root, "cold")) |> ignore

        let allEntries (environment: CacheFixture.Environment) =
            Directory.GetFiles(LibraryArtifactStore.entriesDirectory environment.Cache, "*.entry")

        let sizes =
            allEntries measureEnvironment |> Array.map (fun path -> FileInfo(path).Length)

        // Every role shares the cap. The compact root receipt and the completed-link
        // receipt (PERF-PRODUCTS-001 T2.5) fit together and are published last, so they
        // displace the older library entries.
        let capped =
            { environment root with
                Cache = Path.Combine(root, "capped") }
            |> withSetting "BUK_CACHE_DIR" (Path.Combine(root, "capped"))
            |> withSetting "BUK_CACHE_MAX_BYTES" (string (Array.max sizes + 1L))

        measure capped manifest (Path.Combine(root, "capped-out")) |> ignore

        // Windows may defer the deletion of a retired file another process still has open.
        let settled = Stopwatch.StartNew()

        let cap = Array.max sizes + 1L

        let storedBytes () =
            allEntries capped |> Array.sumBy (fun path -> FileInfo(path).Length)

        while storedBytes () > cap && settled.Elapsed < TimeSpan.FromSeconds 10.0 do
            Thread.Sleep 50

        let kept = allEntries capped |> Array.sort
        Assert.Empty(entries capped)

        let roleCount prefix =
            kept
            |> Array.filter (fun path -> Path.GetFileName(path).StartsWith(prefix, StringComparison.Ordinal))
            |> Array.length

        Assert.Equal(1, roleCount "executable-")
        // Only a closed link plan (Windows) publishes a completed-link receipt.
        Assert.Equal((if OperatingSystem.IsWindows() then 1 else 0), roleCount "link-")
        Assert.Equal(kept.Length, roleCount "executable-" + roleCount "link-" + roleCount "partition-")
        Assert.True(storedBytes () <= cap)

        // The root receipt survives, but displaced partitions make it incomplete. Both
        // libraries rebuild and the root must refuse that incomplete physical product.
        let roomy =
            { capped with
                Settings = capped.Settings |> List.filter (fst >> (<>) "BUK_CACHE_MAX_BYTES") }

        let again = measure roomy manifest (Path.Combine(root, "capped-again"))
        Assert.Equal(0L, span "library-store-hit" again)
        Assert.Equal(2L, span "library-store-miss" again)
        Assert.Equal(0L, span "executable-store-hit" again)
        Assert.Equal(1L, span "executable-store-rejected" again)
        Assert.Equal(1L, counter "executable-store-rejected:native-missing" again)
        Assert.Equal(1L, span "compile-consumer" again)
        Assert.Equal(42, again.ExitCode)

    // CLEANUP-BUDGET-PARTITION1: stored leaves re-enter the global cleanup bound. Two leaves each
    // within their own bound but together past 16,384 make the root store-rejected, and the
    // recompile that loads the same leaves through the partition cache refuses with LLVM003.
    [<Fact; Trait("Category", "Native")>]
    member _.``a root whose stored leaves exceed the cleanup bound is store-rejected and recompiles to LLVM003``() =
        let functions =
            [ for index in 0..69 -> $"func F{index:D3}(): i32 {{ return {if index = 69 then 42 else 0}; }}" ]
            |> String.concat " "

        let calls = [ for index in 0..69 -> $"F{index:D3}()" ] |> String.concat " + "

        let root =
            rootOnly $"module Main; {functions} export func Main(): i32 {{ return {calls}; }}"

        let environment = environment root
        let manifest = manifest root
        let cold = measure environment manifest (Path.Combine(root, "cold"))
        Assert.Equal(42, cold.ExitCode)
        let directory = LibraryArtifactStore.entriesDirectory environment.Cache

        let store =
            LibraryArtifactStore.open'
                directory
                (LibraryCacheKey.obtainIn environment.Keys
                 |> Result.mapError _.Message
                 |> Helpers.get)
                LibraryArtifactStore.defaultMaxBytes

        let rootKey =
            Directory.GetFiles(directory, "executable-*.entry")
            |> Array.exactlyOne
            |> Path.GetFileNameWithoutExtension
            |> _.Substring("executable-".Length)
            |> ContentHash.tryParse
            |> Option.get

        let references =
            match LibraryArtifactStore.lookup store LibraryArtifactStore.Executable rootKey with
            | LibraryArtifactStore.Hit entry -> entry.Objects
            | other -> failwithf "expected a complete root receipt: %A" other

        Assert.Equal(3, references.Length)
        let half = EmissionPlan.CleanupWorkLimit / 2 + 1

        for reference, owner in List.zip (List.take 2 references) [ "inflated-a"; "inflated-b" ] do
            match LibraryArtifactStore.lookup store LibraryArtifactStore.Partition reference.CodegenIdentity with
            | LibraryArtifactStore.Hit({ Receipt = LibraryArtifactStore.NativePartition receipt } as leaf) ->
                let inflated =
                    { leaf with
                        Receipt =
                            LibraryArtifactStore.NativePartition
                                { receipt with
                                    CleanupWork =
                                        [ { Owner = owner
                                            Operations = List.replicate half { TypeKey = "type:inflated" } } ] } }

                File.Delete(
                    Path.Combine(directory, "partition-" + ContentHash.value reference.CodegenIdentity + ".entry")
                )

                LibraryArtifactStore.publish store reference.CodegenIdentity inflated
                |> Helpers.get
            | other -> failwithf "expected a stored leaf: %A" other

        let output = Path.Combine(root, "inflated")

        let exitCode, _, error = bukcIn environment [ "build"; manifest; "--out"; output ]

        Assert.NotEqual(0, exitCode)
        // A failed build reports no telemetry: had the root been admitted from the store (no
        // re-check of its leaves) or the recompile loaded the leaves without their receipts,
        // this build would have succeeded.
        Assert.Contains(EmissionPlan.CleanupWorkFailure, error)

        for executable in [ "cache-app.exe"; "cache-app" ] do
            Assert.False(File.Exists(Path.Combine(output, executable)))

    [<Fact; Trait("Category", "Native"); Trait("Category", "Dogfood")>]
    member _.``bsum reuses its Std graph in a fresh process and behaves like a cold build``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "library-cache-bsum"

        let copy (source: string) (target: string) =
            for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
                let relative = Path.GetRelativePath(source, file)

                let generated =
                    relative.Split([| '\\'; '/' |])
                    |> Array.exists (fun part -> part = ".buk" || part = "bin" || part = "obj")

                if not generated && Path.GetFileName file <> "buk.lock" then
                    let destination = Path.Combine(target, relative)
                    Directory.CreateDirectory(Path.GetDirectoryName destination) |> ignore
                    File.Copy(file, destination)

        copy (Path.Combine(repository, "lib")) (Path.Combine(root, "lib"))
        copy (Path.Combine(repository, "dogfood", "bsum")) (Path.Combine(root, "dogfood", "bsum"))
        let manifest = Path.Combine(root, "dogfood", "bsum", "buk.toml")

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let environment = environment root
        let input = Path.Combine(root, "sales.csv")
        File.WriteAllText(input, "region,item,units\nnorth,\"widget, large\",4\n\nsouth,gadget,7\n")

        let build name =
            let output = Path.Combine(root, name)
            let exitCode, _, error = bukcIn environment [ "build"; manifest; "--out"; output ]
            Assert.True((exitCode = 0), error)
            let executable = Directory.GetFiles(output, "*bsum*.exe") |> Array.tryHead

            let executable =
                executable
                |> Option.defaultWith (fun () ->
                    Directory.GetFiles(output)
                    |> Array.find (fun path -> Path.GetFileName(path).Contains "Bsum"))

            let start =
                ProcessStartInfo(
                    executable,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            start.ArgumentList.Add input
            use child = Process.Start start
            child.StandardInput.Close()
            let output' = child.StandardOutput.ReadToEnd()
            child.WaitForExit()
            File.ReadAllBytes executable, child.ExitCode, output'

        let coldExecutable, coldExit, coldOutput = build "cold"
        let published = (entries environment).Length
        Assert.True(published >= 3, $"{published} entries")

        // The warm measurement hits every dependency and compiles no library.
        let warmMeasure = Path.Combine(root, "warm-measured-sample", "sample.json")

        let measured, _, measureError =
            bukcIn environment [ "measure"; "native"; manifest; "--out"; warmMeasure ]

        Assert.True((measured = 0), measureError)
        use document = JsonDocument.Parse(File.ReadAllText warmMeasure)

        let calls name =
            document.RootElement.GetProperty("phases").EnumerateArray()
            |> Seq.tryFind (fun phase -> phase.GetProperty("name").GetString() = name)
            |> Option.map (fun phase -> phase.GetProperty("callCount").GetInt64())
            |> Option.defaultValue 0L

        Assert.Equal(int64 published, calls "library-store-hit")
        Assert.Equal(0L, calls "library-store-miss")
        Assert.Equal(0L, calls "leaf-bind")
        let warmExecutable, warmExit, warmOutput = build "warm"
        Assert.Equal<byte>(coldExecutable, warmExecutable)
        Assert.Equal(coldExit, warmExit)
        Assert.Equal(coldOutput, warmOutput)
        Assert.Equal(0, warmExit)
        Assert.Contains("sales.csv", warmOutput)
        Assert.Equal(published, (entries environment).Length)

    [<Fact; Trait("Category", "Native")>]
    member _.``cached interfaces never authenticate outside the process that resealed them``() =
        let root = create ()
        let environment = environment root
        measure environment (manifest root) (Path.Combine(root, "cold")) |> ignore
        let warm = Path.Combine(root, "warm")
        let sample = measure environment (manifest root) warm
        Assert.Equal(2L, span "library-store-hit" sample)

        // The staged interface a hit produced is signed by that bukc process's ephemeral key:
        // this process's trust, and so any producer pin, refuses it.
        let bundle = Path.Combine(warm, "cache-base.bki")
        let package = StableKey.create "cache-base" |> Helpers.get

        match
            Projection.openBundle bundle
            |> Result.bind (
                Projection.authenticate (CompilationHost.projectionTrust ()) package CompilationHost.projectionCohort
            )
        with
        | Error(AuthenticationFailed message) -> Assert.Contains("BKI404", message)
        | other -> failwithf "a resealed cache interface authenticated outside its process: %A" other

        // A cache entry is not a bundle under any trust.
        match Projection.openBundle (entries environment |> Array.head) with
        | Error(Malformed message) -> Assert.Contains("BKI128", message)
        | other -> failwithf "a cache entry opened as a bundle: %A" other

    [<Fact>]
    member _.``the Linux key policy refuses shared, foreign and non-plain key paths``() =
        let entry mode owner directory =
            { LibraryCacheKey.Mode = mode
              LibraryCacheKey.Owner = owner
              LibraryCacheKey.IsDirectory = directory
              LibraryCacheKey.IsRegularFile = not directory }

        let decide directory path entry' =
            match LibraryCacheKey.unixPolicy directory path 1000u entry' with
            | Ok() -> "ok"
            | Error problem -> problem.Reason

        Assert.Equal("ok", decide true "/home/u/.config/buk" (entry 0o700 1000u true))
        Assert.Equal("ok", decide false "/home/u/.config/buk/library-cache.key" (entry 0o600 1000u false))
        Assert.Equal("ok", decide false "/k" (entry 0o400 1000u false))

        for mode in [ 0o640; 0o604; 0o660; 0o666; 0o610; 0o601 ] do
            Assert.Equal("key-store-permissions", decide false "/k" (entry mode 1000u false))

        for mode in [ 0o750; 0o705; 0o770; 0o777 ] do
            Assert.Equal("key-store-permissions", decide true "/d" (entry mode 1000u true))

        Assert.Equal("key-store-owner", decide false "/k" (entry 0o600 0u false))
        Assert.Equal("key-store-owner", decide true "/d" (entry 0o700 1001u true))
        Assert.Equal("key-store-kind", decide false "/k" (entry 0o600 1000u true))
        Assert.Equal("key-store-kind", decide true "/d" (entry 0o700 1000u false))

        // A symlink is neither a plain file nor a directory.
        let link =
            { LibraryCacheKey.Mode = 0o777
              LibraryCacheKey.Owner = 1000u
              LibraryCacheKey.IsDirectory = false
              LibraryCacheKey.IsRegularFile = false }

        Assert.Equal("key-store-kind", decide false "/k" link)

        match LibraryCacheKey.unixPolicy false "/k" 1000u (entry 0o644 1000u false) with
        | Error problem -> Assert.Contains("chmod 600 '/k'", problem.Message)
        | Ok() -> failwith "a world-readable key was accepted"

    // A remembered store follows the key file's identity, including (Linux) the user-only policy a
    // fresh process checks: an exposed key file selects no remembered store (R51).
    [<Fact>]
    member _.``the key file identity follows its content and its permission policy``() =
        let directory = Path.Combine(Helpers.testArtifactRoot "key-identity", "keys")

        Assert.True(
            LibraryCacheKey.fileIdentity directory
            |> fun value -> value = "absent" || value.StartsWith "policy:"
        )

        let key =
            LibraryCacheKey.obtainIn directory |> Result.mapError _.Message |> Helpers.get

        Assert.Equal(key.FileDigest, LibraryCacheKey.fileIdentity directory)

        if OperatingSystem.IsLinux() then
            let file = Path.Combine(directory, "library-cache.key")

            File.SetUnixFileMode(file, UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.GroupRead)

            Assert.Equal("policy:key-store-permissions", LibraryCacheKey.fileIdentity directory)

        Assert.True(LibraryCacheKey.rotateIn directory)
        Assert.Equal("absent", LibraryCacheKey.fileIdentity directory)

    [<Fact>]
    member _.``the key store creates one key, reuses it and rotates it``() =
        let root = Helpers.testArtifactRoot "library-cache-key"
        let directory = Path.Combine(root, "keys")

        let first =
            LibraryCacheKey.obtainIn directory |> Result.mapError _.Message |> Helpers.get

        let second =
            LibraryCacheKey.obtainIn directory |> Result.mapError _.Message |> Helpers.get

        Assert.Equal<byte>(LibraryCacheKey.keyId first, LibraryCacheKey.keyId second)

        // Concurrent first builds agree on one key.
        let racing = Path.Combine(root, "racing")

        let ids =
            Array.init 8 (fun _ ->
                Task.Run(fun () ->
                    LibraryCacheKey.obtainIn racing
                    |> Result.mapError _.Message
                    |> Helpers.get
                    |> LibraryCacheKey.keyId))
            |> Array.map _.Result

        Assert.Single(ids |> Array.distinctBy Convert.ToHexString) |> ignore

        Assert.True(LibraryCacheKey.rotateIn directory)
        Assert.False(LibraryCacheKey.rotateIn directory)

        let rotated =
            LibraryCacheKey.obtainIn directory |> Result.mapError _.Message |> Helpers.get

        Assert.NotEqual<byte>(LibraryCacheKey.keyId first, LibraryCacheKey.keyId rotated)

        if OperatingSystem.IsWindows() then
            // The stored key is DPAPI-protected, never the raw secret.
            let stored = File.ReadAllBytes(Path.Combine(directory, "library-cache.key"))
            Assert.True(stored.Length > 8 + 32)

    [<Fact>]
    member _.``store settings fail closed``() =
        Assert.Equal(LibraryArtifactStore.defaultMaxBytes, LibraryArtifactStore.configuredMaxBytes null)
        Assert.Equal(LibraryArtifactStore.defaultMaxBytes, LibraryArtifactStore.configuredMaxBytes " ")
        Assert.Equal(4096L, LibraryArtifactStore.configuredMaxBytes "4096")
        Assert.Equal(0L, LibraryArtifactStore.configuredMaxBytes "0")

        for invalid in [ "-1"; "4k"; "1e9"; "0x10"; "99999999999999999999" ] do
            Assert.Equal(0L, LibraryArtifactStore.configuredMaxBytes invalid)

    [<Fact; Trait("Category", "Native")>]
    member _.``resealing keeps every section and changes only the signing authority``() =
        let root = create ()
        let output = Path.Combine(root, "out")
        Service.build (manifest root) output |> Helpers.get |> ignore
        let bundle = Path.Combine(output, "cache-base.bki")
        let package = StableKey.create "cache-base" |> Helpers.get
        let image = Projection.readImage bundle |> Helpers.get
        let signer, trust = ProjectionAuthority.createEphemeral ()
        let resealed = Projection.reseal signer image |> Helpers.get

        let admitted trust image =
            Projection.admissionInputs trust package CompilationHost.projectionCohort image
            |> Projection.admit
            |> Result.map Projection.consume

        let original = admitted (CompilationHost.projectionTrust ()) image |> Helpers.get
        let resigned = admitted trust resealed |> Helpers.get
        Assert.Equal(Projection.publicContract original, Projection.publicContract resigned)

        Assert.Equal(
            (Projection.interfaceVector original).Implementation,
            (Projection.interfaceVector resigned).Implementation
        )

        match admitted (CompilationHost.projectionTrust ()) resealed with
        | Error(AuthenticationFailed message) -> Assert.Contains("BKI404", message)
        | other -> failwithf "a resealed bundle kept its old authority: %A" other

        // A damaged section is never resealed.
        let bytes = Projection.imageBytes image
        bytes[bytes.Length - 1] <- bytes[bytes.Length - 1] ^^^ 1uy

        match Projection.imageOfBytes bytes |> Result.bind (Projection.reseal signer) with
        | Error(HashMismatch _) -> ()
        | other -> failwithf "a damaged bundle was resealed: %A" other

    [<Fact; Trait("Category", "Native")>]
    member _.``the producer retains exactly the image it verified, whatever the file holds later``() =
        let root = create ()
        let output = Path.Combine(root, "out")
        Service.build (manifest root) output |> Helpers.get |> ignore
        let bundle = Path.Combine(output, "cache-base.bki")
        let other = Path.Combine(output, "cache-mid.bki")
        let package = StableKey.create "cache-base" |> Helpers.get
        let verified = File.ReadAllBytes bundle
        let image = Projection.readImage bundle |> Helpers.get

        // A → B during verification: the file now holds another valid bundle.
        File.Copy(other, bundle, true)

        let work = Helpers.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

        let retained =
            work.Queries.Evaluate(
                QueryKey.create "producer-race",
                work.Cancellation,
                (fun () ->
                    PackageCompilation.verifiedImageBytes
                        work
                        (CompilationHost.projectionTrust ())
                        package
                        CompilationHost.projectionCohort
                        image),
                fun (bytes: byte array) -> ContentHash.ofBytes bytes
            )
            |> CompilerFailure.ofQueryResult
            |> Helpers.get

        Assert.Equal<byte>(verified, retained)

    // Memo-level cases drive LibraryCompilationMemo directly with the store of `storeRequest
    // root`, so the authority bracket's failure path is deterministic. The result is a fresh memo
    // (a fresh process's view) and the store's entries directory.
    member private _.MemoWithStore(root: string) =
        LibraryCompilationMemo.create 8, LibraryArtifactStore.entriesDirectory (Path.Combine(root, "memo-cache"))

    // A long-lived process (the compile host) must not keep trusting a key another process
    // rotated: the store configuration includes the key file's identity (ruling R46).
    [<Fact; Trait("Category", "Native")>]
    member this.``a key rotated by another process is used by the next request of a running process``() =
        let root = create ()
        let memo, _ = this.MemoWithStore root
        let keys = Path.Combine(root, "memo-keys")
        let file = Path.Combine(keys, "library-cache.key")

        let keyIn () =
            LibraryCacheKey.obtainIn keys
            |> Result.mapError _.Message
            |> Helpers.get
            |> LibraryCacheKey.keyId

        buildWith memo (storeRequest root) QueryLimits.defaults root "first"
        |> Helpers.get
        |> ignore

        Assert.True(File.Exists file, "the first request created no key")
        let first = keyIn ()
        Assert.True(LibraryCacheKey.rotateIn keys)
        // A changed root misses the memo, so the second request publishes through its store.
        write
            root
            "app/src/main.buk"
            "module Main; import Cache.Mid.{Mid}; export func Main(): i32 { return Mid() + 1; }"

        buildWith memo (storeRequest root) QueryLimits.defaults root "second"
        |> Helpers.get
        |> ignore

        // The second request configured its store afresh, which created the new key.
        Assert.True(File.Exists file, "the running process kept the rotated key")
        Assert.NotEqual<byte>(first, keyIn ())

    [<Theory; Trait("Category", "Native"); Trait("Category", "Projection")>]
    [<InlineData("generic", "BKI229"); InlineData("target", "BKI305")>]
    member this.``root receipts cannot hide changed transitive capsule or target contents``
        (kind: string, expected: string)
        =
        let root = create ()

        write root "base/src/base.buk" "module Cache.Base; export func Base[T](marker: T): i32 { marker; return 40; }"

        write
            root
            "mid/src/mid.buk"
            "module Cache.Mid; import Cache.Base.{Base}; export func Mid[T](marker: T): i32 { return Base[T](marker) + 2; }"

        write
            root
            "app/src/main.buk"
            "module Main; import Cache.Mid.{Mid}; export func Main(): i32 { return Mid(true); }"

        let memo, directory = this.MemoWithStore root

        let cold, _ =
            buildWith memo (storeRequest root) QueryLimits.defaults root "cold"
            |> Helpers.get

        Assert.Equal(42, Helpers.run cold.ExecutablePath)
        let baseBytes = File.ReadAllBytes(Path.Combine(root, "cold/cache-base.bki"))

        let key =
            LibraryCacheKey.obtainIn (Path.Combine(root, "memo-keys"))
            |> Result.mapError _.Message
            |> Helpers.get

        let store =
            LibraryArtifactStore.open' directory key LibraryArtifactStore.defaultMaxBytes

        let path, libraryKey, entry =
            Directory.GetFiles(directory, "*.entry")
            |> Array.choose (fun path ->
                ContentHash.tryParse (Path.GetFileNameWithoutExtension path)
                |> Option.bind (fun libraryKey ->
                    match LibraryArtifactStore.decode store libraryKey (File.ReadAllBytes path) with
                    | LibraryArtifactStore.Hit entry when bundle entry = baseBytes -> Some(path, libraryKey, entry)
                    | _ -> None))
            |> Array.exactlyOne

        let forgedPath = Path.Combine(root, "forged.bki")
        File.WriteAllBytes(forgedPath, baseBytes)
        let package = StableKey.create "cache-base" |> Helpers.get

        let admit () =
            Projection.readImage forgedPath
            |> Result.bind (fun image ->
                Projection.admissionInputs
                    (CompilationHost.projectionTrust ())
                    package
                    CompilationHost.projectionCohort
                    image
                |> Projection.admit)
            |> Helpers.get
            |> Projection.consume

        let original = admit ()

        let section, rewrite =
            if kind = "generic" then
                let hash =
                    Projection.declarations original
                    |> List.choose _.GenericCapsule
                    |> List.exactlyOne

                let rewrite bytes =
                    let capsule = ProjectionCodec.decodeGeneric hash bytes |> Helpers.get
                    let mutable changes = 0

                    let rec change (node: GenericHirNode) =
                        let kind =
                            if node.Kind = "i32" && node.Numbers = [ 40L ] then
                                changes <- changes + 1
                                "xxx"
                            else
                                node.Kind

                        { node with
                            Kind = kind
                            Children = node.Children |> List.map change }

                    let rewritten =
                        { capsule with
                            Definitions =
                                capsule.Definitions
                                |> List.map (fun definition ->
                                    { definition with
                                        Body = definition.Body |> List.map change }) }

                    Assert.Equal(1, changes)
                    ProjectionCodec.encodeGeneric rewritten

                $"generics/{ContentHash.value hash}", rewrite
            else
                let hash = Projection.targetHashes original |> List.exactlyOne

                $"targets/{Helpers.target.Triple}/{ContentHash.value hash}",
                (fun bytes -> ProjectionFixture.replaceAscii "64" "32" bytes)

        let oldHash, newHash = ProjectionFixture.rewriteSection forgedPath section rewrite

        let declarationHashes =
            if kind = "generic" then
                // A capsule is content addressed. Keep its directory name and public
                // pointer consistent so public admission succeeds and preparation
                // independently refuses the hostile body. PublicContract excludes
                // these physical references, so it remains unchanged.
                let oldName = section
                let newName = $"generics/{newHash}"

                let renamed =
                    File.ReadAllBytes forgedPath |> ProjectionFixture.replaceAscii oldName newName

                File.WriteAllBytes(forgedPath, renamed)
                let old = ContentHash.tryParse oldHash |> Option.get
                let replacement = ContentHash.tryParse newHash |> Option.get

                let before, after =
                    ProjectionFixture.rewriteSection forgedPath "declarations" (fun bytes ->
                        ProjectionCodec.decodeDeclarations bytes
                        |> Helpers.get
                        |> List.map (fun declaration ->
                            if declaration.GenericCapsule = Some old then
                                { declaration with
                                    GenericCapsule = Some replacement }
                            else
                                declaration)
                        |> ProjectionCodec.encodeDeclarations)

                Some(before, after)
            else
                None

        ProjectionFixture.rewriteSection forgedPath "manifest" (fun bytes ->
            let manifest = ProjectionCodec.decodeManifest bytes |> Helpers.get
            let replacement = ContentHash.tryParse newHash |> Option.get

            let sections =
                manifest.Sections
                |> List.map (fun (name, hash) ->
                    if name = section then
                        (if kind = "generic" then $"generics/{newHash}" else name), replacement
                    elif name = "declarations" && declarationHashes.IsSome then
                        name, ContentHash.tryParse (snd declarationHashes.Value) |> Option.get
                    else
                        name, hash)

            ProjectionCodec.encodeManifest
                (CompilationHost.projectionSigner ())
                manifest.Package
                manifest.Cohort
                manifest.PublicContract
                sections)
        |> ignore

        let changed = admit ()
        Assert.Equal(Projection.publicContract original, Projection.publicContract changed)

        Assert.NotEqual(
            (Projection.interfaceVector original).Implementation,
            (Projection.interfaceVector changed).Implementation
        )

        // The local owner may authenticate a rewritten entry under the SAME library key.
        // Its public contract is unchanged; only full contents can invalidate the root.
        let forged =
            { entry with
                Receipt = LibraryArtifactStore.LibraryInterface(File.ReadAllBytes forgedPath) }

        File.WriteAllBytes(path, LibraryArtifactStore.encode store libraryKey forged |> Option.get)

        let failure output =
            let fresh, _ = this.MemoWithStore root

            match buildWith fresh (storeRequest root) QueryLimits.defaults root output with
            | Error(InfrastructureFailure problem, _) ->
                Assert.Contains(expected, problem)
                problem
            | Error(other, _) -> failwithf "changed %s contents failed through another owner: %A" kind other
            | Ok _ -> failwithf "root receipt hid changed %s contents" kind

        let cachedFailure = failure "cached-negative"

        for receipt in Directory.GetFiles(directory, "executable-*.entry") do
            File.Delete receipt

        Assert.Equal(cachedFailure, failure "ordinary-negative")

    [<Theory; Trait("Category", "Native"); Trait("Category", "Projection")>]
    [<InlineData("profile");
      InlineData("toolchain");
      InlineData("depth");
      InlineData("evaluations");
      InlineData("retained")>]
    member this.``root import preparation retains priority over speculative policy and query capacity``
        (boundary: string)
        =
        let root = create ()

        write
            root
            "app/buk.toml"
            "[package]\nname = \"cache-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nbase = { path = \"../base\" }\n"

        write
            root
            "app/src/main.buk"
            "module Main; import Cache.Base.{Base}; export func Main(): i32 { return Base() + 2; }"

        let session, linker =
            PackageCompilation.createSessionWithPolicyMeasured
                (BuildRequest.ofProcess ())
                QueryLimits.defaults
                (manifest root)
                true
            |> Helpers.get

        let target =
            Buk.Project.Target.admittedTargets
            |> List.find (fun target -> target.Triple <> session.Snapshot.Target.Triple)

        let snapshot =
            { session.Snapshot with
                Target = target
                Profile =
                    if boundary = "profile" then
                        "unsupported-profile"
                    else
                        session.Snapshot.Profile
                ToolchainIdentity =
                    if boundary = "toolchain" then
                        "unsupported-toolchain"
                    else
                        session.Snapshot.ToolchainIdentity }

        let limits =
            match boundary with
            | "depth" ->
                { QueryLimits.defaults with
                    MaxDepth = 1 }
            | "evaluations" ->
                { QueryLimits.defaults with
                    MaxEvaluations = 2 }
            | "retained" ->
                { QueryLimits.defaults with
                    MaxRetainedQueries = 2 }
            | _ -> QueryLimits.defaults

        let build memo request name =
            let session =
                PackageCompilation.sessionFromSnapshot memo request (QueryExecutor(limits, measure = true)) snapshot
                |> Helpers.get

            NativeBuild.buildWithSessionMeasured
                memo
                { Inspect = false }
                (Ok(session, linker))
                false
                (Path.Combine(root, name))
                WorkMeasure.Measured
            |> function
                | Error(InfrastructureFailure problem, _) ->
                    Assert.Contains("BKI501", problem)
                    problem
                | other -> failwithf "root preparation lost diagnostic priority at %s: %A" boundary other

        let expected =
            build (LibraryCompilationMemo.create 0) (BuildRequest.ofProcess ()) "disabled"

        let fresh, directory = this.MemoWithStore root
        Assert.Equal(expected, build fresh (storeRequest root) "enabled")
        Assert.Empty(Directory.GetFiles(directory, "executable-*.entry"))

    [<Fact; Trait("Category", "Native")>]
    member this.``cancelled root builds keep cancellation distinct with disabled and warmed stores``() =
        let root = rootOnly "module Main; export func Main(): i32 { return 42; }"
        let warm, directory = this.MemoWithStore root

        buildWith warm (storeRequest root) QueryLimits.defaults root "seed"
        |> Helpers.get
        |> ignore

        let entriesBefore =
            Directory.GetFiles(directory, "*.entry") |> Array.map File.ReadAllBytes

        for memo, request in
            [ LibraryCompilationMemo.create 0, BuildRequest.ofProcess ()
              warm, storeRequest root ] do
            use cancellation = new CancellationTokenSource()

            let session =
                PackageCompilation.createSessionWithPolicyMeasured
                    (BuildRequest.withCancellation cancellation.Token request)
                    QueryLimits.defaults
                    (manifest root)
                    true
                |> Helpers.get

            let count = LibraryCompilationMemo.count memo
            cancellation.Cancel()

            match
                NativeBuild.buildWithSessionMeasured
                    memo
                    { Inspect = false }
                    (Ok session)
                    true
                    (Path.Combine(root, "cancelled"))
                    WorkMeasure.Measured
            with
            | Error(CompilationCancelled, _) -> ()
            | other -> failwithf "cancelled native root changed failure category: %A" other

            Assert.Equal(count, LibraryCompilationMemo.count memo)
            Assert.False(Directory.Exists(Path.Combine(root, "cancelled")))

        Assert.Equal<byte array>(entriesBefore, Directory.GetFiles(directory, "*.entry") |> Array.map File.ReadAllBytes)

    [<Fact; Trait("Category", "Native")>]
    member this.``root receipt replay preserves actual work and exact inference capacity boundaries``() =
        let root =
            rootOnly
                "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Keep(42); }"

        let memo, directory = this.MemoWithStore root

        let cold, coldQueries =
            buildWith memo (storeRequest root) QueryLimits.defaults root "cold"
            |> Helpers.get

        let fresh, _ = this.MemoWithStore root

        let warm, warmQueries =
            buildWith fresh (storeRequest root) QueryLimits.defaults root "warm"
            |> Helpers.get

        Assert.Equal(1L, calls "executable-store-hit" warmQueries)
        Assert.Equal(0L, calls "compile-consumer" warmQueries)
        Assert.Equal(NativeSupport.objectIdentity cold.ObjectPaths, NativeSupport.objectIdentity warm.ObjectPaths)
        Assert.Equal<byte>(File.ReadAllBytes cold.ExecutablePath, File.ReadAllBytes warm.ExecutablePath)
        let expected = coldQueries.Statistics().RequestWork
        Assert.Equal<Map<string, int64>>(expected, warmQueries.Statistics().RequestWork)
        let inference = int expected["inference-work"]
        Assert.True(inference > 0)

        let limits =
            { QueryLimits.defaults with
                MaxInferenceWork = inference }

        let exact, _ = this.MemoWithStore root

        buildWith exact (storeRequest root) limits root "exact" |> Helpers.get |> ignore

        let entryCount = Directory.GetFiles(directory, "*.entry").Length
        let insufficient, _ = this.MemoWithStore root

        match
            buildWith
                insufficient
                (storeRequest root)
                { limits with
                    MaxInferenceWork = inference - 1 }
                root
                "capacity"
        with
        | Error(CompilationCapacity capacity, _) ->
            Assert.Equal("inference-work", capacity.Limit)
            Assert.Equal(inference - 1, capacity.Maximum)
            Assert.Equal(int64 inference, capacity.Observed)
        | other -> failwithf "root inference boundary did not fail at maximum + 1: %A" other

        Assert.Equal(0, LibraryCompilationMemo.count insufficient)
        Assert.Equal(entryCount, Directory.GetFiles(directory, "*.entry").Length)

    [<Fact; Trait("Category", "Native"); Trait("Category", "FFI")>]
    member this.``captured root authority survives ABA without publishing under an ungranted key``() =
        let root =
            rootOnly
                "module Main; trusted func Boundary(value: i32): i32 { return value; } func Drive(): i32 { return await Boundary(42); } export func Main(): i32 { return 42; }"

        let grant =
            Service.grantResolvedAuthority (manifest root) [ "cache-app" ] |> Helpers.get

        let session, _ =
            PackageCompilation.createSessionWithPolicyMeasured
                (BuildRequest.ofProcess ())
                QueryLimits.defaults
                (manifest root)
                true
            |> Helpers.get

        let snapshot = session.Snapshot

        let work = Helpers.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

        let captured =
            FfiBindgen.captureAuthorities work.Request work.Queries.Limits snapshot
            |> Helpers.get

        let key authorities =
            LibraryCompilationMemo.key snapshot work snapshot authorities []

        let grantedKey = key captured
        File.WriteAllText(grant, File.ReadAllText grant, UTF8Encoding(true))
        let bytes = File.ReadAllBytes grant
        File.Delete grant
        // A live key authentication here used to record "none" while the binder
        // retained granted authority. The exact image now owns both observations.
        Assert.Equal(grantedKey, key captured)

        let absent =
            FfiBindgen.captureAuthorities work.Request work.Queries.Limits snapshot
            |> Helpers.get

        Assert.NotEqual(grantedKey, key absent)
        let _, trusted, _ = FfiBindgen.authoritiesFor captured snapshot
        let _, untrusted, _ = FfiBindgen.authoritiesFor absent snapshot
        Assert.True(trusted.IsSome)
        Assert.True(untrusted.IsNone)
        File.WriteAllBytes(grant, bytes)

        let withBom =
            FfiBindgen.captureAuthorities work.Request work.Queries.Limits snapshot
            |> Helpers.get

        let _, trustedWithBom, _ = FfiBindgen.authoritiesFor withBom snapshot
        Assert.True(trustedWithBom.IsSome)
        let memo, directory = this.MemoWithStore root

        buildWith memo (storeRequest root) QueryLimits.defaults root "granted"
        |> Helpers.get
        |> ignore

        let fresh, _ = this.MemoWithStore root

        let _, queries =
            buildWith fresh (storeRequest root) QueryLimits.defaults root "warm"
            |> Helpers.get

        Assert.Equal(1L, calls "executable-store-hit" queries)
        let count = Directory.GetFiles(directory, "*.entry").Length

        let missing output =
            let fresh, _ = this.MemoWithStore root
            let result = buildWith fresh (storeRequest root) QueryLimits.defaults root output

            let uncached =
                buildWith
                    (LibraryCompilationMemo.create 0)
                    (BuildRequest.ofProcess ())
                    QueryLimits.defaults
                    root
                    (output + "-uncached")

            match result, uncached with
            | Error(Helpers.Diagnosed [ actual ], _), Error(Helpers.Diagnosed [ expected ], _) ->
                Assert.Equal("PRJ032", actual.Id)
                Assert.Equal(expected, actual)
            | other -> failwithf "an ungranted root reused a granted product or changed diagnostics: %A" other

            Assert.Equal(0, LibraryCompilationMemo.count fresh)
            Assert.Equal(count, Directory.GetFiles(directory, "*.entry").Length)

        File.Delete grant
        missing "removed"
        // A signed grant for a previous source identity is equally insufficient.
        File.WriteAllBytes(grant, bytes)
        File.AppendAllText(Path.Combine(root, "app/src/main.buk"), "\n")
        missing "stale"

    [<Fact; Trait("Category", "Native"); Trait("Category", "FFI")>]
    member this.``generated authority receipts without grants replay and fail closed after removal or tampering``() =
        let root = create ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get
        let header = Path.Combine(root, "base/vendor/basic.h")
        write root "base/vendor/basic.h" "int unused_identity(int value);"
        let generated = Path.Combine(root, "base/src/a-raw.buk")

        FfiBindgen.generateConfigured
            { Target = target.Triple
              ClangPath = "clang"
              IncludeRoots = []
              Defines = []
              ClangOptions = [] }
            header
            "Cache.Raw"
            "system"
            generated
        |> Helpers.get
        |> ignore

        let sdkName = if OperatingSystem.IsWindows() then "Kernel32.lib" else "c"

        write
            root
            "base/buk.toml"
            $"""[package]
name = "cache-base"
kind = "library"
root = "src"
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Cache.Raw"]
[native.system]
headers = ["vendor/basic.h"]
[native.system.targets."{target.Triple}"]
order = [{{ input = "system" }}]
[native.system.targets."{target.Triple}".inputs.system]
kind = "system-library"
name = "{sdkName}"
"""

        let receipt = generated + ".receipt.json"
        File.WriteAllText(receipt, File.ReadAllText receipt, UTF8Encoding(true))
        let memo, directory = this.MemoWithStore root

        buildWith memo (storeRequest root) QueryLimits.defaults root "receipt-cold"
        |> Helpers.get
        |> ignore

        let fresh, _ = this.MemoWithStore root

        let warm, queries =
            buildWith fresh (storeRequest root) QueryLimits.defaults root "receipt-warm"
            |> Helpers.get

        Assert.Equal(2L, calls "library-store-hit" queries)
        Assert.Equal(1L, calls "executable-store-hit" queries)
        Assert.Equal(42, Helpers.run warm.ExecutablePath)
        let count = Directory.GetFiles(directory, "*.entry").Length

        let reject output =
            let fresh, _ = this.MemoWithStore root
            let actual = buildWith fresh (storeRequest root) QueryLimits.defaults root output

            let expected =
                buildWith
                    (LibraryCompilationMemo.create 0)
                    (BuildRequest.ofProcess ())
                    QueryLimits.defaults
                    root
                    (output + "-uncached")

            match actual, expected with
            | Error(PackageDiagnostics(sources, diagnostics), _),
              Error(PackageDiagnostics(uncachedSources, uncached), _) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "PRJ032")
                Assert.Equal<Diagnostic list>(uncached, diagnostics)
                Assert.Equal<string list>(uncachedSources |> List.map _.SourceFile, sources |> List.map _.SourceFile)
            | other -> failwithf "a missing generated authority receipt changed admission: %A" other

            Assert.Equal(0, LibraryCompilationMemo.count fresh)
            Assert.Equal(count, Directory.GetFiles(directory, "*.entry").Length)

        File.Delete receipt
        reject "receipt-removed"
        File.WriteAllText(receipt, "{}")
        reject "receipt-forged"

    [<Fact; Trait("Category", "Native")>]
    member this.``a retained executable demands one captured inspection after its files change``() =
        let root = create ()

        let build memo inspect output =
            NativeBuild.buildWithSessionMeasured
                memo
                { Inspect = inspect }
                (PackageCompilation.createSessionWithPolicyMeasured
                    (storeRequest root)
                    QueryLimits.defaults
                    (manifest root)
                    true)
                true
                output
                WorkMeasure.Measured
            |> Helpers.get

        let coldMemo, _ = this.MemoWithStore root
        let cold, coldQueries = build coldMemo true (Path.Combine(root, "cold"))
        Assert.True(calls "sf-import-prepare" coldQueries > 0L)
        // Each partition renders both texts, then both linked inspection modules render once.
        Assert.Equal(
            int64 (2 * cold.ObjectPaths.Length + 2),
            coldQueries.Counters()
            |> List.sumBy (fun (name, value) -> if name = "llvm-text-renders" then value else 0L)
        )

        let expectedHir = cold.HirText.Value |> Helpers.get
        let expectedMir = cold.MirText.Value |> Helpers.get
        let expectedRawLlvm = cold.RawLlvmText.Value |> Helpers.get
        let expectedLlvm = cold.LlvmText.Value |> Helpers.get
        // A build without Inspect renders no LLVM text.
        let plainMemo, _ = this.MemoWithStore root
        let plain, plainQueries = build plainMemo false (Path.Combine(root, "plain"))
        Assert.Equal(1L, calls "executable-store-hit" plainQueries)
        Assert.True(plain.RawLlvmText.IsNone)
        Assert.True(plain.LlvmText.IsNone)
        let freshMemo, _ = this.MemoWithStore root
        let warm, queries = build freshMemo true (Path.Combine(root, "warm"))

        let calls name =
            queries.PhaseRecords()
            |> List.filter (fun phase -> phase.Name = name)
            |> List.sumBy _.CallCount

        // On a store hit the build itself compiles nothing; its one captured inspection
        // compile (fresh counters) produced both texts.
        Assert.Equal(1L, calls "executable-store-hit")
        Assert.Equal(0L, calls "sf-import-prepare")
        Assert.Equal(0L, calls "compile-consumer")
        Assert.Equal(0L, calls "llvm-emit")
        Assert.Equal(expectedRawLlvm, warm.RawLlvmText.Value |> Helpers.get)
        Assert.Equal(expectedLlvm, warm.LlvmText.Value |> Helpers.get)
        Assert.False(warm.Bound.IsValueCreated)
        Assert.False(warm.HirText.IsValueCreated)
        Assert.False(warm.MirText.IsValueCreated)
        write root "app/src/main.buk" "this is not Buk"
        let staging = Path.GetFullPath(Path.Combine(root, "warm"))

        Assert.StartsWith(
            Path.GetFullPath(root) + string Path.DirectorySeparatorChar,
            staging,
            StringComparison.OrdinalIgnoreCase
        )

        Directory.Delete(staging, true)
        let hir = Task.Run(fun () -> warm.HirText.Value |> Helpers.get)
        let mir = Task.Run(fun () -> warm.MirText.Value |> Helpers.get)
        let bound = Task.Run(fun () -> warm.Bound.Value |> Helpers.get)
        Assert.Equal(expectedHir, hir.GetAwaiter().GetResult())
        Assert.Equal(expectedMir, mir.GetAwaiter().GetResult())

        Assert.Equal<FunctionId list>(
            (cold.Bound.Value |> Helpers.get).Functions |> List.map _.FunctionId,
            bound.GetAwaiter().GetResult().Functions |> List.map _.FunctionId
        )

        Assert.Equal(0L, calls "compile-consumer")

    [<Theory;
      InlineData(1, "success");
      InlineData(2, "success");
      InlineData(1, "failure");
      InlineData(2, "failure");
      InlineData(1, "cancel");
      InlineData(2, "cancel");
      Trait("Category", "Concurrency")>]
    member _.``actual product memo waits surrender their injected budget and retry owner failure``
        (capacity: int, outcome: string)
        =
        let timeout = TimeSpan.FromSeconds 10.0
        let root = create ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        let app =
            Buk.Project.Loader.load (manifest root) target "release" "cache-test-toolchain"
            |> Helpers.get

        let library = app.Dependencies |> List.exactlyOne |> snd
        let budget = WorkerBudget.create 8 capacity
        let memo = LibraryCompilationMemo.create 4
        use ownerEntered = new ManualResetEventSlim(false)
        use releaseOwner = new ManualResetEventSlim(false)
        use callers = new CountdownEvent(capacity)
        use ownerStop = new CancellationTokenSource()
        use waiterStop = new CancellationTokenSource()
        let failure = InvalidOperationException("product owner failed")

        let product: LibraryCompilationMemo.LibraryProduct =
            { Bundle = [| 1uy; 2uy |]
              Objects = NativeSupport.syntheticObjects [| 3uy |] }

        let mutable compilations = 0
        let mutable computations = 0

        let work token =
            Helpers.compilationWork
                { BuildRequest.ofProcess () with
                    Workers = budget
                    Cancellation = token
                    UserStore = false }
                QueryLimits.defaults

        let ownerWork = work ownerStop.Token

        let authorities =
            FfiBindgen.captureAuthorities ownerWork.Request ownerWork.Queries.Limits app
            |> Helpers.get

        let key = LibraryCompilationMemo.key app ownerWork library authorities []

        let assertProduct (artifact: LibraryCompilationMemo.LibraryArtifact) =
            let bundlePath = Path.Combine(root, "observed.bki")
            let objectPath = Path.Combine(root, "observed.obj")
            let objectPaths = LibraryCompilationMemo.materialize artifact bundlePath objectPath
            let objects = NativeObjects.entries product.Objects
            Assert.Equal<byte array>(product.Bundle, File.ReadAllBytes bundlePath)
            Assert.Equal(objects.Length, objectPaths.Length)

            for object, path in List.zip objects objectPaths do
                Assert.Equal<byte array>(object.Image.ToArray(), File.ReadAllBytes path)

        let obtain (work: CompilationHost.CompilationWork) compile =
            work.Queries.Evaluate(
                QueryKey.create "Library:lru-budget-test",
                work.Cancellation,
                (fun () ->
                    LibraryCompilationMemo.obtain
                        memo
                        work
                        ("fixture", target.Triple)
                        key
                        (fun bytes -> Ok bytes)
                        compile),
                fun _ -> ContentHash.ofString "lru-budget-test"
            )
            |> CompilerFailure.ofQueryResult

        let compile () =
            Interlocked.Increment(&compilations) |> ignore

            Ok(
                budget.Run(
                    CancellationToken.None,
                    fun () ->
                        Interlocked.Increment(&computations) |> ignore
                        product
                )
            )

        // The owner and the waiters run on dedicated threads: the gates below need them running
        // at the same time, which the thread pool of a saturated test process cannot promise.
        let owner =
            Helpers.dedicated (fun () ->
                obtain ownerWork (fun () ->
                    Interlocked.Increment(&compilations) |> ignore
                    ownerEntered.Set()
                    Assert.True(releaseOwner.Wait timeout)

                    match outcome with
                    | "failure" -> raise failure
                    | "cancel" ->
                        ownerStop.Cancel()
                        ownerStop.Token.ThrowIfCancellationRequested()
                        Error(InfrastructureFailure "unreachable")
                    | _ ->
                        Ok(
                            budget.Run(
                                ownerStop.Token,
                                fun () ->
                                    Interlocked.Increment(&computations) |> ignore
                                    product
                            )
                        )))

        let waiters =
            Array.init capacity (fun _ ->
                Helpers.dedicated (fun () ->
                    Assert.True(ownerEntered.Wait timeout)
                    let work = work waiterStop.Token

                    budget.Run(
                        waiterStop.Token,
                        fun () ->
                            callers.Signal() |> ignore
                            obtain work compile |> Helpers.get
                    )))

        let tasks () =
            Seq.append (waiters |> Seq.map (fun task -> task :> Task)) [ owner :> Task ]

        let cleanup completed =
            releaseOwner.Set()

            if not completed then
                waiterStop.Cancel()

        Helpers.runGated timeout tasks cleanup (fun () ->
            Assert.True(callers.Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> budget.Active = 0), timeout))
            releaseOwner.Set()
            Assert.True(Task.WhenAll(waiters).Wait timeout)
            Assert.True(SpinWait.SpinUntil((fun () -> owner.IsCompleted), timeout))

            for waiter in waiters do
                assertProduct (waiter.GetAwaiter().GetResult())

            match outcome with
            | "failure" ->
                Assert.Same(
                    failure,
                    Assert.Throws<InvalidOperationException>(fun () -> owner.GetAwaiter().GetResult() |> ignore)
                )
            | "cancel" ->
                match owner.GetAwaiter().GetResult() with
                | Error CompilationCancelled -> Assert.True(ownerStop.IsCancellationRequested)
                | _ -> failwith "the query owner must report the original request cancellation"
            | _ -> owner.GetAwaiter().GetResult() |> Helpers.get |> assertProduct)

        Assert.Equal((if outcome = "success" then 1 else 2), compilations)
        Assert.Equal(1, computations)
        Assert.Equal(1, LibraryCompilationMemo.count memo)
        Assert.Equal(0, budget.Active)
        Assert.InRange(budget.Peak, 1, capacity)

        obtain (work CancellationToken.None) (fun () -> failwith "retry recomputed")
        |> Helpers.get
        |> assertProduct

    // PERF-VERIFY-001 review F4: a Shadow compilation that wrote records returns Production's
    // product but leaves no in-process entry and no stored entry, so a later Shadow request
    // compiles again and writes its records; a compilation without records is retained as usual.
    [<Fact; Trait("Category", "Native"); Trait("Category", "VerificationPolicy")>]
    member this.``a compilation that wrote shadow records is neither memoized nor stored``() =
        let root = create ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        let app =
            Buk.Project.Loader.load (manifest root) target "release" "cache-test-toolchain"
            |> Helpers.get

        let library = app.Dependencies |> List.exactlyOne |> snd
        let memo, storeDirectory = this.MemoWithStore root

        let request () =
            Helpers.compilationWork (storeRequest root) QueryLimits.defaults

        let product: LibraryCompilationMemo.LibraryProduct =
            { Bundle = [| 1uy; 2uy |]
              Objects = NativeSupport.syntheticObjects [| 3uy |] }

        let obtain (work: CompilationHost.CompilationWork) compile =
            work.Queries.Evaluate(
                QueryKey.create "Library:shadow-test",
                work.Cancellation,
                (fun () ->
                    LibraryCompilationMemo.obtain
                        memo
                        work
                        ("fixture", "fixture")
                        (LibraryCompilationMemo.key
                            app
                            work
                            library
                            (FfiBindgen.captureAuthorities work.Request work.Queries.Limits app
                             |> Helpers.get)
                            [])
                        (fun bytes -> Ok bytes)
                        (fun () -> compile work)),
                fun _ -> ContentHash.ofString "shadow-test"
            )
            |> CompilerFailure.ofQueryResult

        let compilations = ref 0

        let entries () =
            if Directory.Exists storeDirectory then
                Directory.GetFiles(storeDirectory, "*.entry").Length
            else
                0

        // The compilation's driver wrote one record into this request's count.
        let recording (work: CompilationHost.CompilationWork) =
            compilations.Value <- compilations.Value + 1
            work.ShadowFindings.Add 1
            Ok product

        for _ in 1..2 do
            obtain (request ()) recording |> Helpers.get |> ignore

        Assert.Equal(2, compilations.Value)
        Assert.Equal(0, LibraryCompilationMemo.count memo)
        Assert.Equal(0, entries ())

        // The control: a compilation without records is retained, stored and then served.
        let clean (_: CompilationHost.CompilationWork) =
            compilations.Value <- compilations.Value + 1
            Ok product

        obtain (request ()) clean |> Helpers.get |> ignore

        obtain (request ()) (fun _ -> failwith "a retained key must hit")
        |> Helpers.get
        |> ignore

        Assert.Equal(3, compilations.Value)
        Assert.Equal(1, LibraryCompilationMemo.count memo)
        Assert.Equal(1 + (NativeObjects.entries product.Objects).Length, entries ())

    [<Fact; Trait("Category", "Native")>]
    member this.``authority inputs that change during compilation fail closed and nothing is retained or published``() =
        let root = create ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        let app =
            Buk.Project.Loader.load (manifest root) target "release" "cache-test-toolchain"
            |> Helpers.get

        let library = app.Dependencies |> List.exactlyOne |> snd
        let memo, storeDirectory = this.MemoWithStore root

        let request () =
            Helpers.compilationWork (storeRequest root) QueryLimits.defaults

        let product: LibraryCompilationMemo.LibraryProduct =
            { Bundle = [| 1uy; 2uy |]
              Objects = NativeSupport.syntheticObjects [| 3uy |] }

        let obtain (work: CompilationHost.CompilationWork) inputs compile =
            work.Queries.Evaluate(
                QueryKey.create "Library:cache-test",
                work.Cancellation,
                (fun () ->
                    LibraryCompilationMemo.obtain
                        memo
                        work
                        ("fixture", "fixture")
                        (LibraryCompilationMemo.key
                            app
                            work
                            library
                            (FfiBindgen.captureAuthorities work.Request work.Queries.Limits app
                             |> Helpers.get)
                            [])
                        (fun bytes -> Ok bytes)
                        (PackageCompilation.authorityBracketed inputs "grant-A" compile)),
                fun _ -> ContentHash.ofString "cache-test"
            )
            |> CompilerFailure.ofQueryResult

        let mutable compilations = 0

        let compile () =
            compilations <- compilations + 1
            Ok product

        // The grant changes from A to B while the library compiles.
        match obtain (request ()) (fun () -> Ok "grant-B") compile with
        | Error(InfrastructureFailure message) ->
            Assert.Equal("authority inputs changed during library compilation", message)
        | other -> failwithf "a library compiled across an authority change was accepted: %A" other

        Assert.Equal(0, LibraryCompilationMemo.count memo)

        Assert.False(
            Directory.Exists storeDirectory
            && Directory.GetFiles(storeDirectory, "*.entry").Length > 0
        )

        // Unchanged authority compiles again (nothing was retained) and publishes.
        obtain (request ()) (fun () -> Ok "grant-A") compile |> Helpers.get |> ignore
        Assert.Equal(2, compilations)
        Assert.Equal(1, LibraryCompilationMemo.count memo)

        Assert.Equal(
            1 + (NativeObjects.entries product.Objects).Length,
            Directory.GetFiles(storeDirectory, "*.entry").Length
        )

        // A new memo over the same store (a fresh process's view) serves the entry without compiling.
        let fresh, _ = this.MemoWithStore root

        let served =
            let work = request ()

            work.Queries.Evaluate(
                QueryKey.create "Library:cache-test-fresh",
                work.Cancellation,
                (fun () ->
                    LibraryCompilationMemo.obtain
                        fresh
                        work
                        ("fixture", "fixture")
                        (LibraryCompilationMemo.key
                            app
                            work
                            library
                            (FfiBindgen.captureAuthorities work.Request work.Queries.Limits app
                             |> Helpers.get)
                            [])
                        (fun bytes -> Ok bytes)
                        (fun () -> failwith "a stored entry must be served")),
                fun _ -> ContentHash.ofString "cache-test"
            )
            |> CompilerFailure.ofQueryResult

        Assert.True(Result.isOk served)
        Assert.Equal(2, compilations)

        // A stored entry that admitStored refuses is a recorded rejection: the library compiles
        // again and its entry is republished.
        let refusing, _ = this.MemoWithStore root

        let entry =
            Directory.GetFiles(storeDirectory, "*.entry")
            |> Array.filter (fun path -> Path.GetFileNameWithoutExtension(path).Length = 64)
            |> Array.exactlyOne

        File.SetLastWriteTimeUtc(entry, DateTime.UtcNow.AddHours -1.0)
        let written = File.GetLastWriteTimeUtc entry

        let measured =
            Helpers.compilationWorkMeasured (storeRequest root) QueryLimits.defaults true

        measured.Queries.Evaluate(
            QueryKey.create "Library:cache-test-refused",
            measured.Cancellation,
            (fun () ->
                LibraryCompilationMemo.obtain
                    refusing
                    measured
                    ("fixture", "fixture")
                    (LibraryCompilationMemo.key
                        app
                        measured
                        library
                        (FfiBindgen.captureAuthorities measured.Request measured.Queries.Limits app
                         |> Helpers.get)
                        [])
                    (fun _ -> Error "admission")
                    compile),
            fun _ -> ContentHash.ofString "cache-test"
        )
        |> CompilerFailure.ofQueryResult
        |> Helpers.get
        |> ignore

        Assert.Equal(3, compilations)
        Assert.Contains(("library-store-rejected:admission", 1L), measured.Queries.Counters())
        Assert.True(File.GetLastWriteTimeUtc entry > written)

    [<Fact; Trait("Category", "Native")>]
    member _.``an authenticated entry whose interface fails resealing or admission is rejected and rebuilt``() =
        let root = create ()
        let environment = environment root
        let manifest = manifest root
        let cold = measure environment manifest (Path.Combine(root, "cold"))

        // This test holds the same per-user key (the same key directory and user), so it can
        // write entries the store authenticates: only reseal and ordinary admission stand
        // between them and a consumer.
        let key =
            LibraryCacheKey.obtainIn environment.Keys
            |> Result.mapError _.Message
            |> Helpers.get

        let store =
            LibraryArtifactStore.open'
                (LibraryArtifactStore.entriesDirectory environment.Cache)
                key
                LibraryArtifactStore.defaultMaxBytes

        let read path =
            let libraryKey =
                ContentHash.tryParse (Path.GetFileNameWithoutExtension(path: string))
                |> Option.get

            match LibraryArtifactStore.decode store libraryKey (File.ReadAllBytes path) with
            | LibraryArtifactStore.Hit entry -> libraryKey, entry
            | other -> failwithf "a fresh entry did not authenticate: %A" other

        let first, second =
            match entries environment with
            | [| a; b |] -> a, b
            | other -> failwithf "%A" other

        let pristine =
            [ first; second ] |> List.map (fun path -> path, File.ReadAllBytes path)

        let firstKey, firstEntry = read first
        let secondKey, secondEntry = read second

        let forge (path: string) libraryKey (entry: LibraryArtifactStore.Entry) =
            File.WriteAllBytes(path, LibraryArtifactStore.encode store libraryKey entry |> Option.get)

        let damagedSection (bundle: byte array) =
            let copy = Array.copy bundle
            copy[copy.Length - 1] <- copy[copy.Length - 1] ^^^ 1uy
            copy

        let cases =
            [ "each entry carries the other library's interface",
              "admission",
              (fun () ->
                  forge
                      first
                      firstKey
                      { firstEntry with
                          Receipt = secondEntry.Receipt }

                  forge
                      second
                      secondKey
                      { secondEntry with
                          Receipt = firstEntry.Receipt })
              "a damaged interface section",
              "malformed-interface",
              (fun () ->
                  forge
                      first
                      firstKey
                      { firstEntry with
                          Receipt = LibraryArtifactStore.LibraryInterface(damagedSection (bundle firstEntry)) }

                  forge
                      second
                      secondKey
                      { secondEntry with
                          Receipt = LibraryArtifactStore.LibraryInterface(damagedSection (bundle secondEntry)) })
              "an interface that is not a bundle",
              "malformed-interface",
              (fun () ->
                  forge
                      first
                      firstKey
                      { firstEntry with
                          Receipt = LibraryArtifactStore.LibraryInterface "not a bundle"B }

                  forge
                      second
                      secondKey
                      { secondEntry with
                          Receipt = LibraryArtifactStore.LibraryInterface "not a bundle"B }) ]

        for name, reason, damage in cases do
            for path, bytes in pristine do
                File.WriteAllBytes(path, bytes)

            // The unchanged, re-authenticated entries still hit: the forge itself is faithful.
            forge first firstKey firstEntry
            forge second secondKey secondEntry

            Assert.Equal(
                2L,
                span "library-store-hit" (measure environment manifest (Path.Combine(root, "faithful-" + reason)))
            )

            damage ()

            let sample =
                measure environment manifest (Path.Combine(root, "forged-" + reason + string name.Length))

            Assert.True((2L = counter ("library-store-rejected:" + reason) sample), $"{name}: {sample.Counters}")
            Assert.Equal(0L, span "library-store-hit" sample)
            Assert.Equal(2L, span "library-store-publish" sample)
            Assert.Equal<byte>(cold.Executable, sample.Executable)
            Assert.Equal(42, sample.ExitCode)

    [<Fact>]
    member _.``least recently used entries are evicted first and a hit refreshes recency``() =
        let root = Helpers.testArtifactRoot "library-cache-lru"

        let key =
            LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
            |> Result.mapError _.Message
            |> Helpers.get

        let directory = Path.Combine(root, "store")

        let entry (fill: byte) : LibraryArtifactStore.Entry =
            { Receipt = LibraryArtifactStore.LibraryInterface(Array.create 1000 fill)
              Objects = []
              Object = [||]
              Work = [] }

        let size =
            LibraryArtifactStore.encode
                (LibraryArtifactStore.open' directory key 1L)
                (ContentHash.ofString "a")
                (entry 1uy)
            |> Option.get
            |> Array.length
            |> int64

        // Room for two entries, not three.
        let store = LibraryArtifactStore.open' directory key (2L * size + 1L)
        let keys = [| "a"; "b"; "c"; "d" |] |> Array.map ContentHash.ofString

        let path (libraryKey: ContentHash) =
            Path.Combine(directory, ContentHash.value libraryKey + ".entry")

        let present () =
            keys |> Array.filter (path >> File.Exists) |> Array.map ContentHash.value

        LibraryArtifactStore.publish store keys[0] (entry 1uy) |> Helpers.get
        LibraryArtifactStore.publish store keys[1] (entry 2uy) |> Helpers.get

        // A hit on the older entry makes the other one least recently used.
        match LibraryArtifactStore.lookup store LibraryArtifactStore.Library keys[0] with
        | LibraryArtifactStore.Hit hit -> Assert.Equal<byte>(bundle (entry 1uy), bundle hit)
        | other -> failwithf "expected a hit, got %A" other

        LibraryArtifactStore.publish store keys[2] (entry 3uy) |> Helpers.get
        Assert.Equal<string array>([| keys[0]; keys[2] |] |> Array.map ContentHash.value, present ())

        // Without a hit, the least recently used entry goes (recency is the store index's).
        LibraryArtifactStore.publish store keys[3] (entry 4uy) |> Helpers.get
        Assert.Equal<string array>([| keys[2]; keys[3] |] |> Array.map ContentHash.value, present ())

        // Every survivor is complete.
        for libraryKey in [ keys[2]; keys[3] ] do
            match LibraryArtifactStore.lookup store LibraryArtifactStore.Library libraryKey with
            | LibraryArtifactStore.Hit _ -> ()
            | other -> failwithf "a surviving entry is not complete: %A" other

    [<Fact>]
    member _.``racing writers and readers of one key never observe a partial or mixed entry``() =
        let root = Helpers.testArtifactRoot "library-cache-race"

        let key =
            LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
            |> Result.mapError _.Message
            |> Helpers.get

        let store =
            LibraryArtifactStore.open' (Path.Combine(root, "store")) key LibraryArtifactStore.defaultMaxBytes

        let libraryKey = ContentHash.ofString "raced"
        let writers = 8
        let rounds = 20

        // Each writer publishes its own complete entry, uniformly filled with its index.
        let entry (writer: int) : LibraryArtifactStore.Entry =
            { Receipt = LibraryArtifactStore.LibraryInterface(Array.create (64 * 1024) (byte writer))
              Objects =
                NativeSupport.syntheticObjects (Array.create (16 * 1024) (byte writer))
                |> NativeObjects.references
              Object = [||]
              Work = [] }

        use start = new Barrier(writers * 2)
        let observations = Collections.Concurrent.ConcurrentBag<string>()
        let published = Collections.Concurrent.ConcurrentBag<bool>()

        let writer index =
            Helpers.dedicatedAction (fun () ->
                start.SignalAndWait()

                for _ in 1..rounds do
                    published.Add(Result.isOk (LibraryArtifactStore.publish store libraryKey (entry index))))

        let reader () =
            Helpers.dedicatedAction (fun () ->
                start.SignalAndWait()

                for _ in 1 .. rounds * 4 do
                    match LibraryArtifactStore.lookup store LibraryArtifactStore.Library libraryKey with
                    | LibraryArtifactStore.Hit hit ->
                        let fill = (bundle hit)[0]

                        let uniform =
                            bundle hit |> Array.forall ((=) fill)
                            && hit.Objects = (entry (int fill)).Objects
                            && (bundle hit).Length = 64 * 1024
                            && hit.Object.Length = 0

                        observations.Add(if uniform then "hit" else "mixed")
                    | LibraryArtifactStore.Miss -> observations.Add "miss"
                    | LibraryArtifactStore.Rejected reason -> observations.Add("rejected:" + reason))

        let tasks =
            Array.append (Array.init writers writer) (Array.init writers (fun _ -> reader ()))

        Task.WaitAll tasks

        // A replace can briefly deny a reader the file on Windows ("unreadable": the library is
        // then rebuilt); a reader never sees a torn, mixed or unauthenticated entry.
        let seen = observations |> Seq.countBy id |> Map.ofSeq

        Assert.True(
            seen
            |> Map.forall (fun name _ -> name = "hit" || name = "miss" || name = "rejected:unreadable"),
            $"{seen}"
        )

        Assert.True(published |> Seq.exists id)
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "store"), "*.tmp"))

        match LibraryArtifactStore.lookup store LibraryArtifactStore.Library libraryKey with
        | LibraryArtifactStore.Hit _ -> ()
        | other -> failwithf "the raced key holds no complete entry: %A" other

    [<Fact>]
    member _.``a directory under an entry name is a miss and publication onto it fails cleanly``() =
        let root = Helpers.testArtifactRoot "library-cache-nonfile"

        let key =
            LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
            |> Result.mapError _.Message
            |> Helpers.get

        let directory = Path.Combine(root, "store")

        let store =
            LibraryArtifactStore.open' directory key LibraryArtifactStore.defaultMaxBytes

        let libraryKey = ContentHash.ofString "occupied"

        Directory.CreateDirectory(Path.Combine(directory, ContentHash.value libraryKey + ".entry"))
        |> ignore

        match LibraryArtifactStore.lookup store LibraryArtifactStore.Library libraryKey with
        | LibraryArtifactStore.Miss
        | LibraryArtifactStore.Rejected "malformed" -> ()
        | other -> failwithf "a directory was read as an entry: %A" other

        let entry: LibraryArtifactStore.Entry =
            { Receipt = LibraryArtifactStore.LibraryInterface [| 1uy |]
              Objects = []
              Object = [||]
              Work = [] }

        Assert.Equal(Error "publish-failed", LibraryArtifactStore.publish store libraryKey entry)
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"))

    [<Fact>]
    member _.``no rendering of a store or its configuration reveals the key secret``() =
        let root = Helpers.testArtifactRoot "library-cache-redaction"

        let key =
            LibraryCacheKey.obtainIn (Path.Combine(root, "keys"))
            |> Result.mapError _.Message
            |> Helpers.get

        let store = LibraryArtifactStore.open' (Path.Combine(root, "store")) key 1000L
        let identifier = Convert.ToHexString(LibraryCacheKey.keyId key).ToLowerInvariant()

        let renderings =
            [ string store
              $"{store}"
              sprintf "%A" store
              sprintf "%+A" store
              sprintf "%O" store
              sprintf "%A" (LibraryArtifactStore.Enabled store)
              string key ]

        for rendering in renderings do
            Assert.DoesNotContain("Secret", rendering)
            Assert.DoesNotContain("uy;", rendering)

        Assert.Equal("library-cache-key:" + identifier, string key)

    [<Fact>]
    member _.``cache clean reports an unlistable store as a failure instead of crashing``() =
        let root = Helpers.testArtifactRoot "library-cache-unlistable"
        let directory = LibraryArtifactStore.entriesDirectory root
        Directory.CreateDirectory directory |> ignore
        File.WriteAllBytes(Path.Combine(directory, ContentHash.value (ContentHash.ofString "x") + ".entry"), [| 1uy |])

        let deny, restore =
            if OperatingSystem.IsWindows() then
                let info = DirectoryInfo directory
                let user = Security.Principal.WindowsIdentity.GetCurrent().User

                let rule =
                    Security.AccessControl.FileSystemAccessRule(
                        user,
                        Security.AccessControl.FileSystemRights.ListDirectory,
                        Security.AccessControl.AccessControlType.Deny
                    )

                (fun () ->
                    let security = info.GetAccessControl()
                    security.AddAccessRule rule
                    info.SetAccessControl security),
                (fun () ->
                    let security = info.GetAccessControl()
                    security.RemoveAccessRule rule |> ignore
                    info.SetAccessControl security)
            else
                (fun () -> File.SetUnixFileMode(directory, UnixFileMode.None)),
                (fun () ->
                    File.SetUnixFileMode(
                        directory,
                        UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
                    ))

        deny ()

        // Root ignores directory permissions (the Linux lane's container runs as root): its
        // first clean already lists and removes the entry.
        let privileged = not (OperatingSystem.IsWindows()) && Environment.UserName = "root"

        try
            match LibraryArtifactStore.cleanRoot root with
            | Error message -> Assert.Contains("could not be listed", message)
            | Ok(count, _, kept) when privileged ->
                Assert.Equal(1, count)
                Assert.Equal(0, kept)
            | Ok result -> failwithf "an unlistable store was reported clean: %A" result
        finally
            restore ()

        // Once listable, clean removes the entry (root removed it above).
        match LibraryArtifactStore.cleanRoot root with
        | Ok(count, _, kept) ->
            Assert.Equal((if privileged then 0 else 1), count)
            Assert.Equal(0, kept)
        | Error message -> failwith message
