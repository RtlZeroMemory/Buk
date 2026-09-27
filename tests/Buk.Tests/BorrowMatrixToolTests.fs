// What this file is:
// The tests of the borrow-matrix tooling (BORROW-MATRIX-001): the self-test of
// tools/generate-borrow-matrix.ps1 and tools/borrow-matrix.ps1 (part 1), and the S3 sample of the
// matrix with its in-process engine (part 2).
// What it does:
// `BorrowMatrixToolTests` runs the generator twice with one seed and once with another in child pwsh
// processes, and checks that one seed reproduces every file byte for byte, that another seed changes
// the pairwise and the sample selections, that every case states its coordinates and expected
// verdict, that only the closure-argument cases declare the one function the model rejects, that a
// fully fixed slice: selection writes exactly its one case, that the triples selection places a row
// for every admissible C x K x W cell, and that a sample holds exactly its distinct rows. It also runs
// the runner's compiler-free self-test (header grammar, verdict classes, twin comparison, base seed,
// classify, and the store's headers).
// `BorrowMatrixSampleTests` is the S3 gate of the matrix: borrow-matrix.ps1 `plan` writes the S3
// sample (the pairwise set of a fixed seed, 100 programs of the full product seeded by the base
// commit, and the fixed core: the store's known-hole programs and every hand-written regression
// outside audit/), `BorrowMatrixEngine` builds and runs every case in-process, each compile within
// the plan's case limit, and `classify` fails the test on an internal error (a compile over the
// limit is one), wrong code, a tool error or a stale known-failure mark.
// Why and how:
// From the command line a case costs a bukc process start, JIT and the re-verification of Std.Kernel
// (about seven seconds of thread time), in-process about one, so the gate builds in-process, as the
// corpus runner does. The engine only builds, runs and records: it writes each case's outcome in the
// format of the runner's worker, and borrow-matrix.ps1 stays the one owner of the case format, the
// plan, the case limit, the oracle and the classes. A generated case needs no F# change. A compile
// over the limit cannot be stopped in-process; the engine abandons its thread and fails the case,
// so one hanging compile never holds the suite. BUK_BORROW_MATRIX_BASE fixes
// the base commit (validate sets it to the candidate's base), so every sample is reproducible from
// its base commit.
// tests/borrow-matrix/README.md is the format reference.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open System.Threading.Tasks
open Buk.Compiler
open Buk.Semantics
open Xunit
open Xunit.Abstractions

// BorrowMatrixTools owns the child pwsh processes of the matrix tools.
module internal BorrowMatrixTools =
    let root = Helpers.repositoryRoot AppContext.BaseDirectory

    /// Runs a pwsh script in the repository; returns its exit code and its output. A child that
    /// does not exit within `limit` is killed and fails the test instead of stalling the run.
    let pwsh (limit: TimeSpan) (arguments: string list) =
        let start =
            ProcessStartInfo("pwsh", [ "-NoProfile"; "-NonInteractive"; "-File" ] @ arguments)

        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
        start.UseShellExecute <- false
        start.WorkingDirectory <- root
        use child = Process.Start start
        let output = child.StandardOutput.ReadToEndAsync()
        let errors = child.StandardError.ReadToEndAsync()

        if not (child.WaitForExit limit) then
            child.Kill true
            failwithf "pwsh %A did not exit within %O" arguments limit

        child.ExitCode, output.Result + errors.Result

    let script name = Path.Combine(root, "tools", name)

