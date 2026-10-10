// What this file is:
// Native output parity goldens of the compiler performance sprints. `NativeOutputParityTests`
// is one xUnit collection in that domain.
// What it does:
// Builds bsum, Rift, Weave and a fixed corpus sample with inspection and compares the SHA-256 of
// every published output file and of both LLVM texts with goldens captured at the parent commit;
// builds bsum at o2 without inspection and compares its published files the same way.
// Rebuilds into the same directory and checks that unchanged outputs are not rewritten (T1.13)
// while a corrupted or missing one is.
// Why and how:
// Performance work must not change a byte (plan section 5). Goldens are committed per task under
// tests/fixtures/perf-parity/; BUK_PARITY_CAPTURE=<directory> writes one JSON per case there
// instead of comparing, which is how a parent commit's goldens are produced and merged. A `.bki`
// is compared by its projection payload: the archive with the manifest's `Authority` and
// `Signature` fields excluded (Projection.physicalContentIdentity after admission under this
// process's trust), because every process signs with its own ephemeral key (ruling R17). The
// goldens bind the Windows host toolchain; the Linux lane does not select Slice=backend.
// A golden chain is the parent golden followed by task deltas: `t1-11.json` (captured at the
// T1.11 parent), then `t1-10b.json`, which replaces only the outputs decision RA1 changes (a
// module holding a repeat of more than 64 elements: Std.Kernel's float text buffers,
// Std.Sys.Files's find-data names, bsum's and Rift's read buffers, a root that instantiates
// Kernel float formatting, and every executable linking one of them). A delta never adds a key.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

module internal NativeOutputParity =
    let private sha256 (bytes: byte array) =
        Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

    let private textHash (text: string) = sha256 (Encoding.UTF8.GetBytes text)

    // The signature-free projection payload of a `.bki` this process signed: the manifest without
    // its `Authority` and `Signature` fields, plus every section's actual bytes.
    let private payloadHash (path: string) =
        let package =
            StableKey.create (Path.GetFileNameWithoutExtension path) |> Helpers.get

        Projection.readImage path
        |> Result.bind (fun image ->
            Projection.admissionInputs CompilationHost.localProjectionTrust package ProjectionCohort.current image
            |> Projection.admit)
        |> Helpers.get
        |> Projection.consume
        |> Projection.physicalContentIdentity CancellationToken.None
        |> ContentHash.value

    /// Every file the build published into `output`, keyed `<case>/<name>`: objects and
    /// executables by their bytes, `.bki` files by their projection payload.
    let fileHashes case (output: string) =
        Directory.GetFiles(output, "*", SearchOption.AllDirectories)
        |> Array.map (fun path ->
            let name = Path.GetRelativePath(output, path).Replace('\\', '/')

            if Path.GetExtension path = ".bki" then
                $"{case}/{name}#payload", payloadHash path
            else
                $"{case}/{name}", sha256 (File.ReadAllBytes path))
        |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

    /// The published files and both LLVM texts of an inspected build.
    let hashes case (output: string) (artifact: BuildArtifact) =
        let texts =
            [| $"{case}/raw.ll", textHash (artifact.RawLlvmText.Value |> Helpers.get)
               $"{case}/optimized.ll", textHash (artifact.LlvmText.Value |> Helpers.get) |]

        Array.append (fileHashes case output) texts
        |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

    let golden (repository: string) (task: string) =
        let path =
            Path.Combine(repository, "tests", "fixtures", "perf-parity", task + ".json")

        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText path)

    /// The parent golden with each later task's delta applied in order; a delta only replaces.
    let goldenChain repository (tasks: string list) =
        match tasks with
        | [] -> invalidArg (nameof tasks) "a golden chain names its parent golden"
        | parent :: deltas ->
            let values = golden repository parent

            for delta in deltas do
                for entry in golden repository delta do
                    Assert.True(values.ContainsKey entry.Key, $"golden delta {delta} adds {entry.Key}")
                    values[entry.Key] <- entry.Value

            values

    /// The golden chain of the native outputs at this commit.
    let tasks = [ "t1-11"; "t1-10b" ]

    /// Compares one case's hashes with the task golden, or writes them under BUK_PARITY_CAPTURE.
    let check repository case (actual: (string * string) array) =
        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                goldenChain repository tasks
                |> Seq.filter (fun entry -> entry.Key.StartsWith(case + "/", StringComparison.Ordinal))
                |> Seq.map (fun entry -> entry.Key, entry.Value)
                |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            Assert.NotEmpty expected
            Assert.Equal<(string * string) array>(expected, actual)
        | directory ->
            Directory.CreateDirectory directory |> ignore
            let values = Dictionary<string, string>(StringComparer.Ordinal)

            for key, value in actual do
                values[key] <- value

            File.WriteAllText(
                Path.Combine(directory, case.Replace('/', '_') + ".json"),
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )

