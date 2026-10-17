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
// `BorrowMatrixSampleShard0Tests` to `BorrowMatrixSampleShard3Tests` are the S3 gate of the matrix:
// borrow-matrix.ps1 `plan` writes the S3 sample once per test process (the pairwise set of a fixed
// seed, 100 programs of the full product seeded by the base commit, and the fixed core: the store's
// known-hole programs and every hand-written regression outside audit/) and gives each case one of
// four shards. Each shard class builds its shard's cases in-process with `BorrowMatrixEngine`, with
// workers all shards share and each compile within the plan's case limit, and `classify -Shard`
// fails that shard's test on an internal error (a compile over the limit is one), wrong code, a
// tool error or a stale known-failure mark.
// `BorrowMatrixEngineRunTests` is the engine of `borrow-matrix.ps1 run` and `snapshot`: it builds
// only when BUK_BORROW_MATRIX_RUN names the run directory whose plan the runner wrote, and builds
// nothing otherwise (it is not skipped, so the harness's TRX evidence stays exact). The tool tests
// also check that an in-process snapshot of a store, source-free, corpus package and memory-safety
// set equals a command-line snapshot of it, that outcomes do not depend on the worker count or on
// sharding, and that both engines record
// the same outcome when one fake command-line compiler (BorrowMatrixEngineParity) reports an
// internal error, a compiler fault, a rejection or a hanging compile.
// Why and how:
// From the command line a case costs a bukc process start, JIT and the re-verification of Std.Kernel
// (about seven seconds of thread time), in-process about two, so the matrix builds in-process, as the
// corpus runner does. The engine only builds, runs and records: it runs each bukc command of the
// runner's worker (grant, build, explain borrow) through the owner Program dispatches it to, with
// Program's rendering of its output, reads that output as the worker reads bukc's, and writes each
// case's outcome in the worker's format; borrow-matrix.ps1 stays the one owner of the case format,
// the plan, the case limit, the oracle and the classes. A generated case needs no F# change. A
// compile over the limit cannot be stopped in-process; the engine abandons its thread and fails the
// case, so one hanging compile never holds the run. BUK_BORROW_MATRIX_BASE fixes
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
    /// The environment variable through which `borrow-matrix.ps1 run` and `snapshot` name the run
    /// directory whose plan BorrowMatrixEngineRunTests builds.
    [<Literal>]
    let RunVariable = "BUK_BORROW_MATRIX_RUN"

    /// One case of plan.json: its kind, its directory, the manifest the plan wrote (None when the
    /// plan already wrote the case's tool-error outcome), its lib/ dependencies and whether its
    /// accepted build is explained (`bukc explain borrow`).
    type PlannedCase =
        { Id: string
          Kind: string
          Directory: string
          Manifest: string option
          Dependencies: string list
          Explain: bool }

    /// A planned run: the time limit of one case's compile (the runner's caseSeconds), the number
    /// of timed-out compiles after which the engine builds no further case (stopAfterTimeouts), the
    /// number of parallel workers (jobs) and its cases.
    type Plan =
        { CaseLimit: TimeSpan
          StopAfterTimeouts: int
          Jobs: int
          Cases: PlannedCase list }

    let readPlan (runDirectory: string) =
        use document =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(runDirectory, "plan.json")))

        let root = document.RootElement

        { CaseLimit = TimeSpan.FromSeconds(root.GetProperty("caseSeconds").GetInt32() |> float)
          StopAfterTimeouts = root.GetProperty("stopAfterTimeouts").GetInt32()
          Jobs = root.GetProperty("jobs").GetInt32()
          Cases =
            [ for case in root.GetProperty("cases").EnumerateArray() ->
                  let manifest = case.GetProperty "manifest"

                  { Id = case.GetProperty("id").GetString()
                    Kind = case.GetProperty("kind").GetString()
                    Directory = case.GetProperty("directory").GetString()
                    Manifest =
                      if manifest.ValueKind = JsonValueKind.Null then
                          None
                      else
                          Some(manifest.GetString())
                    Dependencies =
                      [ for dependency in case.GetProperty("deps").EnumerateArray() -> dependency.GetString() ]
                    Explain = case.GetProperty("explain").GetBoolean() } ] }

    /// The shard count of a planned run (plan.json `shards`) and each case's shard (its `shard`),
    /// keyed by case id. borrow-matrix.ps1's plan assigns every case exactly one shard.
    let readShards (runDirectory: string) =
        use document =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(runDirectory, "plan.json")))

        let root = document.RootElement

        root.GetProperty("shards").GetInt32(),
        [ for case in root.GetProperty("cases").EnumerateArray() ->
              case.GetProperty("id").GetString(), case.GetProperty("shard").GetInt32() ]

    /// The plan of shard `shard` of a planned run: the run's plan with only that shard's cases.
    let readShard (runDirectory: string) (shard: int) =
        let plan = readPlan runDirectory
        let _, shards = readShards runDirectory

        let members =
            shards |> List.filter (fun (_, owner) -> owner = shard) |> List.map fst |> set

        { plan with
            Cases = plan.Cases |> List.filter (fun case -> members.Contains case.Id) }

    /// What one bukc command printed: its exit code, stdout and stderr.
    type Invocation =
        { ExitCode: int
          Stdout: string
          Stderr: string }

    /// The bukc commands a case runs, each in the case directory: `authority grant <manifest>
    /// <packages>`, `build <manifest> --out <out> --diagnostics json` and `explain borrow
    /// <manifest>`.
    type Compiler =
        { RequireNativeEvidence: bool
          Grant: string -> string -> string list -> Invocation
          Build: string -> string -> string -> Invocation
          ExplainBorrow: string -> string -> Invocation }

    // The command line ends each line it prints with the platform newline (Console.WriteLine).
    let private lines (texts: string list) =
        texts |> List.map (fun text -> text + Environment.NewLine) |> String.concat ""

    // The exit code of a .NET process that ends with an unhandled exception.
    let private unhandledExitCode =
        if OperatingSystem.IsWindows() then -532462766 else 134

    // One command as Program runs it: the printed value and exit 0, or the failure as the command
    // prints it and Program.exitCode; an exception ends the command as it ends the bukc process.
    let private command print fail (work: unit -> Result<'T, CompilerFailure>) =
        try
            match work () with
            | Ok value ->
                { ExitCode = 0
                  Stdout = print value
                  Stderr = "" }
            | Error failure ->
                { ExitCode = Program.exitCode failure
                  Stdout = ""
                  Stderr = fail failure }
        with error ->
            { ExitCode = unhandledExitCode
              Stdout = ""
              Stderr = lines [ $"Unhandled exception. {error}" ] }

    let private rootSource manifest () = Service.rootDiagnosticSource manifest

    let private humanFailure directory manifest failure =
        Program.failureLines directory (rootSource manifest) failure |> lines

    /// The stderr of `bukc build --diagnostics json` for a failed build of `manifest`.
    let buildFailure manifest failure =
        { ExitCode = Program.exitCode failure
          Stdout = ""
          Stderr = lines [ Program.failureDocument (rootSource manifest) failure ] }

    /// The bukc commands of a case run in this process, through the owners Program dispatches
    /// them to and with Program's rendering of their output. The command line's persistent
    /// library cache is not attached: the engine reuses libraries through the in-memory memo.
    let inProcess: Compiler =
        { RequireNativeEvidence = true
          Grant =
            fun directory manifest packages ->
                command (fun value -> lines [ value ]) (humanFailure directory manifest) (fun () ->
                    Service.grantResolvedAuthority manifest packages)
          Build =
            fun _ manifest out ->
                command
                    (fun (artifact: BuildArtifact) -> lines [ artifact.ExecutablePath ])
                    (fun failure -> (buildFailure manifest failure).Stderr)
                    (fun () ->
                        Service.withNativeLinkEvidence
                            out
                            (Path.Combine(Path.GetDirectoryName out, "native-link-evidence.json"))
                            (fun () ->
                                Service.buildWithOptionsFor
                                    (NativeSupport.oracleRequest ())
                                    { Inspect = false }
                                    "baseline"
                                    manifest
                                    out))
          ExplainBorrow =
            fun directory manifest ->
                command id (humanFailure directory manifest) (fun () ->
                    Service.semanticExplanation "borrow" manifest
                    |> Result.map (Service.renderSemanticExplanation false)) }

    let private text (value: string) : JsonNode = JsonValue.Create value
    let private number (value: int) : JsonNode = JsonValue.Create value

    let private outcome
        kind
        (compilerExit: int option)
        (runExit: JsonNode)
        (diagnostics: JsonNode list)
        failure
        stdout
        : JsonNode =
        let node = JsonObject()
        node["kind"] <- text kind
        node["bukcExit"] <- (compilerExit |> Option.map number |> Option.toObj)
        node["runExit"] <- runExit
        node["diagnostics"] <- JsonArray(Array.ofList diagnostics)
        node["failure"] <- (failure |> Option.map text |> Option.toObj)
        node["stdout"] <- (stdout |> Option.map text |> Option.toObj)
        node["explain"] <- null
        node["seconds"] <- null
        node :> JsonNode

    let private failed kind (compilerExit: int option) (failure: string) =
        outcome kind compilerExit null [] (Some failure) None

    // ---- The command line's output, read as the worker reads it (Invoke-MatrixCaseSteps) ----

    let private textOf (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, text -> Some text
            | false, _ -> None
        | _ -> None

    let private clone (node: JsonNode) =
        if isNull node then null else node.DeepClone()

    let private items (node: JsonNode) =
        match node with
        | :? JsonArray as array -> List.ofSeq array
        | _ -> []

    /// The buk.cli-diagnostics.v1 document a command wrote to stderr, or None.
    let readDocument (stderr: string) : JsonObject option =
        let trimmed = stderr.Trim()

        if not (trimmed.StartsWith("{", StringComparison.Ordinal)) then
            None
        else
            try
                match JsonNode.Parse trimmed with
                | :? JsonObject as document when textOf document["schemaVersion"] = Some Program.DiagnosticsSchema ->
                    Some document
                | _ -> None
            with :? JsonException ->
                None

    // The diagnostics a document lists; a failure document (internal, infrastructure) lists none.
    let private listed (document: JsonObject option) =
        document
        |> Option.map (fun document -> items document["diagnostics"])
        |> Option.defaultValue []

    // A position relative to the case directory, so snapshots compare across runs.
    let private casePosition (caseDirectory: string) (located: JsonNode) : JsonNode =
        match textOf located["path"] with
        | Some path when path <> "" ->
            let position = JsonObject()
            position["path"] <- text (Path.GetRelativePath(caseDirectory, path).Replace('\\', '/'))
            position["line"] <- clone located["line"]
            position["column"] <- clone located["column"]
            position
        | _ -> null

    // A diagnostic as the worker records it.
    let private caseDiagnostic caseDirectory (diagnostic: JsonNode) : JsonNode =
        let node = JsonObject()
        node["id"] <- clone diagnostic["id"]
        node["position"] <- casePosition caseDirectory diagnostic
        node["message"] <- clone diagnostic["message"]

        node["related"] <-
            JsonArray(
                [| for related in items diagnostic["related"] ->
                       let item = JsonObject()
                       item["position"] <- casePosition caseDirectory related
                       item["label"] <- clone related["label"]
                       item :> JsonNode |]
            )

        node["notes"] <- JsonArray([| for note in items diagnostic["notes"] -> clone note |])
        node

    // The text by which the command line reports a failure of the compiler rather than of the
    // program, matched as the worker matches it: ignoring case, anywhere in stdout or stderr.
    let private internalText =
        Regex("internal compiler error|infrastructure:", RegexOptions.IgnoreCase)

    // The diagnostic categories of the compiler's own failures (the worker's $InternalCategories).
    let private internalCategories = set [ "Infrastructure"; "Invariant" ]

    let private shortened (text: string) =
        if text.Length > 300 then
            text.Substring(0, 300) + "..."
        else
            text

    /// The outcome of a finished build, as the worker judges it: Error with the outcome of an
    /// internal error or a rejection, or Ok with the recorded diagnostics of an accepted build.
    let judgeBuild caseDirectory (build: Invocation) : Result<JsonNode list, JsonNode> =
        let document = readDocument build.Stderr
        let diagnostics = listed document
        let recorded = diagnostics |> List.map (caseDiagnostic caseDirectory)

        let failureKind =
            document |> Option.bind (fun document -> textOf document["failure"])

        let compilerFault =
            diagnostics
            |> List.exists (fun diagnostic ->
                textOf diagnostic["category"] |> Option.exists internalCategories.Contains)
            || build.ExitCode = 1 && document.IsSome && diagnostics.IsEmpty

        if
            build.ExitCode <> 0 && build.ExitCode <> 1
            || internalText.IsMatch(build.Stdout + "\n" + build.Stderr)
            || build.ExitCode = 1 && failureKind <> Some "diagnostics"
            || compilerFault
        then
            let first =
                match diagnostics, document with
                | diagnostic :: _, _ ->
                    $"""{defaultArg (textOf diagnostic["id"]) ""} {defaultArg (textOf diagnostic["message"]) ""}"""
                | [], Some document -> $"""{defaultArg failureKind ""}: {defaultArg (textOf document["message"]) ""}"""
                | [], None -> build.Stderr.Trim()

            // A failure that names the case's files (a linker's object paths) names them under
            // <case>, so snapshots of two runs compare.
            let first =
                first.Replace(caseDirectory, "<case>").Replace(caseDirectory.Replace('\\', '/'), "<case>")

            Error(
                outcome
                    "internal"
                    (Some build.ExitCode)
                    null
                    recorded
                    (Some $"bukc exit {build.ExitCode}: {shortened first}")
                    None
            )
        elif build.ExitCode = 1 then
            Error(outcome "rejected" (Some build.ExitCode) null recorded None None)
        else
            Ok recorded

    // The command a PRJ032 diagnostic names to grant the authority the build needs.
    let private grantCommand =
        Regex(
            @"run: bukc authority grant (?:--target \S+ )?\S+ (?<packages>[A-Za-z0-9._ -]+)$",
            RegexOptions.IgnoreCase
        )

    /// Runs `work` on its own background thread and waits at most `limit`; None when it did not
    /// finish. The thread has bukc's command stack (Program.CommandStackBytes), so a compile that
    /// overflows it from the command line overflows here too (and ends the test host, which fails
    /// the run) instead of passing on a larger stack. .NET cannot stop a thread and the compiler
    /// takes no cancellation, so a compile over the limit is abandoned: its thread runs on (a
    /// background thread never holds the test host open) and the caller fails the case instead of
    /// waiting for it.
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
                Program.CommandStackBytes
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

    // A case step that ends the case: its outcome and whether a compile timed out.
    type private Stop = JsonNode * bool

    // One bukc command of a case within what is left of the case's compile limit, as the worker
    // gives each child what is left of it; Error with the timed-out outcome when it did not finish.
    let private step (limit: TimeSpan) (clock: Stopwatch) name work : Result<Invocation, Stop> =
        let left = max 1.0 (limit.TotalSeconds - floor clock.Elapsed.TotalSeconds)

        match within (TimeSpan.FromSeconds left) work with
        | Some invocation -> Ok invocation
        | None ->
            Error(failed "internal" None $"timed out after {limit.TotalSeconds:F0} s: bukc {name} did not finish", true)

    // Builds the case, granting the authority its build names (PRJ032) and building again, at
    // most twice, as the worker does; returns the final build.
    let private compileCase compiler limit clock (case: PlannedCase) manifest =
        let out = Path.Combine(case.Directory, "out")

        let grant packages : Result<unit, Stop> =
            step limit clock "authority grant" (fun () -> compiler.Grant case.Directory manifest packages)
            |> Result.bind (fun granted ->
                if granted.ExitCode = 0 then
                    Ok()
                else
                    Error(failed "tool-error" None $"grant failed: {granted.Stderr.Trim()}", false))

        let rec build pass =
            step limit clock "build" (fun () ->
                if case.Kind = "published-artifact" then
                    let code, stdout, stderr = BorrowMatrixArtifact.build case.Directory manifest out

                    { ExitCode = code
                      Stdout = stdout
                      Stderr = stderr }
                else
                    compiler.Build case.Directory manifest out)
            |> Result.bind (fun built ->
                let pending =
                    if built.ExitCode = 1 then
                        listed (readDocument built.Stderr)
                        |> List.filter (fun diagnostic -> textOf diagnostic["id"] = Some "PRJ032")
                        |> List.map (fun diagnostic -> defaultArg (textOf diagnostic["message"]) "")
                    else
                        []

                let commands =
                    pending |> List.map (fun message -> message, grantCommand.Match message)

                match commands |> List.tryFind (fun (_, command) -> not command.Success) with
                | _ when pending.IsEmpty -> Ok built
                | _ when pass >= 2 ->
                    Error(failed "tool-error" None "the build still names grants after two grant passes", false)
                | Some(message, _) ->
                    Error(failed "tool-error" None $"PRJ032 names no grant command: {message}", false)
                | None ->
                    let packages =
                        [ for _, command in commands do
                              yield! command.Groups["packages"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) ]
                        |> List.distinct
                        |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))

                    grant packages |> Result.bind (fun () -> build (pass + 1)))

        build 0

    // Runs an accepted case's executable in its package directory with empty stdin, killed with
    // its process tree after the worker's 60 s; returns the run's exit (or "timeout") and stdout.
    let private runExecutable (executable: string) (directory: string) =
        let start =
            ProcessStartInfo(
                executable,
                UseShellExecute = false,
                WorkingDirectory = directory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Text.UTF8Encoding(false),
                StandardErrorEncoding = Text.UTF8Encoding(false)
            )

        use child = Process.Start start
        child.StandardInput.Close()
        let stdout = child.StandardOutput.ReadToEndAsync()
        let stderr = child.StandardError.ReadToEndAsync()

        if child.WaitForExit(TimeSpan.FromSeconds 60.0) then
            child.WaitForExit()
            number child.ExitCode, stdout.Result, stderr.Result
        else
            child.Kill true
            child.WaitForExit()
            text "timeout", stdout.Result, stderr.Result

    // The explanation of an accepted case, with the case directory written as <case> so
    // snapshots of two runs compare, or the first line of the command's failure.
    let private explanation (case: PlannedCase) (explained: Invocation) =
        if explained.ExitCode = 0 then
            explained.Stdout
                .Replace("\r\n", "\n")
                .Replace(case.Directory, "<case>")
                .Replace(case.Directory.Replace('\\', '/'), "<case>")
        else
            let failure = explained.Stderr.Trim().Split('\n')
            let first = failure[0].Trim()
            $"explain borrow exited {explained.ExitCode}: {first}"

    // The executables a build wrote under its output directory (the worker's Get-ChildItem).
    let private executables (out: string) =
        let extension = if OperatingSystem.IsWindows() then ".exe" else ""

        (if Directory.Exists out then
             Directory.GetFiles(out, "*", SearchOption.AllDirectories)
         else
             [||])
        |> Array.filter (fun file -> String.Equals(Path.GetExtension file, extension, StringComparison.Ordinal))

    // The outcome of one case: its build judged as the worker judges it, and, when accepted, its
    // run and its explanation. The compile clock runs through the grants, the build and the
    // explanation, not the program's run.
    let private caseOutcome compiler limit (clock: Stopwatch) (case: PlannedCase) manifest : Stop =
        match compileCase compiler limit clock case manifest with
        | Error stop -> stop
        | Ok built ->
            match judgeBuild case.Directory built with
            | Error node -> node, false
            | Ok diagnostics ->
                match executables (Path.Combine(case.Directory, "out")) with
                | [| executable |] ->
                    clock.Stop()

                    let stable =
                        if compiler.RequireNativeEvidence then
                            let path =
                                Path.Combine(
                                    case.Directory,
                                    if case.Kind = "published-artifact" then
                                        "consumer-native-link.json"
                                    else
                                        "native-link-evidence.json"
                                )

                            NativeSupport.recordRuntimeInstrumentation
                                "poison-quarantine-v1"
                                path
                                executable
                                case.Directory
                        else
                            fun () -> ()

                    let runExit, stdout, stderr =
                        runExecutable
                            executable
                            (if case.Kind = "published-artifact" then
                                 Path.Combine(case.Directory, "consumer")
                             else
                                 Path.GetDirectoryName manifest)

                    stable ()
                    File.WriteAllText(Path.Combine(case.Directory, "runtime-stderr.txt"), stderr)
                    clock.Start()

                    let failure =
                        if NativeSupport.hasRuntimeOracleViolation stderr then
                            Some Buk.Codegen.RuntimeInstrumentation.violationMarker
                        else
                            None

                    let node =
                        outcome "accepted" (Some built.ExitCode) runExit diagnostics failure (Some stdout)

                    if case.Explain then
                        match
                            step limit clock "explain borrow" (fun () -> compiler.ExplainBorrow case.Directory manifest)
                        with
                        | Error stop -> stop
                        | Ok explained ->
                            node["explain"] <- text (explanation case explained)
                            node, false
                    else
                        node, false
                | written ->
                    outcome
                        "tool-error"
                        (Some built.ExitCode)
                        null
                        diagnostics
                        (Some $"the build wrote {written.Length} executables, not one")
                        None,
                    false

    /// Builds one planned case with `compiler` within `limit` (and, when accepted, runs it),
    /// writes its outcome.json with the compile's seconds and says whether a compile timed out.
    /// A compile over the limit is an internal error that says so. A passing case keeps only its
    /// outcome, as the worker's cases do; the others keep their packages.
    let buildCaseWith (compiler: Compiler) (limit: TimeSpan) (case: PlannedCase) =
        match case.Manifest with
        | None -> false
        | Some manifest ->
            let clock = Stopwatch.StartNew()

            let (node: JsonNode), timedOut =
                try
                    caseOutcome compiler limit clock case manifest
                with error ->
                    failed "tool-error" None $"the engine failed: {error.Message}", false

            if case.Kind = "published-artifact" then
                let path = Path.Combine(case.Directory, "execution.json")

                node["execution"] <-
                    if File.Exists path then
                        JsonNode.Parse(File.ReadAllText path)
                    else
                        null

            node["seconds"] <- JsonValue.Create(Math.Round(clock.Elapsed.TotalSeconds, 1))
            writeOutcome case node

            match node["kind"].GetValue<string>() with
            | "accepted" when node["failure"] <> null -> ()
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

    /// The workers that every build of one planned run shares: at most the plan's Jobs cases build
    /// at once across all of them (the S3 sample's shards build concurrently), and the compiles that
    /// timed out in any of them count toward the plan's StopAfterTimeouts.
    type Workers =
        { Gate: Threading.SemaphoreSlim
          TimedOut: int ref }

    let workers (plan: Plan) =
        { Gate = new Threading.SemaphoreSlim(plan.Jobs)
          TimedOut = ref 0 }

    /// Builds every case of `plan` with the shared `workers` and returns how many compiles of the
    /// run have timed out so far. Once the plan's StopAfterTimeouts compiles have timed out, no
    /// further case is built: each is a tool error that says why, so a compiler that hangs on every
    /// case costs at most StopAfterTimeouts case limits and abandons at most
    /// StopAfterTimeouts + Jobs - 1 threads, not one per case.
    let buildWith (workers: Workers) (compiler: Compiler) (plan: Plan) =
        let timedOut = workers.TimedOut

        let buildOne (case: PlannedCase) =
            workers.Gate.Wait()

            try
                if
                    case.Manifest.IsSome
                    && Threading.Volatile.Read(&timedOut.contents) >= plan.StopAfterTimeouts
                then
                    failed
                        "tool-error"
                        None
                        $"not built: the engine stopped after {plan.StopAfterTimeouts} compile(s) timed out"
                    |> writeOutcome case
                elif buildCaseWith compiler plan.CaseLimit case then
                    Threading.Interlocked.Increment(&timedOut.contents) |> ignore
            finally
                workers.Gate.Release() |> ignore

        // Without buffering each worker takes the next case when it is free, so one slow case
        // never holds a chunk of others behind it.
        Parallel.ForEach(
            Collections.Concurrent.Partitioner.Create(
                plan.Cases,
                Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering
            ),
            ParallelOptions(MaxDegreeOfParallelism = plan.Jobs),
            Action<PlannedCase> buildOne
        )
        |> ignore

        timedOut.Value

    /// Builds every case of `plan` with workers of its own; see buildWith.
    let buildPlan (compiler: Compiler) (plan: Plan) = buildWith (workers plan) compiler plan

    /// Names the engine and the directory of its compiler assemblies in the run's engine.json.
    let writeEngine (runDirectory: string) =
        let engine = JsonObject()
        engine["engine"] <- JsonValue.Create "in-process"
        engine["compiler"] <- JsonValue.Create(Path.TrimEndingDirectorySeparator AppContext.BaseDirectory)
        File.WriteAllText(Path.Combine(runDirectory, "engine.json"), engine.ToJsonString())

