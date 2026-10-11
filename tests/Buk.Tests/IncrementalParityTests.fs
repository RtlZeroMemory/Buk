// What this file is:
// The incremental parity pins of PERF-IDENTITY-001 T4.1(b). `IncrementalParityTests` (corpus
// pins, bsum, the T4.7 scripts and the comparator self-tests) and `IncrementalParityScaleTests`
// (the 50k program, Category=IncrementalParityScale) are its xUnit classes.
// What it does:
// Runs the IncrementalParity comparator over bsum, twenty corpus packages, an inline
// three-module fixture and the 50k scaling program: each script inserts a comment and a new
// private function before the first declaration of the package's first file, edits one body,
// and reverts; bsum also edits a private Std.Kernel body; the fixture runs the T4.7 edits (an
// exported signature, a declaration that shadows an import, a constant value, a generic body
// consumed by an instance in another module). Self-tests prove the oracle detects a stale
// retained result: a different exit, object, run or work total, and different diagnostics.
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

    let corpusCases () : obj array seq =
        corpus |> Seq.map (fun pin -> [| box pin.Case |])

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

    let t47Cases () : obj array seq =
        t47Scripts |> Seq.map (fun (name, _) -> [| box name |])

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParity")>]
type IncrementalParityTests() =
    static member CorpusCases: obj array seq = IncrementalParityPins.corpusCases ()
    static member T47Cases: obj array seq = IncrementalParityPins.t47Cases ()

    [<Theory; MemberData(nameof IncrementalParityTests.CorpusCases)>]
    member _.``a corpus package's incremental builds equal clean builds``(case: string) =
        let pin, parsed, steps = IncrementalParityPins.corpusPin case
        let reports = IncrementalParity.run pin steps
        Assert.Equal(4, reports.Length)
        // The pinned package meets its own header at the start, so the pin exercises what it was
        // chosen for: a run case runs with its exit code, a fail case fails, a check case builds.
        let initial = reports.Head.Retained

        match parsed.Mode with
        | Corpus.Run -> Assert.Equal(Some parsed.ExitCode, initial.Run |> Option.map (fun (exit, _, _) -> exit))
        | Corpus.Fail -> Assert.NotEqual(0, initial.Exit)
        | Corpus.Check -> Assert.Equal(0, initial.Exit)

    [<Fact; Trait("Category", "Dogfood")>]
    member _.``bsum's incremental builds equal clean builds, a Std.Kernel edit included``() =
        let pin, steps = IncrementalParityPins.bsum ()
        let reports = IncrementalParity.run pin steps
        Assert.Equal(5, reports.Length)
        // The program runs and reports its table at every step.
        for report in reports do
            Assert.Equal(Some 0, report.Retained.Run |> Option.map (fun (exit, _, _) -> exit))

    [<Theory; MemberData(nameof IncrementalParityTests.T47Cases)>]
    member _.``a T4.7 edit script's incremental builds equal clean builds``(script: string) =
        let steps = IncrementalParityPins.t47Scripts |> List.find (fst >> (=) script) |> snd
        let pin = IncrementalParityPins.fixture ()
        let reports = IncrementalParity.run pin steps
        Assert.Equal(Some 42, reports.Head.Retained.Run |> Option.map (fun (exit, _, _) -> exit))

    // The oracle must see a stale retained result: an observation of one tree compared with a
    // clean build of an edited tree differs in exactly the fields the edit changes.
    [<Fact>]
    member _.``the comparator detects a stale retained result``() =
        let pin = IncrementalParityPins.fixture ()

        let fresh name =
            { IncrementalParity.Memo = LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity
              IncrementalParity.Store = Path.Combine(pin.Root, "parity", name, "store") }

        let observe name =
            IncrementalParity.observe pin (fresh name) (Path.Combine(pin.Root, "parity", name, "out"))
            |> fst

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
        let failed = observe "failed"
        Assert.Contains("exit:", IncrementalParity.differences grown failed |> String.concat "\n")
        // The same error one line lower: only its position differs.
        edit "{ return value * true; }" "{\n    return value * true;\n}"
        let shifted = observe "shifted"
        let found = IncrementalParity.differences failed shifted |> String.concat "\n"
        Assert.Contains("diagnostic", found)

[<Trait("Slice", "driver"); Trait("Category", "IncrementalParityScale")>]
type IncrementalParityScaleTests() =

    // The 50k program of the `scale` workload (seed 1, one edit variant), generated by
    // tools/generate-scale.ps1 itself: the generator's own one-module edit, then revert (the
    // insert step runs on the smaller pins: with it the pin took 5 min 14 s of one test thread at
    // base, over the about-3-minute budget). Every built program also meets scale.json's exit and
    // stdout.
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
        let editPath = scale.GetProperty("editPath").GetString()
        let edit = scale.GetProperty("edits")[0]
        let manifest = Path.Combine(program, "buk.toml")

        let packages = Corpus.grantedPackages [ "Std.Kernel"; "Std.Platform" ]

        let pin: IncrementalParity.Pin =
            { Name = "scale-50k"
              Root = root
              Manifest = manifest
              Grant = Some(fun () -> Service.grantResolvedAuthority manifest packages |> Helpers.get |> ignore)
              Run = Some { Arguments = [] } }

        let generatorEdit: IncrementalParity.Step =
            { Name = "generator-edit-1"
              Edits =
                [ IncrementalParity.Write(
                      editPath,
                      File.ReadAllText(Path.Combine(program, edit.GetProperty("replacement").GetString()))
                  ) ]
              Regrant = false }

        let reports =
            IncrementalParity.run pin [ generatorEdit; IncrementalParityPins.revertStep ]

        let expect (report: IncrementalParity.StepReport) (element: JsonElement) =
            let exit = element.GetProperty("expectedExit").GetInt32()
            let stdout = element.GetProperty("expectedStdout").GetString()

            match report.Retained.Run with
            | Some(actual, text, _) ->
                Assert.Equal(exit, actual)
                Assert.Equal(stdout, text)
            | None -> failwithf "%s did not run" report.Step

        expect reports[0] scale
        expect reports[1] edit
        expect reports[2] scale
