// What this file is:
// The complete-output golden of `explain borrow` (EXPLAIN-BORROW-QUERY-001, BORROW-WITNESS-001 T3.6).
// What it does:
// Renders every pinned program's borrow explanation (the semantic document as JSON and as text) and
// compares it byte for byte with its committed golden under tests/fixtures/explain-borrow.
// Why and how:
// The member spec is golden-first: the output of both former routes was captured at b1656283d
// before the route moved onto the verifier's own witnesses; the deleted text route's goldens went
// with it, and every delta of the remaining document is listed in the member's matrix. Paths are normalized to `<case>`; nothing else is rewritten. `BUK_EXPLAIN_GOLDEN=write`
// rewrites the goldens from the current compiler (capture only; the comparison is the test).
namespace Buk.Tests

open System
open System.IO
open Buk.Compiler
open Xunit

module ExplainBorrowGolden =
    let goldenDirectory () =
        Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "tests", "fixtures", "explain-borrow")

    let private writeFiles (root: string) (files: (string * string) list) =
        for relative, text in files do
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

    let private manifest name kind (dependencies: string) =
        $"[package]\nname = \"{name}\"\nkind = \"{kind}\"\nroot = \"src\"\n"
        + (if kind = "executable" then
               "entry = \"src/main.buk\"\n"
           else
               "")
        + dependencies

    /// One pinned program: its id, and a function that writes it and returns its manifest path and
    /// the temporary directory that holds the whole fixture (normalized to `<case>`).
    type Fixture =
        { Id: string
          Create: unit -> string * string }

    let private single id source =
        { Id = id
          Create =
            fun () ->
                let root = Helpers.tempSourcePackage source
                Path.Combine(root, "buk.toml"), root }

    let private kernel id source =
        { Id = id
          Create =
            fun () ->
                let app = Helpers.tempKernelSourcePackage source
                Path.Combine(app, "buk.toml"), Path.GetDirectoryName app }

    let private files id (manifestPath: string) (packageFiles: (string * string) list) =
        { Id = id
          Create =
            fun () ->
                let root = Helpers.testArtifactRoot ("explain-golden-" + id)
                writeFiles root packageFiles
                Path.Combine(root, manifestPath), root }

    // A borrow whose backing a later `Reset` invalidates while it is still used (a SEM202
    // borrow conflict found by the boundary solver, not by the binder).
    let private prelude =
        "view struct TestView { Value: i32; } struct Cell { Value: i32; } func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; }"

    let private conflict =
        "var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value;"

    let fixtures: Fixture list =
        [ single "accepted-plain" "module Main; export func Main(): i32 { return 42; }"
          single
              "accepted-relations"
              "module Main; struct Cell { Value: i32; } func Lend(values: Span[Cell]): Span[Cell] { return values.Prefix(1); } export func Main(): i32 { return 42; }"
          single "one-conflict" ("module Main; " + prelude + " export func Main(): i32 { " + conflict + " }")
          single
              "two-conflicts-one-function"
              ("module Main; "
               + prelude
               + " export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); var other = Cell { Value: 1 }; let held = Borrow(other); Reset(change other); return borrowed.Value + held.Value; }")
          single
              "two-functions"
              ("module Main; "
               + prelude
               + " func First(): i32 { "
               + conflict
               + " } func Second(): i32 { var other = Cell { Value: 1 }; let held = Borrow(other); Reset(change other); return held.Value; } export func Main(): i32 { return First() + Second(); }")
          single
              "generic-reachable"
              "module Main; view struct TestView { Value: i32; } struct Cell[T] { Value: i32; Item: T; } func Borrow[T](source: Cell[T]): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset[T](change source: Cell[T]) [invalidated_by(source, reset(source))] { source.Value = 42; } func Use[T](take item: T): i32 { var cell = Cell[T] { Value: 0, Item: item }; let borrowed = Borrow[T](cell); Reset[T](change cell); return borrowed.Value; } export func Main(): i32 { return Use[i32](1); }"
          // The interface default `G1.Get` at the generic-head conformance's own `Crate[T]` is a
          // materialized application no body targets (MirVerifierTests' reachable-subset fixture):
          // the build never verifies it, while an all-applications traversal does.
          single
              "unreachable-application"
              ("module Main; "
               + prelude
               + " struct Crate[T] { item: T; } interface G1 { func Get(self): i32 { "
               + conflict
               + " } } conform[T] Crate[T] to G1; export func Main(): i32 { let c = Crate[i32] { item: 1 }; return c.Get(); }")
          single
              "defer"
              ("module Main; "
               + prelude
               + " export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); { defer { Reset(change cell); } } return borrowed.Value; }")
          single "earlier-stage-rejection" "module Main; export func Main(): i32 { return true; }"
          kernel
              "kernel-closure"
              "module Main;\nstruct Holder { S: MutableSpan[i32]; }\nfunc W(s: MutableSpan[i32]) { unsafe \"index 0 is within the span\" { s.AsPointer().Offset(0).Write(42); } }\nexport func Main(): i32 {\n    var a: [i32; 1] = [0; 1];\n    var h = Holder { S: a.AsMutableSpan() };\n    let s = match true { true => h.S, false => h.S, };\n    let writer: func() = || W(s);\n    W(s);\n    writer();\n    return a[0];\n}\n"
          kernel
              "kernel-accepted"
              "module Main;\nexport func Main(): i32 {\n    var a: [i32; 1] = [42; 1];\n    let s = a.AsMutableSpan();\n    return a[0];\n}\n"
          files
              "composite"
              "buk.toml"
              [ "buk.toml", manifest "composite" "executable" ""
                "src/main.buk",
                "module Main;\nimport Parts.Bad.{Touch};\nexport func Main(): i32\n{\n    return Touch();\n}\n"
                "src/bad.buk",
                "module Parts.Bad;\n\n"
                + prelude
                + "\n\ninternal func Touch(): i32 { "
                + conflict
                + " }\n" ]
          files
              "source-dependency"
              "app/buk.toml"
              [ "lib/buk.toml", manifest "dep" "library" ""
                "lib/src/lib.buk", "module Dep.Api;\n\nexport func Seven(): i32 { return 7; }\n"
                "app/buk.toml", manifest "app" "executable" "[dependencies]\ndep = { path = \"../lib\" }\n"
                "app/src/main.buk",
                "module Main;\nimport Dep.Api.{Seven};\n"
                + prelude
                + "\nexport func Main(): i32 { "
                + conflict
                + " }\n" ] ]

    let private normalize (root: string) (text: string) =
        let forward = root.Replace('\\', '/')
        let escaped = root.Replace("\\", "\\\\")

        text.Replace("\r\n", "\n").Replace(escaped, "<case>").Replace(root, "<case>").Replace(forward, "<case>")

    /// Every rendering of one fixture's explanation, by golden file name: `explain` produces the
    /// report from the fixture's manifest (a fresh request, or a session that built first).
    let renderingsWith explain (fixture: Fixture) =
        let manifestPath, root = fixture.Create()
        let report = explain manifestPath

        let document json =
            match report with
            // The snapshot identity hashes the package's location, so it is normalized too.
            | Ok report ->
                (Service.renderSemanticExplanation json report).Replace(report.SnapshotIdentity, "<snapshot>")
            | Error failure -> $"failure: %A{failure}\n"

        [ fixture.Id + ".json", document true; fixture.Id + ".txt", document false ]
        |> List.map (fun (name, text) -> name, normalize root text)

    /// The fresh request's renderings (the goldens).
    let renderings fixture =
        renderingsWith (Service.semanticExplanation "borrow") fixture

    /// The renderings of `explain borrow` on one retained session after that session built
    /// the program's instantiated MIR (acceptance 1: build then explain).
    let renderingsAfterBuild fixture =
        renderingsWith
            (fun manifestPath ->
                PackageCompilation.createSession manifestPath
                |> Result.bind (fun (session, _) ->
                    session.InstantiatedMir() |> ignore
                    SemanticOperations.explainWithRepairs "borrow" session))
            fixture

