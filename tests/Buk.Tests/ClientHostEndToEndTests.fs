namespace Buk.Tests

// What this file is:
// End-to-end tests of the compile client and the compile host together (PERF-PRODUCTS-001
// integration, HOST1, decision R5, ruling R36). `ClientHostEndToEndTests` is one xUnit class.
// What it does:
// Checks that `bukc` and `bukc-host` name the same pipe for the harness's real image; builds bsum
// and three corpus cases through the real client against a real host on that pipe and compares
// stdout, stderr, the exit code and every output with the client's one-shot route (BUK_HOST=0);
// kills the host in the middle of a request and checks that the client falls back to one-shot
// with the same result; and checks that every compiler a test spawns uses the test process's
// private store, never the user's (R36).
// Why and how:
// The member tests prove each side alone (CompilerClientTests drive a fake host, CompileHostTests
// a fake client); only the combined tree has both. A served request is observed through the
// host's processor time, which an idle host does not spend, so a silent one-shot fallback cannot
// pass for a served build. The class's tests run sequentially (one xUnit class), because each
// owns the image's one pipe while its host runs; every host is killed when its test ends.
// `.bki` archives compare without their per-process signing fields; caches stay private.

open System
open System.Diagnostics
open System.IO
open System.Threading.Tasks
open Buk.Client
open Buk.Compiler
open Xunit