// BorrowMatrixEngineParity drives both engines with one fake command-line compiler, so a test can
// check that the in-process engine and the command-line worker judge the same compiler output alike
// until one engine judges both (G8).
module internal BorrowMatrixEngineParity =
    /// The cases of the parity test, in build order; each case's directory is named after it, and
    /// the fake compiler answers by that name. The hanging case is the one timed-out compile, so
    /// the case after it is not built.
    let caseNames =
        [ "infrastructure"
          "invariant"
          "no-diagnostic"
          "semantic"
          "no-output"
          "hanging"
          "after-hanging" ]

    let private document (diagnostics: (string * string * string) list) =
        let listed =
            diagnostics
            |> List.map (fun (id, category, message) ->
                $"""{{"id":"{id}","category":"{category}","path":null,"message":"{message}","related":[],"notes":[]}}""")
            |> String.concat ","

        $"""{{"schemaVersion":"{Program.DiagnosticsSchema}","failure":"diagnostics","diagnostics":[{listed}]}}"""

    /// Writes a fake bukc into `directory` and returns its path. In the case directory `name`, it
    /// prints an infrastructure failure that names that directory with more than 300 characters
    /// (exit 2), hangs for 30 s (`hanging`), exits 0 without writing anything (`no-output`),
    /// or prints the diagnostics document `name`.json and exits 1.
    let fakeCompiler (directory: string) =
        let semantic = "SEM202", "Semantic", "b is borrowed"

        for name, diagnostics in
            [ "invariant", [ semantic; "MIR900", "Invariant", "broken" ]
              "no-diagnostic", []
              "semantic", [ semantic ] ] do
            File.WriteAllText(Path.Combine(directory, $"{name}.json"), document diagnostics)

        let padding = String('x', 320)

        if OperatingSystem.IsWindows() then
            let path = Path.Combine(directory, "bukc.cmd")

            [ "@echo off"
              "for %%I in (\"%CD%\") do set \"case=%%~nxI\""
              "if \"%case%\"==\"infrastructure\" goto infrastructure"
              "if \"%case%\"==\"hanging\" goto hanging"
              "if \"%case%\"==\"no-output\" exit /b 0"
              $"type \"{directory}\\%%case%%.json\" 1>&2"
              "exit /b 1"
              ":infrastructure"
              $"1>&2 echo infrastructure: LNK006 duplicate symbol in %%CD%%\\out\\probe.obj {padding}"
              "exit /b 2"
              ":hanging"
              "\""
              + Path.Combine(Environment.SystemDirectory, "ping.exe")
              + "\" -n 30 127.0.0.1 >nul"
              "exit /b 0" ]
            |> fun lines -> File.WriteAllText(path, String.Join("\r\n", lines) + "\r\n")

            path
        else
            let path = Path.Combine(directory, "bukc")

            [ "#!/bin/sh"
              "case=$(basename \"$PWD\")"
              $"if [ \"$case\" = infrastructure ]; then echo \"infrastructure: LNK006 duplicate symbol in $PWD/out/probe.obj {padding}\" >&2; exit 2; fi"
              "if [ \"$case\" = hanging ]; then sleep 30; exit 0; fi"
              "if [ \"$case\" = no-output ]; then exit 0; fi"
              $"cat \"{directory}/$case.json\" >&2"
              "exit 1" ]
            |> fun lines -> File.WriteAllText(path, String.Join("\n", lines) + "\n")

            File.SetUnixFileMode(path, UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)
            path

    /// The bukc commands of a case run as `bukc` processes in the case directory, as the worker
    /// runs them; a process the engine abandoned is killed after a minute.
    let commandLine (bukc: string) : BorrowMatrixEngine.Compiler =
        let invoke directory (arguments: string list) : BorrowMatrixEngine.Invocation =
            let start =
                ProcessStartInfo(
                    bukc,
                    arguments,
                    UseShellExecute = false,
                    WorkingDirectory = directory,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Text.UTF8Encoding(false),
                    StandardErrorEncoding = Text.UTF8Encoding(false)
                )

            use child = Process.Start start
            child.StandardInput.Close()
            let stdout = child.StandardOutput.ReadToEndAsync()
            let stderr = child.StandardError.ReadToEndAsync()

            if not (child.WaitForExit(TimeSpan.FromMinutes 1.0)) then
                child.Kill true

            child.WaitForExit()

            { ExitCode = child.ExitCode
              Stdout = stdout.Result
              Stderr = stderr.Result }

        { RequireNativeEvidence = false
          Grant = fun directory manifest packages -> invoke directory ([ "authority"; "grant"; manifest ] @ packages)
          Build =
            fun directory manifest out -> invoke directory [ "build"; manifest; "--out"; out; "--diagnostics"; "json" ]
          ExplainBorrow = fun directory manifest -> invoke directory [ "explain"; "borrow"; manifest ] }

    /// The outcome record an engine wrote, without its seconds (the one field that differs
    /// between two runs).
    let outcomeRecord (path: string) : JsonNode =
        let record = JsonNode.Parse(File.ReadAllText path).AsObject()
        record.Remove "seconds" |> ignore
        record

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
    member _.``engine directory names the loaded compiler assemblies``() =
        Helpers.withArtifactRoot "borrow-matrix-engine-directory" (fun artifacts ->
            BorrowMatrixEngine.writeEngine artifacts

            let engine =
                JsonNode.Parse(File.ReadAllText(Path.Combine(artifacts, "engine.json")))

            let loadedDirectory =
                Path.GetDirectoryName(typeof<CompilerSession>.Assembly.Location)

            Assert.Equal(loadedDirectory, engine["compiler"].GetValue<string>()))

    [<Fact>]
    member _.``computed callable nesting admits twelve access cells and available twins``() =
        Helpers.withArtifactRoot "borrow-matrix-callable-result-backing" (fun artifacts ->
            let restored = Path.Combine(artifacts, "restored")

            let files = generate "slice:C=gcall,K=idfn,X=plain,U=after,B=same" restored 1

            Assert.Equal(12, (baseCases files).Length)
            let admission = File.ReadAllText(Path.Combine(restored, "matrix.json"))
            Assert.DoesNotContain("RR45", admission)
            Assert.Contains("midarg models a later nested Change", admission)
            Assert.Contains(files, fun (path, _) -> path.Contains("~block", StringComparison.Ordinal))
            Assert.Contains(files, fun (path, _) -> path.Contains("~helper", StringComparison.Ordinal))
            Assert.Contains(files, fun (path, _) -> path.Contains("~parenthesize", StringComparison.Ordinal))

            let libraryTwins =
                generate
                    "slice:C=gcall,K=idfn,W=write,X=plain,U=before,B=helper"
                    (Path.Combine(artifacts, "library"))
                    1

            Assert.Single(baseCases libraryTwins) |> ignore
            Assert.Contains(libraryTwins, fun (path, _) -> path.Contains("~library", StringComparison.Ordinal))

            let admitted = Path.Combine(artifacts, "admitted")

            let neighbors =
                generate "slice:C=gcall,K=direct,W=write,X=plain,U=before,B=same" admitted 1

            Assert.Single(baseCases neighbors) |> ignore
            Assert.Contains(neighbors, fun (path, _) -> path.Contains("~generic", StringComparison.Ordinal))

            for path, bytes in neighbors do
                if path.EndsWith(".buk", StringComparison.Ordinal) then
                    Assert.Contains("// expect-verdict: accept 42", Text.Encoding.UTF8.GetString bytes))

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

            // 14 creations x 15 carriers x 13 accesses; a cell is skipped only with the model's reason.
            Assert.Equal(14 * 15 * 13, cases + (skipped |> List.sumBy snd))
            Assert.True(cases > 1000, $"the triples selection placed only {cases} rows")

            for reason, _ in skipped do
                Assert.Matches(Regex(@"^C=[a-z]+ K=[a-z]+ W=[a-z]+: \S"), reason))

    [<Fact>]
    member _.``the evidence selection has finite positive negative and last-use neighbors``() =
        Helpers.withArtifactRoot "borrow-matrix-evidence-selection" (fun directory ->
            let code, output =
                BorrowMatrixTools.pwsh
                    (TimeSpan.FromMinutes 5.0)
                    [ BorrowMatrixTools.script "generate-borrow-matrix.ps1"
                      "-Selection"
                      "evidence"
                      "-Twins"
                      "-OutputDirectory"
                      directory ]

            Assert.True((code = 0), output)

            use document =
                JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "matrix.json")))

            let root = document.RootElement
            Assert.Equal(162, root.GetProperty("counts").GetProperty("cases").GetInt32())
            Assert.Equal(108, root.GetProperty("counts").GetProperty("twins").GetInt32())
            Assert.Equal(12, root.GetProperty("counts").GetProperty("skipped").GetInt32())

            let headers =
                [ for case in root.GetProperty("cases").EnumerateArray() ->
                      File.ReadAllText(Path.Combine(directory, case.GetProperty("case").GetString())) ]

            Assert.Equal(
                117,
                headers
                |> List.filter (fun source -> source.Contains("// expect-verdict: accept 42"))
                |> List.length
            )

            Assert.Equal(
                45,
                headers
                |> List.filter (fun source -> source.Contains("// expect-verdict: reject"))
                |> List.length
            ))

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
              Fixes = []
              Notes = notes }

        let borrowed = diagnostic "SEM202" DiagnosticCategory.Semantic "b is borrowed" []

        let directory = Path.Combine(Path.GetTempPath(), "borrow-matrix-case")

        let judged failure =
            match BorrowMatrixEngine.judgeBuild directory (BorrowMatrixEngine.buildFailure "buk.toml" failure) with
            | Ok _ -> "accepted", 0, ""
            | Error node ->
                node["kind"].GetValue<string>(),
                node["bukcExit"].GetValue<int>(),
                (match node["failure"] with
                 | null -> ""
                 | failure -> failure.GetValue<string>())

        let cases =
            [ UserDiagnostics [ borrowed ], ("rejected", 1, "")
              PackageDiagnostics([], [ borrowed ]), ("rejected", 1, "")
              UserDiagnostics [], ("internal", 1, "bukc exit 1: diagnostics: ")
              UserDiagnostics [ borrowed; diagnostic "MIR900" DiagnosticCategory.Invariant "broken" [] ],
              ("internal", 1, "bukc exit 1: MIR900 broken")
              UserDiagnostics [ diagnostic "SEM202" DiagnosticCategory.Semantic "b" [ "Internal Compiler Error: x" ] ],
              ("internal", 1, "bukc exit 1: SEM202 b")
              InfrastructureFailure "disk", ("internal", 2, "bukc exit 2: infrastructure: disk")
              InfrastructureFailure $"""LNK006 duplicate symbol in {Path.Combine(directory, "out", "probe.obj")}""",
              ("internal",
               2,
               $"""bukc exit 2: infrastructure: LNK006 duplicate symbol in {Path.Combine("<case>", "out", "probe.obj")}""")
              CompilationCancelled, ("internal", 3, "bukc exit 3: cancelled: ")
              CompilerInvariantFailure "broken", ("internal", 5, "bukc exit 5: internal: broken") ]

        for failure, expected in cases do
            Assert.Equal(expected, judged failure)

    [<Fact>]
    member _.``the in-process engine grants what a build names and builds again at most twice``() =
        Helpers.withArtifactRoot "borrow-matrix-grants" (fun artifacts ->
            let prj032 =
                BorrowMatrixEngine.buildFailure
                    "buk.toml"
                    (UserDiagnostics
                        [ { Id = "PRJ032"
                            Category = DiagnosticCategory.Project
                            Stage = "borrow-matrix-test"
                            FileId = None
                            Range = None
                            Message =
                              "resolved authority is not granted; run: bukc authority grant x Buk.Std.Kernel Buk.Std.Memory"
                            Related = []
                            Fixes = []
                            Notes = [] } ])

            let rejection =
                BorrowMatrixEngine.buildFailure
                    "buk.toml"
                    (UserDiagnostics
                        [ { Id = "SEM202"
                            Category = DiagnosticCategory.Semantic
                            Stage = "borrow-matrix-test"
                            FileId = None
                            Range = None
                            Message = "b is borrowed"
                            Related = []
                            Fixes = []
                            Notes = [] } ])

            let run name (builds: BorrowMatrixEngine.Invocation list) =
                let directory = Path.Combine(artifacts, name)
                Directory.CreateDirectory directory |> ignore
                let remaining = Collections.Generic.Queue<BorrowMatrixEngine.Invocation>(builds)
                let granted = ResizeArray<string list>()

                let compiler: BorrowMatrixEngine.Compiler =
                    { RequireNativeEvidence = false
                      Grant =
                        fun _ _ packages ->
                            granted.Add packages

                            { ExitCode = 0
                              Stdout = ""
                              Stderr = "" }
                      Build = fun _ _ _ -> remaining.Dequeue()
                      ExplainBorrow = fun _ _ -> failwith "no explanation is asked" }

                let case: BorrowMatrixEngine.PlannedCase =
                    { Id = $"generated/{name}.buk"
                      Kind = "file"
                      Directory = directory
                      Manifest = Some(Path.Combine(directory, "buk.toml"))
                      Dependencies = [ "Std.Memory" ]
                      Explain = false }


                BorrowMatrixEngine.buildCaseWith compiler (TimeSpan.FromSeconds 30.0) case
                |> ignore

                let node = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "outcome.json")))
                node, List.ofSeq granted

            let node, granted = run "granted" [ prj032; rejection ]
            Assert.Equal("rejected", node["kind"].GetValue<string>())
            Assert.Equal<string list list>([ [ "Buk.Std.Kernel"; "Buk.Std.Memory" ] ], granted)

            let node, granted = run "never-granted" [ prj032; prj032; prj032 ]
            Assert.Equal("tool-error", node["kind"].GetValue<string>())
            Assert.Equal("the build still names grants after two grant passes", node["failure"].GetValue<string>())
            Assert.Equal(2, granted.Length))

    [<Fact>]
    member _.``distinct native roots with empty declared dependencies never reuse another request grant``() =
        Helpers.withArtifactRoot "borrow-matrix-distinct-grants" (fun artifacts ->
            for order in [ [ "box"; "list" ]; [ "list"; "box" ] ] do
                let granted = Collections.Generic.Dictionary<string, string list>()
                let requests = ResizeArray<string * string list>()

                let rejection id message =
                    BorrowMatrixEngine.buildFailure
                        "buk.toml"
                        (UserDiagnostics
                            [ { Id = id
                                Category = DiagnosticCategory.Project
                                Stage = "borrow-matrix-test"
                                FileId = None
                                Range = None
                                Message = message
                                Related = []
                                Fixes = []
                                Notes = [] } ])

                let compiler: BorrowMatrixEngine.Compiler =
                    { RequireNativeEvidence = false
                      Grant =
                        fun _ manifest packages ->
                            let expected = [ Path.GetFileName(Path.GetDirectoryName manifest) ]
                            requests.Add(manifest, packages)
                            Assert.Equal<string list>(expected, packages)
                            granted[manifest] <- packages

                            { ExitCode = 0
                              Stdout = ""
                              Stderr = "" }
                      Build =
                        fun _ manifest _ ->
                            if granted.ContainsKey manifest then
                                rejection "SEM202" "the expected terminal source rejection"
                            else
                                let name = Path.GetFileName(Path.GetDirectoryName manifest)

                                rejection
                                    "PRJ032"
                                    $"resolved authority is not granted; run: bukc authority grant x {name}"
                      ExplainBorrow = fun _ _ -> failwith "no explanation is asked" }

                let cases =
                    [ for name in order ->
                          let directory = Path.Combine(artifacts, String.concat "-" order, name)
                          Directory.CreateDirectory directory |> ignore

                          ({ Id = name
                             Kind = "package"
                             Directory = directory
                             Manifest = Some(Path.Combine(directory, "buk.toml"))
                             Dependencies = []
                             Explain = false }
                          : BorrowMatrixEngine.PlannedCase) ]

                let plan: BorrowMatrixEngine.Plan =
                    { CaseLimit = TimeSpan.FromSeconds 30.0
                      StopAfterTimeouts = 2
                      Jobs = 1
                      Cases = cases }

                Assert.Equal(0, BorrowMatrixEngine.buildPlan compiler plan)
                Assert.Equal(2, requests.Count)

                for case in cases do
                    let outcome =
                        JsonNode.Parse(File.ReadAllText(Path.Combine(case.Directory, "outcome.json")))

                    Assert.Equal("rejected", outcome["kind"].GetValue<string>()))

    [<Fact>]
    member _.``resolved authority refuses a package absent from the current request``() =
        Helpers.withArtifactRoot "borrow-matrix-wrong-grant" (fun directory ->
            let source = Path.Combine(directory, "src")
            Directory.CreateDirectory source |> ignore
            File.WriteAllText(Path.Combine(source, "main.buk"), "module Main; export func Main(): i32 { return 42; }")
            let manifest = Path.Combine(directory, "buk.toml")

            File.WriteAllText(
                manifest,
                "[package]\nname = \"matrix-no-request\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
            )

            match Service.grantResolvedAuthority manifest [ "matrix-other-root" ] with
            | Error(InfrastructureFailure message) ->
                Assert.Equal("resolved authority package was not requested: matrix-other-root", message)
            | other -> failwithf "expected an unrequested package refusal, got %A" other)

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
                   Kind = "file"
                   Directory = directory
                   Manifest = Some(Path.Combine(directory, "buk.toml"))
                   Dependencies = []
                   Explain = false }
                : BorrowMatrixEngine.PlannedCase)

            let recorded (case: BorrowMatrixEngine.PlannedCase) =
                JsonNode.Parse(File.ReadAllText(Path.Combine(case.Directory, "outcome.json")))

            let compiler build : BorrowMatrixEngine.Compiler =
                { RequireNativeEvidence = false
                  Grant = fun _ _ _ -> failwith "no grant is asked"
                  Build = build
                  ExplainBorrow = fun _ _ -> failwith "no explanation is asked" }

            try
                // Compiles that do not finish within the limit: they wait for the end of the test, and
                // for at most two minutes, so a broken limit fails this test instead of hanging it.
                let hanging = [ for index in 1..4 -> planned $"hanging-{index}" ]

                let plan: BorrowMatrixEngine.Plan =
                    { CaseLimit = TimeSpan.FromSeconds 1.0
                      StopAfterTimeouts = 2
                      Jobs = 1
                      Cases = hanging }

                let timer = Stopwatch.StartNew()

                let timedOut =
                    BorrowMatrixEngine.buildPlan
                        (compiler (fun _ _ _ ->
                            release.Wait(TimeSpan.FromMinutes 2.0) |> ignore

                            { ExitCode = 1
                              Stdout = ""
                              Stderr = "" }))
                        plan

                Assert.True(timer.Elapsed < TimeSpan.FromSeconds 30.0, $"the timed-out plan took {timer.Elapsed}")
                Assert.Equal(2, timedOut)
                let nodes = hanging |> List.map recorded
                let kinds = nodes |> List.map (fun node -> node["kind"].GetValue<string>())
                Assert.Equal<string list>([ "internal"; "internal"; "tool-error"; "tool-error" ], List.sort kinds)

                for node in nodes do
                    let failure = node["failure"].GetValue<string>()

                    if node["kind"].GetValue<string>() = "internal" then
                        Assert.Equal("timed out after 1 s: bukc build did not finish", failure)
                        Assert.True(node["seconds"].GetValue<float>() >= 1.0)
                    else
                        Assert.Equal("not built: the engine stopped after 2 compile(s) timed out", failure)

                // A compile that throws is the engine's failure, never a verdict.
                let throwing = planned "throwing"

                let throwingTimedOut =
                    BorrowMatrixEngine.buildCaseWith
                        (compiler (fun _ _ _ -> failwith "broken engine"))
                        (TimeSpan.FromSeconds 30.0)
                        throwing

                Assert.False throwingTimedOut
                let node = recorded throwing
                Assert.Equal("tool-error", node["kind"].GetValue<string>())
                Assert.Contains("broken engine", node["failure"].GetValue<string>())
            finally
                release.Set())

    [<Fact>]
    member _.``outcomes are identical for any worker count and for shards that share their workers``() =
        Helpers.withArtifactRoot "borrow-matrix-worker-count" (fun artifacts ->
            let names = [ for index in 0..11 -> $"case-{index:D2}" ]

            // A fake compiler whose answer depends only on the case: rejections with two diagnostics
            // and an internal error, so every outcome kind the classes judge has a case.
            let answer (manifest: string) =
                let index = int ((Path.GetFileName(Path.GetDirectoryName manifest)).Substring 5)

                match index % 3 with
                | 0 -> InfrastructureFailure "fake compiler fault"
                | rest ->
                    UserDiagnostics
                        [ { Id = (if rest = 1 then "SEM202" else "SEM351")
                            Category = DiagnosticCategory.Semantic
                            Stage = "borrow-matrix-test"
                            FileId = None
                            Range = None
                            Message = $"rejection {index}"
                            Related = []
                            Fixes = []
                            Notes = [] } ]

            let compiler: BorrowMatrixEngine.Compiler =
                { RequireNativeEvidence = false
                  Grant = fun _ _ _ -> failwith "no grant is asked"
                  Build = fun _ manifest _ -> BorrowMatrixEngine.buildFailure manifest (answer manifest)
                  ExplainBorrow = fun _ _ -> failwith "no explanation is asked" }

            let plan run jobs : BorrowMatrixEngine.Plan =
                { CaseLimit = TimeSpan.FromSeconds 30.0
                  StopAfterTimeouts = 2
                  Jobs = jobs
                  Cases =
                    [ for name in names ->
                          let directory = Path.Combine(artifacts, run, name)
                          Directory.CreateDirectory directory |> ignore

                          { Id = name
                            Kind = "file"
                            Directory = directory
                            Manifest = Some(Path.Combine(directory, "buk.toml"))
                            Dependencies = []
                            Explain = false } ] }

            // Each run builds under its own directory; a path in an outcome names it as <run>.
            let records run =
                let directory =
                    JsonValue.Create(Path.Combine(artifacts, run)).ToJsonString().Trim('"')

                [ for name in names ->
                      (BorrowMatrixEngineParity.outcomeRecord (Path.Combine(artifacts, run, name, "outcome.json")))
                          .ToJsonString()
                          .Replace(directory, "<run>") ]

            Assert.Equal(0, BorrowMatrixEngine.buildPlan compiler (plan "one" 1))
            Assert.Equal(0, BorrowMatrixEngine.buildPlan compiler (plan "four" 4))

            // Two shards build concurrently with three workers they share, as the S3 sample's do.
            let sharded = plan "sharded" 3
            let shared = BorrowMatrixEngine.workers sharded

            [ for shard in 0..1 ->
                  Task.Run(fun () ->
                      BorrowMatrixEngine.buildWith
                          shared
                          compiler
                          { sharded with
                              Cases =
                                  sharded.Cases
                                  |> List.indexed
                                  |> List.filter (fun (index, _) -> index % 2 = shard)
                                  |> List.map snd }
                      |> ignore) ]
            |> Array.ofList
            |> Task.WaitAll

            let expected = records "one"
            Assert.Equal<string list>(expected, records "four")
            Assert.Equal<string list>(expected, records "sharded")
            Assert.Contains(expected, fun record -> record.Contains "\"kind\":\"internal\"")
            Assert.Contains(expected, fun record -> record.Contains "SEM202")
            Assert.Contains(expected, fun record -> record.Contains "SEM351"))

    [<Fact>]
    member _.``shards that share their workers build at most Jobs cases at once and share the timeout stop``() =
        Helpers.withArtifactRoot "borrow-matrix-shared-workers" (fun artifacts ->
            let planned run name : BorrowMatrixEngine.PlannedCase =
                let directory = Path.Combine(artifacts, run, name)
                Directory.CreateDirectory directory |> ignore

                { Id = name
                  Kind = "file"
                  Directory = directory
                  Manifest = Some(Path.Combine(directory, "buk.toml"))
                  Dependencies = []
                  Explain = false }

            let rejected manifest =
                BorrowMatrixEngine.buildFailure
                    manifest
                    (UserDiagnostics
                        [ { Id = "SEM202"
                            Category = DiagnosticCategory.Semantic
                            Stage = "borrow-matrix-test"
                            FileId = None
                            Range = None
                            Message = "a rejection"
                            Related = []
                            Fixes = []
                            Notes = [] } ])

            let compiler build : BorrowMatrixEngine.Compiler =
                { RequireNativeEvidence = false
                  Grant = fun _ _ _ -> failwith "no grant is asked"
                  Build = build
                  ExplainBorrow = fun _ _ -> failwith "no explanation is asked" }

            let shard (plan: BorrowMatrixEngine.Plan) (index: int) =
                { plan with
                    Cases =
                        plan.Cases
                        |> List.indexed
                        |> List.filter (fun (at, _) -> at % 2 = index)
                        |> List.map snd }

            // Two shards with eight slow compiles each build concurrently over shared workers of Jobs 2:
            // at no moment do more than two compiles run.
            let running = ref 0
            let peak = ref 0

            let slow =
                compiler (fun _ manifest _ ->
                    let now = Threading.Interlocked.Increment(&running.contents)

                    lock peak (fun () -> peak.Value <- max peak.Value now)
                    Threading.Thread.Sleep 100
                    Threading.Interlocked.Decrement(&running.contents) |> ignore
                    rejected manifest)

            let bounded: BorrowMatrixEngine.Plan =
                { CaseLimit = TimeSpan.FromSeconds 30.0
                  StopAfterTimeouts = 2
                  Jobs = 2
                  Cases = [ for index in 0..15 -> planned "bounded" $"case-{index:D2}" ] }

            let shared = BorrowMatrixEngine.workers bounded

            [| for index in 0..1 ->
                   Task.Run(fun () -> BorrowMatrixEngine.buildWith shared slow (shard bounded index) |> ignore) |]
            |> Task.WaitAll

            Assert.InRange(peak.Value, 1, 2)

            // A compile that times out in one shard stops the other shard's later cases too.
            use release = new Threading.ManualResetEventSlim(false)

            try
                let stopping: BorrowMatrixEngine.Plan =
                    { CaseLimit = TimeSpan.FromSeconds 1.0
                      StopAfterTimeouts = 1
                      Jobs = 1
                      Cases = [ for index in 0..5 -> planned "stopping" $"case-{index:D2}" ] }

                let shared = BorrowMatrixEngine.workers stopping

                let hanging =
                    compiler (fun _ _ _ ->
                        release.Wait(TimeSpan.FromMinutes 2.0) |> ignore

                        { ExitCode = 1
                          Stdout = ""
                          Stderr = "" })

                Assert.Equal(1, BorrowMatrixEngine.buildWith shared hanging (shard stopping 0))
                Assert.Equal(1, BorrowMatrixEngine.buildWith shared slow (shard stopping 1))

                for case in (shard stopping 1).Cases do
                    let outcome =
                        JsonNode.Parse(File.ReadAllText(Path.Combine(case.Directory, "outcome.json")))

                    Assert.Equal("tool-error", outcome["kind"].GetValue<string>())

                    Assert.Equal(
                        "not built: the engine stopped after 1 compile(s) timed out",
                        outcome["failure"].GetValue<string>()
                    )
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

    [<Fact>]
    member _.``case directory names are capped unique deterministic and launchable from a deep checkout``() =
        // BP-R26: the runner's self-test checks Get-SafeName over every current matrix store id
        // plus constructed shared-prefix ids, and computes the deepest process-launch path
        // (<case>/out/probe.exe, <case>/pkg) for a 120-character checkout root.
        let exitCode, output =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromMinutes 5.0)
                [ BorrowMatrixTools.script "borrow-matrix.ps1"; "selftest" ]

        Assert.True((exitCode = 0), $"borrow-matrix.ps1 selftest exited {exitCode}: {output}")

        let line =
            Text.RegularExpressions.Regex.Match(
                output,
                @"safe-name: (?<ids>[0-9]+) ids, cap (?<cap>[0-9]+), deepest launch path (?<deepest>[0-9]+) of 259"
            )

        Assert.True(line.Success, output)
        Assert.True(int line.Groups["ids"].Value > 1000, output)
        Assert.Equal("32", line.Groups["cap"].Value)
        Assert.True(int line.Groups["deepest"].Value <= 259, output)
        Assert.DoesNotContain("FAIL safe name", output)

