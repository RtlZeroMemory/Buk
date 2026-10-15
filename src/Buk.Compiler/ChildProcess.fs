// What this file is:
// ChildProcess, the host owner for running a tool and capturing both output pipes.
// What it does:
// Starts a configured process for one request with an empty, closed standard input, drains
// stdout and stderr concurrently, waits for exit (cancellably) and returns the exit code, both
// captured texts and the child's processor time where the platform still reports it after exit.
// Why and how:
// Reading one redirected pipe to completion before the other deadlocks when the child
// fills the unread pipe's buffer and blocks writing (a linker or Clang emitting many
// diagnostics). Both reads start before the wait, so neither pipe can stall the child.
// Start failures propagate to the caller, which owns their classification. Windows reports
// an exited child's processor time through its open handle; Linux reaps the child in
// WaitForExit, after which .NET cannot read /proc and throws, so the time is absent there.
// A child receives exactly the request's environment block and, unless the caller names
// another, the request's working directory. Process.Start would search the compiler
// process's own directory and PATH for a bare program name, so `resolve` searches the
// request's instead, in the platform's order (Windows CreateProcess: the image directory, the
// working directory, the system directories, then PATH, appending `.exe` to a name without an
// extension; Linux .NET: the image directory, the working directory, then executable PATH
// entries). A name found nowhere fails with the message Process.Start gives for it. A child never
// reads the compiler's standard input: a compile host has none and a one-shot compiler's would
// make a measured program's result depend on the route, so every child gets an empty one on both
// routes. When the request is cancelled (a host client that disconnects) the wait ends, the
// child's whole process tree is killed and OperationCanceledException leaves `run`, so a program
// that never ends cannot hold a compile host (PERF-PRODUCTS-001 R55).
// BuildRequest captures the serving process's console association at request construction.
// An associated parent's children inherit its console; a detached parent selects CreateNoWindow
// so Windows does not allocate a console per tool (PERF-PARALLEL-001 S5-R64). Every stream stays
// redirected on both routes; launch never rereads the process console. .NET ignores the flag
// on Linux, which has no console to allocate.
// On Linux `start` retries a start that fails with ETXTBSY ("Text file busy"): a just-written
// executable is busy while any child forked during the write still holds an inherited writer
// descriptor until its own exec, and the compiler writes outputs in process while other threads
// fork (PERF-VERIFY-001 R48/R49). No child exists after that failure, so a retry has no side
// effect; it is bounded (`StartAttempts` attempts, `StartRetryDelay` doubling up to
// `StartRetryDelayCap`, about 1.6 s in all) and every other start failure propagates at once.
namespace Buk.Compiler

open System
open System.ComponentModel
open System.Diagnostics
open System.IO
open System.Threading
open System.Threading.Tasks

type internal CapturedProcess =
    { ExitCode: int
      StandardOutput: string
      StandardError: string
      ProcessorTime: System.TimeSpan option }

