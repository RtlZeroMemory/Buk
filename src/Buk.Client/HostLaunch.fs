// What this file is:
// HostLaunch, the start of a detached compile host (`bukc-host host`) by the client (HOST1, SGC1).
// What it does:
// Starts the image's bukc-host with the argument `host` and the image directory as working
// directory, in the client's environment (which carries the server GC setting, ruling R47),
// and returns a handle the client polls while it waits for the pipe.
// Why and how:
// The host outlives the client for up to its idle timeout, so it must hold nothing of the
// caller: on Windows it is created with bInheritHandles=FALSE and DETACHED_PROCESS (a host that
// inherited the client's stdout would keep the caller's pipe open until it exits, and a host
// in the user's directory would pin it); on Linux its standard streams are pipes the client
// closes at once, and it is started through setsid when available (a session of its own). The
// host inherits the client's environment block unchanged, so it sees the same environment the
// request forwards.
module Buk.Client.HostLaunch

open System
open System.Diagnostics
open System.Runtime.InteropServices

/// A started host process: Exited reports its exit code once it has ended; Release frees the
/// client's handle (never the host). A class, not a record: see HostProtocol.HostFrame.
[<Sealed>]
type StartedHost(exited: unit -> int option, release: unit -> unit) =
    member _.Exited() = exited ()
    member _.Release() = release ()

[<Struct; StructLayout(LayoutKind.Sequential)>]
type private StartupInfo =
    [<DefaultValue>]
    val mutable cb: int

    [<DefaultValue>]
    val mutable reserved: nativeint

    [<DefaultValue>]
    val mutable desktop: nativeint

    [<DefaultValue>]
    val mutable title: nativeint

    [<DefaultValue>]
    val mutable x: int

    [<DefaultValue>]
    val mutable y: int

    [<DefaultValue>]
    val mutable xSize: int

    [<DefaultValue>]
    val mutable ySize: int

    [<DefaultValue>]
    val mutable xCountChars: int

    [<DefaultValue>]
    val mutable yCountChars: int

    [<DefaultValue>]
    val mutable fillAttribute: int

    [<DefaultValue>]
    val mutable flags: int

    [<DefaultValue>]
    val mutable showWindow: int16

    [<DefaultValue>]
    val mutable reserved2Count: int16

    [<DefaultValue>]
    val mutable reserved2: nativeint

    [<DefaultValue>]
    val mutable stdInput: nativeint

    [<DefaultValue>]
    val mutable stdOutput: nativeint

    [<DefaultValue>]
    val mutable stdError: nativeint

[<Struct; StructLayout(LayoutKind.Sequential)>]
type private ProcessInformation =
    [<DefaultValue>]
    val mutable processHandle: nativeint

    [<DefaultValue>]
    val mutable threadHandle: nativeint

    [<DefaultValue>]
    val mutable processId: int

    [<DefaultValue>]
    val mutable threadId: int

[<DllImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true)>]
extern int private createProcess(
    nativeint applicationName,
    nativeint commandLine,
    nativeint processAttributes,
    nativeint threadAttributes,
    int inheritHandles,
    uint32 creationFlags,
    nativeint environment,
    nativeint currentDirectory,
    StartupInfo& startupInfo,
    ProcessInformation& processInformation
)

[<DllImport("kernel32.dll", EntryPoint = "GetExitCodeProcess", SetLastError = true)>]
extern int private getExitCodeProcess(nativeint processHandle, uint32& exitCode)

[<DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)>]
extern int private closeHandle(nativeint handle)

[<Literal>]
let private DetachedProcess = 0x00000008u

[<Literal>]
let private CreateNewProcessGroup = 0x00000200u

[<Literal>]
let private StillActive = 259u

let private startWindows (hostPath: string) (imageDirectory: string) =
    let commandLine = Marshal.StringToHGlobalUni("\"" + hostPath + "\" host")
    let application = Marshal.StringToHGlobalUni hostPath
    let directory = Marshal.StringToHGlobalUni imageDirectory

    try
        let mutable startup = StartupInfo()
        startup.cb <- Marshal.SizeOf<StartupInfo>()
        let mutable information = ProcessInformation()

        // lpEnvironment = null: the host inherits this process's environment block.
        let created =
            createProcess (
                application,
                commandLine,
                0n,
                0n,
                0,
                DetachedProcess ||| CreateNewProcessGroup,
                0n,
                directory,
                &startup,
                &information
            )

        if created = 0 then
            None
        else
            closeHandle information.threadHandle |> ignore
            let handle = information.processHandle

            Some(
                StartedHost(
                    (fun () ->
                        let mutable code = 0u

                        if getExitCodeProcess (handle, &code) <> 0 && code <> StillActive then
                            Some(int code)
                        else
                            None),
                    (fun () -> closeHandle handle |> ignore)
                )
            )
    finally
        Marshal.FreeHGlobal commandLine
        Marshal.FreeHGlobal application
        Marshal.FreeHGlobal directory

// util-linux setsid: the host leads its own session, so a terminal's Ctrl+C or hangup for the
// invocation that started it does not reach it (the Windows start uses a new process group).
// `--wait` keeps the handle the client polls on the host's exit code even when setsid must
// fork. Without setsid the host stays in the caller's session and process group.
let private sessionLeaders = [ "/usr/bin/setsid"; "/bin/setsid" ]

let private startUnix (hostPath: string) (imageDirectory: string) =
    let start =
        match List.tryFind IO.File.Exists sessionLeaders with
        | Some setsid ->
            let start = ProcessStartInfo(setsid)
            start.ArgumentList.Add "--wait"
            start.ArgumentList.Add hostPath
            start
        | None -> ProcessStartInfo(hostPath)

    start.ArgumentList.Add "host"
    start.WorkingDirectory <- imageDirectory
    start.UseShellExecute <- false
    start.RedirectStandardInput <- true
    start.RedirectStandardOutput <- true
    start.RedirectStandardError <- true

    match Process.Start start with
    | null -> None
    | child ->
        child.StandardInput.Close()
        child.StandardOutput.Close()
        child.StandardError.Close()

        Some(
            StartedHost((fun () -> if child.HasExited then Some child.ExitCode else None), (fun () -> child.Dispose()))
        )

/// Starts `bukc-host host` detached; None when the process could not be created.
let start (hostPath: string) (imageDirectory: string) =
    try
        if OperatingSystem.IsWindows() then
            startWindows hostPath imageDirectory
        else
            startUnix hostPath imageDirectory
    with
    | :? ComponentModel.Win32Exception
    | :? InvalidOperationException
    | :? IO.IOException -> None
