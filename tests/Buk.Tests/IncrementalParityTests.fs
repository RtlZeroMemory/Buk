// What this file is:
// The incremental parity pins of PERF-IDENTITY-001 T4.1(b). `IncrementalParityTests` (corpus
// capacity/comparator tests), independent corpus/script classes, and `IncrementalParityScaleTests`
// (the 50k program, Category=IncrementalParityScale) are its xUnit classes.
// What it does:
// Runs the IncrementalParity comparator over bsum, twenty corpus packages, an application with
// an edited path library (closures, a defer, an exported generic), an inline three-module
// fixture and the 50k scaling program: each script inserts a comment and a new private function
// before the first declaration of the first file, edits one body (not the 50k program), and
// reverts; bsum also edits a private Std.Kernel body; the fixture runs the T4.7 edits (an
// exported signature, a declaration that shadows an import, a constant value, a generic body
// consumed by an instance in another module). The self-tests check that `differences` sees each
// field (exit, outputs, run, work, diagnostic position), that `run` fails, naming the step and
// fields, when the retained observation of a step is stale, and that a failed build still
// reports its request's work (ruling R29).
// Why and how:
// Before the query families exist every script must pass (no reuse yet can be wrong); later
// tasks keep it passing and add their own scripts and counter assertions through
// IncrementalParity. The corpus pins cover closures, defers, async, generic instances,
// multi-module packages, compile failures and Std consumers (the reason for each is beside it).
// The 50k program comes from tools/generate-scale.ps1 (the `scale` generator itself).
namespace Buk.Tests

open System
open System.IO
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Xunit