module private EndToEnd =
    type Outcome =
        { ExitCode: int
          Stdout: byte array
          Stderr: byte array }

    /// A started process whose output pipes are drained from the start.
    type Running(child: Process) =
        let output = new MemoryStream()
        let error = new MemoryStream()
        let copyOutput: Task = child.StandardOutput.BaseStream.CopyToAsync output
        let copyError: Task = child.StandardError.BaseStream.CopyToAsync error

        member _.Process = child

        /// Processor time the process has spent so far.
        member _.ProcessorTime =
            child.Refresh()
            child.TotalProcessorTime

        member _.Finish() =
            child.WaitForExit()
            copyOutput.Wait()
            copyError.Wait()

            { ExitCode = child.ExitCode
              Stdout = output.ToArray()
              Stderr = error.ToArray() }

        interface IDisposable with
            member _.Dispose() =
                try
                    if not child.HasExited then
                        child.Kill true
                        child.WaitForExit()
                with
                | :? InvalidOperationException
                | :? ComponentModel.Win32Exception -> ()

                child.Dispose()
                output.Dispose()
                error.Dispose()

    let start (file: string) (directory: string) (arguments: string list) (settings: (string * string) list) =
        let info =
            ProcessStartInfo(
                file,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = directory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        arguments |> List.iter info.ArgumentList.Add

        for name, value in settings do
            info.Environment[name] <- value

        let child = Process.Start info
        child.StandardInput.Close()
        new Running(child)

    /// The harness image: its directory, bukc-host and the client beside it.
    let image () =
        let host = Helpers.compilerPath ()
        let directory = Path.GetDirectoryName host

        let client =
            Path.Combine(directory, (if OperatingSystem.IsWindows() then "bukc.exe" else "bukc"))

        if not (File.Exists client) then
            invalidOp $"the compiler image has no client beside {host}; run tests through the harness"

        directory, host, client

    /// A private store and key directory under `root`.
    let store (root: string) (label: string) =
        let cache = Path.Combine(root, "cache-" + label)
        [ "BUK_CACHE_DIR", cache; "BUK_CACHE_KEY_DIR", Path.Combine(cache, "key") ]

    let private pipeExists (name: string) =
        if OperatingSystem.IsWindows() then
            File.Exists(@"\\.\pipe\" + name)
        else
            File.Exists(Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + name))

    /// A real `bukc-host host` serving the image's own pipe, started once its pipe exists.
    let host (root: string) =
        let directory, hostPath, _ = image ()
        let pipe = CompileHostProtocol.pipeName directory

        if pipeExists pipe then
            invalidOp $"a compile host already serves {pipe}"

        let running =
            start hostPath root [ "host"; "--idle-timeout"; "300" ] (store root "host-process")

        let deadline = DateTime.UtcNow.AddSeconds 30.0

        while not (pipeExists pipe)
              && not running.Process.HasExited
              && DateTime.UtcNow < deadline do
            Threading.Thread.Sleep 50

        if not (pipeExists pipe) then
            (running :> IDisposable).Dispose()
            failwith $"the compile host did not open {pipe}"

        running

    /// The result and outputs of one client build of `manifest` into `package`/out, which is
    /// read and removed afterwards (both routes write the same directory).
    let outputs (package: string) =
        let out = Path.Combine(package, "out")

        let files =
            if Directory.Exists out then
                Directory.GetFiles out
                |> Array.sort
                |> Array.map (fun path ->
                    let bytes = File.ReadAllBytes path

                    Path.GetFileName path,
                    (if Path.GetExtension path = ".bki" then
                         ClientFixture.unsignedBundle bytes
                     else
                         bytes))
            else
                [||]

        if Directory.Exists out then
            Directory.Delete(out, true)

        files

    let buildArguments manifest = [ "build"; manifest; "--out"; "out" ]

    /// The case's manifest: a tracked dogfood copy (granted) or a corpus file as a package.
    let manifestOf (case: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        if case.StartsWith("dogfood/", StringComparison.Ordinal) then
            let manifest = TrackedPackages.copy repository case

            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

            manifest
        else
            let source = File.ReadAllText(Path.Combine(repository, "tests", "corpus", case))
            Path.Combine(Helpers.tempNamedSourcePackage "test" source, "buk.toml")

    let equal (left: Outcome, leftFiles: (string * byte array) array) (right: Outcome, rightFiles) =
        Assert.Equal(left.ExitCode, right.ExitCode)
        Assert.Equal<byte array>(left.Stdout, right.Stdout)
        Assert.Equal<byte array>(left.Stderr, right.Stderr)
        Assert.Equal(Array.length leftFiles, Array.length rightFiles)

        for (leftName, leftBytes), (rightName, rightBytes) in Array.zip leftFiles rightFiles do
            Assert.Equal(leftName, rightName)
            Assert.Equal<byte array>(leftBytes, rightBytes)

open EndToEnd

// The scenarios start real hosts on the image pipe and kill them; the Linux lane is not part of
// this sprint's evidence (ruling R52), so elsewhere they are reported as skipped.
type WindowsEndToEndFactAttribute() as this =
    inherit FactAttribute()

    do
        if not (OperatingSystem.IsWindows()) then
            this.Skip <- "Windows-only scenario: Linux client and host run in the Linux lane (ruling R52)"

[<Trait("Slice", "client"); Trait("Category", "ClientHost")>]
type ClientHostEndToEndTests() =

    // Decision R5: one formula on both sides of the pipe, here over the real image.
    [<Fact>]
    member _.``the client and the host name the same pipe for the real image``() =
        let directory, _, _ = image ()
        let name = PipeIdentity.pipeName directory
        Assert.Equal(CompileHostProtocol.pipeName directory, name)
        Assert.StartsWith("buk-", name)

    // HOST1: one route. Each case builds once through a real host and once one-shot, both
    // through the real client, with equal bytes everywhere; the host spends processor time on
    // every served build.
    [<WindowsEndToEndFact; Trait("Category", "Native")>]
    member _.``client builds served by a real host equal the one-shot route``() =
        let root = Helpers.testArtifactRoot "client-host-parity"
        let _, _, client = image ()
        use running = host root

        for case in
            [ "dogfood/bsum"
              "run/basic-exit.buk"
              "run/callable-helper-dispatch.buk"
              "fail/borrow-structure-array-overlap.buk" ] do
            let manifest = manifestOf case
            let package = Path.GetDirectoryName manifest
            let before = running.ProcessorTime

            let served =
                using (start client package (buildArguments manifest) (store package "served")) _.Finish()

            let spent = running.ProcessorTime - before
            let servedFiles = outputs package

            let oneShot =
                using
                    (start client package (buildArguments manifest) (store package "one-shot" @ [ "BUK_HOST", "0" ]))
                    _.Finish()

            let oneShotFiles = outputs package
            Assert.True(spent > TimeSpan.FromMilliseconds 30.0, $"{case}: the host spent {spent} serving it")
            Assert.False(running.Process.HasExited, $"{case}: the host exited")
            equal (oneShot, oneShotFiles) (served, servedFiles)

    // A host that dies inside a request: the client discards what it buffered and runs the same
    // arguments one-shot, so the caller sees exactly the one-shot result.
    [<WindowsEndToEndFact; Trait("Category", "Native")>]
    member _.``the client falls back to one-shot when the host is killed mid-request``() =
        let root = Helpers.testArtifactRoot "client-host-kill"
        let _, _, client = image ()
        let manifest = manifestOf "dogfood/bsum"
        let package = Path.GetDirectoryName manifest

        let reference =
            using
                (start client package (buildArguments manifest) (store package "reference" @ [ "BUK_HOST", "0" ]))
                _.Finish()

        let referenceFiles = outputs package
        Assert.Equal(0, reference.ExitCode)

        use running = host root
        let idle = running.ProcessorTime

        // A cold private store: the served build compiles Std, so the host is busy for seconds.
        use build = start client package (buildArguments manifest) (store package "killed")

        let deadline = DateTime.UtcNow.AddSeconds 60.0

        while running.ProcessorTime - idle < TimeSpan.FromMilliseconds 300.0
              && not build.Process.HasExited
              && DateTime.UtcNow < deadline do
            Threading.Thread.Sleep 20

        Assert.False(build.Process.HasExited, "the build ended before the host was killed")
        (running :> IDisposable).Dispose()
        let fallback = build.Finish()
        equal (reference, referenceFiles) (fallback, outputs package)

    // Ruling R36: a test-spawned compiler inherits the test process's private store, so tests
    // never publish into or evict from the user's store.
    [<Fact; Trait("Category", "Native")>]
    member _.``a test-spawned compiler publishes into the test process's private store``() =
        let host = Helpers.compilerPath ()
        let cache = Environment.GetEnvironmentVariable "BUK_CACHE_DIR"
        let keys = Environment.GetEnvironmentVariable "BUK_CACHE_KEY_DIR"

        let artifacts =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, ".buk", "test-artifacts")

        for directory in [ cache; keys ] do
            Assert.False(String.IsNullOrEmpty directory)
            Assert.StartsWith(artifacts + string Path.DirectorySeparatorChar, directory)

        let package = Helpers.tempPackage 42
        let entries = LibraryArtifactStore.entriesDirectory cache

        let count () =
            if Directory.Exists entries then
                Directory.GetFiles(entries, "*.entry").Length
            else
                0

        let before = count ()

        let built =
            using (start host package [ "build"; Path.Combine(package, "buk.toml"); "--out"; "out" ] []) _.Finish()

        Assert.Equal(0, built.ExitCode)
        Assert.True(count () > before, "the spawned compiler published nothing into the private store")
