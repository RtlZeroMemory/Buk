// What this file is:
// Tests for the shared test-artifact lifetime helpers. `TestArtifactTests` is one xUnit collection.
// What it does:
// Checks the retention setting parser, the stale-root prune (including links it must not follow)
// and Helpers.withArtifactRoot deletion on success and retention on failure.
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
