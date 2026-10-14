// What this file is:
// Toolchain file lease tests (decision LK1). `ToolchainFileLeaseTests` is one xUnit collection in
// that domain.
// What it does:
// Proves that the lease hashes once while a file's identity tuple holds and rehashes on a replaced
// file, an in-place write and a retargeted junction; that a link scope's handles prevent writes,
// renames and deletes until it ends; and that alternate streams and failures never borrow a record.
// Why and how:
// Each test owns fresh files, so per-path hash counts are isolated from parallel collections.
// Tests that expect a trusted record wait out the racy window first; Windows-only facts (held
// handles, junctions, alternate streams) are guarded inside the test. The Linux lane runs the rest.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Runtime.Loader
open System.Threading
open System.Threading.Tasks
open Microsoft.Win32.SafeHandles
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Xunit

// The hostile writer's tool: user mode restores every FILE_BASIC_INFO time of a file it can write.
module private BasicTimes =
    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type Info =
        { Creation: int64
          LastAccess: int64
          LastWrite: int64
          Change: int64
          Attributes: uint32
          Padding: uint32 }

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass, Info& information, uint32 size)

    [<DllImport("kernel32.dll", SetLastError = true)>]
    extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, Info& information, uint32 size)

    let private basicClass = 0

    let read (stream: FileStream) =
        let mutable info = Unchecked.defaultof<Info>
        Assert.True(GetFileInformationByHandleEx(stream.SafeFileHandle, basicClass, &info, 40u))
        info

    let write (stream: FileStream) (times: Info) =
        let mutable info = times
        Assert.True(SetFileInformationByHandle(stream.SafeFileHandle, basicClass, &info, 40u))

