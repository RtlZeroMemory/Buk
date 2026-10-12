// What this file is:
// Body reuse through a retained compile context (PERF-IDENTITY-001 FRONT2, T4.7 d, R79).
// What it does:
// Runs the IncrementalParity comparator with workspace retention on and asserts how many bodies
// each step binds (`bodies-bound`) and replays (`bodies-replayed`): a one-body private edit of a
// multi-module package binds that body only, a revert binds it again, a whitespace-only edit
// before every body binds nothing, and a package whose bodies form a call chain thousands deep
// replays every body without nesting queries.
// Why and how:
// The comparator proves every retained build equals a clean build of the same tree; the counters
// prove the reuse is real (spec T4.7 acceptance, R10). Bodies are Internal queries evaluated in
// canonical order by one loop, so a deep call chain never deepens the query stack (R79).
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Semantics
open Xunit

module internal BodyReuseParity =
    /// Runs the comparator and returns each step's report with the retained request's counters,
    /// read when the step completes (a retained executor serves the next step too).
    let run pin steps =
        let counters = ResizeArray<Map<string, int64>>()

        let observe pin context output =
            let observation, queries = IncrementalParity.observe pin context output

            counters.Add(
                match queries with
                | Some(queries: QueryExecutor) ->
                    // Phase times ride along as `ms:<phase>` (whole milliseconds, for reports).
                    queries.Counters()
                    @ (queries.PhaseRecords()
                       |> List.map (fun phase -> "ms:" + phase.Name, int64 phase.InclusiveMilliseconds))
                    |> Map.ofList
                | None -> Map.empty
            )

            observation, queries

        let reports = IncrementalParity.runWith observe pin steps
        List.zip reports (List.ofSeq counters)

    let counter (_: IncrementalParity.StepReport, counters: Map<string, int64>) name =
        counters |> Map.tryFind name |> Option.defaultValue 0L

    let package (name: string) (files: (string * string) list) =
        let root = Helpers.testArtifactRoot name

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write
            "buk.toml"
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"

        for relative, text in files do
            write relative text

        { IncrementalParity.Pin.Name = name
          IncrementalParity.Pin.Root = root
          IncrementalParity.Pin.Manifest = Path.Combine(root, "buk.toml")
          IncrementalParity.Pin.Grant = None
          IncrementalParity.Pin.Run = Some { Arguments = [] } }

