// What this file is:
// ClientRoute, the route of one `bukc` invocation: the compile host or one bukc-host process.
// What it does:
// Takes the client's own control variables out of the process environment, decides the route
// (BUK_HOST, the image kind, the `host` command, drive-relative arguments, text a JSON request
// cannot carry, environment names that repeat under the platform comparer), connects to the
// image's host (starting it when its pipe is absent, for at most the connect window), sends the
// request, buffers the host's output frames and writes them when the exit frame arrives. Any
// host failure or refusal before the exit frame discards the buffer and runs the same arguments
// as one ordinary bukc-host process with inherited standard streams, in a Windows job object
// that ends it with the client. The route taken is written to BUK_CLIENT_ROUTE_FILE when set.
// Why and how:
// Host and one-shot run the same compiler driver (HOST1, plan §4.3 "one route"), so the client
// only transports: argv, cwd and the entire environment go in; output text and the exit code
// come back. The control variables (BUK_HOST, BUK_CLIENT_ROUTE_FILE) leave the environment
// before the request snapshot, so both routes see identical request inputs (PERF-PRODUCTS-001
// R47, R56). Buffering until the exit frame (R22) keeps a host crash from producing partial
// output twice. A host refusal ends the connection without an exit frame, so the client reruns
// the command one-shot and never prints a refusal as its result (R30 as amended by R55). Only a
// host this client starts runs server GC: its start environment adds `DOTNET_gcServer=1` unless
// the user set it, while the forwarded request and the one-shot child keep the user's environment
// (decision SGC1, PERF-VERIFY-001 T3.16(b)).
// Standard input is never forwarded. The route record is a documented diagnostic (R56):
// `host <pipe>` or `one-shot <reason>`; nothing else reads it. On Linux the one-shot child is
// not bound to the client's lifetime (no job object; a killed client leaves it running).
module Buk.Client.ClientRoute

open System
open System.Collections
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Pipes
open System.Runtime.InteropServices

/// Everything one invocation reads from its process; tests supply their own. A class, not a
/// record: see HostProtocol.HostFrame.
[<Sealed>]
type ClientRuntime
    (
        imageDirectory: string,
        hostSetting: string option,
        environment: IDictionary,
        workingDirectory: string,
        output: TextWriter,
        error: TextWriter,
        startHost: unit -> HostLaunch.StartedHost option,
        connectWindow: TimeSpan,
        runOneShot: string[] -> int,
        recordRoute: string -> unit
    ) =
    member _.ImageDirectory = imageDirectory
    /// The value of BUK_HOST, if set.
    member _.HostSetting = hostSetting
    member _.Environment = environment
    member _.WorkingDirectory = workingDirectory
    member _.Out = output
    member _.Error = error
    member _.StartHost() = startHost ()
    member _.ConnectWindow = connectWindow
    member _.RunOneShot(argv: string[]) = runOneShot argv
    /// Records the route this invocation took (`host <pipe>` or `one-shot <reason>`).
    member _.RecordRoute(route: string) = recordRoute route

[<Literal>]
let private ServerGcVariable = "DOTNET_gcServer"

/// The environment of a compile host this client starts: the invocation's environment plus
/// `DOTNET_gcServer=1` unless the user set the variable (decision SGC1; PERF-VERIFY-001 T3.16(b)
/// reverted its one-shot part). Only the host start carries it: the forwarded request and the
/// one-shot child keep the user's environment, so both routes see equal request inputs (a link
/// receipt keys the request's environment) and the compiler reads no `DOTNET_` variable; the
/// runtime reads it once, when the host starts. bukc-host's runtimeconfig stays workstation.
/// Names compare as the platform compares them, in the order a Windows environment block needs.
let hostStartEnvironment (environment: IDictionary) =
    let values =
        SortedDictionary<string, string>(
            if OperatingSystem.IsWindows() then
                StringComparer.OrdinalIgnoreCase
            else
                StringComparer.Ordinal
        )

    for entry in Seq.cast<DictionaryEntry> environment do
        match entry.Value with
        | :? string as value -> values[entry.Key :?> string] <- value
        | _ -> ()

    if not (values.ContainsKey ServerGcVariable) then
        values[ServerGcVariable] <- "1"

    values :> IReadOnlyDictionary<string, string>

