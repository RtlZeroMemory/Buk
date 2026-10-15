// What this file is:
// LibraryArtifactStore, the authenticated store of compilation, partition and link receipts.
// What it does:
// Keeps one file per complete key holding a library .bki, an executable physical-policy receipt or a
// completed-link receipt (decision XR1). Compilation receipts reference an ordered object
// set; partition receipts bind one image and its actual cleanup work. All fields and the
// request-work trace are authenticated as one unit by the per-user cache key.
// Looks entries up with one bounded read into a private image, publishes them by atomic rename,
// evicts whole entries least recently used first under a size cap, and cleans the store. An
// authenticated append-only index (sizes, running total, recency) replaces directory enumeration:
// a publish or hit appends one record under the store's lock file; eviction reads the index. An
// hourly (or journal-growth) sweep reconciles the index with the directory. Holds the per-output
// locks under which NativeBuild checks, links and publishes a completed-link receipt.
// Why and how:
// Decision OD4. The entry's HMAC covers its schema, the key identifier, the complete library key
// and every payload, so a flipped byte, a truncation, an interface or object taken from another
// entry, an entry renamed to another key or an entry signed by another (rotated or foreign) key
// is rejected with a reason and the library is rebuilt. Each entry is a single file, so eviction
// and clean never separate a receipt from its payloads. Writers build a private temporary file
// in the store directory and rename it into place; readers never see a partial entry, and two
// writers of one key both leave a complete entry. Orphaned temporary files of interrupted writers
// are removed by the next sweep once they are stale. The index is only accounting: it never makes
// an entry valid, a damaged index is rebuilt from one enumeration and every sweep accounts entry
// files the journal does not know, so no index state can serve or retain a wrong entry or escape
// the size cap. The directory is versioned (package-v5) whenever this protocol changes, so a
// compiler of another protocol never shares it (PERF-PRODUCTS-001 R39). A hit is only a trust source: the
// caller still admits library bundles through the ordinary route and checks current executable
// consumer inputs before physical reuse (LibraryCompilationMemo, PackageCompilation, NativeBuild).
// Store settings come from the request's environment: BUK_CACHE_DIR (location), BUK_CACHE_MAX_BYTES
// (size cap; 0 or an invalid value disables the store).
// The process remembers entry files it authenticated or wrote (length and last write time) only
// so that an unchanged content-addressed partition leaf is not rewritten (INT-4).
namespace Buk.Compiler

open System
open System.Buffers.Binary
open System.IO
open System.Security.Cryptography
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Semantics