// BorrowMatrixEngine builds and runs the cases of a planned run in-process and writes each one's
// outcome.json in the format of borrow-matrix.ps1's worker; it judges nothing.
module internal BorrowMatrixEngine =
    /// One case of plan.json: its directory, the manifest the plan wrote (None when the plan
    /// already wrote the case's tool-error outcome) and its lib/ dependencies.
    type PlannedCase =
        { Id: string
          Directory: string
          Manifest: string option
          Dependencies: string list }

    /// A planned run: the time limit of one case's compile (the runner's caseSeconds), the number
    /// of timed-out compiles after which the engine builds no further case (stopAfterTimeouts) and
    /// its cases.
    type Plan =
        { CaseLimit: TimeSpan
          StopAfterTimeouts: int
          Cases: PlannedCase list }

    let readPlan (runDirectory: string) =
        use document =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(runDirectory, "plan.json")))

        { CaseLimit = TimeSpan.FromSeconds(document.RootElement.GetProperty("caseSeconds").GetInt32() |> float)
          StopAfterTimeouts = document.RootElement.GetProperty("stopAfterTimeouts").GetInt32()
          Cases =
            [ for case in document.RootElement.GetProperty("cases").EnumerateArray() ->
                  let manifest = case.GetProperty "manifest"

                  { Id = case.GetProperty("id").GetString()
                    Directory = case.GetProperty("directory").GetString()
                    Manifest =
                      if manifest.ValueKind = JsonValueKind.Null then
                          None
                      else
                          Some(manifest.GetString())
                    Dependencies =
                      [ for dependency in case.GetProperty("deps").EnumerateArray() -> dependency.GetString() ] } ] }

    let private text (value: string) : JsonNode = JsonValue.Create value
    let private number (value: int) : JsonNode = JsonValue.Create value

    let private outcome
        kind
        (compilerExit: int option)
        (runExit: JsonNode)
        (diagnostics: JsonNode list)
        failure
        stdout
        =
        let node = JsonObject()
        node["kind"] <- text kind
        node["bukcExit"] <- (compilerExit |> Option.map number |> Option.toObj)
        node["runExit"] <- runExit
        node["diagnostics"] <- JsonArray(Array.ofList diagnostics)
        node["failure"] <- (failure |> Option.map text |> Option.toObj)
        node["stdout"] <- (stdout |> Option.map text |> Option.toObj)
        node["explain"] <- null
        node["seconds"] <- null
        node

    let private failed kind (compilerExit: int option) (failure: string) =
        outcome kind compilerExit null [] (Some failure) None

    // A diagnostic as the worker records it; positions are relative to the case directory.
    let private diagnosticNode directory sources (diagnostic: Diagnostic) : JsonNode =
        let node = JsonObject()
        node["id"] <- text diagnostic.Id

        node["position"] <-
            match Corpus.position directory sources diagnostic with
            | Some(file, line, column) ->
                let position = JsonObject()
                position["path"] <- text file
                position["line"] <- number line
                position["column"] <- number column
                position
            | None -> null

        node["message"] <- text diagnostic.Message

        node["related"] <-
            JsonArray(
                [| for related in diagnostic.Related ->
                       let item = JsonObject()
                       item["position"] <- null
                       item["label"] <- text related.Label
                       item :> JsonNode |]
            )

        node["notes"] <- JsonArray([| for note in diagnostic.Notes -> text note |])
        node

    // The text by which the command line reports a failure of the compiler rather than of the program,
    // matched like the runner matches the command line's output: ignoring case, anywhere in a diagnostic.
    let private internalText =
        Regex("internal compiler error|infrastructure:", RegexOptions.IgnoreCase)

    let private isInternal (diagnostic: Diagnostic) =
        match diagnostic.Category with
        | Infrastructure
        | Invariant -> true
        | Syntax
        | Semantic
        | Project
        | Unsupported ->
            diagnostic.Message :: diagnostic.Notes
            @ (diagnostic.Related |> List.map _.Label)
            |> List.exists internalText.IsMatch

    // A diagnostics result: rejected, unless a diagnostic reports a failure of the compiler, or the
    // build still names an authority grant (PRJ032) the engine did not issue, which leaves the case
    // unjudged: a tool error, as on the command line.
    let private rejected directory sources compilerExit (diagnostics: Diagnostic list) =
        match
            diagnostics |> List.tryFind isInternal,
            diagnostics |> List.tryFind (fun diagnostic -> diagnostic.Id = "PRJ032")
        with
        | Some diagnostic, _ -> failed "internal" compilerExit $"{diagnostic.Id} {diagnostic.Message}"
        | None, Some grant ->
            failed "tool-error" compilerExit $"the build names a grant the engine did not issue: {grant.Message}"
        | None, None when diagnostics.IsEmpty -> failed "internal" compilerExit "the build failed without a diagnostic"
        | None, None ->
            outcome "rejected" compilerExit null (diagnostics |> List.map (diagnosticNode directory sources)) None None

    /// The outcome of a failed build, with the command line's exit code (Program.exitCode): a
    /// failure of the compiler is internal; diagnostics are a rejection unless `rejected` says
    /// otherwise. `sources` gives the root package's sources for diagnostic positions.
    let judgeFailure directory (sources: unit -> DiagnosticSource list) failure =
        let compilerExit = Some(Program.exitCode failure)

        match failure with
        | UserDiagnostics diagnostics -> rejected directory (sources ()) compilerExit diagnostics
        | PackageDiagnostics(packageSources, diagnostics) -> rejected directory packageSources compilerExit diagnostics
        | InfrastructureFailure message -> failed "internal" compilerExit $"infrastructure: {message}"
        | CompilationCancelled -> failed "internal" compilerExit "the compilation was cancelled"
        | CompilationCapacity capacity -> failed "internal" compilerExit $"compilation capacity: %A{capacity}"
        | CompilerInvariantFailure message -> failed "internal" compilerExit $"internal compiler error: {message}"

    // Runs an accepted case's executable; a run over the corpus runner's time limit is a timeout.
    let private runExecutable directory (artifact: BuildArtifact) =
        try
            let exitCode, stdout, _ = Corpus.execute artifact.ExecutablePath directory
            outcome "accepted" (Some 0) (number exitCode) [] None (Some stdout)
        with error when error.Message.Contains("did not exit within", StringComparison.Ordinal) ->
            outcome "accepted" (Some 0) (text "timeout") [] None None

    /// Grants the case's authority and builds it: the compile whose time the case limit bounds.
    /// A failed compile is its outcome; a built one is the artifact to run.
    let compile (case: PlannedCase) manifest : Result<BuildArtifact, JsonNode> =
        let granted =
            try
                match Corpus.grantedPackages case.Dependencies with
                | [] -> Ok()
                | packages ->
                    match Service.grantResolvedAuthority manifest packages with
                    | Ok _ -> Ok()
                    | Error failure -> Error $"grant failed: %A{failure}"
            with error ->
                Error $"grant failed: {error.Message}"

        match granted with
        | Error failure -> Error(failed "tool-error" None failure)
        | Ok() ->
            let built =
                try
                    Ok(Service.build manifest (Path.Combine(case.Directory, "out")))
                with error ->
                    Error $"internal compiler error: the compiler threw {error.GetType().Name}: {error.Message}"

            match built with
            | Error failure -> Error(failed "internal" None failure)
            | Ok(Error failure) ->
                Error(judgeFailure case.Directory (fun () -> Service.rootDiagnosticSource manifest) failure)
            | Ok(Ok artifact) -> Ok artifact

    // The stack of a compile thread: larger than a thread-pool thread's, so the compile has at
    // least the stack it has on the corpus runner's threads.
    let private compileStack = 16 * 1024 * 1024

    /// Runs `work` on its own background thread and waits at most `limit`; None when it did not
    /// finish. .NET cannot stop a thread and the compiler takes no cancellation, so a compile over
    /// the limit is abandoned: its thread runs on (a background thread never holds the test host
    /// open) and the caller fails the case instead of waiting for it.
    let within (limit: TimeSpan) (work: unit -> 'T) : 'T option =
        let result = ref None

        let thread =
            Threading.Thread(
                (fun () ->
                    result.Value <-
                        Some(
                            try
                                Ok(work ())
                            with error ->
                                Error error
                        )),
                compileStack
            )

        thread.IsBackground <- true
        thread.Start()

        if not (thread.Join limit) then
            None
        else
            match result.Value with
            | Some(Ok value) -> Some value
            | Some(Error error) ->
                Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw()
                None
            | None -> failwith "the compile thread ended without a result"

    let private writeOutcome (case: PlannedCase) (node: JsonNode) =
        File.WriteAllText(Path.Combine(case.Directory, "outcome.json"), node.ToJsonString())

    /// Compiles one planned case with `compileCase` within `limit` (and, when accepted, runs it),
    /// writes its outcome.json with the compile's seconds and says whether the compile timed out.
    /// A compile over the limit is an internal error that says so. A passing case keeps only its
    /// outcome, as the worker's cases do; the others keep their packages.
    let buildCaseWith
        (compileCase: PlannedCase -> string -> Result<BuildArtifact, JsonNode>)
        (limit: TimeSpan)
        (case: PlannedCase)
        =
        match case.Manifest with
        | None -> false
        | Some manifest ->
            let timer = Stopwatch.StartNew()

            let timedOut, (node: JsonNode) =
                try
                    match within limit (fun () -> compileCase case manifest) with
                    | None ->
                        true,
                        failed
                            "internal"
                            None
                            $"timed out after {limit.TotalSeconds:F0} s: the in-process compile did not finish (its thread is abandoned)"
                    | Some(Error refused) -> false, refused
                    | Some(Ok artifact) ->
                        timer.Stop()
                        false, runExecutable case.Directory artifact
                with error ->
                    false, failed "tool-error" None $"the engine failed: {error.Message}"

            node["seconds"] <- JsonValue.Create(Math.Round(timer.Elapsed.TotalSeconds, 1))
            writeOutcome case node

            match node["kind"].GetValue<string>() with
            | "accepted"
            | "rejected" ->
                for directory in Directory.GetDirectories case.Directory do
                    try
                        Directory.Delete(directory, true)
                    with
                    | :? IOException
                    | :? UnauthorizedAccessException -> ()
            | _ -> ()

            timedOut

    /// Builds every case of `plan` with `workers` parallel workers and returns how many compiles
    /// timed out. Once the plan's StopAfterTimeouts compiles have timed out, no further case is
    /// built: each is a tool error that says why, so a compiler that hangs on every case costs at
    /// most StopAfterTimeouts case limits and abandons at most StopAfterTimeouts + workers - 1
    /// threads, not one per case.
    let buildPlan (compileCase: PlannedCase -> string -> Result<BuildArtifact, JsonNode>) (plan: Plan) workers =
        let timedOut = ref 0

        let buildOne (case: PlannedCase) =
            if
                case.Manifest.IsSome
                && Threading.Volatile.Read(&timedOut.contents) >= plan.StopAfterTimeouts
            then
                failed
                    "tool-error"
                    None
                    $"not built: the engine stopped after {plan.StopAfterTimeouts} compile(s) timed out"
                |> writeOutcome case
            elif buildCaseWith compileCase plan.CaseLimit case then
                Threading.Interlocked.Increment(&timedOut.contents) |> ignore

        Parallel.ForEach(plan.Cases, ParallelOptions(MaxDegreeOfParallelism = workers), buildOne)
        |> ignore

        timedOut.Value

[<Trait("Category", "BorrowMatrix")>]
type BorrowMatrixToolTests() =
    let generate (selection: string) (directory: string) (seed: int) =
        let exitCode, output =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromMinutes 5.0)
                [ BorrowMatrixTools.script "generate-borrow-matrix.ps1"
                  "-Selection"
                  selection
                  "-Seed"
                  string seed
                  "-Twins"
                  "-OutputDirectory"
                  directory ]

        Assert.True((exitCode = 0), $"generate-borrow-matrix.ps1 exited {exitCode}: {output}")

        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        |> Seq.map (fun path -> Path.GetRelativePath(directory, path).Replace('\\', '/'), File.ReadAllBytes path)
        |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
        |> Seq.toList

    let baseCases (files: (string * byte array) list) =
        files
        |> List.map fst
        |> List.filter (fun path ->
            (path.EndsWith(".buk", StringComparison.Ordinal)
             || path.EndsWith("/main.buk", StringComparison.Ordinal))
            && not (path.Contains '~')
            && not (path.EndsWith("/lib.buk", StringComparison.Ordinal)))

    [<Fact>]
    member _.``one seed reproduces the generated files and another seed changes them``() =
        Helpers.withArtifactRoot "borrow-matrix-generator" (fun artifacts ->
            let first = generate "pairs" (Path.Combine(artifacts, "first")) 1
            let again = generate "pairs" (Path.Combine(artifacts, "again")) 1
            let other = generate "pairs" (Path.Combine(artifacts, "other")) 2
            Assert.Equal<string list>(List.map fst first, List.map fst again)

            for (path, bytes), (_, repeated) in List.zip first again do
                Assert.True((bytes = repeated), $"{path} differs between two runs with seed 1")

            Assert.NotEqual<string list>(List.map fst first, List.map fst other)

            let programs =
                first
                |> List.filter (fun (path, _) -> path.EndsWith(".buk", StringComparison.Ordinal))

            Assert.NotEmpty programs

            for path, bytes in programs do
                let text = Text.Encoding.UTF8.GetString bytes
                Assert.False(text.Contains '\r', $"{path} has a carriage return")

                if path.EndsWith("lib.buk", StringComparison.Ordinal) then
                    Assert.StartsWith("module Lib;\n", text)
                else
                    Assert.Contains("\n// expect-verdict: ", "\n" + text)
                    Assert.Contains("\n// matrix: C=", text)

                    // The one declaration the model rejects appears only in the case whose access it is.
                    if text.Contains("func ActClosureArg", StringComparison.Ordinal) then
                        Assert.Contains(" W=closurearg ", text)

            // Every boundary value and at least one metamorphic and one source-free twin are present.
            let names = programs |> List.map fst

            for boundary in [ "-same"; "-helper"; "-generic"; "-library/" ] do
                Assert.Contains(names, (fun name -> name.Contains(boundary, StringComparison.Ordinal)))

            for rewrite in
                [ "~let-bind"
                  "~reorder"
                  "~block"
                  "~closure.buk"
                  "~generic"
                  "~helper"
                  "~library/"
                  "~parenthesize" ] do
                Assert.Contains(names, (fun name -> name.Contains(rewrite, StringComparison.Ordinal))))

    [<Fact>]
    member _.``a fully fixed slice selection writes exactly its one case``() =
        Helpers.withArtifactRoot "borrow-matrix-slice" (fun artifacts ->
            let directory = Path.Combine(artifacts, "cell")

            let bases =
                generate "slice:C=split,K=direct,W=write,X=plain,U=after,B=helper" directory 1
                |> List.map fst
                |> List.filter (fun path -> path.EndsWith(".buk", StringComparison.Ordinal) && not (path.Contains '~'))

            Assert.Equal<string list>([ "m-split-direct-write-plain-after-helper.buk" ], bases)
            Assert.Contains("\"skipped\": 0", File.ReadAllText(Path.Combine(directory, "matrix.json"))))

    [<Fact>]
    member _.``a sample holds exactly its distinct rows, one seed reproduces it and another changes it``() =
        Helpers.withArtifactRoot "borrow-matrix-sample-selection" (fun artifacts ->
            let first = generate "sample:100" (Path.Combine(artifacts, "first")) 7
            let again = generate "sample:100" (Path.Combine(artifacts, "again")) 7
            let other = generate "sample:100" (Path.Combine(artifacts, "other")) 8
            Assert.True((first = again), "two runs of sample:100 with seed 7 differ")
            let bases = baseCases first
            Assert.Equal(100, bases.Length)
            Assert.Equal(100, (bases |> List.distinct).Length)
            Assert.NotEqual<string list>(bases, baseCases other))

    [<Fact>]
    member _.``the triples selection places a row for every admissible C x K x W cell``() =
        Helpers.withArtifactRoot "borrow-matrix-triples" (fun artifacts ->
            let directory = Path.Combine(artifacts, "triples")

            let exitCode, output =
                BorrowMatrixTools.pwsh
                    (TimeSpan.FromMinutes 5.0)
                    [ BorrowMatrixTools.script "generate-borrow-matrix.ps1"
                      "-Selection"
                      "triples"
                      "-OutputDirectory"
                      directory ]

            Assert.True((exitCode = 0), $"generate-borrow-matrix.ps1 exited {exitCode}: {output}")

            use matrix =
                JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "matrix.json")))

            let cases = matrix.RootElement.GetProperty("counts").GetProperty("cases").GetInt32()

            let skipped =
                [ for skip in matrix.RootElement.GetProperty("skipped").EnumerateArray() ->
                      skip.GetProperty("reason").GetString(), skip.GetProperty("count").GetInt32() ]

            // 13 creations x 11 carriers x 12 accesses; a cell is skipped only with the model's reason.
            Assert.Equal(13 * 11 * 12, cases + (skipped |> List.sumBy snd))
            Assert.True(cases > 1000, $"the triples selection placed only {cases} rows")

            for reason, _ in skipped do
                Assert.Matches(Regex(@"^C=[a-z]+ K=[a-z]+ W=[a-z]+: \S"), reason))

    [<Fact>]
    member _.``the in-process engine records each compiler failure as the command line does``() =
        let diagnostic id category (message: string) notes : Diagnostic =
            { Id = id
              Category = category
              Stage = "borrow-matrix-test"
              FileId = None
              Range = None
              Message = message
              Related = []
              Notes = notes }

        let borrowed = diagnostic "SEM202" DiagnosticCategory.Semantic "b is borrowed" []

        let judged failure =
            let node = BorrowMatrixEngine.judgeFailure "." (fun () -> []) failure
            node["kind"].GetValue<string>(), node["bukcExit"].GetValue<int>()

        let cases =
            [ UserDiagnostics [ borrowed ], ("rejected", 1)
              PackageDiagnostics([], [ borrowed ]), ("rejected", 1)
              UserDiagnostics [], ("internal", 1)
              UserDiagnostics [ borrowed; diagnostic "MIR900" DiagnosticCategory.Invariant "broken" [] ],
              ("internal", 1)
              UserDiagnostics [ diagnostic "SEM202" DiagnosticCategory.Semantic "b" [ "Internal Compiler Error: x" ] ],
              ("internal", 1)
              UserDiagnostics
                  [ borrowed
                    diagnostic "PRJ032" DiagnosticCategory.Project "run: bukc authority grant x Buk.Std.Kernel" [] ],
              ("tool-error", 1)
              InfrastructureFailure "disk", ("internal", 2)
              CompilationCancelled, ("internal", 3)
              CompilerInvariantFailure "broken", ("internal", 5) ]

        for failure, expected in cases do
            Assert.Equal(expected, judged failure)

    [<Fact>]
    member _.``a sample size outside 1 to 9999 is refused``() =
        Helpers.withArtifactRoot "borrow-matrix-sample-size" (fun artifacts ->
            for selection in [ "sample:0"; "sample:10000"; "sample:01"; "SAMPLE:3" ] do
                let exitCode, output =
                    BorrowMatrixTools.pwsh
                        (TimeSpan.FromMinutes 5.0)
                        [ BorrowMatrixTools.script "generate-borrow-matrix.ps1"
                          "-Selection"
                          selection
                          "-OutputDirectory"
                          Path.Combine(artifacts, "refused") ]

                Assert.True((exitCode <> 0), $"{selection} was accepted: {output}")
                Assert.Contains("unknown selection", output))

    [<Fact>]
    member _.``a compile over the case limit fails that case as timed out and does not hang``() =
        Helpers.withArtifactRoot "borrow-matrix-case-limit" (fun artifacts ->
            use release = new Threading.ManualResetEventSlim(false)

            let planned name =
                let directory = Path.Combine(artifacts, name)
                Directory.CreateDirectory directory |> ignore

                ({ Id = $"generated/{name}.buk"
                   Directory = directory
                   Manifest = Some(Path.Combine(directory, "buk.toml"))
                   Dependencies = [] }
                : BorrowMatrixEngine.PlannedCase)

            let recorded (case: BorrowMatrixEngine.PlannedCase) =
                JsonNode.Parse(File.ReadAllText(Path.Combine(case.Directory, "outcome.json")))

            try
                // Compiles that do not finish within the limit: they wait for the end of the test, and
                // for at most two minutes, so a broken limit fails this test instead of hanging it.
                let hanging = [ for index in 1..4 -> planned $"hanging-{index}" ]

                let plan: BorrowMatrixEngine.Plan =
                    { CaseLimit = TimeSpan.FromSeconds 1.0
                      StopAfterTimeouts = 2
                      Cases = hanging }

                let timer = Stopwatch.StartNew()

                let timedOut =
                    BorrowMatrixEngine.buildPlan
                        (fun _ _ ->
                            release.Wait(TimeSpan.FromMinutes 2.0) |> ignore
                            Error(JsonObject() :> JsonNode))
                        plan
                        1

                Assert.True(timer.Elapsed < TimeSpan.FromSeconds 30.0, $"the timed-out plan took {timer.Elapsed}")
                Assert.Equal(2, timedOut)
                let nodes = hanging |> List.map recorded
                let kinds = nodes |> List.map (fun node -> node["kind"].GetValue<string>())
                Assert.Equal<string list>([ "internal"; "internal"; "tool-error"; "tool-error" ], List.sort kinds)

                for node in nodes do
                    let failure = node["failure"].GetValue<string>()

                    if node["kind"].GetValue<string>() = "internal" then
                        Assert.StartsWith("timed out after 1 s: ", failure)
                        Assert.True(node["seconds"].GetValue<float>() >= 1.0)
                    else
                        Assert.Equal("not built: the engine stopped after 2 compile(s) timed out", failure)

                // A compile that throws is the engine's failure, never a verdict.
                let throwing = planned "throwing"

                let throwingTimedOut =
                    BorrowMatrixEngine.buildCaseWith
                        (fun _ _ -> failwith "broken engine")
                        (TimeSpan.FromSeconds 30.0)
                        throwing

                Assert.False throwingTimedOut
                let node = recorded throwing
                Assert.Equal("tool-error", node["kind"].GetValue<string>())
                Assert.Contains("broken engine", node["failure"].GetValue<string>())
            finally
                release.Set())

    [<Fact>]
    member _.``the runner's self-test passes``() =
        let exitCode, output =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromMinutes 5.0)
                [ BorrowMatrixTools.script "borrow-matrix.ps1"; "selftest" ]

        Assert.True((exitCode = 0), $"borrow-matrix.ps1 selftest exited {exitCode}: {output}")
        Assert.Contains("PASS borrow-matrix selftest", output)