// BorrowMatrixSnapshotEngineTests and BorrowMatrixArtifactEngineTests hold the longest engine-agreement
// tests, each class its own xUnit collection, so they run beside the other tool tests.
[<Trait("Category", "BorrowMatrix")>]
type BorrowMatrixSnapshotEngineTests() =
    [<Fact>]
    member _.``an in-process snapshot records what a command-line snapshot records``() =
        Helpers.withArtifactRoot "borrow-matrix-engines" (fun artifacts ->
            let runner = BorrowMatrixTools.script "borrow-matrix.ps1"
            let limit = TimeSpan.FromMinutes 20.0
            // A store file case and two store source-free cases, and, under memory-safety, an
            // accepted file case (explained), a rejected file case and an accepted corpus package case.
            let cases =
                [ "tests/borrow-matrix/audit/b1/a01-straight.buk"
                  "tests/borrow-matrix/audit/sf1/access-summary-disjoint"
                  "tests/borrow-matrix/audit/sf1/callable-apply"
                  "tests/corpus/run/memory-safety/g4a2-w3-self-assign-copy-valid.buk"
                  "tests/corpus/fail/memory-safety/g4a2-w4-local-assign-explicit-take-copy.buk"
                  "tests/corpus/run/memory-safety/g10r2/source-free-scalar" ]
                |> String.concat ","

            let snapshot name engine =
                let output = Path.Combine(artifacts, name)

                let exitCode, text =
                    BorrowMatrixTools.pwsh
                        limit
                        ([ runner; "snapshot"; "-Path"; cases; "-Jobs"; "2"; "-Output"; output ] @ engine)

                Assert.True((exitCode = 0), $"borrow-matrix.ps1 snapshot ({name}) exited {exitCode}: {text}")
                Path.Combine(output, "snapshot.json")

            let bukc = Helpers.compilerPath ()

            let inProcess = snapshot "in-process" []
            let commandLine = snapshot "command-line" [ "-Bukc"; bukc ]

            use document = JsonDocument.Parse(File.ReadAllText inProcess)
            let root = document.RootElement
            Assert.Equal("in-process", root.GetProperty("compiler").GetProperty("engine").GetString())

            let records =
                [ for case in root.GetProperty("cases").EnumerateArray() -> case.GetProperty("id").GetString(), case ]
                |> Map.ofList

            Assert.Equal(6, records.Count)

            Assert.Equal(
                "rejected",
                records["tests/borrow-matrix/audit/b1/a01-straight.buk"].GetProperty("outcome").GetString()
            )

            let outcomeOf (id: string) =
                records[id].GetProperty("outcome").GetString()

            Assert.Equal("accepted", outcomeOf "tests/corpus/run/memory-safety/g4a2-w3-self-assign-copy-valid.buk")

            Assert.Equal(
                "rejected",
                outcomeOf "tests/corpus/fail/memory-safety/g4a2-w4-local-assign-explicit-take-copy.buk"
            )

            Assert.Equal("accepted", outcomeOf "tests/corpus/run/memory-safety/g10r2/source-free-scalar")

            // An accepted case under memory-safety is explained; a store case is not.
            let explained =
                records["tests/corpus/run/memory-safety/g4a2-w3-self-assign-copy-valid.buk"].GetProperty("explain")

            Assert.Equal(JsonValueKind.String, explained.ValueKind)
            Assert.DoesNotContain(artifacts.Replace('\\', '/'), explained.GetString().Replace('\\', '/'))

            Assert.Equal(
                JsonValueKind.Null,
                records["tests/borrow-matrix/audit/sf1/callable-apply"].GetProperty("explain").ValueKind
            )

            let rejected =
                records["tests/corpus/fail/memory-safety/g4a2-w4-local-assign-explicit-take-copy.buk"]
                    .GetProperty("diagnostics")

            Assert.True(rejected.GetArrayLength() > 0)
            Assert.Equal(JsonValueKind.Object, rejected[0].GetProperty("position").ValueKind)

            let compared, comparison =
                BorrowMatrixTools.pwsh limit [ runner; "compare"; "-Baseline"; commandLine; "-Output"; inProcess ]

            Assert.True((compared = 0), $"the in-process snapshot differs from the command line's: {comparison}")

            // Beyond the snapshot, each case's whole outcome record (all but its seconds) is the same.
            // The case directory is the runner's (Get-SafeName, BP-R26), read from the plan that
            // records it beside the full id; both engines name a case's directory the same way.
            use inProcessPlan =
                JsonDocument.Parse(File.ReadAllText(Path.Combine(artifacts, "in-process", "plan.json")))

            let directories =
                [ for case in inProcessPlan.RootElement.GetProperty("cases").EnumerateArray() ->
                      case.GetProperty("id").GetString(), Path.GetFileName(case.GetProperty("directory").GetString()) ]
                |> Map.ofList

            for id in records.Keys do
                let safe = directories[id]

                let recorded engine =
                    BorrowMatrixEngineParity.outcomeRecord (
                        Path.Combine(artifacts, engine, "cases", safe, "outcome.json")
                    )

                Assert.True(
                    JsonNode.DeepEquals(recorded "in-process", recorded "command-line"),
                    $"""{id}: in-process {recorded "in-process"} differs from command-line {recorded "command-line"}"""
                ))

