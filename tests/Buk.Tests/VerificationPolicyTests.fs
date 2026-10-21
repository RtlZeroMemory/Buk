// What this file is:
// Verification policy tests (PERF-VERIFY-001 T3.1 and T3.5; decisions VC1, VC1-R, CORPUS1).
// `VerificationPolicyTests` is one xUnit class.
// What it does:
// Checks the BUK_VERIFY setting (four policies, anything else refused, one request error on every
// route), the record rendering of a Shadow rejection, HIR's contract check per policy with the
// records of Shadow contract differences, and builds one program in process under Production,
// Paranoid, Shadow record and Shadow assert: all report one outcome and Shadow records nothing.
// Policy-independent mechanism tests drive the skipped check (Production skips, Paranoid rejects,
// Shadow records a rejection or a verifier crash) and the driver transition (records reported, a
// later transform failure recorded, assert failing) with synthetic steps, so they fail whenever
// records are dropped.
// Why and how:
// Shadow is the evidence route of VC1 and the S3 guard of CORPUS1, so it must never change an
// outcome and must name what it found as the program would report it. The end-to-end program is
// a defer case that PLANS' planned events reject at SemanticGeneric: every policy reports the same
// outcome and Shadow records nothing (integration retarget). HIR's contract check per policy and
// the records of its Shadow differences (R11) are pinned with a synthetic admission.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module private VerificationFixture =
    // tests/corpus/fail/borrow-fix-defer-alias/defer-alias-read-after-holder-write.buk
    let deferAlias =
        "module Main;\n"
        + "@move_only struct Token { Value: i32; }\n"
        + "@move_only struct Big { X: i32; Y: i32; }\n"
        + "union U { A(Token), B(Big) }\n"
        + "struct UH { S: U; }\n"
        + "func See(t: Token): i32 { return t.Value; }\n"
        + "export func Main(): i32 { var h = UH { S: .A(Token { Value: 42 }) }; var n: i32 = 0; if h.S is .A(t) { defer { n = See(t); } h.S = .B(Big { X: 7, Y: 7 }); } return n; }\n"

    let request (settings: (string * string option) list) =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        for name, value in settings do
            match value with
            | Some value -> variables[name] <- value
            | None -> variables.Remove name |> ignore

        { request with
            Environment =
                BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                |> Helpers.get }

    let build request root =
        NativeBuild.buildWithOptionsFor
            request
            { Inspect = false }
            "baseline"
            (Path.Combine(root, "buk.toml"))
            (Path.Combine(root, "out-" + Guid.NewGuid().ToString("N")))

    let outcome =
        function
        | Ok _ -> [ "accepted" ]
        | Error(Helpers.Diagnosed diagnostics) ->
            diagnostics
            |> List.map (fun diagnostic -> $"{diagnostic.Id} {diagnostic.FileId} {diagnostic.Range}")
        | Error failure -> [ $"failure {failure}" ]

    let records directory =
        if Directory.Exists directory then
            Directory.GetFiles(directory, "shadow-*.jsonl")
            |> Array.collect File.ReadAllLines
            |> Array.map (fun line -> JsonDocument.Parse(line).RootElement.Clone())
            |> List.ofArray
        else
            []

