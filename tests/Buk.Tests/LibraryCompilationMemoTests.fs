// What this file is:
// In-process library compilation memo tests. `LibraryCompilationMemoTests` is one xUnit collection.
// What it does:
// Builds a leaf/dependent library graph natively through isolated memos and checks hits, misses,
// byte-identical artifacts, tamper isolation, concurrent single compilation, bounds, authority keys and
// the PRJ032 attribution of an unretained missing-authority failure. Key-derivation, gate-cancellation
// and replayed-capacity cases drive the memo directly with loaded snapshots and synthetic products.
// Why and how:
// Each test owns its memo and package tree, so dispositions are deterministic under parallel
// collections that share the process-wide memo. Measured builds expose library-cache spans and the
// request-work statistics that a replayed hit must reproduce.
namespace Buk.Tests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

module private LibraryMemoFixture =
    let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    // memo-app -> memo-mid -> memo-base covers the dependent and leaf compilation routes.
    let create () =
        let root = Helpers.testArtifactRoot "library-memo"
        write root "base/buk.toml" "[package]\nname = \"memo-base\"\nkind = \"library\"\nroot = \"src\"\n"
        // Generic inference charges request work, so replay parity is observable.
        write
            root
            "base/src/base.buk"
            "module Memo.Base; func Keep[T](value: T): T requires T: Copy { return value; } export func Base(): i32 { return Keep(40); }"

        write
            root
            "mid/buk.toml"
            "[package]\nname = \"memo-mid\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nbase = { path = \"../base\" }\n"

        write
            root
            "mid/src/mid.buk"
            "module Memo.Mid; import Memo.Base.{Base}; export func Mid(): i32 { return Base() + 2; }"

        write
            root
            "app/buk.toml"
            "[package]\nname = \"memo-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmid = { path = \"../mid\" }\n"

        write root "app/src/main.buk" "module Main; import Memo.Mid.{Mid}; export func Main(): i32 { return Mid(); }"
        root

    let manifest root = Path.Combine(root, "app", "buk.toml")

    // These memos have no persistent store attached, so no stored entry is ever admitted.
    let noStore (_: byte array) : Result<byte array, string> =
        failwith "a memo without a persistent store never admits stored entries"

    // The app root and its leaf library as the loader admits them; no linker is involved.
    let snapshots root =
        let target = Target.admittedHost () |> Helpers.get

        let app =
            Loader.load (manifest root) target "release" "memo-test-toolchain"
            |> Helpers.get

        let library =
            app.Dependencies
            |> List.exactlyOne
            |> snd
            |> _.Dependencies
            |> List.exactlyOne
            |> snd

        app, library

    let work limits =
        Helpers.compilationWork (BuildRequest.ofProcess ()) limits

    let product: LibraryCompilationMemo.LibraryProduct =
        { Bundle = [| 1uy; 2uy |]
          Objects = NativeSupport.syntheticObjects [| 3uy |] }

    // Memo work is charged and replayed inside a query evaluation, as PackageCompilation runs it.
    // Each request uses its own executor, so the evaluation is never a query-cache hit.
    let inQuery (work: CompilationHost.CompilationWork) run =
        work.Queries.Evaluate(
            QueryKey.create "Library:memo-test",
            work.Cancellation,
            run,
            fun _ -> ContentHash.ofString "memo-test"
        )
        |> CompilerFailure.ofQueryResult

    let buildWith memo refreshLock manifestPath output =
        NativeBuild.buildWithSessionMeasured
            memo
            { Inspect = false }
            (PackageCompilation.createSessionWithPolicyMeasured
                (BuildRequest.ofProcess ())
                QueryLimits.defaults
                manifestPath
                true)
            refreshLock
            output
            WorkMeasure.Measured

    let build memo manifestPath output =
        buildWith memo true manifestPath output |> Helpers.get

    let calls (queries: QueryExecutor) name =
        queries.PhaseRecords()
        |> List.tryFind (fun phase -> phase.Name = name)
        |> Option.map _.CallCount
        |> Option.defaultValue 0L

    let hits queries = calls queries "library-cache-hit"
    let misses queries = calls queries "library-cache-miss"

    let objectExtension = if OperatingSystem.IsWindows() then ".obj" else ".o"

    let libraryFiles output =
        [ for package in [ "memo-base"; "memo-mid" ] do
              yield Path.Combine(output, package + ".bki")
              yield! NativeSupport.packageObjects output package objectExtension ]

    let bytes (paths: string list) = paths |> List.map File.ReadAllBytes

    // memo-trusted declares a trusted primitive, so its compilation depends on the grant scope
    // of the root that builds it. Returns the library's entry source path.
    let trustedLibrary root =
        write root "trusted/buk.toml" "[package]\nname = \"memo-trusted\"\nkind = \"library\"\nroot = \"src\"\n"

        write
            root
            "trusted/src/trusted.buk"
            "module Memo.Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

        Path.Combine(root, "trusted", "src", "trusted.buk")

    // An executable root named `name` that imports memo-trusted; grants are scoped to it.
    let trustedApp root name =
        write
            root
            $"{name}/buk.toml"
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ntrusted = {{ path = \"../trusted\" }}\n"

        write
            root
            $"{name}/src/main.buk"
            "module Main; import Memo.Trusted.{Boundary}; export func Main(): i32 { return 42; }"

        Path.Combine(root, name, "buk.toml")

    /// The INT-1 lib+app fixture (S5-R109): 70 library functions, so the root's MIR runs
    /// dispatched batches at width; `build jobs cache output` compiles it fresh into a private
    /// store and returns the artifact and its request executor.
    let int1Fixture (name: string) (measure: WorkMeasure) =
        let root = Helpers.testArtifactRoot name

        let write (relative: string) (text: string) =
            // The module's own `write`; this binding shadows it only after definition.
            write root relative text

        let declarations =
            [ for index in 0..69 -> $"func F{index:D3}(): i32 {{ return {index}; }}" ]
            |> String.concat " "

        let calls = [ for index in 0..69 -> $"F{index:D3}()" ] |> String.concat " + "

        write "lib/buk.toml" "[package]\nname = \"int1-lib\"\nkind = \"library\"\nroot = \"src\"\n"

        write "lib/src/lib.buk" $"module Int1.Lib; {declarations} export func Total(): i32 {{ return {calls}; }}"

        write
            "buk.toml"
            "[package]\nname = \"int1-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"lib\" }\n"

        write
            "src/main.buk"
            "module Main; import Int1.Lib.{Total}; export func Main(): i32 { if Total() == 2415 { return 42; } return 7; }"

        let manifest = Path.Combine(root, "buk.toml")

        let request jobs cacheName =
            let baseRequest = BuildRequest.ofProcess ()

            let variables =
                System.Collections.Generic.Dictionary<string, string>(
                    baseRequest.Environment,
                    BuildRequest.environmentComparer
                )

            variables["BUK_CACHE_DIR"] <- Path.Combine(root, cacheName)
            variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, cacheName + "-keys")

            { baseRequest with
                UserStore = true
                JobsOverride = Some(string jobs)
                Environment =
                    variables
                    |> Seq.map (fun pair -> pair.Key, pair.Value)
                    |> BuildRequest.environment
                    |> Helpers.get }

        let build jobs cacheName output =
            NativeBuild.buildWithSessionMeasured
                (LibraryCompilationMemo.create 32)
                { Inspect = false }
                (PackageCompilation.createSessionWithPolicyMeasured
                    (request jobs cacheName)
                    QueryLimits.defaults
                    manifest
                    true)
                true
                (Path.Combine(root, output))
                measure
            |> Helpers.get

        build

[<Trait("Slice", "native")>]
type LibraryCompilationMemoTests() =

    [<Fact; Trait("Category", "Native"); Trait("Category", "Query")>]
    member _.``warm build reuses both libraries and reproduces the cold and unmemoized artifacts``() =
        let root = LibraryMemoFixture.create ()
        let manifest = LibraryMemoFixture.manifest root
        let memo = LibraryCompilationMemo.create 8

        let session, linker =
            PackageCompilation.createSessionWithPolicyMeasured
                (BuildRequest.ofProcess ())
                QueryLimits.defaults
                manifest
                true
            |> Helpers.get

        let cold, coldQueries =
            NativeBuild.buildWithSessionMeasured
                memo
                { Inspect = false }
                (Ok(session, linker))
                true
                (Path.Combine(root, "cold"))
                WorkMeasure.Measured
            |> Helpers.get

        Assert.Equal(2L, LibraryMemoFixture.misses coldQueries)
        Assert.Equal(0L, LibraryMemoFixture.hits coldQueries)
        Assert.Equal(2, LibraryCompilationMemo.count memo)

        // Native root preparation must publish to the supplied memo. Probe with
        // fresh consumers from that scope; a process-global wire owner would miss.
        let importQueries = QueryExecutor(QueryLimits.defaults, measure = true)

        PackageCompilation.consumerImports
            memo
            (BuildRequest.ofProcess ())
            QueryLimits.defaults
            importQueries
            session.Snapshot
            (FfiBindgen.captureAuthorities (BuildRequest.ofProcess ()) QueryLimits.defaults session.Snapshot)
        |> Helpers.get
        |> ignore

        Assert.Equal(1L, LibraryMemoFixture.calls importQueries "import-wire-hit")

        let warm, warmQueries =
            LibraryMemoFixture.build memo manifest (Path.Combine(root, "warm"))

        Assert.Equal(0L, LibraryMemoFixture.misses warmQueries)
        Assert.Equal(2L, LibraryMemoFixture.hits warmQueries)

        let unmemoized, unmemoizedQueries =
            LibraryMemoFixture.build (LibraryCompilationMemo.create 0) manifest (Path.Combine(root, "unmemoized"))

        Assert.Equal(2L, LibraryMemoFixture.calls unmemoizedQueries "library-cache-disabled")
        Assert.Equal(0L, LibraryMemoFixture.calls unmemoizedQueries "import-wire-hit")

        Assert.Equal(
            0L,
            LibraryMemoFixture.hits unmemoizedQueries
            + LibraryMemoFixture.misses unmemoizedQueries
        )

        // A hit replays the producer's request work, so budgets see what recompiling charged.
        let work (queries: QueryExecutor) = queries.Statistics().RequestWork
        Assert.True(work coldQueries |> Map.exists (fun _ amount -> amount > 0L))
        Assert.Equal<Map<string, int64>>(work coldQueries, work warmQueries)
        Assert.Equal<Map<string, int64>>(work unmemoizedQueries, work warmQueries)

        let files name =
            LibraryMemoFixture.libraryFiles (Path.Combine(root, name))

        let coldBytes = LibraryMemoFixture.bytes (files "cold")
        Assert.Equal<byte array list>(coldBytes, LibraryMemoFixture.bytes (files "warm"))
        Assert.Equal<byte array list>(coldBytes, LibraryMemoFixture.bytes (files "unmemoized"))
        Assert.Equal<byte>(File.ReadAllBytes cold.ExecutablePath, File.ReadAllBytes warm.ExecutablePath)
        Assert.Equal<byte>(File.ReadAllBytes unmemoized.ExecutablePath, File.ReadAllBytes warm.ExecutablePath)

        for artifact in [ cold; warm; unmemoized ] do
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Query")>]
    member _.``INT-1 measured session build charges identical request work at jobs 1 and 8``() =
        // Integration defect INT-1 (S5-R109): a fresh measured-session build of a
        // lib+app package charged mir-work into Statistics().RequestWork at jobs8
        // but none at jobs1 on the combined tree. Serial execution defines truth:
        // the whole RequestWork map must be job-identical.
        let build = LibraryMemoFixture.int1Fixture "int1-work-parity" WorkMeasure.Measured

        let work (queries: QueryExecutor) = queries.Statistics().RequestWork

        let fresh1, fresh1Queries = build 1 "store" "fresh1"
        Assert.Equal(42, Helpers.run fresh1.ExecutablePath)

        let fresh8, fresh8Queries = build 8 "store8" "fresh8"
        Assert.Equal(42, Helpers.run fresh8.ExecutablePath)
        Assert.Equal<Map<string, int64>>(work fresh1Queries, work fresh8Queries)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Query")>]
    member _.``INT-1 aggregate session build charges equal non-empty mir-work at jobs 1 and 8``() =
        // The second direction of INT-1 exactness (REVMIR-r3 F2): inside an aggregate
        // session the serial checks charge, so dispatched workers must keep charging. The
        // same fixture under WorkMeasure.Aggregate must report equal, non-empty mir-work.
        let build =
            LibraryMemoFixture.int1Fixture "int1-aggregate-work" WorkMeasure.Aggregate

        let work (queries: QueryExecutor) = queries.Statistics().RequestWork

        let fresh1, fresh1Queries = build 1 "store" "fresh1"
        Assert.Equal(42, Helpers.run fresh1.ExecutablePath)

        let fresh8, fresh8Queries = build 8 "store8" "fresh8"
        Assert.Equal(42, Helpers.run fresh8.ExecutablePath)

        let mirWork (queries: QueryExecutor) =
            work queries |> Map.tryFind "mir-work" |> Option.defaultValue 0L

        Assert.True(mirWork fresh1Queries > 0L, "aggregate jobs1 build charged no mir-work")
        Assert.Equal(mirWork fresh1Queries, mirWork fresh8Queries)
        Assert.Equal<Map<string, int64>>(work fresh1Queries, work fresh8Queries)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Query")>]
    member _.``library source edits miss by content while identical copies and restored sources hit``() =
        let root = LibraryMemoFixture.create ()
        let manifest = LibraryMemoFixture.manifest root
        let memo = LibraryCompilationMemo.create 8
        let source = Path.Combine(root, "base", "src", "base.buk")
        let original = File.ReadAllText source

        let _, first = LibraryMemoFixture.build memo manifest (Path.Combine(root, "first"))
        Assert.Equal(2L, LibraryMemoFixture.misses first)

        // A failing compilation is reported against the library's own source and never
        // retained; both earlier entries stay. memo-base requests no authority, so no PRJ032.
        File.WriteAllText(source, original.Replace("return Keep(40);", "return Missing(40);"))

        match LibraryMemoFixture.buildWith memo true manifest (Path.Combine(root, "broken")) with
        | Error(PackageDiagnostics([ failed ], [ diagnostic ]), _) ->
            Assert.Equal(source, failed.SourceFile)
            Assert.Equal("SEM017", diagnostic.Id)
        | other -> failwithf "expected a library diagnostic, got %A" other

        Assert.Equal(2, LibraryCompilationMemo.count memo)

        // The edit changes memo-base's own identity, but not its produced image, which is all
        // memo-mid's key binds of it (decision ECUT1): memo-base recompiles, memo-mid hits.
        File.WriteAllText(source, original.Replace("Keep(40)", "Keep(41)"))

        let edited, editedQueries =
            LibraryMemoFixture.build memo manifest (Path.Combine(root, "edited"))

        Assert.Equal(1L, LibraryMemoFixture.misses editedQueries)
        Assert.Equal(1L, LibraryMemoFixture.hits editedQueries)
        Assert.Equal(43, Helpers.run edited.ExecutablePath)

        File.WriteAllText(source, original)

        let restored, restoredQueries =
            LibraryMemoFixture.build memo manifest (Path.Combine(root, "restored"))

        Assert.Equal(0L, LibraryMemoFixture.misses restoredQueries)
        Assert.Equal(2L, LibraryMemoFixture.hits restoredQueries)
        Assert.Equal(42, Helpers.run restored.ExecutablePath)

        // Paths are not key inputs: a byte-identical tree elsewhere hits, and compiling that
        // copy without a memo produces the same artifacts the retained entries serve.
        let copy = Helpers.testArtifactRoot "library-memo-copy"

        for directory in [ "base"; "mid"; "app" ] do
            for file in Directory.GetFiles(Path.Combine(root, directory), "*.buk", SearchOption.AllDirectories) do
                LibraryMemoFixture.write copy (Path.GetRelativePath(root, file)) (File.ReadAllText file)

            LibraryMemoFixture.write
                copy
                (Path.Combine(directory, "buk.toml"))
                (File.ReadAllText(Path.Combine(root, directory, "buk.toml")))

        let _, copiedQueries =
            LibraryMemoFixture.build memo (LibraryMemoFixture.manifest copy) (Path.Combine(copy, "memo"))

        Assert.Equal(2L, LibraryMemoFixture.hits copiedQueries)

        LibraryMemoFixture.build
            (LibraryCompilationMemo.create 0)
            (LibraryMemoFixture.manifest copy)
            (Path.Combine(copy, "fresh"))
        |> ignore

        Assert.Equal<byte array list>(
            LibraryMemoFixture.bytes (LibraryMemoFixture.libraryFiles (Path.Combine(root, "first"))),
            LibraryMemoFixture.bytes (LibraryMemoFixture.libraryFiles (Path.Combine(copy, "fresh")))
        )

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``tampered build outputs are rewritten from the memo's private verified copies``() =
        let root = LibraryMemoFixture.create ()
        let manifest = LibraryMemoFixture.manifest root
        let memo = LibraryCompilationMemo.create 8
        let output = Path.Combine(root, "out")
        LibraryMemoFixture.build memo manifest output |> ignore
        let files = LibraryMemoFixture.libraryFiles output
        let pristine = LibraryMemoFixture.bytes files

        for path in files do
            let tampered = File.ReadAllBytes path
            tampered[tampered.Length / 2] <- tampered[tampered.Length / 2] ^^^ 0xFFuy
            File.WriteAllBytes(path, tampered)

        Assert.NotEqual<byte array list>(pristine, LibraryMemoFixture.bytes files)

        let rebuilt, queries = LibraryMemoFixture.build memo manifest output
        Assert.Equal(2L, LibraryMemoFixture.hits queries)
        Assert.Equal<byte array list>(pristine, LibraryMemoFixture.bytes files)
        Assert.Equal(42, Helpers.run rebuilt.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Query")>]
    member _.``concurrent identical builds compile each library once``() =
        let root = LibraryMemoFixture.create ()
        let manifest = LibraryMemoFixture.manifest root
        let memo = LibraryCompilationMemo.create 8
        // The lock is written once up front so concurrent builds only read shared inputs.
        LibraryMemoFixture.build (LibraryCompilationMemo.create 0) manifest (Path.Combine(root, "lock"))
        |> ignore

        use start = new Barrier(4)

        let results =
            [| for index in 1..4 ->
                   Helpers.dedicated (fun () ->
                       start.SignalAndWait()

                       LibraryMemoFixture.buildWith memo false manifest (Path.Combine(root, $"parallel-{index}"))
                       |> Helpers.get) |]
            |> Array.map _.Result

        Assert.Equal(2L, results |> Array.sumBy (snd >> LibraryMemoFixture.misses))
        Assert.Equal(6L, results |> Array.sumBy (snd >> LibraryMemoFixture.hits))

        let executables =
            results |> Array.map (fst >> _.ExecutablePath >> File.ReadAllBytes)

        for executable in executables do
            Assert.Equal<byte>(executables[0], executable)

        for artifact, _ in results do
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Query")>]
    member _.``retention is bounded by least recent use and configuration fails closed``() =
        let root = LibraryMemoFixture.create ()
        let manifest = LibraryMemoFixture.manifest root
        let memo = LibraryCompilationMemo.create 1

        let _, first = LibraryMemoFixture.build memo manifest (Path.Combine(root, "first"))
        Assert.Equal(2L, LibraryMemoFixture.misses first)
        Assert.Equal(1, LibraryCompilationMemo.count memo)

        // memo-base was evicted when memo-mid was published; recompiling memo-base then
        // evicts memo-mid, so both miss again and one entry remains.
        let second, secondQueries =
            LibraryMemoFixture.build memo manifest (Path.Combine(root, "second"))

        Assert.Equal(2L, LibraryMemoFixture.misses secondQueries)
        Assert.Equal(1, LibraryCompilationMemo.count memo)
        Assert.Equal(42, Helpers.run second.ExecutablePath)

        for value, expected in
            [ null, LibraryCompilationMemo.defaultCapacity
              "", LibraryCompilationMemo.defaultCapacity
              " 12 ", 12
              "0", 0
              "-1", 0
              "64 entries", 0
              "99999999999", 0 ] do
            Assert.Equal(expected, LibraryCompilationMemo.configuredCapacity value)

    [<Fact; Trait("Category", "Native"); Trait("Category", "FFI")>]
    member _.``authority grants key by scope so ungranted roots never reuse a granted library``() =
        let root = Helpers.testArtifactRoot "library-memo-authority"
        LibraryMemoFixture.trustedLibrary root |> ignore
        let app = LibraryMemoFixture.trustedApp root
        let granted = app "granted-app"
        let other = app "other-app"
        let ungranted = app "ungranted-app"
        let memo = LibraryCompilationMemo.create 8

        for manifest in [ granted; other ] do
            Service.grantResolvedAuthority manifest [ "memo-trusted" ]
            |> Helpers.get
            |> ignore

        let _, grantedQueries =
            LibraryMemoFixture.build memo granted (Path.Combine(root, "granted-out"))

        Assert.Equal(1L, LibraryMemoFixture.misses grantedQueries)

        // A different root's grant has different evidence but the same scope.
        let _, otherQueries =
            LibraryMemoFixture.build memo other (Path.Combine(root, "other-out"))

        Assert.Equal(1L, LibraryMemoFixture.hits otherQueries)

        // Without a grant the library is compiled afresh under no authority, exactly as it
        // would be without the memo, instead of being served the granted artifact.
        let expected =
            LibraryMemoFixture.buildWith (LibraryCompilationMemo.create 0) true ungranted (Path.Combine(root, "fresh"))

        match LibraryMemoFixture.buildWith memo true ungranted (Path.Combine(root, "ungranted-out")), expected with
        | Ok(_, queries), Ok _ ->
            Assert.Equal(0L, LibraryMemoFixture.hits queries)
            Assert.Equal(1L, LibraryMemoFixture.misses queries)
        | Error(actual, _), Error(expected, _) ->
            Assert.Equal(CompilationHost.compilerFailureText expected, CompilationHost.compilerFailureText actual)
        | actual, expected -> failwithf "ungranted memo build %A differs from unmemoized %A" actual expected

    [<Fact; Trait("Category", "Native"); Trait("Category", "FFI")>]
    member _.``a missing grant is explained on every request and a retained granted library never masks it``() =
        let root = Helpers.testArtifactRoot "library-memo-missing-authority"
        let librarySource = LibraryMemoFixture.trustedLibrary root
        let manifest = LibraryMemoFixture.trustedApp root "app"
        let memo = LibraryCompilationMemo.create 8

        // The library's failure is attributed to its own source and its cascade replaced by PRJ032.
        let missingAuthority output =
            match LibraryMemoFixture.buildWith memo true manifest (Path.Combine(root, output)) with
            | Error(PackageDiagnostics([ source ], [ diagnostic ]), _) ->
                Assert.Equal(librarySource, source.SourceFile)
                Assert.Equal("PRJ032", diagnostic.Id)
                Assert.Contains("memo-trusted needs trusted primitives authority", diagnostic.Notes)
                diagnostic.Notes
            | result -> failwithf "expected one PRJ032 for the ungranted library, got %A" result

        // A failure is never retained, so a repeated request compiles and explains it again.
        for output in [ "first"; "second" ] do
            Assert.Contains(
                missingAuthority output,
                fun note -> note.StartsWith("no grant exists at", StringComparison.Ordinal)
            )

            Assert.Equal(0, LibraryCompilationMemo.count memo)

        Service.grantResolvedAuthority manifest [ "memo-trusted" ]
        |> Helpers.get
        |> ignore

        let _, grantedQueries =
            LibraryMemoFixture.build memo manifest (Path.Combine(root, "granted"))

        Assert.Equal(1L, LibraryMemoFixture.misses grantedQueries)

        let _, warmQueries =
            LibraryMemoFixture.build memo manifest (Path.Combine(root, "warm"))

        Assert.Equal(1L, LibraryMemoFixture.hits warmQueries)
        Assert.Equal(1, LibraryCompilationMemo.count memo)

        // Ordinary application edits preserve the grant and unchanged dependency entry,
        // while full root source identity still forces the edited executable to compile.
        let appSource = Path.Combine(root, "app", "src", "main.buk")
        File.WriteAllText(appSource, File.ReadAllText(appSource).Replace("return 42;", "return 43;"))

        let edited, editedQueries =
            LibraryMemoFixture.build memo manifest (Path.Combine(root, "edited"))

        Assert.Equal(43, Helpers.run edited.ExecutablePath)
        Assert.Equal(1L, LibraryMemoFixture.hits editedQueries)
        Assert.Equal(1, LibraryCompilationMemo.count memo)

        // A requesting package's private bytes remain bound, so retained products cannot
        // hide that stale authority even when no public contract changed.
        File.AppendAllText(librarySource, "\n// requesting source changed")

        Assert.Contains(
            missingAuthority "stale",
            fun note -> note.StartsWith("existing grant", StringComparison.Ordinal)
        )

        Assert.Equal(1, LibraryCompilationMemo.count memo)

    // snapshot.Identity already covers the package bytes, dependencies, native inputs, target
    // triple, profile and toolchain. These inputs are added by the key itself; each must
    // separate compilations or a retained artifact would be served to a request it never fit.
    [<Fact; Trait("Category", "Query")>]
    member _.``every key input beyond the snapshot identity separates compilations``() =
        let root = LibraryMemoFixture.create ()
        let app, library = LibraryMemoFixture.snapshots root
        let defaults = LibraryMemoFixture.work QueryLimits.defaults

        let key root work snapshot =
            LibraryCompilationMemo.key
                root
                work
                snapshot
                (FfiBindgen.captureAuthorities work.Request work.Queries.Limits root
                 |> Helpers.get)
                []
            |> LibraryCompilationMemo.keyValue

        let baseline = key app defaults library
        Assert.Equal(baseline, key app (LibraryMemoFixture.work QueryLimits.defaults) library)

        let variants =
            [ "instrumentation",
              key
                  app
                  { defaults with
                      Request = BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1" defaults.Request }
                  library
              "library profile", key app defaults { library with Profile = "o2" }
              "root profile", key { app with Profile = "o2" } defaults library
              "root toolchain",
              key
                  { app with
                      ToolchainIdentity = "other-toolchain" }
                  defaults
                  library
              "data layout",
              key
                  app
                  defaults
                  { library with
                      Target =
                          { library.Target with
                              DataLayout = library.Target.DataLayout + "-changed" } }
              "linker kind",
              key
                  app
                  defaults
                  { library with
                      Target =
                          { library.Target with
                              LinkerKind = "changed-linker" } }
              "query limits",
              key
                  app
                  (LibraryMemoFixture.work
                      { QueryLimits.defaults with
                          MaxInferenceWork = QueryLimits.defaults.MaxInferenceWork - 1 })
                  library
              "aggregate work",
              key
                  app
                  { defaults with
                      BoundAggregateWork = true }
                  library ]

        for name, variant in variants do
            Assert.True(variant <> baseline, $"{name} did not change the library key")

        Assert.Equal(variants.Length, variants |> List.map snd |> List.distinct |> List.length)

        // A changed key is a miss: the retained baseline entry is never served to it.
        let memo = LibraryCompilationMemo.create 16
        let mutable compilations = 0

        let obtain root work snapshot =
            let request = LibraryMemoFixture.work QueryLimits.defaults

            LibraryMemoFixture.inQuery request (fun () ->
                LibraryCompilationMemo.obtain
                    memo
                    request
                    ("fixture", "fixture")
                    (LibraryCompilationMemo.key
                        root
                        work
                        snapshot
                        (FfiBindgen.captureAuthorities work.Request work.Queries.Limits root
                         |> Helpers.get)
                        [])
                    LibraryMemoFixture.noStore
                    (fun () ->
                        compilations <- compilations + 1
                        Ok LibraryMemoFixture.product))
            |> Helpers.get
            |> ignore

        obtain app defaults library
        obtain app defaults library
        Assert.Equal(1, compilations)

        obtain app defaults { library with Profile = "o2" }
        obtain { app with Profile = "o2" } defaults library

        obtain
            app
            defaults
            { library with
                Target =
                    { library.Target with
                        DataLayout = library.Target.DataLayout + "-changed" } }

        obtain
            app
            (LibraryMemoFixture.work
                { QueryLimits.defaults with
                    MaxInferenceWork = QueryLimits.defaults.MaxInferenceWork - 1 })
            library

        obtain
            app
            { defaults with
                BoundAggregateWork = true }
            library

        Assert.Equal(6, compilations)
        Assert.Equal(6, LibraryCompilationMemo.count memo)

    // The waiter is cancelled at the key's gate while the first request compiles. It reports
    // cancellation, never compiles, and leaves the slot to the compiler, whose product is then
    // retained and served.
    [<Fact; Trait("Category", "Query")>]
    member _.``a request cancelled while waiting on a compiling key leaves the entry to its compiler``() =
        let root = LibraryMemoFixture.create ()
        let app, library = LibraryMemoFixture.snapshots root
        let memo = LibraryCompilationMemo.create 4

        let key =
            LibraryCompilationMemo.key
                app
                (LibraryMemoFixture.work QueryLimits.defaults)
                library
                (FfiBindgen.captureAuthorities (BuildRequest.ofProcess ()) QueryLimits.defaults app
                 |> Helpers.get)
                []

        use compiling = new ManualResetEventSlim(false)
        use finish = new ManualResetEventSlim(false)
        use waiting = new ManualResetEventSlim(false)
        use cancellation = new CancellationTokenSource()
        let timeout = TimeSpan.FromSeconds 30.0

        let first =
            Helpers.dedicated (fun () ->
                let work = LibraryMemoFixture.work QueryLimits.defaults

                LibraryMemoFixture.inQuery work (fun () ->
                    LibraryCompilationMemo.obtain
                        memo
                        work
                        ("fixture", "fixture")
                        key
                        LibraryMemoFixture.noStore
                        (fun () ->
                            compiling.Set()
                            Assert.True(finish.Wait timeout)
                            Ok LibraryMemoFixture.product)))

        Assert.True(compiling.Wait timeout)

        let waiterWork =
            Helpers.compilationWork
                (BuildRequest.withCancellation cancellation.Token (BuildRequest.ofProcess ()))
                QueryLimits.defaults

        let waiter =
            Helpers.dedicated (fun () ->
                LibraryMemoFixture.inQuery waiterWork (fun () ->
                    waiting.Set()

                    LibraryCompilationMemo.obtain
                        memo
                        waiterWork
                        ("fixture", "fixture")
                        key
                        LibraryMemoFixture.noStore
                        (fun () -> failwith "a cancelled waiter must not compile")))

        // Past the evaluation's own cancellation check, the waiter's only cancellation point
        // is the gate the first request holds.
        Assert.True(waiting.Wait timeout)
        cancellation.Cancel()

        match waiter.Wait timeout, waiter.Result with
        | true, Error CompilationCancelled -> ()
        | completed, result -> failwithf "expected the waiter to be cancelled, got %b %A" completed result

        Assert.Equal(0, LibraryCompilationMemo.count memo)
        finish.Set()
        Assert.True(first.Wait timeout)
        first.Result |> Helpers.get |> ignore
        Assert.Equal(1, LibraryCompilationMemo.count memo)

        let later = LibraryMemoFixture.work QueryLimits.defaults

        LibraryMemoFixture.inQuery later (fun () ->
            LibraryCompilationMemo.obtain memo later ("fixture", "fixture") key LibraryMemoFixture.noStore (fun () ->
                failwith "a retained key must hit"))
        |> Helpers.get
        |> ignore

    // A hit replays the producer's work into the current request. When the request has
    // already spent part of its budget, the replay latches capacity at the same unit, limit and
    // observed total as recompiling would; the failure is the request's own and the retained
    // entry keeps serving requests that fit.
    [<Fact; Trait("Category", "Query")>]
    member _.``a replayed hit crosses request capacity exactly where recompiling would``() =
        let root = LibraryMemoFixture.create ()
        let app, library = LibraryMemoFixture.snapshots root

        let limits =
            { QueryLimits.defaults with
                MaxInferenceWork = 15 }

        let key =
            LibraryCompilationMemo.key
                app
                (LibraryMemoFixture.work limits)
                library
                (FfiBindgen.captureAuthorities (BuildRequest.ofProcess ()) limits app
                 |> Helpers.get)
                []

        let memo = LibraryCompilationMemo.create 4
        let mutable compilations = 0

        let charge (work: CompilationHost.CompilationWork) units =
            for _ in 1..units do
                work.Queries.CheckWork(work.Cancellation, "inference-work", work.Queries.Limits.MaxInferenceWork)

        // Each request first spends `prior` units of its own, then obtains the library, whose
        // compilation charges ten units.
        let request memo prior =
            let work = LibraryMemoFixture.work limits

            let result =
                LibraryMemoFixture.inQuery work (fun () ->
                    charge work prior

                    LibraryCompilationMemo.obtain
                        memo
                        work
                        ("fixture", "fixture")
                        key
                        LibraryMemoFixture.noStore
                        (fun () ->
                            compilations <- compilations + 1
                            charge work 10
                            Ok LibraryMemoFixture.product))

            result |> Result.map ignore, work.Queries.Statistics().RequestWork

        let produced, producedWork = request memo 0
        Assert.Equal(Ok(), produced)
        Assert.Equal<Map<string, int64>>(Map.ofList [ "inference-work", 10L ], producedWork)

        let hit, hitWork = request memo 0
        Assert.Equal(Ok(), hit)
        Assert.Equal<Map<string, int64>>(producedWork, hitWork)
        Assert.Equal(1, compilations)

        let crossed, crossedWork = request memo 10
        Assert.Equal(1, compilations)
        let recompiled, recompiledWork = request (LibraryCompilationMemo.create 0) 10
        Assert.Equal(2, compilations)

        match crossed, recompiled with
        | Error(CompilationCapacity replayed), Error(CompilationCapacity expected) ->
            Assert.Equal(expected, replayed)
            Assert.Equal("inference-work", replayed.Limit)
            Assert.Equal(15, replayed.Maximum)
            Assert.Equal(16L, replayed.Observed)
        | replayed, expected -> failwithf "expected equal capacity failures, got %A and %A" replayed expected

        Assert.Equal<Map<string, int64>>(recompiledWork, crossedWork)

        Assert.Equal(1, LibraryCompilationMemo.count memo)
        let after, _ = request memo 0
        Assert.Equal(Ok(), after)
        Assert.Equal(2, compilations)
