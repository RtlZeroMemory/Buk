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
open Buk.Project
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
            |> Helpers.get

        NativeBuild.buildWithSessionMeasured
            (LibraryCompilationMemo.create 0)
            { Inspect = false }
            (Ok(rebuilt, linker))
            false
            (Path.Combine(Path.GetDirectoryName manifest, "out"))
            WorkMeasure.Measured
        // The failure's request executor (R29) is not under test here.
        |> Result.mapError fst

    // `text` followed by a comment that makes it exactly `length` characters long.
    let padded length (text: string) =
        let fill = length - text.Length - 3

        if fill < 0 then
            invalidArg (nameof length) "the text is longer than its padded length"

        text + " //" + String('x', fill)

    // collide-app depends on collide-lib. `shared` sits in both at the same relative path,
    // package-space base and content, but it is the app's third member and the library's second:
    // the app's `src/a.buk` and `src/b.buk` precede it, the library's padded `src/a.buk` alone.
    let colliding entry (sharedPath: string) (shared: string) (appA: string) (appB: string) =
        let root = Helpers.testArtifactRoot "compilation-driver-collide"

        write
            root
            "lib/buk.toml"
            "[package]
name = \"collide-lib\"
kind = \"library\"
root = \"src\"
"

        write
            root
            "lib/src/a.buk"
            (padded (appA.Length + appB.Length + 1) "module Lib; export func Forty(): i32 { return 40; }")

        write root ("lib/" + sharedPath) shared

        write
            root
            "app/buk.toml"
            $"[package]
