// What this file is:
// Tests of PERF-VERIFY-001 T3.4: await facts and generic coverage at SemanticGeneric.
// `AwaitFactTests` is one xUnit collection of the MIR domain.
// What it does:
// Shows that SemanticGeneric admission alone rejects the programs only later phases rejected
// before (an awaited call's result loans, suspension demands of planned awaits), pins the
// await plan producer's planned-use contract (R23) and its verification (the FP1 comparison of
// the parity goldens is SealedShape's, in ApplicationLocalsTests.fs). Pins the Selectable functions
// specialization resolves Suspending, for which SemanticGeneric takes no suspension demands (R21's
// fallback, R63), and that Production runs no Instantiated verification (R70).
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

        match Pipeline.verifiedContracts Paranoid generic with
        | Ok _ -> []
        | Error rejection ->
            match
                MirSourceDiagnostics.failure (PackageSources.text session.Snapshot.Sources) generic rejection
                |> CompilerFailure.localize session.Snapshot.Sources
            with
            | Helpers.DiagnosedIn(sources, diagnostics) ->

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
                | Error(Helpers.DiagnosedIn(sources, diagnostics)) ->

                    diagnostics
                    |> List.map (fun diagnostic -> diagnostic.Id, Corpus.position root sources diagnostic)
                | Ok _ -> []
                | Error failure -> failwithf "%s: build failed: %A" path failure

            semantic, built)

    /// R63: the Selectable functions specialization resolved Suspending for corpus case `path`,
    /// with their source declarations (`func <name>` at the function's origin), and whether the
    /// async planner reported a crossing conflict.
    // The Specialized form of corpus case `path` as specialization produces it: its body, the
    // async planner's conflicts, the Selectable functions resolved Suspending, and each
    // function's source declaration (`func <name>` at its origin).
    let private specialization path =
        caseSession "resolved-suspending" path (fun _ _ session ->
            let generic = session.MirGeneric() |> Helpers.get
            let captured = ref None

            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    captured.Value <- Some body
                    body)
                generic
            |> ignore

            let semantic: UncheckedMir = captured.Value.Value
            let builtins = Helpers.builtins semantic.Context

            let instantiated =
                MirTransforms.instantiateWithWork ignore None builtins semantic |> Helpers.get

            let (specialized: UncheckedMir, conflicts), resolved =
                MirTransforms.prepareSpecializationWithWork ignore builtins instantiated
                |> Helpers.get

            let source = File.ReadAllText(Path.Combine(Corpus.directory (), path))

            let declaration functionId =
                specialized.FunctionOrigins
                |> List.tryFind (fun origin -> origin.FunctionId = functionId)
                |> Option.map (fun origin ->
                    let text = source.Substring(origin.Origin.Start)
                    text.Substring(0, text.IndexOfAny([| '('; '[' |])))

            specialized, conflicts, resolved, declaration)

    let resolvedSuspending path =
        let _, conflicts, resolved, declaration = specialization path
        resolved |> Set.toList |> List.map declaration, not (List.isEmpty conflicts)

    /// R68: the Specialized functions of corpus case `path` that specialization resolved
    /// Suspending from Selectable, each with its Span parameters.
    let resolvedSuspendingFunctions path =
        let specialized, _, resolved, _ = specialization path

        let spans =
            specialized.Types
            |> List.choose (fun definition ->
                match definition.Kind with
                | MirSpan _ -> Some definition.TypeId
                | _ -> None)
            |> Set.ofList

        specialized.Functions
        |> List.filter (fun function' -> resolved.Contains function'.FunctionId)
        |> List.map (fun function' ->
            function',
            function'.Parameters
            |> List.filter (fun parameter -> spans.Contains parameter.Type)
            |> List.map _.LocalId)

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

    // The borrow inputs of a body as the borrow verifier forms them (MirVerification): every
    // function and the aggregate stores; a SemanticGeneric body adds its materialized
    // applications and their definitions. A later body is already concrete: the verifier reads
    // its own definitions only, and re-materializing it would substitute against templates the
    // body no longer carries (a tuple field of `Wrap[Resource]` would keep the template's
    // `(List[T], i32)`).
    let private borrowInputs builtins (body: UncheckedMir) =
        let constantFailures = ResizeArray<Diagnostic>()

        let applications =
            if body.Phase = SemanticGeneric then
                Some(MirMaterialization.materializedApplicationsWithWork ignore builtins constantFailures false body)
            else
                None

        let typeDefinitions =
            body.Types @ (applications |> Option.map _.Types |> Option.defaultValue [])
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let materialized =
            match applications with
            | Some applications ->
                let materialized, _, _, _ =
                    MirMaterialization.materializeFunctionsWithWork
                        ignore
                        None
                        builtins
                        constantFailures
                        false
                        AllApplications
                        (Some applications)
                        body

                materialized
            | None -> []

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
    /// invoke block): the read's point and the next one, as (kind, place) pairs in the
    /// canonical order of their texts. `sites` names, per function, the
    /// positions that read an invoke's success value, keyed by the invoke's block.
    let loanText (kind: LoanKind, place: Place) = sprintf "%A %A" kind place

    /// R70, BP-R266: a loan covers another of the same kind on the same place or a place inside it
    /// (the slot contract's whole-receiver loan covers the method's loan of one field).
    let covers (kind: LoanKind, place: Place) (kind': LoanKind, place': Place) =
        kind = kind'
        && place.Root = place'.Root
        && place.Projections.Length <= place'.Projections.Length
        && List.take place.Projections.Length place'.Projections = place.Projections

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
                            |> Seq.map (fun (issue, _) -> issue.Kind, issue.Place)
                            |> Seq.sortBy loanText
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

                let instantiated = MirTransforms.instantiateWithWork ignore None builtins semantic

                let primitive =
                    instantiated
                    |> Result.bind (
                        MirTransforms.prepareSpecializationWithWork ignore builtins
                        >> Result.mapError string
                    )
                    |> Result.bind (
                        fst
                        >> fst
                        >> MirTransforms.primitiveWithWork (MirWork.unmetered ignore ignore) builtins
                        >> Result.mapError string
                    )

                match instantiated, primitive with
                | Error _, _
                | _, Error _ -> None
                | Ok(instantiated: UncheckedMir), Ok(primitive: UncheckedMir, _) ->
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
                    // method (resolveInterfaceCalls): under CONFREF1 the slot's contract covers
                    // the method's, so the devirtualized call can only form fewer loans (R70).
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

                    Some(semanticLoans, primitiveLoans, devirtualized))

    /// One suspending function: `before` is live across the await, which initializes `resumed`
    /// in the invoke's success block (instruction 0), followed by the return.
    let suspendingSource =
        "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Suspend(waiter: erased Waiter): i32 { let before = 41; let resumed = await waiter.Wait(); return before + resumed; } export func Main(): i32 { return 42; }"