[<Trait("Slice", "backend")>]
type NativeOutputParityTests() =
    static let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    static member Dogfood: obj array seq =
        [ "dogfood/bsum"; "dogfood/Rift"; "dogfood/Weave" ]
        |> Seq.map (fun case -> [| box case |])

    // A fixed sample across features and Std depth; a new corpus case never shifts it.
    static member CorpusSample: obj array seq =
        [ "basic-exit.buk"
          "fixed-array-sum.buk"
          "stdout-hello.buk"
          "iterator-map-filter-collect.buk"
          "derive-structural.buk"
          "failure-set-generic.buk"
          "panic-exit-code.buk"
          "typed-failure-catch.buk"
          "floats/checked-conversion-matrix.buk"
          "interpolation/all-scalar-displays.buk"
          "generics/argument-snapshot-concrete-later-change.buk"
          "text/display-owned-string.buk"
          "std-kernel/option-eq-ord.buk"
          "closure-environment/a35-await-taken-callable-local.buk"
          "recursive-storage/array-of-option-box.buk"
          "scalars/atomic-new-widths.buk"
          "io-lines/capacity-plus-one-grows.buk"
          "modules-three"
          // Repeats of at most 64 elements: RA1 must leave these bytes unchanged.
          "repeat-arrays/repeat-small.buk" ]
        |> Seq.map (fun case -> [| box case |])

    [<Theory; MemberData(nameof NativeOutputParityTests.Dogfood); Trait("Category", "Native")>]
    member _.``T1.11 dogfood objects, executables and LLVM texts equal the parent goldens``(package: string) =
        let manifest = TrackedPackages.copy (repository ()) package

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(Path.GetDirectoryName manifest, "out")
        let artifact = Service.buildInspected manifest output |> Helpers.get
        NativeOutputParity.check (repository ()) package (NativeOutputParity.hashes package output artifact)

    // The o2 pass pipeline and a build without inspection: object emission after the pipeline
    // writes the same bytes from memory as the parent's file route did.
    [<Fact; Trait("Category", "Native")>]
    member _.``T1.11 o2 bsum outputs built without inspection equal the parent goldens``() =
        let manifest = TrackedPackages.copy (repository ()) "dogfood/bsum"

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(Path.GetDirectoryName manifest, "out-o2")
        let artifact = Service.buildWithOptimization "o2" manifest output |> Helpers.get
        Assert.True(artifact.RawLlvmText.IsNone)
        let case = "o2/dogfood/bsum"
        NativeOutputParity.check (repository ()) case (NativeOutputParity.fileHashes case output)

    [<Fact; Trait("Category", "Native")>]
    member _.``T1.13 a rebuild keeps unchanged outputs and rewrites corrupted and missing ones``() =
        let casePath = Path.Combine(Corpus.directory (), "run", "fixed-array-sum.buk")

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes casePath) |> Helpers.get

        let case = Corpus.parse (Text.content source) |> Helpers.get

        Helpers.withArtifactRoot "unchanged-outputs" (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let output = Path.Combine(root, "out")
            let first = Service.build manifest output |> Helpers.get

            // The executable is linked on every build; every other output is written only on change.
            let outputs =
                Directory.GetFiles(output, "*", SearchOption.AllDirectories)
                |> Array.filter (fun path -> path <> first.ExecutablePath)
                |> Array.sort

            let interfaces =
                outputs |> Array.filter (fun path -> Path.GetExtension path = ".bki")

            Assert.NotEmpty interfaces
            Assert.Contains(first.ObjectPath, outputs)
            let expected = outputs |> Array.map File.ReadAllBytes
            let aged = DateTime.UtcNow.AddHours -1.0

            let age () =
                for path in outputs do
                    if File.Exists path then
                        File.SetLastWriteTimeUtc(path, aged)

            let assertContents () =
                Array.iter2
                    (fun path (bytes: byte array) -> Assert.Equal<byte array>(bytes, File.ReadAllBytes path))
                    outputs
                    expected

            age ()
            let second = Service.build manifest output |> Helpers.get
            Assert.Equal(case.ExitCode, Helpers.run second.ExecutablePath)
            assertContents ()

            for path in outputs do
                Assert.Equal(aged, File.GetLastWriteTimeUtc path)

            // Same length, different bytes; a truncated object; a deleted dependency object.
            let corrupted = interfaces[0]
            let bytes = File.ReadAllBytes corrupted
            bytes[bytes.Length / 2] <- bytes[bytes.Length / 2] ^^^ 0xFFuy
            File.WriteAllBytes(corrupted, bytes)
            File.WriteAllBytes(first.ObjectPath, [| 0uy |])

            let missing =
                outputs
                |> Array.find (fun path -> Path.GetExtension path = ".obj" && path <> first.ObjectPath)

            File.Delete missing
            age ()
            Service.build manifest output |> Helpers.get |> ignore
            assertContents ()

            for path in outputs do
                let rewritten = path = corrupted || path = first.ObjectPath || path = missing
                Assert.Equal(not rewritten, File.GetLastWriteTimeUtc path = aged))

    [<Theory; MemberData(nameof NativeOutputParityTests.CorpusSample); Trait("Category", "Native")>]
    member _.``T1.11 corpus sample objects, executables and LLVM texts equal the parent goldens``(path: string) =
        let casePath = Path.Combine(Corpus.directory (), "run", path)
        let header = Corpus.headerFile casePath

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes header) |> Helpers.get

        let case = Corpus.parse (Text.content source) |> Helpers.get
        let key = "corpus/" + path

        Helpers.withArtifactRoot "parity-corpus" (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let output = Path.Combine(root, "out")
            let artifact = Service.buildInspected manifest output |> Helpers.get
            NativeOutputParity.check (repository ()) key (NativeOutputParity.hashes key output artifact))
