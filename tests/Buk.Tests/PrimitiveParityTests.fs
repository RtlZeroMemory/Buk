// What this file is:
// Primitive-phase parity tests for PERF-REDUNDANT-001 T1.4 (linear reclaim insertion and defer
// expansion) and PERF-VERIFY-001 T3.2/T3.3 (defer expansion and reclaim insertion from the
// MirDeferPlan and MirReclaimPlan plans). Each task's goldens are one xUnit class of the MIR domain.
// What it does:
// Compiles pinned corpus `run/` cases through the retained session to the Primitive phase and
// compares the StructuralFingerprint of each root body with the golden captured at the parent
// commit (tests/fixtures/perf-parity/<task>.json, `{ case: sha256 }`): t1-4, and t3-2 (every
// run case with a defer, a `use` sample and every await case) and t3-3 (every scratch case and
// the edge-reclaim, box-take, callable-env-drop and change-restore directories), captured at
// `efbff990`.
// Why and how:
// T1.4 removes repeated liveness work without changing a single Primitive instruction, so the
// sealed Primitive body (and its cleanup authority) must hash exactly as before. The goldens are
// re-captured only under a decided change (plan §10.1: FP1, RA1, ID1, DS1, CS-NATIVE2), once per
// sprint and in place (one golden set, no delta chain: PERF-IDENTITY-001 R90, R91); each file's
// `#decided-delta` note names the changes and the test that recomputes them.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.SourceSyntax
open Xunit

// PrimitiveParity owns golden reading and the Primitive fingerprint of one corpus case.
module internal PrimitiveParity =
    let goldenFile task =
        Path.Combine(
            Helpers.repositoryRoot AppContext.BaseDirectory,
            "tests",
            "fixtures",
            "perf-parity",
            task + ".json"
        )

    /// The pinned cases of a task and their golden fingerprints (`#` keys are the file's notes).
    let golden task : Map<string, string> =
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(goldenFile task))
        |> Seq.filter (fun entry -> not (entry.Key.StartsWith '#'))
        |> Seq.map (fun entry -> entry.Key, entry.Value)
        |> Map.ofSeq

    /// Writes a re-captured golden (`BUK_PERF_PARITY_CAPTURE=1`) and keeps the file's `#` notes,
    /// first and in file order. With `replace`, only `rows` change and every other row keeps its
    /// value and place (a capture of one group of the file); otherwise `rows` are all its rows.
    let writeGolden task replace (rows: (string * string) list) =
        let path = goldenFile task

        let current =
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText path)
            |> Seq.filter (fun entry -> replace || entry.Key.StartsWith '#')
            |> Seq.map (fun entry -> entry.Key, entry.Value)
            |> Seq.toList

        let output = Dictionary<string, string>()

        for key, value in current @ rows do
            output[key] <- value

        let options =
            JsonSerializerOptions(
                WriteIndented = true,
                NewLine = "\n",
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            )

        File.WriteAllText(path, JsonSerializer.Serialize(output, options) + "\n")

    /// A rejected case's decided text for the parity hashes (BP-R210): its diagnostics with the
    /// identity of each source they index (file id and content hash). A source's absolute path is
    /// not decided: it names this run's fresh artifact directory, so hashing it made every capture of
    /// a rejected case differ.
    let failureText (failure: CompilerFailure) =
        match failure with
        | PackageDiagnostics(sources, diagnostics) ->
            sprintf
                "PackageDiagnostics %A
%A"
                [ for source in sources -> Text.fileId source.Content, Text.hash source.Content ]
                diagnostics
        | other -> sprintf "%A" other

    /// Runs `body` over the retained session of corpus case `path`, built as the corpus runner
    /// builds it (same package, dependencies and authority grant), under a fresh artifact root.
    let caseSession (prefix: string) (path: string) (body: CompilerSession -> 'T) =
        let casePath = Path.Combine(Corpus.directory (), path)

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes(Corpus.headerFile casePath))
            |> Helpers.get

        let case =
            match Corpus.parse (Text.content source) with
            | Ok case -> case
            | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

        let name = prefix + "-" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant()

        Helpers.withArtifactRoot name (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let session, _ = PackageCompilation.createSession manifest |> Helpers.get
            body session)

    /// The StructuralFingerprint of corpus case `path`'s root Primitive body.
    let primitiveFingerprint path =
        caseSession "parity" path (fun session ->
            session.PrimitiveMir()
            |> Helpers.get
            |> Pipeline.fingerprint
            |> ContentHash.value)

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type PrimitiveParityTests() =
    static member Cases: obj array seq =
        PrimitiveParity.golden "t1-4"
        |> Map.toSeq
        |> Seq.map (fun (path, _) -> [| box path |])

    [<Theory; MemberData(nameof PrimitiveParityTests.Cases)>]
    member _.``a pinned corpus case's Primitive MIR fingerprint equals its parent-commit golden``(path: string) =
        let actual = PrimitiveParity.primitiveFingerprint path
        ParityRender.recapture "t1-4" path actual
        Assert.Equal(PrimitiveParity.golden "t1-4" |> Map.find path, actual)

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type DeferPlanParityTests() =
    static member Cases: obj array seq =
        PrimitiveParity.golden "t3-2"
        |> Map.toSeq
        |> Seq.map (fun (path, _) -> [| box path |])

    [<Theory; MemberData(nameof DeferPlanParityTests.Cases)>]
    member _.``a defer, use or await case's Primitive MIR fingerprint equals its parent-commit golden``(path: string) =
        let actual = PrimitiveParity.primitiveFingerprint path
        ParityRender.recapture "t3-2" path actual
        Assert.Equal(PrimitiveParity.golden "t3-2" |> Map.find path, actual)

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type ReclaimPlanParityTests() =
    static member Cases: obj array seq =
        PrimitiveParity.golden "t3-3"
        |> Map.toSeq
        |> Seq.map (fun (path, _) -> [| box path |])

    [<Theory; MemberData(nameof ReclaimPlanParityTests.Cases)>]
    member _.``a scratch or reclaim case's Primitive MIR fingerprint equals its parent-commit golden``(path: string) =
        let expected = PrimitiveParity.golden "t3-3" |> Map.find path

        let actual = PrimitiveParity.primitiveFingerprint path
        ParityRender.recapture "t3-3" path actual
        Assert.True((expected = actual), $"{path}: {actual} differs from golden {expected}")
