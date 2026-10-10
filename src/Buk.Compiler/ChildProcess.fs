// What this file is:
// ChildProcess, the host owner for running a tool and capturing both output pipes.
// What it does:
// Starts a configured process for one request, drains stdout and stderr concurrently, waits for
// exit and returns the exit code, both captured texts and the child's processor time where the
// platform still reports it after exit.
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
// entries). A name found nowhere fails with the message Process.Start gives for it.
namespace Buk.Compiler

open System
open System.ComponentModel
open System.Diagnostics
open System.IO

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

    let private candidates (request: BuildRequest) (name: string) =
        let entries =
            BuildRequest.searchPath request
            |> List.map _.Trim('"')
            |> List.filter (String.IsNullOrEmpty >> not)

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

    // The text Process.Start gives when it cannot find the program (ERROR_FILE_NOT_FOUND / ENOENT).
    let private notFound (fileName: string) (workingDirectory: string) =
        let code = 2

        Win32Exception(
            code,
            $"An error occurred trying to start process '{fileName}' with working directory '{workingDirectory}'. {Win32Exception(code).Message}"
        )

    /// Runs `start` for `request` with both standard streams redirected and returns after the
    /// child exits and both pipes reach end of stream.
    let run (request: BuildRequest) (start: ProcessStartInfo) =
        start.UseShellExecute <- false
        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true

        if String.IsNullOrEmpty start.WorkingDirectory then
            start.WorkingDirectory <- request.WorkingDirectory

        start.Environment.Clear()

        for variable in request.Environment do
            start.Environment[variable.Key] <- variable.Value

        match resolve request start.FileName with
        | Some program -> start.FileName <- program
        | None -> raise (notFound start.FileName start.WorkingDirectory)

        use child = Process.Start start

        let processorTime () =
            try
                Some child.TotalProcessorTime
            with :? System.InvalidOperationException ->
                None

        let standardOutput = child.StandardOutput.ReadToEndAsync()
        let standardError = child.StandardError.ReadToEndAsync()
        child.WaitForExit()

        { ExitCode = child.ExitCode
          StandardOutput = standardOutput.GetAwaiter().GetResult()
          StandardError = standardError.GetAwaiter().GetResult()
          ProcessorTime = processorTime () }
