// What this file is:
// The entry point of `bukc`, the NativeAOT compile client (HOST1).
// What it does:
// Binds one invocation to its process: the image directory is the client's own directory
// (bukc-host lies beside it), the effective environment (server GC unless set) is fixed before
// the request snapshot, output goes to the console writers, and the exit code is the compiler's.
// Why and how:
// All behavior lives in ClientRoute so tests drive it in process with their own streams,
// host start and one-shot runner; this file only supplies the real ones.
module Buk.Client.Program

open System

[<EntryPoint>]
let main argv =
    ClientRoute.useServerGcUnlessSet ()
    let environment = Environment.GetEnvironmentVariables()
    let imageDirectory = AppContext.BaseDirectory
    let hostPath = PipeIdentity.hostExecutable imageDirectory

    let runtime =
        ClientRoute.ClientRuntime(
            imageDirectory,
            Option.ofObj (Environment.GetEnvironmentVariable "BUK_HOST"),
            environment,
            Environment.CurrentDirectory,
            Console.Out,
            Console.Error,
            (fun () -> HostLaunch.start hostPath imageDirectory),
            TimeSpan.FromSeconds 2.0,
            ClientRoute.runOneShot Console.Error hostPath
        )

    ClientRoute.run runtime argv
