// What this file is:
// LibraryArtifactStore, the persistent per-user store of tagged library and executable compilations
// and completed-link receipts.
// What it does:
// Keeps one file per complete key holding a library .bki, an executable physical-policy receipt or a
// completed-link receipt (decision XR1: the executable and payload hashes a link left), backend object
// bytes and request-work trace, authenticated as one unit by the per-user cache key.
// Looks entries up with one bounded read into a private image, publishes them by atomic rename,
// evicts whole entries least recently used first under a size cap, and cleans the store.
// Why and how:
// Decision OD4. The entry's HMAC covers its schema, the key identifier, the complete library key
// and every payload, so a flipped byte, a truncation, an interface or object taken from another
// entry, an entry renamed to another key or an entry signed by another (rotated or foreign) key
// is rejected with a reason and the library is rebuilt. Each entry is a single file, so eviction
// and clean never separate a receipt from its payloads. Writers build a private temporary file
// in the store directory and rename it into place; readers never see a partial entry, and two
// writers of one key both leave a complete entry. Orphaned temporary files of interrupted writers
// are removed by later publications once they are stale. A hit is only a trust source: the
// caller still admits library bundles through the ordinary route and checks current executable
// consumer inputs before physical reuse (LibraryCompilationMemo, PackageCompilation, NativeBuild).
// Store settings: BUK_CACHE_DIR (location), BUK_CACHE_MAX_BYTES (size cap;
// 0 or an invalid value disables the store).
namespace Buk.Compiler

open System
open System.Buffers.Binary
open System.IO
open System.Security.Cryptography
open System.Text
open Buk.Base
open Buk.Semantics

