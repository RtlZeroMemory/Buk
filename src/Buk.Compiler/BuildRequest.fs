// What this file is:
// BuildRequest, the inputs of one compiler request and the only reader of the compiler process.
// What it does:
// Carries a command's arguments, working directory, environment snapshot, output and error
// writers, warning sink, cancellation token, parent console association and whether the user's
// persistent library store applies. `ofCommandLine` (the one-shot CLI) and `ofProcess` (in-process hosts such as the
// test suite) build a request from this process; the compile host builds one from the pipe.
// The accessors derive request-dependent values (variables, temporary directory, argument
// paths) from the request alone.
// Why and how:
// A compile host serves many clients with different environments and directories from one
// process, so nothing below the entry may read the process environment, current directory,
// console or temporary path (plan section 4.5): every such value is a request input and is
// passed explicitly (CompilationWork.Request, CompilerSession.Request, entry parameters). The
// environment is an immutable snapshot whose names compare as the platform compares them
// (case-insensitively on Windows); a process block that holds one name more than once under that
// comparer (`Path` and `PATH`) contributes, for each distinct name, the value the OS lookup
// returns (the first entry in the block) under the ordinally first spelling, so the snapshot
// never depends on enumeration order (PERF-PRODUCTS-001 R55). The temporary directory follows the platform rule that
// Path.GetTempPath applies to its own process (Windows: TMP, TEMP, USERPROFILE, then the
// Windows directory; Linux: TMPDIR, then /tmp/), applied to the request's environment and
// directory, so the in-process value equals Path.GetTempPath. Argument paths are joined to
// the request directory without normalization, so every later GetFullPath sees the path a
// process running in that directory would; a Windows drive-relative path (`D:x`) depends on a
// per-drive directory that no environment block carries and stays as written (the host refuses
// such a request, PERF-PRODUCTS-001 R27).
// Windows console association is captured here, including a pseudoconsole's hidden message
// window. Children use that request snapshot; redirected streams do not imply detachment.
// An unavailable console API selects hidden children. This transport input is not a product key.
namespace Buk.Compiler

open System
open System.Collections.Frozen
open System.Collections.Generic
open System.IO
open System.Runtime.InteropServices
open System.Threading
open Buk.Base

/// Warning lines a request prints at most once each (for example the disabled persistent
/// cache), on its error writer in human mode and nowhere in JSON mode.
[<Sealed>]
type RequestWarnings(writer: TextWriter) =
    let printed = HashSet<string>(StringComparer.Ordinal)

    /// Writes `line` unless a line with this key was already written for the request.
    member _.Once(key: string, line: string) =
        let first = lock printed (fun () -> printed.Add key)

        if first then
            writer.WriteLine line

[<NoComparison; NoEquality>]
type BuildRequest =
    {
        /// The command line after the program name.
        Arguments: string list
        /// The absolute working directory of the client.
        WorkingDirectory: string
        /// The client's whole environment block (names compare as the platform compares them).
        Environment: IReadOnlyDictionary<string, string>
        Output: TextWriter
        Error: TextWriter
        Warnings: RequestWarnings
        Cancellation: CancellationToken
        /// The serving process's captured console association, independent of stream redirection.
        ParentHasConsole: bool
        /// The host's shared counting owner, independent of this request's configured jobs width.
        Workers: WorkerBudget
        /// The parsed build option; None leaves BUK_JOBS and the host default in control.
        JobsOverride: string option
        /// CLI/host defaults to logical CPUs; in-process requests keep one even when using a store.
        DefaultJobs: int
        /// True for the CLI and the compile host, whose builds use the user's persistent
        /// library store; in-process hosts (tests, the borrow-matrix engine) do not.
        UserStore: bool
    }

