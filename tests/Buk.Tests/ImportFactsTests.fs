// What this file is:
// Per-bundle import-facts parity tests of PERF-PRODUCTS-001 T2.1. `ImportFactsTests` is one xUnit class.
// What it does:
// Builds a pinned sample of 30 corpus cases and bsum, Rift and Weave twice in one process through
// one private library memo and compares, for both builds, the root's selected imported declarations
// and loaded generic capsules, every published `.bki` payload, object and executable, and a failing
// case's rendered diagnostics with the golden `tests/fixtures/perf-parity/t2-1.json`.
// Why and how:
// Sharing per-bundle import facts across the compiles of a process must not change a byte (plan
// section 5, ruling R7). The golden was captured at the parent commit with this same test:
// BUK_PARITY_CAPTURE=<directory> writes one JSON per case there instead of comparing. The memo is
// private to this class, so the second build of a row is always served warm while the first sees
// whatever the earlier rows left.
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

module internal ImportFactsParity =
    let private sha256 (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    /// The one memo of the parity rows: Std compiles once, later rows and builds reuse it.
    let memo =
        lazy (LibraryCompilationMemo.create LibraryCompilationMemo.defaultCapacity)

    let session manifest =
        PackageCompilation.createSessionWithPolicyMeasured CancellationToken.None QueryLimits.defaults manifest true

    /// The root's selected imported declaration keys and loaded capsule hashes, in preparation order.
    let selection memo case manifest =
        let value =
            session manifest
            |> Result.bind (fun (session: CompilerSession, _) ->
                PackageCompilation.consumerImports
                    memo
                    CancellationToken.None
                    QueryLimits.defaults
                    (QueryExecutor(QueryLimits.defaults, measure = false))
                    session.Snapshot)
            |> function
                | Ok(_, prepared) ->
                    let declarations =
                        prepared.Compilation.Contracts |> List.map (_.DeclarationKey >> StableKey.value)

                    let capsules =
                        prepared.Compilation.Generics |> List.map (_.Hash >> ContentHash.value)

                    let authorities =
                        prepared.Compilation.GenericAuthorities
                        |> List.map (Projection.capsuleFacts >> _.Hash >> ContentHash.value)

                    String.concat "\n" (declarations @ [ "--" ] @ capsules @ [ "--" ] @ authorities)
                | Error failure -> failwithf "%s: import preparation failed: %A" case failure

        [| $"{case}/selection", sha256 value |]

    /// Builds into `output` through memo: published files on success, rendered diagnostics otherwise.
    let build memo case root manifest output =
        match NativeBuild.buildWithSessionMeasured memo { Inspect = false } (session manifest) true output false with
        | Ok _ -> NativeOutputParity.fileHashes case output
        | Error(UserDiagnostics diagnostics) ->
            let sources = Service.rootDiagnosticSource manifest
            [| $"{case}/diagnostics", sha256 (Corpus.describe root sources diagnostics) |]
        | Error failure -> [| $"{case}/failure", sha256 $"%A{failure}" |]

    /// Compares one case's hashes with the T2.1 golden, or writes them under BUK_PARITY_CAPTURE.
    let check case (actual: (string * string) array) =
        let actual =
            actual
            |> Array.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))

        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected =
                NativeOutputParity.golden (repository ()) "t2-1"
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

    /// Builds the case twice through memo; both builds and the selection must equal the golden.
    let twice memo case root manifest =
        let first = build memo case root manifest (Path.Combine(root, "out-first"))
        let second = build memo case root manifest (Path.Combine(root, "out-second"))
        Assert.Equal<(string * string) array>(first, second)
        Array.append (selection memo case manifest) first

[<Trait("Slice", "projection")>]
[<Trait("Category", "ImportFacts")>]
type ImportFactsTests() =

    static member Dogfood: obj array seq =
        [ "dogfood/bsum"; "dogfood/Rift"; "dogfood/Weave" ]
        |> Seq.map (fun case -> [| box case |])

    // A fixed sample: Std.Kernel-only run and fail cases, every common Std dependency set, and
    // package cases whose local libraries consume Std (several consumers of one bundle per build).
    static member CorpusSample: obj array seq =
        [ "run/borrow-aliases/arm-change-mutview-field-return.buk"
          "run/borrow-fix-g4b2b3/g4b2b3-vo-span-tuple-binding.buk"
          "run/borrow-typed-edges/iface-bounded-result-coerced.buk"
          "run/interpolation/public-radix-0-panics.buk"
          "run/memory-safety/carried-loan-stated-retention-no-store.buk"
          "run/memory-safety/g11c/excl-interface-result-control.buk"
          "run/memory-safety/g3b4-fr27-order-copy-reversed.buk"
          "run/memory-safety/g9b-valid-take-nested-whole-field-store.buk"
          "run/memory-safety/take-inline-view-beside-view.buk"
          "run/recursive-storage/owned-callable-field-node.buk"
          "run/store-reclaim/loop-restore-then-break.buk"
          "fail/borrow-aliases/alias-write-live-closure.buk"
          "fail/borrow-precision/f18-range-name-without-import.buk"
          "fail/memory-safety-003/api-set-receiver-window-change.buk"
          "fail/memory-safety/carried-loan-conformance-index-store-unstated.buk"
          "fail/memory-safety/g11b/stored-slice-match-change.buk"
          "fail/memory-safety/g3c-bounded-discard-call.buk"
          "run/borrow-aliases/c03-var-holder-is-token-let-alias-look.buk"
          "run/borrow-cleanup/ib01-is-borrowed-owner.buk"
          "run/borrow-fix-g1c/generic-consume-outcome.buk"
          "run/borrow-fix-g1c2/thread-scope-send-failure.buk"
          "run/borrow-fix-g1c2/runtime-spawn-direct-view-parent-write.buk"
          "run/closure-environment/a35-await-taken-callable-use.buk"
          "run/box-take/two-boxes-each-once.buk"
          "run/failure/fallible-main-display-owned.buk"
          "run/interpolation/bare-defaults-and-maximum-precision.buk"
          "run/io-lines/growing-across-reads.buk"
          "run/modules-dependency-imports"
          "run/borrow-cleanup/published-generic"
          "run/modules-dependency-same-name" ]
        |> Seq.map (fun case -> [| box case |])

    [<Theory; MemberData(nameof ImportFactsTests.CorpusSample); Trait("Category", "Native")>]
    member _.``T2.1 corpus sample selections and outputs equal the parent golden, cold and warm``(path: string) =
        let casePath = Path.Combine(Corpus.directory (), path)
        let header = Corpus.headerFile casePath

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes header) |> Helpers.get

        let case = Corpus.parse (Text.content source) |> Helpers.get
        let key = "corpus/" + path

        Helpers.withArtifactRoot "import-facts-parity" (fun root ->
            let manifest = Corpus.writePackage root casePath case

            ImportFactsParity.twice ImportFactsParity.memo.Value key root manifest
            |> ImportFactsParity.check key)

    [<Theory; MemberData(nameof ImportFactsTests.Dogfood); Trait("Category", "Native")>]
    member _.``T2.1 dogfood selections and outputs equal the parent golden, cold and warm``(package: string) =
        let manifest = TrackedPackages.copy (ImportFactsParity.repository ()) package

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let root = Path.GetDirectoryName manifest

        ImportFactsParity.twice ImportFactsParity.memo.Value package root manifest
        |> ImportFactsParity.check package
