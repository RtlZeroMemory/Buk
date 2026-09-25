// What this file is:
// ChildProcess, the host owner for running a tool and capturing both output pipes.
// What it does:
// Starts a configured process, drains stdout and stderr concurrently, waits for exit and
// returns the exit code, both captured texts and the child's processor time where the
// platform still reports it after exit.
// Why and how:
// Reading one redirected pipe to completion before the other deadlocks when the child
// fills the unread pipe's buffer and blocks writing (a linker or Clang emitting many
// diagnostics). Both reads start before the wait, so neither pipe can stall the child.
// Start failures propagate to the caller, which owns their classification. Windows reports
// an exited child's processor time through its open handle; Linux reaps the child in
// WaitForExit, after which .NET cannot read /proc and throws, so the time is absent there.
namespace Buk.Compiler

open System.Diagnostics

type internal CapturedProcess =
    { ExitCode: int
      StandardOutput: string
      StandardError: string
      ProcessorTime: System.TimeSpan option }

[<RequireQualifiedAccess>]
module internal ChildProcess =
    /// Runs `start` with both standard streams redirected and returns after the child exits
    /// and both pipes reach end of stream.
    let run (start: ProcessStartInfo) =
        start.UseShellExecute <- false
        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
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
