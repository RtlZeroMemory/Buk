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