module internal LibraryArtifactStore =

    type Role =
        | Library
        | Executable
        | Link
        | Partition

    type PartitionReceipt =
        { PartitionKey: string
          CodegenIdentity: ContentHash
          ImageIdentity: ContentHash
          CleanupWork: CleanupWorkReceipt }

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
        | NativePartition of PartitionReceipt

    let role =
        function
        | LibraryInterface _ -> Library
        | ExecutableCompilation _ -> Executable
        | LinkCompletion _ -> Link
        | NativePartition _ -> Partition

    /// One stored compilation: exactly what the producer verified and emitted.
    type Entry =
        { Receipt: Receipt
          Objects: NativeObjectReference list
          Object: byte array
          Work: WorkCharge list }

    /// An enabled store: its directory, key, size cap and the clock its index sweeps read.
    type Store =
        private
            { Directory: string
              Key: LibraryCacheKey.CacheKey
              MaxBytes: int64
              Clock: unit -> DateTime }

    /// Whether this process may use the store, and why not.
    type Configuration =
        | Enabled of Store
        | Disabled of LibraryCacheKey.Unavailable

    type Lookup =
        | Hit of Entry
        | Miss
        | Rejected of reason: string

    let private schema = "buk.package-cache-entry.v4"

    let private magic = Encoding.ASCII.GetBytes "BUKPCE04"

    let private entryExtension = ".entry"

    let private temporaryExtension = ".tmp"

    let private macLength = 32

    let private keyIdLength = 32

    let private libraryKeyLength = 64

    // magic, key id, library key (hex), then the bundle, object and trace lengths.
    let private headerLength = magic.Length + keyIdLength + libraryKeyLength + 3 * 4

    let maxBundleBytes = 16 * 1024 * 1024

    // Only the exact physical policy is stored; inspection text is never a cache input.
    let maxExecutableReceiptBytes = 64 * 1024

    // A link receipt holds hashes and payload destinations only.
    let maxLinkReceiptBytes = 64 * 1024

    let maxPartitionReceiptBytes = 4 * 1024 * 1024

    let private maxReceiptBytes = maxBundleBytes + 64 * 1024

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
        | LibraryInterface bundle -> 5L + int64 bundle.Length
        | ExecutableCompilation receipt -> 1L + encodedStringBytes receipt.CodegenIdentity
        | LinkCompletion receipt ->
            1L
            + encodedStringBytes (ContentHash.value receipt.Executable)
            + 4L
            + (receipt.Payloads
               |> List.sumBy (fun (destination, hash) ->
                   encodedStringBytes destination + encodedStringBytes (ContentHash.value hash)))
        | NativePartition receipt ->
            5L
            + encodedStringBytes receipt.PartitionKey
            + encodedStringBytes (ContentHash.value receipt.CodegenIdentity)
            + encodedStringBytes (ContentHash.value receipt.ImageIdentity)
            + (receipt.CleanupWork
               |> List.sumBy (fun owner ->
                   4L
                   + encodedStringBytes owner.Owner
                   + (owner.Operations
                      |> List.sumBy (fun operation -> encodedStringBytes operation.TypeKey))))

    let private receiptWithinBound receipt =
        match receipt with
        | LibraryInterface bundle -> bundle.Length <= maxBundleBytes
        | ExecutableCompilation _ -> receiptEncodedBytes receipt <= int64 maxExecutableReceiptBytes
        | LinkCompletion _ -> receiptEncodedBytes receipt <= int64 maxLinkReceiptBytes
        | NativePartition partition ->
            (NativeObjects.partitionIndex partition.PartitionKey |> Option.isSome)
            && NativeObjects.validCleanupReceipt partition.CleanupWork
            && (partition.CleanupWork |> List.sumBy (fun owner -> int64 owner.Operations.Length))
               <= int64 EmissionPlan.CleanupWorkLimit
            && receiptEncodedBytes receipt <= int64 maxPartitionReceiptBytes

    let private referencesEncodedBytes (objects: NativeObjectReference list) =
        4L
        + (objects
           |> List.sumBy (fun object ->
               encodedStringBytes object.PartitionKey
               + encodedStringBytes (ContentHash.value object.CodegenIdentity)
               + encodedStringBytes (ContentHash.value object.ImageIdentity)))

    let private validReferences (objects: NativeObjectReference list) =
        let mutable previous = -2

        not (obj.ReferenceEquals(objects, null))
        && objects.Length <= 257
        && (objects
            |> List.forall (fun object ->
                match NativeObjects.partitionIndex object.PartitionKey with
                | Some index when index > previous ->
                    previous <- index
                    true
                | _ -> false))

    let private validPayload (entry: Entry) =
        validReferences entry.Objects
        && (match entry.Receipt with
            | NativePartition receipt ->
                entry.Objects.IsEmpty
                && entry.Work.IsEmpty
                && receipt.ImageIdentity = ContentHash.ofBytes entry.Object
            | LibraryInterface _
            | ExecutableCompilation _
            | LinkCompletion _ -> entry.Object.Length = 0)

    let private traceEncodedBytes charges =
        4L
        + (charges
           |> List.sumBy (fun charge ->
               21L
               + encodedStringBytes charge.Limit
               + (charge.Distinct |> Option.map encodedStringBytes |> Option.defaultValue 0L)))

    let private encodeReceipt receipt (objects: NativeObjectReference list) =
        use stream = new MemoryStream()
        use writer = new BinaryWriter(stream, UTF8Encoding(false, true))

        match receipt with
        | LibraryInterface bundle ->
            writer.Write 0uy
            writer.Write bundle.Length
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

        | NativePartition receipt ->
            writer.Write 3uy
            writer.Write receipt.PartitionKey
            writer.Write(ContentHash.value receipt.CodegenIdentity)
            writer.Write(ContentHash.value receipt.ImageIdentity)
            writer.Write receipt.CleanupWork.Length

            for owner in receipt.CleanupWork do
                writer.Write owner.Owner
                writer.Write owner.Operations.Length

                for operation in owner.Operations do
                    writer.Write operation.TypeKey

        writer.Write(List.length objects)

        for object in objects do
            writer.Write object.PartitionKey
            writer.Write(ContentHash.value object.CodegenIdentity)
            writer.Write(ContentHash.value object.ImageIdentity)

        writer.Flush()
        stream.ToArray()

    let private decodeReceipt (bytes: byte array) =
        try
            use stream = new MemoryStream(bytes, false)
            use reader = new BinaryReader(stream, UTF8Encoding(false, true))

            let count maximum =
                let count = reader.ReadInt32()

                if count < 0 || count > maximum || count > bytes.Length then
                    raise (FormatException "invalid native receipt count")

                count

            let hash () =
                match ContentHash.tryParse (reader.ReadString()) with
                | Some hash -> hash
                | None -> raise (FormatException "invalid native receipt identity")

            let receipt =
                match reader.ReadByte() with
                | 0uy -> LibraryInterface(reader.ReadBytes(count maxBundleBytes))
                | 1uy -> ExecutableCompilation { CodegenIdentity = reader.ReadString() }
                | 2uy ->
                    let executable = hash ()

                    let payloads =
                        List.init (count maxLinkReceiptBytes) (fun _ -> reader.ReadString(), hash ())

                    LinkCompletion
                        { Executable = executable
                          Payloads = payloads }
                | 3uy ->
                    let partitionKey = reader.ReadString()
                    let codegen = hash ()
                    let image = hash ()
                    let mutable operations = 0

                    let work =
                        List.init (count EmissionPlan.CleanupWorkLimit) (fun _ ->
                            let owner = reader.ReadString()
                            let length = count (EmissionPlan.CleanupWorkLimit - operations)
                            operations <- operations + length

                            { Owner = owner
                              Operations = List.init length (fun _ -> { TypeKey = reader.ReadString() }) })

                    NativePartition
                        { PartitionKey = partitionKey
                          CodegenIdentity = codegen
                          ImageIdentity = image
                          CleanupWork = work }
                | _ -> raise (FormatException "invalid native receipt role")

            let objects =
                List.init (count 257) (fun _ ->
                    { PartitionKey = reader.ReadString()
                      CodegenIdentity = hash ()
                      ImageIdentity = hash () })

            if
                stream.Position = stream.Length
                && receiptWithinBound receipt
                && validReferences objects
            then
                Some(receipt, objects)
            else
                None
        with
        | :? IOException
        | :? FormatException
        | :? ArgumentException -> None

    let encode store (key: ContentHash) (entry: Entry) =
        // Reject before serializing: an optional cache cannot allocate unbounded images.
        if
            not (validPayload entry)
            || not (receiptWithinBound entry.Receipt)
            || receiptEncodedBytes entry.Receipt + referencesEncodedBytes entry.Objects > int64 maxReceiptBytes
            || entry.Object.Length > maxObjectBytes
            || traceEncodedBytes entry.Work > int64 maxTraceBytes
        then
            None
        else
            let trace = encodeTrace entry.Work
            let receipt = encodeReceipt entry.Receipt entry.Objects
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
                    | Some(receipt, objects), Some work ->
                        let entry =
                            { Receipt = receipt
                              Objects = objects
                              Object = object
                              Work = work }

                        let matchingKey =
                            match receipt with
                            | NativePartition partition -> partition.CodegenIdentity = key
                            | _ -> true

                        if validPayload entry && matchingKey then
                            Hit entry
                        else
                            Rejected "native-payload"
                    | _ -> Rejected "malformed"

    // ---- Locations and configuration --------------------------------------------------------

    let private storeDirectoryName = "package-v5"

    /// The store root of `request`: BUK_CACHE_DIR, else the platform's per-user cache directory.
    let root request =
        match BuildRequest.variable "BUK_CACHE_DIR" request with
        | value when not (String.IsNullOrWhiteSpace value) -> Some(Path.GetFullPath(value, request.WorkingDirectory))
        | _ when OperatingSystem.IsWindows() ->
            let local =
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)

            if String.IsNullOrEmpty local then
                None
            else
                Some(Path.Combine(local, "Buk", "cache"))
        | _ ->
            let configured = BuildRequest.variable "XDG_CACHE_HOME" request
            let home = BuildRequest.variable "HOME" request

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
          MaxBytes = maxBytes
          Clock = fun () -> DateTime.UtcNow }

    /// The same store read through another UTC clock (tests: an elapsed sweep interval).
    let withClock (clock: unit -> DateTime) store = { store with Clock = clock }

    // The store configuration of `request` before its key: root, size cap and key directory.
    let private configurationOf request =
        String.concat
            "\n"
            [ root request |> Option.defaultValue ""
              string (configuredMaxBytes (BuildRequest.variable "BUK_CACHE_MAX_BYTES" request))
              (match LibraryCacheKey.directory request with
               | Ok directory -> directory
               | Error problem -> "unavailable:" + problem.Reason) ]

    /// What selects the store of `request`: its root, size cap, key directory and the current
    /// content of its key file. Requests with equal values use the same store; a key that another
    /// process rotated or replaced selects a new one (PERF-PRODUCTS-001 R46).
    let configurationKey request =
        let key =
            match LibraryCacheKey.directory request with
            | Ok directory -> LibraryCacheKey.fileIdentity directory
            | Error _ -> ""

        configurationOf request + "\n" + key

    /// The configuration key under which `store`, configured for `request`, is remembered: the
    /// one naming the key file content its key was read from, whatever the file holds by now.
    let storeConfigurationKey request (store: Store) =
        configurationOf request + "\n" + store.Key.FileDigest

    /// The store `request` may use, from its BUK_CACHE_DIR, BUK_CACHE_MAX_BYTES and key store.
    let configure request =
        let maxBytes =
            configuredMaxBytes (BuildRequest.variable "BUK_CACHE_MAX_BYTES" request)

        if maxBytes <= 0L then
            Disabled
                { Reason = "disabled-by-setting"
                  Message = "BUK_CACHE_MAX_BYTES disables the persistent compilation cache" }
        else
            match root request with
            | None ->
                Disabled
                    { Reason = "store-missing"
                      Message = "no per-user cache directory is available" }
            | Some root ->
                match LibraryCacheKey.obtain request with
                | Error problem -> Disabled problem
                | Ok key -> Enabled(open' (entriesDirectory root) key maxBytes)

    // ---- Eviction index ----------------------------------------------------------------------

    // Directory enumerations of this process's stores (rebuild, compaction, clean), counted per
    // normalized store directory (always fully qualified) so one store's count is independent of
    // any other store in the process.
    let private scans =
        Collections.Concurrent.ConcurrentDictionary<string, int64>(
            if OperatingSystem.IsWindows() then
                StringComparer.OrdinalIgnoreCase
            else
                StringComparer.Ordinal
        )

    let private countScan (directory: string) =
        scans.AddOrUpdate(AbsolutePath.normalize directory, 1L, (fun _ count -> count + 1L))
        |> ignore

    /// How many times this process enumerated the store directory `directory`: a publish or
    /// lookup with a valid index enumerates nothing.
    let directoryScans (directory: string) =
        match scans.TryGetValue(AbsolutePath.normalize directory) with
        | true, count -> count
        | false, _ -> 0L

    let private files store pattern =
        countScan store.Directory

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
        | :? FileNotFoundException
        | :? DirectoryNotFoundException -> true
        | :? IOException
        | :? UnauthorizedAccessException -> tryDelete file

    // The index is one append-only journal beside the entries, authenticated like them by the
    // per-user cache key: a header (magic, key id, sweep time, MAC) and fixed-size records, each MAC'd over
    // the previous record's MAC (the header's for the first) and its own body. A record adds,
    // touches (a hit: recency) or removes one entry and carries the store's running total bytes
    // and live entry count after it, so a publish reads only the last record and appends one.
    // Eviction reads the journal once and retires entries in least recent sequence order. Every
    // mutation runs under the store's lock file. A missing, foreign, malformed or unauthentic
    // index is rebuilt from one enumeration (recency from the entries' access times); a sweep
    // (journal growth, or an hour since the last one) reconciles a valid one with the listing.
    let private indexName = "index"
    let private lockName = "index.lock"
    let private indexMagic = Encoding.ASCII.GetBytes "BUKIDX02"
    let private indexPurpose = Encoding.UTF8.GetBytes "buk.package-cache-index.v2\n"
    // Magic, key id, the UTC ticks of the sweep that wrote the journal, MAC.
    let private sweptLength = 8
    let private indexHeaderBody = indexMagic.Length + keyIdLength + sweptLength
    let private indexHeaderLength = indexHeaderBody + macLength
    let private recordBodyLength = 1 + 1 + 32 + 8 + 8 + 8 + 8
    let private recordLength = recordBodyLength + macLength

    // A journal that grows past this many records per live entry (plus slack) is compacted.
    let private compactionFactor = 4L
    let private compactionSlack = 4096L

    let private lockWait = TimeSpan.FromSeconds 10.0

    // A journal older than this is swept on the next publish or hit (PERF-PRODUCTS-001 R40): stale
    // temporaries are removed and the journal is reconciled with the directory listing.
    let private sweepInterval = TimeSpan.FromHours 1.0

    type private Operation =
        | Added = 1uy
        | Touched = 2uy
        | Removed = 3uy

    [<Struct>]
    type private IndexRecord =
        { Operation: Operation
          Role: Role
          EntryKey: byte array
          Length: int64
          Sequence: int64
          Total: int64
          Live: int64 }

    // The journal's tail: what a publish needs to append without reading the journal.
    type private IndexTail =
        { Swept: int64
          Count: int64
          Sequence: int64
          Total: int64
          Live: int64
          Mac: byte array }

    let private roleByte =
        function
        | Library -> 0uy
        | Executable -> 1uy
        | Link -> 2uy
        | Partition -> 3uy

    let private roleOfByte =
        function
        | 0uy -> Some Library
        | 1uy -> Some Executable
        | 2uy -> Some Link
        | 3uy -> Some Partition
        | _ -> None

    let private rolePrefix =
        function
        | Library -> ""
        | Executable -> "executable-"
        | Link -> "link-"
        | Partition -> "partition-"

    let private entryName role (key: byte array) =
        rolePrefix role + Convert.ToHexString(key).ToLowerInvariant() + entryExtension

    // The (role, key) an entry file name denotes, if it is one.
    let private parseEntryName (name: string) =
        if not (name.EndsWith(entryExtension, StringComparison.Ordinal)) then
            None
        else
            let stem = name.Substring(0, name.Length - entryExtension.Length)

            [ Partition; Link; Executable; Library ]
            |> List.tryPick (fun role ->
                let prefix = rolePrefix role

                if stem.StartsWith(prefix, StringComparison.Ordinal) then
                    stem.Substring prefix.Length
                    |> ContentHash.tryParse
                    |> Option.map (fun hash -> role, Convert.FromHexString(ContentHash.value hash))
                else
                    None)

    let private mac (hmac: IncrementalHash) (previous: byte array) (body: ReadOnlySpan<byte>) =
        hmac.AppendData indexPurpose
        hmac.AppendData previous
        hmac.AppendData body
        hmac.GetHashAndReset()

    let private hmacOf store =
        IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, store.Key.Secret)

    // The header of this store's journal written by a sweep at `swept` (UTC ticks).
    let private header store (hmac: IncrementalHash) (swept: int64) =
        let body = Array.zeroCreate<byte> indexHeaderBody
        Buffer.BlockCopy(indexMagic, 0, body, 0, indexMagic.Length)
        Buffer.BlockCopy(LibraryCacheKey.keyId store.Key, 0, body, indexMagic.Length, keyIdLength)
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(indexMagic.Length + keyIdLength, sweptLength), swept)
        let headerMac = mac hmac [||] (ReadOnlySpan<byte>(body))
        Array.append body headerMac, headerMac

    // Authenticates the header at the start of bytes: this store's magic and key id, MAC'd
    // with its sweep time. Some(swept, header MAC) when valid.
    let private readHeader store (hmac: IncrementalHash) (bytes: byte array) =
        let swept =
            BinaryPrimitives.ReadInt64LittleEndian(
                ReadOnlySpan<byte>(bytes, indexMagic.Length + keyIdLength, sweptLength)
            )

        let expected, headerMac = header store hmac swept

        if
            CryptographicOperations.FixedTimeEquals(
                ReadOnlySpan<byte>(expected),
                ReadOnlySpan<byte>(bytes, 0, indexHeaderLength)
            )
        then
            Some(swept, headerMac)
        else
            None

    let private encodeRecord (hmac: IncrementalHash) (previous: byte array) (record: IndexRecord) =
        let bytes = Array.zeroCreate<byte> recordLength
        bytes[0] <- byte record.Operation
        bytes[1] <- roleByte record.Role
        Buffer.BlockCopy(record.EntryKey, 0, bytes, 2, 32)
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(34, 8), record.Length)
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(42, 8), record.Sequence)
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(50, 8), record.Total)
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(58, 8), record.Live)
        let recordMac = mac hmac previous (ReadOnlySpan<byte>(bytes, 0, recordBodyLength))
        Buffer.BlockCopy(recordMac, 0, bytes, recordBodyLength, macLength)
        bytes, recordMac

    // Decodes the record at offset after authenticating it against previous; None if invalid.
    let private decodeRecord (hmac: IncrementalHash) (previous: byte array) (bytes: byte array) offset =
        let expected =
            mac hmac previous (ReadOnlySpan<byte>(bytes, offset, recordBodyLength))

        let operation = LanguagePrimitives.EnumOfValue<byte, Operation> bytes[offset]

        if
            not (
                CryptographicOperations.FixedTimeEquals(
                    ReadOnlySpan<byte>(expected),
                    ReadOnlySpan<byte>(bytes, offset + recordBodyLength, macLength)
                )
            )
            || not (Enum.IsDefined(typeof<Operation>, operation))
        then
            None
        else
            roleOfByte bytes[offset + 1]
            |> Option.map (fun role ->
                let read at =
                    BinaryPrimitives.ReadInt64LittleEndian(ReadOnlySpan<byte>(bytes, offset + at, 8))

                { Operation = operation
                  Role = role
                  EntryKey = bytes[offset + 2 .. offset + 33]
                  Length = read 34
                  Sequence = read 42
                  Total = read 50
                  Live = read 58 },
                expected)

    // An open index: the exclusive lock, the journal stream and its authenticated tail.
    type private Index =
        { Store: Store
          Hmac: IncrementalHash
          mutable Journal: FileStream
          mutable Tail: IndexTail }

    let private indexPath store =
        Path.Combine(store.Directory, indexName)

    let private openJournal store =
        new FileStream(indexPath store, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)

    // Reads and authenticates the header and the last record only.
    let private readTail store (hmac: IncrementalHash) (journal: FileStream) =
        let length = journal.Length

        if
            length < int64 indexHeaderLength
            || (length - int64 indexHeaderLength) % int64 recordLength <> 0L
        then
            None
        else
            let actualHeader = Array.zeroCreate<byte> indexHeaderLength
            journal.Position <- 0L
            journal.ReadExactly(actualHeader, 0, indexHeaderLength)

            match readHeader store hmac actualHeader with
            | None -> None
            | Some(swept, headerMac) ->
                let count = (length - int64 indexHeaderLength) / int64 recordLength

                if count = 0L then
                    Some
                        { Swept = swept
                          Count = 0L
                          Sequence = 0L
                          Total = 0L
                          Live = 0L
                          Mac = headerMac }
                else
                    // The last record and the MAC of the one before it (or the header's).
                    let start =
                        length - int64 recordLength - (if count > 1L then int64 macLength else 0L)

                    let bytes = Array.zeroCreate<byte> (int (length - start))
                    journal.Position <- start
                    journal.ReadExactly(bytes, 0, bytes.Length)

                    let previous = if count > 1L then bytes[.. macLength - 1] else headerMac

                    let offset = if count > 1L then macLength else 0

                    decodeRecord hmac previous bytes offset
                    |> Option.filter (fun (record, _) -> record.Total >= 0L && record.Live >= 0L)
                    |> Option.map (fun (record, recordMac) ->
                        { Swept = swept
                          Count = count
                          Sequence = record.Sequence
                          Total = record.Total
                          Live = record.Live
                          Mac = recordMac })

    // Reads and authenticates every record; None if any is invalid.
    let private readRecords store (hmac: IncrementalHash) (journal: FileStream) =
        let length = journal.Length

        if
            length < int64 indexHeaderLength
            || (length - int64 indexHeaderLength) % int64 recordLength <> 0L
        then
            None
        else
            let bytes = Array.zeroCreate<byte> (int length)
            journal.Position <- 0L
            journal.ReadExactly(bytes, 0, bytes.Length)

            match readHeader store hmac bytes with
            | None -> None
            | Some(_, headerMac) ->
                let records = ResizeArray<IndexRecord>()
                let mutable previous = headerMac
                let mutable offset = indexHeaderLength
                let mutable valid = true

                while valid && offset < bytes.Length do
                    match decodeRecord hmac previous bytes offset with
                    | Some(record, recordMac) ->
                        records.Add record
                        previous <- recordMac
                        offset <- offset + recordLength
                    | None -> valid <- false

                if valid then Some records else None

    // Live entries of a journal by name: role, key, length and last sequence.
    let private liveEntries (records: IndexRecord seq) =
        let live =
            Collections.Generic.Dictionary<string, IndexRecord>(StringComparer.Ordinal)

        for record in records do
            let name = entryName record.Role record.EntryKey

            match record.Operation with
            | Operation.Removed -> live.Remove name |> ignore
            // A touch only refreshes a live entry; it never revives a removed one (PERF-PRODUCTS-001 R40).
            | Operation.Touched when not (live.ContainsKey name) -> ()
            | _ -> live[name] <- record

        live

    // Replaces the journal with one Added record per entry of `entries` (least recent first),
    // renumbered from 1 and stamped with this sweep's time. The new journal is written beside
    // it and renamed into place under the lock.
    let private writeJournal (index: Index) (swept: DateTime) (entries: IndexRecord seq) =
        let temporary =
            Path.Combine(index.Store.Directory, $"{indexName}.{Guid.NewGuid():N}{temporaryExtension}")

        let headerBytes, headerMac = header index.Store index.Hmac swept.Ticks
        let mutable previous = headerMac
        let mutable total = 0L
        let mutable live = 0L
        let mutable sequence = 0L

        try
            do
                use output =
                    new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)

                output.Write headerBytes

                for entry in entries do
                    total <- total + entry.Length
                    live <- live + 1L
                    sequence <- sequence + 1L

                    let bytes, recordMac =
                        encodeRecord
                            index.Hmac
                            previous
                            { entry with
                                Operation = Operation.Added
                                Sequence = sequence
                                Total = total
                                Live = live }

                    output.Write bytes
                    previous <- recordMac

                output.Flush true

            // The open journal is replaced by rename, then reopened.
            index.Journal.Dispose()
            File.Move(temporary, indexPath index.Store, true)
            index.Journal <- openJournal index.Store

            index.Tail <-
                { Swept = swept.Ticks
                  Count = live
                  Sequence = sequence
                  Total = total
                  Live = live
                  Mac = previous }
        finally
            try
                if File.Exists temporary then
                    File.Delete temporary
            with
            | :? IOException
            | :? UnauthorizedAccessException -> ()

    // Opens path exclusively; None while another holder has it (or it vanished meanwhile).
    let private tryOpenExclusive (path: string) (options: FileOptions) =
        try
            Some(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, options))
        with
        | :? FileNotFoundException
        | :? DirectoryNotFoundException -> reraise ()
        | :? IOException -> None

    // Output locks: one zero-byte file per canonical output path under the store, never in the
    // user's output directory (PERF-PRODUCTS-001 R39). They are not entries; sweeps and `cache clean`
    // delete the unheld ones.
    let private outputLocksName = "locks"

    // Deletes the lock files under `directory`/locks that no build holds (opened exclusively with
    // DeleteOnClose) and, with `before`, that were created before it; failures are skipped. Runs
    // under the store's index lock, which every output-lock attempt takes too (PERF-PRODUCTS-001 R44).
    let private removeUnheldLocks (directory: string) (before: DateTime option) =
        let locks = DirectoryInfo(Path.Combine(directory, outputLocksName))

        if locks.Exists then
            countScan directory

            for file in locks.GetFiles "*.lock" do
                if before |> Option.forall (fun limit -> file.LastWriteTimeUtc < limit) then
                    try
                        if File.Exists file.FullName then
                            tryOpenExclusive file.FullName FileOptions.DeleteOnClose
                            |> Option.iter _.Dispose()
                    with
                    | :? IOException
                    | :? UnauthorizedAccessException -> ()

    // The one store-wide pass (PERF-PRODUCTS-001 R40): one enumeration removes the stale temporaries of
    // interrupted writers and reconciles the journal's live entries (`known`) with the listing.
    // Listed entries the journal knows keep their recency; listed entries it does not know (a
    // lost or invalid journal, an interrupted writer, a foreign copy) enter as least recent, by
    // access time; journal entries no longer listed drop. Lengths come from the listing, so the
    // running total is the directory's again and eviction bounds hold for every entry file.
    let private sweep (index: Index) (known: Collections.Generic.Dictionary<string, IndexRecord>) =
        let now = index.Store.Clock()
        let stale = now - staleTemporaryAge
        let listing = files index.Store "*"
        removeUnheldLocks index.Store.Directory (Some(now - sweepInterval))

        for file in listing do
            if
                file.Name.EndsWith(temporaryExtension, StringComparison.Ordinal)
                && file.LastWriteTimeUtc < stale
            then
                tryDelete file |> ignore

        let unknown = ResizeArray()
        let present = ResizeArray()

        for file in listing do
            match parseEntryName file.Name with
            | None -> ()
            | Some(role, key) ->
                let record =
                    { Operation = Operation.Added
                      Role = role
                      EntryKey = key
                      Length = file.Length
                      Sequence = 0L
                      Total = 0L
                      Live = 0L }

                match known.TryGetValue file.Name with
                | true, recorded ->
                    present.Add
                        { record with
                            Sequence = recorded.Sequence }
                | false, _ -> unknown.Add(file, record)

        let unknown =
            unknown
            |> Seq.sortBy (fun (file: FileInfo, _) -> file.LastAccessTimeUtc, file.Name)
            |> Seq.map snd

        writeJournal index now (Seq.append unknown (present |> Seq.sortBy _.Sequence))

    let private rebuild (index: Index) =
        sweep index (Collections.Generic.Dictionary<string, IndexRecord>(StringComparer.Ordinal))

    // Opens the journal under the lock held by the caller with a valid tail, rebuilding a
    // missing or invalid one.
    let private openIndex store =
        let hmac = hmacOf store

        let index =
            { Store = store
              Hmac = hmac
              Journal = openJournal store
              Tail =
                { Swept = 0L
                  Count = 0L
                  Sequence = 0L
                  Total = 0L
                  Live = 0L
                  Mac = [||] } }

        match readTail store hmac index.Journal with
        | Some tail -> index.Tail <- tail
        | None -> rebuild index

        index

    // Every authenticated record, after rebuilding an invalid journal.
    let private allRecords (index: Index) =
        match readRecords index.Store index.Hmac index.Journal with
        | Some records -> records
        | None ->
            rebuild index

            readRecords index.Store index.Hmac index.Journal
            |> Option.defaultWith (fun () -> ResizeArray())

    let private closeIndex (index: Index) =
        index.Journal.Dispose()
        index.Hmac.Dispose()

    let private append (index: Index) operation role key length total live =
        let sequence = index.Tail.Sequence + 1L

        let bytes, recordMac =
            encodeRecord
                index.Hmac
                index.Tail.Mac
                { Operation = operation
                  Role = role
                  EntryKey = key
                  Length = length
                  Sequence = sequence
                  Total = total
                  Live = live }

        index.Journal.Position <- index.Journal.Length
        index.Journal.Write bytes
        index.Journal.Flush()

        index.Tail <-
            { index.Tail with
                Count = index.Tail.Count + 1L
                Sequence = sequence
                Total = total
                Live = live
                Mac = recordMac }

    // Opens lockPath exclusively (FileShare.None; the OS releases it when the process dies),
    // retrying while another holder has it. None when it stayed held for the whole wait.
    let private acquire (lockPath: string) (wait: TimeSpan) =
        let waited = Diagnostics.Stopwatch.StartNew()
        let mutable held = None
        let mutable pause = 1

        while held.IsNone && waited.Elapsed < wait do
            match tryOpenExclusive lockPath FileOptions.None with
            | Some gate -> held <- Some gate
            | None ->
                Threading.Thread.Sleep pause
                pause <- min 50 (pause * 2)

        held

    // Runs action under the exclusive lock file of the store directory. None when another
    // process held the lock for the whole wait.
    let private withLock directory (action: unit -> 'T) =
        match acquire (Path.Combine(directory, lockName)) lockWait with
        | None -> None
        | Some gate ->
            try
                Some(action ())
            finally
                gate.Dispose()

    // Entries are authenticated, not secret, but other users need not read them.
    let private createDirectory store =
        if OperatingSystem.IsWindows() then
            Directory.CreateDirectory store.Directory |> ignore
        else
            Directory.CreateDirectory(
                store.Directory,
                UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
            )
            |> ignore

    /// Holds the exclusive per-output lock of `outputPath` in this store: a completed-link
    /// receipt is checked, the link and payload copies run and the receipt is published under
    /// it, so builds sharing this store take turns on the output (PERF-PRODUCTS-001 R39). A held lock is
    /// waited for without a bound (PERF-PRODUCTS-001 R44: the OS releases a dead holder's lock, so the wait
    /// cannot deadlock); `cancellation` ends the wait with OperationCanceledException, before
    /// anything is written. Each attempt opens the lock file under the store's index lock, the
    /// lock under which sweeps and `cache clean` delete unheld lock files, so no attempt can
    /// lock a file that a deletion has already unlinked. `contended` runs once when the lock is
    /// found held (a test observes the wait through it). None only when the lock file cannot be
    /// created at all (no build can hold it then).
    let tryHoldOutput
        store
        (outputPath: string)
        (cancellation: Threading.CancellationToken)
        (contended: unit -> unit)
        : IDisposable option =
        let canonical = AbsolutePath.normalize outputPath

        let canonical =
            if OperatingSystem.IsWindows() then
                canonical.ToUpperInvariant()
            else
                canonical

        let directory = Path.Combine(store.Directory, outputLocksName)

        let lockPath =
            Path.Combine(directory, ContentHash.value (ContentHash.ofString canonical) + ".lock")

        try
            createDirectory store
            Directory.CreateDirectory directory |> ignore
            let mutable held = None
            let mutable pause = 1

            while held.IsNone do
                cancellation.ThrowIfCancellationRequested()

                match withLock store.Directory (fun () -> tryOpenExclusive lockPath FileOptions.None) with
                | Some(Some gate) -> held <- Some gate
                | _ ->
                    if pause = 1 then
                        contended ()

                    cancellation.WaitHandle.WaitOne pause |> ignore
                    pause <- min 50 (pause * 2)

            held |> Option.map (fun gate -> gate :> IDisposable)
        with
        | :? DirectoryNotFoundException
        | :? UnauthorizedAccessException -> None

    // Runs action with the store's index open under its exclusive lock file.
    let private withIndex store (action: Index -> 'T) =
        Directory.CreateDirectory store.Directory |> ignore

        withLock store.Directory (fun () ->
            let index = openIndex store

            try
                action index
            finally
                closeIndex index)

    /// The index's running total bytes and live entry count (tests); None when the lock is busy.
    let indexTotals store =
        withIndex store (fun index -> index.Tail.Total, index.Tail.Live)

    // Retires least recently used entries (by journal sequence) until the store fits its cap,
    // keeping `keep`, the entry just published; each retirement appends a Removed record. An
    // entry already missing counts as retired. Reads the journal, never the directory.
    let private evict (index: Index) (keep: string) =
        let entries = liveEntries (allRecords index)
        let mutable total = entries.Values |> Seq.sumBy _.Length
        let mutable live = int64 entries.Count

        for entry in entries.Values |> Seq.sortBy _.Sequence |> Seq.toArray do
            let name = entryName entry.Role entry.EntryKey

            if
                total > index.Store.MaxBytes
                && not (String.Equals(name, keep, StringComparison.Ordinal))
                && tryRetire (FileInfo(Path.Combine(index.Store.Directory, name)))
            then
                total <- total - entry.Length
                live <- live - 1L
                append index Operation.Removed entry.Role entry.EntryKey entry.Length total live

    // Sweeps when the journal grew past its compaction bound (amortized over the records
    // appended since the last sweep) or its last sweep is older than the sweep interval (or in
    // the future): called after every publish and hit, so neither a write-mostly nor a
    // read-mostly store defers stale temporaries, unindexed entries or journal growth.
    // Then evicts to the cap (a sweep can account entries the journal did not know), keeping
    // `keep`, the entry just published or hit.
    let private maintain (index: Index) (keep: string) =
        let age = index.Store.Clock().Ticks - index.Tail.Swept

        if
            index.Tail.Count > compactionFactor * index.Tail.Live + compactionSlack
            || age < 0L
            || age >= sweepInterval.Ticks
        then
            sweep index (liveEntries (allRecords index))

        if index.Tail.Total > index.Store.MaxBytes then
            evict index keep

    // ---- Reading ----------------------------------------------------------------------------

    let private entryPath store role (key: ContentHash) =
        Path.Combine(store.Directory, rolePrefix role + libraryKeyText key + entryExtension)

    /// True when the store has an entry file for `key` in `role` (a cheap existence check; the
    /// entry is authenticated only when it is looked up).
    let contains store role (key: ContentHash) = File.Exists(entryPath store role key)

    // Entry files this process authenticated (a lookup hit) or wrote (a publication), with the
    // length and last write time they had then, keyed by the store's key ID and the entry path:
    // a path authenticated under one key is not current under another. Only `publishAbsent`
    // reads it, to skip rewriting an identical content-addressed entry; it never serves or admits
    // anything. Every other lookup outcome forgets the entry, so a damaged or foreign entry is
    // rewritten by its next publication.
    let private current =
        Collections.Concurrent.ConcurrentDictionary<string, struct (int64 * DateTime)>(StringComparer.Ordinal)

    let private currentBound = 65536

    let private stamp (path: string) =
        let file = FileInfo path

        if file.Exists then
            ValueSome(struct (file.Length, file.LastWriteTimeUtc))
        else
            ValueNone

    let private currentKey (store: Store) (path: string) =
        Convert.ToHexString(LibraryCacheKey.keyId store.Key) + "\n" + path

    let private remember store (path: string) =
        let key = currentKey store path

        match stamp path with
        | ValueSome value ->
            if current.Count >= currentBound then
                current.Clear()

            current[key] <- value
        | ValueNone -> current.TryRemove key |> ignore

    let private forgetCurrent store (path: string) =
        current.TryRemove(currentKey store path) |> ignore

    /// True when `key` names an entry file this process authenticated or wrote and that file
    /// still has the same length and last write time.
    let isCurrent store role (key: ContentHash) =
        let path = entryPath store role key

        match current.TryGetValue(currentKey store path), stamp path with
        | (true, recorded), ValueSome observed -> recorded = observed
        | _ -> false

    let private keyBytes (key: ContentHash) =
        Convert.FromHexString(libraryKeyText key)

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

    /// Looks up key. A hit refreshes the entry's recency in the index (skipped when the index
    /// lock stays busy: recency is advisory, the hit is not).
    let lookup store expectedRole (key: ContentHash) =
        let path = entryPath store expectedRole key

        try
            if not (File.Exists path) then
                forgetCurrent store path
                Miss
            else
                match readBounded path with
                | Error reason ->
                    forgetCurrent store path
                    Rejected reason
                | Ok bytes ->
                    match decode store key bytes with
                    | Hit entry when role entry.Receipt <> expectedRole ->
                        forgetCurrent store path
                        Rejected "role"
                    | Hit _ as hit ->
                        remember store path

                        try
                            withIndex store (fun index ->
                                // Under the lock no eviction runs: an entry still present is live.
                                if File.Exists path then
                                    append
                                        index
                                        Operation.Touched
                                        expectedRole
                                        (keyBytes key)
                                        bytes.LongLength
                                        index.Tail.Total
                                        index.Tail.Live

                                maintain index (Path.GetFileName path))
                            |> ignore
                        with
                        | :? IOException
                        | :? UnauthorizedAccessException -> ()

                        hit
                    | other ->
                        forgetCurrent store path
                        other
        with
        | :? FileNotFoundException
        | :? DirectoryNotFoundException ->
            forgetCurrent store path
            Miss
        | :? IOException
        | :? UnauthorizedAccessException
        | :? NotSupportedException ->
            forgetCurrent store path
            Rejected "unreadable"

    // ---- Clean ------------------------------------------------------------------------------

    /// Removes every entry, temporary file and unheld output lock of the store rooted at root; returns the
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
                let cleaned =
                    withLock directory (fun () ->
                        countScan directory

                        for file in info.GetFiles("*" + entryExtension) do
                            let length = file.Length

                            if tryRetire file then
                                count <- count + 1
                                bytes <- bytes + length
                            else
                                kept <- kept + 1

                        for file in info.GetFiles("*" + temporaryExtension) do
                            tryDelete file |> ignore

                        removeUnheldLocks directory None

                        // The next publication rebuilds the index of the emptied store.
                        tryDelete (FileInfo(Path.Combine(directory, indexName))) |> ignore)

                match cleaned with
                | Some() -> Ok(count, bytes, kept)
                | None -> Error $"the compilation cache at {directory} is in use by another build; nothing was removed"
            with
            | :? IOException
            | :? UnauthorizedAccessException as problem ->
                Error
                    $"removed {count} compilation cache entries ({bytes} bytes) before the store could not be listed: {problem.Message}"

    /// `bukc cache clean [--rotate-key]`: removes every entry of the configured store and, with
    /// rotateKey, deletes the cache key so the next build generates a new one.
    // Deletes the key when asked, then reports what was removed; a key or entry that could not
    // be removed is an error that still says what was.
    let private cleanedSummary request rotateKey root (count: int) (bytes: int64) (kept: int) =
        let removed =
            $"removed {count} compilation cache entries ({bytes} bytes) from {entriesDirectory root}"

        let rotation =
            if not rotateKey then
                Ok ""
            else
                LibraryCacheKey.directory request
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

    let cleanConfigured request rotateKey =
        match root request with
        | None -> Error "no per-user cache directory is available"
        | Some root ->
            cleanRoot root
            |> Result.bind (fun (count, bytes, kept) -> cleanedSummary request rotateKey root count bytes kept)

    // ---- Publication ------------------------------------------------------------------------

    /// Publishes entry under key by atomic rename, recorded in the index under its lock, then
    /// evicts to the cap. Failures are reported, never raised: the build that produced the entry
    /// has already succeeded.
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
                    createDirectory store

                    do
                        use stream =
                            new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)

                        stream.Write bytes
                        stream.Flush true

                    let recorded =
                        withIndex store (fun index ->
                            let existing = FileInfo path
                            let replaced = if existing.Exists then existing.Length else 0L
                            let total = index.Tail.Total - replaced + bytes.LongLength
                            let live = index.Tail.Live + (if existing.Exists then 0L else 1L)

                            // Recorded before the rename: an interrupted publication leaves an
                            // accounted entry that eviction retires as missing, never an
                            // unaccounted file.
                            append
                                index
                                Operation.Added
                                (role entry.Receipt)
                                (keyBytes key)
                                bytes.LongLength
                                total
                                live

                            File.Move(temporary, path, true)

                            maintain index (Path.GetFileName path))

                    match recorded with
                    | Some() ->
                        remember store path
                        Ok()
                    | None -> Error "index-busy"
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
