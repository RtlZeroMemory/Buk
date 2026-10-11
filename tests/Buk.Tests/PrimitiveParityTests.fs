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
// re-captured only under a decided change (plan §10.1: FP1, RA1, ID1, DS1, CS-NATIVE2).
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

    /// The pinned cases of a task and their parent-commit fingerprints.
    let golden task : Map<string, string> =
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(goldenFile task))
        |> Seq.map (fun entry -> entry.Key, entry.Value)
        |> Map.ofSeq

    /// A task's golden followed by decided deltas, which only replace pinned cases (`#` keys
    /// are a delta's notes): `confref1-over-t3-3` replaces the cases whose source CONFREF1
    /// migrated.
    let goldenChain (tasks: string list) =
        tasks.Tail
        |> List.fold
            (fun (values: Map<string, string>) delta ->
                golden delta
                |> Map.filter (fun key _ -> not (key.StartsWith '#'))
                |> Map.fold
                    (fun values key value ->
                        Assert.True(Map.containsKey key values, $"golden delta {delta} adds {key}")
                        Map.add key value values)
                    values)
            (golden tasks.Head)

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
        Assert.Equal(
            PrimitiveParity.goldenChain [ "t1-4"; "t4-5-over-t1-4" ] |> Map.find path,
            PrimitiveParity.primitiveFingerprint path
        )

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type DeferPlanParityTests() =
    static member Cases: obj array seq =
        PrimitiveParity.golden "t3-2"
        |> Map.toSeq
        |> Seq.map (fun (path, _) -> [| box path |])

    [<Theory; MemberData(nameof DeferPlanParityTests.Cases)>]
    member _.``a defer, use or await case's Primitive MIR fingerprint equals its parent-commit golden``(path: string) =
        Assert.Equal(
            PrimitiveParity.goldenChain [ "t3-2"; "t4-5-over-t3-2" ] |> Map.find path,
            PrimitiveParity.primitiveFingerprint path
        )

[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type ReclaimPlanParityTests() =
    static member Cases: obj array seq =
        PrimitiveParity.golden "t3-3"
        |> Map.toSeq
        |> Seq.map (fun (path, _) -> [| box path |])

    [<Theory; MemberData(nameof ReclaimPlanParityTests.Cases)>]
    member _.``a scratch or reclaim case's Primitive MIR fingerprint equals its parent-commit golden``(path: string) =
        let expected =
            PrimitiveParity.goldenChain [ "t3-3"; "confref1-over-t3-3"; "t4-5-over-t3-3" ]
            |> Map.find path

        let actual = PrimitiveParity.primitiveFingerprint path
        Assert.True((expected = actual), $"{path}: {actual} differs from golden {expected}")
