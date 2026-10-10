// What this file is:
// ToolchainFileLease, the one owner of toolchain and native link file identities (decision LK1).
// What it does:
// Hashes a file (SHA-256) once and returns that recorded hash while the file's identity tuple is
// unchanged: volume serial, 128-bit file ID (Linux: device and inode), size, last-write and change
// time, read from the open handle. Any difference rehashes. A link scope keeps a read-share handle
// on every file it observed until it is disposed, so none of them can be written, renamed or
// deleted while the linker runs; no handle outlives its scope. Concurrent observations of one
// path are serialized, so concurrent first uses hash a file once.
// Why and how:
// A native build hashed the 69 MB linker and the system import libraries twice per build. LK1
// trusts timestamps only to revalidate an already hashed file: the tuple comes from the same open
// handle that is hashed or held, so a replaced file shows a new file ID and an in-place write a new
// change time. A file whose timestamps fall within RacyWindow of its own hashing is hashed again on
// its next use, because a coarse file-system clock could hide a same-size write in the same tick.
// Alternate-stream paths, remote or unknown volumes and other hosts have no tuple and are hashed on
// every use. Records live for the process; the table holds one small entry per observed path.
namespace Buk.Compiler

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.IO
open System.Runtime.InteropServices
open System.Text
open Microsoft.Win32.SafeHandles
open Buk.Base

