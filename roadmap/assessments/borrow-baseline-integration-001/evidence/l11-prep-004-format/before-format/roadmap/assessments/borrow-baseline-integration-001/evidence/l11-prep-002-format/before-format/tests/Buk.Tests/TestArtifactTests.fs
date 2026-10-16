// What this file is:
// Tests for the shared test-artifact lifetime helpers. `TestArtifactTests` is one xUnit collection.
// What it does:
// Checks the retention setting parser, the stale-root prune (including links it must not follow and
// entries it cannot delete), that the prune runs at most once per process, and
// Helpers.withArtifactRoot deletion on success and retention on failure.
// Why and how:
// Every native suite writes its packages through these helpers, so a prune that followed a link or
// deleted a fresh root could destroy data or break parallel tests. The cases build small trees in
// their own artifact root; links are directory junctions on Windows and symlinks elsewhere, both of
// which report FileAttributes.ReparsePoint.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Xunit

[<Trait("Category", "Architecture")>]
[<Trait("Slice", "architecture")>]
type TestArtifactTests() =
    static let createDirectoryLink (link: string) (target: string) =
        if OperatingSystem.IsWindows() then
            let start =
                ProcessStartInfo("cmd.exe", UseShellExecute = false, RedirectStandardOutput = true)

            for argument in [ "/c"; "mklink"; "/J"; link; target ] do
                start.ArgumentList.Add argument

            use child = Process.Start start
            child.StandardOutput.ReadToEnd() |> ignore
            child.WaitForExit()
            Assert.Equal(0, child.ExitCode)
        else
            Directory.CreateSymbolicLink(link, target) |> ignore

        Assert.True(DirectoryInfo(link).Attributes.HasFlag FileAttributes.ReparsePoint)

    [<Theory>]
    [<InlineData(null, 24)>]
    [<InlineData("", 24)>]
    [<InlineData("48", 48)>]
    [<InlineData(" 1 ", 1)>]
    [<InlineData("0", 0)>]
    [<InlineData("-3", 0)>]
    [<InlineData("1.5", 0)>]
    [<InlineData("day", 0)>]
    member _.``artifact retention defaults to one day and disables on zero or malformed settings``
        (setting: string, expected: int)
        =
        let parsed = Helpers.parseRetentionHours setting
        Assert.Equal((if expected = 0 then None else Some expected), parsed)

    [<Fact>]
    member _.``artifact prune removes only stale direct children and never follows links``() =
        Helpers.withArtifactRoot "artifact-prune" (fun root ->
            let parent = Path.Combine(root, "parent")
            let outsideTop = Path.Combine(root, "outside-top")
            let outsideNested = Path.Combine(root, "outside-nested")

            for directory in [ outsideTop; outsideNested ] do
                Directory.CreateDirectory directory |> ignore
                File.WriteAllText(Path.Combine(directory, "keep.txt"), "keep")

            let stale = Path.Combine(parent, "stale")
            Directory.CreateDirectory(Path.Combine(stale, "nested")) |> ignore
            File.WriteAllText(Path.Combine(stale, "nested", "output.obj"), "stale")
            File.SetAttributes(Path.Combine(stale, "nested", "output.obj"), FileAttributes.ReadOnly)
            createDirectoryLink (Path.Combine(stale, "nested-link")) outsideNested

            let topLink = Path.Combine(parent, "top-link")
            createDirectoryLink topLink outsideTop

            // `now` is two days ahead, so the untouched children look stale; the fresh child
            // is stamped at `now` and must survive a 24-hour window.
            let now = DateTime.UtcNow.AddHours 48.0
            let fresh = Path.Combine(parent, "fresh")
            Directory.CreateDirectory fresh |> ignore
            File.WriteAllText(Path.Combine(fresh, "output.obj"), "fresh")
            Directory.SetLastWriteTimeUtc(fresh, now)

            Helpers.pruneArtifactsOlderThan parent 24 now

            Assert.False(Directory.Exists stale)
            Assert.True(File.Exists(Path.Combine(fresh, "output.obj")))
            Assert.True(Directory.Exists topLink)
            Assert.Equal("keep", File.ReadAllText(Path.Combine(outsideTop, "keep.txt")))
            Assert.Equal("keep", File.ReadAllText(Path.Combine(outsideNested, "keep.txt")))

            // A disabled window and a missing parent are both no-ops.
            Helpers.pruneArtifactsOlderThan parent Int32.MaxValue now
            Helpers.pruneArtifactsOlderThan (Path.Combine(root, "missing")) 24 now
            Assert.True(Directory.Exists fresh))

    [<Fact>]
    member _.``artifact prune never throws on an entry it cannot delete``() =
        Helpers.withArtifactRoot "artifact-prune-locked" (fun root ->
            let parent = Path.Combine(root, "parent")
            let blocked = Path.Combine(parent, "blocked")
            let nested = Path.Combine(blocked, "nested")
            let sibling = Path.Combine(parent, "sibling")
            Directory.CreateDirectory nested |> ignore
            Directory.CreateDirectory sibling |> ignore
            let held = Path.Combine(nested, "held.obj")
            File.WriteAllText(held, "held")
            File.WriteAllText(Path.Combine(sibling, "output.obj"), "stale")
            let now = DateTime.UtcNow.AddHours 48.0

            // Windows refuses to delete a file open without delete sharing (IOException); other
            // hosts refuse to enumerate a directory without permissions (UnauthorizedAccessException).
            // Either way the prune must skip the entry, keep going and return normally.
            // Root (for example the Linux lane container) bypasses Unix permissions, so the
            // permission-based blocker cannot block there; the prune then removes everything,
            // which still proves it returns normally.
            let isRoot = not (OperatingSystem.IsWindows()) && Environment.UserName = "root"

            if OperatingSystem.IsWindows() then
                use _handle = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None)
                Helpers.pruneArtifactsOlderThan parent 24 now
                Assert.True(File.Exists held)
            elif isRoot then
                Helpers.pruneArtifactsOlderThan parent 24 now
            else
                File.SetUnixFileMode(nested, UnixFileMode.None)

                try
                    Helpers.pruneArtifactsOlderThan parent 24 now
                finally
                    if Directory.Exists nested then
                        File.SetUnixFileMode(
                            nested,
                            UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
                        )

            Assert.False(Directory.Exists sibling)

            // Once the entry is released, a later prune removes the rest of the stale child.
            Helpers.pruneArtifactsOlderThan parent 24 now
            Assert.False(Directory.Exists blocked))

    [<Fact>]
    member _.``the stale-root prune runs at most once per process``() =
        // testArtifactRoot forces the one lazy prune before it creates a root, so whichever test
        // creates this process's first root runs it. Afterwards no root this process creates may be
        // treated as stale, however old it looks, even when many roots are created concurrently.
        let first = Helpers.testArtifactRoot "artifact-prune-once"

        try
            Directory.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddDays -30.0)

            let later =
                Array.Parallel.init 8 (fun index -> Helpers.testArtifactRoot $"artifact-prune-once-{index}")

            for root in later do
                Directory.Delete(root, true)

            Assert.True(Directory.Exists first)
        finally
            Directory.Delete(first, true)

    [<Fact>]
    member _.``withArtifactRoot deletes its root after success and keeps it after an exception``() =
        let keep = Environment.GetEnvironmentVariable "BUK_KEEP_TEST_ARTIFACTS" = "1"

        let succeeded =
            Helpers.withArtifactRoot "artifact-success" (fun root ->
                Directory.CreateDirectory(Path.Combine(root, "out")) |> ignore
                File.WriteAllText(Path.Combine(root, "out", "program.exe"), "binary")
                root)

        Assert.Equal(keep, Directory.Exists succeeded)

        let failed = ref ""

        let error =
            Assert.Throws<InvalidOperationException>(fun () ->
                Helpers.withArtifactRoot "artifact-failure" (fun root ->
                    failed.Value <- root
                    File.WriteAllText(Path.Combine(root, "diagnostic.txt"), "kept")
                    raise (InvalidOperationException "body failed"))
                |> ignore)

        Assert.Equal("body failed", error.Message)
        Assert.Equal("kept", File.ReadAllText(Path.Combine(failed.Value, "diagnostic.txt")))
        Directory.Delete(failed.Value, true)