[<Trait("Slice", "borrow"); Trait("Category", "ExplainBorrowGolden")>]
type ExplainBorrowGoldenTests() =
    static member Fixtures: obj array seq =
        ExplainBorrowGolden.fixtures |> Seq.map (fun fixture -> [| box fixture.Id |])

    [<Theory; MemberData(nameof ExplainBorrowGoldenTests.Fixtures)>]
    member _.``explain borrow matches its complete-output golden``(id: string) =
        let fixture =
            ExplainBorrowGolden.fixtures |> List.find (fun fixture -> fixture.Id = id)

        let directory = ExplainBorrowGolden.goldenDirectory ()
        let write = Environment.GetEnvironmentVariable "BUK_EXPLAIN_GOLDEN" = "write"

        for name, actual in ExplainBorrowGolden.renderings fixture do
            let path = Path.Combine(directory, name)

            if write then
                Directory.CreateDirectory directory |> ignore
                File.WriteAllText(path, actual)
            else
                Assert.True(File.Exists path, $"missing golden {name}")
                Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), actual)

    [<Theory; MemberData(nameof ExplainBorrowGoldenTests.Fixtures)>]
    member _.``explain borrow after a build in the same session matches the fresh golden``(id: string) =
        // EXPLAIN-BORROW-QUERY-001 acceptance 1: build-then-explain on one retained session renders
        // the same complete document as a fresh explanation.
        let fixture =
            ExplainBorrowGolden.fixtures |> List.find (fun fixture -> fixture.Id = id)

        let directory = ExplainBorrowGolden.goldenDirectory ()

        for name, actual in ExplainBorrowGolden.renderingsAfterBuild fixture do
            Assert.Equal(File.ReadAllText(Path.Combine(directory, name)).Replace("\r\n", "\n"), actual)

