// What this file is:
// IncrementalParity, the incremental parity comparator of PERF-IDENTITY-001 (T4.1(b)): the
// engine every later task of the sprint uses to prove that reuse returns exactly what a clean
// build returns. It holds no tests (IncrementalParityTests holds the pins).
// What it does:
// Runs an edit script (insert text before a file's first declaration, replace text, write a
// file, revert) over a package through one retained compile context, the process-lifetime
// products a compile host keeps between requests (one LibraryCompilationMemo and one private
// persistent store), and after every step builds the same tree in a fresh context (a new memo
// and a new empty store). It compares, exactly: the outcome and exit code, the diagnostics
// document and human lines, the request's warnings, every output file (objects and executables
// by bytes, `.bki` files by their signature-free projection payload), the run of the executable
// where the pin runs, and the request's work totals (ruling R11: every limit the request charged;
// an ordinary build charges inference-work only, mir-work and verify-work being charged by
// aggregate sessions, ruling R65). Each step also returns the retained request's QueryExecutor and
// counters (ruling R10), so a later task asserts its own reuse.
// Why and how:
// Every reuse of the sprint is wrong if an identity shifts under an unrelated edit, and a clean
// build of the same tree is the oracle. A context is only fresh if every cross-request product
// hangs off the memo the build is given (ruling R30), so the session is built from the context's
// memo, never from LibraryCompilationMemo.shared, and a failed build still returns its
// QueryExecutor (ruling R29). A tree whose source equals an earlier state of the script (a
// revert, or the first build, which runs in a fresh context) compares against that state's clean
// result instead of building it again.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Semantics
open Buk.SourceSyntax