[<Trait("Slice", "PERF-VERIFY-001"); Trait("Category", "VerificationPolicy")>]
type VerificationPolicyTests() =
    [<Fact>]
    member _.``BUK_VERIFY selects exactly the four policies and refuses any other value``() =
        let policy setting =
            VerificationFixture.request [ "BUK_VERIFY", setting ]
            |> BuildRequest.verification

        Assert.Equal(Ok Production, policy None)
        Assert.Equal(Ok Production, policy (Some ""))
        Assert.Equal(Ok Paranoid, policy (Some "paranoid"))
        Assert.Equal(Ok(Shadow ShadowRecord), policy (Some "shadow"))
        Assert.Equal(Ok(Shadow ShadowAssert), policy (Some "shadow-assert"))

        for invalid in [ "Paranoid"; "production"; "1"; "shadow-record"; " paranoid" ] do
            match policy (Some invalid) with
            | Error problem -> Assert.Contains("BUK_VERIFY", problem)
            | Ok selected -> failwithf "BUK_VERIFY=%s selected %A" invalid selected

        for value in [ Production; Paranoid; Shadow ShadowRecord; Shadow ShadowAssert ] do
            Assert.Equal(
                Ok value,
                VerificationPolicy.ofSetting (
                    if value = Production then
                        null
                    else
                        VerificationPolicy.name value
                )
            )

    [<Fact>]
    member _.``an invalid BUK_VERIFY or shadow without a directory refuses the build``() =
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 42; }"

        for settings, expected in
            [ [ "BUK_VERIFY", Some "verify" ], "BUK_VERIFY 'verify'"
              [ "BUK_VERIFY", Some "shadow"; "BUK_VERIFY_SHADOW_DIR", None ], "BUK_VERIFY_SHADOW_DIR" ] do
            match VerificationFixture.build (VerificationFixture.request settings) root with
            | Error(InfrastructureFailure problem) -> Assert.Contains(expected, problem)
            | other -> failwithf "expected a refused request for %A, got %A" settings other

    [<Fact>]
    member _.``an invalid BUK_VERIFY is one request error on every route``() =
        let request = VerificationFixture.request [ "BUK_VERIFY", Some "bogus" ]

        let expected =
            match BuildRequest.verification request with
            | Error problem -> problem
            | Ok policy -> failwithf "BUK_VERIFY=bogus selected %A" policy

        let infrastructure route =
            function
            | Error(InfrastructureFailure problem) -> Assert.Equal(expected, problem)
            | other -> failwithf "expected the request error on the %s route, got %A" route other

        // A native build (session and dependency-library routes).
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 42; }"

        VerificationFixture.build request root |> infrastructure "build"

        // Every route that creates compilation work: the policy is parsed there, once.
        CompilationHost.compilationWork request QueryLimits.defaults
        |> Result.map ignore
        |> infrastructure "work"

        // The source-free route carries the same text through its own failure type and reports
        // it as the session route does.
        match
            CompilationHost.compilationWork request QueryLimits.defaults
            |> Result.mapError CompilationHost.consumerRequestFailure
        with
        | Error(ConsumerRequest problem as failure) ->
            Assert.Equal(expected, problem)
            Error(CompilationHost.sourceFreeFailure failure) |> infrastructure "source-free"
        | other -> failwithf "expected a source-free request error, got %A" other

    [<Fact>]
    member _.``a shadow rejection renders one record per diagnostic with its location``() =
        let verification =
            { Policy = Shadow ShadowRecord
              Case = "root"
              FileName = fun fileId -> $"member-{SourceFileId.value fileId}.buk"
              Locate = fun offset -> "member-1.buk", offset
              Directory = None
              Findings = ShadowFindingCount() }

        let diagnostic offset =
            { Id = "SEM202"
              Category = DiagnosticCategory.Semantic
              Stage = "borrow"
              FileId = Some(SourceFileId.create 2)
              Range = Some { Start = offset; Length = 1 }
              Message = "conflict"
              Related = []
              Fixes = []
              Notes = [] }

        let rejection =
            Buk.Mir.SourceViolation
                { VerifierProblem = "SEM202"
                  Borrows = []
                  Suspensions = []
                  Rules = [] }

        let rendered =
            VerificationShadow.records
                verification
                "Primitive"
                rejection
                (UserDiagnostics [ diagnostic 7; diagnostic 3 ])

        Assert.Equal<ShadowRecord list>(
            [ { Case = "root"
                Phase = "Primitive"
                Rule = "source"
                Id = "SEM202"
                File = "member-2.buk"
                Offset = 7 }
              { Case = "root"
                Phase = "Primitive"
                Rule = "source"
                Id = "SEM202"
                File = "member-2.buk"
                Offset = 3 } ],
            rendered
        )

        Assert.Equal<ShadowRecord list>(
            [ { Case = "root"
                Phase = "CodegenReady"
                Rule = "invariant"
                Id = "MIR062"
                File = ""
                Offset = -1 } ],
            VerificationShadow.records
                verification
                "CodegenReady"
                (Buk.Mir.InvariantViolation "MIR062 forged")
                (CompilerInvariantFailure "MIR062 forged")
        )

        match
            VerificationShadow.report
                { verification with
                    Policy = Shadow ShadowAssert }
                rendered
        with
        | Error(CompilerInvariantFailure problem) ->
            Assert.StartsWith("shadow-assert: ", problem)
            // Canonical order: the lower offset first.
            Assert.True(problem.IndexOf("\"offset\":3") < problem.IndexOf("\"offset\":7"), problem)
        | other -> failwithf "expected a shadow-assert failure, got %A" other

        Assert.Equal(Ok(), VerificationShadow.report verification rendered)

    [<Fact>]
    member _.``shadow reports Production's outcome and records nothing for a SemanticGeneric rejection``() =
        // Integration retarget (PERF-VERIFY-001 INT, R67): with PLANS' planned defer events the
        // fixture is rejected at SemanticGeneric, so no source program stays later-only to record
        // end to end (an empty shadow list is VC1's condition). The record, assert and
        // transform-failure paths are pinned policy-independently by the skipped-check, record
        // and driver-transition tests; this test pins that Shadow never changes an outcome and
        // records nothing that Production already reports.
        let root = Helpers.tempSourcePackage VerificationFixture.deferAlias
        let directory = Path.Combine(root, "shadow")

        let production =
            VerificationFixture.build (VerificationFixture.request [ "BUK_VERIFY", None ]) root
            |> VerificationFixture.outcome

        let paranoid =
            VerificationFixture.build (VerificationFixture.request [ "BUK_VERIFY", Some "paranoid" ]) root
            |> VerificationFixture.outcome

        let shadow =
            VerificationFixture.build
                (VerificationFixture.request [ "BUK_VERIFY", Some "shadow"; "BUK_VERIFY_SHADOW_DIR", Some directory ])
                root
            |> VerificationFixture.outcome

        let assertDirectory = Path.Combine(root, "assert")

        let shadowAssert =
            VerificationFixture.build
                (VerificationFixture.request
                    [ "BUK_VERIFY", Some "shadow-assert"
                      "BUK_VERIFY_SHADOW_DIR", Some assertDirectory ])
                root
            |> VerificationFixture.outcome

        Assert.StartsWith("SEM", List.head production)
        Assert.Equal<string list>(production, paranoid)
        Assert.Equal<string list>(production, shadow)
        Assert.Equal<string list>(production, shadowAssert)
        Assert.Empty(VerificationFixture.records directory)
        Assert.Empty(VerificationFixture.records assertDirectory)

    [<Fact>]
    member _.``each policy selects its HIR contract check and Shadow records every contract difference``() =
        Assert.Equal(HirContractCheck.PublishedClaims, VerificationShadow.hirContractCheck Production)
        Assert.Equal(HirContractCheck.ResolvedComparison, VerificationShadow.hirContractCheck Paranoid)
        Assert.Equal(HirContractCheck.ResolvedReport, VerificationShadow.hirContractCheck (Shadow ShadowRecord))
        Assert.Equal(HirContractCheck.ResolvedReport, VerificationShadow.hirContractCheck (Shadow ShadowAssert))

        let directory =
            Path.Combine(Path.GetTempPath(), "buk-hir-shadow-" + Guid.NewGuid().ToString("N"))

        let verification policy =
            { Policy = policy
              Case = "root"
              FileName = fun fileId -> $"member-{SourceFileId.value fileId}.buk"
              Locate = fun offset -> "src/main.buk", offset - 100
              Directory = Some directory
              Findings = ShadowFindingCount() }

        let difference name origin =
            { Function = "Main." + name
              Origin = origin
              Contract = "noalloc"
              Claimed = true
              Solved = false }

        let admission: HirAdmission =
            { Result = Error "HIR's own outcome"
              ContractDifferences =
                [ difference "Late" (Some { Start = 130; Length = 4 })
                  difference "Early" (Some { Start = 110; Length = 5 })
                  difference "Bodiless" None ] }

        try
            let record = verification (Shadow ShadowRecord)

            // HIR's outcome is returned unchanged; every difference is one record.
            Assert.Equal(Ok(Error "HIR's own outcome"), VerificationShadow.reportHir record admission)
            Assert.Equal(3, record.Findings.Value)
            let records = VerificationFixture.records directory
            Assert.Equal(3, records.Length)

            for written in records do
                Assert.Equal("HIR", written.GetProperty("phase").GetString())
                Assert.Equal("contract:noalloc", written.GetProperty("rule").GetString())
                Assert.Equal("HIR088", written.GetProperty("id").GetString())

            Assert.Equal<int list>(
                [ 30; 10; -1 ],
                records |> List.map (fun written -> written.GetProperty("offset").GetInt32())
            )

            Assert.Equal<string list>(
                [ "src/main.buk"; "src/main.buk"; "" ],
                records |> List.map (fun written -> written.GetProperty("file").GetString())
            )

            // Shadow assert fails with every record; no difference reports nothing in any mode.
            match VerificationShadow.reportHir (verification (Shadow ShadowAssert)) admission with
            | Error problem ->
                Assert.StartsWith("shadow-assert: ", problem)
                Assert.Contains("\"id\":\"HIR088\"", problem)
                Assert.True(problem.IndexOf("\"offset\":-1") < problem.IndexOf("\"offset\":10"), problem)
            | other -> failwithf "expected a shadow-assert failure, got %A" other

            let clean =
                { admission with
                    ContractDifferences = [] }

            for policy in [ Production; Paranoid; Shadow ShadowRecord; Shadow ShadowAssert ] do
                let quiet =
                    { verification policy with
                        Directory = None }

                Assert.Equal(Ok(Error "HIR's own outcome"), VerificationShadow.reportHir quiet clean)
                Assert.Equal(0, quiet.Findings.Value)
        finally
            if Directory.Exists directory then
                Directory.Delete(directory, true)

    [<Fact>]
    member _.``skipped checks charge verify-work only, so mir-work and capacity outcomes match across policies``() =
        let source =
            "module Main; struct Pair { Left: i32; Right: i32; } func Sum(pair: Pair): i32 { return pair.Left + pair.Right; } func Twice[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { return Twice(Sum(Pair { Left: 20, Right: 22 })); }"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        let run policy maximumMir maximumVerify =
            let queries = QueryExecutor()

            let charge name maximum () =
                queries.CheckWork(Threading.CancellationToken.None, name, maximum)

            let verify = charge "verify-work" maximumVerify
            let mir = charge "mir-work" maximumMir

            let result =
                queries.Evaluate(
                    QueryKey.create "admitted-mir",
                    Threading.CancellationToken.None,
                    (fun () ->
                        Buk.Mir.Pipeline.lower builtins hir
                        |> Buk.Mir.Pipeline.instantiateWithWork policy (Buk.Mir.MirWork.unmetered mir verify)
                        |> Result.bind (
                            Buk.Mir.Pipeline.specializeWithWork policy (Buk.Mir.MirWork.unmetered mir verify)
                        )
                        |> Result.bind (
                            Buk.Mir.Pipeline.primitiveWithWork policy (Buk.Mir.MirWork.unmetered mir verify)
                        )
                        |> Result.bind (
                            Buk.Mir.Pipeline.codegenReadyWithWork policy (Buk.Mir.MirWork.unmetered mir verify)
                        )
                        |> Result.map Buk.Mir.Pipeline.verifiedFingerprint),
                    (fun result -> sprintf "%A" result |> ContentHash.ofString)
                )

            let work = queries.Statistics().RequestWork

            let total name =
                work |> Map.tryFind name |> Option.defaultValue 0L

            result, total "mir-work", total "verify-work"

        let unlimited = QueryLimits.defaults.MaxMirWork
        let production, productionMir, productionVerify = run Production unlimited unlimited
        let paranoid, paranoidMir, paranoidVerify = run Paranoid unlimited unlimited
        Assert.Equal(production, paranoid)
        Assert.True(productionMir > 1L)
        Assert.Equal(productionMir, paranoidMir)
        Assert.Equal(0L, productionVerify)
        Assert.True(paranoidVerify > 1L)

        // One short of the program's mir-work: both policies fail with the same capacity.
        let capacity policy =
            match run policy (int productionMir - 1) unlimited with
            | Error(QueryError.Capacity capacity), _, _ -> capacity
            | other, _, _ -> failwithf "expected mir-work capacity under %A, got %A" policy other

        Assert.Equal(capacity Production, capacity Paranoid)
        Assert.Equal("mir-work", (capacity Production).Limit)

        // The skipped checks are bounded by their own counter, capped like mir-work. The bounded
        // program is a valid one (the forged-input entries charge no work): its Paranoid route is
        // stopped one unit short of its verify-work, with the capacity named `verify-work`.
        match run Paranoid unlimited (int paranoidVerify - 1) with
        | Error(QueryError.Capacity capacity), mir, _ ->
            Assert.Equal("verify-work", capacity.Limit)
            Assert.Equal(paranoidVerify, capacity.Observed)
            Assert.True(mir <= productionMir)
        | other -> failwithf "expected verify-work capacity, got %A" other

        let production, _, _ = run Production unlimited 0
        Assert.True(Result.isOk production)

    [<Fact>]
    member _.``forged bodies are rejected by every phase's verifier in every policy``() =
        let bound =
            Helpers.bind
                "module Main; func Add(left: i32, right: i32): i32 { return left + right; } export func Main(): i32 { return Add(20, 22); }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get

        // A function whose declared result no longer matches what it returns.
        let forge (body: Buk.Mir.UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.ResultType = builtins.I32 then
                            { function' with
                                ResultType = builtins.Bool }
                        else
                            function') }

        for policy in [ Production; Paranoid ] do
            let generic = Buk.Mir.Pipeline.lower builtins hir

            let instantiated =
                Buk.Mir.Pipeline.instantiateWithWork policy (Buk.Mir.MirWork.unmetered ignore ignore) generic
                |> Helpers.get

            let specialized =
                Buk.Mir.Pipeline.specializeWithWork policy (Buk.Mir.MirWork.unmetered ignore ignore) instantiated
                |> Helpers.get

            let primitive =
                Buk.Mir.Pipeline.primitiveWithWork policy (Buk.Mir.MirWork.unmetered ignore ignore) specialized
                |> Helpers.get

            let ready =
                Buk.Mir.Pipeline.codegenReadyWithWork policy (Buk.Mir.MirWork.unmetered ignore ignore) primitive
                |> Helpers.get

            let admissions =
                [ "SemanticGeneric", (fun forge -> Buk.Mir.Pipeline.tryAdmitSemanticGenericUnchecked forge generic)
                  "Instantiated", (fun forge -> Buk.Mir.Pipeline.tryAdmitInstantiatedUnchecked forge instantiated)
                  "Specialized", (fun forge -> Buk.Mir.Pipeline.tryAdmitSpecializedUnchecked forge specialized)
                  "Primitive", (fun forge -> Buk.Mir.Pipeline.tryAdmitPrimitiveUnchecked forge primitive)
                  "CodegenReady", (fun forge -> Buk.Mir.Pipeline.tryAdmitCodegenReadyUnchecked forge ready) ]

            for phase, admit in admissions do
                Assert.Equal(Ok(), admit id)

                match admit forge with
                | Error problem -> Assert.StartsWith("MIR", problem)
                | Ok() -> failwithf "a forged %s body was admitted under %A" phase policy

    [<Fact; Trait("Slice", "architecture")>]
    member _.``no compiler source calls a policy-less MIR transition``() =
        // The policy-less transitions are Paranoid conveniences for tests and tools; production
        // callers pass the request's policy explicitly (ruling R26).
        let convenience =
            Text.RegularExpressions.Regex(
                @"\b(Pipeline|MirAdmission)\.(instantiate|specialize|primitive|codegenReady)\b(?!WithWork)",
                Text.RegularExpressions.RegexOptions.CultureInvariant
            )

        Assert.Matches(convenience, "let ready = Pipeline.codegenReady primitive")

        Assert.DoesNotMatch(
            convenience,
            "Pipeline.codegenReadyWithWork policy (Buk.Mir.MirWork.unmetered check verify) primitive"
        )

        let root = Helpers.repositoryRoot AppContext.BaseDirectory
        let source = Path.Combine(root, "src")
        let separator = string Path.DirectorySeparatorChar

        // The two files that define the conveniences.
        let owners =
            [ Path.Combine(source, "Buk.Mir", "MirAdmission.fs")
              Path.Combine(source, "Buk.Mir", "Pipeline.fs") ]

        let found =
            Directory.EnumerateFiles(source, "*.fs*", SearchOption.AllDirectories)
            |> Seq.filter (fun path ->
                (path.EndsWith ".fs" || path.EndsWith ".fsi")
                && not (path.Contains(separator + "obj" + separator))
                && not (path.Contains(separator + "bin" + separator))
                && not (
                    owners
                    |> List.exists (fun owner -> String.Equals(owner, path, StringComparison.OrdinalIgnoreCase))
                ))
            |> Seq.collect (fun path ->
                File.ReadAllLines path
                |> Seq.mapi (fun index line -> index + 1, line)
                |> Seq.filter (fun (_, line) -> convenience.IsMatch line)
                |> Seq.map (fun (number, _) -> $"{Path.GetRelativePath(root, path)}:{number}"))
            |> List.ofSeq

        Assert.True(found.IsEmpty, String.concat Environment.NewLine found)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "MIR"); Trait("Category", "Hostile")>]
    member _.``a forged sum payload arity is a structured MIR021 rejection before any fact producer``
        (reconstruction: bool)
        =
        // T3.11 (ruling R17): without a raw reconstruction the payload walk of the borrow solver's
        // held-token components read it first, with one the provenance collector; both threw
        // "The lists had different lengths" at the sprint's base.
        let body =
            if reconstruction then
                "unsafe func Rebuild(pointer: Ptr[i32]): i32 { unsafe \"the caller supplies one live initialized aligned element\" { let observer = View.FromRaw(pointer); let choice = Choice.Some(41); if choice is .Some(value) { return value; } return observer; } } export func Main(): i32 { return 42; }"
            else
                "export func Main(): i32 { let choice = Choice.Some(41); if choice is .Some(value) { return value + 1; } return 0; }"

        let bound =
            Helpers.bind $"module Main; union Choice {{ Some(i32), None }} {body}"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let mutable forged = 0

        let duplicate (value: Buk.Mir.MirValue) =
            match value.Kind with
            | Buk.Mir.MirSumCase(typeId, caseId, [ payload ]) ->
                forged <- forged + 1

                { value with
                    Kind = Buk.Mir.MirSumCase(typeId, caseId, [ payload; payload ]) }
            | _ -> value

        // `Choice.Some(41)` stored with the payload `[x; x]`.
        let forge (body: Buk.Mir.UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        { function' with
                            Blocks =
                                function'.Blocks
                                |> List.map (fun block ->
                                    { block with
                                        Instructions =
                                            block.Instructions
                                            |> List.map (function
                                                | Buk.Mir.MirInitializeLocal(local, value) ->
                                                    Buk.Mir.MirInitializeLocal(local, duplicate value)
                                                | Buk.Mir.MirStoreLocal(local, value) ->
                                                    Buk.Mir.MirStoreLocal(local, duplicate value)
                                                | instruction -> instruction) }) }) }

        let rejected admission =
            forged <- 0

            match admission forge with
            | Error(problem: string) ->
                Assert.True(forged > 0, "the probe forged no sum construction")
                Assert.StartsWith("MIR021", problem)
            | Ok() -> failwith "a forged sum payload arity was admitted"

        let generic = Buk.Mir.Pipeline.lower builtins hir
        rejected (fun forge -> Buk.Mir.Pipeline.tryAdmitSemanticGenericUnchecked forge generic)

        for policy in [ Production; Paranoid ] do
            let instantiated =
                Buk.Mir.Pipeline.instantiateWithWork policy (Buk.Mir.MirWork.unmetered ignore ignore) generic
                |> Helpers.get

            rejected (fun forge -> Buk.Mir.Pipeline.tryAdmitInstantiatedUnchecked forge instantiated)

    [<Fact; Trait("Category", "MIR"); Trait("Category", "Hostile")>]
    member _.``a forged sum payload arity under a checked conformance contract is a structured rejection``() =
        // T3.11 placement (ruling R56): the P6 refinement check runs before the shape pre-pass by
        // design (a source contract error dominates verifier invariants), so it walks a forged body
        // first; it must still end in a structured rejection, never an exception.
        let bound =
            Helpers.bind
                "module Main; view struct TestView { Value: i32; } union Choice { Some(i32), None } interface Lending { func Borrow(source: Self): TestView; } struct Cell { Value: i32; } conform Cell to Lending { func Borrow(source: Cell): TestView { let choice = Choice.Some(source.Value); if choice is .Some(value) { return TestView { Value: value }; } return TestView { Value: 0 }; } } export func Main(): i32 { return 42; }"
            |> Helpers.get

        let builtins = Helpers.builtins bound.Module.Context
        let hir = Hir.lower bound |> Hir.verify builtins |> Helpers.get
        let mutable forged = 0

        let duplicate (value: Buk.Mir.MirValue) =
            match value.Kind with
            | Buk.Mir.MirSumCase(typeId, caseId, [ payload ]) ->
                forged <- forged + 1

                { value with
                    Kind = Buk.Mir.MirSumCase(typeId, caseId, [ payload; payload ]) }
            | _ -> value

        let forgeFunction (function': Buk.Mir.MirFunction) =
            { function' with
                Blocks =
                    function'.Blocks
                    |> List.map (fun block ->
                        { block with
                            Instructions =
                                block.Instructions
                                |> List.map (function
                                    | Buk.Mir.MirInitializeLocal(local, value) ->
                                        Buk.Mir.MirInitializeLocal(local, duplicate value)
                                    | Buk.Mir.MirStoreLocal(local, value) ->
                                        Buk.Mir.MirStoreLocal(local, duplicate value)
                                    | instruction -> instruction) }) }

        let forge (body: Buk.Mir.UncheckedMir) =
            { body with
                Functions = body.Functions |> List.map forgeFunction }

        let generic = Buk.Mir.Pipeline.lower builtins hir
        Assert.Equal(Ok(), Buk.Mir.Pipeline.tryAdmitSemanticGenericUnchecked id generic)

        match Buk.Mir.Pipeline.tryAdmitSemanticGenericUnchecked forge generic with
        | Error problem ->
            Assert.True(forged > 0, "the probe forged no sum construction")
            Assert.StartsWith("MIR021", problem)
        | Ok() -> failwith "a forged sum payload arity was admitted"

    [<Fact>]
    member _.``a skipped check is skipped by Production, rejects under Paranoid and is recorded under Shadow``() =
        let rejection = Buk.Mir.InvariantViolation "MIR062 synthetic rejection"
        let runs = ref 0

        let rejecting () =
            runs.Value <- runs.Value + 1
            Error rejection

        let accepting () =
            runs.Value <- runs.Value + 1
            Ok 2

        let throwing () : Result<int, Buk.Mir.MirRejection> =
            runs.Value <- runs.Value + 1
            invalidOp "synthetic verifier crash"

        let skipped policy verify =
            Buk.Mir.MirAdmission.skippedCheck policy "Primitive" verify 1

        let recorded expected =
            function
            | Ok(1, [ "Primitive", Buk.Mir.InvariantViolation problem ]) -> Assert.Equal(expected, problem)
            | other -> failwithf "expected the unverified body and one record, got %A" other

        // Production never runs the check.
        for verify in [ rejecting; accepting; throwing ] do
            match skipped Production verify with
            | Ok(1, []) -> ()
            | other -> failwithf "Production ran a skipped check: %A" other

        Assert.Equal(0, runs.Value)

        // Paranoid reports the check's outcome; a verifier crash stays a crash.
        match skipped Paranoid rejecting with
        | Error(Buk.Mir.InvariantViolation problem) -> Assert.Equal("MIR062 synthetic rejection", problem)
        | other -> failwithf "Paranoid did not reject: %A" other

        match skipped Paranoid accepting with
        | Ok(2, []) -> ()
        | other -> failwithf "Paranoid did not accept: %A" other

        Assert.Throws<InvalidOperationException>(fun () -> skipped Paranoid throwing |> ignore)
        |> ignore

        // Shadow continues with the unverified body and records the rejection, or the crash.
        for mode in [ ShadowRecord; ShadowAssert ] do
            skipped (Shadow mode) rejecting |> recorded "MIR062 synthetic rejection"

            match skipped (Shadow mode) accepting with
            | Ok(2, []) -> ()
            | other -> failwithf "Shadow changed an accepted check: %A" other

            skipped (Shadow mode) throwing
            |> recorded "verifier exception in Primitive: synthetic verifier crash"

        Assert.Equal(9, runs.Value)

        // Cancellation and work capacity are request outcomes: they propagate under Shadow.
        Assert.Throws<OperationCanceledException>(fun () ->
            skipped (Shadow ShadowRecord) (fun () -> raise (OperationCanceledException()))
            |> ignore)
        |> ignore

        let queries = QueryExecutor()

        let escaped = ref "not run"

        // Work is charged inside a query evaluation, as compilation charges it.
        let evaluated =
            queries.Evaluate(
                QueryKey.create "skipped-check-capacity",
                Threading.CancellationToken.None,
                (fun () ->
                    try
                        skipped (Shadow ShadowRecord) (fun () ->
                            queries.CheckWork(Threading.CancellationToken.None, "verify-work", 0)
                            Ok 2)
                        |> ignore

                        escaped.Value <- "swallowed"
                    with error when QueryWork.isCapacityExceeded error ->
                        escaped.Value <- "propagated"
                        reraise ()

                    Ok()),
                fun () -> ContentHash.ofString "unused"
            )

        Assert.Equal("propagated", escaped.Value)

        match evaluated with
        | Error(QueryError.Capacity capacity) -> Assert.Equal("verify-work", capacity.Limit)
        | other -> failwithf "expected verify-work capacity, got %A" other

    [<Fact>]
    member _.``a driver transition reports recorded rejections, records a later transform failure and fails under assert``
        ()
        =
        let directory =
            Path.Combine(Path.GetTempPath(), "buk-shadow-transition-" + Guid.NewGuid().ToString("N"))

        let verification policy directory =
            { Policy = policy
              Case = "root"
              FileName = fun fileId -> $"member-{SourceFileId.value fileId}.buk"
              Locate = fun offset -> "member-1.buk", offset
              Directory = directory
              Findings = ShadowFindingCount() }

        let render rejection =
            CompilerInvariantFailure(Buk.Mir.MirRejection.message rejection)

        let recorded = Buk.Mir.InvariantViolation "MIR062 recorded by a skipped check"

        let fields (record: JsonElement) =
            record.GetProperty("phase").GetString(),
            record.GetProperty("rule").GetString(),
            record.GetProperty("id").GetString()

        let crash () : Result<string, Buk.Mir.MirRejection> = invalidOp "MIR099 crash"
        let none (_: string) : (string * Buk.Mir.MirRejection) list = []

        try
            let record = verification (Shadow ShadowRecord) (Some directory)

            // Before any record, a failing transform is only the failure itself.
            Assert.Throws<InvalidOperationException>(fun () ->
                VerificationShadow.transition record (ref false) render "Specialized" crash none
                |> ignore)
            |> ignore

            Assert.Empty(VerificationFixture.records directory)

            // A body with a recorded rejection: Production's outcome, one record.
            let shadowed = ref false

            match
                VerificationShadow.transition record shadowed render "Specialized" (fun () -> Ok "body") (fun _ ->
                    [ "Specialized", recorded ])
            with
            | Ok "body" -> ()
            | other -> failwithf "expected Production's body, got %A" other

            Assert.True(shadowed.Value)

            Assert.Equal<(string * string * string) list>(
                [ "Specialized", "invariant", "MIR062" ],
                VerificationFixture.records directory |> List.map fields
            )

            // After it, a transform that throws, or returns a non-user rejection, is its own case
            // (T3.1 KILL), and the failure still propagates; cancellation is not a transform failure.
            Assert.Throws<InvalidOperationException>(fun () ->
                VerificationShadow.transition record shadowed render "Primitive" crash none
                |> ignore)
            |> ignore

            match
                VerificationShadow.transition
                    record
                    shadowed
                    render
                    "CodegenReady"
                    (fun () -> Error(Buk.Mir.InvariantViolation "MIR030 transform rejected"))
                    none
            with
            | Error(CompilerInvariantFailure problem) -> Assert.StartsWith("MIR030", problem)
            | other -> failwithf "expected the transform's failure, got %A" other

            Assert.Throws<OperationCanceledException>(fun () ->
                VerificationShadow.transition
                    record
                    shadowed
                    render
                    "CodegenReady"
                    (fun () -> raise (OperationCanceledException()))
                    none
                |> ignore)
            |> ignore

            Assert.Equal<(string * string * string) list>(
                [ "Specialized", "invariant", "MIR062"
                  "Primitive", "transform-failure", "MIR099"
                  "CodegenReady", "transform-failure", "MIR030" ],
                VerificationFixture.records directory |> List.map fields
            )

            // Shadow assert: the recorded rejection fails the request, with its record.
            match
                VerificationShadow.transition
                    (verification (Shadow ShadowAssert) None)
                    (ref false)
                    render
                    "Specialized"
                    (fun () -> Ok "body")
                    (fun _ -> [ "Specialized", recorded ])
            with
            | Error(CompilerInvariantFailure problem) ->
                Assert.StartsWith("shadow-assert: ", problem)
                Assert.Contains("\"phase\":\"Specialized\"", problem)
                Assert.Contains("\"id\":\"MIR062\"", problem)
            | other -> failwithf "expected a shadow-assert failure, got %A" other

            // A verifier crash inside a skipped check under Shadow assert reaches the driver as a
            // finding and fails the request, instead of an ICE that loses Production's outcome.
            match
                VerificationShadow.transition
                    (verification (Shadow ShadowAssert) None)
                    (ref false)
                    render
                    "CodegenReady"
                    (fun () ->
                        Buk.Mir.MirAdmission.skippedCheck
                            (Shadow ShadowAssert)
                            "CodegenReady"
                            (fun () -> invalidOp "synthetic verifier crash")
                            "unverified")
                    snd
            with
            | Error(CompilerInvariantFailure problem) ->
                Assert.StartsWith("shadow-assert: ", problem)
                Assert.Contains("\"phase\":\"CodegenReady\"", problem)
                Assert.Contains("\"rule\":\"invariant\"", problem)
            | other -> failwithf "expected a shadow-assert failure, got %A" other
        finally
            if Directory.Exists directory then
                Directory.Delete(directory, true)