[<RequireQualifiedAccess>]
module internal ChildProcess =
    let private imageDirectory () =
        match Environment.ProcessPath with
        | null -> None
        | path -> Option.ofObj (Path.GetDirectoryName path)

    let private executable (path: string) =
        if OperatingSystem.IsWindows() then
            File.Exists path
        else
            File.Exists path
            && (File.GetUnixFileMode path
                &&& (UnixFileMode.UserExecute
                     ||| UnixFileMode.GroupExecute
                     ||| UnixFileMode.OtherExecute))
               <> UnixFileMode.None

    // The request's PATH entries without quotes. An empty element is skipped: POSIX reads it
    // as the current directory, which neither search here consults through PATH.
    let private pathEntries (request: BuildRequest) =
        BuildRequest.searchPath request
        |> List.map _.Trim('"')
        |> List.filter (String.IsNullOrEmpty >> not)

    let private candidates (request: BuildRequest) (name: string) =
        let entries = pathEntries request

        if OperatingSystem.IsWindows() then
            let windows = Environment.GetFolderPath Environment.SpecialFolder.Windows

            let file =
                if Path.HasExtension name || name.EndsWith('.') then
                    name
                else
                    name + ".exe"

            (Option.toList (imageDirectory ())
             @ [ request.WorkingDirectory
                 Environment.SystemDirectory
                 Path.Combine(windows, "System")
                 windows ])
            @ entries
            |> List.map (fun directory -> directory, file, File.Exists)
        else
            (Option.toList (imageDirectory ()) @ [ request.WorkingDirectory ]
             |> List.map (fun directory -> directory, name, File.Exists))
            @ (entries |> List.map (fun directory -> directory, name, executable))

    /// The program a request starts for `fileName`: a fully qualified path as written, a
    /// relative path with a directory against the request directory, and a bare name searched
    /// as the platform searches it with the request's directory and PATH.
    let resolve (request: BuildRequest) (fileName: string) =
        if Path.IsPathFullyQualified fileName then
            Some fileName
        elif fileName.IndexOfAny [| '\\'; '/' |] >= 0 then
            Some(Path.GetFullPath(fileName, request.WorkingDirectory))
        else
            candidates request fileName
            |> List.tryPick (fun (directory, file, accepted) ->
                try
                    let path = Path.Combine(directory, file)
                    if accepted path then Some path else None
                with :? ArgumentException ->
                    None)

    /// The first executable `name` in the request's PATH alone, as `which` finds it (no image or
    /// working directory step); a relative entry resolves against the request directory and an
    /// empty element is skipped (`which` would read it as the current directory).
    let searchPathFor (request: BuildRequest) (name: string) =
        pathEntries request
        |> List.tryPick (fun directory ->
            try
                let path = Path.GetFullPath(Path.Combine(directory, name), request.WorkingDirectory)
                if executable path then Some path else None
            with :? ArgumentException ->
                None)

    // The text Process.Start gives when it cannot find the program (ERROR_FILE_NOT_FOUND / ENOENT).
    let private notFound (fileName: string) (workingDirectory: string) =
        let code = 2

        Win32Exception(
            code,
            $"An error occurred trying to start process '{fileName}' with working directory '{workingDirectory}'. {Win32Exception(code).Message}"
        )

    /// Linux ETXTBSY: the start's executable is open for writing somewhere.
    [<Literal>]
    let TextFileBusy = 26

    [<Literal>]
    let StartAttempts = 8

    let StartRetryDelay = TimeSpan.FromMilliseconds 25.0
    let StartRetryDelayCap = TimeSpan.FromMilliseconds 400.0

    /// Whether a start failure is the transient ETXTBSY of a just-written executable. Windows
    /// reports Win32 codes, where 26 means something else, so it never retries there.
    let textFileBusy (windows: bool) (failure: exn) =
        match failure with
        | :? Win32Exception as error -> not windows && error.NativeErrorCode = TextFileBusy
        | _ -> false

    /// The bounded ETXTBSY retry around `launch` (Process.Start in `start`; a test counts
    /// attempts through its own). `windows` selects the platform's error meaning.
    let startWith
        (windows: bool)
        (launch: ProcessStartInfo -> Process)
        (cancellation: CancellationToken)
        (info: ProcessStartInfo)
        =
        let rec attempt number (delay: TimeSpan) =
            let started =
                try
                    Ok(launch info)
                with failure when number < StartAttempts && textFileBusy windows failure ->
                    Error()

            match started with
            | Ok child -> child
            | Error() ->
                Task.Delay(delay, cancellation).GetAwaiter().GetResult()

                attempt
                    (number + 1)
                    (if delay * 2.0 < StartRetryDelayCap then
                         delay * 2.0
                     else
                         StartRetryDelayCap)

        attempt 1 StartRetryDelay

    /// Process.Start with the bounded ETXTBSY retry; the one spawn owner for tests too.
    let start (cancellation: CancellationToken) (info: ProcessStartInfo) =
        startWith (OperatingSystem.IsWindows()) Process.Start cancellation info

    /// The start options of every child `run` starts for `request`: no shell, all three
    /// standard streams redirected, the captured parent's console policy, the request's working directory (unless the
    /// caller named one) and environment block, and the program resolved on the request's
    /// search path.
    let prepare (request: BuildRequest) (info: ProcessStartInfo) =
        info.UseShellExecute <- false
        info.RedirectStandardInput <- true
        info.RedirectStandardOutput <- true
        info.RedirectStandardError <- true
        info.CreateNoWindow <- not request.ParentHasConsole

        if String.IsNullOrEmpty info.WorkingDirectory then
            info.WorkingDirectory <- request.WorkingDirectory

        info.Environment.Clear()

        for variable in request.Environment do
            info.Environment[variable.Key] <- variable.Value

        match resolve request info.FileName with
        | Some program -> info.FileName <- program
        | None -> raise (notFound info.FileName info.WorkingDirectory)

    /// Runs `info` for `request` with the options of `prepare` (an empty standard input, both
    /// output streams redirected, the captured console policy), and returns after the child exits and both pipes
    /// reach end of stream. A cancelled request kills the child's process tree and raises
    /// OperationCanceledException.
    let run (request: BuildRequest) (info: ProcessStartInfo) =
        prepare request info
        use child = start request.Cancellation info

        let processorTime () =
            try
                Some child.TotalProcessorTime
            with :? System.InvalidOperationException ->
                None

        child.StandardInput.Close()
        let standardOutput = child.StandardOutput.ReadToEndAsync()
        let standardError = child.StandardError.ReadToEndAsync()

        try
            child.WaitForExitAsync(request.Cancellation).GetAwaiter().GetResult()
        with :? OperationCanceledException ->
            try
                child.Kill true
            with
            | :? InvalidOperationException
            | :? Win32Exception -> ()

            child.WaitForExit()
            reraise ()

        // The asynchronous wait ends with the process; this one also waits for its output.
        child.WaitForExit()

        { ExitCode = child.ExitCode
          StandardOutput = standardOutput.GetAwaiter().GetResult()
          StandardError = standardError.GetAwaiter().GetResult()
          ProcessorTime = processorTime () }
