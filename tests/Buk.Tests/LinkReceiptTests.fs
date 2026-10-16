// What this file is:
// Completed-link receipt tests (PERF-PRODUCTS-001 T2.5, decision XR1). `LinkReceiptTests` is one xUnit class.
// What it does:
// Drives the real bukc host in separate processes against a private store and key directory per
// test and checks that an unchanged build reuses its completed link (no verification, no linker
// process) while a missing or changed executable or payload, a replaced linker, a revoked grant, a
// substituted dependency entry, a corrupted receipt and a changed linker environment each take the
// ordinary route; LINK and _LINK_ never reach the linker; a concurrent build of the same output waits
// for the receipt holder; concurrent processes keep the store index exact. Unit rows pin
// `LinkPlan.closed` and each "current" identity field of the receipt key.
// Why and how:
// A receipt certifies outputs only: dependency admission and authority brackets run before it, and
// every reuse must leave exactly the bytes a fresh link leaves. `bukc build --report` reports the
// link spans and the receipt counters; the executable runs separately as the runtime oracle.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

module internal LinkReceiptFixture =
    let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    let baseSource value =
        $"module Receipt.Base; export func Base(): i32 {{ return {value}; }}"

    // receipt-app -> receipt-base; Main returns Base() + 2.
    let create () =
        let root = Helpers.testArtifactRoot "link-receipt"
        write root "base/buk.toml" "[package]\nname = \"receipt-base\"\nkind = \"library\"\nroot = \"src\"\n"
        write root "base/src/base.buk" (baseSource 40)

        write
            root
            "app/buk.toml"
            "[package]\nname = \"receipt-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nbase = { path = \"../base\" }\n"

        write
            root
            "app/src/main.buk"
            "module Main; import Receipt.Base.{Base}; export func Main(): i32 { return Base() + 2; }"

        root

    // The existing receipt payload fixture is reused, with identical manifest and bytes.
    let createPayload () =
        let root = Helpers.testArtifactRoot "link-receipt-payload"
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        write
            root
            "app/buk.toml"
            ("[package]\nname = \"receipt-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
             + $"[native.api.targets.\"{target.Triple}\"]\norder = [{{ input = \"api\" }}]\n"
             + "runtime = [{ id = \"payload\", path = \"vendor/payload.dat\", destination = \"payload.dat\", loader = \"input.dll\" }]\n"
             + $"[native.api.targets.\"{target.Triple}\".inputs.api]\nkind = \"import-library\"\npath = \"vendor/input.lib\"\n"
             + "deployment = \"packaged\"\nloader = \"input.dll\"\nruntime = \"payload\"\n")

        write root "app/src/main.buk" "module Main; export func Main(): i32 { return 42; }"
        write root "app/vendor/payload.dat" "payload v1"

        // The packaged import library is a copy of the SDK's kernel32.lib; nothing is
        // imported from it, and its runtime payload is copied beside the executable.
        File.Copy(
            CompilationHost.systemLibraryPaths ()
            |> List.find (fun path -> path.EndsWith("kernel32.lib", StringComparison.OrdinalIgnoreCase)),
            Path.Combine(root, "app", "vendor", "input.lib")
        )

        root

    let addSdkOccurrences root =
        File.AppendAllText(
            Path.Combine(root, "app", "buk.toml"),
            $"\n[native.system.targets.\"{Helpers.target.Triple}\"]\norder = [{{ input = \"sdk\" }}, {{ input = \"sdk\" }}, {{ input = \"sdk\" }}]\n[native.system.targets.\"{Helpers.target.Triple}\".inputs.sdk]\nkind = \"system-library\"\nname = \"user32.lib\"\n"
        )

    // A real static archive (clang + llvm-lib) used once in a group and once whole-archive, so
    // the observation projects both group/whole-archive kinds; its one function is unreferenced.
    let addArchiveOccurrences root =
        NativeSupport.compileWindowsProbe
            Helpers.target.Triple
            (Path.Combine(root, "app", "vendor"))
            "int receipt_archive_probe(void) { return 7; }
