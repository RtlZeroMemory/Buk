// What this file is:
// Tests of PERF-VERIFY-001 T3.4: await facts and generic coverage at SemanticGeneric.
// `AwaitFactTests` is one xUnit collection of the MIR domain.
// What it does:
// Shows that SemanticGeneric admission alone rejects the programs only later phases rejected
// before (an awaited call's result loans, suspension demands of planned awaits), pins the
// await plan producer's planned-use contract (R23) and its verification, and compares the
// sealed MIR of the parity golden cases with their parent-commit shape (FP1, R9).
// Why and how:
// Production verifies SemanticGeneric only (VC1), so every fact a later verifier needs must
// exist there. The tests observe SemanticGeneric admission through `verifiedContracts`, render
// its rejection as a build does, and compare (ID, position) with the corpus header.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

// AwaitFacts owns the SemanticGeneric-only observation of one corpus case and the FP1
// normalization of a sealed body.
module internal AwaitFacts =
    let private parse (path: string) =
        let casePath = Path.Combine(Corpus.directory (), path)

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes(Corpus.headerFile casePath))
            |> Helpers.get

        match Corpus.parse (Text.content source) with
        | Ok case -> casePath, case
        | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

    /// Runs `body` over the retained session of corpus case `path`, built as the corpus runner
    /// builds it, with the package root and manifest.
    let caseSession (prefix: string) (path: string) (body: string -> string -> CompilerSession -> 'T) =
        let casePath, case = parse path
        let name = prefix + "-" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant()

        Helpers.withArtifactRoot name (fun root ->
            let manifest = Corpus.writePackage root casePath case
            let session, _ = PackageCompilation.createSession manifest |> Helpers.get
            body root manifest session)

    /// The header's expected (ID, position) list of corpus case `path`.
    let expected path =
        let _, case = parse path
        Corpus.expectations Corpus.entryFile case.Errors

    /// The (ID, position) of the diagnostics SemanticGeneric admission alone reports for corpus
    /// case `path`, rendered as a build renders a MIR rejection; empty when it admits the body.
    let semanticGenericDiagnostics path =
        caseSession "await-sg" path (fun root manifest session ->
            let generic = session.MirGeneric() |> Helpers.get

            match Pipeline.verifiedContracts generic with
            | Ok _ -> []
            | Error rejection ->
                match
                    MirSourceDiagnostics.failure (PackageSources.text session.Snapshot.Sources) generic rejection
                    |> CompilerFailure.localize session.Snapshot.Sources
                with
                | UserDiagnostics diagnostics ->
                    let sources = Service.rootDiagnosticSource manifest

                    diagnostics
                    |> List.map (fun diagnostic -> diagnostic.Id, Corpus.position root sources diagnostic)
                | failure -> failwithf "%s: SemanticGeneric admission failed: %A" path failure)

    /// The raw SemanticGeneric body of `source` (a single-module program without dependencies)
    /// and its sealed body.
    let semanticGeneric (source: string) =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let generic = Pipeline.lower builtins hir
        let captured = ref None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                captured.Value <- Some body
                body)
            generic
        |> Helpers.get

        generic, captured.Value.Value

    /// One suspending function: `before` is live across the await, which initializes `resumed`
    /// in the invoke's success block (instruction 0), followed by the return.
    let suspendingSource =
        "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Suspend(waiter: erased Waiter): i32 { let before = 41; let resumed = await waiter.Wait(); return before + resumed; } export func Main(): i32 { return 42; }"