[<Trait("Category", "BorrowMatrixSample")>]
[<Trait("Slice", "borrow")>]
type BorrowMatrixSampleTests(output: ITestOutputHelper) =
    [<Fact>]
    member _.``the S3 sample of the borrow matrix has no internal error, wrong code or tool error``() =
        Helpers.withArtifactRoot "borrow-matrix-sample" (fun artifacts ->
            let run = Path.Combine(artifacts, "run")
            let runner = BorrowMatrixTools.script "borrow-matrix.ps1"
            let limit = TimeSpan.FromMinutes 30.0

            let planned, planOutput =
                BorrowMatrixTools.pwsh limit [ runner; "plan"; "-Output"; run ]

            output.WriteLine planOutput
            Assert.True((planned = 0), $"borrow-matrix.ps1 plan exited {planned}: {planOutput}")
            let plan = BorrowMatrixEngine.readPlan run
            let cases = plan.Cases
            let store = Path.Combine(BorrowMatrixTools.root, "tests", "borrow-matrix")
            let planned = cases |> List.map _.Id |> set

            // The fixed core holds every hand-written regression: each stored program outside audit/.
            let regressions =
                Directory.EnumerateFiles(store, "*.buk", SearchOption.AllDirectories)
                |> Seq.map (fun file ->
                    if
                        Path.GetFileName file = "main.buk"
                        && File.Exists(Path.Combine(Path.GetDirectoryName file, "lib.buk"))
                    then
                        Path.GetDirectoryName file
                    else
                        file)
                |> Seq.filter (fun path -> Path.GetFileName path <> "lib.buk")
                |> Seq.map (fun path -> Path.GetRelativePath(BorrowMatrixTools.root, path).Replace('\\', '/'))
                |> Seq.filter (fun id -> not (id.StartsWith("tests/borrow-matrix/audit/", StringComparison.Ordinal)))
                |> Seq.distinct
                |> Seq.toList

            Assert.NotEmpty regressions

            for id in regressions do
                Assert.True(planned.Contains id, $"the S3 plan leaves out the regression {id}")

            let engine = JsonObject()
            engine["engine"] <- JsonValue.Create "in-process"
            engine["compiler"] <- JsonValue.Create AppContext.BaseDirectory
            File.WriteAllText(Path.Combine(run, "engine.json"), engine.ToJsonString())
            let workers = max 1 (Environment.ProcessorCount / 2)
            let timer = Stopwatch.StartNew()

            let timedOut = BorrowMatrixEngine.buildPlan BorrowMatrixEngine.compile plan workers

            output.WriteLine
                $"built {cases.Length} case(s) in-process in {timer.Elapsed.TotalSeconds:F0} s with {workers} worker(s); case limit {plan.CaseLimit.TotalSeconds:F0} s, {timedOut} timed out"

            let classified, report =
                BorrowMatrixTools.pwsh limit [ runner; "classify"; "-Output"; run ]

            output.WriteLine report

            let reportText =
                let path = Path.Combine(run, "report.md")
                if File.Exists path then File.ReadAllText path else ""

            for line in reportText.Split('\n') do
                if line.StartsWith("Slowest compile:", StringComparison.Ordinal) then
                    output.WriteLine line

            let notOk =
                let start = reportText.IndexOf("## Cases that are not ok", StringComparison.Ordinal)
                if start < 0 then "" else reportText.Substring start

            Assert.True((classified = 0), $"borrow-matrix.ps1 classify exited {classified}: {report}\n{notOk}"))
