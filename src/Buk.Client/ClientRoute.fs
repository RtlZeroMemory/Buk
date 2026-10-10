// What this file is:
// ClientRoute, the route of one `bukc` invocation: the compile host or one bukc-host process.
// What it does:
// Decides the route (BUK_HOST, the image kind, the `host` command, drive-relative arguments),
// connects to the image's host (starting it when its pipe is absent, for at most the connect
// window), sends the request, buffers the host's output frames and writes them when the exit
// frame arrives. Any host failure before the exit frame discards the buffer and runs the same
// arguments as one ordinary bukc-host process with inherited standard streams.
// Why and how:
// Host and one-shot run the same compiler driver (HOST1, plan §4.3 "one route"), so the client
// only transports: argv, cwd and the entire environment go in; output text and the exit code
// come back. Buffering until the exit frame (ruling R22) keeps a host crash from producing
// partial output twice. Standard input is never forwarded.
module Buk.Client.ClientRoute

open System
open System.Collections
open System.Diagnostics
open System.IO
open System.IO.Pipes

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
        runOneShot: string[] -> int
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

/// The exit code of a started host that found its pipe already served by another host.
[<Literal>]
let PipeAlreadyServed = 2

/// A Windows drive-relative path (`C:file`, `C:`): its meaning depends on the per-drive
/// current directory of the calling process, which a host cannot reproduce (ruling R27).
let isDriveRelative (argument: string) =
    argument.Length >= 2
    && Char.IsAsciiLetter argument[0]
    && argument[1] = ':'
    && (argument.Length = 2 || (argument[2] <> '\\' && argument[2] <> '/'))

/// The route of one invocation: Some pipe for the compile host, None for one bukc-host process.
let route (hostSetting: string option) (imageDirectory: string) (argv: string[]) =
    if hostSetting = Some "0" then
        None
    elif argv.Length > 0 && argv[0] = "host" then
        None
    elif Array.exists isDriveRelative argv then
        None
    elif PipeIdentity.isReadyToRunImage imageDirectory || hostSetting = Some "1" then
        Some(PipeIdentity.pipeName imageDirectory)
    else
        None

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

/// Sends the request and returns the host's exit code after writing its buffered output;
/// None when the connection ended or broke before the exit frame (nothing is written).
let serve (runtime: ClientRuntime) (connection: Stream) (argv: string[]) =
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

        match result with
        | Some code ->
            for frame in buffered do
                (if frame.ToError then runtime.Error else runtime.Out).Write frame.Text

            runtime.Out.Flush()
            runtime.Error.Flush()
            Some code
        | None -> None
    with
    | :? InvalidDataException
    | :? IOException
    | :? ObjectDisposedException -> None

/// Runs one invocation and returns its exit code.
let run (runtime: ClientRuntime) (argv: string[]) =
    let served =
        match route runtime.HostSetting runtime.ImageDirectory argv with
        | None -> None
        | Some pipe ->
            match connect runtime pipe with
            | None -> None
            | Some connection ->
                use connection = connection
                serve runtime connection argv

    match served with
    | Some code -> code
    | None -> runtime.RunOneShot argv

/// Runs bukc-host once with the same arguments and the inherited standard streams, and
/// returns its exit code. Ctrl+C reaches the child through the console; the client waits for
/// it so the child's exit code is the invocation's.
let runOneShot (hostPath: string) (argv: string[]) =
    let start = ProcessStartInfo(hostPath)

    for argument in argv do
        start.ArgumentList.Add argument

    start.UseShellExecute <- false
    let keepWaiting = ConsoleCancelEventHandler(fun _ args -> args.Cancel <- true)
    Console.CancelKeyPress.AddHandler keepWaiting

    try
        use child = Process.Start start
        child.WaitForExit()
        child.ExitCode
    finally
        Console.CancelKeyPress.RemoveHandler keepWaiting
