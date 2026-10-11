// What this file is:
// Tests of the one package driver (PERF-IDENTITY-001 T4.7 item 6). `CompilationDriverTests` is one xUnit
// class.
// What it does:
// Demands a package's phases through a semantic session and a native build and checks that both routes
// demand the same driver phase queries, that a build parses its root once, that outer cancellation and
// capacity outcomes are never cached while inner source rejections are, and that a capacity crossing
// names a driver key without a machine path (decision DK1) in a library compile and in a root.
// Why and how:
// Each case builds a private app -> mid -> base workspace (leaf and dependent library routes) and reads
// the executor's query and phase records; builds use a disabled library memo so every library compiles.
namespace Buk.Tests

open System
open System.IO
open System.Text.RegularExpressions
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module private DriverFixture =
    let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    // driver-app -> driver-mid -> driver-base: a root, a dependent library and a leaf library.
    let create (main: string) =
        let root = Helpers.testArtifactRoot "compilation-driver"
        write root "base/buk.toml" "[package]\nname = \"driver-base\"\nkind = \"library\"\nroot = \"src\"\n"

        write
            root
            "base/src/base.buk"
            "module Driver.Base; func Keep[T](value: T): T requires T: Copy { return value; } export func Base(): i32 { return Keep(Keep(40)); }"

        write
            root
            "mid/buk.toml"
            "[package]\nname = \"driver-mid\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\nbase = { path = \"../base\" }\n"

        write
            root
            "mid/src/mid.buk"
            "module Driver.Mid; import Driver.Base.{Base}; export func Mid(): i32 { return Base() + 2; }"

        write
            root
            "app/buk.toml"
            "[package]\nname = \"driver-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmid = { path = \"../mid\" }\n"

        write root "app/src/main.buk" main
        Path.Combine(root, "app", "buk.toml")

    // A root without dependencies (the workspace's libraries stay on disk, unused).
    let rootOnly (main: string) =
        let manifest = create main

        File.WriteAllText(
            manifest,
            "[package]\nname = \"driver-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        manifest

    // A root whose binding infers more than one unit of work.
    let generic =
        "module Main; func Keep[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Keep(Keep(42)); }"

    let valid =
        "module Main; import Driver.Mid.{Mid}; export func Main(): i32 { return Mid(); }"

    // The driver's phase queries; the session alone wraps its file parses in ParsePackage.
    let phases =
        [ "Imports"
          "Bind"
          "Program"
          "HirLower"
          "VerifyHir"
          "MirGeneric"
          "InstantiateMir"
          "SpecializeMir"
          "PrimitiveMir"
          "CodegenReadyMir"
          "CodegenUnit" ]

    let phaseOf (key: string) =
        match key.IndexOf ':' with
        | -1 -> key
        | index -> key.Substring(0, index)

    let session request limits manifest =
        let session, linker =
            PackageCompilation.createSessionWithPolicyMeasured request limits manifest true
            |> Helpers.get

        session, linker

    // A build of the session's snapshot on a fresh executor with `limits` and a disabled memo.
    let build limits manifest =
        let session, linker =
            session (BuildRequest.ofProcess ()) QueryLimits.defaults manifest

        let rebuilt =
            PackageCompilation.sessionFromSnapshot
                (LibraryCompilationMemo.create 0)
                (BuildRequest.ofProcess ())
                (QueryExecutor(limits, measure = true))
                session.Snapshot

        NativeBuild.buildWithSessionMeasured
            (LibraryCompilationMemo.create 0)
            { Inspect = false }
            (Ok(rebuilt, linker))
            false
            (Path.Combine(Path.GetDirectoryName manifest, "out"))
            true

    // A driver key names no machine path: no backslash, drive letter or absolute path.
    let assertNoMachinePath (key: string) =
        Assert.DoesNotContain("\\", key)
        Assert.False(Regex.IsMatch(key, "[A-Za-z]:[\\\\/]"), key)
        Assert.False(key.Contains(":/", StringComparison.Ordinal), key)

[<Trait("Slice", "driver")>]
[<Trait("Category", "Driver")>]
type CompilationDriverTests() =
    [<Fact>]
    member _.``session and build demand the same driver phases``() =
        let manifest = DriverFixture.create DriverFixture.valid

        let session, _ =
            DriverFixture.session (BuildRequest.ofProcess ()) QueryLimits.defaults manifest

        session.Diagnostics() |> Helpers.get |> Assert.Empty
        session.VerifiedCodegenUnit() |> Helpers.get |> ignore

        let sessionPhases =
            session.Queries.Records()
            |> List.map (_.Key >> DriverFixture.phaseOf)
            |> Set.ofList

        let _, queries = DriverFixture.build QueryLimits.defaults manifest |> Helpers.get
        let buildRecords = queries.Records()

        let buildPhases =
            buildRecords |> List.map (_.Key >> DriverFixture.phaseOf) |> Set.ofList

        for phase in "ParseFile" :: DriverFixture.phases do
            Assert.Contains(phase, sessionPhases)
            Assert.Contains(phase, buildPhases)

        // Only the session checks the package-wide syntax capacity (R21); only a build emits.
        Assert.Contains("ParsePackage", sessionPhases)
        Assert.DoesNotContain("ParsePackage", buildPhases)
        Assert.Contains("Emit", buildPhases)

        // The root and both libraries bind through the driver under DK1 keys.
        for package in [ "driver-app"; "driver-mid"; "driver-base" ] do
            Assert.Contains(
                buildRecords,
                fun record -> record.Key.StartsWith($"Bind:{package}@", StringComparison.Ordinal)
            )

        for record in buildRecords do
            if List.contains (DriverFixture.phaseOf record.Key) DriverFixture.phases then
                DriverFixture.assertNoMachinePath record.Key

    [<Fact>]
    member _.``a build parses its root once and selects imports from that tree``() =
        let manifest = DriverFixture.create DriverFixture.valid
        let _, queries = DriverFixture.build QueryLimits.defaults manifest |> Helpers.get
        let phases = queries.PhaseRecords()

        let calls name =
            phases |> List.filter (fun phase -> phase.Name = name) |> List.sumBy _.CallCount

        // The root's import selection reads the driver's parsed tree: no second parse.
        Assert.Equal(0L, calls "import-parse")
        // One consumer parse each for the dependent library and the root.
        Assert.Equal(2L, calls "sf-parse")
        Assert.Equal(1L, calls "leaf-parse")

        Assert.Single(
            queries.Records()
            |> List.filter (fun record -> record.Key.StartsWith("ParseFile:src/main.buk:", StringComparison.Ordinal))
        )
        |> ignore

    [<Fact>]
    member _.``outer cancellation is never cached and a later request recomputes the phase``() =
        let manifest = DriverFixture.create DriverFixture.valid

        let template, _ =
            DriverFixture.session (BuildRequest.ofProcess ()) QueryLimits.defaults manifest

        let queries = QueryExecutor()
        use cancellation = new CancellationTokenSource()

        let cancelled =
            PackageCompilation.sessionFromSnapshot
                (LibraryCompilationMemo.create 0)
                (BuildRequest.withCancellation cancellation.Token (BuildRequest.ofProcess ()))
                queries
                template.Snapshot

        cancelled.Hir() |> Helpers.get |> ignore
        cancellation.Cancel()
        Assert.Equal(Error CompilationCancelled, cancelled.Mir() |> Result.map ignore)

        Assert.DoesNotContain(
            queries.Records(),
            fun record ->
                record.Key.StartsWith("MirGeneric:", StringComparison.Ordinal)
                && record.Disposition = Recomputed
        )

        Assert.True((cancelled.Driver.ReuseFacts()).IsNone)

        // A later request on the same executor and snapshot reuses the completed phases and
        // computes the cancelled one.
        queries.BeginRequest()

        let resumed =
            PackageCompilation.sessionFromSnapshot
                (LibraryCompilationMemo.create 0)
                (BuildRequest.ofProcess ())
                queries
                template.Snapshot

        resumed.Mir() |> Helpers.get |> ignore
        let records = queries.Records()

        let dispositions phase =
            records
            |> List.filter (fun record -> record.Key.StartsWith(phase + ":driver-app@", StringComparison.Ordinal))
            |> List.map _.Disposition
            |> List.distinct

        // A record keeps its key's last disposition: the retained HIR is a hit, the transitions
        // the cancelled request never ran are computed now.
        Assert.Equal<CacheDisposition list>([ Hit ], dispositions "VerifyHir")
        Assert.Equal<CacheDisposition list>([ Recomputed ], dispositions "InstantiateMir")
        Assert.Equal<CacheDisposition list>([ Recomputed ], dispositions "CodegenReadyMir")

    [<Fact>]
    member _.``capacity is never cached and an inner source rejection is``() =
        let manifest =
            DriverFixture.create
                "module Main; import Driver.Mid.{Mid}; export func Main(): i32 { return Mid() + true; }"

        let session, _ =
            DriverFixture.session (BuildRequest.ofProcess ()) QueryLimits.defaults manifest

        let diagnostics = session.Diagnostics() |> Helpers.get
        Assert.NotEmpty diagnostics
        let executed = session.Queries.Statistics().ExecutedQueries
        session.Queries.BeginRequest()
        Assert.Equal<Diagnostic list>(diagnostics, session.Diagnostics() |> Helpers.get)
        Assert.Equal(executed, session.Queries.Statistics().ExecutedQueries)

        // A binding stopped by its inference budget leaves no product; a later request with the
        // same executor binds again and stops again at the same crossing.
        let limited =
            { QueryLimits.defaults with
                MaxInferenceWork = 1 }

        let rootOnly = DriverFixture.rootOnly DriverFixture.generic

        let template, _ =
            DriverFixture.session (BuildRequest.ofProcess ()) QueryLimits.defaults rootOnly

        let queries = QueryExecutor(limited)

        let capped =
            PackageCompilation.sessionFromSnapshot
                (LibraryCompilationMemo.create 0)
                (BuildRequest.ofProcess ())
                queries
                template.Snapshot

        let first =
            match capped.TypecheckModule() with
            | Error(CompilationCapacity capacity) -> capacity
            | other -> failwithf "expected a capacity stop, got %A" other

        Assert.StartsWith("Bind:driver-app@", first.Key)
        queries.BeginRequest()

        match capped.TypecheckModule() with
        | Error(CompilationCapacity capacity) -> Assert.Equal(first, capacity)
        | other -> failwithf "expected the same capacity stop, got %A" other

        Assert.Equal(CapacityRun, (queries.Records() |> List.find (fun record -> record.Key = first.Key)).Disposition)

    [<Fact>]
    member _.``a capacity crossing names a driver key without a machine path in libraries and roots``() =
        let manifest = DriverFixture.create DriverFixture.valid

        // The leaf library binds first and crosses the inference budget there.
        let library =
            match
                DriverFixture.build
                    { QueryLimits.defaults with
                        MaxInferenceWork = 1 }
                    manifest
            with
            | Error(PackageDiagnostics _ as failure)
            | Error(UserDiagnostics _ as failure) -> failwithf "expected a capacity stop, got %A" failure
            | Error(CompilationCapacity capacity) -> capacity
            | other -> failwithf "expected a capacity stop, got %A" other

        Assert.StartsWith("Bind:driver-base@", library.Key)
        DriverFixture.assertNoMachinePath library.Key

        // A root without dependencies crosses it in its own binding.
        let rootOnly = DriverFixture.rootOnly DriverFixture.generic

        let root =
            match
                DriverFixture.build
                    { QueryLimits.defaults with
                        MaxInferenceWork = 1 }
                    rootOnly
            with
            | Error(CompilationCapacity capacity) -> capacity
            | other -> failwithf "expected a capacity stop, got %A" other

        Assert.StartsWith("Bind:driver-app@", root.Key)
        DriverFixture.assertNoMachinePath root.Key