module internal LibraryArtifactStore =

    type Role =
        | Library
        | Executable
        | Link

    // Executable receipts certify physical compilation only. They carry no
    // imported semantic authority or snapshot-local HIR/MIR identities.
    type ExecutableReceipt = { CodegenIdentity: string }

    // A completed-link receipt (decision XR1) records what one successful link left in its
    // output directory: the executable's SHA-256 and each runtime payload's destination
    // (relative to the output directory) and SHA-256. It certifies outputs only; it never
    // makes a bundle or an object trusted.
    type LinkReceipt =
        { Executable: ContentHash
          Payloads: (string * ContentHash) list }

    type Receipt =
        | LibraryInterface of byte array
        | ExecutableCompilation of ExecutableReceipt
        | LinkCompletion of LinkReceipt

    let role =
        function
        | LibraryInterface _ -> Library
        | ExecutableCompilation _ -> Executable
        | LinkCompletion _ -> Link

    /// One stored compilation: exactly what the producer verified and emitted.
    type Entry =
        { Receipt: Receipt
          Object: byte array
          Work: WorkCharge list }

    /// An enabled store: its directory, key and size cap.
    type Store =
        private
            { Directory: string
              Key: LibraryCacheKey.CacheKey
              MaxBytes: int64 }

    /// Whether this process may use the store, and why not.
    type Configuration =
        | Enabled of Store
        | Disabled of LibraryCacheKey.Unavailable

    type Lookup =
        | Hit of Entry
        | Miss
        | Rejected of reason: string

    let private schema = "buk.package-cache-entry.v3"

    let private magic = Encoding.ASCII.GetBytes "BUKPCE03"

    let private entryExtension = ".entry"

    let private temporaryExtension = ".tmp"

    let private macLength = 32

    let private keyIdLength = 32

    let private libraryKeyLength = 64

    // magic, key id, library key (hex), then the bundle, object and trace lengths.
    let private headerLength = magic.Length + keyIdLength + libraryKeyLength + 3 * 4

    let maxBundleBytes = 16 * 1024 * 1024

    // Only the exact physical policy is stored; inspection text is never a cache input.
    let maxExecutableReceiptBytes = 1024

    // A link receipt holds hashes and payload destinations only.
    let maxLinkReceiptBytes = 64 * 1024

    let private maxReceiptBytes =
        max (maxBundleBytes + 1) (max maxExecutableReceiptBytes maxLinkReceiptBytes)

    let maxObjectBytes = 256 * 1024 * 1024

    let maxTraceBytes = 4 * 1024 * 1024

    let private maxEntryBytes =
        int64 headerLength
        + int64 maxReceiptBytes
        + int64 maxObjectBytes
        + int64 maxTraceBytes
        + int64 macLength

    let defaultMaxBytes = 2L * 1024L * 1024L * 1024L

    // An interrupted writer's temporary file is removed once it is older than this.
    let private staleTemporaryAge = TimeSpan.FromHours 1.0

    // ---- Work trace encoding ----------------------------------------------------------------

    let private encodeTrace (charges: WorkCharge list) =
        use stream = new MemoryStream()
        use writer = new BinaryWriter(stream, Encoding.UTF8)
        writer.Write(List.length charges)

        for charge in charges do
            writer.Write charge.Limit
            writer.Write charge.Maximum
            writer.Write charge.Amount
            writer.Write charge.Calls

            match charge.Distinct with
            | Some identity ->
                writer.Write true
                writer.Write identity
            | None -> writer.Write false

        writer.Flush()
        stream.ToArray()

    let private decodeTrace (bytes: byte array) =
        try
            use stream = new MemoryStream(bytes, false)
            use reader = new BinaryReader(stream, Encoding.UTF8)
            let count = reader.ReadInt32()

            if count < 0 || count > bytes.Length then
                None
            else
                let charges =
                    List.init count (fun _ ->
                        let limit = reader.ReadString()
                        let maximum = reader.ReadInt32()
                        let amount = reader.ReadInt64()
                        let calls = reader.ReadInt64()

                        let distinct =
                            if reader.ReadBoolean() then
                                Some(reader.ReadString())
                            else
                                None

                        { Limit = limit
                          Maximum = maximum
                          Amount = amount
                          Calls = calls
                          Distinct = distinct })

                if stream.Position <> int64 bytes.Length then
                    None
                else
                    Some charges
        with
        | :? EndOfStreamException
        | :? IOException
        | :? FormatException -> None

    // ---- Entry encoding ---------------------------------------------------------------------

    let private libraryKeyText (key: ContentHash) = ContentHash.value key

    let private authenticate store (bytes: byte array) count =
        LibraryCacheKey.authenticate store.Key schema bytes count

    // The writer's strict encoder: a string it cannot encode (a lone surrogate) counts
    // as exceeding every bound, so publication refuses it instead of throwing.
    let private strictUtf8 = UTF8Encoding(false, true)
    let private unencodableBytes = 1L <<< 40

    /// The complete entry file for key: header, payloads and the HMAC over all of them.
    let private encodedStringBytes (value: string) =
        let length =
            try
                int64 (strictUtf8.GetByteCount value)
            with :? ArgumentException ->
                unencodableBytes

        let mutable remaining = length
        let mutable prefix = 1L

        while remaining >= 128L do
            prefix <- prefix + 1L
            remaining <- remaining >>> 7

        length + prefix

    let receiptEncodedBytes =
        function
        | LibraryInterface bundle -> 1L + int64 bundle.Length
        | ExecutableCompilation receipt -> 1L + encodedStringBytes receipt.CodegenIdentity
        | LinkCompletion receipt ->
            1L
            + encodedStringBytes (ContentHash.value receipt.Executable)
            + 4L
            + (receipt.Payloads
               |> List.sumBy (fun (destination, hash) ->
                   encodedStringBytes destination + encodedStringBytes (ContentHash.value hash)))

    let private receiptWithinBound receipt =
        match receipt with
        | LibraryInterface bundle -> bundle.Length <= maxBundleBytes
        | ExecutableCompilation _ -> receiptEncodedBytes receipt <= int64 maxExecutableReceiptBytes
        | LinkCompletion _ -> receiptEncodedBytes receipt <= int64 maxLinkReceiptBytes

    let private traceEncodedBytes charges =
        4L
        + (charges
           |> List.sumBy (fun charge ->
               21L
               + encodedStringBytes charge.Limit
               + (charge.Distinct |> Option.map encodedStringBytes |> Option.defaultValue 0L)))

    let private encodeReceipt receipt =
        use stream = new MemoryStream()
        use writer = new BinaryWriter(stream, UTF8Encoding(false, true))

        match receipt with
        | LibraryInterface bundle ->
            writer.Write 0uy
            writer.Write bundle
        | ExecutableCompilation receipt ->
            writer.Write 1uy
            writer.Write receipt.CodegenIdentity
        | LinkCompletion receipt ->
            writer.Write 2uy
            writer.Write(ContentHash.value receipt.Executable)
            writer.Write(List.length receipt.Payloads)

            for destination, hash in receipt.Payloads do
                writer.Write destination
                writer.Write(ContentHash.value hash)

        writer.Flush()
        stream.ToArray()

    let private decodeReceipt (bytes: byte array) =
        try
            use stream = new MemoryStream(bytes, false)
            use reader = new BinaryReader(stream, UTF8Encoding(false, true))

            let receipt =
                match reader.ReadByte() with
                | 0uy -> Some(LibraryInterface(reader.ReadBytes(bytes.Length - 1)))
                | 1uy -> Some(ExecutableCompilation { CodegenIdentity = reader.ReadString() })
                | 2uy ->
                    let executable = ContentHash.tryParse (reader.ReadString())
                    let count = reader.ReadInt32()

                    if count < 0 || count > bytes.Length then
                        None
                    else
                        let payloads =
                            List.init count (fun _ ->
                                let destination = reader.ReadString()
                                destination, ContentHash.tryParse (reader.ReadString()))

                        match executable with
                        | Some executable when payloads |> List.forall (snd >> Option.isSome) ->
                            Some(
                                LinkCompletion
                                    { Executable = executable
                                      Payloads = payloads |> List.map (fun (path, hash) -> path, Option.get hash) }
                            )
                        | _ -> None
                | _ -> None

            if stream.Position = stream.Length then
                receipt |> Option.filter receiptWithinBound
            else
                None
        with
        | :? IOException
        | :? FormatException
        | :? ArgumentException -> None

    let encode store (key: ContentHash) (entry: Entry) =
        // Reject before serializing: an optional cache cannot allocate unbounded images.
        if
            not (receiptWithinBound entry.Receipt)
            || entry.Object.Length > maxObjectBytes
            || traceEncodedBytes entry.Work > int64 maxTraceBytes
        then
            None
        else
            let trace = encodeTrace entry.Work
            let receipt = encodeReceipt entry.Receipt
            let keyText = Encoding.ASCII.GetBytes(libraryKeyText key)

            if keyText.Length <> libraryKeyLength then
                invalidArg (nameof key) "library keys are SHA-256 content hashes"

            if
                receipt.Length > maxReceiptBytes
                || entry.Object.Length > maxObjectBytes
                || trace.Length > maxTraceBytes
            then
                None
            else
                let body = headerLength + receipt.Length + entry.Object.Length + trace.Length

                let bytes = Array.zeroCreate<byte> (body + macLength)
                let mutable offset = 0

                let put (source: byte array) =
                    Buffer.BlockCopy(source, 0, bytes, offset, source.Length)
                    offset <- offset + source.Length

                let putLength (value: int) =
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset, 4), value)
                    offset <- offset + 4

                put magic
                put (LibraryCacheKey.keyId store.Key)
                put keyText
                putLength receipt.Length
                putLength entry.Object.Length
                putLength trace.Length
                put receipt
                put entry.Object
                put trace
                put (authenticate store bytes body)
                Some bytes

    /// Decodes and authenticates one entry image for key, or names why it is rejected.
    let decode store (key: ContentHash) (bytes: byte array) =
        let length (offset: int) =
            BinaryPrimitives.ReadInt32LittleEndian(ReadOnlySpan<byte>(bytes, offset, 4))

        if bytes.Length < headerLength + macLength then
            Rejected "truncated"
        elif bytes[.. magic.Length - 1] <> magic then
            Rejected "malformed"
        elif
            bytes[magic.Length .. magic.Length + keyIdLength - 1]
            <> LibraryCacheKey.keyId store.Key
        then
            Rejected "foreign-key"
        else
            let lengths = magic.Length + keyIdLength + libraryKeyLength
            let bundleLength = length lengths
            let objectLength = length (lengths + 4)
            let traceLength = length (lengths + 8)

            if
                bundleLength < 0
                || bundleLength > maxReceiptBytes
                || objectLength < 0
                || objectLength > maxObjectBytes
                || traceLength < 0
                || traceLength > maxTraceBytes
            then
                Rejected "malformed"
            else
                let body = headerLength + bundleLength + objectLength + traceLength

                if bytes.Length < body + macLength then
                    Rejected "truncated"
                elif bytes.Length > body + macLength then
                    Rejected "malformed"
                elif
                    not (
                        CryptographicOperations.FixedTimeEquals(
                            ReadOnlySpan<byte>(authenticate store bytes body: byte array),
                            ReadOnlySpan<byte>(bytes, body, macLength)
                        )
                    )
                then
                    Rejected "authentication"
                elif
                    Encoding.ASCII.GetString(bytes, magic.Length + keyIdLength, libraryKeyLength)
                    <> libraryKeyText key
                then
                    Rejected "key-mismatch"
                else
                    let bundle = bytes[headerLength .. headerLength + bundleLength - 1]

                    let object =
                        bytes[headerLength + bundleLength .. headerLength + bundleLength + objectLength - 1]

                    let trace = bytes[headerLength + bundleLength + objectLength .. body - 1]

                    match decodeReceipt bundle, decodeTrace trace with
                    | Some receipt, Some work ->
                        Hit
                            { Receipt = receipt
                              Object = object
                              Work = work }
                    | _ -> Rejected "malformed"

    // ---- Locations and configuration --------------------------------------------------------

    let private storeDirectoryName = "package-v3"

    /// The store root: BUK_CACHE_DIR, else the platform's per-user cache directory.
    let root () =
        match Environment.GetEnvironmentVariable "BUK_CACHE_DIR" with
        | value when not (String.IsNullOrWhiteSpace value) -> Some(Path.GetFullPath value)
        | _ when OperatingSystem.IsWindows() ->
            let local =
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)

            if String.IsNullOrEmpty local then
                None
            else
                Some(Path.Combine(local, "Buk", "cache"))
        | _ ->
            let configured = Environment.GetEnvironmentVariable "XDG_CACHE_HOME"
            let home = Environment.GetEnvironmentVariable "HOME"

            if not (String.IsNullOrWhiteSpace configured) && Path.IsPathRooted configured then
                Some(Path.Combine(configured, "buk"))
            elif not (String.IsNullOrWhiteSpace home) then
                Some(Path.Combine(home, ".cache", "buk"))
            else
                None

    /// The directory holding entries under a store root.
    let entriesDirectory root = Path.Combine(root, storeDirectoryName)

    // Unset uses the default; a nonnegative integer sets the cap and 0 disables the store.
    // Any other value also disables it: a malformed setting must not silently enable it.
    let configuredMaxBytes (value: string) =
        if String.IsNullOrWhiteSpace value then
            defaultMaxBytes
        else
            match
                Int64.TryParse(
                    value.Trim(),
                    Globalization.NumberStyles.None,
                    Globalization.CultureInfo.InvariantCulture
                )
            with
            | true, bytes -> bytes
            | false, _ -> 0L

    /// A store over an explicit directory and key (tests and configure).
    let open' directory key maxBytes =
        { Directory = directory
          Key = key
          MaxBytes = maxBytes }

    /// The store this process may use, from BUK_CACHE_DIR, BUK_CACHE_MAX_BYTES and the key store.
    let configure () =
        let maxBytes =
            configuredMaxBytes (Environment.GetEnvironmentVariable "BUK_CACHE_MAX_BYTES")

        if maxBytes <= 0L then
            Disabled
                { Reason = "disabled-by-setting"
                  Message = "BUK_CACHE_MAX_BYTES disables the persistent compilation cache" }
        else
            match root () with
            | None ->
                Disabled
                    { Reason = "store-missing"
                      Message = "no per-user cache directory is available" }
            | Some root ->
                match LibraryCacheKey.obtain () with
                | Error problem -> Disabled problem
                | Ok key -> Enabled(open' (entriesDirectory root) key maxBytes)

    // ---- Reading ----------------------------------------------------------------------------

    let private entryPath store role (key: ContentHash) =
        let prefix =
            match role with
            | Library -> ""
            | Executable -> "executable-"
            | Link -> "link-"

        Path.Combine(store.Directory, prefix + libraryKeyText key + entryExtension)

    // Only a plain file is an entry. A directory, link, device or pipe under an entry name is
    // refused before it is opened (opening a pipe would block); Linux asks statx for the kind.
    let private plainFile (path: string) =
        if OperatingSystem.IsLinux() then
            try
                LibraryCacheKey.statxEntry path |> Option.exists _.IsRegularFile
            with
            | :? DllNotFoundException
            | :? EntryPointNotFoundException -> false
        else
            let attributes = File.GetAttributes path

            attributes
            &&& (FileAttributes.Directory
                 ||| FileAttributes.ReparsePoint
                 ||| FileAttributes.Device) = enum 0

    // One bounded read into a private array; a file that grows while it is read is rejected.
    let private readBounded (path: string) =
        if not (plainFile path) then
            // An entry retired since lookup checked it is a miss, not a malformed entry.
            if File.Exists path || Directory.Exists path then
                Error "malformed"
            else
                raise (FileNotFoundException path)
        else

            use stream =
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read ||| FileShare.Delete)

            if not stream.CanSeek then
                Error "malformed"
            elif stream.Length > maxEntryBytes then
                Error "oversized"
            else
                let bytes = Array.zeroCreate<byte> (int stream.Length)
                let mutable offset = 0
                let mutable ended = false

                while not ended && offset < bytes.Length do
                    let read = stream.Read(bytes, offset, bytes.Length - offset)

                    if read = 0 then ended <- true else offset <- offset + read

                if offset <> bytes.Length then Error "truncated"
                elif stream.ReadByte() <> -1 then Error "malformed"
                else Ok bytes

    /// Looks up key. A hit refreshes the entry's recency for eviction.
    let lookup store expectedRole (key: ContentHash) =
        let path = entryPath store expectedRole key

        try
            if not (File.Exists path) then
                Miss
            else
                match readBounded path with
                | Error reason -> Rejected reason
                | Ok bytes ->
                    match decode store key bytes with
                    | Hit entry when role entry.Receipt <> expectedRole -> Rejected "role"
                    | Hit _ as hit ->
                        try
                            File.SetLastAccessTimeUtc(path, DateTime.UtcNow)
                        with
                        | :? IOException
                        | :? UnauthorizedAccessException -> ()

                        hit
                    | other -> other
        with
        | :? FileNotFoundException
        | :? DirectoryNotFoundException -> Miss
        | :? IOException
        | :? UnauthorizedAccessException
        | :? NotSupportedException -> Rejected "unreadable"

    // ---- Eviction and clean -----------------------------------------------------------------

    let private files store pattern =
        try
            DirectoryInfo(store.Directory).GetFiles pattern
        with
        | :? DirectoryNotFoundException
        | :? IOException
        | :? UnauthorizedAccessException -> [||]

    let private tryDelete (file: FileInfo) =
        try
            file.Delete()
            true
        with
        | :? IOException
        | :? UnauthorizedAccessException -> false

    // Retires an entry by first renaming it to a private temporary name, so the entry is gone
    // at once even while another process (a reader, a virus scanner) holds the file open and
    // Windows defers the deletion; the temporary file is then deleted or left to stale cleanup.
    // When even the rename is refused, the entry is deleted in place (possibly deferred).
    let private tryRetire (file: FileInfo) =
        let retired =
            Path.Combine(file.DirectoryName, $"{file.Name}.{Guid.NewGuid():N}{temporaryExtension}")

        try
            file.MoveTo retired
            tryDelete (FileInfo retired) |> ignore
            true
        with
        | :? IOException
        | :? UnauthorizedAccessException -> tryDelete file

    // Removes whole entries, least recently used first, until the store fits its cap, keeping
    // the entry just published; then removes stale temporary files of interrupted writers.
    let private evict store (keep: string) =
        let entries = files store ("*" + entryExtension)
        let mutable total = entries |> Array.sumBy _.Length

        if total > store.MaxBytes then
            for file in entries |> Array.sortBy _.LastAccessTimeUtc do
                if
                    total > store.MaxBytes
                    && not (String.Equals(file.FullName, keep, StringComparison.OrdinalIgnoreCase))
                then
                    let length = file.Length

                    if tryRetire file then
                        total <- total - length

        let stale = DateTime.UtcNow - staleTemporaryAge

        for file in files store ("*" + temporaryExtension) do
            if file.LastWriteTimeUtc < stale then
                tryDelete file |> ignore

    /// Removes every entry and temporary file of the store rooted at root; returns the
    /// number of entries and bytes removed.
    let cleanRoot root =
        let directory = entriesDirectory root

        if not (Directory.Exists directory) then
            Ok(0, 0L, 0)
        else
            let info = DirectoryInfo directory
            let mutable count = 0
            let mutable bytes = 0L
            let mutable kept = 0

            try
                for file in info.GetFiles("*" + entryExtension) do
                    let length = file.Length

                    if tryRetire file then
                        count <- count + 1
                        bytes <- bytes + length
                    else
                        kept <- kept + 1

                for file in info.GetFiles("*" + temporaryExtension) do
                    tryDelete file |> ignore

                Ok(count, bytes, kept)
            with
            | :? IOException
            | :? UnauthorizedAccessException as problem ->
                Error
                    $"removed {count} compilation cache entries ({bytes} bytes) before the store could not be listed: {problem.Message}"

    /// `bukc cache clean [--rotate-key]`: removes every entry of the configured store and, with
    /// rotateKey, deletes the cache key so the next build generates a new one.
    // Deletes the key when asked, then reports what was removed; a key or entry that could not
    // be removed is an error that still says what was.
    let private cleanedSummary rotateKey root (count: int) (bytes: int64) (kept: int) =
        let removed =
            $"removed {count} compilation cache entries ({bytes} bytes) from {entriesDirectory root}"

        let rotation =
            if not rotateKey then
                Ok ""
            else
                LibraryCacheKey.directory ()
                |> Result.mapError _.Message
                |> Result.bind (fun directory ->
                    try
                        Ok(
                            if LibraryCacheKey.rotateIn directory then
                                "; deleted the cache key"
                            else
                                "; no cache key to delete"
                        )
                    with
                    | :? IOException
                    | :? UnauthorizedAccessException as problem -> Error problem.Message)
                |> Result.mapError (fun problem -> $"{removed}, but could not delete the cache key: {problem}")

        rotation
        |> Result.bind (fun rotation ->
            if kept > 0 then
                Error $"{removed}{rotation}, but {kept} entries could not be removed"
            else
                Ok(removed + rotation))

    let cleanConfigured rotateKey =
        match root () with
        | None -> Error "no per-user cache directory is available"
        | Some root ->
            cleanRoot root
            |> Result.bind (fun (count, bytes, kept) -> cleanedSummary rotateKey root count bytes kept)

    // ---- Publication ------------------------------------------------------------------------

    /// Publishes entry under key by atomic rename, then evicts to the cap. Failures are
    /// reported, never raised: the build that produced the entry has already succeeded.
    let publish store (key: ContentHash) (entry: Entry) =
        match encode store key entry with
        | None -> Error "oversized"
        | Some bytes when int64 bytes.Length > store.MaxBytes -> Error "oversized"
        | Some bytes ->
            let path = entryPath store (role entry.Receipt) key

            let temporary =
                Path.Combine(store.Directory, $"{libraryKeyText key}.{Guid.NewGuid():N}{temporaryExtension}")

            try
                try
                    // Entries are authenticated, not secret, but other users need not read them.
                    if OperatingSystem.IsWindows() then
                        Directory.CreateDirectory store.Directory |> ignore
                    else
                        Directory.CreateDirectory(
                            store.Directory,
                            UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
                        )
                        |> ignore

                    do
                        use stream =
                            new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)

                        stream.Write bytes
                        stream.Flush true

                    File.Move(temporary, path, true)
                    evict store path
                    Ok()
                with
                | :? IOException
                | :? UnauthorizedAccessException -> Error "publish-failed"
            finally
                try
                    if File.Exists temporary then
                        File.Delete temporary
                with
                | :? IOException
                | :? UnauthorizedAccessException -> ()