[<Trait("Category", "BorrowMatrix")>]
type BorrowMatrixArtifactEngineTests() =
    [<Fact; Trait("Category", "Native")>]
    member _.``both real engines retain payload deployment and selected SDK occurrence witnesses``() =
        if OperatingSystem.IsWindows() then
            let root = LinkReceiptFixture.createPayload ()
            LinkReceiptFixture.addSdkOccurrences root

            LinkReceiptFixture.write
                root
                "app/src/main.buk"
                "// expect-verdict: accept 42\nmodule Main; export func Main(): i32 { return 42; }"

            for engine, selector in [ "in-process", []; "command-line", [ "-Bukc"; Helpers.compilerPath () ] ] do
                let output = Path.Combine(root, engine)

                let code, text =
                    BorrowMatrixTools.pwsh
                        (TimeSpan.FromMinutes 5.0)
                        ([ BorrowMatrixTools.script "borrow-matrix.ps1"; "snapshot" ]
                         @ selector
                         @ [ "-Jobs"; "1"; "-Path"; Path.Combine(root, "app"); "-Output"; output ])

                File.WriteAllText(Path.Combine(root, engine + "-snapshot.log"), text)
                Assert.True((code = 0), text)

                let planPath =
                    Path.Combine(
                        output,
                        if engine = "command-line" then
                            "chunk-0.json"
                        else
                            "plan.json"
                    )

                use plan = JsonDocument.Parse(File.ReadAllText planPath)
                let cases = plan.RootElement.GetProperty("cases").EnumerateArray() |> Seq.toList
                let case = Assert.Single cases
                let directory = case.GetProperty("directory").GetString()

                use outcome =
                    JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "outcome.json")))

                Assert.Equal("accepted", outcome.RootElement.GetProperty("kind").GetString())
                Assert.Equal(42, outcome.RootElement.GetProperty("runExit").GetInt32())
                Assert.False(Directory.Exists(Path.Combine(directory, "pkg")))
                Assert.False(Directory.Exists(Path.Combine(directory, "out")))

                for boundary in [ "before"; "after" ] do
                    use witness =
                        JsonDocument.Parse(
                            File.ReadAllText(Path.Combine(directory, "runtime-instrumentation-" + boundary + ".json"))
                        )

                    let row = witness.RootElement.GetProperty("nativeLink")
                    Assert.Equal(3, row.GetProperty("SdkLibraries").GetArrayLength())
                    Assert.Equal(1, row.GetProperty("RuntimePayloads").GetArrayLength())
                    let payload = row.GetProperty("RuntimePayloads")[0]
                    let sourcePath = payload.GetProperty("SourcePath").GetString()
                    let deployedPath = payload.GetProperty("DeployedPath").GetString()
                    let recordedHash = payload.GetProperty("RecordedSha256").GetString()
                    Assert.Equal(recordedHash, payload.GetProperty("SourceSha256").GetString())
                    Assert.False(File.Exists deployedPath)

                    let files =
                        witness.RootElement.GetProperty(if engine = "command-line" then "files" else "nativeFiles")

                    let paths =
                        files.EnumerateArray()
                        |> Seq.map (fun item ->
                            item.GetProperty(if engine = "command-line" then "path" else "Item1").GetString())
                        |> Seq.toList

                    for path in [ sourcePath; deployedPath ] do
                        let retainedFile =
                            Assert.Single<JsonElement>(
                                files.EnumerateArray()
                                |> Seq.filter (fun item ->
                                    item.GetProperty(if engine = "command-line" then "path" else "Item1").GetString() = path)
                            )

                        let hash =
                            retainedFile.GetProperty(if engine = "command-line" then "sha256" else "Item2").GetString()

                        Assert.Equal(recordedHash, hash)

                    for sdk in row.GetProperty("SdkLibraries").EnumerateArray() do
                        let selected = sdk.GetProperty("Path").GetString()
                        Assert.True((paths |> List.filter ((=) selected) |> List.length) >= 3)

    [<Fact; Trait("Category", "Native")>]
    member _.``source-free evidence retains producer-private native and runtime payload bytes``() =
        if OperatingSystem.IsWindows() then
            let root = LinkReceiptFixture.createPayload ()
            LinkReceiptFixture.addSdkOccurrences root

            LinkReceiptFixture.write
                root
                "lib/buk.toml"
                "[package]\nname = \"receipt-lib\"\nkind = \"library\"\nroot = \"src\"\n"

            LinkReceiptFixture.write root "lib/src/lib.buk" "module Receipt.Lib; export func Read(): i32 { return 42; }"
            File.AppendAllText(LinkReceiptFixture.manifest root, "\n[dependencies]\nlib = { path = \"../lib\" }\n")

            LinkReceiptFixture.write
                root
                "consumer/main.buk"
                "module Main; import Receipt.Lib.{Read}; export func Main(): i32 { return Read(); }"

            let output = Path.Combine(root, "out")

            let code, stdout, stderr =
                BorrowMatrixArtifact.build root (LinkReceiptFixture.manifest root) output

            File.WriteAllText(Path.Combine(root, "sourcefree-build.stdout.log"), stdout)
            File.WriteAllText(Path.Combine(root, "sourcefree-build.stderr.log"), stderr)
            Assert.True((code = 0), stderr)

            for name in [ "lib"; "app" ] do
                Assert.False(Directory.Exists(Path.Combine(root, name)))

            let evidence = Path.Combine(root, "consumer-native-link.json")
            let row = NativeSupport.linkedObservation evidence

            let published =
                Path.Combine(root, "consumer", "published") + string Path.DirectorySeparatorChar

            let producer =
                NativeSupport.linkedObservation (Path.Combine(root, "producer-native-link.json"))

            let payload = row.RuntimePayloads.Head
            Assert.Equal<string>(producer.RuntimePayloads.Head.RecordedSha256, payload.RecordedSha256)

            Assert.Equal<string list>(
                producer.SdkLibraries |> List.map _.InputId,
                row.SdkLibraries |> List.map _.InputId
            )

            Assert.Equal<string option list>(
                producer.SdkLibraries |> List.map _.RecordedSha256,
                row.SdkLibraries |> List.map _.RecordedSha256
            )

            Assert.StartsWith(published, payload.SourcePath)

            for input in row.NativeInputs do
                match input.Path with
                | Some path when input.Kind <> "system" -> Assert.StartsWith(published, path)
                | _ -> ()

            Assert.Equal(3, row.SdkLibraries.Length)

            let finish =
                NativeSupport.recordRuntimeInstrumentation "poison-quarantine-v1" evidence row.OutputPath output

            let result =
                ChildProcess.run (NativeSupport.oracleRequest ()) (ProcessStartInfo(row.OutputPath))

            File.WriteAllText(
                Path.Combine(root, "sourcefree-run.json"),
                JsonSerializer.Serialize
                    {| exitCode = result.ExitCode
                       stdout = result.StandardOutput
                       stderr = result.StandardError |}
            )

            finish ()
            Assert.Equal(42, result.ExitCode)

    [<Fact>]
    member _.``published artifact engines agree after scratch producer removal and preserve stages``() =
        Helpers.withArtifactRoot "borrow-matrix-artifact-engines" (fun directory ->
            let runner = BorrowMatrixTools.script "borrow-matrix.ps1"
            let limit = TimeSpan.FromMinutes 10.0

            let snapshot name engine =
                let output = Path.Combine(directory, name)

                let code, message =
                    BorrowMatrixTools.pwsh
                        limit
                        ([ runner
                           "snapshot"
                           "-LibraryMode"
                           "published-artifact"
                           "-Jobs"
                           "2"
                           "-Path"
                           "tests/borrow-matrix/evidence/artifacts,tests/borrow-matrix/t1/closure-in-both-packages"
                           "-Output"
                           output ]
                         @ engine)

                Assert.True((code = 0), message)
                Path.Combine(output, "snapshot.json")

            let inProcess = snapshot "in-process" []
            let commandLine = snapshot "command-line" [ "-Bukc"; Helpers.compilerPath () ]

            let code, message =
                BorrowMatrixTools.pwsh limit [ runner; "compare"; "-Baseline"; inProcess; "-Output"; commandLine ]

            Assert.True((code = 0), message)
            use document = JsonDocument.Parse(File.ReadAllText inProcess)
            let rows = document.RootElement.GetProperty("cases").EnumerateArray() |> Seq.toList
            Assert.Equal(8, rows.Length)
            let closureCase = "tests/borrow-matrix/t1/closure-in-both-packages"

            let closureRow =
                rows |> List.find (fun row -> row.GetProperty("id").GetString() = closureCase)

            Assert.Equal("accepted", closureRow.GetProperty("outcome").GetString())

            Assert.Equal(
                4,
                rows
                |> List.filter (fun row -> row.GetProperty("outcome").GetString() = "accepted")
                |> List.length
            )

            for row in rows do
                let id = row.GetProperty("id").GetString()
                let evidence = row.GetProperty("execution")

                if id.EndsWith("producer-rejection", StringComparison.Ordinal) then
                    Assert.Equal("producer", row.GetProperty("stage").GetString())
                    Assert.False(evidence.GetProperty("sourceUnavailable").GetBoolean())
                    Assert.False(evidence.GetProperty("consumerImportReached").GetBoolean())
                else
                    Assert.Equal("consumer", row.GetProperty("stage").GetString())
                    Assert.True(evidence.GetProperty("sourceUnavailable").GetBoolean())
                    Assert.True(evidence.GetProperty("consumerImportReached").GetBoolean())

                    if row.GetProperty("outcome").GetString() = "accepted" then
                        let expectedExit = if id = closureCase then 42 else 43
                        Assert.Equal(expectedExit, row.GetProperty("runExit").GetInt32())
                    elif row.GetProperty("outcome").GetString() = "rejected" then
                        for diagnostic in row.GetProperty("diagnostics").EnumerateArray() do
                            let position = diagnostic.GetProperty("position")
                            Assert.Equal("consumer/main.buk", position.GetProperty("path").GetString())
                            Assert.True(position.GetProperty("line").GetInt32() > 0)

                Assert.Equal("ok", row.GetProperty("class").GetString()))

    [<Fact>]
    member _.``both engines record the same outcome of an internal error, a rejection and a timed-out compile``() =
        Helpers.withArtifactRoot "borrow-matrix-engine-parity" (fun artifacts ->
            let bukc = BorrowMatrixEngineParity.fakeCompiler artifacts
            let names = BorrowMatrixEngineParity.caseNames
            let source = Path.Combine(artifacts, "case.buk")
            File.WriteAllText(source, "// expect-verdict: reject SEM202\nmodule Main;\n")

            // Ordinary results get a bounded startup budget independent of the deliberately
            // hanging compile. Only the timeout plan uses the short deadline and stops its successor.
            let run names (seconds: int) =
                // The command-line worker with the fake bukc, in the order of the cases.
                let chunk = JsonObject()
                chunk["bukc"] <- JsonValue.Create bukc
                chunk["explain"] <- JsonValue.Create false
                chunk["caseSeconds"] <- JsonValue.Create seconds
                chunk["stopAfterTimeouts"] <- JsonValue.Create 1
                chunk["cache"] <- JsonValue.Create(Path.Combine(artifacts, "cache"))

                chunk["cases"] <-
                    JsonArray(
                        [| for name in names ->
                               let entry = JsonObject()
                               entry["path"] <- JsonValue.Create source
                               entry["kind"] <- JsonValue.Create "file"
                               entry["directory"] <- JsonValue.Create(Path.Combine(artifacts, "command-line", name))
                               entry :> JsonNode |]
                    )

                let chunkPath = Path.Combine(artifacts, $"chunk-{seconds}.json")
                File.WriteAllText(chunkPath, chunk.ToJsonString())

                let exitCode, text =
                    BorrowMatrixTools.pwsh
                        (TimeSpan.FromMinutes 5.0)
                        [ BorrowMatrixTools.script "borrow-matrix.ps1"
                          "worker"
                          "-Chunk"
                          chunkPath
                          "-RepositoryRoot"
                          BorrowMatrixTools.root ]

                Assert.True((exitCode = 0), $"the command-line worker exited {exitCode}: {text}")

                // The in-process engine with the same fake bukc behind its Compiler.
                let planned: BorrowMatrixEngine.PlannedCase list =
                    [ for name in names ->
                          let directory = Path.Combine(artifacts, "in-process", name)
                          Directory.CreateDirectory directory |> ignore

                          { Id = $"parity/{name}.buk"
                            Kind = "file"
                            Directory = directory
                            Manifest = Some(Path.Combine(directory, "pkg", "buk.toml"))
                            Dependencies = []
                            Explain = false } ]

                BorrowMatrixEngine.buildPlan
                    (BorrowMatrixEngineParity.commandLine bukc)
                    { CaseLimit = TimeSpan.FromSeconds(float seconds)
                      StopAfterTimeouts = 1
                      Jobs = 1
                      Cases = planned }
                |> ignore

            run (names |> List.take 5) 30
            run (names |> List.skip 5) 2

            let recorded engine name =
                BorrowMatrixEngineParity.outcomeRecord (Path.Combine(artifacts, engine, name, "outcome.json"))

            for name in names do
                let commandLine = recorded "command-line" name

                Assert.True(
                    JsonNode.DeepEquals(recorded "in-process" name, commandLine),
                    $"""{name}: in-process {recorded "in-process" name} differs from command-line {commandLine}"""
                )

            let failure name =
                (recorded "command-line" name).["failure"].GetValue<string>()

            // A failure that names the case directory names it <case>, and is cut after 300
            // characters behind the `bukc exit N: ` prefix.
            let infrastructure = failure "infrastructure"
            let prefix = "bukc exit 2: infrastructure: LNK006 duplicate symbol in <case>"
            Assert.StartsWith(prefix, infrastructure)
            Assert.Equal("bukc exit 2: ".Length + 303, infrastructure.Length)
            Assert.EndsWith("x...", infrastructure)
            Assert.Equal("bukc exit 1: SEM202 b is borrowed", failure "invariant")
            Assert.Equal("bukc exit 1: diagnostics: ", failure "no-diagnostic")
            Assert.Equal("rejected", (recorded "command-line" "semantic").["kind"].GetValue<string>())
            Assert.Equal("the build wrote 0 executables, not one", failure "no-output")
            Assert.Equal("timed out after 2 s: bukc build did not finish", failure "hanging")
            Assert.Equal("not built: the engine stopped after 1 compile(s) timed out", failure "after-hanging"))