[<RequireQualifiedAccess>]
module internal ToolchainFileLease =
    [<Struct>]
    type FileTuple =
        { Volume: uint64
          FileLow: uint64
          FileHigh: uint64
          Size: int64
          // UTC DateTime ticks on every host.
          LastWrite: int64
          Change: int64 }

    // FILE_ID_INFO: the volume serial followed by a 128-bit file ID.
    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type private FileIdInfo =
        { Volume: uint64
          Low: uint64
          High: uint64 }

    // FILE_BASIC_INFO: four FILETIME values and the attributes, padded to 40 bytes.
    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type private FileBasicInfo =
        { Creation: int64
          LastAccess: int64
          LastWrite: int64
          Change: int64
          Attributes: uint32
          Padding: uint32 }

    [<DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)>]
    extern bool private fileIdInfo(SafeFileHandle handle, int informationClass, FileIdInfo& information, uint32 size)

    [<DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)>]
    extern bool private fileBasicInfo(
        SafeFileHandle handle,
        int informationClass,
        FileBasicInfo& information,
        uint32 size
    )

    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)>]
    extern uint32 private GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint32 size, uint32 flags)

    // glibc x86-64 `struct stat` is 144 bytes; the offsets below are that ABI's (glibc 2.33+
    // exports `fstat`). A host without it has no tuple and always rehashes.
    [<DllImport("libc.so.6", EntryPoint = "fstat", SetLastError = true)>]
    extern int private fstat(int descriptor, byte[] buffer)

    let private fileIdInfoClass = 18
    let private fileBasicInfoClass = 0
    let private statSize = 144

    /// A tuple whose newer timestamp is this close to the start of its own hashing is not trusted.
    let RacyWindow = TimeSpan.FromSeconds 2.0

    let private comparer =
        if OperatingSystem.IsWindows() then
            StringComparer.OrdinalIgnoreCase
        else
            StringComparer.Ordinal

    // Qualify local fixed drives only; a path naming an alternate data stream never borrows
    // its file's identity, because file IDs identify the file, not its streams.
    let private windowsTuple (supplied: string) (stream: FileStream) =
        let supplied =
            if supplied.StartsWith("\\\\?\\", StringComparison.Ordinal) then
                supplied.Substring 4
            else
                supplied

        let path = StringBuilder(512)

        let length =
            GetFinalPathNameByHandleW(stream.SafeFileHandle, path, uint32 path.Capacity, 0u)

        let name = path.ToString()

        if
            supplied.IndexOf(':', 2) >= 0
            || length = 0u
            || length >= uint32 path.Capacity
            || not (name.StartsWith("\\\\?\\", StringComparison.Ordinal))
            || name.Length < 7
            || name[5] <> ':'
            || name.IndexOf(':', 6) >= 0
        then
            None
        elif DriveInfo(Path.GetPathRoot(name.Substring 4)).DriveType <> DriveType.Fixed then
            None
        else
            let mutable identity = Unchecked.defaultof<FileIdInfo>
            let mutable basic = Unchecked.defaultof<FileBasicInfo>

            if
                fileIdInfo (stream.SafeFileHandle, fileIdInfoClass, &identity, uint32 (Marshal.SizeOf<FileIdInfo>()))
                && (identity.Low <> 0UL || identity.High <> 0UL)
                && fileBasicInfo (
                    stream.SafeFileHandle,
                    fileBasicInfoClass,
                    &basic,
                    uint32 (Marshal.SizeOf<FileBasicInfo>())
                )
            then
                Some
                    { Volume = identity.Volume
                      FileLow = identity.Low
                      FileHigh = identity.High
                      Size = stream.Length
                      LastWrite = DateTime.FromFileTimeUtc(basic.LastWrite).Ticks
                      Change = DateTime.FromFileTimeUtc(basic.Change).Ticks }
            else
                None

    let private linuxTuple (stream: FileStream) =
        let buffer = Array.zeroCreate<byte> statSize
        let handle = stream.SafeFileHandle
        let mutable added = false

        try
            handle.DangerousAddRef(&added)

            if fstat (int (handle.DangerousGetHandle()), buffer) <> 0 then
                None
            else
                let word (offset: int) = BitConverter.ToInt64(buffer, offset)

                let time seconds nanoseconds =
                    DateTime.UnixEpoch.Ticks
                    + word seconds * TimeSpan.TicksPerSecond
                    + word nanoseconds / 100L

                Some
                    { Volume = uint64 (word 0)
                      FileLow = uint64 (word 8)
                      FileHigh = 0UL
                      Size = word 48
                      LastWrite = time 88 96
                      Change = time 104 112 }
        finally
            if added then
                handle.DangerousRelease()

    let private tuple (path: string) (stream: FileStream) =
        if OperatingSystem.IsWindows() then
            windowsTuple path stream
        elif
            OperatingSystem.IsLinux()
            && RuntimeInformation.OSArchitecture = Architecture.X64
        then
            try
                linuxTuple stream
            with
            | :? DllNotFoundException
            | :? EntryPointNotFoundException -> None
        else
            None

    type private Record =
        { Tuple: FileTuple
          Hash: ContentHash
          Trusted: bool }

    let private records = ConcurrentDictionary<string, Record>(comparer)
    let private hashes = ConcurrentDictionary<string, int>(comparer)
    // One gate per observed path: concurrent first observations of one file hash it once.
    let private gates = ConcurrentDictionary<string, obj>(comparer)

    let private openShared (path: string) =
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan)

    // Revalidates `path` through `stream`, an open read-share handle of it. The tuple is read
    // before and after hashing; a hash is recorded only for a tuple that held across it.
    // Observations of one path are serialized, so a concurrent one reuses the recorded hash.
    let private observe (path: string) (stream: FileStream) =
        let canonical = Path.GetFullPath path

        lock (gates.GetOrAdd(canonical, (fun _ -> obj ()))) (fun () ->
            let before = tuple canonical stream

            match before, records.TryGetValue canonical with
            | Some current, (true, record) when record.Trusted && record.Tuple = current -> record.Hash
            | _ ->
                let started = DateTime.UtcNow.Ticks
                stream.Position <- 0L
                let hash = ContentHash.ofStream stream
                hashes.AddOrUpdate(canonical, 1, (fun _ count -> count + 1)) |> ignore

                match before with
                | Some current when tuple canonical stream = before ->
                    records[canonical] <-
                        { Tuple = current
                          Hash = hash
                          Trusted = max current.LastWrite current.Change < started - RacyWindow.Ticks }
                | _ -> records.TryRemove canonical |> ignore

                hash)

    /// The SHA-256 of `path`, observed through a transient read-share handle.
    let identity (path: string) =
        use stream = openShared path
        observe path stream

    /// How many times this process hashed `path`: the observable cost of the lease.
    let hashCount (path: string) =
        match hashes.TryGetValue(Path.GetFullPath path) with
        | true, count -> count
        | false, _ -> 0

    /// A link-duration lease. Every file it observes stays open with FileShare.Read, so it cannot
    /// be written, renamed or deleted, until Dispose; observing a file twice reuses its handle.
    type Scope() =
        let gate = obj ()
        let held = Dictionary<string, FileStream>(comparer)
        let mutable disposed = false

        member _.Identity(path: string) =
            lock gate (fun () ->
                if disposed then
                    raise (ObjectDisposedException "ToolchainFileLease.Scope")

                let canonical = Path.GetFullPath path

                let stream =
                    match held.TryGetValue canonical with
                    | true, stream -> stream
                    | false, _ ->
                        let stream = openShared canonical
                        held[canonical] <- stream
                        stream

                observe canonical stream)

        interface IDisposable with
            member _.Dispose() =
                lock gate (fun () ->
                    disposed <- true

                    for stream in held.Values do
                        stream.Dispose()

                    held.Clear())

    /// Opens a link-duration scope.
    let hold () = new Scope()
