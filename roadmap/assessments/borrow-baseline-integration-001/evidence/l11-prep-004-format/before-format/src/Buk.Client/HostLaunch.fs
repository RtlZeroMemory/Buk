// What this file is:
// HostLaunch, the start of a detached compile host (`bukc-host host`) by the client (HOST1, SGC1).
// What it does:
// Starts the image's bukc-host with the argument `host`, the image directory as working
// directory and exactly the given start environment (the client's, with server GC unless set:
// ClientRoute.hostStartEnvironment, decision SGC1), and returns a handle the client polls while
// it waits for the pipe.
// Why and how:
// The host outlives the client for up to its idle timeout, so it must hold nothing of the
// caller: on Windows it is created with bInheritHandles=FALSE and DETACHED_PROCESS (a host that
// inherited the client's stdout would keep the caller's pipe open until it exits, and a host
// in the user's directory would pin it); on Linux its standard streams are pipes the client
// closes at once, and it is started through `setsid --wait` when available (a session of its
// own); a setsid that ends at once (no `--wait`, as in busybox) falls back to a direct start. On
// Windows the start environment is an explicit Unicode block (CREATE_UNICODE_ENVIRONMENT), sorted
// as the platform requires; on Linux it replaces the inherited ProcessStartInfo environment.
module Buk.Client.HostLaunch

open System
open System.Collections.Generic
open System.Diagnostics
open System.Runtime.InteropServices
open System.Text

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
let private CreateUnicodeEnvironment = 0x00000400u

[<Literal>]
let private StillActive = 259u

// A Windows environment block: `name=value` entries, each ending in NUL, in the given (sorted)
// order, then one more NUL; StringToHGlobalUni adds the final terminator.
let private environmentBlock (environment: IReadOnlyDictionary<string, string>) =
    let block = StringBuilder()

    for entry in environment do
        block.Append(entry.Key).Append('=').Append(entry.Value).Append('\000') |> ignore

    block.Append('\000').ToString()

let private startWindows
    (hostPath: string)
    (imageDirectory: string)
    (environment: IReadOnlyDictionary<string, string>)
    =
    let commandLine = Marshal.StringToHGlobalUni("\"" + hostPath + "\" host")
    let application = Marshal.StringToHGlobalUni hostPath
    let directory = Marshal.StringToHGlobalUni imageDirectory
    let block = Marshal.StringToHGlobalUni(environmentBlock environment)

    try
        let mutable startup = StartupInfo()
        startup.cb <- Marshal.SizeOf<StartupInfo>()
        let mutable information = ProcessInformation()

        let created =
            createProcess (
                application,
                commandLine,
                0n,
                0n,
                0,
                DetachedProcess ||| CreateNewProcessGroup ||| CreateUnicodeEnvironment,
                block,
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
        Marshal.FreeHGlobal block

// util-linux setsid: the host leads its own session, so a terminal's Ctrl+C or hangup for the
// invocation that started it does not reach it (the Windows start uses a new process group).
// `--wait` keeps the handle the client polls on the host's exit code even when setsid must
// fork. Without setsid the host stays in the caller's session and process group.
let private sessionLeaders = [ "/usr/bin/setsid"; "/bin/setsid" ]

// How long a setsid start may take to fail: a setsid without `--wait` (busybox) refuses the
// option or forks and ends at once, keeping no handle on the host.
[<Literal>]
let private SessionStartMilliseconds = 100

// The exit code of a host whose pipe another host already serves (ClientRoute waits on).
[<Literal>]
let private PipeAlreadyServed = 2

let private launchUnix
    (file: string)
    (arguments: string list)
    (imageDirectory: string)
    (environment: IReadOnlyDictionary<string, string>)
    =
    let start = ProcessStartInfo(file)
    arguments |> List.iter start.ArgumentList.Add
    start.WorkingDirectory <- imageDirectory
    start.Environment.Clear()

    for entry in environment do
        start.Environment[entry.Key] <- entry.Value

    start.UseShellExecute <- false
    start.RedirectStandardInput <- true
    start.RedirectStandardOutput <- true
    start.RedirectStandardError <- true
    let child = Process.Start start
    child.StandardInput.Close()
    child.StandardOutput.Close()
    child.StandardError.Close()
    child

let private startUnix (hostPath: string) (imageDirectory: string) (environment: IReadOnlyDictionary<string, string>) =
    let direct () =
        launchUnix hostPath [ "host" ] imageDirectory environment

    let child =
        match List.tryFind IO.File.Exists sessionLeaders with
        | Some setsid ->
            let leader =
                launchUnix setsid [ "--wait"; hostPath; "host" ] imageDirectory environment

            // A setsid that ended at once for any reason but a served pipe kept no handle on
            // a host: start the host directly (in the caller's session) instead.
            if
                leader.WaitForExit SessionStartMilliseconds
                && leader.ExitCode <> PipeAlreadyServed
            then
                leader.Dispose()
                direct ()
            else
                leader
        | None -> direct ()

    Some(StartedHost((fun () -> if child.HasExited then Some child.ExitCode else None), (fun () -> child.Dispose())))

/// Starts `bukc-host host` detached with exactly `environment`; None when the process could not
/// be created.
let start (hostPath: string) (imageDirectory: string) (environment: IReadOnlyDictionary<string, string>) =
    try
        if OperatingSystem.IsWindows() then
            startWindows hostPath imageDirectory environment
        else
            startUnix hostPath imageDirectory environment
    with
    | :? ComponentModel.Win32Exception
    | :? InvalidOperationException
    | :? IO.IOException -> None