/// EXPLAIN E13 pricing (BORROW-CLOSEOUT-002 C9, census row residual/explain-e13-pricing): fresh
/// `explain borrow` versus explain after a build on one retained session, on the same route
/// (`createSession` then `explainWithRepairs`), interleaved per round. Each round times the fresh
/// request (session creation and explanation), then the build (session creation and instantiated
/// MIR) and the explanation after it, with the current thread's managed allocations of each step.
/// Without BUK_E13_ROUNDS one round runs as a smoke check of the route (documents equal); the
/// gate measurement (`roadmap/assessments/borrow-closeout-002/members/c9-e13.ps1`) sets the round
/// count and BUK_E13_OUT, the JSON sample it writes. Timings are indicative unless the machine is
/// quiet; the test asserts only that both routes render the same document.
[<Trait("Slice", "borrow"); Trait("Category", "ExplainBorrowGolden")>]
type ExplainPricingTests() =
    let measured action =
        let allocated = GC.GetAllocatedBytesForCurrentThread()
        let started = Diagnostics.Stopwatch.GetTimestamp()
        let value = action ()
        let milliseconds = Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds
        value, milliseconds, GC.GetAllocatedBytesForCurrentThread() - allocated

    let document (report: Result<SemanticExplanationReportV1, _>) =
        match report with
        | Ok report ->
            (Service.renderSemanticExplanation true report).Replace(report.SnapshotIdentity, "<snapshot>")
        | Error failure -> $"failure: %A{failure}"

    [<Fact>]
    member _.``explain borrow pricing fresh versus build then explain``() =
        let rounds =
            match Environment.GetEnvironmentVariable "BUK_E13_ROUNDS" with
            | null
            | "" -> 1
            | value -> int value

        let workloads =
            [ "kernel-closure"; "composite"; "two-functions"; "generic-reachable" ]
            |> List.map (fun id -> ExplainBorrowGolden.fixtures |> List.find (fun fixture -> fixture.Id = id))

        let samples = ResizeArray<string>()

        for fixture in workloads do
            let manifestPath, _ = fixture.Create()

            let explainFresh () =
                PackageCompilation.createSession manifestPath
                |> Result.bind (fun (session, _) -> SemanticOperations.explainWithRepairs "borrow" session)

            // One untimed warm-up of each route, so the JIT is not priced.
            explainFresh () |> ignore

            PackageCompilation.createSession manifestPath
            |> Result.map (fun (session, _) ->
                session.InstantiatedMir() |> ignore
                SemanticOperations.explainWithRepairs "borrow" session)
            |> ignore

            for round in 1..rounds do
                let fresh, freshMs, freshBytes = measured explainFresh

                let session, buildMs, buildBytes =
                    measured (fun () ->
                        PackageCompilation.createSession manifestPath
                        |> Result.map (fun (session, _) ->
                            session.InstantiatedMir() |> ignore
                            session))

                let afterBuild, explainMs, explainBytes =
                    measured (fun () ->
                        session |> Result.bind (SemanticOperations.explainWithRepairs "borrow"))

                Assert.Equal(document fresh, document afterBuild)

                samples.Add(
                    $"{{\"workload\":\"{fixture.Id}\",\"round\":{round},\"freshMs\":{freshMs:F3},\"freshBytes\":{freshBytes},\"buildMs\":{buildMs:F3},\"buildBytes\":{buildBytes},\"explainAfterBuildMs\":{explainMs:F3},\"explainAfterBuildBytes\":{explainBytes}}}"
                )

        match Environment.GetEnvironmentVariable "BUK_E13_OUT" with
        | null
        | "" -> ()
        | path ->
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath path)) |> ignore

            File.WriteAllText(
                path,
                "{\"schemaVersion\":\"buk.c9-e13.v1\",\"rounds\":"
                + string rounds
                + ",\"processorCount\":"
                + string Environment.ProcessorCount
                + ",\"samples\":[\n"
                + String.Join(",\n", samples)
                + "\n]}\n"
            )
