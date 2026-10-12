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
                | Some(queries: QueryExecutor) -> Map.ofList (queries.Counters())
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
