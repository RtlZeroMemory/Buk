// What this file is:
// The entry point of `bukc`, the NativeAOT compile client (HOST1).
// What it does:
// Binds one invocation to its process: the image directory is the client's own directory
// (bukc-host lies beside it), the client's control variables leave the environment before the
// request snapshot, a host it starts gets that environment with server GC unless set (SGC1),
// output goes to the console writers, the route goes to BUK_CLIENT_ROUTE_FILE when set, and the
// exit code is the compiler's.
// Why and how:
// All behavior lives in ClientRoute so tests drive it in process with their own streams,
// host start and one-shot runner; this file only supplies the real ones.
module Buk.Client.Program

open System

[<EntryPoint>]
let main argv =
    let hostSetting, routeFile = ClientRoute.takeControlVariables ()
    let environment = Environment.GetEnvironmentVariables()
    let imageDirectory = AppContext.BaseDirectory
    let hostPath = PipeIdentity.hostExecutable imageDirectory

    let runtime =
        ClientRoute.ClientRuntime(
            imageDirectory,
            hostSetting,
            environment,
            Environment.CurrentDirectory,
            Console.Out,
            Console.Error,
            (fun () -> HostLaunch.start hostPath imageDirectory (ClientRoute.hostStartEnvironment environment)),
            TimeSpan.FromSeconds 2.0,
            ClientRoute.runOneShot Console.Error hostPath,
            (fun route -> routeFile |> Option.iter (fun path -> ClientRoute.writeRouteRecord path route))
        )

    ClientRoute.run runtime argv
