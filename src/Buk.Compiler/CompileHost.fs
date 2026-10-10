// What this file is:
// CompileHost, the `bukc host` server: one long-lived compiler process serving client requests.
// What it does:
// Listens on the current user's pipe for this compiler image, reads one request per connection,
// runs requests one at a time in arrival order through the same `execute` as the one-shot CLI,
// and answers with the request's output frames and exit code. A client that disconnects cancels
// its request. The host exits after an idle period, after a request leaves the managed heap
// above its ceiling, after `cache clean`, or (rethrowing) after a request's unhandled exception.
// Why and how:
// Process-lifetime products (LibraryCompilationMemo.shared, toolchain leases, content-keyed
// caches) survive between requests; everything else is a request input (BuildRequest), so a
// request served here equals the one-shot command (decision HOST1, rulings R26-R30). The pipe is
// created CurrentUserOnly and, for its first instance, FirstPipeInstance, so a pre-existing pipe
// of that name (another host or a squatter) makes startup fail with exit 2. A new listening
// instance exists before a connected one is handed off, so the name never disappears while the
// host runs. Requests whose argv holds a Windows drive-relative path (R27) or the `host` command
// are refused with the malformed-request reply; the client runs such commands one-shot. A
// cancelled, failed or capacity-limited request leaves nothing behind (the memo retains only
// successes). An unhandled exception closes its connection without an exit frame (the client
// reruns the command one-shot, R22), drops the queued connections the same way, and rethrows.
namespace Buk.Compiler

open System
open System.Collections.Concurrent
open System.IO
open System.IO.Pipes
open System.Runtime.ExceptionServices
open System.Threading
open System.Threading.Tasks

/// `bukc host` settings: the pipe name, the idle period and the managed-heap ceiling.
type CompileHostOptions =
    { Pipe: string
      IdleTimeout: TimeSpan
      HeapCeilingBytes: int64 }