[<Trait("Slice", "driver"); Trait("Category", "BodyReuse")>]
type BodyReuseParityTests() =

    [<Fact>]
    member _.``a one-body private edit binds that body and replays the others``() =
        let pin =
            BodyReuseParity.package
                "body-reuse-fixture"
                [ "src/base.buk",
                  "module Fix.Base;\n\n"
                  + "internal func Scale(value: i32): i32 { return value * 2; }\n\n"
                  + "internal func Offset(value: i32): i32 { return value + 1; }\n\n"
                  + "internal func Same[T](value: T): T requires T: Copy { return value; }\n"
                  "src/main.buk",
                  "module Main;\n\nimport Fix.Use.{Compute};\n\nexport func Main(): i32 { return Compute(); }\n"
                  "src/use.buk",
                  "module Fix.Use;\n\nimport Fix.Base.{Offset, Scale, Same};\n\n"
                  + "internal func Compute(): i32 { return Scale(20) + Offset(1) + Same(0); }\n" ]

        let steps: IncrementalParity.Step list =
            [ { Name = "comment-in-first-body"
                Edits =
                  [ IncrementalParity.Replace(
                        "src/base.buk",
                        "{ return value * 2; }",
                        "{ /* moved */ return value * 2; }"
                    ) ]
                Regrant = false }
              { Name = "private-body-edit"
                Edits = [ IncrementalParity.Replace("src/base.buk", "return value + 1;", "return 1 + value;") ]
                Regrant = false }
              { Name = "revert"
                Edits = [ IncrementalParity.Revert ]
                Regrant = false } ]

        let reports = BodyReuseParity.run pin steps
        Assert.Equal(Some 42, (fst reports.Head).Retained.Run |> Option.map (fun (exit, _, _) -> exit))

        let bound =
            reports
            |> List.map (fun report -> (fst report).Step, BodyReuseParity.counter report "bodies-bound")

        let replayed =
            reports
            |> List.map (fun report -> (fst report).Step, BodyReuseParity.counter report "bodies-replayed")

        let total = BodyReuseParity.counter reports.Head "bodies-bound"
        Assert.True(total >= 5L, $"the initial build bound {total} bodies")
        // A comment in the first body moves every later body of the file: they replay.
        Assert.Equal(("comment-in-first-body", 1L), bound[1])
        Assert.Equal(("comment-in-first-body", total - 1L), replayed[1])
        Assert.Equal(("private-body-edit", 1L), bound[2])
        Assert.Equal(("private-body-edit", total - 1L), replayed[2])
        // The revert restores the initial snapshot, whose compilation the context still holds whole.
        Assert.Equal(("revert", 0L), bound[3])
        Assert.Equal(("revert", 0L), replayed[3])

    // DRIVER F5 / H2: a session's own products are keyed by its snapshot, so a second snapshot's
    // session on the same executor (a repair candidate, R97) never reads the first's diagnostics.
    [<Fact>]
    member _.``session products of two snapshots on one executor stay apart``() =
        let pin =
            BodyReuseParity.package
                "body-reuse-sessions"
                [ "src/main.buk", "module Main;\n\nexport func Main(): i32 { return Missing(); }\n" ]

        let request = Buk.Compiler.BuildRequest.ofProcess ()

        let session () =
            Buk.Compiler.PackageCompilation.createSessionWithPolicyMeasured
                request
                QueryLimits.defaults
                pin.Manifest
                true
            |> Helpers.get
            |> fst

        let first = session ()
        let broken = first.Diagnostics() |> Helpers.get
        Assert.NotEmpty broken

        File.WriteAllText(
            Path.Combine(pin.Root, "src", "main.buk"),
            "module Main;\n\nexport func Main(): i32 { return 42; }\n"
        )

        let fixedSnapshot = (session ()).Snapshot

        let second =
            Buk.Compiler.PackageCompilation.sessionFromSnapshot
                Buk.Compiler.LibraryCompilationMemo.shared
                request
                first.Queries
                fixedSnapshot

        Assert.Empty(second.Diagnostics() |> Helpers.get)
        Assert.Equal<Diagnostic list>(broken, first.Diagnostics() |> Helpers.get)

    // R74 (option b): a workspace's retained executor is keyed by its limits, so a product kept
    // under a large inference budget is never replayed under a smaller one: the smaller request
    // recomputes and reaches the capacity outcome of a clean build, and the large workspace keeps
    // its products.
    [<Fact>]
    member _.``a product kept under large limits is not replayed under smaller ones``() =
        let memo = Buk.Compiler.LibraryCompilationMemo.create 4
        Buk.Compiler.LibraryCompilationMemo.retainWorkspaces memo 4

        let large =
            { QueryLimits.defaults with
                MaxInferenceWork = 1000 }

        let small =
            { QueryLimits.defaults with
                MaxInferenceWork = 4 }

        let mutable computed = 0

        let body (queries: QueryExecutor) =
            queries.Evaluate(
                QueryKey.create<int> "Body:fixture/Main#0@text",
                Threading.CancellationToken.None,
                (fun () ->
                    computed <- computed + 1

                    queries.ChargeWork("inference-work", queries.Limits.MaxInferenceWork, 5L)
                    |> ignore

                    Ok 1),
                string >> ContentHash.ofString,
                QueryAccounting.Internal
            )
            : Result<int, QueryError<string>>

        let first, completeFirst =
            Buk.Compiler.LibraryCompilationMemo.workspaceQueries memo "build|fixture" large true

        Assert.Equal(Ok 1, body first)
        completeFirst true

        let smaller, completeSmaller =
            Buk.Compiler.LibraryCompilationMemo.workspaceQueries memo "build|fixture" small true

        Assert.False(obj.ReferenceEquals(first, smaller))

        match body smaller with
        | Error(QueryError.Capacity capacity) -> Assert.Equal("inference-work", capacity.Limit)
        | other -> failwithf "expected the clean build's capacity outcome, got %A" other

        Assert.Equal(2, computed)
        completeSmaller false

        let again, completeAgain =
            Buk.Compiler.LibraryCompilationMemo.workspaceQueries memo "build|fixture" large true

        Assert.True(obj.ReferenceEquals(first, again))
        Assert.Equal(Ok 1, body again)
        Assert.Equal(2, computed)
        completeAgain true

    [<Fact>]
    member _.``a call chain thousands of bodies deep replays without nesting queries``() =
        let depth = 3000
        let text = StringBuilder("module Main;\n\n")

        for index = 0 to depth - 1 do
            text.Append($"func Step{index}(value: i32): i32 {{ return Step{index + 1}(value) + 0; }}\n")
            |> ignore

        text.Append($"func Step{depth}(value: i32): i32 {{ return value; }}\n\n")
        |> ignore

        text.Append("export func Main(): i32 { return Step0(42); }\n") |> ignore

        let pin =
            BodyReuseParity.package "body-reuse-chain" [ "src/main.buk", text.ToString() ]

        let steps: IncrementalParity.Step list =
            [ { Name = "chain-body-edit"
                Edits =
                  [ IncrementalParity.Replace(
                        "src/main.buk",
                        $"return Step{depth / 2 + 1}(value) + 0;",
                        $"return Step{depth / 2 + 1}(value) - 0;"
                    ) ]
                Regrant = false } ]

        let reports = BodyReuseParity.run pin steps
        Assert.Equal(Some 42, (fst reports.Head).Retained.Run |> Option.map (fun (exit, _, _) -> exit))
        Assert.Equal(1L, BodyReuseParity.counter reports[1] "bodies-bound")
        Assert.Equal(int64 (depth + 1), BodyReuseParity.counter reports[1] "bodies-replayed")