// The in-process engine of `borrow-matrix.ps1 run` and `snapshot`: the runner writes the plan of the
// selected cases into the run directory, starts this test with BUK_BORROW_MATRIX_RUN naming it, and
// classifies the outcomes the engine writes. In every other test run no run is named and there is
// nothing to build, so the test returns without building. It is not skipped: VSTest writes an xUnit
// skip into the TRX without counting it as notExecuted, which the harness's test evidence rejects.
// The runner's own guard (borrow-matrix.ps1 selftest) fails a run whose engine built nothing.
[<Trait("Category", "BorrowMatrixEngine")>]
type BorrowMatrixEngineRunTests(output: ITestOutputHelper) =
    [<Fact>]
    member _.``the planned run named by BUK_BORROW_MATRIX_RUN is built in-process``() =
        match Environment.GetEnvironmentVariable BorrowMatrixEngine.RunVariable with
        | null
        | "" -> output.WriteLine $"no run named by {BorrowMatrixEngine.RunVariable}: nothing to build"
        | run ->
            let plan = BorrowMatrixEngine.readPlan run
            BorrowMatrixEngine.writeEngine run
            let timer = Stopwatch.StartNew()
            let timedOut = BorrowMatrixEngine.buildPlan BorrowMatrixEngine.inProcess plan

            output.WriteLine
                $"built {plan.Cases.Length} case(s) in-process in {timer.Elapsed.TotalSeconds:F0} s with {plan.Jobs} worker(s); {timedOut} compile(s) timed out"