module internal IncrementalParity =
    /// One edit of a script. Paths are relative to the package directory (the manifest's).
    type Edit =
        /// Inserts text right after the module header and imports, before the first declaration
        /// and its doc comments.
        | InsertBeforeFirstDeclaration of file: string * text: string
        /// Replaces the one occurrence of `before` (asserted exactly once) with `after`.
        | Replace of file: string * before: string * after: string
        /// Replaces a whole file.
        | Write of file: string * text: string
        /// Restores every file the script touched to its original bytes.
        | Revert

    /// One step: its edits, then (when Regrant) the pin's authority grant is issued again, as
    /// an edit of a Std package needs.
    type Step =
        { Name: string
          Edits: Edit list
          Regrant: bool }

    /// How a pin runs its executable: arguments, in the package directory, with empty stdin.
    type RunSpec = { Arguments: string list }

    /// A materialized package under test.
    type Pin =
        {
            Name: string
            /// The test artifact root: contexts and outputs live under `<Root>/parity`.
            Root: string
            Manifest: string
            /// Issues the pin's authority grant (None when the package needs none).
            Grant: (unit -> unit) option
            Run: RunSpec option
        }

    /// What one build of one tree produced.
    type Observation =
        { Exit: int
          Diagnostics: string
          Lines: string list
          Warnings: string
          Files: (string * string) list
          Run: (int * string * string) option
          Capacity: QueryCapacity option
          Work: (string * int64) list }

    /// One step of a script: the retained context's and the fresh context's observations, and
    /// the retained request's QueryExecutor (None only when the build failed before its work
    /// existed) for reuse assertions.
    type StepReport =
        { Step: string
          Retained: Observation
          Clean: Observation
          Queries: QueryExecutor option }

    /// A retained or fresh compile context: the process-lifetime products of a compile host.
    type Context =
        { Memo: LibraryCompilationMemo.LibraryMemo
          Store: string }

    let private utf8 = UTF8Encoding(false)

    let private sha256 (bytes: byte array) =
        Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

    let private readText (path: string) = utf8.GetString(File.ReadAllBytes path)

    let private writeText (path: string) (text: string) =
        File.WriteAllBytes(path, utf8.GetBytes text)

    /// The package's member files in package-space order (ordinal relative path, the order of
    /// PackageSources), relative to the package directory.
    let memberFiles (manifest: string) =
        let directory = Path.GetDirectoryName manifest

        Directory.GetFiles(Path.Combine(directory, "src"), "*.buk", SearchOption.AllDirectories)
        |> Array.map (fun path -> Path.GetRelativePath(directory, path).Replace('\\', '/'))
        |> Array.sortWith (fun left right -> String.CompareOrdinal(left, right))
        |> Array.toList

    /// The package's first member file in package-space order: an insertion there shifts the
    /// package-space offsets of every later file.
    let firstFile manifest = memberFiles manifest |> List.head

    /// The offset right after the module header and its imports (the `;` that ends the last
    /// of them), found from the parser's tokens.
    let headerEnd (text: string) =
        let tree = Helpers.parse text

        let tokens =
            tree.Lexemes
            |> Array.choose (function
                | Token token -> Some token
                | Trivia _ -> None)

        let statementEnd start =
            let rec find index =
                if index >= tokens.Length then
                    failwith "a module header statement has no `;`"
                elif tokens[index].Kind = Semicolon then
                    index
                else
                    find (index + 1)

            find start

        let moduleIndex =
            tokens
            |> Array.tryFindIndex (fun token -> token.Kind = ModuleKeyword)
            |> Option.defaultWith (fun () -> failwith "the file has no module header")

        let rec imports last =
            if last + 1 < tokens.Length && tokens[last + 1].Kind = ImportKeyword then
                imports (statementEnd (last + 1))
            else
                last

        let last = imports (statementEnd moduleIndex)
        TextRange.finish tokens[last].Range

    /// Applies one script (a sequence of steps) with exact edit checks; `originals` keeps each
    /// touched file's first bytes so Revert restores them.
    type private Tree(directory: string) =
        let originals = Dictionary<string, string>(StringComparer.Ordinal)

        let path (file: string) =
            Path.GetFullPath(Path.Combine(directory, file))

        let touch file =
            let full = path file

            if not (originals.ContainsKey full) then
                originals[full] <- readText full

            full

        member _.Apply(edit: Edit) =
            match edit with
            | InsertBeforeFirstDeclaration(file, text) ->
                let full = touch file
                let current = readText full
                let offset = headerEnd current
                writeText full (current.Insert(offset, "\n" + text))
            | Replace(file, before, after) ->
                let full = touch file
                let current = readText full
                let first = current.IndexOf(before, StringComparison.Ordinal)

                if first < 0 || current.IndexOf(before, first + 1, StringComparison.Ordinal) >= 0 then
                    failwithf "%s: the replaced text must occur exactly once: %s" file before

                writeText full (current.Substring(0, first) + after + current.Substring(first + before.Length))
            | Write(file, text) -> writeText (touch file) text
            | Revert ->
                for entry in originals do
                    writeText entry.Key entry.Value

        /// The tree's source identity: every touched file whose text differs from its original.
        /// Equal identities are equal trees (untouched files never change).
        member _.Identity() =
            originals
            |> Seq.choose (fun entry ->
                let current = readText entry.Key

                if current = entry.Value then
                    None
                else
                    Some(entry.Key + "=" + sha256 (utf8.GetBytes current)))
            |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right))
            |> String.concat "\n"

    let private context (directory: string) =
        { Memo = LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity
          Store = directory }

    // A CLI or compile-host request (UserStore) whose persistent store is the context's and whose
    // key directory is the pin's; output and warnings are captured.
    let private request (pin: Pin) (context: Context) (error: TextWriter) =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        variables["BUK_CACHE_DIR"] <- context.Store
        variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(pin.Root, "parity", "keys")
        variables.Remove "BUK_CACHE_MAX_BYTES" |> ignore

        { request with
            Environment =
                BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                |> Helpers.get
            Output = TextWriter.Null
            Error = error
            Warnings = RequestWarnings error
            UserStore = true }

    // The session of the host's `build --profile baseline` route, over the context's memo.
    let private session limits (context: Context) (request: BuildRequest) manifest =
        Abi.loaderProfile "baseline"
        |> Result.mapError InfrastructureFailure
        |> Result.bind (CompilationHost.loadWorkspace request limits manifest)
        |> Result.bind (fun (snapshot, linker) ->
            PackageCompilation.sessionFromSnapshot
                context.Memo
                request
                (QueryExecutor(limits, measure = true))
                snapshot
            |> Result.map (fun session -> session, linker))

    let private execute (executable: string) (directory: string) (run: RunSpec) =
        let start =
            ProcessStartInfo(
                executable,
                run.Arguments,
                UseShellExecute = false,
                WorkingDirectory = directory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = utf8,
                StandardErrorEncoding = utf8
            )

        use child = Process.Start start
        child.StandardInput.Close()
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()

        if not (child.WaitForExit(TimeSpan.FromMinutes 2.0)) then
            child.Kill true
            failwithf "incremental parity executable did not exit within two minutes: %s" executable

        child.ExitCode, output.Result, error.Result

    let private work (queries: QueryExecutor option) =
        match queries with
        | Some queries -> queries.Statistics().RequestWork |> Map.toList
        | None -> []

    /// Builds the pin's current tree through `context` into `output` and observes everything
    /// the comparator compares, the request's work measured as `measure` says (ruling R92 Q4:
    /// aggregate mode charges mir-work and verify-work, AUDIT B6a).
    let observeWithLimits limits measure (pin: Pin) (context: Context) (output: string) =
        let error = new StringWriter()
        let request = request pin context error

        let files () =
            if Directory.Exists output then
                NativeOutputParity.fileHashes "out" output |> Array.toList
            else
                []

        // A retained context builds every step into one directory, as a host serving
        // `build --out` again does; a failed build publishes nothing and leaves the previous
        // outputs in place, so a failure is observed by what it changed there.
        let before = files ()

        let result =
            NativeBuild.buildWithSessionMeasured
                context.Memo
                { Inspect = false }
                (session limits context request pin.Manifest)
                true
                output
                measure

        match result with
        | Ok(artifact, queries) ->
            let run =
                pin.Run
                |> Option.map (execute artifact.ExecutablePath (Path.GetDirectoryName pin.Manifest))

            { Exit = 0
              Diagnostics = ""
              Lines = []
              Warnings = error.ToString()
              Files = files ()
              Run = run
              Capacity = None
              Work = work (Some queries) },
            Some queries
        | Error(failure, queries) ->
            let rootSource () =
                Service.rootDiagnosticSourceFor request pin.Manifest

            { Exit = Program.exitCode failure
              Diagnostics = Program.failureDocument rootSource failure
              Lines = Program.failureLines request.WorkingDirectory rootSource failure
              Warnings = error.ToString()
              Files =
                let previous = Map.ofList before
                let after = files ()
                let present = after |> List.map fst |> Set.ofList

                [ yield! after |> List.filter (fun (name, hash) -> previous.TryFind name <> Some hash)
                  yield!
                      before
                      |> List.filter (fun (name, _) -> not (present.Contains name))
                      |> List.map (fun (name, _) -> name, "deleted") ]
              Run = None
              Capacity =
                match failure with
                | CompilationCapacity capacity -> Some capacity
                | _ -> None
              Work = work queries },
            queries

    /// Default-limit builds use the same observation route.
    let observeWith measure pin context output =
        observeWithLimits QueryLimits.defaults measure pin context output

    /// One build through `context` with ordinary measurement.
    let observe pin context output =
        observeWith WorkMeasure.Measured pin context output

    let private shorten (text: string) =
        if text.Length <= 2000 then
            text
        else
            text.Substring(0, 2000) + "..."

    /// Every field in which a retained observation differs from the clean one, described; empty
    /// when they are equal.
    let differences (retained: Observation) (clean: Observation) =
        [ if retained.Exit <> clean.Exit then
              $"exit: retained {retained.Exit}, clean {clean.Exit}"
          if retained.Diagnostics <> clean.Diagnostics then
              $"diagnostics:\n  retained {shorten retained.Diagnostics}\n  clean    {shorten clean.Diagnostics}"
          if retained.Lines <> clean.Lines then
              $"""diagnostic lines:
  retained {shorten (String.concat "\n" retained.Lines)}
  clean    {shorten (String.concat "\n" clean.Lines)}"""
          if retained.Warnings <> clean.Warnings then
              $"warnings:\n  retained {shorten retained.Warnings}\n  clean    {shorten clean.Warnings}"
          if retained.Files <> clean.Files then
              let retainedFiles = Map.ofList retained.Files
              let cleanFiles = Map.ofList clean.Files

              let names =
                  Seq.append retainedFiles.Keys cleanFiles.Keys
                  |> Seq.distinct
                  |> Seq.filter (fun name -> retainedFiles.TryFind name <> cleanFiles.TryFind name)
                  |> String.concat ", "

              $"files: {names}"
          if retained.Run <> clean.Run then
              $"run: retained %A{retained.Run}, clean %A{clean.Run}"
          if retained.Capacity <> clean.Capacity then
              $"capacity: retained %A{retained.Capacity}, clean %A{clean.Capacity}"
          if retained.Work <> clean.Work then
              $"work: retained %A{retained.Work}, clean %A{clean.Work}" ]

    /// A request counter of a step's retained build (0 when absent or not counted).
    let counter (name: string) (report: StepReport) =
        report.Queries
        |> Option.bind (fun queries -> queries.Counters() |> List.tryFind (fun (key, _) -> key = name))
        |> Option.map snd
        |> Option.defaultValue 0L

    /// How many times a measured phase ran in a step's retained build.
    let calls (name: string) (report: StepReport) =
        report.Queries
        |> Option.map (fun queries ->
            queries.PhaseRecords()
            |> List.filter (fun phase -> phase.Name = name)
            |> List.sumBy _.CallCount)
        |> Option.defaultValue 0L

    /// Runs `steps` over the pin through one retained context. The first build (step "initial")
    /// runs before any edit in the still-fresh context; every later step is compared with a
    /// fresh-context build of the same tree, and a difference fails with every differing field.
    /// `retainedObserve` builds through the retained context: `observe` itself, or in the
    /// comparator's self-tests a stand-in that returns a stale observation.
    let runWithMeasureAndLimits limits measure retainedObserve (pin: Pin) (steps: Step list) =
        let parity = Path.Combine(pin.Root, "parity")
        let retained = context (Path.Combine(parity, "retained", "store"))
        LibraryCompilationMemo.retainWorkspaces retained.Memo LibraryCompilationMemo.defaultWorkspaces
        let retainedOutput = Path.Combine(parity, "retained", "out")
        let tree = Tree(Path.GetDirectoryName pin.Manifest)
        let clean = Dictionary<string, Observation>(StringComparer.Ordinal)
        pin.Grant |> Option.iter (fun grant -> grant ())

        let initial, initialQueries = retainedObserve pin retained retainedOutput
        clean[tree.Identity()] <- initial

        let first =
            { Step = "initial"
              Retained = initial
              Clean = initial
              Queries = initialQueries }

        let later =
            steps
            |> List.mapi (fun index step ->
                for edit in step.Edits do
                    tree.Apply edit

                if step.Regrant then
                    pin.Grant |> Option.iter (fun grant -> grant ())

                let observed, queries = retainedObserve pin retained retainedOutput
                let identity = tree.Identity()

                let expected =
                    match clean.TryGetValue identity with
                    | true, value -> value
                    | false, _ ->
                        let directory = Path.Combine(parity, $"clean-{index + 1}")
                        let fresh = context (Path.Combine(directory, "store"))

                        let value, _ =
                            observeWithLimits limits measure pin fresh (Path.Combine(directory, "out"))

                        clean[identity] <- value
                        value

                match differences observed expected with
                | [] -> ()
                | found ->
                    failwithf
                        "%s, step %s: the retained build differs from a clean build of the same tree:\n%s"
                        pin.Name
                        step.Name
                        (String.concat "\n" found)

                { Step = step.Name
                  Retained = observed
                  Clean = expected
                  Queries = queries })

        first :: later

    /// One complete limit policy applies equally to retained and clean builds.
    let runWithLimits limits measure pin steps =
        runWithMeasureAndLimits limits measure (observeWithLimits limits measure) pin steps

    let runWithMeasure measure retainedObserve pin steps =
        runWithMeasureAndLimits QueryLimits.defaults measure retainedObserve pin steps

    /// `runWithMeasure` with ordinary measurement: an ordinary build charges inference-work only.
    let runWith retainedObserve pin steps =
        runWithMeasure WorkMeasure.Measured retainedObserve pin steps

    /// `runWith observe`: the comparator over the real retained context.
    let run pin steps = runWith observe pin steps

    /// The comparator in aggregate-work mode (AUDIT B6a, rulings R11/R65/R92 Q4): every step's
    /// mir-work and verify-work must equal a clean build's.
    let runAggregate pin steps =
        runWithMeasure WorkMeasure.Aggregate (observeWith WorkMeasure.Aggregate) pin steps
