// What this file is:
// PERF-REDUNDANT-001 T1.7 evidence for the binder's interface implementation requests.
// What it does:
// Builds one executable that depends on every Std package and compares each Std `.bki` projection
// payload with the parent commit's golden tests/fixtures/perf-parity/t1-7.json; compiles a consumer
// of Std's DisplayFormat on the source path and again source-free against the published bundles.
// Why and how:
// A call to a method-generic interface slot requests the slot's application; the post-pass
// (DeclarationCompletion.completeInterfaceDependencies) requests the one implementation that
// conformance selection chooses. Removing the binder's former eager request of every local
// conformance's same-named member (FB4) must leave every `.bki` byte unchanged except the
// per-process signature envelope: the manifest's `authority` and `signature` rows, which
// Projection.physicalContentIdentity excludes (ruling R17). BUK_PARITY_CAPTURE=<directory> writes
// the hashes there instead of comparing; that is how the parent's golden is produced.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module internal InterfaceRequestParity =
    // The signature-free projection payload of a `.bki` this process signed: the manifest without
    // its `authority` and `signature` rows, plus every section's bytes.
    let payloadHash (path: string) =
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

    let goldenPath (repository: string) =
        Path.Combine(repository, "tests", "fixtures", "perf-parity", "t1-7.json")

[<Trait("Slice", "projection")>]
type InterfaceRequestTests() =
    static let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    // Every Std package that requests resolved authority in the all-Std graph.
    static let grants =
        [ yield! Helpers.platformAuthorityPackages
          yield! Helpers.threadAuthorityPackages ]
        |> List.distinct

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``T1.7 every Std .bki payload equals the parent golden``() =
        let packages =
            Directory.GetDirectories(Path.Combine(repository (), "lib"))
            |> Array.map Path.GetFileName
            |> Array.filter (fun name -> name.StartsWith("Std.", StringComparison.Ordinal))
            |> Array.sort
            |> List.ofArray

        let consumer = "module Main; export func Main(): i32 { return 42; }"
        let _, output, built = CapsuleChains.build [] consumer packages grants
        let artifact = built |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let actual =
            Directory.GetFiles(output, "Buk.Std.*.bki")
            |> Array.map (fun path -> Path.GetFileName path, InterfaceRequestParity.payloadHash path)
            |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

        Assert.Equal(packages.Length, actual.Length)

        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(InterfaceRequestParity.goldenPath (repository ()))
                )
                |> Seq.map (fun entry -> entry.Key, entry.Value)
                |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            Assert.Equal<(string * string) array>(expected, actual)
        | directory ->
            Directory.CreateDirectory directory |> ignore
            let values = Dictionary<string, string>(StringComparer.Ordinal)

            for name, hash in actual do
                values[name] <- hash

            File.WriteAllText(
                Path.Combine(directory, "t1-7.json"),
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )

    // A consumer conforms its own writer to TextWriter and calls the method-generic slot
    // DisplayFormat.Display[W] on Std's i32 and bool conformances; the implementations are chosen
    // in the post-pass, on the source path and against the published bundles only.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``T1.7 a source-free consumer calls DisplayFormat.Display through Std conformances``() =
        let consumer =
            "module Main; import Std.Kernel.Format.{DisplayFormat, TextWriter}; import Std.Kernel.{Never}; struct Sink { Count: usize; } conform Sink to TextWriter { type Error = Never; func Write(change self, text: StringView) fails Never { self.Count = self.Count + text.ByteLength(); } } func Show[T](value: T, change sink: Sink) requires T: DisplayFormat { value.Display(change sink); } export func Main(): i32 { var sink = Sink { Count: 0 }; let number: i32 = 12345; number.Display(change sink); Show(true, change sink); Show(-7, change sink); return match sink.Count { 11 => 42, _ => 1, }; }"

        CapsuleChains.assertBothPathsWith
            []
            consumer
            [ "Std.Kernel" ]
            [ "Buk.Std.Kernel" ]
            [ "Buk.Std.Kernel", true ]
        |> ignore