[<RequireQualifiedAccess>]
module CompileHost =
    /// Idle period after which a host with no running or waiting request exits.
    let defaultIdleTimeout = TimeSpan.FromMinutes 10.0

    /// Managed-heap size above which the host exits after the current request (4 GiB).
    [<Literal>]
    let DefaultHeapCeilingBytes = 4294967296L

    /// Exit code when the pipe already exists or cannot be created.
    [<Literal>]
    let PipeUnavailableExitCode = 2

    // A connected client must send its request within this period.
    let private requestTimeout = TimeSpan.FromSeconds 10.0

    type private Pending =
        { Pipe: NamedPipeServerStream
          Request: HostRequest
          Cancellation: CancellationTokenSource
          StopsHost: bool }

    let private listen name first =
        let options =
            PipeOptions.Asynchronous
            ||| PipeOptions.CurrentUserOnly
            ||| (if first then
                     PipeOptions.FirstPipeInstance
                 else
                     PipeOptions.None)

        new NamedPipeServerStream(
            name,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            options
        )

    let private close (pipe: NamedPipeServerStream) =
        try
            pipe.Dispose()
        with :? IOException ->
            ()

    // Writes the response; a client that has gone away has nobody to answer.
    let private reply (pipe: NamedPipeServerStream) (frames: byte array list) (exit: int) =
        try
            for frame in frames @ [ CompileHostProtocol.exitFrame exit ] do
                CompileHostProtocol.writeFrame pipe frame

            if OperatingSystem.IsWindows() then
                pipe.WaitForPipeDrain()
        with
        | :? IOException
        | :? ObjectDisposedException -> ()

    let private malformed pipe (reason: string) =
        reply pipe [ CompileHostProtocol.outputFrame "stderr" $"bukc host: malformed request: {reason}\n" ] 2

    // The reason a host refuses a well-formed request, if it does.
    let private refusal (request: HostRequest) =
        match request.Arguments |> List.tryFind BuildRequest.isDriveRelative with
        | Some argument -> Some $"drive-relative argument '{argument}' (run the command without the host)"
        | None ->
            match CommandLine.parse (Array.ofList request.Arguments) with
            | CommandLine.Run invocation when invocation.Path = [ "host" ] ->
                Some "a compile host does not serve 'host'"
            | _ -> None

    let private stopsHost (request: HostRequest) =
        match CommandLine.parse (Array.ofList request.Arguments) with
        | CommandLine.Run invocation -> invocation.Path = [ "cache"; "clean" ]
        | _ -> false

    /// Serves requests on `options.Pipe` until the host exits; `execute` runs one command (Program.execute).
    let serve
        (host: BuildRequest)
        (options: CompileHostOptions)
        (execute: BuildRequest -> Result<int, ExceptionDispatchInfo>)
        =
        let first =
            try
                Ok(listen options.Pipe true)
            with
            | :? IOException as problem -> Error problem.Message
            | :? UnauthorizedAccessException as problem -> Error problem.Message

        match first with
        | Error message ->
            host.Error.WriteLine $"bukc host: cannot serve pipe '{options.Pipe}': {message}"
            PipeUnavailableExitCode
        | Ok first ->
            use queue = new BlockingCollection<Pending>()
            use stop = new CancellationTokenSource()
            // Connections accepted and not yet answered or dropped; the host is idle at zero.
            let outstanding = ref 0
            let lastActivity = ref Environment.TickCount64
            let crash: ExceptionDispatchInfo option ref = ref None

            let finish () =
                Volatile.Write(&lastActivity.contents, Environment.TickCount64)
                Interlocked.Decrement &outstanding.contents |> ignore

            let run (pending: Pending) =
                if crash.Value.IsSome || pending.Cancellation.IsCancellationRequested then
                    close pending.Pipe
                else
                    let output = HostOutput()
                    let error = output.Writer "stderr"

                    let request =
                        { Arguments = pending.Request.Arguments
                          WorkingDirectory = pending.Request.WorkingDirectory
                          Environment = pending.Request.Environment
                          Output = output.Writer "stdout"
                          Error = error
                          Warnings = RequestWarnings error
                          Cancellation = pending.Cancellation.Token
                          UserStore = true }

                    match execute request with
                    | Ok code ->
                        reply pending.Pipe (output.Frames()) code
                        close pending.Pipe

                        if pending.StopsHost || GC.GetTotalMemory false > options.HeapCeilingBytes then
                            stop.Cancel()
                    | Error failure ->
                        crash.Value <- Some failure
                        close pending.Pipe
                        stop.Cancel()

            let worker =
                Thread(fun () ->
                    for pending in queue.GetConsumingEnumerable() do
                        try
                            run pending
                        finally
                            finish ())

            worker.Start()

            // Reads, checks and queues one connection's request; a disconnect cancels it.
            let accept (pipe: NamedPipeServerStream) =
                task {
                    let read = Task.Run(fun () -> CompileHostProtocol.readFrame pipe)
                    let! completed = Task.WhenAny(read, Task.Delay requestTimeout)

                    if not (obj.ReferenceEquals(completed, read)) then
                        finish ()
                        close pipe
                    else
                        match read.Result with
                        | Ok None ->
                            finish ()
                            close pipe
                        | Error reason ->
                            finish ()
                            malformed pipe reason
                            close pipe
                        | Ok(Some payload) ->
                            match CompileHostProtocol.decodeRequest payload with
                            | Error reason ->
                                finish ()
                                malformed pipe reason
                                close pipe
                            | Ok request ->
                                match refusal request with
                                | Some reason ->
                                    finish ()
                                    malformed pipe reason
                                    close pipe
                                | None ->
                                    let cancellation = new CancellationTokenSource()

                                    let pending =
                                        { Pipe = pipe
                                          Request = request
                                          Cancellation = cancellation
                                          StopsHost = stopsHost request }

                                    let queued =
                                        try
                                            queue.Add pending
                                            true
                                        with :? InvalidOperationException ->
                                            false

                                    if queued then
                                        // The client sends nothing after its request: a completed
                                        // read means it disconnected (or broke the protocol).
                                        let probe = Array.zeroCreate<byte> 1

                                        pipe
                                            .ReadAsync(probe, 0, 1)
                                            .ContinueWith(fun (_: Task<int>) ->
                                                try
                                                    cancellation.Cancel()
                                                with :? ObjectDisposedException ->
                                                    ())
                                        |> ignore
                                    else
                                        finish ()
                                        close pipe
                }
                |> ignore

            let mutable listening = first
            let mutable serving = true

            while serving do
                let quiet () =
                    TimeSpan.FromMilliseconds(float (Environment.TickCount64 - Volatile.Read &lastActivity.contents))

                use wait = CancellationTokenSource.CreateLinkedTokenSource stop.Token
                let idle = options.IdleTimeout - quiet ()

                if Volatile.Read &outstanding.contents = 0 then
                    wait.CancelAfter(max idle TimeSpan.Zero)

                let connected =
                    try
                        listening.WaitForConnectionAsync(wait.Token).GetAwaiter().GetResult()
                        true
                    with :? OperationCanceledException ->
                        false

                if connected then
                    Interlocked.Increment &outstanding.contents |> ignore
                    let next = listen options.Pipe false
                    accept listening
                    listening <- next
                elif stop.IsCancellationRequested then
                    serving <- false
                elif Volatile.Read &outstanding.contents = 0 && quiet () >= options.IdleTimeout then
                    serving <- false
                else
                    // The wait ended while requests were outstanding: listen on a fresh instance.
                    let next = listen options.Pipe false
                    close listening
                    listening <- next

            close listening
            queue.CompleteAdding()
            worker.Join()

            match crash.Value with
            | Some failure ->
                failure.Throw()
                1
            | None -> 0
