// What this file is:
// Mode-parity tests of the verification policy (PERF-VERIFY-001 T3.6; decisions VC1, CORPUS1).
// `ModeParityTests` is one xUnit class.
// What it does:
// Builds each program in process twice, with requests that differ only in BUK_VERIFY (Production,
// then Paranoid), and compares the outcome: acceptance, the ordered diagnostics (ID, file and
// range), the object and executable bytes and every emitted `.bki` image. The pinned theory covers
// 53 representative corpus cases (run, fail, async, defer, generics; no exclusion) and the bsum
// dogfood program; the full entry, gated by BUK_MODE_PARITY_SCOPE, covers the whole corpus, the
// dogfood programs, every Std package and any package BUK_MODE_PARITY_PACKAGES names.
// Why and how:
// Production verifies SemanticGeneric and the Instantiated body (ruling R52) and trusts the
// admitted transforms after it, so it is sound only while no program differs from Paranoid (VC1).
// Each difference names the program and the first differing component.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module internal ModeParity =
    let private request (setting: string option) =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        variables.Remove "BUK_VERIFY_SHADOW_DIR" |> ignore

        match setting with
        | Some value -> variables["BUK_VERIFY"] <- value
        | None -> variables.Remove "BUK_VERIFY" |> ignore

        { request with
            Environment =
                BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                |> Helpers.get }

    let private sha256 (bytes: byte array) =
        Convert.ToHexString(SHA256.HashData bytes)

    // What one build produced, component by component (name, value).
    let private components setting (manifest: string) =
        let output =
            Path.Combine(Path.GetDirectoryName manifest, "parity-" + Guid.NewGuid().ToString("N"))

        let result =
            NativeBuild.buildWithOptionsFor (request setting) { Inspect = false } "baseline" manifest output

        let interfaces () =
            if Directory.Exists output then
                Directory.GetFiles(output, "*.bki", SearchOption.AllDirectories)
                |> Array.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
                |> Array.map (fun path -> $"bki {Path.GetFileName path}", sha256 (File.ReadAllBytes path))
                |> List.ofArray
            else
                []

        match result with
        | Ok artifact ->
            [ "outcome", "accepted"
              "object", ContentHash.value (NativeSupport.objectIdentity artifact.ObjectPaths)
              "executable", sha256 (File.ReadAllBytes artifact.ExecutablePath)
              "codegen", artifact.CodegenIdentity ]
            @ interfaces ()
        | Error(Helpers.Diagnosed diagnostics) ->
            ("outcome", "rejected")
            :: (diagnostics
                |> List.mapi (fun index diagnostic ->
                    $"diagnostic {index}",
                    $"{diagnostic.Id} {diagnostic.FileId |> Option.map SourceFileId.value} {diagnostic.Range}"))
            @ interfaces ()
        | Error failure -> [ "outcome", $"failure {failure}" ]

    /// The first component in which the Paranoid build differs from the Production build.
    let difference manifest =
        let production = components None manifest
        let paranoid = components (Some "paranoid") manifest

        if production = paranoid then
            None
        else
            let at (items: (string * string) list) index = List.tryItem index items

            [ 0 .. max production.Length paranoid.Length - 1 ]
            |> List.tryPick (fun index ->
                if at production index = at paranoid index then
                    None
                else
                    Some $"production {at production index} <> paranoid {at paranoid index}")

    /// The outcome class of one source program (a corpus header and body) under Production and
    /// Paranoid: accepted, rejected, or the failure class with an internal error's ID.
    let outcomeClasses (name: string) (source: string) =
        Helpers.withArtifactRoot ("parity-" + name) (fun root ->
            let caseDirectory = Path.Combine(root, "case")
            Directory.CreateDirectory caseDirectory |> ignore
            let casePath = Path.Combine(caseDirectory, name + ".buk")
            File.WriteAllText(casePath, source)

            let case =
                match Corpus.parse source with
                | Ok case -> case
                | Error problem -> failwithf "%s: invalid corpus header: %s" name problem

            let packageRoot = Path.Combine(root, "package")
            Directory.CreateDirectory packageRoot |> ignore
            let manifest = Corpus.writePackage packageRoot casePath case

            [ None; Some "paranoid" ]
            |> List.map (fun setting ->
                let output = Path.Combine(root, "out-" + Guid.NewGuid().ToString("N"))

                match
                    NativeBuild.buildWithOptionsFor (request setting) { Inspect = false } "baseline" manifest output
                with
                | Ok _ -> "accepted"
                | Error(Helpers.Diagnosed _) -> "rejected"
                | Error(CompilerInvariantFailure message) -> "internal compiler error " + message.Split(' ')[0]
                | Error failure -> $"failure {failure}"))

    /// A corpus case laid out as the corpus runner lays it out (header, dependencies, grants).
    let corpusDifference (path: string) =
        let casePath = Path.Combine(Corpus.directory (), path)

        let case =
            match Corpus.parse (File.ReadAllText(Corpus.headerFile casePath)) with
            | Ok case -> case
            | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

        Helpers.withArtifactRoot ("parity-" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant()) (fun root ->
            Corpus.writePackage root casePath case |> difference)

    /// A dogfood package, built from a private copy beside a private lib/.
    let trackedDifference (package: string) =
        TrackedPackages.copy (Helpers.repositoryRoot AppContext.BaseDirectory) package
        |> difference

    /// A Std package, built from the private lib/ copy that TrackedPackages lays out beside bsum.
    let stdDifference (name: string) =
        let bsum =
            TrackedPackages.copy (Helpers.repositoryRoot AppContext.BaseDirectory) "dogfood/bsum"

        let root =
            bsum |> Path.GetDirectoryName |> Path.GetDirectoryName |> Path.GetDirectoryName

        Path.Combine(root, "lib", name, "buk.toml") |> difference

