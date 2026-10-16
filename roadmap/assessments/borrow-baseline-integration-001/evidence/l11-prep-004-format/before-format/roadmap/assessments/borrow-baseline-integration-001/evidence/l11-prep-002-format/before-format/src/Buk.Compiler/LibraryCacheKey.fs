// What this file is:
// LibraryCacheKey, the per-user local key that authenticates persistent library cache entries.
// What it does:
// Locates, creates once and reads the key under the platform's user store, and reports why the
// key is unavailable when it cannot be used. Windows protects the key with current-user DPAPI;
// Linux keeps it in a user-only file (mode 0600) in a user-only directory (mode 0700) under the
// user's configuration directory and refuses a group- or world-accessible or foreign-owned key
// or directory with a repair message; macOS (whose Keychain store is the decided policy) and
// every other host are unavailable until that target is admitted.
// Why and how:
// Decision OD4. The key authenticates entries against corruption, truncation, stale or
// mismatched entries and writes by other users or by processes that cannot read the key. It is
// not a security boundary against code running as the same user, which can read or use it. It
// is an HMAC secret, never a projection signer or trust, so it can never become distribution
// trust (DIST-001). A missing key is generated once; an unreadable, malformed or refused key
// makes the cache unavailable for the build and is never loosened or silently replaced.
// Rotation deletes the key; entries signed with it then fail authentication and are removed by
// the caller. BUK_CACHE_KEY_DIR overrides the directory (tests); the platform policy still applies.
namespace Buk.Compiler

open System
open System.IO
open System.Runtime.InteropServices
open System.Security.Cryptography
open System.Text