module internal IncrementalParityPins =
    open IncrementalParity

    let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    /// The inserted text of the first step: a comment line and a new private declaration.
    let inserted =
        "// incremental parity: inserted before the first declaration\n"
        + "func IncrementalParityInserted(): i32 { return 0; }\n"

    let insertStep manifest =
        { Name = "insert-before-first-declaration"
          Edits = [ InsertBeforeFirstDeclaration(firstFile manifest, inserted) ]
          Regrant = false }

    let revertStep =
        { Name = "revert"
          Edits = [ Revert ]
          Regrant = false }

    /// A corpus pin: the case, why it is pinned, and its body edit (file relative to the
    /// materialized package, exact-once anchor, replacement).
    type CorpusPin =
        { Case: string
          Reason: string
          File: string
          Before: string
          After: string }

    let corpus =
        [ { Case = "run/closure-environment/loop-closure-kept-across-iterations.buk"
            Reason = "closures (named from package offsets before T4.3)"
            File = "src/main.buk"
            Before = "[copy k] || k;"
            After = "[copy k] || k + 0;" }
          { Case = "run/closure-environment/async-loop-closure-across-await.buk"
            Reason = "a closure kept across await, Std.Runtime"
            File = "src/main.buk"
            Before = "[copy k] || k;"
            After = "[copy k] || k + 0;" }
          { Case = "run/closure-environment/a35-await-taken-callable-local.buk"
            Reason = "an async callable in a generic instance (Serve[C])"
            File = "src/main.buk"
            Before = "return k; };"
            After = "return k + 0; };" }
          { Case = "run/memory-safety/capture-demand-defer-nested-closure.buk"
            Reason = "a closure nested in a defer (nested names, ruling R7)"
            File = "src/main.buk"
            Before = "out = 7;"
            After = "out = 3 + 4;" }
          { Case = "run/generics/copy-bound-defer-read.buk"
            Reason = "a defer inside a generic instance; the edit adds a second defer"
            File = "src/main.buk"
            Before = "defer { let y = seen; }"
            After = "defer { let y = seen; }\n    defer { let w = seen; }" }
          { Case = "run/generics/copy-bound-closure-capture.buk"
            Reason = "a closure inside a generic instance"
            File = "src/main.buk"
            Before = "= || f(x);"
            After = "= || f(x) + 0;" }
          { Case = "run/generics/default-generic-conformance-instantiations.buk"
            Reason = "several instances of default generic conformance members, no dependencies"
            File = "src/main.buk"
            Before = "return crate.Total();"
            After = "return crate.Total() + 0;" }
          { Case = "run/callable-env-drop/async-list-storage.buk"
            Reason = "async, callable environments in a list, Std.Memory and Std.Runtime"
            File = "src/main.buk"
            Before = "let y = x + c;"
            After = "let y = c + x;" }
          { Case = "run/borrow-cleanup/published-generic"
            Reason = "multi-module package, a generic instance across modules, Std.Kernel and Std.Memory"
            File = "src/main.buk"
            Before = ".None => 0,"
            After = ".None => 1 - 1," }
          { Case = "run/modules-same-private-name"
            Reason = "four modules declaring equal private names (name identity)"
            File = "src/c.buk"
            Before = "return Value() * 2;"
            After = "return Value() + Value();" }
          { Case = "run/members-conformance-qualified-by-module"
            Reason = "four modules, conformances of one type in two modules"
            File = "src/b.buk"
            Before = "return self.v * 2;"
            After = "return self.v + self.v;" }
          { Case = "run/modules-cycle"
            Reason = "three modules in an import cycle"
            File = "src/odd.buk"
            Before = "if value == 0 { return false; }"
            After = "if 0 == value { return false; }" }
          { Case = "run/modules-dependency-same-name"
            Reason = "a package and Std (Kernel, Platform, Runtime) declaring one name"
            File = "src/clock.buk"
            Before = "return 42;"
            After = "return 40 + 2;" }
          { Case = "check/modules-alias-beside-conformed-type"
            Reason = "check mode, three modules, an alias beside a conformed type"
            File = "src/b.buk"
            Before = "Cell { value: 42 }"
            After = "Cell { value: 40 + 2 }" }
          { Case = "run/interpolation/expressions-and-escapes.buk"
            Reason = "Std consumer: formatting and interpolation"
            File = "src/main.buk"
            Before = "return left + right;"
            After = "return right + left;" }
          { Case = "run/io-lines/crlf-split-across-reads.buk"
            Reason = "Std.IO consumer reading standard input"
            File = "src/main.buk"
            Before =
              "buffer.AsPointer().Offset(index).Write(source.AsPointer().Offset(index).Read());\n            index += 1;"
            After =
              "buffer.AsPointer().Offset(index).Write(source.AsPointer().Offset(index).Read());\n            index = index + 1;" }
          { Case = "fail/borrow-fix-g6c/use-owner-stored-outer.buk"
            Reason = "compile failure with three diagnostics (SEM118, SEM120, SEM166)"
            File = "src/main.buk"
            Before = "return k.N;"
            After = "return k.N + 0;" }
          { Case = "fail/change-restore/mustdrop-restore-unmarked.buk"
            Reason = "compile failure with positioned diagnostics in two functions"
            File = "src/main.buk"
            Before = "return r.Value + 2;"
            After = "return r.Value + 1 + 1;" }
          { Case = "fail/let-patterns/tuple-at-end-of-file.buk"
            Reason = "six syntax diagnostics (parse positions)"
            File = "src/main.buk"
            Before = "let (a, true"
            After = "let (b, true" }
          { Case = "fail/modules-private-member"
            Reason = "compile-failing multi-module package"
            File = "src/counter.buk"
            Before = "return self.value + 1;"
            After = "return 1 + self.value;" } ]

    let corpusCases group : obj array seq =
        corpus
        |> Seq.indexed
        |> Seq.filter (fun (index, _) -> index % 10 = group)
        |> Seq.map (fun (_, pin) -> [| box pin.Case |])

    let corpusPin (case: string) =
        let pin = corpus |> List.find (fun pin -> pin.Case = case)
        let casePath = Path.Combine(Corpus.directory (), case)
        let header = Corpus.headerFile casePath

        let parsed =
            match Corpus.parse (File.ReadAllText header) with
            | Ok parsed -> parsed
            | Error problem -> failwithf "%s: %s" case problem

        let root = Helpers.testArtifactRoot "incremental-parity"
        let manifest = Corpus.writePackage root casePath parsed

        let pinned =
            { Name = case
              Root = root
              Manifest = manifest
              Grant = None
              Run =
                match parsed.Mode with
                | Corpus.Run -> Some { Arguments = [] }
                | Corpus.Fail
                | Corpus.Check -> None }

        pinned,
        parsed,
        [ insertStep manifest
          { Name = "body-edit"
            Edits = [ Replace(pin.File, pin.Before, pin.After) ]
            Regrant = false }
          revertStep ]

    // bsum and its Std closure are private copies (TrackedPackages), so a Std.Kernel edit touches
    // only this test's tree; the grant is issued again after each Std edit.
    let bsum () =
        let manifest = TrackedPackages.copy (repository ()) "dogfood/bsum"
        let directory = Path.GetDirectoryName manifest
        File.WriteAllText(Path.Combine(directory, "sales.csv"), "region,item,units\nnorth,widget,4\nsouth,gadget,7\n")

        let grant () =
            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

        let kernelFormat = "../../lib/Std.Kernel/src/format.buk"

        { Name = "dogfood/bsum"
          Root = Path.GetDirectoryName(Path.GetDirectoryName directory)
          Manifest = manifest
          Grant = Some grant
          Run = Some { Arguments = [ "sales.csv" ] } },
        [ insertStep manifest
          { Name = "private-body-edit"
            Edits =
              [ Replace(
                    "src/output.buk",
                    "return Larger(current, DecimalWidth(value));",
                    "return Larger(DecimalWidth(value), current);"
                ) ]
            Regrant = false }
          { Name = "std-kernel-private-edit"
            Edits =
              [ Replace(
                    kernelFormat,
                    "if width > length { padding = width - length; }",
                    "if length < width { padding = width - length + 7 - 7; }"
                ) ]
            Regrant = true }
          { revertStep with Regrant = true } ]

    /// The T4.7 fixture: three modules without dependencies; Main returns 42.
    let fixture () =
        let root = Helpers.testArtifactRoot "incremental-parity-t47"

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write
            "buk.toml"
            "[package]\nname = \"parity-fixture\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"

        write
            "src/base.buk"
            ("module Fix.Base;\n\n"
             + "internal const Limit: i32 = 20;\n\n"
             + "internal func Scale(value: i32): i32 { return value * 2; }\n\n"
             + "internal func Same[T](value: T): T requires T: Copy { return value; }\n")

        write
            "src/main.buk"
            "module Main;\n\nimport Fix.Use.{Compute};\n\nexport func Main(): i32 { return Compute(); }\n"

        write
            "src/use.buk"
            ("module Fix.Use;\n\n"
             + "import Fix.Base.{Limit, Scale, Same};\n\n"
             + "internal func Compute(): i32 { return Scale(Limit) + Same(2); }\n")

        let manifest = Path.Combine(root, "buk.toml")

        { Name = "t4.7-fixture"
          Root = root
          Manifest = manifest
          Grant = None
          Run = Some { Arguments = [] } }

    let t47Scripts =
        [ "signature-edit",
          [ { Name = "exported-signature-edit"
              Edits =
                [ Replace(
                      "src/base.buk",
                      "internal func Scale(value: i32): i32 { return value * 2; }",
                      "internal func Scale(value: i32, factor: i32): i32 { return value * factor; }"
                  ) ]
              Regrant = false }
            { Name = "caller-follows"
              Edits = [ Replace("src/use.buk", "Scale(Limit)", "Scale(Limit, 2)") ]
              Regrant = false }
            revertStep ]
          "declaration-shadows-import",
          [ { Name = "shadowing-declaration"
              Edits =
                [ Replace(
                      "src/use.buk",
                      "internal func Compute",
                      "func Scale(value: i32): i32 { return value; }\n\ninternal func Compute"
                  ) ]
              Regrant = false }
            revertStep ]
          "constant-value-change",
          [ { Name = "constant-value"
              Edits = [ Replace("src/base.buk", "Limit: i32 = 20;", "Limit: i32 = 19;") ]
              Regrant = false }
            revertStep ]
          "generic-body-change",
          [ { Name = "generic-body"
              Edits =
                [ Replace(
                      "src/base.buk",
                      "requires T: Copy { return value; }",
                      "requires T: Copy { let copy = value; return copy; }"
                  ) ]
              Regrant = false }
            revertStep ] ]

    /// An application over a two-file path library whose `.bki` carries closure and defer keys
    /// and an exported generic capsule; the script edits the library (review r1 F5).
    let library () =
        let root = Helpers.testArtifactRoot "incremental-parity-library"

        let write (relative: string) (text: string) =
            let path = Path.Combine(root, relative)
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, text)

        write "lib/buk.toml" "[package]\nname = \"parity-lib\"\nkind = \"library\"\nroot = \"src\"\n"

        write
            "lib/src/a.buk"
            ("module Par.A;\n\n"
             + "type Step = func(): i32;\n\n"
             + "export func Apply(value: i32): i32\n{\n"
             + "    let base = value;\n"
             + "    defer { let seen = base; }\n"
             + "    let step: Step = [copy value] || value + 1;\n"
             + "    return value + step();\n}\n")

        write
            "lib/src/b.buk"
            ("module Par.B;\n\n"
             + "export func Twice[T](x: T, f: scoped func(T): i32): i32 requires T: Copy\n{\n"
             + "    let g: scoped func(): i32 = || f(x);\n"
             + "    return g() + g();\n}\n")

        write
            "app/buk.toml"
            "[package]\nname = \"parity-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\npar = { path = \"../lib\" }\n"

        write
            "app/src/main.buk"
            ("module Main;\n\nimport Par.A.{Apply};\nimport Par.B.{Twice};\n\n"
             + "func Id(x: i32): i32 { return x; }\n\n"
             + "export func Main(): i32 { return Apply(10) + Twice(10, Id) + 1; }\n")

        let manifest = Path.Combine(root, "app", "buk.toml")

        { Name = "path-library"
          Root = root
          Manifest = manifest
          Grant = None
          Run = Some { Arguments = [] } },
        [ { Name = "library-insert-before-first-declaration"
            Edits = [ InsertBeforeFirstDeclaration("../lib/src/a.buk", inserted) ]
            Regrant = false }
          { Name = "library-generic-body-edit"
            Edits = [ Replace("../lib/src/b.buk", "return g() + g();", "return g() + g() + 0;") ]
            Regrant = false }
          revertStep ]

    let t47Cases group : obj array seq =
        t47Scripts
        |> Seq.indexed
        |> Seq.filter (fun (index, _) -> index % 4 = group)
        |> Seq.map (fun (_, (name, _)) -> [| box name |])

