// What this file is:
// Tests of PERF-VERIFY-001 T3.4: await facts and generic coverage at SemanticGeneric.
// `AwaitFactTests` is one xUnit collection of the MIR domain.
// What it does:
// Shows that SemanticGeneric admission alone rejects the programs only later phases rejected
// before (an awaited call's result loans, suspension demands of planned awaits), pins the
// await plan producer's planned-use contract (R23) and its verification (the FP1 comparison of
// the parity goldens is SealedShape's, in ApplicationLocalsTests.fs). Pins the functions instantiation reports as rewritten and the
// scoped Instantiated verifier (R52), and the Selectable functions specialization resolves
// Suspending, for which SemanticGeneric takes no suspension demands (R21's fallback, R63).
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

            let instantiated, _ =
                MirTransforms.instantiateWithWork ignore builtins semantic |> Helpers.get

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
                    |> Result.bind (
                        fst
                        >> fst
                        >> MirTransforms.primitiveWithWork ignore builtins
                        >> Result.mapError string
                    )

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

    // A pinned sample (R63): every second single-file corpus case, in path order, that declares
    // a generic function and awaits or conforms (114 of 227 at the pinning). Evidence, not
    // proof: the integration compares the scoped and unscoped Instantiated verdicts over the
    // corpus and the borrow-matrix sample.
    static member SampleCases: obj array seq =
        [ "check/generic-requires.buk"
          "run/borrow-fix-g1c2/runtime-spawn-direct-change-parent-write.buk"
          "fail/borrow-fix-g2b1/default-result-generic-caller-change-after.buk"
          "fail/borrow-fix-g2b1/generic-conformance-override-and-default-change-after.buk"
          "fail/borrow-fix-g2b1/generic-member-exceeds-access-ceiling.buk"
          "fail/borrow-fix-g2b2/copy-writable-result-read-kept.buk"
          "fail/borrow-precision/a18-interface-result-view-set-outlived.buk"
          "fail/callable-env-drop/async-loop-copy.buk"
          "fail/callable-env-drop/runtime-scope-resource-child.buk"
          "fail/change-restore/moved-across-await-mustdrop.buk"
          "fail/closure-environment/async-closures-retained-across-later-await.buk"
          "fail/control/fallible-main-display-missing-platform.buk"
          "fail/diagnostics/generic-guard-across-await.buk"
          "fail/diagnostics/unsatisfied-interface-constraint.buk"
          "fail/exec-ergo-suspending-call-in-named-operation.buk"
          "fail/generics/copy-bound-larger-move-only.buk"
          "fail/generics/recursion-growing-until-specialization.buk"
          "fail/interfaces/generic-default-explicit-override.buk"
          "fail/interfaces/generic-method-bound-call-uninferable.buk"
          "fail/interfaces/generic-method-bound-member-contract.buk"
          "fail/interfaces/generic-method-conform-failure-mismatch.buk"
          "fail/interfaces/generic-method-conform-result-mismatch.buk"
          "fail/interfaces/generic-method-panic-under-no-panic.buk"
          "fail/interfaces/generic-method-written-selection-ambiguous.buk"
          "fail/interpolation/later-hole-move.buk"
          "fail/interpolation/must-drop-temporary.buk"
          "fail/interpolation/nested-field-keeps-backing.buk"
          "fail/interpolation/pack-across-await-write.buk"
          "fail/memory-safety/a37-awaited-call-operand.buk"
          "fail/memory-safety/a37-closure-capture-parameter.buk"
          "fail/memory-safety/a37-generic-mustdrop-held-at-await.buk"
          "fail/memory-safety/a37-parameter-live-at-await.buk"
          "fail/memory-safety/await-applied-generic-span-template.buk"
          "fail/memory-safety/await-result-loan-write-later-statement.buk"
          "fail/memory-safety/carried-loan-conformance-index-store-unstated.buk"
          "fail/memory-safety/g10-interface-take-transfer-unstated.buk"
          "fail/memory-safety/g10b-interface-scratch-claim-escapes.buk"
          "fail/memory-safety/g10r-iface-take-list-of-span.buk"
          "fail/memory-safety/g11b/interface-direct.buk"
          "fail/memory-safety/g11c/excl-interface-result-change.buk"
          "fail/memory-safety/g1b-rv-body-copy-i32-child-change.buk"
          "fail/memory-safety/g1b-rv-branch-body-applied-on-outer.buk"
          "fail/memory-safety/g1b-rv-reassigned-body-applied-on-outer.buk"
          "fail/memory-safety/g3c-assoc-item-user-count.buk"
          "fail/memory-safety/g3c-loc-user-generic-map.buk"
          "fail/memory-safety/sequenced-lend-generic-later-change.buk"
          "fail/memory-safety/write-token-forward-associated-type.buk"
          "fail/recursive-storage/bounded-conformance-async-frame.buk"
          "fail/recursive-storage/bounded-template-async-frame-instantiated.buk"
          "fail/recursive-storage/bounded-template-async-let.buk"
          "fail/recursive-storage/bounded-template-async-operand.buk"
          "fail/recursive-storage/closure-boundary-erased-argument.buk"
          "run/borrow-fix-g12/generic-list-closure-dropped.buk"
          "run/borrow-fix-g1c/generic-use-list-fail-exit.buk"
          "run/borrow-fix-g2b1/default-result-generic-caller.buk"
          "run/borrow-fix-g2b1/generic-conformance-override-and-default.buk"
          "run/borrow-fix-g2b1/generic-member-within-access-ceiling.buk"
          "run/borrow-fix-g2b2/copy-writable-result-valid.buk"
          "run/borrow-fix-g4a/external-completer-terminal-disposition.buk"
          "run/borrow-fix-g6a/rr16-interface-list-grows-valid.buk"
          "run/borrow-fix-g6a/rr16-interface-ownedarray-parameter-valid.buk"
          "run/borrow-fix-g6b/rr20-take-self-slot-default-reading.buk"
          "run/borrow-fix-g6c/m2-iface-access-generic-result.buk"
          "run/borrow-typed-edges/iface-bounded-result-coerced.buk"
          "run/box-parameter-generic-interface.buk"
          "run/callable-env-drop/async-call-result-copy.buk"
          "run/callable-env-drop/async-field-copy.buk"
          "run/callable-env-drop/async-list-copy.buk"
          "run/callable-env-drop/async-union-copy.buk"
          "run/callable-env-drop/runtime-host-policy.buk"
          "run/closure-environment/a35-await-taken-callable-local.buk"
          "run/closure-environment/a35-await-taken-callable-use.buk"
          "run/closure-environment/async-closure-field-across-await.buk"
          "run/closure-environment/async-take-closure-call-result-across-await.buk"
          "run/control/value-if-await-loan.buk"
          "run/exec-ergo-awaited-call-in-named-operation.buk"
          "run/exec-ergo-runtime-never-body.buk"
          "run/failure/fallible-main-display-panic.buk"
          "run/failure/try-operand-inference.buk"
          "run/generics/default-generic-conformance-constrained.buk"
          "run/generics/default-generic-conformance-specialization.buk"
          "run/interfaces/generic-default-without-override.buk"
          "run/interfaces/generic-method-direct-call.buk"
          "run/interfaces/generic-method-member-parameter-names.buk"
          "run/interfaces/generic-method-through-bound.buk"
          "run/interfaces/scalar-conversion-through-bound.buk"
          "run/interpolation/must-drop-named-and-wrappers.buk"
          "run/members-specialization-in-generic-body.buk"
          "run/memory-safety/await-call-result-loan-last-use.buk"
          "run/memory-safety/await-checked-result-frame-value.buk"
          "run/memory-safety/carried-loan-interface-slot-no-retention.buk"
          "run/memory-safety/carried-loan-witness-closure-returned.buk"
          "run/memory-safety/g10-interface-claim-returned-valid.buk"
          "run/memory-safety/g10-interface-scratch-claim-inside-valid.buk"
          "run/memory-safety/g10b-raw-pointer-owner-shared-valid.buk"
          "run/memory-safety/g11c/excl-catch-result-control.buk"
          "run/memory-safety/g1a-runtime-scope-change-capture-view-dead.buk"
          "run/memory-safety/g1b-runtime-helper-local-capture.buk"
          "run/memory-safety/g1b-runtime-n-write-after-finish.buk"
          "run/memory-safety/g1b-runtime-v-helper-local-change-read-after.buk"
          "run/memory-safety/g1b-runtime-v-helper-span-param-look.buk"
          "run/memory-safety/g1b-rv-n-stored-body-local.buk"
          "run/memory-safety/g3b1-a02b-async-call-result-arg.buk"
          "run/memory-safety/g3c-assoc-item-plain-control.buk"
          "run/memory-safety/interface-result-self-parameter.buk"
          "run/memory-safety/lent-temporary-async-frame.buk"
          "run/memory-safety/view-write-suspend-reborrow.buk"
          "run/memory-safety/write-token-forward-associated-non-token.buk"
          "run/recursive-storage/composed-template-policy-discharge.buk"
          "run/relations/el1-slot-self-implied.buk"
          "run/relations/interface-any-source-exclusive-bound.buk"
          "run/repeat-arrays/large-async-body.buk"
          "run/text/text-writer-sink-error.buk"
          "run/views/suspending-look-parameter-view.buk" ]
        |> Seq.map (fun path -> [| box path |])

    // Every function whose Instantiated record differs structurally from its SemanticGeneric
    // record (await plans aside: instantiation re-plans every body) and every materialized
    // application is in the reported set.
    [<Theory; MemberData(nameof InstantiationScopeTests.SampleCases)>]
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