module internal LibraryCacheKey =

    /// The secret and its public identifier; the identifier names the key in entries so a
    /// foreign or rotated key is reported as such rather than as corruption.
    /// A sealed class, not a record: no structural formatter or equality reflects into the
    /// secret, whatever record or union holds the key. It prints as its identifier.
    [<Sealed>]
    type CacheKey internal (secret: byte array, keyId: byte array, fileDigest: string) =
        member internal _.Secret = secret
        member internal _.KeyId = keyId
        /// SHA-256 (hex) of the key file bytes this key was read from (see fileIdentity).
        member internal _.FileDigest = fileDigest

        override _.ToString() =
            "library-cache-key:" + Convert.ToHexString(keyId).ToLowerInvariant()

    /// Why the key cannot be used. Reason is a stable telemetry code; Message tells the user
    /// how to repair it when repair is theirs to make.
    type Unavailable = { Reason: string; Message: string }

    let private unavailable reason message =
        Error { Reason = reason; Message = message }

    let private secretLength = 32

    let private fileMagic = Encoding.ASCII.GetBytes "BUKCKEY1"

    let private keyFileName = "library-cache.key"

    let private dpapiEntropy = Encoding.UTF8.GetBytes "buk.library-cache-key.v1"

    let private keyIdLabel = Encoding.UTF8.GetBytes "buk.library-cache-key-id.v1"

    let private digest (stored: byte array) =
        Convert.ToHexString(SHA256.HashData stored)

    // The key whose secret was read from the key file bytes `stored`.
    let private ofStored (stored: byte array) (secret: byte array) =
        CacheKey(secret, HMACSHA256.HashData(secret, keyIdLabel), digest stored)

    /// The 32-byte public identifier of the key.
    let keyId (key: CacheKey) = Array.copy key.KeyId

    /// HMAC-SHA256 of the first count bytes of data under the key, with a purpose label that
    /// separates uses.
    let authenticate (key: CacheKey) (purpose: string) (data: byte array) (count: int) =
        use hmac = new HMACSHA256(key.Secret)
        let label = Encoding.UTF8.GetBytes(purpose + "\n")
        hmac.TransformBlock(label, 0, label.Length, null, 0) |> ignore
        hmac.TransformFinalBlock(data, 0, count) |> ignore
        hmac.Hash

    // Reads the key file. A just-published key may be held briefly by another process (a
    // concurrent first build, a virus scanner), so a sharing violation is retried a few times.
    let private readKeyFile (path: string) =
        let rec attempt remaining =
            try
                use stream =
                    new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read ||| FileShare.Delete)

                use memory = new MemoryStream()
                stream.CopyTo memory
                memory.ToArray()
            with :? IOException as problem when remaining > 0 && problem.HResult = 0x80070020 ->
                Threading.Thread.Sleep 25
                attempt (remaining - 1)

        attempt 20

    let private hasMagic (bytes: byte array) =
        bytes.Length >= fileMagic.Length && bytes[.. fileMagic.Length - 1] = fileMagic

    // ---- Unix permission policy -------------------------------------------------------------

    /// What the Linux policy reads about one path (from statx, without following symlinks).
    type UnixEntry =
        { Mode: int
          Owner: uint32
          IsDirectory: bool
          IsRegularFile: bool }

    /// The Linux policy's decision for the key directory or key file: owned by the current
    /// user, of the expected kind (never a symlink) and inaccessible to group and others.
    let unixPolicy (expectDirectory: bool) (path: string) (currentUser: uint32) (entry: UnixEntry) =
        let kind = if expectDirectory then "directory" else "file"
        let wanted = if expectDirectory then "700" else "600"

        if
            expectDirectory && not entry.IsDirectory
            || not expectDirectory && not entry.IsRegularFile
        then
            unavailable
                "key-store-kind"
                $"the library cache key {kind} '{path}' is not a plain {kind}; remove it so bukc can create it"
        elif entry.Owner <> currentUser then
            unavailable
                "key-store-owner"
                $"the library cache key {kind} '{path}' is owned by another user; remove it so bukc can create it"
        elif entry.Mode &&& 0o077 <> 0 then
            unavailable
                "key-store-permissions"
                $"the library cache key {kind} '{path}' is accessible to group or others; run: chmod {wanted} '{path}'"
        else
            Ok()

    [<DllImport("libc", SetLastError = true)>]
    extern int statx(int dirfd, string pathname, int flags, uint32 mask, byte[] buffer)

    [<DllImport("libc")>]
    extern uint32 geteuid()

    // struct statx is identical on every Linux architecture: stx_uid at offset 20 and the
    // 16-bit stx_mode (file type and permission bits) at offset 28.
    /// The kind, mode and owner of path on Linux (statx, not following symlinks), if readable.
    let statxEntry (path: string) =
        let atCurrentDirectory = -100
        let atSymlinkNoFollow = 0x100
        let basicStats = 0x7ffu
        let buffer = Array.zeroCreate<byte> 256

        if statx (atCurrentDirectory, path, atSymlinkNoFollow, basicStats, buffer) <> 0 then
            None
        else
            let mode = int (BitConverter.ToUInt16(buffer, 28))
            let fileType = mode &&& 0o170000

            Some
                { Mode = mode &&& 0o7777
                  Owner = BitConverter.ToUInt32(buffer, 20)
                  IsDirectory = fileType = 0o040000
                  IsRegularFile = fileType = 0o100000 }

    // A libc without statx (older glibc, another C library) makes the store unavailable for the
    // build instead of failing it.
    let private checkUnix expectDirectory path =
        try
            match statxEntry path with
            | None -> unavailable "key-store-unreadable" $"cannot inspect the library cache key path '{path}'"
            | Some entry -> unixPolicy expectDirectory path (geteuid ()) entry
        with
        | :? DllNotFoundException
        | :? EntryPointNotFoundException as problem ->
            unavailable "key-store-unsupported" $"cannot inspect the library cache key path: {problem.Message}"

    // ---- Locations --------------------------------------------------------------------------

    /// The key directory of `request`: BUK_CACHE_KEY_DIR, else the platform's per-user location.
    let directory request =
        match BuildRequest.variable "BUK_CACHE_KEY_DIR" request with
        | value when not (String.IsNullOrWhiteSpace value) -> Ok(Path.GetFullPath(value, request.WorkingDirectory))
        | _ when OperatingSystem.IsWindows() ->
            let local =
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)

            if String.IsNullOrEmpty local then
                unavailable "key-store-missing" "the user profile has no local application data directory"
            else
                Ok(Path.Combine(local, "Buk", "keys"))
        | _ when OperatingSystem.IsLinux() ->
            let configured = BuildRequest.variable "XDG_CONFIG_HOME" request
            let home = BuildRequest.variable "HOME" request

            if not (String.IsNullOrWhiteSpace configured) && Path.IsPathRooted configured then
                Ok(Path.Combine(configured, "buk"))
            elif not (String.IsNullOrWhiteSpace home) then
                Ok(Path.Combine(home, ".config", "buk"))
            else
                unavailable "key-store-missing" "neither XDG_CONFIG_HOME nor HOME names a configuration directory"
        | _ when OperatingSystem.IsMacOS() ->
            unavailable
                "key-store-unsupported"
                "the login Keychain store is not implemented until the macOS target is admitted"
        | _ -> unavailable "key-store-unsupported" "this host has no admitted library cache key store"

    // ---- Windows (DPAPI) --------------------------------------------------------------------

    let private readWindows path =
        try
            let stored = readKeyFile path

            if stored.Length <= fileMagic.Length || not (hasMagic stored) then
                unavailable
                    "key-malformed"
                    $"the library cache key '{path}' is malformed; run: bukc cache clean --rotate-key"
            else
                let secret = UserDataProtection.unprotect (stored[fileMagic.Length ..]) dpapiEntropy

                if secret.Length <> secretLength then
                    unavailable
                        "key-malformed"
                        $"the library cache key '{path}' is malformed; run: bukc cache clean --rotate-key"
                else
                    Ok(ofStored stored secret)
        with
        | :? CryptographicException ->
            unavailable
                "key-unreadable"
                $"the library cache key '{path}' cannot be unprotected for this user; run: bukc cache clean --rotate-key"
        | :? IOException
        | :? UnauthorizedAccessException as problem ->
            unavailable "key-unreadable" $"the library cache key '{path}' cannot be read: {problem.Message}"

    let private encodeWindows secret =
        Array.append fileMagic (UserDataProtection.protect secret dpapiEntropy)

    // ---- Linux (user-only file) -------------------------------------------------------------

    let private readUnix path =
        checkUnix false path
        |> Result.bind (fun () ->
            try
                let stored = readKeyFile path

                if stored.Length <> fileMagic.Length + secretLength || not (hasMagic stored) then
                    unavailable
                        "key-malformed"
                        $"the library cache key '{path}' is malformed; run: bukc cache clean --rotate-key"
                else
                    Ok(ofStored stored stored[fileMagic.Length ..])
            with
            | :? IOException
            | :? UnauthorizedAccessException as problem ->
                unavailable "key-unreadable" $"the library cache key '{path}' cannot be read: {problem.Message}")

    // ---- Creation ---------------------------------------------------------------------------

    // Writes a new key to a private temporary file and links it into place without replacing
    // an existing key. Two first builds racing both succeed: the loser discards its key and
    // reads the winner's.
    let private create directory path (encode: byte array -> byte array) =
        let secret = RandomNumberGenerator.GetBytes secretLength
        let temporary = Path.Combine(directory, $"{keyFileName}.{Guid.NewGuid():N}.tmp")

        try
            try
                let options =
                    FileStreamOptions(Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None)

                if not (OperatingSystem.IsWindows()) then
                    options.UnixCreateMode <- Nullable(UnixFileMode.UserRead ||| UnixFileMode.UserWrite)

                do
                    use stream = new FileStream(temporary, options)
                    stream.Write(encode secret)
                    stream.Flush true

                try
                    File.Move(temporary, path, false)
                    Ok()
                with :? IOException when File.Exists path ->
                    Ok()
            with
            | :? IOException
            | :? UnauthorizedAccessException
            | :? CryptographicException as problem ->
                unavailable "key-unwritable" $"cannot create the library cache key in '{directory}': {problem.Message}"
        finally
            try
                if File.Exists temporary then
                    File.Delete temporary
            with
            | :? IOException
            | :? UnauthorizedAccessException -> ()

    let private ensureDirectory directory =
        try
            if OperatingSystem.IsWindows() then
                Directory.CreateDirectory directory |> ignore
                Ok()
            else
                if not (Directory.Exists directory) then
                    Directory.CreateDirectory(
                        directory,
                        UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
                    )
                    |> ignore

                checkUnix true directory
        with
        | :? IOException
        | :? UnauthorizedAccessException as problem ->
            unavailable
                "key-unwritable"
                $"cannot create the library cache key directory '{directory}': {problem.Message}"

    /// The key in directory, created once when missing. Every other failure leaves the key
    /// untouched and reports why the cache is unavailable.
    let obtainIn directory =
        let path = Path.Combine(directory, keyFileName)

        let read, encode =
            if OperatingSystem.IsWindows() then
                readWindows, encodeWindows
            else
                readUnix, (fun secret -> Array.append fileMagic secret)

        if not (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) then
            unavailable "key-store-unsupported" "this host has no admitted library cache key store"
        else
            ensureDirectory directory
            |> Result.bind (fun () ->
                if File.Exists path then
                    read path
                else
                    create directory path encode |> Result.bind (fun () -> read path))

    /// The key in the configured directory.
    let obtain request =
        directory request |> Result.bind obtainIn

    /// What the key file in `directory` holds now: SHA-256 (hex) of its stored bytes, "absent",
    /// "unreadable", or on Linux "policy:<reason>" when the directory or file fails the user-only
    /// policy a fresh process checks. A long-lived process (the compile host) remembers a store
    /// under the digest its key was read from (CacheKey.FileDigest) and selects it only while this
    /// equals that, so a key another process rotated, replaced or exposed selects the store a
    /// one-shot process would (ruling R46, R51).
    let fileIdentity directory =
        let path = Path.Combine(directory, keyFileName)

        let policy =
            if OperatingSystem.IsLinux() then
                checkUnix true directory
                |> Result.bind (fun () -> if File.Exists path then checkUnix false path else Ok())
            else
                Ok()

        match policy with
        | Error problem -> "policy:" + problem.Reason
        | Ok() ->
            try
                if File.Exists path then
                    digest (readKeyFile path)
                else
                    "absent"
            with
            | :? IOException
            | :? UnauthorizedAccessException -> "unreadable"

    /// Deletes the key in directory, if any. The next build generates a new key.
    let rotateIn directory =
        let path = Path.Combine(directory, keyFileName)

        if File.Exists path then
            File.Delete path
            true
        else
            false