// Complete edit/retry/revert sequences stay with their existing comparator.
module internal IncrementalParityCases =
    let corpus (case: string) =
        let pin, parsed, steps = IncrementalParityPins.corpusPin case
        let reports = IncrementalParity.run pin steps
        Assert.Equal(4, reports.Length)
        // The pinned package meets its own header at the start, so the pin exercises what it was
        // chosen for: a run case runs with its exit code, a fail case fails, a check case builds.
        let initial = reports.Head.Retained

        match parsed.Mode with
        | Corpus.Run -> Assert.Equal(Some parsed.ExitCode, initial.Run |> Option.map (fun (exit, _, _) -> exit))
        | Corpus.Fail ->
            // It fails for the header's reasons: exactly the expected IDs (a multiset).
            use document = JsonDocument.Parse initial.Diagnostics

            let reported =
                document.RootElement.GetProperty("diagnostics").EnumerateArray()
                |> Seq.map (fun diagnostic -> diagnostic.GetProperty("id").GetString())
                |> Seq.sort
                |> Seq.toList

            Assert.Equal<string list>(parsed.Errors |> List.map _.Code |> List.sort, reported)
        | Corpus.Check -> Assert.Equal(0, initial.Exit)

    let script (script: string) =
        let steps = IncrementalParityPins.t47Scripts |> List.find (fst >> (=) script) |> snd
        let pin = IncrementalParityPins.fixture ()
        let reports = IncrementalParity.run pin steps
        Assert.Equal(Some 42, reports.Head.Retained.Run |> Option.map (fun (exit, _, _) -> exit))

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalParityTests() =

    [<Theory; InlineData(false, "inference-work"); InlineData(true, "inference-work"); InlineData(true, "mir-work")>]
    member _.``ordinary retained body edits match fresh capacity boundaries retry and recovery``
        (aggregate: bool, limit: string)
        =
        let measure =
            if aggregate then
                WorkMeasure.Aggregate
            else
                WorkMeasure.Measured

        let cheap = "return Use(1);"

        let expensive =
            "return Use("
            + ([ 1..12 ] |> List.fold (fun value _ -> "[" + value + "]") "1")
            + ");"

        let package suffix : IncrementalParity.Pin =
            let name = "capacity-body-" + suffix
            let root = Helpers.testArtifactRoot name
            Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(root, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
            )

            File.WriteAllText(
                Path.Combine(root, "src", "main.buk"),
                "module Main; func Stable(): i32 { return 22; } func Use[T](value: T): i32 { return 20; } func Value(): i32 { "
                + cheap
                + " } export func Main(): i32 { return Stable() + Value(); }"
            )

            { Name = name
              Root = root
              Manifest = Path.Combine(root, "buk.toml")
              Grant = None
              Run = Some { Arguments = [] } }

        let edit: IncrementalParity.Step =
            { Name = "expensive-body"
              Edits = [ IncrementalParity.Replace("src/main.buk", cheap, expensive) ]
              Regrant = false }

        let suffix = (if aggregate then "aggregate" else "measured") + "-" + limit

        let measured =
            IncrementalParity.runWithLimits
                QueryLimits.defaults
                measure
                (package (suffix + "-measure"))
                [ edit; IncrementalParityPins.revertStep ]

        let total (observation: IncrementalParity.Observation) =
            observation.Work |> List.find (fst >> (=) limit) |> snd

        let originalWork = total measured.Head.Retained
        let editedWork = total measured[1].Retained

        Assert.True(
            originalWork > 0L && editedWork > originalWork,
            $"actual work must grow: original={originalWork}, edited={editedWork}"
        )

        for maximum in [ originalWork - 1L; originalWork; editedWork - 1L; editedWork ] do
            let pin = package (suffix + "-" + string maximum)

            let limits =
                if limit = "mir-work" then
                    { QueryLimits.defaults with
                        MaxMirWork = int maximum }
                else
                    { QueryLimits.defaults with
                        MaxInferenceWork = int maximum }

            let outputs = Collections.Generic.List<(string * string) list>()
            let counters = Collections.Generic.List<Map<string, int64>>()

            let observe pin context output =
                let observation, queries =
                    IncrementalParity.observeWithLimits limits measure pin context output

                if observation.Capacity.IsSome then
                    let queries = queries.Value
                    let statistics = queries.Statistics()
                    Assert.True(queries.Retained)
                    Assert.Equal(0, statistics.CacheEntries)
                    Assert.Equal(0, statistics.StaleEntries)
                    Assert.Equal(0, statistics.RetainedBackingGenerations)
                    Assert.Equal(0, statistics.DependencyEdges)
                    Assert.Equal(0, statistics.ActiveObservations)
                    Assert.Empty(queries.Records())
                    Assert.Empty(LibraryCompilationMemo.retainedWorkspaces context.Memo)
                    Assert.Equal(observation.Capacity, statistics.LastCapacity)

                outputs.Add(
                    if Directory.Exists output then
                        NativeOutputParity.fileHashes "out" output |> Array.toList
                    else
                        []
                )

                counters.Add(
                    queries
                    |> Option.map (fun value -> value.Counters() |> Map.ofList)
                    |> Option.defaultValue Map.empty
                )

                observation, queries

            let steps =
                [ edit
                  { Name = "retry-refused-tree"
                    Edits = []
                    Regrant = false }
                  IncrementalParityPins.revertStep
                  { edit with
                      Name = "expensive-body-again" }
                  { Name = "recovery-body"
                    Edits = [ IncrementalParity.Replace("src/main.buk", expensive, cheap) ]
                    Regrant = false }
                  IncrementalParityPins.revertStep ]

            let reports =
                IncrementalParity.runWithMeasureAndLimits limits measure observe pin steps

            for index, report in reports |> List.indexed do
                let expensiveStep = index = 1 || index = 2 || index = 4
                let expectedWork = if expensiveStep then editedWork else originalWork

                if maximum < expectedWork then
                    Assert.Equal(4, report.Retained.Exit)

                    let capacity =
                        report.Retained.Capacity
                        |> Option.defaultWith (fun () -> failwith "lost typed capacity")

                    Assert.Equal(report.Clean.Capacity, Some capacity)
                    Assert.Equal(limit, capacity.Limit)
                    Assert.Equal(int maximum, capacity.Maximum)
                    Assert.Equal(maximum + 1L, capacity.Observed)
                    Assert.Equal(maximum + 1L, total report.Retained)
                    Assert.False(String.IsNullOrWhiteSpace capacity.Key)
                    Assert.DoesNotContain(pin.Root, capacity.Key)
                    use document = JsonDocument.Parse report.Retained.Diagnostics
                    Assert.Equal("capacity", document.RootElement.GetProperty("failure").GetString())
                    Assert.Equal(capacity.Limit, document.RootElement.GetProperty("limit").GetString())
                    Assert.Equal(capacity.Key, document.RootElement.GetProperty("key").GetString())
                    Assert.Equal(capacity.Maximum, document.RootElement.GetProperty("maximum").GetInt32())
                    Assert.Equal(capacity.Observed, document.RootElement.GetProperty("observed").GetInt64())

                    for changed in
                        [ { capacity with
                              Key = capacity.Key + "-stale" }
                          { capacity with Limit = "stale-work" }
                          { capacity with
                              Maximum = capacity.Maximum + 1 }
                          { capacity with
                              Observed = capacity.Observed + 1L } ] do
                        let stale =
                            { report.Retained with
                                Capacity = Some changed }

                        Assert.Contains(
                            IncrementalParity.differences stale report.Clean,
                            fun field -> field.StartsWith("capacity:", StringComparison.Ordinal)
                        )

                    Assert.Empty(report.Retained.Files)
                    Assert.Equal(None, report.Retained.Run)
                    // A refusal publishes nothing into the retained output directory.
                    if index > 0 then
                        Assert.Equal<(string * string) list>(outputs[index - 1], outputs[index])
                else
                    Assert.Equal(0, report.Retained.Exit)
                    Assert.Equal(None, report.Retained.Capacity)
                    Assert.Equal(expectedWork, total report.Retained)
                    Assert.Equal(Some(42, "", ""), report.Retained.Run)
                    Assert.NotEmpty(report.Retained.Files)

                    if aggregate then
                        Assert.Contains(report.Retained.Work, fun (limit, amount) -> limit = "mir-work" && amount > 0L)
                    else
                        Assert.DoesNotContain(
                            report.Retained.Work,
                            fun (limit, _) -> limit = "mir-work" || limit = "verify-work"
                        )

            if maximum >= originalWork && maximum < editedWork then
                Assert.Equal(maximum + 1L, total reports[1].Retained)
                Assert.True(total reports[1].Retained <= editedWork)
                // Crossing on the final unit has the full count, but still publishes nothing.
                if maximum < editedWork - 1L then
                    Assert.True(total reports[1].Retained < editedWork)

                Assert.Equal<IncrementalParity.Observation>(reports.Head.Retained, reports[3].Retained)
                Assert.Equal<IncrementalParity.Observation>(reports.Head.Retained, reports[5].Retained)
                Assert.Equal<IncrementalParity.Observation>(reports[1].Retained, reports[2].Retained)
                Assert.Equal<IncrementalParity.Observation>(reports[1].Retained, reports[4].Retained)

                Assert.True(
                    counters[1] |> Map.tryFind "bodies-replayed" |> Option.defaultValue 0L > 0L,
                    "the edit must reach a retained ordinary body before refusing"
                )

            File.WriteAllText(
                Path.Combine(pin.Root, "capacity-matrix.json"),
                JsonSerializer.Serialize(
                    reports
                    |> List.map (fun report ->
                        {| step = report.Step
                           exit = report.Retained.Exit
                           key = report.Retained.Capacity |> Option.map _.Key |> Option.defaultValue ""
                           limit = report.Retained.Capacity |> Option.map _.Limit |> Option.defaultValue ""
                           maximum = report.Retained.Capacity |> Option.map _.Maximum |> Option.defaultValue 0
                           observed = report.Retained.Capacity |> Option.map _.Observed |> Option.defaultValue 0L
                           originalWork = originalWork
                           editedWork = editedWork
                           work = report.Retained.Work |})
                )
            )

    // `run` itself must fail when a step's retained observation is stale: here the retained
    // build of the second step returns the first step's observation.
    [<Fact>]
    member _.``run fails naming the step when a retained observation is stale``() =
        let pin = IncrementalParityPins.fixture ()

        let observed =
            Collections.Generic.List<IncrementalParity.Observation * Buk.Semantics.QueryExecutor option>()

        let stale pin context output =
            let fresh = IncrementalParity.observe pin context output
            observed.Add fresh
            // Calls: 0 initial, 1 first step, 2 second step (served the first step's result).
            if observed.Count = 3 then observed[1] else fresh

        let steps: IncrementalParity.Step list =
            [ { Name = "limit-19"
                Edits = [ IncrementalParity.Replace("src/base.buk", "Limit: i32 = 20;", "Limit: i32 = 19;") ]
                Regrant = false }
              { Name = "limit-18"
                Edits = [ IncrementalParity.Replace("src/base.buk", "Limit: i32 = 19;", "Limit: i32 = 18;") ]
                Regrant = false } ]

        let problem =
            Assert.ThrowsAny<exn>(fun () -> IncrementalParity.runWith stale pin steps |> ignore)

        Assert.Contains("step limit-18", problem.Message)
        Assert.Contains("files:", problem.Message)
        Assert.Contains("run:", problem.Message)
        Assert.DoesNotContain("step limit-19", problem.Message)

    // The oracle must see a stale retained result: an observation of one tree compared with a
    // clean build of an edited tree differs in exactly the fields the edit changes.
    [<Fact>]
    member _.``the comparator detects a stale retained result``() =
        let pin = IncrementalParityPins.fixture ()

        let fresh name =
            { IncrementalParity.Memo = LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity
              IncrementalParity.Store = Path.Combine(pin.Root, "parity", name, "store") }

        let observeWithQueries name =
            IncrementalParity.observe pin (fresh name) (Path.Combine(pin.Root, "parity", name, "out"))

        let observe name = observeWithQueries name |> fst

        let edit before after =
            let path = Path.Combine(pin.Root, "src", "base.buk")
            let text = File.ReadAllText path
            Assert.Contains(before, text)
            File.WriteAllText(path, text.Replace(before, after))

        let original = observe "original"
        Assert.Contains(original.Work, fun (limit, amount) -> limit = "inference-work" && amount > 0L)
        Assert.Empty(IncrementalParity.differences original (observe "again"))

        // A different value: object, executable and run differ.
        edit "Limit: i32 = 20;" "Limit: i32 = 19;"
        let changed = observe "changed"
        let found = IncrementalParity.differences original changed |> String.concat "\n"
        Assert.Contains("files:", found)
        Assert.Contains("run:", found)
        Assert.DoesNotContain("exit:", found)

        // More reachable code: the work totals differ too.
        edit
            "internal func Scale(value: i32): i32 { return value * 2; }"
            ("internal func Extra(value: i32): i32 { var total = 0; var index = 0; while index < value { total = total + index; index = index + 1; } return total; }\n\n"
             + "internal func Scale(value: i32): i32 { return value * 2 + Extra(0); }")

        let grown = observe "grown"
        Assert.Contains("work:", IncrementalParity.differences changed grown |> String.concat "\n")

        // A compile failure against a success: exit and diagnostics.
        edit "return value * 2 + Extra(0);" "return value * true;"
        let failed, failedQueries = observeWithQueries "failed"
        // A failed build still reports its request's executor and work (ruling R29).
        Assert.True(failedQueries.IsSome, "a failed build lost its request's QueryExecutor")
        Assert.Contains(failed.Work, fun (limit, amount) -> limit = "inference-work" && amount > 0L)
        Assert.Contains("exit:", IncrementalParity.differences grown failed |> String.concat "\n")
        // The same error one line lower: only its position differs.
        edit "{ return value * true; }" "{\n    return value * true;\n}"
        let shifted = observe "shifted"
        let found = IncrementalParity.differences failed shifted |> String.concat "\n"
        Assert.Contains("diagnostic", found)

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity01Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 0

    [<Theory; MemberData(nameof IncrementalCorpusParity01Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity02Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 1

    [<Theory; MemberData(nameof IncrementalCorpusParity02Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity03Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 2

    [<Theory; MemberData(nameof IncrementalCorpusParity03Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity04Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 3

    [<Theory; MemberData(nameof IncrementalCorpusParity04Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity05Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 4

    [<Theory; MemberData(nameof IncrementalCorpusParity05Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity06Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 5

    [<Theory; MemberData(nameof IncrementalCorpusParity06Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity07Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 6

    [<Theory; MemberData(nameof IncrementalCorpusParity07Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity08Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 7

    [<Theory; MemberData(nameof IncrementalCorpusParity08Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity09Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 8

    [<Theory; MemberData(nameof IncrementalCorpusParity09Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalCorpusParity10Tests() =
    static member Cases: obj array seq = IncrementalParityPins.corpusCases 9

    [<Theory; MemberData(nameof IncrementalCorpusParity10Tests.Cases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        IncrementalParityCases.corpus case

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalSignatureParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 0

    [<Theory; MemberData(nameof IncrementalSignatureParityTests.Cases)>]
    member _.``a T4.7 edit script's incremental builds equal clean builds``(script: string) =
        IncrementalParityCases.script script

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalShadowParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 1

    [<Theory; MemberData(nameof IncrementalShadowParityTests.Cases)>]
    member _.``a T4.7 edit script's incremental builds equal clean builds``(script: string) =
        IncrementalParityCases.script script

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalConstantParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 2

    [<Theory; MemberData(nameof IncrementalConstantParityTests.Cases)>]
    member _.``a T4.7 edit script's incremental builds equal clean builds``(script: string) =
        IncrementalParityCases.script script

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalGenericParityTests() =
    static member Cases: obj array seq = IncrementalParityPins.t47Cases 3

    [<Theory; MemberData(nameof IncrementalGenericParityTests.Cases)>]
    member _.``a T4.7 edit script's incremental builds equal clean builds``(script: string) =
        IncrementalParityCases.script script

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalBsumParityTests() =
    [<Fact; Trait("Category", "Dogfood")>]
    member _.``bsum's incremental builds equal clean builds, a Std.Kernel edit included``() =
        let pin, steps = IncrementalParityPins.bsum ()
        let reports = IncrementalParity.run pin steps
        Assert.Equal(5, reports.Length)
        // The program runs and reports its table at every step.
        for report in reports do
            Assert.Equal(Some 0, report.Retained.Run |> Option.map (fun (exit, _, _) -> exit))

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalLibraryParityTests() =
    [<Fact>]
    member _.``an edited path library's incremental builds equal clean builds``() =
        let pin, steps = IncrementalParityPins.library ()
        let reports = IncrementalParity.run pin steps
        Assert.Equal(Some 42, reports.Head.Retained.Run |> Option.map (fun (exit, _, _) -> exit))
        // The library's interface is published and compared at every step.
        Assert.Contains(
            reports.Head.Retained.Files,
            fun (name, _) -> name.EndsWith("parity-lib.bki#payload", StringComparison.Ordinal)
        )

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParityScale")>]
type IncrementalParityScaleTests() =

    // The 50k program of the `scale` workload (seed 1), generated by tools/generate-scale.ps1
    // itself: insert a comment and a private function before the first declaration of its first
    // module (shifting every later offset and dense ID of the program), then revert (ruling of
    // review r1 F2). Every built program also meets scale.json's exit and stdout.
    [<Fact>]
    member _.``the 50k program's incremental builds equal clean builds``() =
        let root = Helpers.testArtifactRoot "incremental-parity-50k"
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
                  Path.Combine(IncrementalParityPins.repository (), "lib") ]

        Assert.True((exit = 0), output)

        use description =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(program, "scale.json")))

        let scale = description.RootElement
        let manifest = Path.Combine(program, "buk.toml")

        let packages = Corpus.grantedPackages [ "Std.Kernel"; "Std.Platform" ]

        let pin: IncrementalParity.Pin =
            { Name = "scale-50k"
              Root = root
              Manifest = manifest
              Grant = Some(fun () -> Service.grantResolvedAuthority manifest packages |> Helpers.get |> ignore)
              Run = Some { Arguments = [] } }

        let reports =
            IncrementalParity.run pin [ IncrementalParityPins.insertStep manifest; IncrementalParityPins.revertStep ]

        let expect (report: IncrementalParity.StepReport) (element: JsonElement) =
            let exit = element.GetProperty("expectedExit").GetInt32()
            let stdout = element.GetProperty("expectedStdout").GetString()

            match report.Retained.Run with
            | Some(actual, text, _) ->
                Assert.Equal(exit, actual)
                Assert.Equal(stdout, text)
            | None -> failwithf "%s did not run" report.Step

        for report in reports do
            expect report scale
