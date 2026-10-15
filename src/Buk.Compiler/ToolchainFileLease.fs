// What this file is:
// ToolchainFileLease, the one owner of toolchain and native link file identities (decisions LK1,
// LK1a).
// What it does:
// Hashes a file (SHA-256) once and returns that recorded hash while the file's identity tuple is
// unchanged, read from the open handle. Windows: volume serial, 128-bit file ID, size, last-write
// and change time, and the file's update sequence number (USN). Linux: device, inode, size, mtime
// and ctime. Any difference rehashes. A link scope keeps a read-share handle on every file it
// observed until it is disposed; on Windows sharing rules then deny writing, renaming and deleting
// it while the linker runs (Linux locks are advisory, so there the tuple check before launch is the
// guard). No handle outlives its scope. Concurrent observations of one path are serialized, so
// concurrent first uses hash a file once.
// A loaded-image observation additionally compares the actual image mapping with a read-only
// view of that same held stream. A renamed/replaced path cannot reidentify old loaded code.
// Why and how:
// A native build hashed the 69 MB linker and the system import libraries twice per build. The
// tuple must change on any write an unprivileged writer can make: a replaced file shows a new file
// ID; an in-place write shows a new change time on Linux (ctime needs root to set) and a new USN on
// Windows, where user mode can restore every timestamp but not the USN. A Windows volume without an
// active change journal yields no USN, so its files have no tuple and are hashed on every use. A
// file whose timestamps fall within RacyWindow of its own hashing is hashed again on its next use,
// because a coarse file-system clock could hide a same-size write in the same tick. Alternate-stream
// paths, remote or unknown volumes and other hosts have no tuple either. Records of toolchain and
// SDK files live for the process (a few dozen paths per toolchain); a link scope drops the records
// of every other file it observed (objects, native inputs, payloads) when it ends, so a long-lived
// compile host keeps no entry per output directory it ever linked (ruling R46).
namespace Buk.Compiler

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.IO
open System.IO.MemoryMappedFiles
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
          Change: int64
          // Windows: the file's update sequence number, which only the file system advances (on
          // every journaled change, including a timestamp restore). Linux: 0; ctime needs root.
          Sequence: int64 }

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

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool private DeviceIoControl(
        SafeFileHandle handle,
        uint32 controlCode,
        byte[] input,
        int inputSize,
        byte[] output,
        int outputSize,
        int& returned,
        nativeint overlapped
    )

    [<DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)>]
    extern uint32 private GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint32 size, uint32 flags)

    // glibc x86-64 `struct stat` is 144 bytes; the offsets below are that ABI's (glibc 2.33+
    // exports `fstat`). A host without it has no tuple and always rehashes.
    [<DllImport("libc.so.6", EntryPoint = "fstat", SetLastError = true)>]
    extern int private fstat(int descriptor, byte[] buffer)

    [<DllImport("ntdll.dll")>]
    extern int private NtAreMappedFilesTheSame(nativeint image, nativeint file)

    let private fileIdInfoClass = 18
    let private fileBasicInfoClass = 0
    let private statSize = 144
    let private readFileUsnData = 0x000900ebu
    // READ_FILE_USN_DATA: accept USN_RECORD_V2 (64-bit file references) and V3 (128-bit, ReFS).
    let private usnVersions = [| 2uy; 0uy; 3uy; 0uy |]
    let private usnRecordBytes = 1024
    let private usnV2Offset = 24
    let private usnV3Offset = 40

    // The update sequence number of the file behind `stream`, read with FSCTL_READ_FILE_USN_DATA.
    // None when the volume cannot answer (no NTFS/ReFS, or the record does not fit).
    let private readSequence (stream: FileStream) =
        let output = Array.zeroCreate<byte> usnRecordBytes
        let mutable returned = 0

        if
            DeviceIoControl(
                stream.SafeFileHandle,
                readFileUsnData,
                usnVersions,
                usnVersions.Length,
                output,
                output.Length,
                &returned,
                0n
            )
        then
            let offset =
                match BitConverter.ToUInt16(output, 4) with
                | 2us -> Some usnV2Offset
                | 3us -> Some usnV3Offset
                | _ -> None

            offset
            |> Option.filter (fun offset -> returned >= offset + 8)
            |> Option.map (fun offset -> BitConverter.ToInt64(output, offset))
        else
            None

    /// The Windows tuple of one file's facts (decision LK1a). A file without a file ID, or whose
    /// volume keeps no change journal (no sequence number, or 0), has no tuple and is hashed on
    /// every use: timestamps alone never revalidate a file an unprivileged writer could restore.
    let windowsTupleOf volume low high size lastWrite change (sequence: int64 option) =
        match sequence with
        | Some sequence when sequence <> 0L && (low <> 0UL || high <> 0UL) ->
            Some
                { Volume = volume
                  FileLow = low
                  FileHigh = high
                  Size = size
                  LastWrite = lastWrite
                  Change = change
                  Sequence = sequence }
        | _ -> None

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
                && fileBasicInfo (
                    stream.SafeFileHandle,
                    fileBasicInfoClass,
                    &basic,
                    uint32 (Marshal.SizeOf<FileBasicInfo>())
                )
            then
                windowsTupleOf
                    identity.Volume
                    identity.Low
                    identity.High
                    stream.Length
                    (DateTime.FromFileTimeUtc(basic.LastWrite).Ticks)
                    (DateTime.FromFileTimeUtc(basic.Change).Ticks)
                    (readSequence stream)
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
                      Change = time 104 112
                      Sequence = 0L }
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
    // How many file observations (tuple reads, with a hash when the record is stale) ran on
    // this thread: the per-check cost a held scope avoids (INT-5), read by tests.
    let private threadObservations = new Threading.ThreadLocal<int64>()

    let observationsOnThread () = threadObservations.Value

    // Returns the hash with the tuple it is valid for: the tuple a trusted record matched, or
    // the tuple that held across this hashing; None when the tuple was unavailable or moved.
    let private observeValidated (path: string) (stream: FileStream) =
        let canonical = AbsolutePath.normalize path
        threadObservations.Value <- threadObservations.Value + 1L

        lock (gates.GetOrAdd(canonical, (fun _ -> obj ()))) (fun () ->
            let before = tuple canonical stream

            match before, records.TryGetValue canonical with
            | Some current, (true, record) when record.Trusted && record.Tuple = current -> record.Hash, before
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

                    hash, before
                | _ ->
                    records.TryRemove canonical |> ignore
                    hash, None)

    let private observe (path: string) (stream: FileStream) = observeValidated path stream |> fst

    /// The SHA-256 of `path` with the identity tuple it was validated under (None when the
    /// tuple was unavailable or changed while hashing), through a transient read-share handle.
    let internal validatedIdentity (path: string) =
        use stream = openShared path
        observeValidated path stream

    /// The current identity tuple of `path` (None when the file or volume has none).
    let internal currentTuple (path: string) =
        use stream = openShared path
        tuple (AbsolutePath.normalize path) stream

    /// The SHA-256 of `path`, observed through a transient read-share handle.
    let identity (path: string) =
        use stream = openShared path
        observe path stream

    /// How many times this process hashed `path`: the observable cost of the lease.
    let hashCount (path: string) =
        match hashes.TryGetValue(AbsolutePath.normalize path) with
        | true, count -> count
        | false, _ -> 0

    // Forgets everything recorded about `canonical`.
    let private forget (canonical: string) =
        records.TryRemove canonical |> ignore
        hashes.TryRemove canonical |> ignore
        gates.TryRemove canonical |> ignore

    /// A link-duration lease. Every file it observes stays open with FileShare.Read, so it cannot
    /// be written, renamed or deleted, until Dispose; observing a file twice reuses its handle.
    /// Dispose keeps the records of the files named by Retain (toolchain and SDK files) and drops
    /// the others'.
    type Scope() =
        let gate = obj ()
        let held = Dictionary<string, FileStream>(comparer)
        // One read-only view per held stream: every LoadedIdentity of a path compares the
        // loaded base with the same mapping of the same held stream (INT-5).
        let views =
            Dictionary<string, MemoryMappedFile * MemoryMappedViewAccessor>(comparer)

        // The file tuple and content identity each held stream had when this scope first
        // observed it. A held stream cannot be opened for writing, renamed or deleted until
        // Dispose, but a writable mapping created before the scope could still change its
        // bytes; so a later LoadedIdentity re-reads the tuple (the file system advances its
        // update sequence on such a write) and refuses a differing one, and reuses the
        // identity without rehashing only for an identical tuple (INT-5, REV-LLVM F1).
        let observedIdentities = Dictionary<string, FileTuple * ContentHash>(comparer)

        let retained = HashSet<string>(comparer)
        let mutable disposed = false

        let streamFor path =
            if disposed then
                raise (ObjectDisposedException "ToolchainFileLease.Scope")

            let canonical = AbsolutePath.normalize path

            let stream =
                match held.TryGetValue canonical with
                | true, stream -> stream
                | false, _ ->
                    let stream = openShared canonical
                    held[canonical] <- stream
                    stream

            canonical, stream

        /// Keeps the records of `paths` (toolchain and SDK files) after this scope ends.
        member _.Retain(paths: string seq) =
            lock gate (fun () ->
                for path in paths do
                    retained.Add(AbsolutePath.normalize path) |> ignore)

        member _.Identity(path: string) =
            lock gate (fun () ->
                let canonical, stream = streamFor path
                observe canonical stream)

        /// Binds bytes to the actual loaded image's backing, rather than its possibly stale
        /// filename. Only Windows' exact success status admits that relation; other platforms
        /// and mappings remain ordinary fresh inputs without physical native cache authority.
        member _.LoadedIdentity(path: string, loadedAddress: nativeint) =
            lock gate (fun () ->
                if disposed then
                    raise (ObjectDisposedException "ToolchainFileLease.Scope")

                if not (OperatingSystem.IsWindows()) then
                    Error "loaded image backing is not qualified on this platform"
                elif loadedAddress = 0n || loadedAddress = -1n then
                    Error "loaded image has no verifiable base address"
                else
                    try
                        let canonical, stream = streamFor path

                        if stream.Length = 0L then
                            Error "loaded image file is empty"
                        else
                            let view =
                                match views.TryGetValue canonical with
                                | true, (_, view) -> view
                                | false, _ ->
                                    let mapping =
                                        MemoryMappedFile.CreateFromFile(
                                            stream,
                                            null,
                                            0L,
                                            MemoryMappedFileAccess.Read,
                                            HandleInheritability.None,
                                            true
                                        )

                                    try
                                        let view = mapping.CreateViewAccessor(0L, 0L, MemoryMappedFileAccess.Read)
                                        views[canonical] <- (mapping, view)
                                        view
                                    with _ ->
                                        mapping.Dispose()
                                        reraise ()

                            let status =
                                NtAreMappedFilesTheSame(
                                    loadedAddress,
                                    view.SafeMemoryMappedViewHandle.DangerousGetHandle()
                                )

                            if status = 0 then
                                match observedIdentities.TryGetValue canonical with
                                | true, (recorded, identity) ->
                                    if tuple canonical stream = Some recorded then
                                        Ok identity
                                    else
                                        Error "held loaded image file changed since this scope observed it"
                                | false, _ ->
                                    // Exactly the tuple the hash was validated under (S5-R132): a
                                    // later re-read could pair a newer tuple with an older hash.
                                    let identity, validated = observeValidated canonical stream

                                    match validated with
                                    | Some observed -> observedIdentities[canonical] <- (observed, identity)
                                    | None -> ()

                                    Ok identity
                            else
                                Error $"loaded image backing refused with status {status}"
                    with
                    | :? EntryPointNotFoundException -> Error "loaded image backing comparison is unavailable"
                    | :? DllNotFoundException -> Error "loaded image backing comparison is unavailable"
                    | :? IOException as problem -> Error $"loaded image file: {problem.Message}"
                    | :? UnauthorizedAccessException as problem -> Error $"loaded image file: {problem.Message}")

        /// Test seam: perturbs the tuple recorded for `path`, as a write through a mapping
        /// created before this scope would, so the next LoadedIdentity must refuse it.
        member internal _.PerturbRecordedTuple(path: string) =
            lock gate (fun () ->
                let canonical = AbsolutePath.normalize path

                match observedIdentities.TryGetValue canonical with
                | true, (recorded, identity) ->
                    observedIdentities[canonical] <-
                        ({ recorded with
                            Sequence = recorded.Sequence + 1L },
                         identity)

                    true
                | false, _ -> false)

        interface IDisposable with
            member _.Dispose() =
                lock gate (fun () ->
                    disposed <- true

                    for KeyValue(_, (mapping, view)) in views do
                        view.Dispose()
                        mapping.Dispose()

                    views.Clear()
                    observedIdentities.Clear()

                    for KeyValue(canonical, stream) in held do
                        stream.Dispose()

                        if not (retained.Contains canonical) then
                            forget canonical

                    held.Clear())

    /// Opens a link-duration scope.
    let hold () = new Scope()
