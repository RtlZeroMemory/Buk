// What this file is:
// PERF-REDUNDANT-001 T1.7 evidence for the binder's interface implementation requests.
// What it does:
// Builds one executable that depends on every Std package, and a library whose local
// conformances implement a method-generic interface slot with its consumer, and compares every
// published `.bki` projection payload and object with tests/fixtures/perf-parity/t1-7.json; pins
// the set of implementation applications a method-generic slot call requests; compiles a consumer
// of Std's DisplayFormat on the source path and again source-free against the published bundles.
// Why and how:
// A call to a method-generic interface slot requests the slot's application; the post-pass
// (DeclarationCompletion.completeInterfaceDependencies) requests the one implementation that
// conformance selection chooses. Removing the binder's former eager request of every local
// conformance's same-named member (FB4) leaves every `.bki` payload unchanged; `.bki` files are
// compared without the per-process signature envelope (the manifest's `authority` and `signature`
// rows, which Projection.physicalContentIdentity excludes, ruling R17). Objects are compared by
// their bytes. The golden holds the parent commit's hashes; an object whose private
// assembler-local function labels (`.Lbuk_fn_N`) the removal renumbers keeps the parent hash
// under `<name>#parent` and the current hash under `<name>`, with the reason under
// `#accepted-delta` (decision FB4-OBJ). BUK_PARITY_CAPTURE=<directory> writes the hashes (and a
// copy of every hashed file) there instead of comparing; that is how a golden is produced.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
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

    let private fileHash (path: string) =
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes path)).ToLowerInvariant()

    /// The `.bki` payloads and objects in `output` whose file names `select` admits, keyed
    /// `<prefix><file name>`.
    let hashes (prefix: string) (select: string -> bool) (output: string) =
        Directory.GetFiles output
        |> Array.filter (fun path ->
            let extension = Path.GetExtension path
            (extension = ".bki" || extension = ".obj") && select (Path.GetFileName path))
        |> Array.map (fun path ->
            let name = prefix + Path.GetFileName path

            if Path.GetExtension path = ".bki" then
                name, path, payloadHash path
            else
                name, path, fileHash path)
        |> Array.sortWith (fun (left, _, _) (right, _, _) -> String.CompareOrdinal(left, right))

    let private goldenPath (repository: string) =
        Path.Combine(repository, "tests", "fixtures", "perf-parity", "t1-7.json")

    /// Compares `actual` with the golden's entries under `prefix` (keys without `#`), or writes
    /// them, with a copy of each hashed file, under BUK_PARITY_CAPTURE.
    let check (repository: string) (prefix: string) (actual: (string * string * string) array) =
        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(goldenPath repository))
                |> Seq.filter (fun entry ->
                    entry.Key.StartsWith(prefix, StringComparison.Ordinal)
                    && not (entry.Key.Contains '#'))
                |> Seq.map (fun entry -> entry.Key, entry.Value)
                |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            Assert.NotEmpty expected
            Assert.Equal<(string * string) array>(expected, actual |> Array.map (fun (name, _, hash) -> name, hash))
        | directory ->
            let files = Path.Combine(directory, "files")
            Directory.CreateDirectory files |> ignore
            let values = Dictionary<string, string>(StringComparer.Ordinal)

            for name, path, hash in actual do
                values[name] <- hash
                File.Copy(path, Path.Combine(files, name.Replace('/', '_')), true)

            File.WriteAllText(
                Path.Combine(directory, "t1-7-" + prefix.TrimEnd('/') + ".json"),
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )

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
    member _.``T1.7 every Std .bki payload and object equals the golden``() =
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
            InterfaceRequestParity.hashes
                "std/"
                (fun name -> name.StartsWith("Buk.Std.", StringComparison.Ordinal))
                output

        Assert.Equal(2 * packages.Length, actual.Length)
        InterfaceRequestParity.check (repository ()) "std/" actual

    // The FRONT review r1 repro (F1): a library whose local conformances, one of them generic,
    // implement a method-generic slot, called through a generic and directly.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``T1.7 a library implementing a method-generic slot matches the golden``() =
        let library =
            CapsuleChains.library
                "t17-probe"
                []
                "module Probe; export interface Sink { func Put(change self, value: i32); } export interface Visit { func Visit[S](self, change sink: S) requires S: Sink; } export struct Total { Value: i32; } conform Total to Sink { func Put(change self, value: i32) { self.Value = self.Value + value; } } export struct Small { Value: i32; } export struct Large { Value: i32; } export struct Wrap[T] { Inner: T; } conform Small to Visit { func Visit[S](self, change sink: S) requires S: Sink { S.Put(change sink, self.Value); } } conform Large to Visit { func Visit[S](self, change sink: S) requires S: Sink { S.Put(change sink, self.Value * 10); } } conform[T] Wrap[T] to Visit requires T: Visit { func Visit[S](self, change sink: S) requires S: Sink { self.Inner.Visit(change sink); } } export func Measure[T, S](value: T, change sink: S) requires T: Visit, S: Sink { value.Visit(change sink); } export func Direct(change total: Total) { let small = Small { Value: 1 }; small.Visit(change total); }"

        let consumer =
            "module Main; import Probe.{Total, Small, Large, Wrap, Measure, Direct}; export func Main(): i32 { var total = Total { Value: 0 }; Measure(Wrap[Large] { Inner: Large { Value: 4 } }, change total); Direct(change total); Measure(Small { Value: 1 }, change total); return total.Value; }"

        let _, output, built = CapsuleChains.build [ library ] consumer [ "t17-probe" ] []
        let artifact = built |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let actual =
            InterfaceRequestParity.hashes
                "probe/"
                (fun name -> not (name.StartsWith("Buk.Std.", StringComparison.Ordinal)))
                output

        InterfaceRequestParity.check (repository ()) "probe/" actual

    // A direct call on Small requests Small's implementation only, and a generic call requests no
    // implementation until instantiation selects one; the removed eager loop also requested
    // Large's and the symbolic Visit[S] of both conformances.
    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``T1.7 a method-generic slot call requests only the selected implementation``() =
        let source =
            "module Main; interface Sink { func Put(change self, value: i32); } interface Visit { func Visit[S](self, change sink: S) requires S: Sink; } struct Total { Value: i32; } conform Total to Sink { func Put(change self, value: i32) { self.Value = self.Value + value; } } struct Small { Value: i32; } struct Large { Value: i32; } conform Small to Visit { func Visit[S](self, change sink: S) requires S: Sink { S.Put(change sink, self.Value); } } conform Large to Visit { func Visit[S](self, change sink: S) requires S: Sink { S.Put(change sink, self.Value * 10); } } func Measure[T, S](value: T, change sink: S) requires T: Visit, S: Sink { value.Visit(change sink); } export func Main(): i32 { var total = Total { Value: 0 }; Measure(Small { Value: 40 }, change total); let direct = Small { Value: 2 }; direct.Visit(change total); return total.Value; }"

        let bound = Helpers.bind source |> Helpers.get
        let module' = bound.Module

        let typeName typeId =
            module'.Types
            |> List.tryFind (fun candidate -> candidate.TypeId = typeId)
            |> Option.map _.Name
            |> Option.defaultValue "<parameter>"

        let owners =
            module'.Conformances
            |> List.map (fun conformance -> conformance.ConformanceId, typeName conformance.TargetTypeId)
            |> Map.ofList

        let requested =
            module'.FunctionApplications
            |> List.choose (fun application ->
                module'.FunctionTemplates
                |> List.tryFind (fun template -> template.Function.FunctionId = application.TemplateFunctionId)
                |> Option.bind _.Function.ConformanceId
                |> Option.map (fun conformance ->
                    let arguments = application.Arguments |> List.map typeName |> String.concat ", "
                    $"{owners[conformance]}.Visit[{arguments}]"))
            |> List.distinct
            |> List.sort

        Assert.Equal<string list>([ "Small.Visit[Total]" ], requested)

    // A consumer conforms its own writer to TextWriter and calls the method-generic slot
    // DisplayFormat.Display[W] on Std's i32 and bool conformances; the implementations are chosen
    // in the post-pass, on the source path and against the published bundles only.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``T1.7 a source-free consumer calls DisplayFormat.Display through Std conformances``() =
        let consumer =
            "module Main; import Std.Kernel.Format.{DisplayFormat, TextWriter}; import Std.Kernel.{Never}; struct Sink { Count: usize; } conform Sink to TextWriter { type Error = Never; func Write(change self, text: StringView) fails Never { self.Count = self.Count + text.ByteLength(); } } func Show[T](value: T, change sink: Sink) requires T: DisplayFormat { value.Display(change sink); } export func Main(): i32 { var sink = Sink { Count: 0 }; let number: i32 = 12345; number.Display(change sink); Show(true, change sink); Show(-7, change sink); return match sink.Count { 11 => 42, _ => 1, }; }"

        CapsuleChains.assertBothPathsWith [] consumer [ "Std.Kernel" ] [ "Buk.Std.Kernel" ] [ "Buk.Std.Kernel", true ]
        |> ignore