[<Trait("Slice", "native")>]
type ToolchainFileLeaseTests() =
    // A record is trusted only once its timestamps are older than the racy window.
    static let settle () =
        Thread.Sleep(ToolchainFileLease.RacyWindow + TimeSpan.FromMilliseconds 250.0)

    static let file name (bytes: byte array) =
        let root = Helpers.testArtifactRoot ("lease-" + name)
        let path = Path.Combine(root, name)
        File.WriteAllBytes(path, bytes)
        path

    [<Fact; Trait("Category", "Native")>]
    member _.``loaded image lease binds actual managed backing and refuses an identical copy``() =
        let assembly = typeof<ContentHash>.Assembly
        let address = Marshal.GetHINSTANCE assembly.ManifestModule
        use scope = ToolchainFileLease.hold ()

        if OperatingSystem.IsWindows() then
            let bytes = File.ReadAllBytes assembly.Location
            Assert.Equal(Ok(ContentHash.ofBytes bytes), scope.LoadedIdentity(assembly.Location, address))
            let copy = file "copied-image.dll" bytes
            Assert.True(scope.LoadedIdentity(copy, address) |> Result.isError)
            Assert.Equal(0, ToolchainFileLease.hashCount copy)
        else
            Assert.Equal(
                Error "loaded image backing is not qualified on this platform",
                scope.LoadedIdentity(assembly.Location, address)
            )

        Assert.True(scope.LoadedIdentity(assembly.Location, 0n) |> Result.isError)

    [<Fact; Trait("Category", "Native")>]
    member _.``rename and replacement before the first loaded observation refuse new backing``() =
        if OperatingSystem.IsWindows() then
            let bytes = File.ReadAllBytes typeof<ContentHash>.Assembly.Location
            let path = file "loaded-image.dll" bytes
            let context = new AssemblyLoadContext("lease-image-rename", true)

            try
                let assembly = context.LoadFromAssemblyPath path
                let address = Marshal.GetHINSTANCE assembly.ManifestModule
                let moved = Path.ChangeExtension(path, "moved.dll")
                File.Move(path, moved)
                File.WriteAllBytes(path, bytes)

                do
                    use scope = ToolchainFileLease.hold ()
                    Assert.True(scope.LoadedIdentity(path, address) |> Result.isError)
                    Assert.Equal(0, ToolchainFileLease.hashCount path)
                    Assert.Equal(Ok(ContentHash.ofBytes bytes), scope.LoadedIdentity(moved, address))

                    Assert.Throws<IOException>(fun () -> File.Move(moved, moved + ".renamed"))
                    |> ignore

                File.Move(moved, moved + ".renamed")
            finally
                context.Unload()

    [<Fact; Trait("Category", "Native")>]
    member _.``loaded observations refuse missing files and release failed mapping scopes``() =
        let assembly = typeof<ContentHash>.Assembly
        let address = Marshal.GetHINSTANCE assembly.ManifestModule
        let path = file "not-an-image.dll" [| 1uy |]
        let empty = file "empty-image.dll" [||]

        do
            use scope = ToolchainFileLease.hold ()
            Assert.True(scope.LoadedIdentity(path, address) |> Result.isError)
            Assert.True(scope.LoadedIdentity(path + ".missing", address) |> Result.isError)
            Assert.True(scope.LoadedIdentity(empty, address) |> Result.isError)
            Assert.Equal(0, ToolchainFileLease.hashCount path)
            Assert.Equal(0, ToolchainFileLease.hashCount empty)

        File.WriteAllBytes(path, [| 2uy |])
        let disposed = ToolchainFileLease.hold ()
        (disposed :> IDisposable).Dispose()

        Assert.Throws<ObjectDisposedException>(fun () -> disposed.LoadedIdentity(path, address) |> ignore)
        |> ignore

    [<Fact; Trait("Category", "Native")>]
    member _.``concurrent loaded observations share the scope and bind the same image``() =
        if OperatingSystem.IsWindows() then
            let assembly = typeof<ContentHash>.Assembly
            let address = Marshal.GetHINSTANCE assembly.ManifestModule
            use scope = ToolchainFileLease.hold ()

            let results =
                [| for _ in 1..8 -> Task.Run(fun () -> scope.LoadedIdentity(assembly.Location, address)) |]
                |> Task.WhenAll
                |> _.GetAwaiter().GetResult()

            let expected = Ok(ContentHash.ofBytes (File.ReadAllBytes assembly.Location))
            Assert.All(results, fun result -> Assert.Equal(expected, result))

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native")>]
    member _.``failure and cancellation release a successful loaded scope``(cancelled: bool) =
        if OperatingSystem.IsWindows() then
            let path =
                file "failed-scope-image.dll" (File.ReadAllBytes typeof<ContentHash>.Assembly.Location)

            let context = new AssemblyLoadContext("lease-image-failure", true)

            try
                let assembly = context.LoadFromAssemblyPath path
                let address = Marshal.GetHINSTANCE assembly.ManifestModule

                let action () =
                    use scope = ToolchainFileLease.hold ()
                    Assert.True(scope.LoadedIdentity(path, address) |> Result.isOk)

                    if cancelled then
                        raise (OperationCanceledException("original cancellation"))
                    else
                        raise (InvalidOperationException("original failure"))

                if cancelled then
                    let error = Assert.Throws<OperationCanceledException>(Action action)
                    Assert.Equal("original cancellation", error.Message)
                else
                    let error = Assert.Throws<InvalidOperationException>(Action action)
                    Assert.Equal("original failure", error.Message)

                File.Move(path, path + ".moved")
                Assert.Equal(0, ToolchainFileLease.hashCount path)
            finally
                context.Unload()

    [<Fact; Trait("Category", "Native")>]
    member _.``an unchanged identity tuple returns the recorded hash without rehashing``() =
        // Large enough that eight first observations released together overlap one hashing.
        let bytes = Array.init (32 * 1024 * 1024) byte
        let path = file "unchanged.exe" bytes
        settle ()
        let expected = ContentHash.ofBytes bytes
        use start = new ManualResetEventSlim(false)
        let results = Array.zeroCreate<ContentHash> 8

        let observers =
            [| for index in 0..7 ->
                   Thread(fun () ->
                       start.Wait()
                       results[index] <- ToolchainFileLease.identity path) |]

        for observer in observers do
            observer.Start()

        start.Set()

        for observer in observers do
            observer.Join()

        for result in results do
            Assert.Equal(expected, result)

        Assert.Equal(expected, ToolchainFileLease.identity path)
        Assert.Equal(1, ToolchainFileLease.hashCount path)

    [<Fact; Trait("Category", "Native")>]
    member _.``a replaced file with equal size and timestamps rehashes through its new file ID``() =
        let path = file "replaced.exe" [| 1uy |]
        // A whole-second stamp survives a coarse file system (the Linux lane's bind mount).
        let now = DateTime.UtcNow.AddMinutes(-1.0)

        let stamp =
            DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc)

        File.SetLastWriteTimeUtc(path, stamp)
        settle ()
        let original = ToolchainFileLease.identity path
        let replacement = path + ".new"
        File.WriteAllBytes(replacement, [| 2uy |])
        File.SetLastWriteTimeUtc(replacement, stamp)
        File.Move(replacement, path, true)
        settle ()
        Assert.Equal(stamp, File.GetLastWriteTimeUtc path)
        Assert.NotEqual(original, ToolchainFileLease.identity path)
        Assert.Equal(ContentHash.ofBytes [| 2uy |], ToolchainFileLease.identity path)
        Assert.Equal(2, ToolchainFileLease.hashCount path)

    [<Fact; Trait("Category", "Native")>]
    member _.``an in-place write while no scope holds the file rehashes``() =
        let path = file "in-place.exe" [| 1uy; 1uy |]
        settle ()
        let original = ToolchainFileLease.identity path
        let stamp = File.GetLastWriteTimeUtc path

        do
            use writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None)
            writer.Write([| 7uy; 7uy |], 0, 2)

        // Same size and restored last-write time: only the change time records the write.
        File.SetLastWriteTimeUtc(path, stamp)
        settle ()
        Assert.NotEqual(original, ToolchainFileLease.identity path)
        Assert.Equal(ContentHash.ofBytes [| 7uy; 7uy |], ToolchainFileLease.identity path)
        Assert.Equal(2, ToolchainFileLease.hashCount path)

    [<Fact; Trait("Category", "Native")>]
    member _.``an in-place write that restores every timestamp still rehashes``() =
        // Windows user mode can restore the change time too (SetFileInformationByHandle), so only
        // the file's update sequence number records this write (decision LK1a).
        if OperatingSystem.IsWindows() then
            let path = file "restored.exe" [| 1uy; 1uy; 1uy; 1uy |]
            let old = DateTime.UtcNow.AddHours(-1.0).ToFileTimeUtc()

            let times =
                do
                    use stream =
                        new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)

                    BasicTimes.write
                        stream
                        { BasicTimes.read stream with
                            LastWrite = old
                            Change = old }

                use stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
                BasicTimes.read stream

            settle ()
            Assert.Equal(ContentHash.ofBytes [| 1uy; 1uy; 1uy; 1uy |], ToolchainFileLease.identity path)

            do
                use writer =
                    new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)

                writer.Write([| 9uy; 9uy; 9uy; 9uy |], 0, 4)
                writer.Flush()
                BasicTimes.write writer times

            do
                use reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
                let after = BasicTimes.read reader
                // Size, file ID, last-write and change time are all as they were.
                Assert.Equal(times.LastWrite, after.LastWrite)
                Assert.Equal(times.Change, after.Change)
                Assert.Equal(4L, reader.Length)

            Assert.Equal(ContentHash.ofBytes [| 9uy; 9uy; 9uy; 9uy |], ToolchainFileLease.identity path)
            Assert.Equal(2, ToolchainFileLease.hashCount path)

    [<Fact; Trait("Category", "Native")>]
    member _.``a Windows volume without a change journal gives no tuple``() =
        let facts sequence =
            ToolchainFileLease.windowsTupleOf 7UL 11UL 0UL 4L 100L 200L sequence

        // No USN (FSCTL_READ_FILE_USN_DATA failed) or USN 0 (journal inactive): hash every use.
        Assert.True((facts None).IsNone)
        Assert.True((facts (Some 0L)).IsNone)
        Assert.True((ToolchainFileLease.windowsTupleOf 7UL 0UL 0UL 4L 100L 200L (Some 5L)).IsNone)
        Assert.True((facts (Some 5L)).IsSome)

    [<Fact; Trait("Category", "Native")>]
    member _.``every Windows tuple component alone distinguishes a file``() =
        let tuple volume low high size lastWrite change sequence =
            ToolchainFileLease.windowsTupleOf volume low high size lastWrite change (Some sequence)
            |> Option.get

        let baseline = tuple 7UL 11UL 13UL 4L 100L 200L 300L
        Assert.Equal(baseline, tuple 7UL 11UL 13UL 4L 100L 200L 300L)
        // A replacement with equal size, times and sequence differs by its file ID alone.
        Assert.NotEqual(baseline, tuple 7UL 12UL 13UL 4L 100L 200L 300L)
        Assert.NotEqual(baseline, tuple 7UL 11UL 14UL 4L 100L 200L 300L)
        Assert.NotEqual(baseline, tuple 8UL 11UL 13UL 4L 100L 200L 300L)
        Assert.NotEqual(baseline, tuple 7UL 11UL 13UL 5L 100L 200L 300L)
        Assert.NotEqual(baseline, tuple 7UL 11UL 13UL 4L 101L 200L 300L)
        Assert.NotEqual(baseline, tuple 7UL 11UL 13UL 4L 100L 201L 300L)
        // An in-place write with every timestamp restored differs by its sequence number alone.
        Assert.NotEqual(baseline, tuple 7UL 11UL 13UL 4L 100L 200L 301L)

    [<Fact; Trait("Category", "Native")>]
    member _.``a failed linker lookup is retried and a found one is reused``() =
        let cache =
            Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal)

        let mutable lookups = 0

        let locate result () =
            lookups <- lookups + 1
            result

        Assert.Equal(None, CompilationHost.memoizedLinker cache "/usr/bin" (locate None))

        Assert.Equal(
            Some "/usr/bin/clang",
            CompilationHost.memoizedLinker cache "/usr/bin" (locate (Some "/usr/bin/clang"))
        )

        Assert.Equal(Some "/usr/bin/clang", CompilationHost.memoizedLinker cache "/usr/bin" (locate None))
        Assert.Equal(None, CompilationHost.memoizedLinker cache "/opt/bin" (locate None))
        Assert.Equal(3, lookups)

    // S5-R132: an observation returns the tuple its hash was validated under, from a trusted
    // record or from the reads around its own hashing, so a lease never pairs a tuple read after
    // hashing with the hash of earlier content.
    [<Fact; Trait("Category", "Native")>]
    member _.``an observation returns exactly the tuple its hash was validated under``() =
        let path = file "validated.exe" [| 1uy; 2uy; 3uy |]
        settle ()
        let hash, validated = ToolchainFileLease.validatedIdentity path
        Assert.Equal(ContentHash.ofBytes [| 1uy; 2uy; 3uy |], hash)
        Assert.True(validated.IsSome)
        Assert.Equal(ToolchainFileLease.currentTuple path, validated)

        // A trusted record answers with the tuple it matched.
        let again, recorded = ToolchainFileLease.validatedIdentity path
        Assert.Equal(hash, again)
        Assert.Equal(validated, recorded)
        Assert.Equal(1, ToolchainFileLease.hashCount path)

        // After an in-place write the new hash comes with the new tuple, never the old one.
        File.WriteAllBytes(path, [| 4uy |])
        let written, rewritten = ToolchainFileLease.validatedIdentity path
        Assert.Equal(ContentHash.ofBytes [| 4uy |], written)
        Assert.True(rewritten.IsSome)
        Assert.Equal(ToolchainFileLease.currentTuple path, rewritten)
        Assert.NotEqual(validated, rewritten)

    [<Fact; Trait("Category", "Native")>]
    member _.``a write inside the racy window of its hashing is never trusted``() =
        let path = file "racy.exe" [| 1uy |]
        Assert.Equal(ContentHash.ofBytes [| 1uy |], ToolchainFileLease.identity path)
        Assert.Equal(ContentHash.ofBytes [| 1uy |], ToolchainFileLease.identity path)
        // A fresh file is hashed on every use until it is older than the window.
        Assert.Equal(2, ToolchainFileLease.hashCount path)

    [<Fact; Trait("Category", "Native")>]
    member _.``a link scope holds read-share handles until it ends``() =
        if OperatingSystem.IsWindows() then
            let path = file "held.exe" [| 1uy |]
            settle ()

            do
                use scope = ToolchainFileLease.hold ()
                Assert.Equal(ContentHash.ofBytes [| 1uy |], scope.Identity path)
                Assert.Equal(ContentHash.ofBytes [| 1uy |], scope.Identity path)
                Assert.Equal(1, ToolchainFileLease.hashCount path)
                // Readers, including the linker, still open the file.
                Assert.Equal<byte array>([| 1uy |], File.ReadAllBytes path)

                Assert.Throws<IOException>(fun () -> File.WriteAllBytes(path, [| 2uy |]))
                |> ignore

                Assert.Throws<IOException>(fun () -> File.Delete path) |> ignore
                Assert.Throws<IOException>(fun () -> File.Move(path, path + ".moved")) |> ignore

            File.WriteAllBytes(path, [| 2uy |])
            Assert.Equal(ContentHash.ofBytes [| 2uy |], ToolchainFileLease.identity path)

    // A long-lived compile host links many output directories: only toolchain and SDK records
    // outlive a link scope (ruling R46).
    [<Fact; Trait("Category", "Native")>]
    member _.``a link scope keeps only the records of the files it retains``() =
        let toolchain = file "retained.lib" [| 1uy |]
        let output = file "transient.obj" [| 2uy |]
        settle ()

        do
            use scope = ToolchainFileLease.hold ()
            scope.Identity toolchain |> ignore
            scope.Identity output |> ignore
            scope.Retain [ toolchain ]
            Assert.Equal(1, ToolchainFileLease.hashCount output)

        Assert.Equal(1, ToolchainFileLease.hashCount toolchain)
        Assert.Equal(0, ToolchainFileLease.hashCount output)
        Assert.Equal(ContentHash.ofBytes [| 2uy |], ToolchainFileLease.identity output)
        Assert.Equal(1, ToolchainFileLease.hashCount output)

    [<Fact; Trait("Category", "Native")>]
    member _.``a disposed scope refuses observation and keeps no handle``() =
        let path = file "disposed.exe" [| 1uy |]
        let scope = ToolchainFileLease.hold ()
        scope.Identity path |> ignore
        (scope :> IDisposable).Dispose()
        File.WriteAllBytes(path, [| 2uy |])

        Assert.Throws<ObjectDisposedException>(fun () -> scope.Identity path |> ignore)
        |> ignore

        File.Delete path

    [<Fact; Trait("Category", "Native")>]
    member _.``failed observations never record or lend an identity``() =
        let path = file "failure.exe" [| 1uy |]
        let missing = Path.Combine(Path.GetDirectoryName path, "missing.exe")

        Assert.ThrowsAny<IOException>(fun () -> ToolchainFileLease.identity missing |> ignore)
        |> ignore

        if OperatingSystem.IsWindows() then
            use writer = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)

            Assert.Throws<IOException>(fun () -> ToolchainFileLease.identity path |> ignore)
            |> ignore

        Assert.Equal(0, ToolchainFileLease.hashCount path)
        Assert.Equal(ContentHash.ofBytes [| 1uy |], ToolchainFileLease.identity path)

    [<Fact; Trait("Category", "Native")>]
    member _.``a retargeted directory junction rehashes the selected file``() =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "lease-junction"
            let first = Path.Combine(root, "first")
            let second = Path.Combine(root, "second")
            let junction = Path.Combine(root, "selected")

            for directory, value in [ first, 1uy; second, 2uy ] do
                Directory.CreateDirectory directory |> ignore
                File.WriteAllBytes(Path.Combine(directory, "lld-link.exe"), [| value |])

            let pointTo directory =
                let start = ProcessStartInfo("cmd.exe")

                for argument in [ "/c"; "mklink"; "/J"; junction; directory ] do
                    start.ArgumentList.Add argument

                Assert.Equal(0, (ChildProcess.run (BuildRequest.ofProcess ()) start).ExitCode)

            settle ()
            pointTo first

            try
                let selected = Path.Combine(junction, "lld-link.exe")
                let original = ToolchainFileLease.identity selected
                Directory.Delete junction
                pointTo second
                Assert.NotEqual(original, ToolchainFileLease.identity selected)
                Assert.Equal(ContentHash.ofBytes [| 2uy |], ToolchainFileLease.identity selected)
                Assert.Equal(2, ToolchainFileLease.hashCount selected)
            finally
                Directory.Delete junction

    [<Fact; Trait("Category", "Native")>]
    member _.``an alternate data stream never substitutes its file's record``() =
        if OperatingSystem.IsWindows() then
            let path = file "stream.exe" [| 1uy |]
            let alternate = path + ":other"
            File.WriteAllBytes(alternate, [| 2uy |])
            settle ()
            Assert.Equal(ContentHash.ofBytes [| 1uy |], ToolchainFileLease.identity path)
            Assert.Equal(ContentHash.ofBytes [| 2uy |], ToolchainFileLease.identity alternate)
            Assert.Equal(ContentHash.ofBytes [| 2uy |], ToolchainFileLease.identity alternate)
            // A stream path has no tuple and is hashed on every use.
            Assert.Equal(2, ToolchainFileLease.hashCount alternate)

    [<Fact; Trait("Category", "Native")>]
    member _.``link verification rehashes a same-length linker replacement``() =
        let root = Helpers.testArtifactRoot "lease-link-plan"
        let linker = Path.Combine(root, "clang")
        let objectPath = Path.Combine(root, "main.o")
        File.WriteAllBytes(linker, [| 1uy |])
        File.WriteAllBytes(objectPath, [| 0uy |])
        settle ()
        let observed = CompilationHost.toolchainObservation linker
        let stamp = File.GetLastWriteTimeUtc linker

        let plan =
            CompilationHost.createLinkPlanManyWithNativeAccounted
                ToolchainFileLease.identity
                None
                (Some observed)
                (Target.resolve "x86_64-unknown-linux-gnu" |> Helpers.get)
                linker
                [ objectPath ]
                (Path.Combine(root, "main"))
                []
                []
                { Payloads = [] }
            |> Helpers.get

        Assert.True(CompilationHost.verifyLinkPlan plan |> Result.isOk)
        Assert.Equal(1, ToolchainFileLease.hashCount linker)
        File.WriteAllBytes(linker, [| 2uy |])
        File.SetLastWriteTimeUtc(linker, stamp)
        settle ()
        Assert.Equal(Some(ContentHash.ofBytes [| 1uy |]), plan.LinkerIdentity)
        Assert.Equal(Error "LNK012 linker identity changed", CompilationHost.verifyLinkPlan plan |> Result.map ignore)
        File.WriteAllBytes(linker, [| 1uy |])
        Assert.True(CompilationHost.verifyLinkPlan plan |> Result.isOk)