"
        |> ignore

        File.AppendAllText(
            Path.Combine(root, "app", "buk.toml"),
            $"
[native.archive.targets.\"{Helpers.target.Triple}\"]
order = [{{ group = [\"archive\"] }}, {{ whole_archive = \"archive\" }}]
[native.archive.targets.\"{Helpers.target.Triple}\".inputs.archive]
kind = \"static-archive\"
path = \"vendor/probe.lib\"
"
        )

    let manifest root = Path.Combine(root, "app", "buk.toml")

    type Environment =
        { Cache: string
          Keys: string
          WorkingDirectory: string
          Settings: (string * string) list }

    let environment root =
        let cache = Path.Combine(root, "cache")
        let keys = Path.Combine(root, "keys")

        { Cache = cache
          Keys = keys
          WorkingDirectory = Path.GetTempPath()
          Settings = [ "BUK_CACHE_DIR", cache; "BUK_CACHE_KEY_DIR", keys ] }

    let store (environment: Environment) =
        let key =
            LibraryCacheKey.obtainIn environment.Keys
            |> Result.mapError _.Message
            |> Helpers.get

        LibraryArtifactStore.open'
            (LibraryArtifactStore.entriesDirectory environment.Cache)
            key
            LibraryArtifactStore.defaultMaxBytes

    /// A CLI request (UserStore) whose persistent store is this environment's, so an in-process
    /// build uses the store `store` opens.
    let storeRequest (environment: Environment) (cancellation: CancellationToken) =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        variables.Remove "BUK_CACHE_MAX_BYTES" |> ignore

        for name, value in environment.Settings do
            variables[name] <- value

        { request with
            Environment =
                BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                |> Helpers.get
            Cancellation = cancellation
            UserStore = true }

    let files (environment: Environment) pattern =
        let directory = LibraryArtifactStore.entriesDirectory environment.Cache

        if Directory.Exists directory then
            Directory.GetFiles(directory, pattern) |> Array.sort
        else
            [||]

    let receipts environment = files environment "link-*.entry"

    let libraries environment =
        files environment "*.entry"
        |> Array.filter (fun path -> Path.GetFileNameWithoutExtension(path).Length = 64)

    let bukc (environment: Environment) (arguments: string list) =
        let start =
            ProcessStartInfo(
                Helpers.compilerPath (),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = environment.WorkingDirectory
            )

        arguments |> List.iter start.ArgumentList.Add

        for name, value in environment.Settings do
            start.Environment[name] <- value

        use child = Process.Start start
        child.StandardInput.Close()
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()
        child.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult()

    type Sample =
        { Spans: Map<string, int64>
          Counters: Map<string, int64>
          ExitCode: int
          Executable: string
          Bytes: byte array }

    let executableIn (output: string) =
        Directory.GetFiles(
            output,
            (if OperatingSystem.IsWindows() then
                 "*.exe"
             else
                 "receipt-app*")
        )
        |> Array.exactlyOne

    let run (executable: string) =
        let start =
            ProcessStartInfo(executable, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true)

        use child = Process.Start start
        child.StandardInput.Close()
        child.WaitForExit()
        child.ExitCode

    /// One `bukc build --report` into output; fails the test when the build fails.
    let build environment manifest (output: string) =
        let report =
            Path.Combine(output + "-report", Guid.NewGuid().ToString("N") + ".json")

        let exitCode, _, error =
            bukc environment [ "build"; manifest; "--out"; output; "--report"; report ]

        Assert.True((exitCode = 0), $"bukc build failed ({exitCode}): {error}")
        use document = JsonDocument.Parse(File.ReadAllText report)
        let json = document.RootElement

        let named (property: string) (value: string) =
            json.GetProperty(property).EnumerateArray()
            |> Seq.map (fun item -> item.GetProperty("name").GetString(), item.GetProperty(value).GetInt64())
            |> Map.ofSeq

        let executable = executableIn output

        { Spans = named "phases" "callCount"
          Counters = named "counters" "value"
          ExitCode = run executable
          Executable = executable
          Bytes = File.ReadAllBytes executable }

    let span name (sample: Sample) =
        sample.Spans |> Map.tryFind name |> Option.defaultValue 0L

    let counter name (sample: Sample) =
        sample.Counters |> Map.tryFind name |> Option.defaultValue 0L

    /// The ordinary route ran: plan verification, one linker process and a fresh receipt.
    let linked (sample: Sample) =
        Assert.Equal(1L, span "link-verify" sample)
        Assert.Equal(1L, span "link-execute" sample)
        Assert.Equal(0L, counter "link-store-hit" sample)
        Assert.Equal(1L, span "link-store-publish" sample)

    /// The completed link was reused: no verification, no linker process, nothing published.
    let reused (sample: Sample) =
        Assert.Equal(1L, counter "link-store-hit" sample)
        Assert.Equal(0L, span "link-verify" sample)
        Assert.Equal(0L, span "link-execute" sample)
        Assert.Equal(0L, span "link-store-publish" sample)

    let flip (path: string) offset =
        let bytes = File.ReadAllBytes path
        bytes[offset] <- bytes[offset] ^^^ 0x5Auy
        File.WriteAllBytes(path, bytes)

// A synthetic closed plan for the receipt key's unit rows; no file is read.
module private LinkReceiptUnits =
    let hash (text: string) = ContentHash.ofString text

    let file name = Path.Combine(Path.GetTempPath(), name)

    let plan triple arguments : LinkPlan =
        { Target =
            { Triple = triple
              DataLayout = "layout"
              LinkerKind = "lld-link" }
          LinkerPath = file "lld-link.exe"
          LinkerIdentity = Some(hash "linker")
          ObjectPaths = [ file "app.obj" ]
          OutputPath = file "app.exe"
          EntrySymbol = "mainCRTStartup"
          NativeInputs =
            [ { Dependency = "app"
                Id = "api"
                Kind = ImportLibrary
                Path = Some(file "input.lib")
                SdkName = None
                Identity = hash "input" } ]
          NativeOrder = [ NativeInput "api" ]
          Runtime =
            { Payloads =
                [ { Id = "payload"
                    SourcePath = file "payload.dat"
                    Destination = "payload.dat"
                    Loader = "input.dll"
                    Identity = hash "payload" } ] }
          SystemLibraryPaths = []
          SystemLibraryHashes = []
          SdkLibraries = []
          Arguments = arguments
          Closed = true }

    // The lease reader at plan time: every recorded file still has its recorded identity.
    let recorded path =
        if path = file "lld-link.exe" then hash "linker"
        elif path = file "input.lib" then hash "input"
        elif path = file "payload.dat" then hash "payload"
        else failwithf "unexpected identity request for %s" path

    let key identity (plan: LinkPlan) start =
        NativeBuild.linkReceiptKey identity (hash "executable") plan [ file "app.obj", [| 1uy |] ] start

open LinkReceiptFixture

[<Trait("Slice", "native"); Trait("Category", "LinkReceipt")>]
type LinkReceiptTests() =

    [<Fact; Trait("Category", "Native")>]
    member _.``an unchanged build reuses its completed link and leaves identical outputs``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")
            let cold = build environment manifest output
            linked cold
            Assert.Equal(1L, counter "link-store-miss" cold)
            Assert.Equal(42, cold.ExitCode)
            Assert.Single(receipts environment) |> ignore
            let lastWrite = File.GetLastWriteTimeUtc cold.Executable

            let outputs () =
                Directory.GetFiles(output)
                |> Array.sort
                |> Array.map (fun path -> path, File.ReadAllBytes path)

            let before = outputs ()

            let unchanged = build environment manifest output
            reused unchanged
            Assert.Equal(1L, span "executable-store-hit" unchanged)
            Assert.Equal(42, unchanged.ExitCode)
            Assert.Equal<byte>(cold.Bytes, unchanged.Bytes)
            Assert.Equal(lastWrite, File.GetLastWriteTimeUtc unchanged.Executable)
            Assert.Single(receipts environment) |> ignore

            // Every output other than the dependency interfaces (re-signed per process) is identical.
            let comparable (entries: (string * byte array) array) =
                entries |> Array.filter (fun (path, _) -> Path.GetExtension path <> ".bki")

            Assert.Equal<(string * byte array) array>(comparable before, comparable (outputs ()))

            // A fresh link into a new directory produces the reused executable's bytes.
            let fresh = build environment manifest (Path.Combine(root, "fresh"))
            linked fresh
            Assert.Equal<byte>(cold.Bytes, fresh.Bytes)

    [<Fact; Trait("Category", "Native")>]
    member _.``a deleted or changed executable is relinked and the receipt reused again``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")
            let cold = build environment manifest output

            File.Delete cold.Executable
            let deleted = build environment manifest output
            Assert.Equal(1L, counter "link-store-outputs-changed" deleted)
            linked deleted
            Assert.Equal<byte>(cold.Bytes, deleted.Bytes)

            flip deleted.Executable (deleted.Bytes.Length / 2)
            let flipped = build environment manifest output
            Assert.Equal(1L, counter "link-store-outputs-changed" flipped)
            linked flipped
            Assert.Equal<byte>(cold.Bytes, flipped.Bytes)
            Assert.Equal(42, flipped.ExitCode)

            let again = build environment manifest output
            reused again
            Assert.Equal<byte>(cold.Bytes, again.Bytes)

    [<Fact; Trait("Category", "Native")>]
    member _.``a corrupted receipt entry is rejected and the link rebuilt and republished``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")
            let cold = build environment manifest output
            let receipt = receipts environment |> Array.exactlyOne
            flip receipt (int (FileInfo(receipt).Length) - 40)

            let corrupted = build environment manifest output
            Assert.Equal(1L, counter "link-store-rejected:authentication" corrupted)
            linked corrupted
            Assert.Equal<byte>(cold.Bytes, corrupted.Bytes)

            let again = build environment manifest output
            reused again

    [<Fact; Trait("Category", "Native")>]
    member _.``a replaced linker misses the receipt and relinks``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")

            // The linker is discovered in the working directory first: give this test its own copy.
            let tools = Path.Combine(root, "tools")
            Directory.CreateDirectory tools |> ignore
            let linker = CompilationHost.findLinker (BuildRequest.ofProcess ()) |> Option.get
            let copy = Path.Combine(tools, Path.GetFileName linker)
            File.Copy(linker, copy)

            let local =
                { environment with
                    WorkingDirectory = tools }

            let cold = build local manifest output
            linked cold
            Assert.Equal(42, cold.ExitCode)
            reused (build local manifest output)

            // An appended overlay byte changes the linker's identity, not its behavior.
            File.AppendAllText(copy, "\n")
            let replaced = build local manifest output
            Assert.Equal(1L, counter "link-store-miss" replaced)
            linked replaced
            Assert.Equal(42, replaced.ExitCode)
            Assert.Equal(2, (receipts environment).Length)

    [<Fact; Trait("Category", "Native")>]
    member _.``a changed runtime payload source or destination is relinked and recopied``() =
        if OperatingSystem.IsWindows() then
            let root = createPayload ()
            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")
            let destination = Path.Combine(output, "payload.dat")
            let cold = build environment manifest output
            linked cold
            Assert.Equal("payload v1", File.ReadAllText destination)
            reused (build environment manifest output)

            // A changed destination: the receipt's payload hash no longer holds.
            File.WriteAllText(destination, "payload v0")
            let destinationChanged = build environment manifest output
            Assert.Equal(1L, counter "link-store-outputs-changed" destinationChanged)
            linked destinationChanged
            Assert.Equal("payload v1", File.ReadAllText destination)

            // A changed source: a new identity, so a new key.
            write root "app/vendor/payload.dat" "payload v2"
            let sourceChanged = build environment manifest output
            Assert.Equal(1L, counter "link-store-miss" sourceChanged)
            linked sourceChanged
            Assert.Equal("payload v2", File.ReadAllText destination)
            reused (build environment manifest output)


    [<Fact; Trait("Category", "Native")>]
    member _.``native evidence preserves payload and SDK facts on cold link and receipt reuse``() =
        if OperatingSystem.IsWindows() then
            let root = createPayload ()
            addSdkOccurrences root
            addArchiveOccurrences root
            let settings = environment root

            let request =
                storeRequest settings CancellationToken.None
                |> BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1"

            let output = Path.Combine(root, "out")
            let evidence = Path.Combine(root, "link.json")

            let build () =
                Service.withNativeLinkEvidence output evidence (fun () ->
                    Service.buildWithOptionsFor request { Inspect = false } "baseline" (manifest root) output)
                |> Helpers.get

            let rows () =
                JsonSerializer.Deserialize<NativeLinkObservation array>(File.ReadAllText evidence)

            let cold = build ()
            let completed = rows () |> Array.find (fun row -> row.State = "completed")
            Assert.True(completed.RuntimePayloads.Head.DeployedSha256.IsNone)
            Assert.Equal(3, completed.SdkLibraries.Length)
            Assert.Equal<int list>([ 0; 1; 2 ], completed.SdkLibraries |> List.map _.Occurrence)

            let sdkId =
                (completed.NativeInputs
                 |> List.find (fun input -> input.Kind = "system" && input.Path.IsNone))
                    .Id

            Assert.Equal<string list>(List.replicate 3 sdkId, completed.SdkLibraries |> List.map _.InputId)

            // Group and whole-archive directives admit only static archives (PRJ003), so an
            // SDK library recurs as three ordinary input occurrences.
            Assert.Equal<string list>(
                [ "input"; "input"; "input" ],
                completed.NativeOrder
                |> List.filter (fun item -> List.contains sdkId item.InputIds)
                |> List.map _.Kind
            )

            let archiveId =
                (completed.NativeInputs |> List.find (fun input -> input.Kind = "static")).Id

            Assert.Equal<string list>(
                [ "group"; "whole-archive" ],
                completed.NativeOrder
                |> List.filter (fun item -> List.contains archiveId item.InputIds)
                |> List.map _.Kind
            )

            Assert.NotEmpty completed.SystemLibraries
            let originalJson = JsonSerializer.Serialize(rows ())

            let roundtrip =
                JsonSerializer.Deserialize<NativeLinkObservation array>(originalJson)

            Assert.Equal<string>(originalJson, JsonSerializer.Serialize roundtrip)

            let finish =
                NativeSupport.recordRuntimeInstrumentation "poison-quarantine-v1" evidence cold.ExecutablePath output

            let outcome = ChildProcess.run request (ProcessStartInfo(cold.ExecutablePath))

            File.WriteAllText(
                Path.Combine(output, "cold-run.json"),
                JsonSerializer.Serialize
                    {| exitCode = outcome.ExitCode
                       stdout = outcome.StandardOutput
                       stderr = outcome.StandardError |}
            )

            finish ()
            Assert.Equal(42, outcome.ExitCode)
            let warm = build ()
            Assert.False(rows () |> Array.exists (fun row -> row.State = "launch"))
            let reused = rows () |> Array.find (fun row -> row.State = "receipt-reused")
            let reuseJson = JsonSerializer.Serialize(rows ())

            Assert.Equal<string>(
                reuseJson,
                JsonSerializer.Serialize(JsonSerializer.Deserialize<NativeLinkObservation array>(reuseJson))
            )

            Assert.Equal(Some reused.RuntimePayloads.Head.RecordedSha256, reused.RuntimePayloads.Head.DeployedSha256)

            let finish =
                NativeSupport.recordRuntimeInstrumentation "poison-quarantine-v1" evidence warm.ExecutablePath output

            let outcome = ChildProcess.run request (ProcessStartInfo(warm.ExecutablePath))

            File.WriteAllText(
                Path.Combine(output, "reuse-run.json"),
                JsonSerializer.Serialize
                    {| exitCode = outcome.ExitCode
                       stdout = outcome.StandardOutput
                       stderr = outcome.StandardError |}
            )

            finish ()
            Assert.Equal(42, outcome.ExitCode)
            let payload = reused.RuntimePayloads.Head

            let finish =
                NativeSupport.recordRuntimeInstrumentation "poison-quarantine-v1" evidence warm.ExecutablePath output

            File.WriteAllText(payload.DeployedPath, "mutated deployed payload")
            Assert.ThrowsAny<Exception>(fun () -> finish ()) |> ignore
            // The same witness refuses a changed destination before execution, too.
            Assert.ThrowsAny<Exception>(fun () ->
                NativeSupport.recordRuntimeInstrumentation "poison-quarantine-v1" evidence warm.ExecutablePath output
                |> ignore)
            |> ignore

            File.Copy(payload.SourcePath, payload.DeployedPath, true)

            let finish =
                NativeSupport.recordRuntimeInstrumentation "poison-quarantine-v1" evidence warm.ExecutablePath output

            File.AppendAllText(payload.SourcePath, "changed authenticated payload source")
            Assert.ThrowsAny<Exception>(fun () -> finish ()) |> ignore

            Assert.ThrowsAny<Exception>(fun () ->
                NativeSupport.recordRuntimeInstrumentation "poison-quarantine-v1" evidence warm.ExecutablePath output
                |> ignore)
            |> ignore

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("executable")>]
    [<InlineData("object")>]
    [<InlineData("payload-source")>]
    [<InlineData("payload-destination")>]
    [<InlineData("system")>]
    [<InlineData("sdk")>]
    member _.``Service evidence collisions refuse every canonical protected domain``(domain: string) =
        if OperatingSystem.IsWindows() then
            let root = createPayload ()
            addSdkOccurrences root
            let settings = environment root
            let request = storeRequest settings CancellationToken.None
            let output = Path.Combine(root, "out")
            let evidence = Path.Combine(root, "link.json")

            let action () =
                Service.buildWithOptionsFor request { Inspect = false } "baseline" (manifest root) output

            Service.withNativeLinkEvidence output evidence action |> Helpers.get |> ignore
            let row = NativeSupport.linkedObservation evidence

            let protectedPath =
                match domain with
                | "executable" -> row.OutputPath
                | "object" -> row.Objects.Head.PublishedPath
                | "payload-source" -> row.RuntimePayloads.Head.SourcePath
                | "payload-destination" -> row.RuntimePayloads.Head.DeployedPath
                | "system" -> row.SystemLibraries.Head.Path
                | "sdk" -> row.SdkLibraries.Head.Path.Value
                | _ -> invalidOp domain

            let before = File.ReadAllBytes protectedPath

            match Service.withNativeLinkEvidence output protectedPath action with
            | Error(InfrastructureFailure message) -> Assert.Contains("cannot overwrite", message)
            | other -> failwithf "expected typed protected-path failure, got %A" other

            Assert.Equal<byte array>(before, File.ReadAllBytes protectedPath)

    [<Fact; Trait("Category", "Native")>]
    member _.``evidence failures preserve action error exception and restored observer scope``() =
        if OperatingSystem.IsWindows() then
            let root = createPayload ()
            let settings = environment root
            let request = storeRequest settings CancellationToken.None
            let output = Path.Combine(root, "out")
            let evidence = Path.Combine(root, "link.json")

            let action () =
                Service.buildWithOptionsFor request { Inspect = false } "baseline" (manifest root) output

            let artifact = Service.withNativeLinkEvidence output evidence action |> Helpers.get
            let bytes = File.ReadAllBytes artifact.ExecutablePath
            let failedEarly () : Result<BuildArtifact, CompilerFailure> = Error CompilationCancelled

            match Service.withNativeLinkEvidence output artifact.ExecutablePath failedEarly with
            | Error CompilationCancelled -> ()
            | other -> failwithf "early failed action lost precedence: %A" other

            Assert.Equal<byte array>(bytes, File.ReadAllBytes artifact.ExecutablePath)
            let blocked = Path.Combine(root, "blocked")
            Directory.CreateDirectory blocked |> ignore

            for path in [ artifact.ExecutablePath; blocked ] do
                let failed () =
                    action () |> Result.bind (fun _ -> Error CompilationCancelled)

                match Service.withNativeLinkEvidence output path failed with
                | Error CompilationCancelled -> ()
                | other -> failwithf "evidence replaced the original action error: %A" other

            match Service.withNativeLinkEvidence output blocked action with
            | Error(InfrastructureFailure _) -> ()
            | other -> failwithf "unwritable successful-action evidence escaped typed result: %A" other

            let sentinel = InvalidOperationException "action sentinel"
            let observed = ResizeArray<NativeLinkObservation>()

            let result, failures =
                Service.withNativeLinkObserver output observed.Add (fun () ->
                    let caught =
                        Assert.Throws<InvalidOperationException>(fun () ->
                            Service.withNativeLinkEvidence output artifact.ExecutablePath (fun () ->
                                action () |> ignore
                                raise sentinel)
                            |> ignore)

                    Assert.Same(sentinel, caught)
                    action ())

            result |> Helpers.get |> ignore
            Assert.Empty failures
            Assert.NotEmpty observed
            let mutable called = false

            match
                Service.withNativeLinkEvidence output "relative.json" (fun () ->
                    called <- true
                    Ok())
            with
            | Error(InfrastructureFailure _) -> Assert.False called
            | other -> failwithf "relative Service path escaped validation: %A" other
            // An admitted opaque object duplicating this real producer's support partition
            // (its strong external support definitions) makes the canonical linker fail; no
            // fake process or weakened verifier is used.
            let duplicate = Path.Combine(root, "app", "vendor", "duplicate.obj")

            let support =
                artifact.ObjectPaths
                |> List.find (fun path ->
                    Path.GetFileNameWithoutExtension(path).EndsWith(".support", StringComparison.Ordinal))

            File.Copy(support, duplicate)

            File.AppendAllText(
                manifest root,
                $"\n[native.duplicate.targets.\"{Helpers.target.Triple}\"]\norder = [{{ input = \"duplicate\" }}]\n[native.duplicate.targets.\"{Helpers.target.Triple}\".inputs.duplicate]\nkind = \"object-file\"\npath = \"vendor/duplicate.obj\"\n"
            )

            for path in [ artifact.ExecutablePath; blocked ] do
                match Service.withNativeLinkEvidence output path action with
                | Error(InfrastructureFailure message) -> Assert.Contains("LNK006 linker failed", message)
                | other -> failwithf "evidence replaced the actual linker failure: %A" other

            Assert.Equal<byte array>(bytes, File.ReadAllBytes artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``SDK witness detects isolated selected-byte mutation without changing installed SDK``() =
        if OperatingSystem.IsWindows() then
            let root = createPayload ()
            addSdkOccurrences root
            let settings = environment root

            let request =
                storeRequest settings CancellationToken.None
                |> BuildRequest.withRuntimeInstrumentation "poison-quarantine-v1"

            let output = Path.Combine(root, "out")
            let evidence = Path.Combine(root, "link.json")

            let artifact =
                Service.withNativeLinkEvidence output evidence (fun () ->
                    Service.buildWithOptionsFor request { Inspect = false } "baseline" (manifest root) output)
                |> Helpers.get

            let rows =
                JsonSerializer.Deserialize<NativeLinkObservation array>(File.ReadAllText evidence)

            let selected =
                (rows |> Array.find (fun row -> row.State = "completed")).SdkLibraries.Head.Path.Value

            let privateCopy = Path.Combine(root, "selected-sdk-copy.lib")
            let originalSelected = File.ReadAllBytes selected
            File.Copy(selected, privateCopy)
            // Structural negative fixture only: retain the actual selected bytes/identity and
            // occurrences in an isolated copy. It is never a link or native-execution witness.
            let isolated =
                rows
                |> Array.map (fun row ->
                    { row with
                        SdkLibraries = row.SdkLibraries |> List.map (fun sdk -> { sdk with Path = Some privateCopy }) })

            let negative = Path.Combine(root, "isolated-sdk-negative.json")
            File.WriteAllText(negative, JsonSerializer.Serialize isolated)

            let finish =
                NativeSupport.recordRuntimeInstrumentation
                    "poison-quarantine-v1"
                    negative
                    artifact.ExecutablePath
                    output

            File.AppendAllText(privateCopy, "changed isolated SDK bytes")
            Assert.ThrowsAny<Exception>(fun () -> finish ()) |> ignore

            Assert.ThrowsAny<Exception>(fun () ->
                NativeSupport.recordRuntimeInstrumentation
                    "poison-quarantine-v1"
                    negative
                    artifact.ExecutablePath
                    output
                |> ignore)
            |> ignore

            Assert.Equal<byte array>(originalSelected, File.ReadAllBytes selected)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("executable")>]
    [<InlineData("object")>]
    [<InlineData("directory")>]
    [<InlineData("relative")>]
    member _.``CLI evidence paths render typed JSON failures and resolve request-relative output``(domain: string) =
        if OperatingSystem.IsWindows() then
            let root = createPayload ()

            let settings =
                { (environment root) with
                    WorkingDirectory = root }

            let evidence = Path.Combine(root, "link.json")

            let arguments path =
                [ "build"
                  "app/buk.toml"
                  "--out"
                  "out"
                  "--diagnostics"
                  "json"
                  "--native-link-evidence"
                  path ]

            let first, stdout, stderr = bukc settings (arguments "link.json")
            File.WriteAllText(Path.Combine(root, "cli-initial.stdout.log"), stdout)
            File.WriteAllText(Path.Combine(root, "cli-initial.stderr.log"), stderr)
            Assert.True((first = 0), stderr)
            let row = NativeSupport.linkedObservation evidence

            let path =
                match domain with
                | "executable" -> row.OutputPath
                | "object" -> row.Objects.Head.PublishedPath
                | "directory" ->
                    let directory = Path.Combine(root, "blocked")
                    Directory.CreateDirectory directory |> ignore
                    directory
                | "relative" -> Path.Combine(root, "relative-evidence.json")
                | _ -> invalidOp domain

            let before =
                if File.Exists path then
                    Some(File.ReadAllBytes path)
                else
                    None

            let code, stdout, stderr =
                bukc settings (arguments (Path.GetRelativePath(root, path)))

            File.WriteAllText(Path.Combine(root, "cli-result.stdout.log"), stdout)
            File.WriteAllText(Path.Combine(root, "cli-result.stderr.log"), stderr)

            if domain = "relative" then
                Assert.True((code = 0), stderr)

                let rows =
                    JsonSerializer.Deserialize<NativeLinkObservation array>(File.ReadAllText path)

                Assert.True(rows |> Array.exists (fun row -> row.State = "receipt-reused"))
            else
                Assert.NotEqual(0, code)
                use document = JsonDocument.Parse stderr
                Assert.Equal("infrastructure", document.RootElement.GetProperty("failure").GetString())
                Assert.Contains("native", document.RootElement.GetProperty("message").GetString())

            match before with
            | Some bytes -> Assert.Equal<byte array>(bytes, File.ReadAllBytes path)
            | None -> ()

    [<Fact; Trait("Category", "Native")>]
    member _.``a substituted dependency entry changes the key and the old executable is never served``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")
            let original = build environment manifest output
            Assert.Equal(42, original.ExitCode)
            let baseEntry = libraries environment |> Array.exactlyOne

            // A validly authenticated entry of another base build, published under this base's key.
            write root "base/src/base.buk" (baseSource 50)
            let variant = build environment manifest (Path.Combine(root, "variant"))
            Assert.Equal(52, variant.ExitCode)

            let variantEntry =
                libraries environment |> Array.except [ baseEntry ] |> Array.exactlyOne

            let store = store environment

            let key path =
                Path.GetFileNameWithoutExtension(path: string)
                |> ContentHash.tryParse
                |> Option.get

            match LibraryArtifactStore.lookup store LibraryArtifactStore.Library (key variantEntry) with
            | LibraryArtifactStore.Hit entry -> LibraryArtifactStore.publish store (key baseEntry) entry |> Helpers.get
            | other -> failwithf "expected the variant entry, got %A" other

            write root "base/src/base.buk" (baseSource 40)
            let substituted = build environment manifest output
            Assert.Equal(1L, span "library-store-hit" substituted)
            Assert.Equal(0L, counter "link-store-hit" substituted)
            linked substituted
            Assert.Equal(52, substituted.ExitCode)
            Assert.NotEqual<byte array>(original.Bytes, substituted.Bytes)

    [<Fact; Trait("Category", "Native")>]
    member _.``a revoked grant fails the unchanged build before any receipt is read``() =
        if OperatingSystem.IsWindows() then
            let root = Helpers.testArtifactRoot "link-receipt-grant"

            write root "trusted/buk.toml" "[package]\nname = \"receipt-trusted\"\nkind = \"library\"\nroot = \"src\"\n"

            write
                root
                "trusted/src/trusted.buk"
                "module Receipt.Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

            write
                root
                "app/buk.toml"
                "[package]\nname = \"receipt-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ntrusted = { path = \"../trusted\" }\n"

            write
                root
                "app/src/main.buk"
                "module Main; import Receipt.Trusted.{Boundary}; export func Main(): i32 { return 42; }"

            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")

            let grant =
                Service.grantResolvedAuthority manifest [ "receipt-trusted" ] |> Helpers.get

            let cold = build environment manifest output
            linked cold
            Assert.Equal(42, cold.ExitCode)
            reused (build environment manifest output)

            File.Delete grant
            let report = Path.Combine(root, "revoked.json")

            let exitCode, _, error =
                bukc environment [ "build"; manifest; "--out"; output; "--report"; report ]

            Assert.NotEqual(0, exitCode)
            Assert.Contains("PRJ032", error)
            let text = File.ReadAllText report
            Assert.DoesNotContain("link-store", text)
            Assert.DoesNotContain("link-execute", text)

    // PERF-PRODUCTS-001 R54: closedness is the fact the plan builder records with the canonical
    // head (msvc /nodefaultlib), never a scan of the arguments.
    [<Fact>]
    member _.``the plan builder records closedness with its canonical head``() =
        let built triple =
            LinkPlan.createManyWithNative
                LinkReceiptUnits.hash
                { SystemLibraryPaths = []
                  SystemLibraryHashes = []
                  SdkLibraries = [] }
                (Target.resolve triple |> Helpers.get)
                (LinkReceiptUnits.file "linker")
                [ LinkReceiptUnits.file "app.obj" ]
                (LinkReceiptUnits.file "app")
                []
                []
                { Payloads = [] }
            |> Helpers.get

        let msvc = built "x86_64-pc-windows-msvc"
        let linux = built "x86_64-unknown-linux-gnu"
        Assert.True(LinkPlan.closed msvc)
        Assert.Contains("/nodefaultlib", msvc.Arguments)
        Assert.False(LinkPlan.closed linux)
        // The recorded fact decides, whatever the arguments say.
        Assert.False(LinkPlan.closed { msvc with Closed = false })

    [<Fact>]
    member _.``each current identity and the linker environment change the receipt key on their own``() =
        let plan = LinkReceiptUnits.plan "x86_64-pc-windows-msvc" [ "/nodefaultlib" ]

        let start () =
            NativeBuild.linkerStart (NativeBuild.linkerRequest (BuildRequest.ofProcess ())) plan

        let original = LinkReceiptUnits.key LinkReceiptUnits.recorded plan (start ())
        Assert.Equal(original, LinkReceiptUnits.key LinkReceiptUnits.recorded plan (start ()))

        // The plan's recorded identities stay; only the lease's current reading of one file differs.
        let changedCurrent name =
            let changed = LinkReceiptUnits.file name

            LinkReceiptUnits.key
                (fun path ->
                    if path = changed then
                        LinkReceiptUnits.hash "changed"
                    else
                        LinkReceiptUnits.recorded path)
                plan
                (start ())

        let keys =
            [ original
              changedCurrent "lld-link.exe"
              changedCurrent "input.lib"
              changedCurrent "payload.dat" ]

        Assert.Equal(keys.Length, keys |> List.distinct |> List.length)

        // PERF-PRODUCTS-001 R16: the complete start environment is bound.
        let probe = start ()
        probe.Environment["BUK_LINK_RECEIPT_PROBE"] <- "1"
        Assert.NotEqual(original, LinkReceiptUnits.key LinkReceiptUnits.recorded plan probe)

    [<Fact; Trait("Category", "Native")>]
    member _.``LINK and _LINK_ never reach the linker, so a changed response file leaves the fresh-link bytes``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root
            let plain = build environment manifest (Path.Combine(root, "plain"))
            linked plain

            // lld-link reads LINK and _LINK_ and expands their @response files; neither is leased.
            let response = Path.Combine(root, "extra.rsp")
            File.WriteAllText(response, "/version:1.0")

            let injected =
                { environment with
                    Settings = environment.Settings @ [ "_LINK_", "@" + response; "LINK", "/version:2.0" ] }

            let output = Path.Combine(root, "out")
            let cold = build injected manifest output
            linked cold
            Assert.Equal<byte>(plain.Bytes, cold.Bytes)

            File.WriteAllText(response, "/version:7.3")
            let changed = build injected manifest output
            reused changed
            Assert.Equal<byte>(plain.Bytes, changed.Bytes)

            let fresh = build injected manifest (Path.Combine(root, "fresh"))
            linked fresh
            Assert.Equal<byte>(fresh.Bytes, changed.Bytes)

    [<Fact; Trait("Category", "Native")>]
    member _.``a changed linker environment misses the receipt and relinks (PERF-PRODUCTS-001 R16)``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root
            let output = Path.Combine(root, "out")
            let cold = build environment manifest output
            linked cold

            let probe =
                { environment with
                    Settings = environment.Settings @ [ "BUK_LINK_RECEIPT_PROBE", "1" ] }

            let changed = build probe manifest output
            Assert.Equal(1L, counter "link-store-miss" changed)
            linked changed
            Assert.Equal<byte>(cold.Bytes, changed.Bytes)
            reused (build probe manifest output)
            reused (build environment manifest output)
            Assert.Equal(2, (receipts environment).Length)

    [<Fact; Trait("Category", "Native")>]
    member _.``a concurrent build of the same output waits for the receipt holder and never records its link``() =
        if OperatingSystem.IsWindows() then
            let first = create ()
            let second = create ()
            write second "base/src/base.buk" (baseSource 50)
            let output = Path.Combine(first, "shared")
            let executable = Path.Combine(output, "receipt-app.exe")
            let storeEnvironment = environment first

            let buildIn root output =
                NativeBuild.buildWithSessionMeasured
                    (LibraryCompilationMemo.create 8)
                    { Inspect = false }
                    (PackageCompilation.createSessionWithPolicyMeasured
                        (storeRequest storeEnvironment CancellationToken.None)
                        QueryLimits.defaults
                        (manifest root)
                        true)
                    true
                    output
                    WorkMeasure.Measured
                |> Helpers.get
                |> snd

            let counted name (queries: QueryExecutor) =
                queries.Counters()
                |> List.filter (fun (counter, _) -> counter = name)
                |> List.sumBy snd

            let calls name (queries: QueryExecutor) =
                queries.PhaseRecords()
                |> List.filter (fun phase -> phase.Name = name)
                |> List.sumBy _.CallCount

            use contended = new ManualResetEventSlim(false)
            let started = ref 0
            let concurrent = ref Task.CompletedTask

            // Between the first build's link and its receipt publication, the second build of the
            // same output starts; the first continues once the second waits on the output lock
            // (or, without that lock, has finished).
            NativeBuild.linkHook <-
                fun event path ->
                    if String.Equals(path, executable, StringComparison.OrdinalIgnoreCase) then
                        match event with
                        | "output-lock-contended" -> contended.Set()
                        | "linked" when Interlocked.Exchange(&started.contents, 1) = 0 ->
                            concurrent.Value <- Helpers.dedicatedAction (fun () -> buildIn second output |> ignore)

                            WaitHandle.WaitAny(
                                [| contended.WaitHandle; (concurrent.Value :> IAsyncResult).AsyncWaitHandle |],
                                TimeSpan.FromMinutes 2.0
                            )
                            |> ignore
                        | _ -> ()

            try
                let cold = buildIn first output
                concurrent.Value.Wait()
                Assert.Equal(1L, counted "link-store-miss" cold)
                Assert.Equal(1L, calls "link-execute" cold)
                // The second build linked last: its executable is the output now.
                Assert.Equal(52, run executable)

                // The first build's receipt records its own link, so its inputs relink.
                let again = buildIn first output
                Assert.Equal(1L, counted "link-store-outputs-changed" again)
                Assert.Equal(1L, calls "link-execute" again)
                Assert.Equal(42, run executable)
                let fresh = buildIn first (Path.Combine(first, "fresh"))
                Assert.Equal(1L, calls "link-execute" fresh)

                Assert.Equal<byte>(
                    File.ReadAllBytes(Path.Combine(first, "fresh", "receipt-app.exe")),
                    File.ReadAllBytes executable
                )

                Assert.True(contended.IsSet, "the second build did not wait for the output lock")
            finally
                NativeBuild.linkHook <- fun _ _ -> ()

    // PERF-PRODUCTS-001 R53: a writer that holds no store lock (a store-disabled build, a build
    // with another store, any other process) replaces the output between this build's link and
    // its receipt publication. The receipt records the executable this build's linker wrote, so
    // the foreign executable never matches it: the next build relinks instead of keeping it.
    [<Fact; Trait("Category", "Native")>]
    member _.``a foreign writer of the output between link and publication never matches the receipt``() =
        if OperatingSystem.IsWindows() then
            let first = create ()
            let second = create ()
            write second "base/src/base.buk" (baseSource 50)
            let output = Path.Combine(first, "shared")
            let executable = Path.Combine(output, "receipt-app.exe")
            let storeEnvironment = environment first

            let buildIn (request: BuildRequest) root output =
                NativeBuild.buildWithSessionMeasured
                    (LibraryCompilationMemo.create 8)
                    { Inspect = false }
                    (PackageCompilation.createSessionWithPolicyMeasured
                        request
                        QueryLimits.defaults
                        (manifest root)
                        true)
                    true
                    output
                    WorkMeasure.Measured
                |> Helpers.get
                |> snd

            let calls name (queries: QueryExecutor) =
                queries.PhaseRecords()
                |> List.filter (fun phase -> phase.Name = name)
                |> List.sumBy _.CallCount

            let counted name (queries: QueryExecutor) =
                queries.Counters()
                |> List.filter (fun (counter, _) -> counter = name)
                |> List.sumBy snd

            // The foreign executable: the second program, built without any store.
            let foreignOutput = Path.Combine(second, "foreign")
            buildIn (BuildRequest.ofProcess ()) second foreignOutput |> ignore
            let foreign = File.ReadAllBytes(Path.Combine(foreignOutput, "receipt-app.exe"))
            Assert.Equal(52, run (Path.Combine(foreignOutput, "receipt-app.exe")))

            NativeBuild.linkHook <-
                fun event path ->
                    if
                        event = "linked"
                        && String.Equals(path, executable, StringComparison.OrdinalIgnoreCase)
                    then
                        File.WriteAllBytes(executable, foreign)

            try
                let cold =
                    buildIn (storeRequest storeEnvironment CancellationToken.None) first output

                Assert.Equal(1L, calls "link-execute" cold)
                Assert.Equal(1L, calls "link-store-publish" cold)
            finally
                NativeBuild.linkHook <- fun _ _ -> ()

            Assert.Equal<byte>(foreign, File.ReadAllBytes executable)

            // The receipt never certifies the foreign executable: the rebuild relinks.
            let again =
                buildIn (storeRequest storeEnvironment CancellationToken.None) first output

            Assert.Equal(0L, counted "link-store-hit" again)
            Assert.Equal(1L, counted "link-store-outputs-changed" again)
            Assert.Equal(1L, calls "link-execute" again)
            Assert.Equal(42, run executable)

            // The receipt is the first build's own link: the next unchanged build reuses it.
            let reusedBuild =
                buildIn (storeRequest storeEnvironment CancellationToken.None) first output

            Assert.Equal(1L, counted "link-store-hit" reusedBuild)
            Assert.Equal(42, run executable)

    [<Fact; Trait("Category", "Native")>]
    member _.``a held output lock makes the build wait; cancelling it ends cleanly without writing``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let output = Path.Combine(root, "out")
            let executable = Path.Combine(output, "receipt-app.exe")
            let storeEnvironment = environment root
            let store = store storeEnvironment

            let buildIn (cancellation: CancellationToken) =
                NativeBuild.buildWithSessionMeasured
                    (LibraryCompilationMemo.create 8)
                    { Inspect = false }
                    (PackageCompilation.createSessionWithPolicyMeasured
                        (storeRequest storeEnvironment cancellation)
                        QueryLimits.defaults
                        (manifest root)
                        true)
                    true
                    output
                    WorkMeasure.Measured

            use cancellation = new CancellationTokenSource()

            NativeBuild.linkHook <-
                fun event path ->
                    if
                        event = "output-lock-contended"
                        && String.Equals(path, executable, StringComparison.OrdinalIgnoreCase)
                    then
                        cancellation.Cancel()

            try
                let waited =
                    using
                        (LibraryArtifactStore.tryHoldOutput store executable CancellationToken.None ignore
                         |> Option.get)
                        (fun _ -> buildIn cancellation.Token)

                match waited with
                | Error(CompilationCancelled, _) -> ()
                | other -> failwithf "expected a cancelled build, got %A" other

                // Nothing was written into the held output.
                Assert.Empty(Directory.GetFiles output)
            finally
                NativeBuild.linkHook <- fun _ _ -> ()

            // Released, the same build links normally.
            buildIn CancellationToken.None |> Helpers.get |> ignore
            Assert.Equal(42, run executable)

    [<Fact; Trait("Category", "Native")>]
    member _.``concurrent bukc processes keep the shared store index exact``() =
        if OperatingSystem.IsWindows() then
            let root = create ()
            let environment = environment root
            let manifest = manifest root

            [| 1..3 |]
            |> Array.map (fun item ->
                Task.Run(fun () -> build environment manifest (Path.Combine(root, $"out{item}")) |> ignore))
            |> Task.WaitAll

            let entries = files environment "*.entry"
            let bytes = entries |> Array.sumBy (fun path -> FileInfo(path).Length)

            Assert.Equal(Some(bytes, int64 entries.Length), LibraryArtifactStore.indexTotals (store environment))

            Assert.Empty(files environment "*.tmp")