[<Trait("Slice", "driver"); Trait("Category", "BodyReuseScale")>]
type BodyReuseScaleTests() =

    // Spec T4.7 acceptance: the 50k `scale` program's one-body private edit (its leaf constant)
    // binds exactly that body through a retained context (the compile host's route), replays every
    // other body, and the edited build equals a clean build.
    [<Fact>]
    member _.``a one-body private edit of the 50k program binds one body``() =
        let root = Helpers.testArtifactRoot "body-reuse-50k"
        let program = Path.Combine(root, "program")

        let exit, output =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromMinutes 5.0)
                [ BorrowMatrixTools.script "generate-scale.ps1"
                  "-Lines"
                  "50000"
                  "-Language"
                  "buk"
                  "-Seed"
                  "1"
                  "-Edits"
                  "1"
                  "-OutputDirectory"
                  program
                  "-StdRoot"
                  Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib") ]

        Assert.True((exit = 0), output)

        use description =
            System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(program, "scale.json")))

        let scale = description.RootElement
        let editPath = scale.GetProperty("editPath").GetString()
        let edit = scale.GetProperty("edits")[0]
        let before = File.ReadAllText(Path.Combine(program, editPath))

        let after =
            File.ReadAllText(Path.Combine(program, edit.GetProperty("replacement").GetString()))

        let manifest = Path.Combine(program, "buk.toml")
        let packages = Corpus.grantedPackages [ "Std.Kernel"; "Std.Platform" ]

        let pin: IncrementalParity.Pin =
            { Name = "body-reuse-50k"
              Root = root
              Manifest = manifest
              Grant =
                Some(fun () ->
                    Buk.Compiler.Service.grantResolvedAuthority manifest packages
                    |> Helpers.get
                    |> ignore)
              Run = Some { Arguments = [] } }

        let steps: IncrementalParity.Step list =
            [ { Name = "leaf-body-edit"
                Edits = [ IncrementalParity.Replace(editPath, before, after) ]
                Regrant = false } ]

        let reports = BodyReuseParity.run pin steps
        let functions = scale.GetProperty("functions").GetInt32()
        let edited = reports[1]

        Assert.Equal(
            Some(edit.GetProperty("expectedStdout").GetString()),
            (fst edited).Retained.Run |> Option.map (fun (_, text, _) -> text)
        )

        Assert.True(BodyReuseParity.counter reports.Head "bodies-bound" >= int64 functions)
        Assert.Equal(1L, BodyReuseParity.counter edited "bodies-bound")

        Assert.True(BodyReuseParity.counter edited "bodies-demanded" >= int64 functions)

        let timing (report: IncrementalParity.StepReport, counters: Map<string, int64>) =
            report.Step
            + ": "
            + (counters
               |> Seq.filter (fun pair -> pair.Key.StartsWith "ms:" || pair.Key.StartsWith "bodies-")
               |> Seq.map (fun pair -> $"{pair.Key}={pair.Value}")
               |> String.concat ",")

        // The phase times of each step, for the member's pricing record (indicative).
        File.WriteAllLines(Path.Combine(root, "body-reuse-50k-phases.txt"), List.map timing reports)

        // The first request also compiles the Std libraries from source (their bodies count too);
        // the edited request binds the root package only.
        Assert.Equal(
            BodyReuseParity.counter edited "bodies-demanded" - 1L,
            BodyReuseParity.counter edited "bodies-replayed"
        )