// BorrowMatrixSample owns the S3 sample's one shared plan. The first shard to start runs
// `borrow-matrix.ps1 plan` once per test process (the others wait for it); the plan gives every
// case exactly one shard. Each shard class then builds its own cases with the Workers that all
// shards share, so at most the plan's Jobs cases build at once, and classifies them with
// `classify -Shard`. A failed plan step fails every shard; a missing shard class fails the others.
module internal BorrowMatrixSample =
    let private limit = TimeSpan.FromMinutes 30.0
    let private runner = BorrowMatrixTools.script "borrow-matrix.ps1"

    type Planned =
        { Root: string
          Run: string
          PlanOutput: string
          Shards: int
          Jobs: int
          Workers: BorrowMatrixEngine.Workers
          Remaining: int ref }

    /// The shard a sample shard class runs: the N of its name BorrowMatrixSampleShard<N>Tests, the
    /// one source of the index, so a class's name and the shard it builds cannot disagree.
    let shardOf (owner: Type) =
        let matched = Regex.Match(owner.Name, "^BorrowMatrixSampleShard([0-9]+)Tests$")

        if matched.Success then
            Some(int matched.Groups[1].Value)
        else
            None

    /// The shard index of every sample shard class, sorted.
    let shardClasses () =
        typeof<BorrowMatrixEngine.Plan>.Assembly.GetTypes()
        |> Array.choose shardOf
        |> Array.sort
        |> List.ofArray

    let private planned =
        lazy
            let root = Helpers.testArtifactRoot "borrow-matrix-sample"
            let run = Path.Combine(root, "run")

            let exitCode, planOutput =
                BorrowMatrixTools.pwsh limit [ runner; "plan"; "-Output"; run ]

            Assert.True((exitCode = 0), $"borrow-matrix.ps1 plan exited {exitCode}: {planOutput}")
            let plan = BorrowMatrixEngine.readPlan run
            let store = Path.Combine(BorrowMatrixTools.root, "tests", "borrow-matrix")
            let planned = plan.Cases |> List.map _.Id |> set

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

            // The shards partition the plan: one class per shard, every shard non-empty, and the
            // shards' cases disjoint with the plan's cases as their union.
            let shards, _ = BorrowMatrixEngine.readShards run
            Assert.Equal<int list>([ 0 .. shards - 1 ], shardClasses ())

            let members =
                [ for shard in 0 .. shards - 1 ->
                      let cases = (BorrowMatrixEngine.readShard run shard).Cases
                      Assert.True(not cases.IsEmpty, $"the S3 plan's shard {shard} holds no case")
                      cases |> List.map _.Id ]

            let all = List.concat members
            Assert.Equal(plan.Cases.Length, all.Length)
            Assert.Equal<Set<string>>(planned, set all)

            BorrowMatrixEngine.writeEngine run

            { Root = root
              Run = run
              PlanOutput = planOutput
              Shards = shards
              Jobs = plan.Jobs
              Workers = BorrowMatrixEngine.workers plan
              Remaining = ref shards }

    /// Builds and classifies shard `shard` of the shared plan; the last shard to pass deletes the
    /// plan's artifact root (a failure keeps it for diagnosis, as does BUK_KEEP_TEST_ARTIFACTS=1).
    let runShard (shard: int) (write: string -> unit) =
        let sample = planned.Force()
        write sample.PlanOutput
        let plan = BorrowMatrixEngine.readShard sample.Run shard
        let timer = Stopwatch.StartNew()

        let timedOut =
            BorrowMatrixEngine.buildWith sample.Workers BorrowMatrixEngine.inProcess plan

        write
            $"shard {shard} of {sample.Shards}: built {plan.Cases.Length} case(s) in-process in {timer.Elapsed.TotalSeconds:F0} s; {sample.Jobs} worker(s) shared by all shards; case limit {plan.CaseLimit.TotalSeconds:F0} s, {timedOut} timed out in the run so far"

        let classified, report =
            BorrowMatrixTools.pwsh limit [ runner; "classify"; "-Output"; sample.Run; "-Shard"; string shard ]

        write report

        let reportText =
            let path = Path.Combine(sample.Run, $"shard-{shard}", "report.md")
            if File.Exists path then File.ReadAllText path else ""

        for line in reportText.Split('\n') do
            if line.StartsWith("Slowest compile:", StringComparison.Ordinal) then
                write line

        let notOk =
            let start = reportText.IndexOf("## Cases that are not ok", StringComparison.Ordinal)
            if start < 0 then "" else reportText.Substring start

        Assert.True(
            (classified = 0),
            $"borrow-matrix.ps1 classify -Shard {shard} exited {classified}: {report}\n{notOk}"
        )

        if
            Threading.Interlocked.Decrement(&sample.Remaining.contents) = 0
            && Environment.GetEnvironmentVariable "BUK_KEEP_TEST_ARTIFACTS" <> "1"
        then
            Helpers.tryDeleteTree (DirectoryInfo sample.Root)