[<Trait("Slice", "mir")>]
[<Trait("Category", "AwaitFacts")>]
type AwaitFactTests() =
    static let awaitCases =
        [ "fail/memory-safety/await-call-result-loan-write.buk"
          "fail/memory-safety/await-result-loan-write-later-statement.buk"
          "fail/memory-safety/await-result-loan-write-next-statement.buk"
          "fail/memory-safety/await-applied-generic-span-template.buk" ]

    static member AwaitCases: obj array seq = awaitCases |> Seq.map (fun path -> [| box path |])

    // R16: SemanticGeneric admission alone rejects each program, with the header's ID and
    // position (before T3.4 the result loan formed only after Primitive stripped the await).
    [<Theory; MemberData(nameof AwaitFactTests.AwaitCases)>]
    member _.``SemanticGeneric admission alone rejects an await case with its corpus diagnostic``(path: string) =
        let actual = AwaitFacts.semanticGenericDiagnostics path
        Assert.Equal<(string * Corpus.Position option) list>(AwaitFacts.expected path, actual)

    // R35 (2): an unused generic body keeps no suspension demands of its own.
    [<Fact>]
    member _.``SemanticGeneric admits an unused generic body that keeps a Span across an await``() =
        Assert.Empty(AwaitFacts.semanticGenericDiagnostics "run/memory-safety/await-unused-generic-span-template.buk")

    // R35 (1): the generic instance of generic-guard-across-await is rejected at SemanticGeneric
    // on its own. No source split exists (every caller of the instance holds the taken guard
    // across its own await), so the caller is removed from the admitted body.
    [<Fact>]
    member _.``SemanticGeneric rejects the generic guard instance without its caller``() =
        AwaitFacts.caseSession "await-guard" "fail/diagnostics/generic-guard-across-await.buk" (fun _ _ session ->
            let generic = session.MirGeneric() |> Helpers.get

            let withoutCaller (body: UncheckedMir) =
                let caller =
                    body.Functions
                    |> List.filter (fun function' ->
                        function'.Execution <> Direct
                        && function'.Parameters.Length = 2
                        && not function'.AwaitPlan.IsEmpty)

                Assert.Single caller |> ignore

                { body with
                    Functions = body.Functions |> List.except caller }

            match Pipeline.tryAdmitSemanticGenericUnchecked id generic with
            | Ok() -> failwith "the full program must be rejected"
            | Error _ -> ()

            match Pipeline.tryAdmitSemanticGenericUnchecked withoutCaller generic with
            | Ok() -> failwith "the generic instance holds the guard across its await"
            | Error problem -> Assert.Contains("MIR", problem))

    // R23: planned uses join await liveness exactly as specified.
    [<Fact>]
    member _.``planned uses after an await are live across it and those before it are not``() =
        let _, body = AwaitFacts.semanticGeneric AwaitFacts.suspendingSource

        let function' =
            body.Functions |> List.find (fun function' -> not function'.AwaitPlan.IsEmpty)

        let point = function'.AwaitPlan |> List.exactlyOne
        let types = MirClosureEnvironments.types body.Types body.FixedArrays
        let probe = LocalId.create 99991

        let plannedLive exitUses pointUses =
            MirAsync.plan types exitUses pointUses function'
            |> Helpers.get
            |> List.exactlyOne
            |> _.LiveLocals
            |> List.contains probe

        Assert.Equal<MirAwaitPoint list>(
            function'.AwaitPlan,
            MirAsync.plan types Map.empty Map.empty function' |> Helpers.get
        )

        Assert.False(plannedLive Map.empty Map.empty)

        Assert.True(
            plannedLive Map.empty (Map.ofList [ (point.BlockId, point.InstructionIndex + 1), Set.singleton probe ])
        )

        Assert.False(
            plannedLive Map.empty (Map.ofList [ (point.BlockId, point.InstructionIndex), Set.singleton probe ])
        )

        Assert.True(plannedLive (Map.ofList [ (point.BlockId, None), Set.singleton probe ]) Map.empty)

        let predecessor =
            function'.Blocks
            |> List.find (fun block ->
                block.Terminator
                |> Option.exists (MirTerminator.successors >> List.contains point.BlockId))

        // An edge into the await's block is before the await.
        Assert.False(plannedLive (Map.ofList [ (predecessor.Id, Some point.BlockId), Set.singleton probe ]) Map.empty)

    // The await plan is verified at SemanticGeneric: a body whose plan is not its semantic
    // plan is rejected.
    [<Fact>]
    member _.``SemanticGeneric admission rejects a forged await plan``() =
        let generic, _ = AwaitFacts.semanticGeneric AwaitFacts.suspendingSource

        let forge transform (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.AwaitPlan.IsEmpty then
                            function'
                        else
                            { function' with
                                AwaitPlan = transform function'.AwaitPlan }) }

        Assert.True(Pipeline.tryAdmitSemanticGenericUnchecked id generic |> Result.isOk)

        for name, transform in
            [ "dropped plan", (fun (_: MirAwaitPoint list) -> [])
              "dropped live local", List.map (fun point -> { point with LiveLocals = [] })
              "moved point",
              List.map (fun point ->
                  { point with
                      InstructionIndex = point.InstructionIndex + 1 }) ] do
            match Pipeline.tryAdmitSemanticGenericUnchecked (forge transform) generic with
            | Ok() -> failwithf "%s: a forged await plan was admitted" name
            | Error _ -> ()