/// The client's own control variables: the route setting and the route record's path. They
/// configure the client only, never the compiler.
let controlVariables = [ "BUK_HOST"; "BUK_CLIENT_ROUTE_FILE" ]

/// Removes the control variables from this process's environment and returns their values
/// (BUK_HOST, BUK_CLIENT_ROUTE_FILE). Called once, before the request snapshot: the forwarded
/// request, a started host and the one-shot child then see the same environment without them
/// (PERF-PRODUCTS-001 R56), so a link receipt keyed by the linker's environment does not
/// depend on the route (R16).
let takeControlVariables () =
    let take name =
        let value = Option.ofObj (Environment.GetEnvironmentVariable name)

        // A block may hold one name more than once under the platform comparer.
        while not (isNull (Environment.GetEnvironmentVariable name)) do
            Environment.SetEnvironmentVariable(name, null)

        value

    match controlVariables |> List.map take with
    | [ host; routeFile ] -> host, routeFile
    | _ -> invalidOp "the client has two control variables"

/// Writes `route` to `path` (the route record, PERF-PRODUCTS-001 R56); a record that cannot be
/// written never changes the invocation.
let writeRouteRecord (path: string) (route: string) =
    try
        File.WriteAllText(path, route + "\n")
    with
    | :? IOException
    | :? UnauthorizedAccessException
    | :? ArgumentException
    | :? NotSupportedException -> ()

/// The exit code of a started host that found its pipe already served by another host.
[<Literal>]
let PipeAlreadyServed = 2

/// A Windows drive-relative path (`C:file`, `C:`): its meaning depends on the per-drive
/// current directory of the calling process, which a host cannot reproduce (PERF-PRODUCTS-001 R27).
let isDriveRelative (argument: string) =
    argument.Length >= 2
    && Char.IsAsciiLetter argument[0]
    && argument[1] = ':'
    && (argument.Length = 2 || (argument[2] <> '\\' && argument[2] <> '/'))

/// True when `text` holds a UTF-16 surrogate without its partner: a JSON request string cannot
/// carry it exactly, so the host refuses it (PERF-PRODUCTS-001 R46).
let hasUnpairedSurrogate (text: string) =
    let rec scan index =
        if index >= text.Length then
            false
        elif
            Char.IsHighSurrogate text[index]
            && index + 1 < text.Length
            && Char.IsLowSurrogate text[index + 1]
        then
            scan (index + 2)
        elif Char.IsSurrogate text[index] then
            true
        else
            scan (index + 1)

    scan 0

/// True when argv, the working directory and every environment name and value are exact
/// request text (no unpaired surrogate).
let isTransportable (argv: string[]) (workingDirectory: string) (environment: IDictionary) =
    not (Array.exists hasUnpairedSurrogate argv)
    && not (hasUnpairedSurrogate workingDirectory)
    && Seq.cast<DictionaryEntry> environment
       |> Seq.forall (fun entry ->
           not (hasUnpairedSurrogate (entry.Key :?> string))
           && (match entry.Value with
               | :? string as value -> not (hasUnpairedSurrogate value)
               | _ -> true))

/// True when two environment names are equal under the platform comparer (Windows: ignoring
/// case; MSYS, Cygwin or Python can build a block holding both `Path` and `PATH`). The compiler
/// keeps the first by the OS rule, which only the one-shot route sees, so such an invocation runs
/// one-shot (PERF-PRODUCTS-001 R55).
let hasRepeatedNames (environment: IDictionary) =
    let names =
        HashSet<string>(
            if OperatingSystem.IsWindows() then
                StringComparer.OrdinalIgnoreCase
            else
                StringComparer.Ordinal
        )

    Seq.cast<DictionaryEntry> environment
    |> Seq.exists (fun entry -> not (names.Add(entry.Key :?> string)))

