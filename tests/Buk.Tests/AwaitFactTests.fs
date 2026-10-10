// What this file is:
// Tests of PERF-VERIFY-001 T3.4: await facts and generic coverage at SemanticGeneric.
// `AwaitFactTests` is one xUnit collection of the MIR domain.
// What it does:
// Shows that SemanticGeneric admission alone rejects the programs only later phases rejected
// before (an awaited call's result loans, suspension demands of planned awaits), pins the
// await plan producer's planned-use contract (R23) and its verification, and compares the
// sealed MIR of the parity golden cases with their parent-commit shape (FP1, R9). Pins the
// functions instantiation reports as rewritten and the scoped Instantiated verifier (R52).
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
    let private semanticGenericDiagnosticsOf root manifest (session: CompilerSession) =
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
            | failure -> failwithf "%s: SemanticGeneric admission failed: %A" manifest failure

    let semanticGenericDiagnostics path =
        caseSession "await-sg" path semanticGenericDiagnosticsOf

    /// The package name and writer of borrow-matrix file `path` (relative to the matrix root),
    /// written as a corpus run case with the file's dependencies.
    let matrixPackage (path: string) =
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

    /// The diagnostics SemanticGeneric admission alone reports for borrow-matrix file `path`
    /// and the diagnostics its build reports, both as (ID, position).
    let matrixDiagnostics (path: string) =
        let name, write = matrixPackage path

        Helpers.withArtifactRoot ("await-sg-" + name.ToLowerInvariant()) (fun root ->
            let manifest = write root
            let session, _ = PackageCompilation.createSession manifest |> Helpers.get
            let semantic = semanticGenericDiagnosticsOf root manifest session

            let built =
                match Service.build manifest (Path.Combine(root, "out")) with
                | Error(UserDiagnostics diagnostics) ->
                    let sources = Service.rootDiagnosticSource manifest

                    diagnostics
                    |> List.map (fun diagnostic -> diagnostic.Id, Corpus.position root sources diagnostic)
                | Ok _ -> []
                | Error failure -> failwithf "%s: build failed: %A" path failure

            semantic, built)

    /// R52: the SemanticGeneric body of corpus case `path` (as SemanticGeneric admission
    /// receives it), its Instantiated body and the functions instantiation reports; None when
    /// the case is rejected before MIR or by instantiation itself.
    let instantiationScope path =
        caseSession "instantiation-scope" path (fun _ _ session ->
            match session.MirGeneric() with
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

                match MirTransforms.instantiateWithWork ignore builtins semantic with
                | Error _ -> None
                | Ok(instantiated, rewritten) -> Some(semantic, instantiated, rewritten))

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

                let instantiated = MirTransforms.instantiateWithWork ignore builtins semantic

                let primitive =
                    instantiated
                    |> Result.map fst
                    |> Result.bind (
                        MirTransforms.prepareSpecializationWithWork ignore builtins
                        >> Result.mapError string
                    )
                    |> Result.bind (fst >> MirTransforms.primitiveWithWork ignore builtins >> Result.mapError string)

                match instantiated, primitive with
                | Error _, _
                | _, Error _ -> None
                | Ok(instantiated: UncheckedMir, rewritten), Ok(primitive: UncheckedMir, _) ->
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

                    // An awaited interface invoke that instantiation resolved to a concrete
                    // method (resolveInterfaceCalls): the slot and the method contracts are
                    // unordered (R50, CONFREF1), so the Instantiated verifier checks the
                    // function (R52) and the site is compared by its membership in the
                    // rewritten set instead.
                    let blockTerminator (function': MirFunction) invokeBlock =
                        function'.Blocks
                        |> List.tryFind (fun block -> block.Id = invokeBlock)
                        |> Option.bind _.Terminator

                    let interfaceInvoke terminator =
                        match terminator with
                        | Some(MirInterfaceInvoke _)
                        | Some(MirInterfaceInvokeNoPanic _)
                        | Some(MirInterfaceInvokePanic _)
                        | Some(MirInterfaceInvokeFailurePanic _) -> true
                        | _ -> false

                    let sources =
                        semantic.Functions @ (semantic.FunctionTemplates |> List.map _.Function)
                        |> List.map (fun function' -> function'.FunctionId, function')
                        |> Map.ofList

                    let instantiatedById =
                        instantiated.Functions
                        |> List.map (fun function' -> function'.FunctionId, function')
                        |> Map.ofList

                    let devirtualized =
                        semanticLoans.Keys
                        |> Seq.filter (fun (functionId, invokeBlock) ->
                            let source =
                                Map.tryFind functionId sources
                                |> Option.orElse (
                                    Map.tryFind functionId applicationTemplates
                                    |> Option.bind (fun template -> Map.tryFind template sources)
                                )

                            source
                            |> Option.exists (fun source -> interfaceInvoke (blockTerminator source invokeBlock))
                            && Map.tryFind functionId instantiatedById
                               |> Option.exists (fun function' ->
                                   not (interfaceInvoke (blockTerminator function' invokeBlock))))
                        |> Set.ofSeq

                    Some(semanticLoans, primitiveLoans, rewritten, devirtualized))

    /// One suspending function: `before` is live across the await, which initializes `resumed`
    /// in the invoke's success block (instruction 0), followed by the return.
    let suspendingSource =
        "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Suspend(waiter: erased Waiter): i32 { let before = 41; let resumed = await waiter.Wait(); return before + resumed; } export func Main(): i32 { return 42; }"

// AwaitShape owns the FP1 (R9) comparison form of a sealed MIR body: the StructuralFingerprint of
// its authority and body with each function's await field left out (AwaitPlan since T3.4, Frame
// before it). Read by reflection, so the same code hashes a parent body and a head body, and the
// two are equal exactly when they differ only by the decided shape change.
module internal AwaitShape =
    let private functionFields =
        Microsoft.FSharp.Reflection.FSharpType.GetRecordFields(
            typeof<MirFunction>,
            System.Reflection.BindingFlags.Public
            ||| System.Reflection.BindingFlags.NonPublic
        )

    let private awaitField (name: string) = name = "AwaitPlan" || name = "Frame"

    let private withoutAwait (function': MirFunction) : obj array =
        Array.zip
            functionFields
            (Microsoft.FSharp.Reflection.FSharpValue.GetRecordFields(
                function',
                System.Reflection.BindingFlags.Public
                ||| System.Reflection.BindingFlags.NonPublic
            ))
        |> Array.filter (fun (field, _) -> not (awaitField field.Name))
        |> Array.map snd

    let private templateWithoutAwait (template: MirFunctionTemplate) : obj array =
        Microsoft.FSharp.Reflection.FSharpValue.GetRecordFields(
            template,
            System.Reflection.BindingFlags.Public
            ||| System.Reflection.BindingFlags.NonPublic
        )
        |> Array.map (function
            | :? MirFunction as function' -> box (withoutAwait function')
            | other -> other)

    /// The await-shape-free fingerprint of a sealed body (any phase).
    let fingerprint (admitted: obj) =
        let _, fields =
            Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(
                admitted,
                admitted.GetType(),
                System.Reflection.BindingFlags.Public
                ||| System.Reflection.BindingFlags.NonPublic
            )

        let body = fields[2] :?> UncheckedMir

        StructuralFingerprint.ofValue (
            fields[1],
            { body with
                Functions = []
                FunctionTemplates = [] },
            body.Functions |> List.map withoutAwait,
            body.FunctionTemplates |> List.map templateWithoutAwait
        )
        |> ContentHash.value

    /// Every sealed-MIR golden row of the parity fixtures (t1-4 Primitive, t1-6 Specialized,
    /// t1-5 SemanticGeneric and Instantiated) with its await-shape-free fingerprint.
    let rows (materializationSources: (string * string) list) =
        let corpus task (admitted: CompilerSession -> obj) =
            PrimitiveParity.golden task
            |> Map.toList
            |> List.map (fun (path, _) ->
                $"{task}/{path}", PrimitiveParity.caseSession ("fp1-" + task) path (admitted >> fingerprint))

        let sources =
            materializationSources
            |> List.collect (fun (name, source) ->
                // A source the pinned test cannot compile has no row (as in t1-5).
                try
                    let bound = Helpers.bind source |> Helpers.get
                    let builtins = Helpers.builtins bound.Module.Context
                    let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
                    let generic = Pipeline.lower builtins hir
                    let instantiated = Pipeline.instantiate generic |> Helpers.get

                    [ $"t1-5/{name}/generic", fingerprint (box generic)
                      $"t1-5/{name}/instantiated", fingerprint (box instantiated) ]
                with _ ->
                    [])

        corpus "t1-4" (fun session -> session.PrimitiveMir() |> Helpers.get |> box)
        @ corpus "t1-6" (fun session -> session.SpecializedMir() |> Helpers.get |> box)
        @ sources

// InstantiationScope owns the R52 observation: a corpus case's SemanticGeneric body, its
// Instantiated body and the functions instantiation reports as rewritten.
module internal InstantiationScope =
    /// A generic application whose interface call instantiation devirtualizes, beside a
    /// concrete function and a conformance method instantiation leaves as they are.
    let source =
        "module Main; interface Size { func Size(self): i32; } struct Crate { Value: i32; } conform Crate to Size { func Size(self): i32 { return self.Value; } } func Measure[T](item: T): i32 requires T: Size { return item.Size(); } func Plain(value: i32): i32 { return value + 1; } export func Main(): i32 { let crate = Crate { Value: 40 }; return Plain(Measure(crate)) + 1; }"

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

    // R38: the borrow-matrix awaits whose rejection only a later phase produced at the parent,
    // with the parent's diagnostics (line:column of src/main.buk).
    static member RoutedMatrixCases: obj array seq =
        [ "g2b2/rr15b-generic-iterator-pull.buk", "SEM202 30:1; SEM202 30:1; SEM202 34:17"
          "g2b2/rr15b-pull-item-kept-across-write.buk", "SEM202 26:1; SEM202 26:1; SEM202 30:17; SEM202 31:5"
          "g2b2/rr15d-generic-iterator-first-item.buk", "SEM202 26:5" ]
        |> Seq.map (fun (path, expected) -> [| box path; box expected |])

    // SemanticGeneric admission alone reports exactly the parent's diagnostics, which the build
    // still reports.
    [<Theory; MemberData(nameof AwaitFactTests.RoutedMatrixCases)>]
    member _.``SemanticGeneric admission alone rejects a routed matrix await with the parent's diagnostics``
        (path: string, expected: string)
        =
        let semantic, built = AwaitFacts.matrixDiagnostics path

        let parent =
            expected.Split("; ")
            |> Array.map (fun row ->
                match row.Split(' ', ':') with
                | [| id; line; column |] -> id, Some("src/main.buk", int line, int column)
                | _ -> failwithf "invalid expectation %s" row)
            |> List.ofArray

        Assert.Equal<(string * Corpus.Position option) list>(parent, built)
        Assert.Equal<(string * Corpus.Position option) list>(parent, semantic)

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
    // borrow-matrix case that awaits. An awaited interface invoke that instantiation
    // devirtualized is verified by the narrowed Instantiated verifier instead (R50, R52): its
    // function must be in instantiation's rewritten set.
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
            | [| "matrix"; path |] -> AwaitFacts.matrixPackage path
            | _ -> failwithf "unknown case %s" case

        match AwaitFacts.awaitLoanPairs (name.ToLowerInvariant()) write with
        | None -> ()
        | Some(semantic, primitive, rewritten, devirtualized) ->
            Assert.Equal<Set<FunctionId * BlockId>>(semantic.Keys |> Set.ofSeq, primitive.Keys |> Set.ofSeq)

            for KeyValue(site, loans) in semantic do
                if devirtualized.Contains site then
                    Assert.Contains(fst site, rewritten)
                else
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

// R52: instantiation reports the functions whose Instantiated form can differ from their
// SemanticGeneric form, and the Instantiated verifier can be narrowed to them.
[<Trait("Slice", "mir")>]
[<Trait("Category", "InstantiationScope")>]
type InstantiationScopeTests() =
    static let verify scope builtins body =
        MirVerification.verifyScopedWithStructures
            scope
            (MirFacts.functionStructures ())
            (MirContracts.sourceMetadata ())
            None
            None
            ignore
            Instantiated
            builtins
            Map.empty
            Map.empty
            Set.empty
            Map.empty
            Set.empty
            Map.empty
            Map.empty
            Set.empty
            Set.empty
            Set.empty
            Map.empty
            body

    static member CorpusCases: obj array seq =
        Corpus.discover () |> Seq.map (fun path -> [| box path |])

    // Every function whose Instantiated record differs structurally from its SemanticGeneric
    // record (await plans aside: instantiation re-plans every body) and every materialized
    // application is in the reported set.
    [<Theory; MemberData(nameof InstantiationScopeTests.CorpusCases)>]
    member _.``Instantiation reports every function it changed``(path: string) =
        match AwaitFacts.instantiationScope path with
        | None -> ()
        | Some(semantic, instantiated, rewritten) ->
            let originals =
                semantic.Functions
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            for function' in instantiated.Functions do
                let changed =
                    match Map.tryFind function'.FunctionId originals with
                    | None -> true
                    | Some original -> { function' with AwaitPlan = [] } <> { original with AwaitPlan = [] }

                if changed then
                    Assert.True(
                        Set.contains function'.FunctionId rewritten,
                        $"{path}: function {FunctionId.value function'.FunctionId} changed but is not reported"
                    )

            Assert.True(Set.isSubset rewritten (instantiated.Functions |> List.map _.FunctionId |> Set.ofList))

    // A materialized application and a function that calls a devirtualized interface method
    // are reported; a function instantiation leaves as it is, and a conformance method, are not.
    [<Fact>]
    member _.``Instantiation reports applications and leaves untouched functions out``() =
        let _, semantic = AwaitFacts.semanticGeneric InstantiationScope.source
        let builtins = Helpers.builtins semantic.Context

        let instantiated, rewritten =
            MirTransforms.instantiateWithWork ignore builtins semantic |> Helpers.get

        // The functions whose source origin covers the declaration `func <declaration>`.
        let named (declaration: string) =
            let offset =
                InstantiationScope.source.IndexOf("func " + declaration) + "func ".Length

            instantiated.FunctionOrigins
            |> List.filter (fun origin ->
                origin.Origin.Start <= offset
                && offset < origin.Origin.Start + origin.Origin.Length)
            |> List.map _.FunctionId
            |> List.filter (fun id ->
                instantiated.Functions
                |> List.exists (fun function' -> function'.FunctionId = id))

        let originals = semantic.Functions |> List.map _.FunctionId |> Set.ofList

        let applications =
            instantiated.Functions
            |> List.map _.FunctionId
            |> List.filter (originals.Contains >> not)

        Assert.NotEmpty applications
        Assert.True(Set.isSubset (Set.ofList applications) rewritten)

        for name in [ "Plain(value"; "Size(self): i32 {" ] do
            let ids = named name
            Assert.NotEmpty ids
            Assert.All(ids, (fun id -> Assert.DoesNotContain(id, rewritten)))

    // The scope narrows the per-function checks: a forged function in scope is rejected, the
    // same forgery outside the scope is not visited.
    [<Fact>]
    member _.``Scoped Instantiated verification checks only the functions in scope``() =
        let _, semantic = AwaitFacts.semanticGeneric AwaitFacts.suspendingSource
        let builtins = Helpers.builtins semantic.Context

        let instantiated, _ =
            MirTransforms.instantiateWithWork ignore builtins semantic |> Helpers.get

        let suspending =
            instantiated.Functions
            |> List.find (fun function' -> not function'.AwaitPlan.IsEmpty)

        let others =
            instantiated.Functions
            |> List.map _.FunctionId
            |> List.filter ((<>) suspending.FunctionId)
            |> Set.ofList

        let forged =
            { instantiated with
                Functions =
                    instantiated.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = suspending.FunctionId then
                            { function' with AwaitPlan = [] }
                        else
                            function') }

        Assert.True(verify None builtins instantiated |> Result.isOk)
        Assert.True(verify (Some Set.empty) builtins instantiated |> Result.isOk)
        Assert.True(verify None builtins forged |> Result.isError)

        Assert.True(
            verify (Some(Set.singleton suspending.FunctionId)) builtins forged
            |> Result.isError
        )

        Assert.True(verify (Some others) builtins forged |> Result.isOk)

// FP1 (R9): the sealed-MIR parity goldens (t1-4, t1-5, t1-6) move only by T3.4's decided shape
// change. Their await-shape-free fingerprints equal those captured at the parent commit
// (tests/fixtures/perf-parity/t3-4.json, captured with this comparison form at efbff990).
[<Trait("Slice", "mir")>]
[<Trait("Category", "PerfParity")>]
type AwaitShapeParityTests() =
    [<Fact>]
    member _.``sealed MIR parity goldens differ from the parent only by the await shape``() =
        let parent = PrimitiveParity.golden "t3-4"
        let actual = AwaitShape.rows MaterializationParityTests.Sources |> Map.ofList
        Assert.Equal<Set<string>>(parent.Keys |> Set.ofSeq, actual.Keys |> Set.ofSeq)

        for KeyValue(row, hash) in parent do
            Assert.True((actual[row] = hash), $"{row}: {actual[row]} differs from the parent {hash}")

// T3.4 through a capsule: a consumer instantiates an imported generic body that awaits, on the
// source path and source-free; a consumer that applies the imported template with a Span kept
// across its await is rejected with SEM349 on both paths (R35: the consumer's own applications
// carry the template's suspension demands).
[<Trait("Slice", "mir")>]
[<Trait("Category", "AwaitFacts")>]
type AwaitCapsuleTests() =
    static let library =
        CapsuleChains.library
            "aw-later"
            [ "Std.Kernel"; "Std.Runtime" ]
            "module AwLater; import Std.Runtime.{Runtime}; export func Later[C](runtime: Runtime[C], n: i32): i32 { await runtime.Yield(); return n; } export func SumLater[C](runtime: Runtime[C], s: Span[u32]): i32 { await runtime.Yield(); if s.Count() == 1 { return 21; } return 0; }"

    static let host (import: string) =
        $"module Main; import Std.Runtime.{{Runtime, RuntimeConfig, RuntimeHost}}; import AwLater.{{{import}}}; func Config(): RuntimeConfig {{ return RuntimeConfig.Create(1, 8, 8, 4096) catch {{ _ => trap, }}; }} "

    static let accepted =
        host "Later"
        + "func Serve[C](runtime: Runtime[C]): i32 fails i32 { return await Later(runtime, 42); } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| try await Serve(runtime), in: storage) catch { _ => 0, }; }"

    static let crossing =
        host "SumLater"
        + "func Mk(in storage: Allocator): List[u32] { var l = List[u32].Create(4) catch { _ => panic, }; l.AddReserved(7); return l; } func Serve[C](runtime: Runtime[C], in storage: Allocator): i32 fails i32 { let l = Mk(); return (await SumLater(runtime, l.AsSpan())) * 2; } export func Main(in storage: Allocator): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| try await Serve(runtime, in: storage), in: storage) catch { _ => 0, }; }"

    static let rejectsWithSem349 (result: Result<'T, CompilerFailure>) =
        match result with
        | Error(UserDiagnostics diagnostics)
        | Error(PackageDiagnostics(_, diagnostics)) -> Assert.Contains("SEM349", diagnostics |> List.map _.Id)
        | Error failure -> failwithf "expected SEM349, got %A" failure
        | Ok _ -> failwith "a Span kept across an imported generic's await was accepted"

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported generic body that awaits instantiates on both paths and keeps its demands``() =
        let dependencies = [ "aw-later"; "Std.Kernel"; "Std.Runtime" ]
        let grants = Corpus.grantedPackages [ "Std.Kernel"; "Std.Runtime" ]

        let _, output =
            CapsuleChains.assertBothPathsWith
                [ library ]
                accepted
                dependencies
                grants
                [ "Buk.Std.Kernel", false; "Buk.Std.Runtime", true; "aw-later", true ]

        match
            CapsuleChains.sourceFree
                output
                [ "Buk.Std.Kernel", false; "Buk.Std.Runtime", true; "aw-later", true ]
                crossing
        with
        | Error(ConsumerDiagnostics diagnostics) -> Assert.Contains("SEM349", diagnostics |> List.map _.Id)
        | Error failure -> failwithf "expected SEM349 source-free, got %A" failure
        | Ok _ -> failwith "a Span kept across an imported generic's await was accepted source-free"

        let _, _, built = CapsuleChains.build [ library ] crossing dependencies grants
        rejectsWithSem349 built
