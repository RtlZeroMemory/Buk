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
// for that engine as this file prints it. A command runs as one BuildRequest (`execute`): the
// one-shot CLI builds it from this process (`main`) and the compile host from its client, and
// every command reads its directory, environment and writers from the request and passes it to
// the request-taking (`...For`) operations; path arguments are made absolute against the
// request directory before dispatch (CommandLine.resolvePaths). `bukc host` hands `execute` to
// CompileHost, which runs each client request through it.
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
                    writer.WriteString("severity", Diagnostics.severity diagnostic)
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
                    // The repairs the stage proved (T3.4), in the diagnostic's own file.
                    writer.WriteStartArray "fixes"

                    for fix in diagnostic.Fixes do
                        writer.WriteStartObject()
                        writer.WriteString("id", fix.Id)

                        writer.WriteString("applicability", FixApplicability.text fix.Applicability)

                        writer.WriteNumber("start", fix.Range.Start)
                        writer.WriteNumber("length", fix.Range.Length)
                        writer.WriteString("replacement", fix.Replacement)
                        writer.WriteString("message", fix.Message)
                        writer.WriteEndObject()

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
                writer.WriteNumber("observed", capacity.Observed)

                capacity.Location
                |> Option.iter (fun location ->
                    writer.WriteString("function", location.Function)

                    location.SourceOffset
                    |> Option.iter (fun offset -> writer.WriteNumber("sourceOffset", offset))))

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
        | CompilationCapacity capacity -> [ $"capacity: {QueryCapacity.describe capacity}" ]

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

    let private printFailure (request: BuildRequest) format rootSource failure =
        match format with
        | CommandLine.DiagnosticFormat.Json -> request.Error.WriteLine(failureDocument rootSource failure)
        | CommandLine.DiagnosticFormat.Human ->
            failureLines request.WorkingDirectory rootSource failure
            |> List.iter request.Error.WriteLine

        exitCode failure

    // JSON mode writes only the object, so stderr stays one parseable document.
    let private usageError (request: BuildRequest) format (message: string) =
        match format with
        | CommandLine.DiagnosticFormat.Json -> request.Error.WriteLine(usageJson message)
        | CommandLine.DiagnosticFormat.Human ->
            request.Error.WriteLine($"bukc: {message}")
            request.Error.WriteLine(CommandLine.usage)

        UsageExitCode

    // Report mode writes the observed debt without failing solely on noncompliance.
    // Strict mode still writes the report, then maps noncompliance to exit status one.
    let private numericPolicy (request: BuildRequest) fail directory output strict =
        match Service.numericPolicyFor request QueryLimits.defaults directory strict with
        | Error failure -> fail failure
        | Ok report ->
            match Service.writeNumericPolicyReport output report with
            | Error failure -> fail failure
            | Ok path ->
                request.Output.WriteLine(
                    $"numeric-policy: {report.Files.Length} sources, {report.Violations} violations, compliant={report.Compliant}; {path}"
                )

                if strict && not report.Compliant then 1 else 0

    // A positive whole number of `--idle-timeout` seconds or `--heap-ceiling` bytes.
    let private positive (text: string) =
        match Int64.TryParse(text, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
        | true, value when value > 0L -> Some value
        | _ -> None

    // `execute` runs one command; the compile host runs each of its requests through it.
    let private run execute (request: BuildRequest) (parsed: CommandLine.Invocation) =
        let invocation = CommandLine.resolvePaths (BuildRequest.resolvePath request) parsed

        let option flag = CommandLine.tryOption flag invocation

        let required flag =
            CommandLine.requiredOption flag invocation

        let json = CommandLine.hasSwitch CommandLine.Flag.Json invocation

        let format = CommandLine.diagnosticFormat invocation

        // Builds reuse dependency libraries through the per-user persistent cache. When the key
        // store makes it unavailable the build proceeds without it and human output says why
        // (the request's warnings); JSON mode keeps stderr one document.
        let request =
            let request =
                { request with
                    JobsOverride = option CommandLine.Flag.Jobs }

            match format with
            | CommandLine.DiagnosticFormat.Human -> request
            | CommandLine.DiagnosticFormat.Json ->
                { request with
                    Warnings = RequestWarnings TextWriter.Null }

        let usageError = usageError request

        // Failures of a command over one manifest render against that manifest's root source.
        let failFor (manifest: string option) failure =
            printFailure
                request
                format
                (fun () ->
                    manifest
                    |> Option.map (Service.rootDiagnosticSourceFor request)
                    |> Option.defaultValue [])
                failure

        let printLine manifest (result: Result<string, CompilerFailure>) =
            match result with
            | Ok value ->
                request.Output.WriteLine value
                0
            | Error failure -> failFor manifest failure

        let printText manifest (result: Result<string, CompilerFailure>) =
            match result with
            | Ok value ->
                request.Output.Write value
                0
            | Error failure -> failFor manifest failure

        let profileOr () =
            option CommandLine.Flag.Profile |> Option.defaultValue "baseline"

        // Without --build-out, measurement builds into a temporary directory it removes.
        let measureNative manifest measure =
            match option CommandLine.Flag.BuildOut with
            | Some buildOut -> measure buildOut |> printLine (Some manifest)
            | None ->
                let buildOut =
                    Path.Combine(BuildRequest.temporaryDirectory request, "buk-measure-" + Guid.NewGuid().ToString("N"))

                try
                    measure buildOut |> printLine (Some manifest)
                finally
                    if Directory.Exists buildOut then
                        Directory.Delete(buildOut, true)

        match invocation.Path, invocation.Positionals with
        | [ "build" ], [ manifest ] ->
            let output = required CommandLine.Flag.Out

            let build () =
                match option CommandLine.Flag.Report with
                | Some report ->
                    Service.buildReportedFor
                        request
                        (profileOr ())
                        (CommandLine.hasSwitch CommandLine.Flag.Locked invocation)
                        manifest
                        output
                        report
                | None ->
                    if CommandLine.hasSwitch CommandLine.Flag.Locked invocation then
                        Service.buildLockedFor request (profileOr ()) manifest output
                    else
                        Service.buildWithOptionsFor request { Inspect = false } (profileOr ()) manifest output
                    |> Result.map _.ExecutablePath

            match option CommandLine.Flag.NativeLinkEvidence with
            | Some evidence -> Service.withNativeLinkEvidence output evidence build
            | None -> build ()
            |> printLine (Some manifest)
        | [ "measure"; "native" ], [ manifest ] ->
            let output = required CommandLine.Flag.Out

            measureNative manifest (fun buildOut ->
                Service.measureNativeFor request (profileOr ()) manifest buildOut output)
        | [ "measure"; "session" ], [ manifest ] ->
            let requests = CommandLine.hasSwitch CommandLine.Flag.Requests invocation

            match option CommandLine.Flag.EditMember, option CommandLine.Flag.EditSource with
            | None, None ->
                let measure =
                    if requests then
                        Service.measureSessionRequestsFor request
                    else
                        Service.measureSessionFor request

                match measure manifest (required CommandLine.Flag.Out) with
                | Ok() -> 0
                | Error failure -> failFor (Some manifest) failure
            | Some memberPath, Some replacementPath when requests ->
                match
                    Service.measureSessionEditRequestsFor
                        request
                        memberPath
                        replacementPath
                        manifest
                        (required CommandLine.Flag.Out)
                with
                | Ok() -> 0
                | Error failure -> failFor (Some manifest) failure
            | _ -> usageError format "session edits require --requests, --edit-member and --edit-source together"
        | [ "resolve" ], [ manifest ] ->
            if CommandLine.hasSwitch CommandLine.Flag.Locked invocation then
                Service.verifyLockFor request (profileOr ()) manifest
            else
                Service.resolvePackagesFor request (profileOr ()) manifest
            |> printLine (Some manifest)
        | [ "package" ], [ manifest ] ->
            Service.packageFor request (profileOr ()) manifest (required CommandLine.Flag.Out)
            |> printLine (Some manifest)
        // Each library graph in turn through this process's one memo; the first failure stops.
        | [ "prepare" ], manifests ->
            manifests
            |> List.fold
                (fun code manifest ->
                    if code <> 0 then
                        code
                    else
                        Service.prepareFor request (profileOr ()) manifest |> printLine (Some manifest))
                0
        | [ "emit"; "hir" ], [ manifest ] -> Service.emitHirFor request manifest |> printText (Some manifest)
        | [ "emit"; "mir" ], [ manifest ] -> Service.emitMirFor request manifest |> printText (Some manifest)
        | [ "emit"; "c-header" ], [ manifest ] -> Service.emitCHeaderFor request manifest |> printText (Some manifest)
        | [ "emit"; "llvm" ], [ manifest ] ->
            match option CommandLine.Flag.Profile, CommandLine.hasSwitch CommandLine.Flag.Raw invocation with
            | Some profile, raw ->
                Service.emitLlvmWithOptimizationFor request profile raw manifest
                |> printText (Some manifest)
            | None, false -> Service.emitLlvmFor request manifest |> printText (Some manifest)
            | None, true -> usageError format "'emit llvm --raw' requires '--profile'"
        // A Buk manifest selects its declared native dependency; any other input is a C header.
        | [ "ffi"; "bindgen" ], [ input ] when input.EndsWith(".toml", StringComparison.OrdinalIgnoreCase) ->
            Service.generateFfiBindingsFor
                request
                input
                (required CommandLine.Flag.Link)
                (required CommandLine.Flag.Module)
                (required CommandLine.Flag.Out)
            |> printLine (Some input)
        | [ "ffi"; "bindgen" ], [ header ] ->
            match
                FfiBindgen.generateFor
                    request
                    header
                    (required CommandLine.Flag.Module)
                    (required CommandLine.Flag.Link)
                    (required CommandLine.Flag.Out)
            with
            | Ok path ->
                request.Output.WriteLine path
                0
            | Error message when format = CommandLine.DiagnosticFormat.Json ->
                failFor None (InfrastructureFailure message)
            | Error message ->
                request.Error.WriteLine message
                2
        | [ "ffi"; "verify" ], [ manifest ] ->
            Service.verifyFfiTreatiesFor request manifest |> printText (Some manifest)
        | [ "authority"; "grant" ], manifest :: packages ->
            match option CommandLine.Flag.Target with
            | Some target -> Service.grantResolvedAuthorityForTargetFor request target manifest packages
            | None -> Service.grantResolvedAuthorityFor request manifest packages
            |> printLine (Some manifest)
        | [ "numeric-policy" ], [ directory ] ->
            numericPolicy
                request
                (failFor None)
                directory
                (required CommandLine.Flag.Out)
                (CommandLine.hasSwitch CommandLine.Flag.Strict invocation)
        | [ "numeric-policy"; "verify-inputs" ], [ directory; report ] ->
            match
                Service.readNumericPolicyReportFor request report
                |> Result.bind (Service.verifyNumericPolicyInputsFor request QueryLimits.defaults directory)
            with
            | Ok() ->
                request.Output.WriteLine "numeric-policy inputs verified"
                0
            | Error failure -> failFor None failure
        | [ "unsafe-map" ], [ manifest ] -> Service.unsafeMapFor request manifest json |> printText (Some manifest)
        // Either manifest can produce the failure, so root diagnostics stay structural.
        | [ "explain" ], [ "api"; before; after ] ->
            Service.semanticApiDifferenceFor request before after
            |> Result.map (Service.renderSemanticExplanation json)
            |> printText None
        | [ "explain" ], [ "ffi"; manifest ] when not json ->
            Service.explainFfiFor request manifest |> printText (Some manifest)
        | [ "explain" ], [ "concurrency"; manifest ] when not json ->
            Service.semanticReportFor request "concurrency" manifest
            |> Result.map Service.renderSemanticReport
            |> printText (Some manifest)
        | [ "explain" ], [ subject; manifest ] ->
            Service.semanticExplanationFor request subject manifest
            |> Result.map (Service.renderSemanticExplanation json)
            |> printText (Some manifest)
        | [ "explain" ], _ -> usageError format "only 'explain api' compares two manifests"
        | [ "concurrency-map" ], [ manifest ] ->
            Service.semanticReportFor request "concurrency" manifest
            |> Result.map Service.renderSemanticReport
            |> printText (Some manifest)
        // The report is printed either way; an error-severity diagnostic in it is a source
        // diagnostic, so the command exits 1.
        | [ "facts" ], [ operation; manifest ] ->
            match Service.semanticReportFor request operation manifest with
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
            match
                Service.cleanLibraryCacheFor request (CommandLine.hasSwitch CommandLine.Flag.RotateKey invocation)
            with
            | Ok summary ->
                request.Output.WriteLine summary
                0
            | Error message -> failFor None (InfrastructureFailure $"CACHE001 {message}")
        | [ "host" ], [] ->
            let setting flag fallback =
                match option flag with
                | None -> Ok fallback
                | Some text ->
                    positive text
                    |> Option.map Ok
                    |> Option.defaultValue (
                        Error $"'{CommandLine.spelling flag}' must be a positive whole number, not '{text}'"
                    )

            match
                setting CommandLine.Flag.IdleTimeout (int64 CompileHost.defaultIdleTimeout.TotalSeconds),
                setting CommandLine.Flag.HeapCeiling CompileHost.DefaultHeapCeilingBytes
            with
            | Ok seconds, Ok ceiling ->
                // AppContext.BaseDirectory names the image whose self-contained apphost started the host.
                let pipe =
                    option CommandLine.Flag.Pipe
                    |> Option.defaultWith (fun () -> CompileHostProtocol.pipeName AppContext.BaseDirectory)

                BuildRequest.leaveWorkingDirectory ()
                // The host's process context retains its workspaces' query products across
                // requests (PERF-IDENTITY-001 T4.9, R30); a one-shot command retains nothing.
                LibraryCompilationMemo.retainWorkspaces
                    LibraryCompilationMemo.shared
                    LibraryCompilationMemo.defaultWorkspaces

                CompileHost.serve
                    request
                    { Pipe = pipe
                      IdleTimeout = TimeSpan.FromSeconds(float seconds)
                      HeapCeilingBytes = ceiling }
                    execute
            | Error message, _
            | _, Error message -> usageError format message
        | path, _ ->
            let name = String.concat " " path
            invalidOp $"command table admits '{name}' without a dispatch route"

    /// The stack reserve of the thread that runs a bukc command: 1.5 MiB, the main-thread reserve
    /// of bukcs Windows apphost (its PE header). Every command runs on a thread of this size, and
    /// in-process hosts (the borrow-matrix engine) give each compile one, so the stack depth at
    /// which a compile overflows is the same in every host and on every platform.
    [<Literal>]
    let CommandStackBytes = 1572864

    let private dispatch execute (request: BuildRequest) =
        match CommandLine.parse (Array.ofList request.Arguments) with
        | CommandLine.Help ->
            request.Output.WriteLine CommandLine.usage
            0
        | CommandLine.UsageError(message, format) -> usageError request format message
        | CommandLine.Run invocation -> run execute request invocation

    /// Runs one command as `request` on a thread of CommandStackBytes and returns its exit code,
    /// or the exception that left it.
    let rec execute (request: BuildRequest) =
        let status = ref (Ok 0)

        let command =
            Threading.Thread(
                (fun () ->
                    status.Value <-
                        try
                            Ok(dispatch execute request)
                        with error ->
                            Error(Runtime.ExceptionServices.ExceptionDispatchInfo.Capture error)),
                CommandStackBytes
            )

        command.Start()
        command.Join()
        status.Value

    [<EntryPoint>]
    let main arguments =
        // An exception leaves the command as it would leave main: rethrown on the caller's thread.
        match execute (BuildRequest.ofCommandLine arguments) with
        | Ok code -> code
        | Error error ->
            error.Throw()
            UsageExitCode