/// The route of one invocation: Ok pipe for the compile host, Error reason for one bukc-host
/// process.
let route
    (hostSetting: string option)
    (imageDirectory: string)
    (argv: string[])
    (workingDirectory: string)
    (environment: IDictionary)
    =
    if hostSetting = Some "0" then
        Error "BUK_HOST=0"
    // Any `host` token, not only the first: global options may precede the command word
    // (`bukc --diagnostics json host`), and one-shot is always exact (PERF-PRODUCTS-001 R50).
    elif Array.contains "host" argv then
        Error "host-command"
    elif Array.exists isDriveRelative argv then
        Error "drive-relative"
    elif not (isTransportable argv workingDirectory environment) then
        Error "untransportable-text"
    elif hasRepeatedNames environment then
        Error "repeated-environment-name"
    elif PipeIdentity.isReadyToRunImage imageDirectory || hostSetting = Some "1" then
        Ok(PipeIdentity.pipeName imageDirectory)
    else
        Error "il-image"

let private tryConnect (pipe: string) (milliseconds: int) =
    let client =
        new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.CurrentUserOnly)

    try
        client.Connect milliseconds
        Some client
    with
    | :? TimeoutException
    | :? IOException
    | :? UnauthorizedAccessException ->
        client.Dispose()
        None

[<Literal>]
let private ConnectSliceMilliseconds = 50

/// Connects to the host serving `pipe`, starting one when the pipe is absent. None when no
/// host answered within the connect window.
let connect (runtime: ClientRuntime) (pipe: string) =
    match tryConnect pipe 0 with
    | Some client -> Some client
    | None ->
        match runtime.StartHost() with
        | None -> None
        | Some host ->
            try
                let watch = Stopwatch.StartNew()
                let mutable connected = None
                let mutable waiting = true

                while waiting && connected.IsNone && watch.Elapsed < runtime.ConnectWindow do
                    let remaining = int (runtime.ConnectWindow - watch.Elapsed).TotalMilliseconds
                    connected <- tryConnect pipe (max 1 (min ConnectSliceMilliseconds remaining))

                    // A host that ended for any reason other than another host serving the
                    // pipe will never answer: stop waiting.
                    match host.Exited() with
                    | Some code when code <> PipeAlreadyServed && connected.IsNone -> waiting <- false
                    | _ -> ()

                connected
            finally
                host.Release()

/// The host's frames up to its exit frame: Some(exit code, output frames), or None when the
/// connection ended or broke before the exit frame.
let private exchange (runtime: ClientRuntime) (connection: Stream) (argv: string[]) =
    try
        HostProtocol.writeRequest connection argv runtime.WorkingDirectory runtime.Environment
        let buffered = ResizeArray<HostProtocol.HostFrame>()
        let mutable result = None
        let mutable reading = true

        while reading do
            match HostProtocol.readFrame connection with
            | None -> reading <- false
            | Some frame ->
                match frame.ExitCode with
                | Some code ->
                    result <- Some code
                    reading <- false
                | None -> buffered.Add frame

        result |> Option.map (fun code -> code, buffered)
    with
    | :? InvalidDataException
    | :? IOException
    | :? ObjectDisposedException -> None

/// Sends the request and returns the host's exit code after writing its buffered output;
/// None when the connection ended or broke before the exit frame (nothing is written). The
/// output is written outside the failure handling: once the exit frame arrived the command
/// ran, so a failing writer never reruns it one-shot (PERF-PRODUCTS-001 R22).
let serve (runtime: ClientRuntime) (connection: Stream) (argv: string[]) =
    exchange runtime connection argv
    |> Option.map (fun (code, buffered) ->
        for frame in buffered do
            (if frame.ToError then runtime.Error else runtime.Out).Write frame.Text

        runtime.Out.Flush()
        runtime.Error.Flush()
        code)

/// Runs one invocation, records its route and returns its exit code.
let run (runtime: ClientRuntime) (argv: string[]) =
    let served =
        match route runtime.HostSetting runtime.ImageDirectory argv runtime.WorkingDirectory runtime.Environment with
        | Error reason -> Error reason
        | Ok pipe ->
            match connect runtime pipe with
            | None -> Error "no-host"
            | Some connection ->
                use connection = connection

                match serve runtime connection argv with
                | Some code -> Ok(pipe, code)
                | None -> Error "host-ended"

    match served with
    | Ok(pipe, code) ->
        runtime.RecordRoute("host " + pipe)
        code
    | Error reason ->
        runtime.RecordRoute("one-shot " + reason)
        runtime.RunOneShot argv

