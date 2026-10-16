// What this file is:
// PipeIdentity, the client's copy of the compile host's pipe name formula (decision HOST1, PERF-PRODUCTS-001 R5).
// What it does:
// Names the pipe `buk-<user>-<image identity>` for the compiler image directory that holds
// bukc-host: the user is the Windows SID (the numeric uid on Linux); the image identity is the
// first 16 lowercase hex digits of SHA-256 over the image's ready-to-run.json, or, for an IL
// development build without that file, over the sorted `<name>:<sha256>` list of its files.
// Why and how:
// One image, one host: a host can only serve the exact image the client belongs to, so a stale
// host never serves a changed compiler. The client references no Buk assembly, so the server
// (Buk.Compiler) implements the same formula; an integration test pins that both agree.
module Buk.Client.PipeIdentity

open System
open System.IO
open System.Runtime.InteropServices
open System.Security.Cryptography
open System.Text

/// The manifest the harness publishes into every ReadyToRun compiler image.
[<Literal>]
let ReadyToRunManifest = "ready-to-run.json"

let private hostNames = [| "bukc-host"; "bukc-host.exe" |]

/// The compiler executable beside the client in the image directory.
let hostExecutable (imageDirectory: string) =
    Path.Combine(
        imageDirectory,
        (if OperatingSystem.IsWindows() then
             "bukc-host.exe"
         else
             "bukc-host")
    )

let private lowerHex (bytes: byte[]) =
    Convert.ToHexString(bytes).ToLowerInvariant()

let private identityOf (bytes: byte[]) =
    (lowerHex (SHA256.HashData bytes)).Substring(0, 16)

/// True when the directory is a published ReadyToRun image (it holds ready-to-run.json).
let isReadyToRunImage (imageDirectory: string) =
    File.Exists(Path.Combine(imageDirectory, ReadyToRunManifest))

/// The `<name>:<lowercase hex sha256>\n` lines of an IL image, ordinal-sorted by name: every
/// top-level `*.dll` and `*.json` file and the host executable. Never one assembly alone, so a
/// changed dependency changes the pipe.
let ilIdentityText (imageDirectory: string) =
    let included (name: string) =
        name.EndsWith(".dll", StringComparison.Ordinal)
        || name.EndsWith(".json", StringComparison.Ordinal)
        || Array.contains name hostNames

    Directory.GetFiles imageDirectory
    |> Array.map Path.GetFileName
    |> Array.filter included
    |> Array.sortWith (fun left right -> String.CompareOrdinal(left, right))
    |> Array.map (fun name ->
        name
        + ":"
        + lowerHex (SHA256.HashData(File.ReadAllBytes(Path.Combine(imageDirectory, name))))
        + "\n")
    |> String.concat ""

/// The 16-hex image identity: ready-to-run.json bytes for an R2R image, the IL list otherwise.
let imageIdentity (imageDirectory: string) =
    let manifest = Path.Combine(imageDirectory, ReadyToRunManifest)

    if File.Exists manifest then
        identityOf (File.ReadAllBytes manifest)
    else
        identityOf (Encoding.UTF8.GetBytes(ilIdentityText imageDirectory))

[<DllImport("libc", EntryPoint = "getuid")>]
extern uint32 private getuid()

/// The current user: the Windows account SID, the numeric uid elsewhere.
let currentUser () =
    if OperatingSystem.IsWindows() then
        match Security.Principal.WindowsIdentity.GetCurrent().User with
        | null -> invalidOp "the current Windows user has no SID"
        | sid -> sid.Value
    else
        (getuid ()).ToString(Globalization.CultureInfo.InvariantCulture)

/// The pipe name of the host that serves this image for the current user.
let pipeName (imageDirectory: string) =
    "buk-" + currentUser () + "-" + imageIdentity imageDirectory
