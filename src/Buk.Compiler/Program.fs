// What this file is:
// Program is the command-line entry point for the compiler host.
// What it does:
// Parses arguments through CommandLine, dispatches each command to Service or bindgen,
// prints results and presents compiler failures as human text or one JSON object.
// Why and how:
// The CLI preserves diagnostic (1), infrastructure (2), cancellation (3), capacity (4) and
// internal compiler error (5) exit categories and reports usage errors as 64, in the requested format when
// `--diagnostics json` was read before the error; semantic decisions and artifact
// construction stay with the invoked owners. Human diagnostics are located as
// path:line:column with a source excerpt when the diagnostics' source is known: a
// dependency failure carries its package source, and a request root's source is re-resolved
// from the command's manifest only when a failure needs it. Measure routes write opt-in
// nested timing JSON without changing ordinary build keys or admission. Every command runs on
// a thread of CommandStackBytes, the one stack size of a compile, which the borrow-matrix
// engine also gives its in-process compiles; failureDocument and failureLines render a failure
// for that engine as this file prints it.
namespace Buk.Compiler

open System
open System.IO
open System.Text
open System.Text.Encodings.Web
open System.Text.Json
open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

module Program =
    [<Literal>]
    let UsageExitCode = 64

    [<Literal>]
    let DiagnosticsSchema = "buk.cli-diagnostics.v1"

    /// Printed after an internal compiler error. A compiler check failed without a source
    /// diagnostic, so the program may or may not be valid; either way the report is a bug.
    [<Literal>]
    let InternalErrorHint =
        "note: a compiler check failed without a source diagnostic; this is a bukc bug whether or not the program is valid. Please report it with the source that triggered it."

    // Human output names files relative to the working directory when they lie beneath it.
    let private displayPath (workingDirectory: string) (path: string) =
        let relative = Path.GetRelativePath(workingDirectory, path)

        if
            Path.IsPathRooted relative
            || relative.StartsWith("..", StringComparison.Ordinal)
        then
            path
        else
            relative

    let private lookup (sources: DiagnosticSource list) fileId = Diagnostics.lookup sources fileId

    /// The process exit code of a compiler failure (see compiler/services-tooling.md).
    let exitCode failure =
        match failure with
        | UserDiagnostics _
        | PackageDiagnostics _ -> 1
        | InfrastructureFailure _ -> 2
        | CompilationCancelled -> 3
        | CompilationCapacity _ -> 4
        | CompilerInvariantFailure _ -> 5

    // The object goes to a terminal or a JSON reader, never into HTML, so apostrophes and
    // non-ASCII message text stay literal instead of being escaped.
    let private jsonObject (write: Utf8JsonWriter -> unit) =
        use stream = new MemoryStream()

        do
            use writer =
                new Utf8JsonWriter(stream, JsonWriterOptions(Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping))

            writer.WriteStartObject()
            writer.WriteString("schemaVersion", DiagnosticsSchema)
            write writer
            writer.WriteEndObject()

        Encoding.UTF8.GetString(stream.ToArray())

    let private writeLocation (writer: Utf8JsonWriter) (location: DiagnosticLocation option) (range: TextRange option) =
        match location with
        | Some location ->
            writer.WriteString("path", location.File)
            writer.WriteNumber("line", location.Line)
            writer.WriteNumber("column", location.Column)
            writer.WriteNumber("endLine", location.EndLine)
            writer.WriteNumber("endColumn", location.EndColumn)
        | None ->
            for name in [ "path"; "line"; "column"; "endLine"; "endColumn" ] do
                writer.WriteNull name

        match range with
        | Some range ->
            writer.WriteNumber("start", range.Start)
            writer.WriteNumber("length", range.Length)
        | None ->
            writer.WriteNull "start"
            writer.WriteNull "length"

    /// The buk.cli-diagnostics.v1 object for one compiler failure: `failure` is diagnostics,
    /// infrastructure, internal, cancelled or capacity. Coordinates are one-based; the end is the
    /// exclusive end position; start/length are the stage's UTF-16 source offsets.
    let failureJson (sources: SourceFileId -> DiagnosticSource option) failure =
        jsonObject (fun writer ->
            match failure with
            | UserDiagnostics diagnostics
            | PackageDiagnostics(_, diagnostics) ->
                writer.WriteString("failure", "diagnostics")
                writer.WriteStartArray "diagnostics"

                for diagnostic in Diagnostics.order diagnostics do
                    writer.WriteStartObject()
                    writer.WriteString("id", diagnostic.Id)
                    writer.WriteString("category", $"{diagnostic.Category}")
                    writer.WriteString("stage", diagnostic.Stage)
                    writeLocation writer (Diagnostics.tryLocation sources diagnostic) diagnostic.Range
                    writer.WriteString("message", diagnostic.Message)
                    writer.WriteStartArray "related"

                    for related, location in
                        List.zip diagnostic.Related (Diagnostics.relatedLocations sources diagnostic) do
                        writer.WriteStartObject()
                        writeLocation writer location (Some related.Span)
                        writer.WriteString("label", related.Label)
                        writer.WriteEndObject()

                    writer.WriteEndArray()
                    writer.WriteStartArray "notes"

                    for note in diagnostic.Notes do
                        writer.WriteStringValue note

                    writer.WriteEndArray()
                    writer.WriteEndObject()

                writer.WriteEndArray()
            | InfrastructureFailure message ->
                writer.WriteString("failure", "infrastructure")
                writer.WriteString("message", message)
            | CompilerInvariantFailure message ->
                writer.WriteString("failure", "internal")
                writer.WriteString("message", message)
            | CompilationCancelled -> writer.WriteString("failure", "cancelled")
            | CompilationCapacity capacity ->
                writer.WriteString("failure", "capacity")
                writer.WriteString("key", capacity.Key)
                writer.WriteString("limit", capacity.Limit)
                writer.WriteNumber("maximum", capacity.Maximum)
                writer.WriteNumber("observed", capacity.Observed))

    /// The buk.cli-diagnostics.v1 object for a malformed invocation (`failure` is usage).
    let usageJson (message: string) =
        jsonObject (fun writer ->
            writer.WriteString("failure", "usage")
            writer.WriteString("message", message))

    /// The human stderr lines for one compiler failure; `display` resolves diagnostic sources.
    let humanFailure (display: SourceFileId -> DiagnosticSource option) failure =
        match failure with
        | UserDiagnostics diagnostics
        | PackageDiagnostics(_, diagnostics) ->
            diagnostics
            |> Diagnostics.order
            |> List.map (Diagnostics.renderWithSource display)
        | InfrastructureFailure message -> [ $"infrastructure: {message}" ]
        | CompilerInvariantFailure message -> [ $"internal compiler error: {message}"; InternalErrorHint ]
        | CompilationCancelled -> [ "compilation cancelled" ]
        | CompilationCapacity capacity ->
            [ $"capacity: {capacity.Limit} limit {capacity.Maximum} exceeded at {capacity.Key}" ]

    // `rootSource` is consulted only for root UserDiagnostics that name a file, so successful
    // runs and project-level failures never reload the workspace.
    let private failureSources (rootSource: unit -> DiagnosticSource list) failure =
        match failure with
        | PackageDiagnostics(sources, _) -> lookup sources
        | UserDiagnostics diagnostics when diagnostics |> List.exists _.FileId.IsSome -> lookup (rootSource ())
        | _ -> lookup []

    /// The stderr document of one compiler failure under `--diagnostics json`; `rootSource`
    /// gives the command's root package sources.
    let failureDocument rootSource failure =
        failureJson (failureSources rootSource failure) failure

    /// The human stderr lines of one compiler failure for a command run in `workingDirectory`.
    let failureLines workingDirectory rootSource failure =
        let sources = failureSources rootSource failure

        let display fileId =
            sources fileId
            |> Option.map (fun source ->
                { source with
                    SourceFile = displayPath workingDirectory source.SourceFile })

        humanFailure display failure

    let private printFailure format rootSource failure =
        match format with
        | CommandLine.DiagnosticFormat.Json -> Console.Error.WriteLine(failureDocument rootSource failure)
        | CommandLine.DiagnosticFormat.Human ->
            failureLines Environment.CurrentDirectory rootSource failure
            |> List.iter Console.Error.WriteLine

        exitCode failure

    // JSON mode writes only the object, so stderr stays one parseable document.
    let private usageError format (message: string) =
        match format with
        | CommandLine.DiagnosticFormat.Json -> Console.Error.WriteLine(usageJson message)
        | CommandLine.DiagnosticFormat.Human ->
            Console.Error.WriteLine($"bukc: {message}")
            Console.Error.WriteLine(CommandLine.usage)

        UsageExitCode

    // Report mode writes the observed debt without failing solely on noncompliance.
    // Strict mode still writes the report, then maps noncompliance to exit status one.
    let private numericPolicy fail directory output strict =
        match Service.numericPolicy directory strict with
        | Error failure -> fail failure
        | Ok report ->
            match Service.writeNumericPolicyReport output report with
            | Error failure -> fail failure
            | Ok path ->
                Console.WriteLine(
                    $"numeric-policy: {report.Files.Length} sources, {report.Violations} violations, compliant={report.Compliant}; {path}"
                )

                if strict && not report.Compliant then 1 else 0

    let private run (invocation: CommandLine.Invocation) =
        let option flag = CommandLine.tryOption flag invocation

        let required flag =
            CommandLine.requiredOption flag invocation

        let json = CommandLine.hasSwitch CommandLine.Flag.Json invocation

        let format = CommandLine.diagnosticFormat invocation

        // Builds reuse dependency libraries through the per-user persistent cache. When the key
        // store makes it unavailable the build proceeds without it and human output says why.
        Service.attachPersistentLibraryCache (fun reason message ->
            if format = CommandLine.DiagnosticFormat.Human then
                Console.Error.WriteLine $"warning: persistent library cache disabled ({reason}): {message}")

        // Failures of a command over one manifest render against that manifest's root source.
        let failFor (manifest: string option) failure =
            printFailure
                format
                (fun () -> manifest |> Option.map Service.rootDiagnosticSource |> Option.defaultValue [])
                failure

        let printLine manifest (result: Result<string, CompilerFailure>) =
            match result with
            | Ok value ->
                Console.WriteLine value
                0
            | Error failure -> failFor manifest failure

        let printText manifest (result: Result<string, CompilerFailure>) =
            match result with
            | Ok value ->
                Console.Write value
                0
            | Error failure -> failFor manifest failure

        // Without --build-out, measurement builds into a temporary directory it removes.
        let measureNative manifest measure =
            match option CommandLine.Flag.BuildOut with
            | Some buildOut -> measure buildOut |> printLine (Some manifest)
            | None ->
                let buildOut =
                    Path.Combine(Path.GetTempPath(), "buk-measure-" + Guid.NewGuid().ToString("N"))

                try
                    measure buildOut |> printLine (Some manifest)
                finally
                    if Directory.Exists buildOut then
                        Directory.Delete(buildOut, true)

        match invocation.Path, invocation.Positionals with
        | [ "build" ], [ manifest ] ->
            let output = required CommandLine.Flag.Out

            match option CommandLine.Flag.Report with
            | Some report ->
                Service.buildReported
                    (option CommandLine.Flag.Profile |> Option.defaultValue "baseline")
                    (CommandLine.hasSwitch CommandLine.Flag.Locked invocation)
                    manifest
                    output
                    report
            | None ->
                match CommandLine.hasSwitch CommandLine.Flag.Locked invocation, option CommandLine.Flag.Profile with
                | false, None -> Service.build manifest output
                | false, Some profile -> Service.buildWithOptimization profile manifest output
                | true, None -> Service.buildLocked manifest output
                | true, Some profile -> Service.buildLockedWithOptimization profile manifest output
                |> Result.map _.ExecutablePath
            |> printLine (Some manifest)
        | [ "measure"; "native" ], [ manifest ] ->
            let output = required CommandLine.Flag.Out

            match option CommandLine.Flag.Profile with
            | Some profile ->
                measureNative manifest (fun buildOut ->
                    Service.measureNativeWithOptimization profile manifest buildOut output)
            | None -> measureNative manifest (fun buildOut -> Service.measureNative manifest buildOut output)
        | [ "measure"; "session" ], [ manifest ] ->
            let requests = CommandLine.hasSwitch CommandLine.Flag.Requests invocation

            match option CommandLine.Flag.EditMember, option CommandLine.Flag.EditSource with
            | None, None ->
                let measure =
                    if requests then
                        Service.measureSessionRequests
                    else
                        Service.measureSession

                match measure manifest (required CommandLine.Flag.Out) with
                | Ok() -> 0
                | Error failure -> failFor (Some manifest) failure
            | Some memberPath, Some replacementPath when requests ->
                match
                    Service.measureSessionEditRequests
                        memberPath
                        replacementPath
                        manifest
                        (required CommandLine.Flag.Out)
                with
                | Ok() -> 0
                | Error failure -> failFor (Some manifest) failure
            | _ -> usageError format "session edits require --requests, --edit-member and --edit-source together"
        | [ "resolve" ], [ manifest ] ->
            match CommandLine.hasSwitch CommandLine.Flag.Locked invocation, option CommandLine.Flag.Profile with
            | false, Some profile -> Service.resolvePackagesWithOptimization profile manifest
            | false, None -> Service.resolvePackages manifest
            | true, Some profile -> Service.verifyLockWithOptimization profile manifest
            | true, None -> Service.verifyLock manifest
            |> printLine (Some manifest)
        | [ "package" ], [ manifest ] ->
            match option CommandLine.Flag.Profile with
            | Some profile -> Service.packageWithOptimization profile manifest (required CommandLine.Flag.Out)
            | None -> Service.package manifest (required CommandLine.Flag.Out)
            |> printLine (Some manifest)
        // Each library graph in turn through this process's one memo; the first failure stops.
        | [ "prepare" ], manifests ->
            let profile = option CommandLine.Flag.Profile |> Option.defaultValue "baseline"

            manifests
            |> List.fold
                (fun code manifest ->
                    if code <> 0 then
                        code
                    else
                        Service.prepareWithOptimization profile manifest |> printLine (Some manifest))
                0
        | [ "emit"; "hir" ], [ manifest ] -> Service.emitHir manifest |> printText (Some manifest)
        | [ "emit"; "mir" ], [ manifest ] -> Service.emitMir manifest |> printText (Some manifest)
        | [ "emit"; "c-header" ], [ manifest ] -> Service.emitCHeader manifest |> printText (Some manifest)
        | [ "emit"; "llvm" ], [ manifest ] ->
            match option CommandLine.Flag.Profile, CommandLine.hasSwitch CommandLine.Flag.Raw invocation with
            | Some profile, raw ->
                Service.emitLlvmWithOptimization profile raw manifest
                |> printText (Some manifest)
            | None, false -> Service.emitLlvm manifest |> printText (Some manifest)
            | None, true -> usageError format "'emit llvm --raw' requires '--profile'"
        // A Buk manifest selects its declared native dependency; any other input is a C header.
        | [ "ffi"; "bindgen" ], [ input ] when input.EndsWith(".toml", StringComparison.OrdinalIgnoreCase) ->
            Service.generateFfiBindings
                input
                (required CommandLine.Flag.Link)
                (required CommandLine.Flag.Module)
                (required CommandLine.Flag.Out)
            |> printLine (Some input)
        | [ "ffi"; "bindgen" ], [ header ] ->
            match
                FfiBindgen.generate
                    header
                    (required CommandLine.Flag.Module)
                    (required CommandLine.Flag.Link)
                    (required CommandLine.Flag.Out)
            with
            | Ok path ->
                Console.WriteLine path
                0
            | Error message when format = CommandLine.DiagnosticFormat.Json ->
                failFor None (InfrastructureFailure message)
            | Error message ->
                Console.Error.WriteLine message
                2
        | [ "ffi"; "verify" ], [ manifest ] -> Service.verifyFfiTreaties manifest |> printText (Some manifest)
        | [ "authority"; "grant" ], manifest :: packages ->
            match option CommandLine.Flag.Target with
            | Some target -> Service.grantResolvedAuthorityForTarget target manifest packages
            | None -> Service.grantResolvedAuthority manifest packages
            |> printLine (Some manifest)
        | [ "numeric-policy" ], [ directory ] ->
            numericPolicy
                (failFor None)
                directory
                (required CommandLine.Flag.Out)
                (CommandLine.hasSwitch CommandLine.Flag.Strict invocation)
        | [ "numeric-policy"; "verify-inputs" ], [ directory; report ] ->
            match
                Service.readNumericPolicyReport report
                |> Result.bind (Service.verifyNumericPolicyInputs directory)
            with
            | Ok() ->
                Console.WriteLine "numeric-policy inputs verified"
                0
            | Error failure -> failFor None failure
        | [ "unsafe-map" ], [ manifest ] -> Service.unsafeMap manifest json |> printText (Some manifest)
        // Either manifest can produce the failure, so root diagnostics stay structural.
        | [ "explain" ], [ "api"; before; after ] ->
            Service.semanticApiDifference before after
            |> Result.map (Service.renderSemanticExplanation json)
            |> printText None
        | [ "explain" ], [ "ffi"; manifest ] when not json -> Service.explainFfi manifest |> printText (Some manifest)
        | [ "explain" ], [ "concurrency"; manifest ] when not json ->
            Service.semanticReport "concurrency" manifest
            |> Result.map Service.renderSemanticReport
            |> printText (Some manifest)
        | [ "explain" ], [ subject; manifest ] ->
            Service.semanticExplanation subject manifest
            |> Result.map (Service.renderSemanticExplanation json)
            |> printText (Some manifest)
        | [ "explain" ], _ -> usageError format "only 'explain api' compares two manifests"
        | [ "concurrency-map" ], [ manifest ] ->
            Service.semanticReport "concurrency" manifest
            |> Result.map Service.renderSemanticReport
            |> printText (Some manifest)
        // The report is printed either way; an error-severity diagnostic in it is a source
        // diagnostic, so the command exits 1.
        | [ "facts" ], [ operation; manifest ] ->
            match Service.semanticReport operation manifest with
            | Ok report ->
                let status = printText (Some manifest) (Ok(Service.renderSemanticReport report))

                if
                    report.Diagnostics
                    |> List.exists (fun diagnostic -> diagnostic.Severity = "error")
                then
                    1
                else
                    status
            | Error failure -> printText (Some manifest) (Error failure)
        | [ "cache"; "clean" ], [] ->
            match Service.cleanLibraryCache (CommandLine.hasSwitch CommandLine.Flag.RotateKey invocation) with
            | Ok summary ->
                Console.WriteLine summary
                0
            | Error message -> failFor None (InfrastructureFailure $"CACHE001 {message}")
        | path, _ ->
            let name = String.concat " " path
            invalidOp $"command table admits '{name}' without a dispatch route"

    /// The stack reserve of the thread that runs a bukc command: 1.5 MiB, the main-thread reserve
    /// of bukcs Windows apphost (its PE header). Every command runs on a thread of this size, and
    /// in-process hosts (the borrow-matrix engine) give each compile one, so the stack depth at
    /// which a compile overflows is the same in every host and on every platform.
    [<Literal>]
    let CommandStackBytes = 1572864

    let private dispatch arguments =
        match CommandLine.parse arguments with
        | CommandLine.Help ->
            Console.WriteLine CommandLine.usage
            0
        | CommandLine.UsageError(message, format) -> usageError format message
        | CommandLine.Run invocation -> run invocation

    [<EntryPoint>]
    let main arguments =
        let status = ref (Ok 0)

        let command =
            Threading.Thread(
                (fun () ->
                    status.Value <-
                        try
                            Ok(dispatch arguments)
                        with error ->
                            Error(Runtime.ExceptionServices.ExceptionDispatchInfo.Capture error)),
                CommandStackBytes
            )

        command.Start()
        command.Join()

        // An exception leaves the command as it would leave main: rethrown on the caller's thread.
        match status.Value with
        | Ok code -> code
        | Error error ->
            error.Throw()
            UsageExitCode
