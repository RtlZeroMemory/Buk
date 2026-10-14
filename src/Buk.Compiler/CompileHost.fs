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
// request served here equals the one-shot command (decision HOST1, PERF-PRODUCTS-001 R26-R30). The pipe is
// created CurrentUserOnly and, for its first instance, FirstPipeInstance, so a pre-existing pipe
// of that name (another host or a squatter) makes startup fail with exit 2. A new listening
// instance exists before a connected one is handed off, so the name never disappears while the
// host runs. A malformed request, or one whose argv holds a Windows drive-relative path (R27) or
// the `host` command, is refused: the host writes the reason to its own standard error and ends
// the connection without an exit frame, so the client runs the command one-shot and never
// reports a refusal as its result (PERF-PRODUCTS-001 R30 as amended by R55). A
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

    // A well-formed request the host serves, or the reason it refuses it.
    let private refuse (request: HostRequest) =
        match request.Arguments |> List.tryFind BuildRequest.isDriveRelative with
        | Some argument -> Error $"drive-relative argument '{argument}' (run the command without the host)"
        | None ->
            match CommandLine.parse (Array.ofList request.Arguments) with
            | CommandLine.Run invocation when invocation.Path = [ "host" ] ->
                Error "a compile host does not serve 'host'"
            | _ -> Ok request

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

            // A refused request: the reason goes to the host's own diagnostics; its connection
            // closes without an exit frame, so the client reruns the command one-shot.
            let refused (reason: string) =
                lock host.Error (fun () -> host.Error.WriteLine $"bukc host: refused request: {reason}")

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
                          ParentHasConsole = host.ParentHasConsole
                          Workers = host.Workers
                          JobsOverride = None
                          DefaultJobs = Buk.Base.WorkerBudget.shared.Capacity
                          UserStore = true }

                    match execute request with
                    | Ok code ->
                        reply pending.Pipe (output.Frames()) code
                        close pending.Pipe

                        if pending.StopsHost || GC.GetTotalMemory false > options.HeapCeilingBytes then
                            stop.Cancel()
                    // A command whose cancellation (its client left) surfaced as the exception
                    // has nobody to answer and leaves nothing behind; the host keeps serving.
                    | Error failure when
                        pending.Cancellation.IsCancellationRequested
                        && (failure.SourceException :? OperationCanceledException)
                        ->
                        close pending.Pipe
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

            // Reads, checks and queues one connection's request; true once the worker owns it (and
            // with it the connection and its `finish`). A disconnect cancels a queued request.
            let admit (pipe: NamedPipeServerStream) =
                let read = Task.Run(fun () -> CompileHostProtocol.readFrame pipe)

                if not (read.Wait requestTimeout) then
                    false
                else
                    match read.Result with
                    | Ok None -> false
                    | Error reason ->
                        refused reason
                        false
                    | Ok(Some payload) ->
                        match CompileHostProtocol.decodeRequest payload |> Result.bind refuse with
                        | Error reason ->
                            refused reason
                            false
                        | Ok request ->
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
                                with
                                | :? InvalidOperationException
                                | :? ObjectDisposedException -> false

                            if queued then
                                // The client sends nothing after its request: a completed read
                                // means it disconnected (or broke the protocol).
                                let cancel () =
                                    try
                                        cancellation.Cancel()
                                    with :? ObjectDisposedException ->
                                        ()

                                try
                                    pipe
                                        .ReadAsync(Array.zeroCreate<byte> 1, 0, 1)
                                        .ContinueWith(fun (_: Task<int>) -> cancel ())
                                    |> ignore
                                with _ ->
                                    cancel ()

                            queued

            // Any failure before the worker owns the connection closes it and ends its count.
            let accept (pipe: NamedPipeServerStream) =
                Task.Run(fun () ->
                    let owned =
                        try
                            admit pipe
                        with _ ->
                            false

                    if not owned then
                        finish ()
                        close pipe)
                |> ignore

            let quiet () =
                TimeSpan.FromMilliseconds(float (Environment.TickCount64 - Volatile.Read &lastActivity.contents))

            let mutable listening = first
            let mutable waiting = listening.WaitForConnectionAsync stop.Token
            let mutable serving = true

            // One pending connection wait spans the loop; the idle deadline is re-checked whenever
            // it passes (the full period while requests are outstanding), so a host idles out
            // after its last request ends as well as when it never served one.
            while serving do
                let deadline =
                    if Volatile.Read &outstanding.contents = 0 then
                        max (options.IdleTimeout - quiet ()) TimeSpan.Zero
                    else
                        options.IdleTimeout

                do
                    use timer = CancellationTokenSource.CreateLinkedTokenSource stop.Token

                    Task.WhenAny([| waiting; Task.Delay(deadline, timer.Token) |]).GetAwaiter().GetResult()
                    |> ignore

                    timer.Cancel()

                if waiting.IsCompletedSuccessfully then
                    Interlocked.Increment &outstanding.contents |> ignore
                    let connected = listening
                    listening <- listen options.Pipe false
                    waiting <- listening.WaitForConnectionAsync stop.Token
                    accept connected
                elif stop.IsCancellationRequested then
                    serving <- false
                elif waiting.IsCompleted then
                    // A failed wait (a client that broke off while connecting): listen afresh.
                    let next = listen options.Pipe false
                    close listening
                    listening <- next
                    waiting <- listening.WaitForConnectionAsync stop.Token
                elif Volatile.Read &outstanding.contents = 0 && quiet () >= options.IdleTimeout then
                    serving <- false

            close listening
            queue.CompleteAdding()
            worker.Join()

            match crash.Value with
            | Some failure ->
                failure.Throw()
                1
            | None -> 0
