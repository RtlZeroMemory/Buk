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
open System.Threading
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Xunit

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

                Assert.Equal(0, (ChildProcess.run start).ExitCode)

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