// AwaitLiveSets owns the R23 observation (integration): for a run program, the await live sets
// SemanticGeneric plans (lowering's plan, with PLANS' planned uses) beside those Primitive plans
// on the body whose defers and reclaims are expanded, per function and await point.
module internal AwaitLiveSets =
    let private flags =
        System.Reflection.BindingFlags.Public
        ||| System.Reflection.BindingFlags.NonPublic

    let private bodyOf (admitted: obj) =
        let _, fields =
            Microsoft.FSharp.Reflection.FSharpValue.GetUnionFields(admitted, admitted.GetType(), flags)

        fields[2] :?> UncheckedMir

    let private liveSets (function': MirFunction) =
        function'.AwaitPlan
        |> List.map (fun point -> point.Point, (Set.ofList point.LiveLocals, Set.ofList point.PendingLiveLocals))

    let private compare (generic: UncheckedMir) (primitive: UncheckedMir) =

        let primitiveFunctions =
            primitive.Functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let compared =
            generic.Functions
            |> List.filter (fun function' -> function'.Execution = Suspending && not function'.AwaitPlan.IsEmpty)

        compared.Length,
        compared
        |> List.choose (fun function' ->
            let final =
                Map.tryFind function'.FunctionId primitiveFunctions
                |> Option.map liveSets
                |> Option.defaultValue []

            if liveSets function' = final then
                None
            else
                Some(FunctionId.value function'.FunctionId, liveSets function', final))

    /// The functions whose SemanticGeneric and Primitive await live sets differ, from a session
    /// whose program the build admits (a matrix file the build rejects compares nothing).
    let differences (session: CompilerSession) =
        match session.MirGeneric(), session.PrimitiveMir() with
        | Ok generic, Ok primitive -> compare (box generic |> bodyOf) (box primitive |> bodyOf)
        | _ -> 0, []

    /// Every run corpus case and accepted borrow-matrix file whose source awaits.
    let cases () =
        let corpus =
            Directory.GetFiles(Path.Combine(Corpus.directory (), "run"), "*.buk", SearchOption.AllDirectories)
            |> Array.filter (fun file -> File.ReadAllText(file).Contains "await ")
            |> Array.map (fun file -> "corpus", Path.GetRelativePath(Corpus.directory (), file).Replace('\\', '/'))

        let matrixRoot =
            Path.Combine(Corpus.directory (), "..", "borrow-matrix") |> Path.GetFullPath

        let matrix =
            Directory.GetFiles(matrixRoot, "*.buk", SearchOption.AllDirectories)
            |> Array.filter (fun file ->
                let text = File.ReadAllText file
                text.Contains "await " && text.Contains "// expect-verdict: accept")
            |> Array.map (fun file -> "matrix", Path.GetRelativePath(matrixRoot, file).Replace('\\', '/'))

        Array.append corpus matrix |> Array.sort |> List.ofArray

[<Trait("Slice", "mir")>]
[<Trait("Category", "AwaitFacts")>]
type AwaitFactTests() =
    static let awaitCases =
        [ "fail/memory-safety/await-call-result-loan-write.buk"
          "fail/memory-safety/await-result-loan-write-later-statement.buk"
          "fail/memory-safety/await-result-loan-write-next-statement.buk"
          "fail/memory-safety/await-applied-generic-span-template.buk"
          "fail/diagnostics/generic-guard-across-await-instance.buk"
          "fail/memory-safety/await-result-across-second-await.buk"
          "fail/memory-safety/await-nested-generic-span-parameter.buk"
          // R23 (integration): the await result is kept live only by a pending defer.
          "fail/memory-safety/await-result-kept-by-defer.buk" ]

    static member AwaitCases: obj array seq = awaitCases |> Seq.map (fun path -> [| box path |])

    // R16: SemanticGeneric admission alone rejects each program, with the header's ID and
    // position (before T3.4 the result loan formed only after Primitive stripped the await).
    [<Theory; MemberData(nameof AwaitFactTests.AwaitCases)>]
    member _.``SemanticGeneric admission alone rejects an await case with its corpus diagnostic``(path: string) =
        let actual = AwaitFacts.semanticGenericDiagnostics path
        Assert.Equal<(string * Corpus.Position option) list>(AwaitFacts.expected path, actual)

    // R23 (integration): with PLANS' planned uses in await planning, SemanticGeneric's await live
    // sets equal those Primitive plans on the expanded body, for every awaiting run program of the
    // corpus and every accepted awaiting borrow-matrix file.
    static member LiveSetCases: obj array seq =
        AwaitLiveSets.cases ()
        |> Seq.map (fun (source, path) -> [| box source; box path |])

    [<Theory; MemberData(nameof AwaitFactTests.LiveSetCases)>]
    member _.``SemanticGeneric await live sets equal Primitive's``(source: string, path: string) =
        let compared, differences =
            if source = "corpus" then
                AwaitFacts.caseSession "await-live" path (fun _ _ session -> AwaitLiveSets.differences session)
            else
                let name, write = AwaitFacts.matrixPackage path

                Helpers.withArtifactRoot name (fun root ->
                    let session, _ = PackageCompilation.createSession (write root) |> Helpers.get
                    AwaitLiveSets.differences session)

        Assert.True(differences.IsEmpty, $"{path}: {compared} compared, differing %A{differences}")

    // R38: the borrow-matrix awaits whose rejection only a later phase produced at the parent,
    // with the build's diagnostics (line:column of src/main.buk). DIAG-003 item 23 and the
    // block-statement locations moved them: one SEM202 per borrow, none at a function head.
    static member RoutedMatrixCases: obj array seq =
        // rr15b-generic-iterator-pull and rr15d-generic-iterator-first-item are accepted since
        // BORROW-PRECISION-REPAIRS-001 R1; their unsafe twin keeps the routed rejection, now only at
        // the real conflict (the array written while the shared item is live).
        [ "g2b2/rr15b-pull-item-kept-across-write.buk", "SEM202 31:5" ]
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
    // borrow-matrix case that awaits. At an awaited interface invoke that instantiation
    // devirtualized, every Primitive loan is covered by a SemanticGeneric loan of the same kind
    // on the same place or a place that contains it: CONFREF1 makes the slot's contract cover
    // the method's (R70, BP-R266), and a slot loan of the whole receiver covers the method's loan of one
    // of its fields.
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
        | Some(semantic, primitive, devirtualized) ->
            Assert.Equal<Set<FunctionId * BlockId>>(semantic.Keys |> Set.ofSeq, primitive.Keys |> Set.ofSeq)

            for KeyValue(site, loans) in semantic do
                if devirtualized.Contains site then
                    for loan in primitive[site] do
                        Assert.True(
                            loans |> List.exists (fun semanticLoan -> AwaitFacts.covers semanticLoan loan),
                            $"{site}: Primitive's {AwaitFacts.loanText loan} has no covering SemanticGeneric loan in %A{loans |> List.map AwaitFacts.loanText}"
                        )
                else
                    Assert.Equal<string list>(
                        loans |> List.map AwaitFacts.loanText,
                        primitive[site] |> List.map AwaitFacts.loanText
                    )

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

    // R63 (R21's fallback): SemanticGeneric takes no suspension demands for a Selectable
    // function, so a Selectable application that specializes Direct keeps a Span or a guard
    // across its erased await, and the program is admitted (as before T3.4).
    static member SelectableDirectCases: obj array seq =
        [ "run/memory-safety/await-selectable-direct-span-parameter.buk"
          "run/memory-safety/await-selectable-direct-guard.buk" ]
        |> Seq.map (fun path -> [| box path |])

    [<Theory; MemberData(nameof AwaitFactTests.SelectableDirectCases)>]
    member _.``a Selectable application that specializes Direct takes no suspension demands``(path: string) =
        Assert.Empty(AwaitFacts.semanticGenericDiagnostics path)
        let resolved, conflicts = AwaitFacts.resolvedSuspending path
        Assert.Empty resolved
        Assert.False conflicts

    // R63: a Selectable function that specializes Suspending is admitted by SemanticGeneric
    // and reported by specialization: the scope in which the Specialized verifier still checks
    // its suspensions (the build rejects it with the corpus header's diagnostic).
    static member SelectableSuspendingCases: obj array seq =
        [ "fail/memory-safety/await-selectable-suspending-span.buk"
          "fail/memory-safety/await-selectable-suspending-guard.buk" ]
        |> Seq.map (fun path -> [| box path |])

    [<Theory; MemberData(nameof AwaitFactTests.SelectableSuspendingCases)>]
    member _.``specialization reports the Selectable functions it resolves Suspending``(path: string) =
        Assert.Empty(AwaitFacts.semanticGenericDiagnostics path)
        let resolved, _ = AwaitFacts.resolvedSuspending path

        Assert.Contains(
            resolved,
            fun declaration -> declaration |> Option.exists (fun text -> text.EndsWith "func Sum")
        )

    // R68: defers are still registered at Specialized, so the plan of a function that
    // specialization resolved Suspending takes the locals its pending defers read (R23): the
    // Span parameter a defer reads after the await is live across it.
    static member DeferKeptCases: obj array seq =
        [ "fail/memory-safety/await-selectable-suspending-defer-span.buk"
          "fail/memory-safety/await-selectable-suspending-defer-span-on-fail.buk"
          "fail/memory-safety/await-selectable-suspending-defer-span-in-scope.buk" ]
        |> Seq.map (fun path -> [| box path |])

    [<Theory; MemberData(nameof AwaitFactTests.DeferKeptCases)>]
    member _.``a resolved Suspending plan keeps the locals its pending defers read``(path: string) =
        Assert.Empty(AwaitFacts.semanticGenericDiagnostics path)

        // `Sum`'s application: the one resolved function with a Span parameter.
        let function', spans =
            AwaitFacts.resolvedSuspendingFunctions path
            |> List.filter (snd >> List.isEmpty >> not)
            |> Assert.Single

        let span = Assert.Single spans
        Assert.NotEmpty function'.AwaitPlan

        Assert.All(function'.AwaitPlan, fun point -> Assert.Contains(span, point.LiveLocals @ point.PendingLiveLocals))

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

    [<Fact>]
    member _.``Production runs no Instantiated verification``() =
        // A generic application whose interface call instantiation devirtualizes, beside a
        // concrete function: the form a scoped Instantiated verifier used to check (R52, R70).
        let bound =
            Helpers.bind
                "module Main; interface Size { func Size(self): i32; } struct Crate { Value: i32; } conform Crate to Size { func Size(self): i32 { return self.Value; } } func Measure[T](item: T): i32 requires T: Size { return item.Size(); } func Plain(value: i32): i32 { return value + 1; } export func Main(): i32 { let crate = Crate { Value: 40 }; return Plain(Measure(crate)) + 1; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let charges policy =
            let mutable checks = 0
            let mutable verifies = 0

            Pipeline.lower builtins hir
            |> Pipeline.instantiateWithWork
                policy
                (MirWork.unmetered (fun () -> checks <- checks + 1) (fun () -> verifies <- verifies + 1))
            |> Helpers.get
            |> ignore

            checks, verifies

        let productionChecks, productionVerifies = charges Production
        let paranoidChecks, paranoidVerifies = charges Paranoid
        // The compilation's own work (SemanticGeneric verification, the transform) is equal; only
        // Paranoid verifies the Instantiated body, charged to verify-work.
        Assert.Equal(paranoidChecks, productionChecks)
        Assert.Equal(0, productionVerifies)
        Assert.True(paranoidVerifies > 0, "Paranoid verified no Instantiated body")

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
        | Error(Helpers.Diagnosed diagnostics) -> Assert.Contains("SEM349", diagnostics |> List.map _.Id)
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