// JOBOBJECT_EXTENDED_LIMIT_INFORMATION, for a job whose last handle kills its processes.
[<Struct; StructLayout(LayoutKind.Sequential)>]
type private JobLimits =
    val mutable PerProcessUserTimeLimit: int64
    val mutable PerJobUserTimeLimit: int64
    val mutable LimitFlags: uint32
    val mutable MinimumWorkingSetSize: unativeint
    val mutable MaximumWorkingSetSize: unativeint
    val mutable ActiveProcessLimit: uint32
    val mutable Affinity: unativeint
    val mutable PriorityClass: uint32
    val mutable SchedulingClass: uint32
    val mutable ReadOperationCount: uint64
    val mutable WriteOperationCount: uint64
    val mutable OtherOperationCount: uint64
    val mutable ReadTransferCount: uint64
    val mutable WriteTransferCount: uint64
    val mutable OtherTransferCount: uint64
    val mutable ProcessMemoryLimit: unativeint
    val mutable JobMemoryLimit: unativeint
    val mutable PeakProcessMemoryUsed: unativeint
    val mutable PeakJobMemoryUsed: unativeint

[<DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)>]
extern nativeint private createJobObject(nativeint attributes, nativeint name)

[<DllImport("kernel32.dll", EntryPoint = "SetInformationJobObject", SetLastError = true)>]
extern int private setInformationJobObject(nativeint job, int infoClass, JobLimits& info, uint32 length)

[<DllImport("kernel32.dll", EntryPoint = "AssignProcessToJobObject", SetLastError = true)>]
extern int private assignProcessToJobObject(nativeint job, nativeint processHandle)

[<DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)>]
extern int private closeJobHandle(nativeint handle)

[<Literal>]
let private ExtendedLimitInformation = 9

[<Literal>]
let private KillOnJobClose = 0x00002000u

/// A Windows job that kills its processes when its last handle closes: the client holds that
/// handle, so a killed client (taskkill without /T, an IDE or CI timeout) also ends the one-shot
/// compiler and every process it started (PERF-PRODUCTS-001 R55). None elsewhere, or when the
/// job cannot be created; the child then runs unbound, as on Linux.
let private killOnCloseJob () =
    if not (OperatingSystem.IsWindows()) then
        None
    else
        let job = createJobObject (0n, 0n)

        if job = 0n then
            None
        else
            let mutable limits = JobLimits()
            limits.LimitFlags <- KillOnJobClose

            if
                setInformationJobObject (job, ExtendedLimitInformation, &limits, uint32 (Marshal.SizeOf<JobLimits>()))
                <> 0
            then
                Some job
            else
                closeJobHandle job |> ignore
                None

/// The exit code of an invocation whose bukc-host could not be started (the shell's
/// "command not found" code).
[<Literal>]
let HostMissing = 127

/// Runs bukc-host once with the same arguments, the inherited environment block and the
/// inherited standard streams, and returns its exit code; a bukc-host that cannot be started
/// is one diagnostic and HostMissing. Ctrl+C reaches the child through the console; the client
/// waits for it so the child's exit code is the invocation's. On Windows the child runs in a
/// kill-on-close job the client holds, so it ends when the client ends.
let runOneShot (error: TextWriter) (hostPath: string) (argv: string[]) =
    let start = ProcessStartInfo(hostPath)

    for argument in argv do
        start.ArgumentList.Add argument

    start.UseShellExecute <- false
    let keepWaiting = ConsoleCancelEventHandler(fun _ args -> args.Cancel <- true)
    Console.CancelKeyPress.AddHandler keepWaiting
    let job = killOnCloseJob ()

    try
        try
            use child = Process.Start start
            // The child is assigned before it can start a process of its own: the .NET host
            // starts the compiler long before the compiler starts a linker or a program.
            job
            |> Option.iter (fun job -> assignProcessToJobObject (job, child.Handle) |> ignore)

            child.WaitForExit()
            child.ExitCode
        with :? ComponentModel.Win32Exception as problem ->
            error.WriteLine("bukc: cannot start the compiler " + hostPath + ": " + problem.Message)
            error.Flush()
            HostMissing
    finally
        Console.CancelKeyPress.RemoveHandler keepWaiting
        job |> Option.iter (closeJobHandle >> ignore)