name = \"collide-app\"
kind = \"executable\"
root = \"src\"
entry = \"{entry}\"
[dependencies]
lib = {{ path = \"../lib\" }}
"

        write root "app/src/a.buk" appA
        write root "app/src/b.buk" appB
        write root ("app/" + sharedPath) shared
        Path.Combine(root, "app", "buk.toml")

    // driver-trusted exports a trusted function; `app` (a library) calls it. Binding driver-trusted
    // needs the grant of the root that compiles it.
    let trusted (root: string) (app: string) =
        write root "trusted/buk.toml" "[package]\nname = \"driver-trusted\"\nkind = \"library\"\nroot = \"src\"\n"

        write
            root
            "trusted/src/trusted.buk"
            "module Driver.Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

        write
            root
            $"{app}/buk.toml"
            $"[package]\nname = \"{app}\"\nkind = \"library\"\nroot = \"src\"\n[dependencies]\ntrusted = {{ path = \"../trusted\" }}\n"

        write
            root
            $"{app}/src/main.buk"
            "module Driver.Reader; import Driver.Trusted.{Boundary}; export func Main(): i32 { return 1; }"

        Path.Combine(root, app, "buk.toml")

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
            |> List.filter (fun record -> record.Key.StartsWith("ParseFile:12:src/main.buk:", StringComparison.Ordinal))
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
            |> Helpers.get

        cancelled.Hir() |> Helpers.get |> ignore
        cancellation.Cancel()
        Assert.Equal(Error CompilationCancelled, cancelled.Mir() |> Result.map ignore)

        Assert.DoesNotContain(
            queries.Records(),
            fun record ->
                record.Key.StartsWith("MirGeneric:", StringComparison.Ordinal)
                && record.Disposition = Recomputed
        )

        // A later request on the same executor and snapshot reuses the completed phases and
        // computes the cancelled one.
        queries.BeginRequest()

        let resumed =
            PackageCompilation.sessionFromSnapshot
                (LibraryCompilationMemo.create 0)
                (BuildRequest.ofProcess ())
                queries
                template.Snapshot
            |> Helpers.get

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
            |> Helpers.get

        let first =
            match capped.TypecheckModule() with
            | Error(CompilationCapacity capacity) -> capacity
            | other -> failwithf "expected a capacity stop, got %A" other

        Assert.StartsWith("Bind:driver-app@", first.Key)
        queries.BeginRequest()

        match capped.TypecheckModule() with
        | Error(CompilationCapacity capacity) -> Assert.Equal(first, capacity)
        | other -> failwithf "expected the same capacity stop, got %A" other

        // Review r1 F4 (ruling R77): the retained key holds the full identity; the capacity text
        // shows its first 16 hex digits (decision DK1).
        let record =
            queries.Records()
            |> List.find (fun record -> record.Key.StartsWith(first.Key, StringComparison.Ordinal))

        Assert.Equal("Bind:driver-app@".Length + 16, first.Key.Length)
        Assert.Equal("Bind:driver-app@".Length + 64, record.Key.Length)
        Assert.Equal(CapacityRun, record.Disposition)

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
            | Error(Helpers.Diagnosed _ as failure) -> failwithf "expected a capacity stop, got %A" failure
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

    // Review r1 F1 (ruling R75): two packages of one build share a member file (same relative path,
    // package-space base and content) at different member indices; each keeps its own file identity.
    [<Theory>]
    [<InlineData("member")>]
    [<InlineData("entry")>]
    member _.``packages sharing a member file at different indices build like separate files``(shared: string) =
        let manifest =
            match shared with
            | "member" ->
                DriverFixture.colliding
                    "src/b.buk"
                    "src/z.buk"
                    "module Helper; internal func Two(): i32 { return 2; }"
                    "module Extra; internal func One(): i32 { return 1; }"
                    "module Main; import Lib.{Forty}; import Helper.{Two}; export func Main(): i32 { return Forty() + Two(); }"
            | _ ->
                DriverFixture.colliding
                    "src/m.buk"
                    "src/m.buk"
                    "module Probe; import Lib.{Forty}; export func Main(): i32 { return Forty() + 2; }"
                    "module Extra; internal func One(): i32 { return 1; }"
                    "module Other; internal func Three(): i32 { return 3; }"

        let artifact, _ = DriverFixture.build QueryLimits.defaults manifest |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // Decision QC1 (rulings R76, R79): the driver's own phase and file queries count toward no limit, so
    // capacity does not depend on how finely the compiler partitions its work. Limits far below the
    // driver's query count still build and serve diagnostics, as at the base.
    [<Theory>]
    [<InlineData("retained")>]
    [<InlineData("evaluations")>]
    member _.``driver queries count toward neither retained nor evaluation capacity``(limit: string) =
        let manifest = DriverFixture.create DriverFixture.valid

        let limits =
            match limit with
            | "retained" ->
                { QueryLimits.defaults with
                    MaxRetainedQueries = 8 }
            | _ ->
                { QueryLimits.defaults with
                    MaxEvaluations = 16 }

        let artifact, queries = DriverFixture.build limits manifest |> Helpers.get
        Assert.True(queries.Records().Length > 16, sprintf "%d records" (queries.Records().Length))
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let session, _ = DriverFixture.session (BuildRequest.ofProcess ()) limits manifest

        session.Diagnostics() |> Helpers.get |> Assert.Empty

    // Review r1 F3 (ruling R77): every driver input is in the phase keys. The same package on one
    // executor under two values of one input gets two keys and computes the phase twice.
    [<Theory>]
    [<InlineData("context")>]
    [<InlineData("policy")>]
    [<InlineData("profile")>]
    [<InlineData("target")>]
    [<InlineData("toolchain")>]
    [<InlineData("aggregate")>]
    [<InlineData("inspect")>]
    [<InlineData("instrumentation")>]
    member _.``each driver input separates the phase keys on one executor``(input: string) =
        let manifest = DriverFixture.create DriverFixture.valid

        let session, _ =
            DriverFixture.session (BuildRequest.ofProcess ()) QueryLimits.defaults manifest

        let product = session.Driver.Imports() |> Helpers.get
        let snapshot = session.Snapshot
        let queries = QueryExecutor()

        let other =
            Target.admittedTargets
            |> List.find (fun target -> target.Triple <> snapshot.Target.Triple)

        let driver changed =
            let changes name = changed && input = name

            let created =
                CompilationHost.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults
                |> Helpers.get

            let work =
                { created with
                    Queries = queries
                    BoundAggregateWork = changes "aggregate" }

            let inputs =
                DriverInputs.ofSnapshot work snapshot snapshot.Profile snapshot.ToolchainIdentity [ "root" ] (fun _ ->
                    Ok product)

            CompilationDriver(
                queries,
                CancellationToken.None,
                { inputs with
                    Context =
                        if changes "context" then
                            inputs.Context @ [ "other-scope" ]
                        else
                            inputs.Context
                    Policy =
                        if changes "policy" then
                            inputs.Policy + "-other"
                        else
                            inputs.Policy
                    LoaderProfile =
                        if changes "profile" then
                            inputs.LoaderProfile + "-other"
                        else
                            inputs.LoaderProfile
                    Instrumentation =
                        if changes "instrumentation" then
                            "poison-quarantine-v1"
                        else
                            inputs.Instrumentation
                    Target = if changes "target" then other else inputs.Target
                    ToolchainIdentity =
                        if changes "toolchain" then
                            inputs.ToolchainIdentity + "-other"
                        else
                            inputs.ToolchainIdentity },
                DriverRoute.consumer
            )

        let phase = if input = "inspect" then "Emit" else "Bind"

        for changed in [ false; true ] do
            let current = driver changed

            if input = "inspect" then
                current.Emitted(ExecutableShape, None, changed) |> Helpers.get |> ignore
            else
                current.Bound() |> Helpers.get |> ignore

        let records =
            queries.Records()
            |> List.filter (fun record -> record.Key.StartsWith(phase + ":driver-app@", StringComparison.Ordinal))

        Assert.Equal(2, records.Length)
        Assert.All(records, fun record -> Assert.Equal(Recomputed, record.Disposition))

    // Review r1 F5 (ruling R77): a session's Imports key binds the authority it captured, so an
    // executor kept across requests never serves imports prepared under a revoked grant.
    [<Fact; Trait("Category", "FFI")>]
    member _.``a session executor kept across a revoked grant prepares its imports again``() =
        let root = Helpers.testArtifactRoot "compilation-driver-authority"
        let manifest = DriverFixture.trusted root "driver-reader"

        let grant =
            Service.grantResolvedAuthority manifest [ "driver-trusted" ] |> Helpers.get

        let template, _ =
            DriverFixture.session (BuildRequest.ofProcess ()) QueryLimits.defaults manifest

        let queries = QueryExecutor()

        let opened () =
            PackageCompilation.sessionFromSnapshot
                (LibraryCompilationMemo.create 0)
                (BuildRequest.ofProcess ())
                queries
                template.Snapshot
            |> Helpers.get

        opened().TypecheckModule() |> Helpers.get |> Helpers.get |> ignore
        File.Delete grant
        queries.BeginRequest()

        match opened().TypecheckModule() with
        | Ok bound -> failwithf "a revoked grant still bound the trusted library: %A" (Result.map ignore bound)
        | Error failure -> Assert.Contains("PRJ032", sprintf "%A" failure)

        let imports =
            queries.Records()
            |> List.filter (fun record -> record.Key.StartsWith("Imports:driver-reader@", StringComparison.Ordinal))

        Assert.Equal(2, imports.Length)

    // EXPLAIN-BORROW-QUERY-001 acceptance 2 (BP-R167): `explain borrow` on a session executor kept
    // across a revoked grant re-checks the captured authority: the explanation that succeeded under
    // the grant is a PRJ032 source-rejection document once the grant is revoked, and equals the first
    // once re-granted.
    [<Fact; Trait("Category", "FFI"); Trait("Category", "ExplainBorrow")>]
    member _.``explain borrow on a session executor kept across a revoked grant re-checks authority``() =
        let root = Helpers.testArtifactRoot "compilation-driver-explain-authority"
        DriverFixture.trusted root "driver-reader" |> ignore

        DriverFixture.write
            root
            "explain-app/buk.toml"
            "[package]\nname = \"explain-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ntrusted = { path = \"../trusted\" }\n"

        DriverFixture.write
            root
            "explain-app/src/main.buk"
            "module Main; import Driver.Trusted.{Boundary}; view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value; }"

        let manifest = Path.Combine(root, "explain-app", "buk.toml")

        let grant () =
            Service.grantResolvedAuthority manifest [ "driver-trusted" ] |> Helpers.get

        let granted = grant ()

        let template, _ =
            DriverFixture.session (BuildRequest.ofProcess ()) QueryLimits.defaults manifest

        let queries = QueryExecutor()

        let explain () =
            queries.BeginRequest()

            PackageCompilation.sessionFromSnapshot
                (LibraryCompilationMemo.create 0)
                (BuildRequest.ofProcess ())
                queries
                template.Snapshot
            |> Result.bind (SemanticOperations.explainWithRepairs "borrow")
            |> Result.map (fun report -> Service.renderSemanticExplanation true report)

        let first = explain () |> Helpers.get
        Assert.True(first.Contains "SEM202", first)

        File.Delete granted

        // A driver failure is the source-rejection document of the one failure route (DIAG item 3,
        // BP-R100; compiler/services-tooling.md): it names PRJ032 and explains no borrow.
        match explain () with
        | Ok document ->
            Assert.Contains("PRJ032", document)
            Assert.DoesNotContain("SEM202", document)
        | Error failure -> failwithf "a revoked grant is a source-rejection document, not an error: %A" failure

        grant () |> ignore
        Assert.Equal(first, explain () |> Helpers.get)

    // Review r1 F3, H1 (ruling R77): one numeric-policy request compiles one library for two roots
    // whose captured authority differs. Each root binds it under its own grant, and the request's
    // mir-work attribution stays exact (the H1 symptom was an attribution invariant failure).
    [<Fact; Trait("Category", "FFI")>]
    member _.``one library compiled for two roots with different authority keeps attribution exact``() =
        let root = Helpers.testArtifactRoot "compilation-driver-h1"
        let granted = DriverFixture.trusted root "driver-granted"
        DriverFixture.trusted root "driver-ungranted" |> ignore

        for target in Target.admittedTargets do
            Service.grantResolvedAuthorityForTarget target.Triple granted [ "driver-trusted" ]
            |> Helpers.get
            |> ignore

        let report = Service.numericPolicy root true |> Helpers.get

        let passed (name: string) =
            report.Qualifications
            |> List.filter (fun qualification -> qualification.Manifest.Contains(name, StringComparison.Ordinal))
            |> List.map _.Passed

        Assert.Equal<bool list>([ true; true ], passed "driver-granted")
        Assert.Equal<bool list>([ false; false ], passed "driver-ungranted")

    // Ruling R79: the driver's internal nesting is bounded by construction, so the deepest
    // dependency graph the loader admits (MaxLoadDepth packages) builds at default query limits.
    [<Fact>]
    member _.``a dependency chain at the load depth limit builds at default query limits``() =
        let root = Helpers.testArtifactRoot "compilation-driver-chain"
        let libraries = QueryLimits.defaults.MaxLoadDepth - 1

        for index in 1..libraries do
            let dependency =
                if index = libraries then
                    ""
                else
                    $"[dependencies]\nnext = {{ path = \"../l{index + 1}\" }}\n"

            DriverFixture.write
                root
                $"l{index}/buk.toml"
                $"[package]\nname = \"chain-l{index}\"\nkind = \"library\"\nroot = \"src\"\n{dependency}"

            DriverFixture.write
                root
                $"l{index}/src/chain.buk"
                (if index = libraries then
                     $"module Chain.L{index}; export func V{index}(): i32 {{ return 42; }}"
                 else
                     $"module Chain.L{index}; import Chain.L{index + 1}.{{V{index + 1}}}; export func V{index}(): i32 {{ return V{index + 1}(); }}")

        DriverFixture.write
            root
            "app/buk.toml"
            "[package]\nname = \"chain-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nfirst = { path = \"../l1\" }\n"

        DriverFixture.write
            root
            "app/src/main.buk"
            "module Main; import Chain.L1.{V1}; export func Main(): i32 { return V1(); }"

        let artifact, _ =
            DriverFixture.build QueryLimits.defaults (Path.Combine(root, "app", "buk.toml"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // Ruling R82 (review r2 R1): the base wrapped the root compile in the demand-class query
    // SourceFreeCompilation and refused this two-package build at MaxRetainedQueries 2 and
    // MaxEvaluations 2 (Observed 3); without that wrapper it builds. Accepted under QC1.
    [<Theory>]
    [<InlineData("retained")>]
    [<InlineData("evaluations")>]
    member _.``a two-package build fits retained and evaluation limits the deleted root wrapper exceeded``
        (limit: string)
        =
        let manifest =
            DriverFixture.create
                "module Main; import Driver.Base.{Base}; export func Main(): i32 { return Base() + 2; }"

        File.WriteAllText(
            manifest,
            "[package]
name = \"driver-app\"
kind = \"executable\"
root = \"src\"
entry = \"src/main.buk\"
[dependencies]
base = { path = \"../base\" }
"
        )

        let limits =
            match limit with
            | "retained" ->
                { QueryLimits.defaults with
                    MaxRetainedQueries = 2 }
            | _ ->
                { QueryLimits.defaults with
                    MaxEvaluations = 2 }

        let artifact, _ = DriverFixture.build limits manifest |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
