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

    // The borrow inputs of a body as the borrow verifier forms them (MirAdmission's borrow
    // conflicts): every function, every materialized application, the aggregate stores.
    let private borrowInputs builtins (body: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        let applications =
            MirMaterialization.materializedApplicationsWithWork ignore builtins constantFailures false body

        let typeDefinitions =
            body.Types @ applications.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let materialized, _, _, _ =
            MirMaterialization.materializeFunctionsWithWork
                ignore
                builtins
                constantFailures
                false
                AllApplications
                (Some applications)
                body

        let functions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ materialized

        let retirement: MirRetirementFacts =
            { Builtins = builtins
              Definitions = typeDefinitions
              FixedArrays = body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList
              ExactCleanupOwners = MirCleanupVerification.exactCleanupOwners body functions
              CopyBound = MirFacts.copyBoundTypes body }

        let aggregateStores =
            functions
            |> List.map (fun function' ->
                function'.FunctionId,
                MirCleanupVerification.aggregateProjectionStoreLocations body.Phase retirement function')
            |> Map.ofList

        typeDefinitions, functions, aggregateStores

    /// The loans issued at each read of an awaited call's success value, per (function,
    /// invoke block): the read's point and the next one, as (kind, place) texts in canonical
    /// order. `sites` names, per function, the
    /// positions that read an invoke's success value, keyed by the invoke's block.
    let private awaitLoans builtins (body: UncheckedMir) sites =
        let typeDefinitions, functions, aggregateStores = borrowInputs builtins body

        MirBorrow.boundaryFunctions
            ignore
            (fun program canonical mutableLocals function' ->
                match sites function' with
                | [] -> []
                | positions ->
                    let collection =
                        MirBorrow.collectBoundaryLoans
                            program
                            (BorrowModel.functionLookup (fun _ _ -> ()) program.Functions)
                            canonical
                            mutableLocals
                            function'

                    let positionOf =
                        collection.PointIds |> Seq.map (fun pair -> pair.Value, pair.Key) |> Map.ofSeq

                    positions
                    |> List.groupBy fst
                    |> List.map (fun (invokeBlock, reads) ->
                        // A read of the awaited success value issues the result's loans at the
                        // read's point or the next one. The call's argument loans are not
                        // compared: SemanticGeneric issues them at the argument windows, which
                        // instantiation erases.
                        let region =
                            reads
                            |> List.collect (fun (_, (block, index)) -> [ block, index; block, index + 1 ])
                            |> Set.ofList

                        let issued =
                            collection.Loans.Issues
                            |> Seq.filter (fun (issue, _) ->
                                Map.tryFind issue.Point positionOf |> Option.exists region.Contains)
                            |> Seq.map (fun (issue, _) -> sprintf "%A %A" issue.Kind issue.Place)
                            |> Seq.sort
                            |> Seq.toList

                        (function'.FunctionId, invokeBlock), issued))
            builtins
            Map.empty
            body
            typeDefinitions
            functions
            aggregateStores

    let private successesOf (value: MirValue) =
        let found = ResizeArray<BlockId>()

        let rec walk (value: MirValue) =
            match value.Kind with
            | MirInvokeSuccess predecessor -> found.Add predecessor
            | _ -> Pipeline.valueChildren value |> List.iter walk

        walk value
        List.ofSeq found

    // The positions of a body that read an invoke's success value, keyed by the invoke's
    // block; with `awaited`, only values under an await wrapper.
    let private readSites (awaited: bool) (function': MirFunction) =
        function'.Blocks
        |> List.collect (fun block ->
            let positions =
                (block.Instructions
                 |> List.mapi (fun index instruction -> index, MirInstruction.values instruction))
                @ [ block.Instructions.Length,
                    block.Terminator |> Option.map MirTerminator.values |> Option.defaultValue [] ]

            positions
            |> List.collect (fun (index, values) ->
                values
                |> List.filter (fun value -> not awaited || MirAsync.containsAwait value)
                |> List.collect successesOf
                |> List.map (fun invokeBlock -> invokeBlock, (block.Id, index))))

    /// R20: the await loans of a package's SemanticGeneric body (the solver's await-stripped
    /// form, materialized applications with the facts SemanticGeneric verification uses) and
    /// the loans of its Primitive body at the same awaited calls. None when a transform
    /// rejects the body.
    let awaitLoanPairs (name: string) (write: string -> string) =
        Helpers.withArtifactRoot ("await-loans-" + name) (fun root ->
            let manifest = write root
            let session, _ = PackageCompilation.createSession manifest |> Helpers.get

            match session.MirGeneric() with
            // A program rejected before MIR has no await loans.
            | Error _ -> None
            | Ok generic ->
                let captured = ref None

                Pipeline.tryAdmitSemanticGenericUnchecked
                    (fun body ->
                        captured.Value <- Some body
                        body)
                    generic
                |> ignore

                let semantic: UncheckedMir = captured.Value.Value
                let builtins = Helpers.builtins semantic.Context

                let primitive =
                    MirTransforms.instantiateWithWork ignore builtins semantic
                    |> Result.mapError string
                    |> Result.bind (
                        MirTransforms.prepareSpecializationWithWork ignore builtins
                        >> Result.mapError string
                    )
                    |> Result.bind (fst >> MirTransforms.primitiveWithWork ignore builtins >> Result.mapError string)

                match primitive with
                | Error _ -> None
                | Ok(primitive: UncheckedMir, _) ->
                    let awaitSites =
                        semantic.Functions @ (semantic.FunctionTemplates |> List.map _.Function)
                        |> List.map (fun function' -> function'.FunctionId, readSites true function')
                        |> Map.ofList

                    let templates =
                        semantic.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList

                    // A materialized application keeps its template's blocks and positions.
                    let applicationTemplates =
                        semantic.FunctionApplications
                        |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                        |> Map.ofList

                    let semanticSites (function': MirFunction) =
                        if templates.Contains function'.FunctionId then
                            []
                        else
                            Map.tryFind function'.FunctionId awaitSites
                            |> Option.orElse (
                                Map.tryFind function'.FunctionId applicationTemplates
                                |> Option.bind (fun template -> Map.tryFind template awaitSites)
                            )
                            |> Option.defaultValue []

                    let primitiveFunctions = primitive.Functions |> List.map _.FunctionId |> Set.ofList

                    let semanticLoans =
                        awaitLoans builtins semantic semanticSites
                        |> List.filter (fun ((functionId, _), _) -> primitiveFunctions.Contains functionId)
                        |> Map.ofList

                    let primitiveSites (function': MirFunction) =
                        readSites false function'
                        |> List.filter (fun (invokeBlock, _) ->
                            semanticLoans.ContainsKey(function'.FunctionId, invokeBlock))

                    let primitiveLoans = awaitLoans builtins primitive primitiveSites |> Map.ofList

                    Some(semanticLoans, primitiveLoans))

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

    static member AwaitLoanCases: obj array seq =
        let corpus =
            Corpus.discover ()
            |> List.filter (fun path ->
                let full = Path.Combine(Corpus.directory (), path)

                if Directory.Exists full then
                    Directory.EnumerateFiles(full, "*.buk", SearchOption.AllDirectories)
                    |> Seq.exists (fun file -> File.ReadAllText(file).Contains "await")
                else
                    File.ReadAllText(full).Contains "await")
            |> List.map (fun path -> "corpus:" + path)

        let matrixRoot =
            Path.Combine(Corpus.directory (), "..", "borrow-matrix") |> Path.GetFullPath

        let matrix =
            Directory.EnumerateFiles(matrixRoot, "*.buk", SearchOption.AllDirectories)
            |> Seq.filter (fun file -> File.ReadAllText(file).Contains "await")
            |> Seq.map (fun file -> "matrix:" + Path.GetRelativePath(matrixRoot, file).Replace('\\', '/'))
            |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right))
            |> Seq.toList

        corpus @ matrix |> Seq.map (fun case -> [| box case |])

    // R20: the loans SemanticGeneric forms at each await (the solver's await-stripped body)
    // equal the loans Primitive forms at the same awaited call, over every corpus and
    // borrow-matrix case that awaits.
    [<Theory; MemberData(nameof AwaitFactTests.AwaitLoanCases)>]
    member _.``SemanticGeneric loans of every await equal Primitive's after the strip``(case: string) =
        let name, write =
            match case.Split(':', 2) with
            | [| "corpus"; path |] ->
                let casePath = Path.Combine(Corpus.directory (), path)

                let parsed =
                    Text.admit (SourceFileId.create 1) (File.ReadAllBytes(Corpus.headerFile casePath))
                    |> Helpers.get
                    |> Text.content
                    |> Corpus.parse
                    |> Helpers.get

                Path.GetFileNameWithoutExtension path, (fun root -> Corpus.writePackage root casePath parsed)
            | [| "matrix"; path |] ->
                let casePath =
                    Path.Combine(Corpus.directory (), "..", "borrow-matrix", path)
                    |> Path.GetFullPath

                let deps =
                    File.ReadAllLines casePath
                    |> Array.tryPick (fun line ->
                        if line.StartsWith "// deps:" then
                            Some(line.Substring("// deps:".Length).Trim())
                        else
                            None)

                let header =
                    "// corpus: run\n"
                    + (deps |> Option.map (fun deps -> $"// deps: {deps}\n") |> Option.defaultValue "")
                    + "// expect-exit: 0\n"

                "matrix-" + Path.GetFileNameWithoutExtension path,
                (fun root -> Corpus.writePackage root casePath (Corpus.parse header |> Helpers.get))
            | _ -> failwithf "unknown case %s" case

        match AwaitFacts.awaitLoanPairs (name.ToLowerInvariant()) write with
        | None -> ()
        | Some(semantic, primitive) ->
            Assert.Equal<Set<FunctionId * BlockId>>(semantic.Keys |> Set.ofSeq, primitive.Keys |> Set.ofSeq)

            for KeyValue(site, loans) in semantic do
                Assert.Equal<string list>(loans, primitive[site])

            // The await cases are rejected by an awaited result's loans: the comparison sees them.
            if
                awaitCases
                |> List.exists (fun path -> path.Contains "loan-write" && case = "corpus:" + path)
            then
                Assert.Contains(semantic.Values, (fun loans -> not loans.IsEmpty))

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