[<RequireQualifiedAccess>]
module BuildRequest =
    [<DllImport("kernel32.dll")>]
    extern nativeint private GetConsoleWindow()

    /// Console observation at request construction; unsupported platforms and unavailable APIs
    /// keep the safe hidden-child default. Other failures retain their original classification.
    let internal consoleAssociation windows observe =
        if not windows then
            false
        else
            try
                observe () <> 0n
            with
            | :? DllNotFoundException
            | :? EntryPointNotFoundException -> false

    /// How environment variable names compare on this platform.
    let environmentComparer =
        if OperatingSystem.IsWindows() then
            StringComparer.OrdinalIgnoreCase
        else
            StringComparer.Ordinal

    /// An immutable environment snapshot; a name that repeats under the platform comparer is an error.
    let environment (variables: (string * string) seq) =
        let values = Dictionary<string, string>(environmentComparer)

        variables
        |> Seq.fold
            (fun state (name: string, value: string) ->
                state
                |> Result.bind (fun () ->
                    if String.IsNullOrEmpty name || isNull value then
                        Error "an environment variable has no name or no value"
                    elif values.ContainsKey name then
                        Error $"environment variable '{name}' occurs twice"
                    else
                        values.Add(name, value)
                        Ok()))
            (Ok())
        |> Result.map (fun () -> values.ToFrozenDictionary(environmentComparer) :> IReadOnlyDictionary<string, string>)

    /// The snapshot of a block with these names, `lookup` being the OS lookup (the first entry
    /// of a name under the platform comparer): each distinct name once, spelled as its ordinally
    /// first spelling, with the looked-up value; independent of the order of `names`.
    let internal snapshotOf (names: string seq) (lookup: string -> string) =
        let values = Dictionary<string, string>(environmentComparer)

        for name in names |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right)) do
            if not (values.ContainsKey name) then
                match lookup name with
                | null -> ()
                | value -> values.Add(name, value)

        values.ToFrozenDictionary(environmentComparer) :> IReadOnlyDictionary<string, string>

    // Hashtable enumeration order is randomized per process; the OS lookup is not.
    let private processEnvironment () =
        snapshotOf (Environment.GetEnvironmentVariables().Keys |> Seq.cast<string>) Environment.GetEnvironmentVariable

    /// A request run in this process with no command line of its own (in-process hosts).
    let ofProcess () =
        { Arguments = []
          WorkingDirectory = Environment.CurrentDirectory
          Environment = processEnvironment ()
          Output = Console.Out
          Error = Console.Error
          Warnings = RequestWarnings Console.Error
          Cancellation = CancellationToken.None
          ParentHasConsole = consoleAssociation (OperatingSystem.IsWindows()) GetConsoleWindow
          Workers = WorkerBudget.shared
          JobsOverride = None
          DefaultJobs = 1
          UserStore = false }

    /// The one-shot CLI request: this process's command line, directory, environment and console.
    let ofCommandLine (arguments: string array) =
        { ofProcess () with
            Arguments = List.ofArray arguments
            DefaultJobs = WorkerBudget.shared.Capacity
            UserStore = true }

    /// Moves this process's current directory to the compiler image directory. A compile host
    /// calls it at startup: it must not hold its first client's directory open (Windows keeps a
    /// process's current directory in use), and no request reads the process directory.
    let leaveWorkingDirectory () =
        Environment.CurrentDirectory <- AppContext.BaseDirectory

    let withCancellation cancellation (request: BuildRequest) =
        { request with
            Cancellation = cancellation }

    /// The variable's value, or null when the request's environment does not define it.
    let variable name (request: BuildRequest) =
        match request.Environment.TryGetValue name with
        | true, value -> value
        | false, _ -> null

    /// Request configuration only: CLI/host defaults to the process ceiling, in-process tests to one.
    /// This never changes the shared owner, and the selected invalid setting is an error.
    let jobs request =
        WorkerBudget.resolveJobs
            WorkerBudget.shared.Capacity
            request.DefaultJobs
            request.JobsOverride
            (variable "BUK_JOBS" request |> Option.ofObj)

    /// The request's verification policy (BUK_VERIFY; decisions VC1, CORPUS1). An unknown value
    /// is an error: a mistyped setting never selects a weaker policy.
    let verification request =
        Buk.Base.VerificationPolicy.ofSetting (variable "BUK_VERIFY" request)

    /// Native test instrumentation is a request input, never a mutable backend setting.
    /// Codegen admits the closed set; an unknown spelling cannot reuse an ordinary artifact.
    let runtimeInstrumentation request =
        match variable "BUK_RUNTIME_ORACLE" request with
        | value when String.IsNullOrWhiteSpace value -> "none"
        | value -> value.Trim().ToLowerInvariant()

    /// Selects native instrumentation on a fresh immutable request, without changing the process.
    let withRuntimeInstrumentation mode request =
        let variables =
            seq {
                for pair in request.Environment do
                    if not (environmentComparer.Equals(pair.Key, "BUK_RUNTIME_ORACLE")) then
                        yield pair.Key, pair.Value

                yield "BUK_RUNTIME_ORACLE", mode
            }

        { request with
            Environment = environment variables |> Result.defaultWith invalidOp }

    /// The directory a Shadow compilation appends its records to (BUK_VERIFY_SHADOW_DIR), or
    /// None when the request does not name one.
    let shadowDirectory request =
        match variable "BUK_VERIFY_SHADOW_DIR" request with
        | value when String.IsNullOrWhiteSpace value -> None
        | value -> Some(Path.GetFullPath(value, request.WorkingDirectory))

    /// The request's PATH entries in order (empty entries kept; callers decide their meaning).
    let searchPath request =
        match variable "PATH" request with
        | null -> []
        | value -> value.Split(Path.PathSeparator) |> List.ofArray

    let private withTrailingSeparator (path: string) =
        if Path.EndsInDirectorySeparator path then
            path
        else
            path + string Path.DirectorySeparatorChar

    /// The temporary directory Path.GetTempPath would return in a process with the request's
    /// environment and working directory (always ending in a directory separator).
    let temporaryDirectory request =
        if OperatingSystem.IsWindows() then
            [ "TMP"; "TEMP"; "USERPROFILE" ]
            |> List.tryPick (fun name ->
                match variable name request with
                | value when String.IsNullOrEmpty value -> None
                | value -> Some(Path.GetFullPath(value, request.WorkingDirectory)))
            |> Option.defaultWith (fun () -> Environment.GetFolderPath Environment.SpecialFolder.Windows)
            |> withTrailingSeparator
        else
            match variable "TMPDIR" request with
            | value when String.IsNullOrEmpty value -> "/tmp/"
            | value -> withTrailingSeparator value

    /// True for a Windows drive-relative path such as `D:x` or `D:`, which resolves against a
    /// per-drive directory that is not a request input.
    let isDriveRelative (value: string) =
        OperatingSystem.IsWindows()
        && not (isNull value)
        && value.Length >= 2
        && Char.IsAsciiLetter value[0]
        && value[1] = ':'
        && (value.Length = 2 || (value[2] <> '\\' && value[2] <> '/'))

    /// A path argument made absolute against the request directory without normalization:
    /// fully qualified, empty and drive-relative values stay as written, a root-relative value
    /// (`\x`) takes the directory's root and any other value is joined to the directory.
    let resolvePath request (value: string) =
        if
            String.IsNullOrWhiteSpace value
            || Path.IsPathFullyQualified value
            || isDriveRelative value
        then
            value
        elif Path.IsPathRooted value then
            (Path.GetPathRoot request.WorkingDirectory).TrimEnd('\\', '/') + value
        else
            Path.Join(request.WorkingDirectory, value)