[<Trait("Slice", "PERF-VERIFY-001"); Trait("Category", "ModeParity")>]
type ModeParityTests() =
    // Fifty representative corpus cases: run and fail, async, defer, generics, reclaim, views,
    // failure, patterns and text. Nothing is excluded; on a branch where a fact still waits to move
    // into SemanticGeneric, exactly its shadow-list cases differ (ruling R5).
    static member Cases: obj array seq =
        [ "run/basic-exit.buk"
          "run/callable-env-drop/async-call-result-copy.buk"
          "run/callable-env-drop/async-union-storage.buk"
          "run/closure-environment/async-closure-field-across-await.buk"
          "run/closure-environment/async-take-closure-call-result-across-await.buk"
          "run/memory-safety/g3b1-a02-async-aggregate-arg.buk"
          "run/memory-safety/lent-temporary-async-frame.buk"
          "run/recursive-storage/bounded-template-async-consumed.buk"
          "run/memory-safety/a37-registered-at-await.buk"
          "run/borrow-aliases/match-alias-defer.buk"
          "run/borrow-diagnostics/defer-safe-neighbor.buk"
          "run/borrow-fix-defer-alias/defer-alias-early-return-valid.buk"
          "run/borrow-fix-defer-alias/defer-alias-closure-write-valid.buk"
          "run/borrow-fix-defer-alias/defer-alias-failure-path-no-box-valid.buk"
          "run/generics/argument-snapshot-generic-later-change.buk"
          "run/generics/copy-bound-small-list.buk"
          "run/generics/default-generic-conformance-specialization.buk"
          "run/generics/generic-call-under-callable-and-list-operations.buk"
          "run/generics/copy-bound-closure-capture.buk"
          "run/failure/attempt-storage-result.buk"
          "run/views/callable-forwarded-view.buk"
          "run/text/display-signed-integer-boundaries.buk"
          "run/patterns/alternative-guard-armed-cleanup.buk"
          "run/store-reclaim/loop-restore-then-break.buk"
          "run/edge-reclaim/catch-handler-moves.buk"
          "fail/borrow-fix-g12/return-from-async-function.buk"
          "fail/callable-env-drop/async-loop-copy.buk"
          "fail/diagnostics/lock-guard-across-await.buk"
          "fail/memory-safety/a37-awaited-call-operand.buk"
          "fail/memory-safety/await-result-loan-write-next-statement.buk"
          "fail/borrow-fix-defer-alias/defer-alias-read-after-holder-write.buk"
          "fail/borrow-aliases/write-before-pending-defer.buk"
          "fail/memory-safety/split-source-defer-read.buk"
          "fail/memory-safety/g10b-add-outer-loop.buk"
          "run/borrow-fix-g1c2/runtime-spawn-direct-change-parent-write.buk"
          "fail/generics/argument-snapshot-generic-later-take-owned.buk"
          "fail/generics/copy-bound-atomic.buk"
          "fail/generics/catch-argument-handler-type.buk"
          "fail/failure/closure-list-failure.buk"
          "fail/views/callable-result-borrow-blocks-mutation.buk"
          "fail/views/look-argument-lent-and-changed.buk"
          "fail/match-coverage/catch-nested-case-missing.buk"
          "fail/store-reclaim/loop-break-before-restore.buk"
          "fail/memory-safety/a29-take-callable-before-exiting-argument.buk"
          "fail/use-after-take.buk"
          "fail/wrong-argument-type.buk"
          "fail/borrow-structure-live-pair-loan.buk"
          "fail/fixed-array-literal-codes.buk"
          "fail/try-for-unmarked.buk"
          "fail/derive-missing-field.buk"
          // R68: a Selectable body resolved Suspending whose Span crosses its await only
          // through a pending defer (return exit, fail exit, inner block).
          "fail/memory-safety/await-selectable-suspending-defer-span.buk"
          "fail/memory-safety/await-selectable-suspending-defer-span-on-fail.buk"
          "fail/memory-safety/await-selectable-suspending-defer-span-in-scope.buk"
          // R69: an exact conformance's awaited generic `Next` reads the bound member's result
          // type. Rejected since SCRATCH-CLAIM-CONTAINER-ESCAPE-001 (SEM351 at its Collect
          // call, BA8), so a revert of R69 makes both modes fail alike (MIR061): this pin only
          // keeps the two modes' rejections identical. The corpus expectation `SEM351 @ 62:27`
          // of this case and of fail/memory-safety/scratch-claim-container-collect guards R69.
          // CB1 would restore the run case.
          "fail/relations/confref-collect-forwarded-item-field-change-helper.buk" ]
        |> Seq.map (fun path -> [| box path |])

    [<Theory; MemberData(nameof ModeParityTests.Cases)>]
    member _.``Production and Paranoid build a corpus case identically``(path: string) =
        match ModeParity.corpusDifference path with
        | None -> ()
        | Some difference -> failwithf "%s: %s" path difference

    // ASYNC-GENERIC-CLOSURE-FRAME-001 (probe s16, a defect of the sprint base): a closure held in a
    // generic payload across an await breaks a frame fact. Paranoid's Primitive verifier reports
    // it (MIR051); Production skips that verifier and codegen's runtime plan finds the same broken
    // fact (CGN004). Both are internal compiler errors (exit 5), never an escaping exception
    // (FINAL-FACTS F2). The bug slice's fix replaces this pin with a run or fail corpus case.
    [<Fact>]
    member _.``a closure in a generic payload across an await is an internal compiler error in both policies``() =
        let source =
            String.concat
                "\n"
                [ "// corpus: run"
                  "// expect-exit: 42"
                  "// deps: Std.Kernel, Std.Runtime"
                  "module Main;"
                  "import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost};"
                  "type Look = func(): i32;"
                  "struct Box1[T] { V: T; }"
                  "func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 8, 8, 4096) catch { _ => trap, }; }"
                  "func Keep[C, T](runtime: Runtime[C], take v: T): T { let b = Box1[T] { V: take v }; await runtime.Yield(); return take b.V; }"
                  "func Serve[C](runtime: Runtime[C], seed: i32): i32 { let k = seed + 1; let f: Look = await Keep(runtime, [copy k] || k * 2); return f(); }"
                  "export func Main(in storage: Allocator): i32 { return RuntimeHost.Run(Config(), |runtime| await Serve(runtime, 20), in: storage) catch { _ => 0, }; }" ]

        Assert.Equal<string list>(
            [ "internal compiler error CGN004"; "internal compiler error MIR051" ],
            ModeParity.outcomeClasses "s16-closure-in-generic-box" source
        )

    [<Fact; Trait("Category", "Native")>]
    member _.``Production and Paranoid build bsum identically``() =
        match ModeParity.trackedDifference "dogfood/bsum" with
        | None -> ()
        | Some difference -> failwithf "dogfood/bsum: %s" difference

    // The integration writer's full comparison (ruling R5). BUK_MODE_PARITY_SCOPE is a comma list
    // of `corpus` (every corpus case), `dogfood` (bsum, Rift, Weave) and `std` (every lib/ package);
    // BUK_MODE_PARITY_PACKAGES adds manifests, `;`-separated (the 50k program, borrow-matrix sample
    // packages). Without either the entry compares nothing.
    [<Fact; Trait("Category", "ModeParityFull")>]
    member _.``Production and Paranoid build the selected scope identically``() =
        let setting name =
            Environment.GetEnvironmentVariable name
            |> Option.ofObj
            |> Option.map (fun value ->
                value.Split([| ','; ';' |], StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                |> List.ofArray)
            |> Option.defaultValue []

        let scope = setting "BUK_MODE_PARITY_SCOPE" |> Set.ofList
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let programs =
            [ if scope.Contains "corpus" then
                  for shard in 0 .. Corpus.shardCount - 1 do
                      for row in Corpus.shardCases shard do
                          let path = string row[0]
                          yield path, (fun () -> ModeParity.corpusDifference path)
              if scope.Contains "dogfood" then
                  for package in [ "dogfood/bsum"; "dogfood/Rift"; "dogfood/Weave" ] do
                      yield package, (fun () -> ModeParity.trackedDifference package)
              if scope.Contains "std" then
                  for directory in Directory.GetDirectories(Path.Combine(repository, "lib")) do
                      if File.Exists(Path.Combine(directory, "buk.toml")) then
                          let name = Path.GetFileName directory
                          yield "lib/" + name, (fun () -> ModeParity.stdDifference name)
              for manifest in setting "BUK_MODE_PARITY_PACKAGES" do
                  yield manifest, (fun () -> ModeParity.difference manifest) ]

        let differences =
            programs
            |> List.choose (fun (name, difference) -> difference () |> Option.map (fun found -> $"{name}: {found}"))

        Assert.True(differences.IsEmpty, String.concat Environment.NewLine differences)
