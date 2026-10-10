// What this file is:
// Verification policy tests (PERF-VERIFY-001 T3.1 and T3.5; decisions VC1, VC1-R, CORPUS1).
// `VerificationPolicyTests` is one xUnit class.
// What it does:
// Checks the BUK_VERIFY setting (four policies, anything else refused), the record rendering of a
// Shadow rejection, and builds one program in process under Production, Shadow record and Shadow
// assert: Shadow reports Production's outcome, every record it writes names a check after
// SemanticGeneric, the build root and a diagnostic Paranoid also reports, and Shadow assert fails
// exactly when records exist.
// Why and how:
// Shadow is the evidence route of VC1 and the S3 guard of CORPUS1, so it must never change an
// outcome and must name what it found as the program would report it. The program is a defer
// case whose rejection was later-only at the sprint's base; the assertions hold whether or not a
// fact producer has moved its rejection to SemanticGeneric.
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
        | Error(UserDiagnostics diagnostics) ->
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
    member _.``a shadow rejection renders one record per diagnostic with its location``() =
        let verification =
            { Policy = Shadow ShadowRecord
              Case = "root"
              FileName = fun fileId -> $"member-{SourceFileId.value fileId}.buk"
              Directory = None }

        let diagnostic offset =
            { Id = "SEM202"
              Category = DiagnosticCategory.Semantic
              Stage = "borrow"
              FileId = Some(SourceFileId.create 2)
              Range = Some { Start = offset; Length = 1 }
              Message = "conflict"
              Related = []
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
    member _.``shadow reports Production's outcome and records only what a skipped check rejects``() =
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

        Assert.Equal<string list>(production, VerificationFixture.outcome shadow)

        let records = VerificationFixture.records directory

        for record in records do
            Assert.Contains(
                record.GetProperty("phase").GetString(),
                [ "SemanticGeneric-derivation"
                  "Instantiated"
                  "Specialized"
                  "Primitive"
                  "CodegenReady" ]
            )

            Assert.Equal(Path.GetFullPath root, Path.GetFullPath(record.GetProperty("case").GetString()))
            Assert.Equal("src/main.buk", record.GetProperty("file").GetString())
            // A recorded rejection is one Paranoid reports.
            let id = record.GetProperty("id").GetString()
            Assert.True(paranoid |> List.exists _.StartsWith(id + " "), $"{id} not in {paranoid}")

        let assertDirectory = Path.Combine(root, "assert")

        match
            VerificationFixture.build
                (VerificationFixture.request
                    [ "BUK_VERIFY", Some "shadow-assert"
                      "BUK_VERIFY_SHADOW_DIR", Some assertDirectory ])
                root
        with
        | Error(CompilerInvariantFailure problem) when not records.IsEmpty ->
            Assert.StartsWith("shadow-assert: ", problem)
            // The request fails at the first phase that records; what it recorded was recorded.
            Assert.NotEmpty(VerificationFixture.records assertDirectory)
        | other when records.IsEmpty -> Assert.Equal<string list>(production, VerificationFixture.outcome other)
        | other -> failwithf "expected a shadow-assert failure for %d records, got %A" records.Length other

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
                        |> Buk.Mir.Pipeline.instantiateWithWork policy verify mir
                        |> Result.bind (Buk.Mir.Pipeline.specializeWithWork policy verify mir)
                        |> Result.bind (Buk.Mir.Pipeline.primitiveWithWork policy verify mir)
                        |> Result.bind (Buk.Mir.Pipeline.codegenReadyWithWork policy verify mir)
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

        // The skipped checks are bounded by their own counter, capped like mir-work.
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
                Buk.Mir.Pipeline.instantiateWithWork policy ignore ignore generic |> Helpers.get

            let specialized =
                Buk.Mir.Pipeline.specializeWithWork policy ignore ignore instantiated
                |> Helpers.get

            let primitive =
                Buk.Mir.Pipeline.primitiveWithWork policy ignore ignore specialized
                |> Helpers.get

            let ready =
                Buk.Mir.Pipeline.codegenReadyWithWork policy ignore ignore primitive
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
        Assert.DoesNotMatch(convenience, "Pipeline.codegenReadyWithWork policy verify check primitive")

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
                Buk.Mir.Pipeline.instantiateWithWork policy ignore ignore generic |> Helpers.get

            rejected (fun forge -> Buk.Mir.Pipeline.tryAdmitInstantiatedUnchecked forge instantiated)