/// One shard of the S3 sample. Each concrete class below is its own xUnit collection, so the shards
/// run in parallel with the rest of the suite. A class runs the shard its name gives
/// (BorrowMatrixSample.shardOf); BorrowMatrixSample checks that the classes name every shard of the
/// plan exactly once.
[<AbstractClass>]
type BorrowMatrixSampleShardTests(output: ITestOutputHelper) =
    [<Fact>]
    member this.``the S3 sample shard of the borrow matrix has no internal error, wrong code or tool error``() =
        match BorrowMatrixSample.shardOf (this.GetType()) with
        | Some shard -> BorrowMatrixSample.runShard shard output.WriteLine
        | None -> failwithf "%s is not named BorrowMatrixSampleShard<N>Tests" (this.GetType().Name)

[<Trait("Category", "BorrowMatrixSample")>]
[<Trait("Slice", "borrow")>]
type BorrowMatrixSampleShard0Tests(output: ITestOutputHelper) =
    inherit BorrowMatrixSampleShardTests(output)

[<Trait("Category", "BorrowMatrixSample")>]
[<Trait("Slice", "borrow")>]
type BorrowMatrixSampleShard1Tests(output: ITestOutputHelper) =
    inherit BorrowMatrixSampleShardTests(output)

[<Trait("Category", "BorrowMatrixSample")>]
[<Trait("Slice", "borrow")>]
type BorrowMatrixSampleShard2Tests(output: ITestOutputHelper) =
    inherit BorrowMatrixSampleShardTests(output)

[<Trait("Category", "BorrowMatrixSample")>]
[<Trait("Slice", "borrow")>]
type BorrowMatrixSampleShard3Tests(output: ITestOutputHelper) =
    inherit BorrowMatrixSampleShardTests(output)
