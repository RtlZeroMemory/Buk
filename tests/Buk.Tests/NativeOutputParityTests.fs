// What this file is:
// Native output parity goldens of the compiler performance sprints. `NativeOutputParityTests`
// is one xUnit collection in that domain.
// What it does:
// Builds bsum, Rift, Weave and a fixed corpus sample with inspection and compares the SHA-256 of
// every published output file and of both LLVM texts with goldens captured at the parent commit.
// Why and how:
// Performance work must not change a byte (plan section 5). Goldens are committed per task under
// tests/fixtures/perf-parity/; BUK_PARITY_CAPTURE=<directory> writes one JSON per case there
// instead of comparing, which is how a parent commit's goldens are produced and merged. The
// goldens bind the Windows host toolchain; the Linux lane does not select Slice=backend.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Buk.SourceSyntax
open Xunit

module internal NativeOutputParity =
    let private sha256 (bytes: byte array) =
        Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

    let private textHash (text: string) = sha256 (Encoding.UTF8.GetBytes text)

    /// Every object and executable the build published into `output` and both LLVM texts, keyed
    /// `<case>/<name>`. Published `.bki` files carry the per-process ephemeral projection
    /// signature, so their bytes differ between processes by design and are not compared here.
    let hashes case (output: string) (artifact: BuildArtifact) =
        let files =
            Directory.GetFiles(output, "*", SearchOption.AllDirectories)
            |> Array.filter (fun path -> Path.GetExtension path <> ".bki")
            |> Array.map (fun path ->
                $"{case}/{Path.GetRelativePath(output, path).Replace('\\', '/')}", sha256 (File.ReadAllBytes path))

        let texts =
            [| $"{case}/raw.ll", textHash (artifact.RawLlvmText.Value |> Helpers.get)
               $"{case}/optimized.ll", textHash (artifact.LlvmText.Value |> Helpers.get) |]

        Array.append files texts
        |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

    let golden (repository: string) (task: string) =
        let path =
            Path.Combine(repository, "tests", "fixtures", "perf-parity", task + ".json")

        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText path)

    /// Compares one case's hashes with the task golden, or writes them under BUK_PARITY_CAPTURE.
    let check repository task case (actual: (string * string) array) =
        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                golden repository task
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
          "modules-three" ]
        |> Seq.map (fun case -> [| box case |])

    [<Theory; MemberData(nameof NativeOutputParityTests.Dogfood); Trait("Category", "Native")>]
    member _.``T1.11 dogfood objects, executables and LLVM texts equal the parent goldens``(package: string) =
        let manifest = TrackedPackages.copy (repository ()) package

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let output = Path.Combine(Path.GetDirectoryName manifest, "out")
        let artifact = Service.buildInspected manifest output |> Helpers.get
        NativeOutputParity.check (repository ()) "t1-11" package (NativeOutputParity.hashes package output artifact)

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
            NativeOutputParity.check (repository ()) "t1-11" key (NativeOutputParity.hashes key output artifact))
