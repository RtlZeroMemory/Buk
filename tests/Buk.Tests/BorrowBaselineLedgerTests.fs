// What this file is:
// The compiler-free reconciliation tests of the provisional borrow baseline census.
// What it does:
// Re-derives documentary identities, matrix marks, stub membership and pin inputs;
// rejects lost provenance, stale evidence and unjustified census dispositions.
// Why and how:
// BorrowBaselineLedger keeps historical claims separate from executed observations.
// Matrix discovery/header/input identity and Corpus parsing stay with their owners.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open Buk.Project
open Xunit

module internal BorrowBaselineLedger =
    let root = BorrowMatrixTools.root
    let ledgerPath = "roadmap/assessments/borrow-baseline-001/census.json"

    let read (path: string) =
        JsonNode.Parse(File.ReadAllText(Path.Combine(root, path)))

    let items (node: JsonNode) = node.AsArray() |> Seq.toList

    let text (node: JsonNode) =
        if isNull node then "" else node.GetValue<string>()

    let field (name: string) (node: JsonNode) =
        if isNull node then "" else text node.[name]

    let hash (path: string) =
        File.ReadAllBytes path |> SHA256.HashData |> Convert.ToHexStringLower

    let strings node = items node |> List.map text

    // CO-R14: an executed input is current when it equals the case's pinned closure key, or the
    // case's live whole-library key (the identity it was recorded under before CO-R14): both bind
    // the case's current files, and the whole key binds every library byte too.
    let observedInput (pin: JsonNode) (actual: IDictionary<string, JsonNode>) (value: string) =
        value = text pin.["inputSha256"]
        || (actual.ContainsKey(text pin.["id"])
            && value = text actual.[text pin.["id"]].["wholeInputSha256"])

    // CO-R10 content anchors: the SHA-256 of one line's UTF-8 text without its terminator,
    // as roadmap/assessments/borrow-closeout-002/census-anchor-repin.py and `truth` compute it.
    let lineHash (line: string) =
        Encoding.UTF8.GetBytes(line.TrimEnd('\r'))
        |> SHA256.HashData
        |> Convert.ToHexStringLower

    let anchorLines (path: string) =
        File.ReadAllText(path).Split('\n') |> Array.map lineHash |> Array.toList

    // C10: the repository paths (relative, `/`-separated) whose working bytes are not the
    // bytes git stores for them (`git hash-object` with its filters against `--no-filters`),
    // for example a CRLF working copy of an LF blob. A pin of such bytes holds only in the
    // checkout that took it, so the ledger refuses it there instead of on clean checkouts.
    let uncommittedForm (paths: string list) =
        let paths = paths |> List.distinct |> List.sort

        if paths.IsEmpty then
            Set.empty
        else
            let ids (filters: bool) =
                let start =
                    Diagnostics.ProcessStartInfo(
                        "git",
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false
                    )

                for argument in
                    [ "-C"; root; "hash-object" ]
                    @ (if filters then [] else [ "--no-filters" ])
                    @ [ "--stdin-paths" ] do
                    start.ArgumentList.Add argument

                use git = Diagnostics.Process.Start start
                let errors = git.StandardError.ReadToEndAsync()
                let output = git.StandardOutput.ReadToEndAsync()
                git.StandardInput.Write(String.concat "\n" paths + "\n")
                git.StandardInput.Close()
                git.WaitForExit()

                let lines =
                    output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    |> Array.map (fun line -> line.Trim())

                if git.ExitCode <> 0 || lines.Length <> paths.Length then
                    invalidOp ("git hash-object over pinned paths failed: " + errors.Result.Trim())

                lines

            let filtered = ids true
            let raw = ids false

            paths
            |> List.mapi (fun index path -> path, filtered.[index] <> raw.[index])
            |> List.filter snd
            |> List.map fst
            |> Set.ofList

    // This is the replay's failure policy over an already canonically judged
    // class, not another classifier. Both collection and ledger consume it.
    let replayResult (records: JsonNode list) =
        if
            records
            |> List.forall (fun record ->
                List.contains (field "class" record) [ "ok"; "unsupported" ]
                && isNull record.["knownFailure"])
        then
            "passed"
        else
            "failed"

    let collectedObservationFacts (record: JsonNode) =
        let facts = JsonObject()
        facts.["caseId"] <- record.["id"].DeepClone()
        facts.["inputSha256"] <- record.["inputSha256"].DeepClone()
        let outcome = field "outcome" record

        facts.["outcome"] <-
            JsonValue.Create(
                if outcome = "internal" then "internal-error"
                elif outcome = "tool-error" then "unresolved"
                else outcome
            )

        if field "failure" record = "BUK_RUNTIME_ORACLE_VIOLATION_V1" then
            facts.["nativeFailure"] <- record.["failure"].DeepClone()

        facts.["oracleClass"] <- record.["class"].DeepClone()
        facts.["replayResult"] <- JsonValue.Create(replayResult [ record ])

        let ids =
            [ yield! items record.["diagnostics"] |> List.map (field "id")
              for emitted in
                  Regex.Matches(field "failure" record, "(?<![A-Za-z0-9])(?:MIR|HIR|CGN|SEM|LNK|PRJ)[0-9]{3}(?![0-9])") do
                  yield emitted.Value ]
            |> List.distinct

        facts.["diagnosticIds"] <- JsonArray([| for id in ids -> JsonValue.Create id :> JsonNode |])
        facts.["stage"] <- null
        facts.["snapshotStage"] <- record.["stage"].DeepClone()

        facts.["exitCode"] <-
            if isNull record.["runExit"] then
                null
            else
                record.["runExit"].DeepClone()

        facts :> JsonNode

    // Consumes the canonically judged raw case, including native failures; never reclassifies it.
    let collectedObservationProblems (record: JsonNode) (observation: JsonNode) status =
        let facts = collectedObservationFacts record
        let problems = ResizeArray<string>()

        for name in
            [ "caseId"
              "inputSha256"
              "outcome"
              "diagnosticIds"
              "stage"
              "snapshotStage"
              "exitCode" ] do
            if
                not (observation.AsObject().ContainsKey name)
                || not (JsonNode.DeepEquals(observation.[name], facts.[name]))
            then
                problems.Add("observation raw " + name)

        for name in [ "oracleClass"; "replayResult"; "nativeFailure" ] do
            if
                observation.AsObject().ContainsKey name
                && not (JsonNode.DeepEquals(observation.[name], facts.[name]))
            then
                problems.Add("observation raw " + name)

        if
            facts.AsObject().ContainsKey "nativeFailure"
            && not (observation.AsObject().ContainsKey "nativeFailure")
        then
            problems.Add "observation raw nativeFailure deleted"

        if field "replayResult" facts = "failed" && status <> "open" && status <> "ejected" then
            problems.Add "failed replay closure"

        List.ofSeq problems

    // Reuse the matrix's one canonical snapshot judge. All generated comparison
    // files stay in test artifacts; retained input bytes are never rewritten.
    let judgeSnapshot (snapshot: JsonNode) (directory: string) =
        let captured = Path.Combine(directory, "judged-snapshot.json")
        File.WriteAllText(captured, snapshot.ToJsonString())

        let exit, log =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromMinutes 1.)
                [ BorrowMatrixTools.script "borrow-matrix.ps1"
                  "compare"
                  "-Baseline"
                  captured
                  "-Output"
                  captured ]

        File.WriteAllText(Path.Combine(directory, "compare.log"), log)
        exit, log

    // Only glue to the existing harness count owner: no local XML/count parser,
    // compiler/image load, build, grant or receipt issuance. Historical assembly
    // provenance is supplied from the pinned snapshot, never inferred from TRX.
    let readHarnessRun (trx: string) (assembly: string) (requirePassing: bool) =
        let directory = Helpers.testArtifactRoot "brt"
        let script = Path.Combine(directory, "read-trx.ps1")
        let output = Path.Combine(directory, "counts.json")

        File.WriteAllText(
            script,
            """param([string] $Root, [string] $Trx, [string] $Assembly, [string] $Output, [string] $Mode)
$ErrorActionPreference = 'Stop'
$script:RepositoryRoot = $Root
. (Join-Path $Root 'tools/harness-state.ps1')
$evidence = if ($Mode -eq 'passing') { Read-TestEvidence @($Trx) '' $Assembly } else { Read-TestRunEvidence @($Trx) '' $Assembly }
[IO.File]::WriteAllText($Output, ($evidence | ConvertTo-Json -Depth 12))
"""
        )

        let mode = if requirePassing then "passing" else "retained"

        let exit, log =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromSeconds 30.)
                [ script
                  "-Root"
                  root
                  "-Trx"
                  trx
                  "-Assembly"
                  assembly
                  "-Output"
                  output
                  "-Mode"
                  mode ]

        File.WriteAllText(Path.Combine(directory, "read-trx.log"), log)

        if exit = 0 then
            Ok(JsonNode.Parse(File.ReadAllText output))
        else
            Error log

    // Compare one owner's canonical count shape. The retained packet must bind
    // skipped; a projection may omit that claim, but cannot contradict it or add
    // an unowned notExecuted/total alias around the harness's outcome checks.
    let memberCountProblems (anchorCounts: JsonNode) (identityCounts: JsonNode) (actual: JsonNode) =
        let problems = ResizeArray<string>()

        for label, counts in [ "anchor", anchorCounts; "identity", identityCounts ] do
            for property in counts.AsObject() do
                if not (List.contains property.Key [ "attempted"; "passed"; "failed"; "skipped" ]) then
                    problems.Add("member count schema " + label + " " + property.Key)

        for projected, measured in [ "attempted", "executed"; "passed", "passed"; "failed", "failed" ] do
            if
                not (
                    JsonNode.DeepEquals(anchorCounts.[projected], actual.[measured])
                    && JsonNode.DeepEquals(identityCounts.[projected], actual.[measured])
                )
            then
                problems.Add("member harness counts " + projected)

        if not (JsonNode.DeepEquals(identityCounts.["skipped"], actual.["skipped"])) then
            problems.Add "member harness counts identity skipped"

        if
            anchorCounts.AsObject().ContainsKey "skipped"
            && not (JsonNode.DeepEquals(anchorCounts.["skipped"], actual.["skipped"]))
        then
            problems.Add "member harness counts anchor skipped"

        List.ofSeq problems

    // These are the retained CONTRACT packet's existing request-identity owners,
    // not the mixed global wrapper. Route selection never depends on anchor IDs
    // or free-form routeDetail strings. Missing request families are not inferred.
    let memberRequestIdentities (source: string) (identity: JsonNode) =
        match source with
        | "captures" -> items identity.["captures"] |> List.map (fun capture -> capture.["identity"])
        | "comparisons" ->
            items identity.["comparisons"]
            |> List.collect (fun comparison -> [ comparison.["identityBefore"]; comparison.["identityAfter"] ])
        | "request" -> [ identity.["requestIdentityBefore"]; identity.["requestIdentityAfter"] ]
        | _ -> []

    // The mandatory kind agrees with the retained container/schema. Member TRX
    // uses the harness count owner and its original assembly-path metadata;
    // replay JSON binds wrapper -> original manifest -> snapshot/TRX. Raw cases
    // still determine closure when a caller deletes tags or changes the kind.
    let anchorFacts (readRun: string -> string -> bool -> Result<JsonNode, string>) (anchor: JsonNode) =
        let problems = ResizeArray<string>()

        let check condition problem =
            if not condition then
                problems.Add problem

        let anchorId = field "id" anchor
        let evidenceKind = field "evidenceKind" anchor

        check
            (List.contains evidenceKind [ "member-evidence"; "replay-collection" ])
            ("anchor evidence kind " + anchorId)

        let mutable records = []

        let pinnedFile (relative: string) (sha: string) =
            if
                not (relative.StartsWith("roadmap/assessments/", StringComparison.Ordinal))
                || relative.Contains("../")
                || relative.Contains('\\')
            then
                invalidOp ("nonportable anchored evidence " + anchorId)

            let path = Path.Combine(root, relative)

            if not (File.Exists path) || hash path <> sha then
                invalidOp ("anchored evidence hash drift " + relative)

            path

        try
            let payloadPath =
                pinnedFile (field "evidencePath" anchor) (field "evidenceSha256" anchor)

            let payload =
                if String.Equals(Path.GetExtension payloadPath, ".trx", StringComparison.OrdinalIgnoreCase) then
                    check (evidenceKind = "member-evidence") ("anchor evidence kind " + anchorId)

                    // These historical paths are supplied from retained member
                    // metadata. Reading their TRX never loads an old/current image.
                    let identityPath =
                        pinnedFile (field "identityEvidencePath" anchor) (field "identityEvidenceSha256" anchor)

                    let identity = JsonNode.Parse(File.ReadAllText identityPath)

                    for boundary in [ "identityBefore"; "identityAfter" ] do
                        for name in [ "sourceCommit"; "tree"; "assemblySha256"; "driverSha256" ] do
                            check
                                (field name identity.[boundary] = field name anchor)
                                ("member identity " + boundary + " " + name + " " + anchorId)

                    check (field "command" identity = field "command" anchor) ("member command " + anchorId)

                    let provenance = anchor.["routeProvenance"]

                    match field "state" provenance with
                    | "captured-source" ->
                        let compilerField =
                            match field "physicalRoute" provenance with
                            | "cli-source" -> "cliCompilerSha256"
                            | "service-source" -> "compilerSha256"
                            | _ -> ""

                        check
                            (field "route" anchor = "source" && compilerField <> "")
                            ("member route provenance " + anchorId)

                        let requests = memberRequestIdentities (field "identitySource" provenance) identity
                        check (not (List.isEmpty requests)) ("member request provenance " + anchorId)

                        for request in requests do
                            check (not (isNull request)) ("member request provenance " + anchorId)

                            if not (isNull request) then
                                check
                                    (not (isNull request.["qualifyingSourcePin"])
                                     && request.["qualifyingSourcePin"].GetValue<bool>())
                                    ("member request source pin " + anchorId)

                                for name in [ "sourceCommit"; "tree"; "assemblySha256"; "driverSha256" ] do
                                    check
                                        (field name request = field name anchor)
                                        ("member request " + name + " " + anchorId)

                                check
                                    (compilerField <> ""
                                     && field compilerField request = field "compilerSha256" anchor)
                                    ("member request compiler " + anchorId)

                                check
                                    (field "verificationPolicy" request = field "verificationPolicy" anchor)
                                    ("member request policy " + anchorId)

                    | "historical-gap" ->
                        check
                            (List.contains (field "route" anchor) [ "native"; "source-free"; "raw-contract" ]
                             && field "reason" provenance <> ""
                             && field "qualification" provenance = "historical-only")
                            ("member historical provenance gap " + anchorId)
                    | _ -> check false ("member route provenance " + anchorId)

                    let counts =
                        match readRun payloadPath (field "assemblyPath" anchor) false with
                        | Ok counts -> counts
                        | Error error -> invalidOp ("member harness evidence " + error)

                    for problem in memberCountProblems anchor.["resultCounts"] identity.["resultCounts"] counts do
                        problems.Add(problem + " " + anchorId)

                    null
                else
                    JsonNode.Parse(File.ReadAllText payloadPath)

            let rawReplay =
                match payload with
                | :? JsonObject -> field "schemaVersion" payload = "buk.borrow-baseline-replay-evidence.v1"
                | _ -> false

            check (rawReplay = (evidenceKind = "replay-collection")) ("anchor evidence kind " + anchorId)

            if rawReplay then
                records <- items payload.["cases"]

                let manifestPath =
                    pinnedFile (field "runEvidencePath" anchor) (field "runEvidenceSha256" anchor)

                let manifest = JsonNode.Parse(File.ReadAllText manifestPath)

                let runs =
                    items manifest.["runs"]
                    |> List.filter (fun run -> field "id" run = field "runId" anchor)

                if runs.Length <> 1 then
                    invalidOp ("collection run identity " + anchorId)

                let run = runs.Head

                for name in
                    [ "sourceCommit"
                      "tree"
                      "compilerSha256"
                      "assemblySha256"
                      "driverSha256"
                      "verificationPolicy"
                      "route"
                      "command"
                      "evidencePath"
                      "evidenceSha256" ] do
                    check (field name run = field name anchor) ("collection run " + name + " " + anchorId)

                for boundary in [ "identityBefore"; "identityAfter" ] do
                    check
                        (JsonNode.DeepEquals(payload.[boundary], anchor.[boundary])
                         && JsonNode.DeepEquals(run.[boundary], anchor.[boundary]))
                        ("collection raw " + boundary + " " + anchorId)

                let artifact suffix =
                    let candidates =
                        items run.["artifacts"]
                        |> List.filter (fun item ->
                            (field "path" item).EndsWith("/" + suffix, StringComparison.Ordinal))

                    if candidates.Length <> 1 then
                        invalidOp ("collection missing artifact " + suffix)

                    pinnedFile (field "path" candidates.Head) (field "sha256" candidates.Head)

                let snapshotPath = artifact "snapshot.json"
                let snapshot = JsonNode.Parse(File.ReadAllText snapshotPath)
                check (hash snapshotPath = field "snapshotSha256" payload) ("collection raw snapshot hash " + anchorId)

                check
                    (JsonNode.DeepEquals(snapshot.["cases"], payload.["cases"]))
                    ("collection authentic record drift " + anchorId)

                let judged, log = judgeSnapshot snapshot (Helpers.testArtifactRoot "bra")
                check (judged = 0) ("collection canonical judge " + anchorId + ": " + log)

                check
                    (field "compilerSha256" snapshot.["compiler"] = field "compilerSha256" anchor
                     && field "sha256" snapshot.["engineBinary"] = field "assemblySha256" anchor)
                    ("collection snapshot image drift " + anchorId)

                check
                    (field "commit" snapshot.["compiler"] = field "sourceCommit" anchor)
                    ("collection snapshot source drift " + anchorId)

                for record in records do
                    check (isNull record.["knownFailure"]) ("collection forbidden raw mark " + field "id" record)

                let actualCounts =
                    match readRun (artifact "tests.trx") (field "path" snapshot.["engineBinary"]) false with
                    | Ok counts -> counts
                    | Error error -> invalidOp ("collection harness evidence " + error)

                for projected, actual in
                    [ "attempted", "executed"
                      "passed", "passed"
                      "failed", "failed"
                      "skipped", "skipped" ] do
                    check
                        (JsonNode.DeepEquals(anchor.["resultCounts"].[projected], actualCounts.[actual])
                         && JsonNode.DeepEquals(run.["resultCounts"].[projected], actualCounts.[actual]))
                        ("collection harness counts " + projected + " " + anchorId)

                let passed =
                    records
                    |> List.filter (fun record -> replayResult [ record ] = "passed")
                    |> List.length

                for counts in [ payload.["caseResultCounts"]; run.["caseResultCounts"] ] do
                    check
                        (counts.["attempted"].GetValue<int>() = records.Length
                         && counts.["passed"].GetValue<int>() = passed
                         && counts.["failed"].GetValue<int>() = records.Length - passed)
                        ("collection native case counts " + anchorId)

                for result in [ payload.["replayResult"]; run.["replayResult"] ] do
                    check
                        (isNull result || text result = replayResult records)
                        ("collection raw replay result " + anchorId)
        with ex ->
            problems.Add("collection anchored evidence " + anchorId + ": " + ex.Message)

        records, List.ofSeq problems

    let stubNames =
        [ "RELATION-ANY-SOURCE-002"
          "MUSTDROP-INLINE-TAKE-ARG-001"
          "CLEANUP-JOIN-TAKE-001"
          "GENERIC-PANIC-EDGE-001"
          "MATCH-TAKE-TRANSFER-PLACEMENT-001"
          "FALLIBLE-TAKE-RECLAIM-001"
          "FORWARDED-LENDING-DEFAULT-ICE-001"
          "SPAN-INDEX-VIEW-COPY-001"
          "CLOSURE-RAW-VIEW-EVIDENCE-001"
          "VERIFIER-CONFORMANCE-EMPTY-SLOT-001"
          "ASYNC-GENERIC-CLOSURE-FRAME-001"
          "TEMPLATE-SUSPENSION-FACTS-001"
          "RAW-RECONSTRUCTION-DIAG-001"
          "DIAG-003/item13" ]

    let joinNames =
        [ "a",
          [ "p-struct"
            "p-tuple"
            "p-let"
            "p-letty"
            "p-var"
            "p-match"
            "p-nested"
            "p-assign" ]
          "b", [ "tk2"; "tk6"; "tk7"; "tk8"; "tk3"; "tk5" ]
          "c", [ "r4" ]
          "d", [ "r6" ] ]

    let requiredVariants =
        [ "RELATION-ANY-SOURCE-002", [ "ra02b-original"; "ra02b-reconciled"; "represented-unknown-shape" ]
          "MUSTDROP-INLINE-TAKE-ARG-001",
          [ "inline-Make-Eat"
            "Plain-field"
            "fallible-diverging-catch-field"
            "match-temporary-field"
            "storage-Keep-MakeL"
            "IE37-aggregate-temporaries" ]
          "CLEANUP-JOIN-TAKE-001",
          [ "opposite-order-both-flags"
            "same-order"
            "single-branch"
            "fails-E"
            "three-owners"
            "once-only-reverse-cleanup" ]
          "GENERIC-PANIC-EDGE-001", [ "gp01"; "gp02"; "Set-span-place-write-disposition"; "source-free" ]
          "MATCH-TAKE-TRANSFER-PLACEMENT-001", [ "returned-match-take-binding"; "negative-neighbor" ]
          "FALLIBLE-TAKE-RECLAIM-001",
          [ "join-a-eight"
            "join-b-six"
            "join-c-no-failure-path"
            "join-d-expression-commit"
            "source-free-disposition"
            "forged-HIR-disposition" ]
          "FORWARDED-LENDING-DEFAULT-ICE-001", [ "q1-default-Again"; "q1d-direct-Get"; "live-after-write-unsafe" ]
          "SPAN-INDEX-VIEW-COPY-001", [ "indexed-list-Shared-State-Get-Value"; "binding-HIR-validity" ]
          "CLOSURE-RAW-VIEW-EVIDENCE-001", [ "existing-GeneratedName-method"; "forged-owner-sibling" ]
          // BP-R83: TOTAL-VERIFY TV-14's member-observed internal error.
          "closure-await-nonsuspends-HIR079", [ "located-diagnostic" ]
          // BP-R113 and BP-R134: TOTAL-VERIFY's member-observed internal errors.
          "opaque-call-result-field-return-MIR056", [ "located-diagnostic" ]
          "view-replace-allocation-backed-holder-MIR062", [ "acceptance-runs" ]
          "imported-generic-pattern-lent-view-CMP001", [ "both-library-modes" ]
          "VERIFIER-CONFORMANCE-EMPTY-SLOT-001",
          [ "empty-slot-forgery"
            "g10b-generic-wrapper"
            "g10b-list-u8"
            "g10r-string"
            "producer-import-refusal" ]
          "ASYNC-GENERIC-CLOSURE-FRAME-001", [ "s16-generic-payload"; "second-two-await-two-closure" ]
          "TEMPLATE-SUSPENSION-FACTS-001", [ "unapplied-independent"; "applied-independent"; "type-dependent-neighbor" ]
          "RAW-RECONSTRUCTION-DIAG-001",
          [ "rr01-extent"
            "extent-positive"
            "provenance"
            "backing"
            "initialization"
            "alignment"
            "change-authority" ]
          "splitatmut-list-cursor-forwarded-weaken", [ "executed-regression" ]
          "list-span-box-token-call-MIR061", [ "executed-regression" ]
          "static-bytes-view-struct-MIR061", [ "executed-regression" ]
          "field-visible-call-result-return-MIR032", [ "executed-regression" ]
          "match-arm-move-or-close-MIR049", [ "executed-regression" ]
          // BORROW-CORE-001 integration gate: the p17 Production/Instantiated disagreement (REPAIRS).
          "p17-map-collect-captured-claim-shadow-instantiated", [ "executed-regression" ]
          // rev-total-verify P3-5: the var-holder field Box Get MIR070 (TOTAL-VERIFY follow-up).
          "var-holder-field-box-get-view-MIR070", [ "executed-regression" ]
          // CLOSEOUT-A h3: a closure writing through a directly held token captures it by Look.
          "closure-look-token-capture-HIR079", [ "acceptance-runs" ]
          // BP-R129: internal errors FN3 class B unmasks (JOINS T4.4); programs in
          // roadmap/assessments/borrow-precision-001/probes, no pin until the owner's fix.
          "generic-take-identity-view-struct-MIR061", [ "executed-regression" ]
          "look-holder-write-token-forward-MIR027", [ "executed-regression" ]
          // rev-a g02: the generic closure instance MIR079 that FN3 class A does not fix.
          "generic-closure-instance-whole-result-MIR079", [ "executed-regression" ]
          "DIAG-003/item13",
          [ "historical-MIR061-imported-place"
            "present-source-SEM354"
            "nested-BorrowFallible-SEM202"
            "source-and-source-free-parity" ] ]
        |> Map.ofList

    let baselineKeys =
        [ for name in stubNames do
              yield "internal/" + name
          for group, names in joinNames do
              for name in names do
                  yield "fallible-join/" + group + "/" + name
          for name in
              [ "C04/T1a"
                "C04/T1b"
                "C04/T1c"
                "C05/T2"
                "C05/T2b"
                "C05/T2c"
                "C05/pipeline-kill-at-write"
                "C05/pipeline-divergent-kill"
                "C20/place-cleanup-summary"
                "C33/c1"
                "C33/c3"
                "C33/read-through-control" ] do
              yield "claim/" + name ]
        @ [ "member-observation/SOLVER/C20-named-local-callable-MIR051" ]

    let precisionKeys =
        [ for name in
              [ "g4b2b4-field-store-product-valid"
                "g4b2b4-field-store-token-valid"
                "carrier-change-rearranges-field"
                "box-take-assign-field-valid"
                "field-carrier-source-still-live"
                "carrier-change-rearranges-field-live"
                "call-result-span-of-indexed-element-field"
                "exchange-old-payload-backing" ] do
              yield "precision/tests/corpus/fail/borrow-precision/" + name + ".buk"
          for name in
              [ "rr19a-view-field-store-local-var"
                "rr19b-view-field-store-fresh"
                "rr21-token-reach-flow-insensitive" ] do
              yield "precision/roadmap/assessments/borrow-re-review-2026-09-probes/" + name + ".buk"
          for name in
              [ "parametric-tuple-swap-part-coarse"
                "parametric-tuple-swap-fresh-part-coarse"
                "parametric-method-part-coarse" ] do
              yield "precision/tests/corpus/fail/relation-completion/" + name + ".buk"
          yield "precision/tests/corpus/fail/from-union-borrowed-case.buk"
          for name in [ "ra01-opaque-slot-result"; "ra03-union-payload-callable" ] do
              yield "precision/roadmap/assessments/borrow-backlog-2026-09-probes/" + name + ".buk"
          for suffix in [ "match-guard"; "intervening-loop"; "intervening-block"; "complement" ] do
              yield
                  "precision/tests/corpus/fail/memory-safety/c10-evidence-limit-"
                  + suffix
                  + ".buk"
          for name in
              [ "g10r-from-take-ownedarray-of-span"
                "g10r-generic-from-take-t-span-write"
                "g10r-default-impl-take-span-write" ] do
              yield "precision/BA11-unnamed-neighbor/" + name
          yield "precision/REPLACE-native-mutateOld-false" ]

    // BP-R22/R28/R32/R37/R45 and H integration observations: rows the integration adds from executed probes, each pinned
    // by a reduced case whose current outcome the "BP-R22 census probes" test asserts.
    let integrationKeys =
        [ "integration-observation/BP-R22/holder-from-scratch-MIR062"
          "integration-observation/BP-R22/owned-method-result-return-SEM351"
          "integration-observation/BP-R22/plus-chain-view-recursion-SEM351"
          "integration-observation/BP-R28/move-replace-slot-MIR032"
          "integration-observation/BP-R28/consumer-generic-step-ABI002"
          "integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201"
          "integration-observation/BP-R28/closure-capture-scratch-escape"
          "integration-observation/BP-R28/stated-contract-look-input-escape"
          "integration-observation/BP-R28/failure-payload-scratch-escape"
          "integration-observation/BP-R32/c06-coincident-use-after-free"
          "integration-observation/BP-R37/export-returned-committed-BKI201"
          "integration-observation/BP-R45/loop-call-result-origins"
          "integration-observation/BP-R49/replace-struct-literal-HIR004"
          "integration-observation/BP-R49/closure-token-scratch-escape"
          "integration-observation/BP-R53/x-field-loop-view-SEM351"
          "integration-observation/BP-R55/x-field-wrong-diagnostic"
          "integration-observation/BP-R61/mutable-alias-retention"
          "integration-observation/H/two-token-fn-HIR054" ]

    // Confirmed or contract-unsound soundness rows that stay open through Sprint 1 (BP-R22,
    // BP-R28, BP-R32); their repairs land in the soundness bundle after it.
    let sprintOneOpenSoundness (key: string) =
        [ "claim/C33/"
          "fallible-join/a/"
          "integration-observation/BP-R32/"
          "integration-observation/BP-R45/"
          "integration-observation/BP-R61/"
          "integration-observation/BP-R49/closure-token-scratch-escape"
          "integration-observation/BP-R28/consumer-generic-step-ABI002"
          "integration-observation/BP-R28/closure-capture-scratch-escape"
          "integration-observation/BP-R28/stated-contract-look-input-escape"
          "integration-observation/BP-R28/failure-payload-scratch-escape"
          "member-observation/SOLVER/raw/C06-coincident"
          "claim/C05/T2b" ]
        |> List.exists (fun prefix -> key.StartsWith(prefix, StringComparison.Ordinal))

    let documentaryKeys () =
        let backlog =
            File.ReadAllText(Path.Combine(root, "roadmap/assessments/borrow-backlog-2026-09.md"))

        let plan = File.ReadAllText(Path.Combine(root, "roadmap/borrow-final-plan.md"))

        let section =
            plan.Split("## 6. Disposition matrix (prior borrow work)").[1].Split("## 7.").[0]

        [ for m in Regex.Matches(backlog, @"(?m)^\| (?<id>(WC|IE|FR|DQ|DOC|PP|OOS|CS|TG)-[0-9]+[ab]?) \|") do
              yield "backlog/" + m.Groups.["id"].Value
          for row in items ((read "roadmap/assessments/borrow-qualification-001/residual-scope.json").["cases"]) do
              yield "qualification-residual/" + field "id" row
          for row in items (read "roadmap/assessments/borrow-qualification-001/historical-reconciliation.json") do
              yield "qualification-historical/" + field "originalId" row
          for row in items ((read "roadmap/assessments/borrow-qualification-001/debt-reconciliation.json").["entries"]) do
              yield "qualification-debt/" + field "id" row
          for line in section.Split '\n' do
              if
                  line.StartsWith("| ", StringComparison.Ordinal)
                  && not (line.StartsWith("| ---") || line.StartsWith("| Source"))
              then
                  let title = line.Split('|').[1].Trim()

                  if title <> "Item" then
                      yield "plan-disposition/" + title ]

    // One child projects every live mark and each ledger pin. It never starts a compiler.
    let projection =
        lazy
            let ledger = read ledgerPath
            let directory = Helpers.testArtifactRoot "borrow-baseline-ledger"
            Directory.CreateDirectory directory |> ignore
            let paths = Path.Combine(directory, "paths.json")
            let output = Path.Combine(directory, "source-projection.json")
            let pathArray = JsonArray()

            for case in items ledger.["cases"] do
                if field "kind" case <> "test-method" then
                    pathArray.Add(field "path" case)

            File.WriteAllText(paths, pathArray.ToJsonString())

            let exit, log =
                BorrowMatrixTools.pwsh
                    (TimeSpan.FromMinutes 2.)
                    [ BorrowMatrixTools.script "borrow-matrix.ps1"
                      "census"
                      "-Path"
                      "tests/borrow-matrix"
                      "-CensusPaths"
                      paths
                      "-Output"
                      output ]

            Assert.True((exit = 0), log)
            read (Path.GetRelativePath(root, output))

    // This dated correction binds the two projections to the original phase bytes.
    // It reads no current compiler and does not parse or reclassify diagnostics.
    let overlapProjectionProblems (memberObservations: JsonNode list) (censusObservations: JsonNode list) =
        let problems = ResizeArray<string>()

        let check condition problem =
            if not condition then
                problems.Add("overlap reconciliation " + problem)

        try
            let reconciliation =
                read "roadmap/assessments/borrow-baseline-integration-001/solver-overlap-reconciliation.json"

            let caseId = "solver-evidence/production/c05-overlap-control"
            check (field "caseId" reconciliation = caseId) "case identity"

            let pinned (name: string) =
                let reference = reconciliation.[name]
                let path = field "path" reference
                check (hash (Path.Combine(root, path)) = field "sha256" reference) (name + " hash")
                path

            let packet = read (pinned "resultPacket")
            let phasePath = pinned "phaseEvidence"

            check
                (field "path" reconciliation.["resultPacket"] = "roadmap/assessments/borrow-baseline-solver-evidence-001/evidence/experiments-results.json"
                 && field "sha256" reconciliation.["resultPacket"] = "0c7a8aa28d46c34141b16bcfe054e93d6149abe55a6d9b5297b672e942f1b1b3"
                 && phasePath = "roadmap/assessments/borrow-baseline-solver-evidence-001/evidence/phases/c05-overlap-control.txt"
                 && field "sha256" reconciliation.["phaseEvidence"] = "27ef55d35403eb376237daae7d21f04a92bf72d4168ce04967d6a8b1fe150e40"
                 && (items packet.["artifacts"]
                     |> List.exists (fun artifact ->
                         JsonNode.DeepEquals(artifact.["path"], reconciliation.["phaseEvidence"].["path"])
                         && JsonNode.DeepEquals(artifact.["sha256"], reconciliation.["phaseEvidence"].["sha256"]))))
                "original phase binding"

            for name in [ "sourceCommit"; "tree"; "compilerSha256"; "assemblySha256"; "driverSha256" ] do
                let packetName = if name = "sourceCommit" then "commit" else name
                check (field name reconciliation.["execution"] = field packetName packet) ("execution " + name)

            let expectedFacts =
                JsonNode.Parse(
                    """{"independentAdmission":{"stage":"SemanticGeneric","verificationPolicy":"Paranoid","outcome":"rejected","problem":"MIR061 conflicting imported boundary relation"},"session":{"stage":"CodegenReady","resultKind":"UserDiagnostics","diagnosticIds":["SEM202"],"diagnosticCategory":"Semantic","diagnosticStage":"borrow","diagnosticCount":8}}"""
                )

            check (JsonNode.DeepEquals(reconciliation.["phaseFacts"], expectedFacts)) "phase facts"
            let originalMember = read (pinned "originalConsumer")
            let originalCensus = read (pinned "originalCensus")

            check
                (field "sha256" reconciliation.["originalConsumer"] = "d4558f0c381b484af955a786e40569646f650922e5dad756219be119201110d8")
                "original consumer identity"

            check
                (field "sha256" reconciliation.["originalCensus"] = "abf107db2e46bfe1b441da949914f0d0e84abd75f243c2d26a8f0b130cb23171")
                "original census identity"

            let originalRow =
                items originalCensus.["rows"]
                |> List.find (fun row -> field "id" row = "claim/C05/pipeline-kill-at-write")

            for surface, originals, actual in
                [ "member", items originalMember.["observations"], memberObservations
                  "census", items originalRow.["historicalObservations"], censusObservations ] do
                let matching = List.filter (fun observation -> field "caseId" observation = caseId)
                let originals = matching originals
                let actual = matching actual
                check (originals.Length = 2 && actual.Length = 2) (surface + " projection count")

                for original, observation in Seq.zip originals actual do
                    let expected = original.DeepClone()
                    expected.["diagnosticIds"] <- expectedFacts.["session"].["diagnosticIds"].DeepClone()
                    expected.["phaseFacts"] <- expectedFacts.DeepClone()
                    expected.["classificationArgument"] <- reconciliation.["classificationArgument"].DeepClone()
                    check (JsonNode.DeepEquals(expected, observation)) (surface + " projection facts")
        with ex ->
            problems.Add("overlap reconciliation evidence: " + ex.Message)

        List.ofSeq problems

    let validate (ledger: JsonNode) (current: JsonNode) =
        let errors = ResizeArray<string>()

        let check condition message =
            if not condition then
                errors.Add message

        let named (kind: string) (records: JsonNode list) =
            let result = Dictionary<string, JsonNode>(StringComparer.Ordinal)

            for record in records do
                let id = field "id" record

                check
                    (id <> ""
                     && not (id.Contains '\\')
                     && not (id.StartsWith "/")
                     && not (id.Contains "../"))
                    (kind + ": invalid id " + id)

                check (result.TryAdd(id, record)) (kind + ": duplicate id " + id)

            result

        let hex length (value: string) =
            Regex.IsMatch(value, "\\A[0-9a-f]{" + string length + "}\\z")

        let gap name (row: JsonNode) =
            strings row.["openGaps"] |> List.contains name

        try
            check (field "schemaVersion" ledger = "buk.borrow-baseline-census.v1") "schema"

            check
                (field "phase" ledger = "provisional"
                 || field "phase" ledger = "post-performance")
                "phase"

            check (hex 40 (field "baselineTree" ledger)) "baseline identity"
            check (hex 40 (field "baselineCommit" ledger)) "baseline commit identity"
            check (field "baselineTree" ledger <> field "baselineCommit" ledger) "commit confused with tree"
            // CO-R14: no whole-library identity check. Each case pin folds in its own Std closure
            // (or the whole tree when the closure cannot be read exactly), so the per-case input
            // checks below are the staleness gate and a Std edit invalidates only the cases it reaches.
            let cases = named "case" (items ledger.["cases"])
            let actualCases = named "projection" (items current.["cases"])
            let rows = named "row" (items ledger.["rows"])
            let overlapRow = rows.["claim/C05/pipeline-kill-at-write"]

            let overlapMember =
                read "roadmap/assessments/borrow-baseline-solver-evidence-001/consumer-records.json"

            for problem in
                overlapProjectionProblems
                    (items overlapMember.["observations"])
                    (items overlapRow.["historicalObservations"]) do
                errors.Add problem

            let accounting = ledger.["provisionalAccounting"]

            check
                (accounting.["sourceRows"].GetValue<int>() = rows.Count
                 && accounting.["canonicalCases"].GetValue<int>() = cases.Count)
                "source accounting drift"

            let applicableOpen =
                rows.Values
                |> Seq.filter (fun row ->
                    field "state" row.["applicability"] <> "non-census"
                    && field "status" row = "open")
                |> Seq.toArray

            let openLinks = HashSet<string>(StringComparer.Ordinal)

            for row in applicableOpen do
                for link in strings row.["applicability"].["censusRefs"] do
                    openLinks.Add link |> ignore

            check
                (accounting.["applicableOpenSourceRows"].GetValue<int>() = applicableOpen.Length
                 && accounting.["linkedOpenObligationIds"].GetValue<int>() = openLinks.Count)
                "open obligation accounting drift"

            let nonCensus =
                rows.Values
                |> Seq.filter (fun row -> field "state" row.["applicability"] = "non-census")
                |> Seq.length

            check (accounting.["nonCensusSourceRows"].GetValue<int>() = nonCensus) "non-census accounting drift"

            for kind in
                [ "historical"
                  "soundness"
                  "internal-error"
                  "false-rejection"
                  "diagnostic-stage"
                  "control"
                  "experiment"
                  "unclassified" ] do
                let count =
                    rows.Values
                    |> Seq.filter (fun row -> field "censusKind" row = kind)
                    |> Seq.length

                check
                    ((accounting.["candidateSourceRowsByKind"].[kind]).GetValue<int>() = count)
                    ("candidate source accounting drift " + kind)

            // T1.1 DONE WHEN publishes the partition counts; they are recomputed, never trusted.
            for partition in [ "programme-owned"; "residual"; "shrinkage"; "unassigned" ] do
                let count =
                    rows.Values
                    |> Seq.filter (fun row -> field "partition" row = partition)
                    |> Seq.length

                let published = accounting.["partitionCounts"]

                check
                    (not (isNull published)
                     && not (isNull published.[partition])
                     && published.[partition].GetValue<int>() = count)
                    ("partition accounting drift " + partition)

            let sourceKeys = HashSet<string>(StringComparer.Ordinal)
            // This dated identity seal keeps original provenance even after a live mark disappears.
            let retainedKeys =
                rows.Values
                |> Seq.filter (fun row ->
                    field "status" row.["sourceRecord"] = "requires-post-performance-reconciliation")
                |> Seq.map (field "sourceKey")
                |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right))
                |> Seq.toArray

            let retainedDigest =
                Encoding.UTF8.GetBytes(String.concat "\n" retainedKeys + "\n")
                |> SHA256.HashData
                |> Convert.ToHexStringLower

            check
                (retainedKeys.Length = 445
                 && retainedDigest = "fced6844d1a0e76a8ce962afbb69060b59b685d94118f7ab4fcb52c366bb423c")
                "original provenance identity loss"

            for cohort, prefix in
                [ "backlog", "backlog/"
                  "qualificationResidual", "qualification-residual/"
                  "qualificationHistorical", "qualification-historical/"
                  "qualificationDebt", "qualification-debt/"
                  "liveMatrixMarks", "live-matrix-mark/"
                  "planDisposition", "plan-disposition/" ] do
                let count =
                    retainedKeys
                    |> Array.filter (fun key -> key.StartsWith(prefix, StringComparison.Ordinal))
                    |> Array.length

                check
                    ((ledger.["retainedSourceCounts"].[cohort]).GetValue<int>() = count)
                    ("retained source count " + cohort)

            let residualRecords =
                items ((read "roadmap/assessments/borrow-qualification-001/residual-scope.json").["cases"])
                |> List.map (fun record -> field "id" record, record)
                |> Map.ofList

            let historicalRecords =
                items (read "roadmap/assessments/borrow-qualification-001/historical-reconciliation.json")
                |> List.map (fun record -> field "originalId" record, record)
                |> Map.ofList

            let debtRecords =
                items ((read "roadmap/assessments/borrow-qualification-001/debt-reconciliation.json").["entries"])
                |> List.map (fun record -> field "id" record, record)
                |> Map.ofList

            for source in items ledger.["sourceFiles"] do
                let path = field "path" source
                check (File.Exists(Path.Combine(root, path))) ("missing source " + path)

                // CO-R10: a Markdown source is pinned by content anchors (the lines the census
                // cites), anything else by its whole bytes; never both.
                let anchored = path.EndsWith(".md", StringComparison.Ordinal)
                check (anchored = not (isNull source.["anchors"])) ("source pin kind " + path)
                check (anchored = isNull source.["sha256"]) ("source pin kind " + path)

                if File.Exists(Path.Combine(root, path)) then
                    if anchored then
                        let lineHashes = anchorLines (Path.Combine(root, path)) |> Set.ofList

                        for anchor in items source.["anchors"] do
                            check
                                (lineHashes.Contains(field "sha256" anchor))
                                ("source anchor drift " + path + ":" + string anchor.["line"])
                    else
                        check (hash (Path.Combine(root, path)) = field "sha256" source) ("source drift " + path)

            // Every verbatim citation of a Markdown source is anchored, and every anchor is cited.
            let citedLines =
                rows.Values
                |> Seq.choose (fun row ->
                    let record = row.["sourceRecord"]

                    if isNull record || isNull record.["sourceLine"] then
                        None
                    else
                        Some(field "sourcePath" record, lineHash (field "historicalRow" record)))
                |> Seq.filter (fun (path, _) -> path.EndsWith(".md", StringComparison.Ordinal))
                |> Set.ofSeq

            let anchoredLines =
                [ for source in items ledger.["sourceFiles"] do
                      if not (isNull source.["anchors"]) then
                          for anchor in items source.["anchors"] -> field "path" source, field "sha256" anchor ]
                |> Set.ofList

            for path, _ in Set.difference citedLines anchoredLines do
                errors.Add("unanchored citation " + path)

            for path, _ in Set.difference anchoredLines citedLines do
                errors.Add("uncited anchor " + path)

            // Pins hash working bytes, so every pinned file must be in its committed form.
            let pinnedPaths =
                [ for source in items ledger.["sourceFiles"] -> field "path" source
                  for case in items ledger.["cases"] do
                      if field "kind" case = "test-method" then
                          yield field "path" case ]
                |> List.filter (fun path -> path <> "" && File.Exists(Path.Combine(root, path)))

            for path in uncommittedForm pinnedPaths do
                errors.Add("pin from working bytes not in committed form " + path)

            let anchors = named "evidence anchor" (items ledger.["evidenceAnchors"])

            let collectionCases =
                Dictionary<string, Map<string, JsonNode>>(StringComparer.Ordinal)

            // Route anchors may share one authentic TRX. Within this validation
            // only, read each exact file/assembly/mode once through the same owner.
            let countedRuns = Dictionary<string * string * bool, Result<JsonNode, string>>()

            let readRun trx assembly requirePassing =
                let key = trx, assembly, requirePassing

                match countedRuns.TryGetValue key with
                | true, counts -> counts
                | _ ->
                    let counts = readHarnessRun trx assembly requirePassing
                    countedRuns.Add(key, counts)
                    counts

            for anchor in anchors.Values do
                let records, problems = anchorFacts readRun anchor

                for problem in problems do
                    errors.Add problem

                if not (List.isEmpty records) then
                    let exact = named "collection raw case" records

                    collectionCases.Add(
                        field "id" anchor,
                        exact |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq
                    )

            let marks =
                [ for case in actualCases.Values do
                      if not (isNull case.["header"].["knownFailure"]) then
                          yield "live-matrix-mark/" + field "id" case ]

            for key in documentaryKeys () @ baselineKeys @ precisionKeys @ integrationKeys @ marks do
                check (rows.ContainsKey key) ("missing source obligation " + key)

            for row in rows.Values do
                let id = field "id" row
                let key = field "sourceKey" row
                check (sourceKeys.Add key) ("duplicate source key " + key)
                check (id = key && field "sourceKey" row.["sourceRecord"] = key) ("source identity " + id)
                let record = row.["sourceRecord"]
                let sourceId = field "id" record

                if key = "member-observation/SOLVER/C20-named-local-callable-MIR051" then
                    let memberEvidence = record.["memberEvidence"]
                    let memberCase = memberEvidence.["case"]
                    let anchor = memberEvidence.["anchor"]
                    let result = memberEvidence.["resultRecord"]
                    check (field "censusKind" row = "internal-error") ("member internal classification loss " + id)

                    check
                        (field "memberCommit" memberEvidence = "a269bfef0f9746bfd4e259628bbfe70f8805d3e8")
                        ("member source provenance " + id)

                    check
                        (field "id" memberCase = "solver-evidence/production/c20-take-callable-field"
                         && field "kind" memberCase = "test-method")
                        ("member case loss " + id)

                    check
                        (field "inputSha256" memberCase = "468fdb02db21b12172ffa21cc22189894e267197c454bb4ce9ea5bf060fb0c76")
                        ("member input drift " + id)

                    check
                        (field "sourceSha256" memberCase.["header"].["fixture"] = "8bda709fd5a1383d5d23aa6c5c7128fa73dd342e62de642fdf1a51531751b41a")
                        ("member fixture drift " + id)

                    check
                        (field "commit" anchor = "4432c81ef5384dcbf377bd33061b83c3a4ee4aff"
                         && field "tree" anchor = "16b2fc66bd2ba308d4608427e13ba4513494f657")
                        ("member execution identity drift " + id)

                    check
                        (field "commit" result = field "commit" anchor
                         && field "tree" result = field "tree" anchor
                         && field "command" result <> "")
                        ("member execution command loss " + id)

                    check
                        (items memberEvidence.["observations"]
                         |> List.exists (fun observation ->
                             field "outcome" observation = "internal-error"
                             && field "stage" observation = "CodegenReady"
                             && strings observation.["diagnosticIds"] = [ "MIR051" ]))
                        ("member ICE stage loss " + id)

                if
                    key.StartsWith("qualification-residual/")
                    && residualRecords.ContainsKey sourceId
                then
                    let original = residualRecords.[sourceId]

                    check
                        (field "historicalClass" record = field "class" original
                         && field "historicalOutcome" record = field "outcome" original)
                        ("historical residual verdict drift " + id)

                    check
                        (JsonNode.DeepEquals(record.["historicalKnownFailure"], original.["knownFailure"])
                         && JsonNode.DeepEquals(record.["historicalExpected"], original.["expected"]))
                        ("historical residual oracle drift " + id)

                    check
                        (strings record.["historicalDiagnosticIds"] = (items original.["diagnostics"]
                                                                       |> List.map (field "id")))
                        ("historical diagnostics drift " + id)

                if
                    key.StartsWith("qualification-historical/")
                    && historicalRecords.ContainsKey sourceId
                then
                    let original = historicalRecords.[sourceId]

                    for retained, canonical in
                        [ "successorId", "reconciledId"
                          "originalRawSha256", "originalRawSha256"
                          "successorRawSha256", "reconciledRawSha256"
                          "historicalDisposition", "disposition" ] do
                        check (field retained record = field canonical original) ("historical successor drift " + id)

                    check
                        (JsonNode.DeepEquals(record.["originalOracle"], original.["originalOracle"]))
                        ("historical original oracle drift " + id)

                if key.StartsWith("qualification-debt/") && debtRecords.ContainsKey sourceId then
                    check
                        (field "historicalRow" record = field "historicalRow" debtRecords.[sourceId]
                         && field "historicalDisposition" record = field "disposition" debtRecords.[sourceId])
                        ("historical debt drift " + id)

                if key.StartsWith("qualification-") || key.StartsWith("backlog/") then
                    check (key.EndsWith("/" + sourceId, StringComparison.Ordinal)) ("source row id drift " + id)

                let sourcePath = field "sourcePath" row.["sourceRecord"]
                check (File.Exists(Path.Combine(root, sourcePath))) ("missing provenance " + id)
                let historicalRow = field "historicalRow" row.["sourceRecord"]

                if
                    historicalRow <> ""
                    && (key.StartsWith("backlog/") || key.StartsWith("plan-disposition/"))
                then
                    check
                        (File
                            .ReadAllText(Path.Combine(root, sourcePath))
                            .Contains(historicalRow, StringComparison.Ordinal))
                        ("historical row drift " + id)

                let status = field "status" row
                let kind = field "censusKind" row
                let partition = field "partition" row

                check
                    (List.contains
                        kind
                        [ "historical"
                          "soundness"
                          "internal-error"
                          "false-rejection"
                          "diagnostic-stage"
                          "control"
                          "experiment"
                          "unclassified" ])
                    ("census kind " + id)

                let applicability = row.["applicability"]
                let applicabilityState = field "state" applicability
                check (List.contains applicabilityState [ "pending"; "linked"; "non-census" ]) ("applicability " + id)
                check (field "reason" applicability <> "") ("applicability reason " + id)

                if applicabilityState <> "non-census" then
                    check
                        (not (List.isEmpty (strings applicability.["censusRefs"])))
                        ("missing census applicability link " + id)

                for censusRef in strings applicability.["censusRefs"] do
                    check
                        (rows.ContainsKey censusRef
                         && field "censusKind" rows.[censusRef] <> "historical")
                        ("lost census applicability " + id)

                if
                    key.StartsWith("backlog/FR-")
                    || (key.StartsWith("qualification-residual/")
                        && field "class" row.["sourceRecord"].["historicalKnownFailure"] = "false-rejection")
                then
                    check
                        (applicabilityState <> "non-census" || partition = "shrinkage")
                        ("unreviewed FR exclusion " + id)

                check (List.contains status [ "open"; "adjudicated"; "ejected" ]) ("status " + id)

                check
                    (List.contains partition [ "programme-owned"; "residual"; "shrinkage"; "unassigned" ])
                    ("partition " + id)

                check (field "owner" row <> "") ("owner " + id)
                check (status <> "open" || not (List.isEmpty (items row.["openGaps"]))) ("open gaps " + id)

                check
                    (strings row.["openGaps"]
                     |> List.countBy (fun gap -> gap)
                     |> List.forall (fun (_, count) -> count = 1))
                    ("duplicate gap " + id)

                check (status <> "adjudicated" || List.isEmpty (items row.["openGaps"])) ("adjudicated with gaps " + id)

                check
                    (status <> "adjudicated"
                     || applicabilityState = "non-census"
                     || partition = "shrinkage"
                     || not (List.isEmpty (items row.["observations"])))
                    ("missing executed observation " + id)

                check
                    (status <> "ejected"
                     || (partition = "programme-owned" && field "reentry" row <> ""))
                    ("ejected partition " + id)

                check
                    (partition <> "shrinkage"
                     || (not (isNull row.["shrinkage"])
                         && field "reason" row.["shrinkage"] <> ""
                         && field "reviewEvidence" row.["shrinkage"] <> ""))
                    ("shrinkage review " + id)

                // BP-R32: contract-unsound rows Sprint 1 rules open (C33 and its family, Join(a),
                // C06 coincident liveness) close only through a reviewed contract repair, never by
                // adjudication or shrinkage on an observation alone. Programme ejection (OR5) is not closure:
                // an ejected row stays a programme-owned open obligation with its reentry.
                if sprintOneOpenSoundness key then
                    let repair = row.["contractRepair"]

                    // A repair reference resolves: an existing slice spec and a hash-pinned review file.
                    let repaired =
                        not (isNull repair)
                        && (let slice = field "slice" repair
                            let evidence = field "reviewEvidence" repair

                            slice <> ""
                            && not (slice.Contains '/' || slice.Contains '\\' || slice.Contains "..")
                            && File.Exists(Path.Combine(root, "roadmap/slices", slice + ".md"))
                            && evidence.StartsWith("roadmap/", StringComparison.Ordinal)
                            && not (evidence.Contains "..")
                            && File.Exists(Path.Combine(root, evidence))
                            && hash (Path.Combine(root, evidence)) = field "reviewEvidenceSha256" repair)

                    check
                        (repaired
                         || ((status = "open" || status = "ejected") && partition = "programme-owned"))
                        ("sprint 1 open soundness row " + id)

                let mechanism = row.["mechanism"]

                check
                    (List.contains (field "verdict" mechanism) [ "REPAIR"; "NEW"; "unresolved" ])
                    ("mechanism verdict " + id)

                if partition = "residual" then
                    for name in [ "reason"; "trigger"; "stdImpact" ] do
                        check (field name mechanism <> "") ("residual " + name + " " + id)

                    check (field "verdict" mechanism <> "unresolved") ("residual verdict " + id)

                    check
                        (field "phase" ledger <> "post-performance" || field "verdict" mechanism = "NEW")
                        ("REPAIR residual " + id)

                if kind = "false-rejection" && status = "adjudicated" && partition <> "shrinkage" then
                    check
                        (not (isNull row.["contractArgument"])
                         && field "text" row.["contractArgument"] <> ""
                         && field "path" row.["contractArgument"] <> "")
                        ("missing safety argument " + id)

                    check (not (List.isEmpty (strings row.["caseRefs"]))) ("missing pin " + id)
                    check (not (List.isEmpty (items row.["unsafeTwinRefs"]))) ("missing unsafe twin " + id)

                if not (isNull row.["contractArgument"]) then
                    check
                        (File.Exists(Path.Combine(root, field "path" row.["contractArgument"])))
                        ("contract owner " + id)

                if key.StartsWith("internal/") then
                    check (not (List.isEmpty (items row.["requiredVariants"]))) ("lost stub variants " + id)
                    let memberName = key.Substring("internal/".Length)
                    let variants = named "variant" (items row.["requiredVariants"])

                    for expected in requiredVariants.[memberName] do
                        check (variants.ContainsKey expected) ("lost stub variant " + id + "/" + expected)

                    for variant in items row.["requiredVariants"] do
                        for caseId in strings variant.["caseRefs"] do
                            check (cases.ContainsKey caseId) ("missing variant case reference " + caseId)

                        if strings variant.["caseRefs"] |> List.isEmpty then
                            check (gap ("variant:" + field "id" variant) row) ("lost variant gap " + id)

                    if
                        field "rowKind" row = "verifier-tripwire"
                        || field "rowKind" row = "template-stage"
                    then
                        check (field "nullDiagnosticReason" row.["sourceRecord"] <> "") ("non-ICE id reason " + id)
                    else
                        check
                            (not (List.isEmpty (strings row.["sourceRecord"].["historicalDiagnosticIds"])))
                            ("lost historical ICE id " + id)

                for pin in items row.["historicalPins"] do
                    let path = field "path" pin

                    let exists =
                        File.Exists(Path.Combine(root, path))
                        || Directory.Exists(Path.Combine(root, path))

                    check (pin.["present"].GetValue<bool>() = exists) ("historical pin drift " + path)
                    check (exists || gap ("missing-pin:" + path) row) ("absent pin without gap " + id)
                    // A present pin is content-bound: a file by its bytes; a package directory by
                    // its main.buk and an exact inventory of every file it holds.
                    if File.Exists(Path.Combine(root, path)) then
                        check
                            (hash (Path.Combine(root, path)) = field "sourceSha256" pin)
                            ("historical pin hash " + path)
                    elif Directory.Exists(Path.Combine(root, path)) then
                        let directory = Path.Combine(root, path)

                        check
                            (File.Exists(Path.Combine(directory, "main.buk"))
                             && hash (Path.Combine(directory, "main.buk")) = field "sourceSha256" pin)
                            ("historical pin hash " + path)

                        let actual =
                            Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
                            |> Array.map (fun file ->
                                Path.GetRelativePath(directory, file).Replace('\\', '/'), hash file)
                            |> Array.sortBy fst
                            |> Array.toList

                        let recorded =
                            if isNull pin.["packageFiles"] then
                                []
                            else
                                pin.["packageFiles"].AsObject()
                                |> Seq.map (fun entry -> entry.Key, text entry.Value)
                                |> Seq.sortBy fst
                                |> Seq.toList

                        check (actual = recorded) ("historical pin package drift " + path)

                for caseId in strings row.["caseRefs"] do
                    check (cases.ContainsKey caseId) ("missing case reference " + caseId)
                // Documentary originals and successors cannot disappear by deleting caseRefs.
                for name in [ "id"; "successorId" ] do
                    let pin = field name row.["sourceRecord"]

                    if
                        (pin.StartsWith("roadmap/") || pin.StartsWith("tests/"))
                        && (File.Exists(Path.Combine(root, pin))
                            || Directory.Exists(Path.Combine(root, pin)))
                    then
                        check (strings row.["caseRefs"] |> List.contains pin) ("lost source pin " + key)

                for twin in items row.["unsafeTwinRefs"] do
                    let twinId = field "caseId" twin
                    check (cases.ContainsKey twinId) ("missing twin " + twinId)
                    check (not (strings row.["caseRefs"] |> List.contains twinId)) ("self twin " + id)

                    check
                        (field "mechanism" twin = field "owner" row && field "distinction" twin <> "")
                        ("twin mechanism " + id)

                    check (status <> "adjudicated" || twin.["reviewed"].GetValue<bool>()) ("unreviewed twin " + id)

                if key.StartsWith("live-matrix-mark/") then
                    let pin = field "id" row.["sourceRecord"]
                    check (actualCases.ContainsKey pin) ("missing marked input " + pin)

                    if actualCases.ContainsKey pin && cases.ContainsKey pin then
                        check
                            (JsonNode.DeepEquals(
                                cases.[pin].["header"].["knownFailure"],
                                actualCases.[pin].["header"].["knownFailure"]
                            ))
                            ("mark drift " + pin)

                for observation in items row.["observations"] do
                    let anchorId = field "anchorId" observation
                    check (anchors.ContainsKey anchorId) ("missing observation anchor " + id)

                    if anchors.ContainsKey anchorId then
                        let anchor = anchors.[anchorId]

                        check
                            (field "state" anchor.["routeProvenance"] <> "historical-gap")
                            ("observation historical provenance gap " + id)

                        for identity in
                            [ "sourceCommit"
                              "tree"
                              "compilerSha256"
                              "assemblySha256"
                              "driverSha256"
                              "verificationPolicy"
                              "route"
                              "command"
                              "evidencePath" ] do
                            check
                                (field identity observation = field identity anchor)
                                ("observation anchor " + identity + " " + id)

                    let caseId = field "caseId" observation
                    check (cases.ContainsKey caseId) ("observation case " + id)
                    check (strings row.["caseRefs"] |> List.contains caseId) ("observation unrelated case " + id)

                    if cases.ContainsKey caseId then
                        check
                            (observedInput cases.[caseId] actualCases (field "inputSha256" observation))
                            ("observation input " + id)

                    check (hex 40 (field "tree" observation)) ("observation tree " + id)
                    check (hex 40 (field "sourceCommit" observation)) ("observation source commit " + id)

                    check
                        (field "sourceCommit" observation <> field "tree" observation)
                        ("observation commit confused with tree " + id)

                    for identity in [ "compilerSha256"; "assemblySha256"; "driverSha256" ] do
                        check (hex 64 (field identity observation)) ("observation " + identity + " " + id)

                    for name in [ "verificationPolicy"; "route"; "command"; "evidencePath" ] do
                        check (field name observation <> "") ("observation " + name + " " + id)

                    let outcome = field "outcome" observation

                    check
                        (List.contains
                            outcome
                            [ "accepted"
                              "rejected"
                              "internal-error"
                              "throw"
                              "non-detection"
                              "producible"
                              "unproducible"
                              "unresolved" ])
                        ("observation outcome " + id)

                    check
                        (List.contains (field "route" observation) [ "raw-contract"; "source"; "source-free"; "native" ])
                        ("observation route " + id)

                    if outcome = "internal-error" then
                        check (not (List.isEmpty (strings observation.["diagnosticIds"]))) ("ICE diagnostic " + id)

                    // Derive failure from the hash-pinned raw case, independently of
                    // caller tags. Present optional fields must match its projection.
                    let mutable rawFailed = false

                    if collectionCases.ContainsKey anchorId then
                        match Map.tryFind caseId collectionCases.[anchorId] with
                        | None -> errors.Add("observation missing raw case " + id)
                        | Some record ->
                            let facts = collectedObservationFacts record
                            rawFailed <- field "replayResult" facts = "failed"

                            if cases.ContainsKey caseId then
                                check
                                    (JsonNode.DeepEquals(record.["expected"], cases.[caseId].["header"].["verdict"]))
                                    ("observation raw oracle " + id)

                            for problem in collectedObservationProblems record observation status do
                                errors.Add(problem + " " + id)

                    if rawFailed || field "replayResult" observation = "failed" then
                        check (status = "open" || status = "ejected") ("failed replay closure " + id)

                    if outcome = "unproducible" then
                        check (field "classificationArgument" observation <> "") ("production reach evidence " + id)

                    if key.StartsWith("claim/C33/") && outcome = "non-detection" then
                        check (status = "open" && kind = "soundness") ("C33 non-detection clearance " + id)

                    // BP-R90: a soundness row closes only on an observation that rejects its
                    // program (the BP-R22 MIR062 row's expected internal error included). A
                    // reviewed contract repair never turns an accepted observation into a closure.
                    if status = "adjudicated" && (sprintOneOpenSoundness key || kind = "soundness") then
                        check
                            (outcome = "rejected"
                             || (key = "integration-observation/BP-R22/holder-from-scratch-MIR062"
                                 && outcome = "internal-error"))
                            ("soundness closure on an unrejected observation " + id)

                    check
                        (field "phase" observation <> "post-performance"
                         || field "phase" ledger = "post-performance")
                        ("observation phase " + id)

            for anchor in anchors.Values do
                let anchorId = field "id" anchor

                for identity in [ "sourceCommit"; "tree" ] do
                    check (hex 40 (field identity anchor)) ("anchor " + identity + " " + anchorId)

                check
                    (field "sourceCommit" anchor <> field "tree" anchor)
                    ("anchor commit confused with tree " + anchorId)

                for identity in [ "compilerSha256"; "assemblySha256"; "driverSha256"; "evidenceSha256" ] do
                    check (hex 64 (field identity anchor)) ("anchor " + identity + " " + anchorId)

                for name in [ "verificationPolicy"; "route"; "command" ] do
                    check (field name anchor <> "") ("anchor " + name + " " + anchorId)

                for boundary in [ "identityBefore"; "identityAfter" ] do
                    for identity in
                        [ "sourceCommit"
                          "tree"
                          "compilerSha256"
                          "assemblySha256"
                          "driverSha256"
                          "verificationPolicy"
                          "route" ] do
                        check
                            (field identity anchor.[boundary] = field identity anchor)
                            ("anchor " + boundary + " " + identity + " " + anchorId)

                let counts = anchor.["resultCounts"]
                let attempted = counts.["attempted"].GetValue<int>()
                let passed = counts.["passed"].GetValue<int>()
                let failed = counts.["failed"].GetValue<int>()

                check
                    (attempted > 0 && passed >= 0 && failed >= 0 && attempted = passed + failed)
                    ("anchor result counts " + anchorId)

                let relative = field "evidencePath" anchor

                check
                    (relative.StartsWith("roadmap/assessments/", StringComparison.Ordinal)
                     && not (relative.Contains "../")
                     && not (relative.Contains '\\'))
                    ("nonportable execution evidence " + field "id" anchor)

                let path = Path.Combine(root, relative)

                check
                    (File.Exists path && hash path = field "evidenceSha256" anchor)
                    ("execution evidence drift " + field "id" anchor)

            for case in cases.Values do
                let id = field "id" case
                check (field "path" case <> "" && field "reproductionCommand" case <> "") ("case route " + id)
                check (hex 64 (field "inputSha256" case) && hex 64 (field "sourceSha256" case)) ("case identity " + id)

                if field "kind" case = "test-method" then
                    let path = Path.Combine(root, field "path" case)
                    check (File.Exists path && hash path = field "sourceSha256" case) ("method input drift " + id)
                    check (field "inputSha256" case = field "sourceSha256" case) ("method identity " + id)
                else
                    check (actualCases.ContainsKey id) ("missing actual pin " + id)

                    if actualCases.ContainsKey id then
                        check (field "inputSha256" case = field "inputSha256" actualCases.[id]) ("input drift " + id)

                        check
                            (field "sourceSha256" case = field "sourceSha256" actualCases.[id])
                            ("source input drift " + id)

                        check (JsonNode.DeepEquals(case.["header"], actualCases.[id].["header"])) ("header drift " + id)

                    if id.StartsWith("tests/corpus/") then
                        match Corpus.headerFile (Path.Combine(root, id)) |> File.ReadAllText |> Corpus.parse with
                        | Ok _ -> ()
                        | Error problem -> errors.Add("corpus header " + id + ": " + problem)
        with ex ->
            errors.Add("malformed census: " + ex.Message)

        List.ofSeq errors

    // Structural test data only: this never appends a real compiler observation to census.json.
    // A retained public file supplies the hash fixture, so no private member artifact is required.
    let observationFixture (ledger: JsonNode) (row: JsonNode) =
        let set (node: JsonNode) (name: string) (value: string) = node.[name] <- JsonValue.Create value

        let observation =
            JsonNode.Parse(
                """{"phase":"provisional","anchorId":"structural-fixture","caseId":"","inputSha256":"","sourceCommit":"","tree":"","compilerSha256":"","assemblySha256":"","driverSha256":"","verificationPolicy":"Production","route":"source","command":"pwsh ./tools/buk.ps1 test -Filter Category=BorrowBaselineLedger","outcome":"rejected","diagnosticIds":[],"stage":null,"exitCode":null,"evidencePath":"roadmap/assessments/borrow-qualification-001/historical-reconciliation.json","classificationArgument":null}"""
            )

        let caseId = strings row.["caseRefs"] |> List.head

        let case =
            items ledger.["cases"] |> List.find (fun case -> field "id" case = caseId)

        set observation "caseId" caseId
        set observation "inputSha256" (field "inputSha256" case)
        set observation "sourceCommit" (String.replicate 40 "1")
        set observation "tree" (String.replicate 40 "2")

        for identity in [ "compilerSha256"; "assemblySha256"; "driverSha256" ] do
            set observation identity (String.replicate 64 "3")

        let anchor = JsonObject()
        set anchor "id" "structural-fixture"
        set anchor "evidenceKind" "member-evidence"

        for name in
            [ "sourceCommit"
              "tree"
              "compilerSha256"
              "assemblySha256"
              "driverSha256"
              "verificationPolicy"
              "route"
              "command"
              "evidencePath" ] do
            set anchor name (field name observation)

        set anchor "evidenceSha256" (hash (Path.Combine(root, field "evidencePath" anchor)))
        let boundary = JsonObject()

        for name in
            [ "sourceCommit"
              "tree"
              "compilerSha256"
              "assemblySha256"
              "driverSha256"
              "verificationPolicy"
              "route" ] do
            set boundary name (field name observation)

        anchor.["identityBefore"] <- boundary.DeepClone()
        anchor.["identityAfter"] <- boundary.DeepClone()
        anchor.["resultCounts"] <- JsonNode.Parse("""{"attempted":1,"passed":1,"failed":0}""")
        ledger.["evidenceAnchors"].AsArray().Add anchor
        row.["observations"].AsArray().Add observation
        observation, anchor

[<Trait("Category", "BorrowBaselineLedger")>]
type BorrowBaselineLedgerTests() =
    // BP-R22: the reduced probes pinned by the integration-observation rows keep today's outcome.
    // The internal error is asserted as the internal error it is (never a known-failure mark); the
    // two false rejections are asserted as SEM351 and the split neighbour as accepted, exit 42.
    // BP-R28: the move-replace-slot probe found by the C33 soundness review. T2.12c (BP-R123,
    // BP-R146): the Replace result keeps its referent's allocation backing, so its Move (a
    // Change-to-Change backing store, the CRS1 residual) is the located C33 rejection SEM351 before
    // MIR032 is reached. TOTAL-VERIFY re-adjudicated the other three (BP-R73/BP-R77): the two BKI201
    // library exports (TV-12, TV-12b) are accepted and run 42; the ABI002 consumer (TV-11) is the C33
    // n1 scratch escape, now pinned with the confirmed soundness probes (RuntimeOracleTests, BP-R32).
    // Library cases build as a real two-package graph (source-path mode): lib.buk is the library,
    // main.buk its consumer.
    [<Fact>]
    member _.``BP-R28 census probes keep their adjudicated verdicts``() =
        let probes =
            Path.Combine(BorrowBaselineLedger.root, "roadmap/assessments/borrow-baseline-integration-001/probes")

        let build (app: string) =
            Buk.Compiler.Service.buildWithOptionsFor
                (Buk.Compiler.BuildRequest.ofProcess ())
                { Inspect = false }
                "baseline"
                (Path.Combine(app, "buk.toml"))
                (Path.Combine(app, "out"))

        let single name =
            Helpers.tempKernelSourcePackage (File.ReadAllText(Path.Combine(probes, name + ".buk")))

        let pair name =
            let directory = Path.Combine(probes, name)

            let app =
                Helpers.tempKernelSourcePackage (File.ReadAllText(Path.Combine(directory, "main.buk")))

            let library = Path.Combine(Path.GetDirectoryName app, "Lib")
            Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"lib\"\nkind = \"library\"\nroot = \"src\"\nversion = \"0.1.0\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
            )

            File.Copy(Path.Combine(directory, "lib.buk"), Path.Combine(library, "src", "lib.buk"))
            File.AppendAllText(Path.Combine(app, "buk.toml"), "lib = { path = \"../Lib\", version = \"0.1.0\" }\n")

            Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(app, "buk.toml")) [ "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

            app

        // T2.12c (BP-R123, BP-R146): the Replace result keeps its referent's allocation backing, so the
        // MIR032 probe's Move is a Change-to-Change backing store. CRS1 (BORROW-PRECISION-001 RESIDUALS)
        // admits a Change input as a retention source for allocation backing, so it is accepted and runs 42
        // (it was the located C33 rejection SEM351 while CRS1 was a residual); MIR032 is not reached.
        match build (single "bp-r28-move-replace-slot-mir032") with
        | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | other ->
            Assert.Fail(
                $"bp-r28-move-replace-slot-mir032: expected the CRS1 admission (accepted, exit 42), got %A{other}"
            )

        for name in
            [ "bp-r28-export-cleanup-without-mustdrop-bki201"
              "bp-r37-export-returned-committed-bki201" ] do
            match build (pair name) with
            | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
            | other -> Assert.Fail($"{name}: expected the TOTAL-VERIFY admission (accepted, exit 42), got %A{other}")

    [<Fact>]
    member _.``BP-R22 census probes retain today's internal error and false rejections``() =
        let probe name =
            File.ReadAllText(
                Path.Combine(
                    BorrowBaselineLedger.root,
                    "roadmap/assessments/borrow-baseline-integration-001/probes",
                    name + ".buk"
                )
            )

        let build name =
            let root = Helpers.tempKernelSourcePackage (probe name)
            let output = Path.Combine(root, "out")

            Buk.Compiler.Service.buildWithOptionsFor
                (Buk.Compiler.BuildRequest.ofProcess ())
                { Inspect = false }
                "baseline"
                (Path.Combine(root, "buk.toml"))
                output

        // The BP-R22 MIR062 probe (C33 v6, a Holder keeping scratch region 'temp's allocation backing
        // returned out of the region) is the located rejection the language requires since
        // SCRATCH-CLAIM-CONTAINER-ESCAPE-001 (soundness integration; BP-R66): SEM351, never acceptance.
        match build "bp-r22-holder-from-scratch-mir062" with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM351" ], diagnostics |> List.map _.Id |> List.distinct)
        | other -> Assert.Fail($"the BP-R22 MIR062 probe: expected the C33 rejection SEM351, got %A{other}")

        // BP-R44: the SplitAtMut cursor probe (MIR061 family, DIAG-003 item 13) grows the List while the
        // cursor views it. Since TOTAL-MIR TM-35 and BP-R117 (b) (BorrowRecovery.forwardedSources) the
        // forwarding no longer fails closed, and the reallocation is the located SEM202, never acceptance.
        match build "bp-r44-m1-splitatmut-mir061" with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id |> List.distinct)
        | other -> Assert.Fail($"the BP-R44 SplitAtMut probe: expected the reallocation conflict SEM202, got %A{other}")

        // BP-R49: the reduced HIR004 probe (a struct-literal Replace argument through a MutView token, in
        // an uncalled helper, no scratch) is sound; TOTAL-VERIFY TV-13 admits it and it runs 42. The C33
        // wt-look program it was reduced from is SEM351 (corpus fail/memory-safety/c33-wt-look-replace-scratch-claim).
        match build "bp-r49-replace-struct-literal-hir004" with
        | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | other ->
            Assert.Fail($"the BP-R49 HIR004 probe: expected the TV-13 admission (accepted, exit 42), got %A{other}")

        // H: the C33 writer's two-token probe wt9 (scratch Shared stored through slot.Replace). TV-1 removed the
        // HIR054 that masked it; with C33 it is the located rejection SEM351, never acceptance (BP-R73/BP-R75).
        match build "h-hir054-two-token-fn" with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM351" ], diagnostics |> List.map _.Id |> List.distinct)
        | other -> Assert.Fail($"the HIR054 two-token probe: expected the C33 rejection SEM351, got %A{other}")

        // BP-R53, BP-R115: FIELD-STORE-LOAN-001 (BORROW-PRECISION-001 PLACES) keeps a field store's loans on the
        // holder's field place. The read-first loop runs (5 + 42 + 42); its unsafe twin is SEM202 at the
        // reallocating Add, where it was SEM351 at the field store.
        match build "bp-r53-x-field-read-first" with
        | Ok artifact ->
            let start =
                Diagnostics.ProcessStartInfo(artifact.ExecutablePath, UseShellExecute = false)

            use child = Diagnostics.Process.Start start
            child.WaitForExit()
            Assert.Equal(89, child.ExitCode)
        | other -> Assert.Fail($"the BP-R53 read-first loop must be accepted: %A{other}")

        match build "bp-r53-x-field" with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id |> List.distinct)
        | other -> Assert.Fail($"bp-r53-x-field: expected SEM202 at the reallocating Add, got %A{other}")

        // BP-R22 plus-chain: BORROW-PRECISION-REPAIRS-001 R3 accepts the chain; it and its split neighbour run
        // 42. The owned method result that v11's local form accepts (BORROW-PRECISION-001 RESIDUALS: the
        // backing-only result keeps the local owner's carried backing, not a loan of its place) runs 42 too.
        for name in
            [ "bp-r22-plus-chain-view-recursion"
              "bp-r22-plus-chain-view-recursion-split"
              "bp-r22-owned-method-result-return" ] do
            match build name with
            | Ok artifact ->
                let start =
                    Diagnostics.ProcessStartInfo(artifact.ExecutablePath, UseShellExecute = false)

                use child = Diagnostics.Process.Start start
                child.WaitForExit()
                Assert.Equal(42, child.ExitCode)
            | other -> Assert.Fail($"{name} must be accepted: %A{other}")

    // BP-R28 C33 cohort (closure capture, stated-contract Look input, failure payload): Sprint 1 recorded
    // each probe as accepted with an oracle violation. SCRATCH-CLAIM-CONTAINER-ESCAPE-001 repairs them in
    // the soundness integration (BP-R86): each is SEM351 and never builds.
    [<Theory>]
    [<InlineData("bp-r28-closure-both")>]
    [<InlineData("bp-r28-closure-change-shared")>]
    [<InlineData("bp-r28-closure-drive-helper")>]
    [<InlineData("bp-r28-closure-look-source")>]
    [<InlineData("bp-r28-stated-contract-look-input")>]
    [<InlineData("bp-r28-failure-payload-r1")>]
    [<InlineData("bp-r28-failure-payload-r3")>]
    member _.``BP-R28 C33 cohort probes are rejected after the soundness bundle``(name: string) =
        let source =
            File.ReadAllText(
                Path.Combine(
                    BorrowBaselineLedger.root,
                    "roadmap/assessments/borrow-baseline-integration-001/probes",
                    name + ".buk"
                )
            )

        let root = Helpers.tempKernelSourcePackage source

        match
            Buk.Compiler.Service.buildWithOptionsFor
                (Buk.Compiler.BuildRequest.ofProcess ())
                { Inspect = false }
                "baseline"
                (Path.Combine(root, "buk.toml"))
                (Path.Combine(root, "out"))
        with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM351" ], diagnostics |> List.map _.Id |> List.distinct)
        | other -> Assert.Fail($"{name}: expected the C33 rejection SEM351, got %A{other}")

    // Soundness integration census probes (BORROW-SOUNDNESS-INTEGRATION-001), asserted at today's outcome,
    // never as known-failure marks:
    // - era1 n9 (BP-R67): a MutView token stored with List.AddReserved and consumed by `for x in take`
    //   writes a span of `a`, which dies first. Accepted on the soundness bundle, exit 1 instead of 42 (a
    //   dangling read of a dead stack array, which the heap oracle does not track). BORROW-CORE-001
    //   TOTAL-MIR closed census row soundness/era1-n9-list-token-for-take: container element stores
    //   define element places and a List or SmallList IntoIter holds its source's elements, so it is
    //   SEM202 and never builds.
    // - C06 review probe h27: was ConsumerVerification HIR027 on `var kk = k` of a loop pattern binding;
    //   TV-17 retires the local on the matched edge, so it is SEM123 (census row
    //   internal-error/c06-review-h27-loop-pattern-binding-HIR027).
    [<Fact>]
    member _.``soundness integration census probes retain today's outcome``() =
        let build (path: string) =
            let root =
                Helpers.tempKernelSourcePackage (File.ReadAllText(Path.Combine(BorrowBaselineLedger.root, path)))

            Buk.Compiler.Service.buildWithOptionsFor
                (Buk.Compiler.BuildRequest.ofProcess ())
                { Inspect = false }
                "baseline"
                (Path.Combine(root, "buk.toml"))
                (Path.Combine(root, "out"))

        match build "roadmap/assessments/era1-integration-001/std-rewrite-regressions/n9-list-token-for-take.buk" with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM202" ], diagnostics |> List.map _.Id |> List.distinct)
        | other -> Assert.Fail($"n9 must be rejected with SEM202: %A{other}")

        match
            build
                "roadmap/assessments/borrow-soundness-integration-001/probes/c06-review-h27-loop-pattern-binding-hir027.buk"
        with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Equal<string list>([ "SEM123" ], diagnostics |> List.map _.Id |> List.distinct)
        | other -> Assert.Fail($"the h27 probe must be rejected with SEM123 (TV-17): %A{other}")

        // BP-R112: an unused generic payload binding through `change self` (OWNERSHIP trace) was the
        // internal error MIR022; TOTAL-VERIFY's TV-19 types the lent view, so it builds and runs 42.
        match build "roadmap/assessments/borrow-precision-001/members/probes/mir022-is-binding.buk" with
        | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | other -> Assert.Fail($"the TV-19 probe must build and run 42: %A{other}")

    [<Fact>]
    member _.``retained sources live marks stubs and pins reconcile``() =
        let failures =
            BorrowBaselineLedger.validate
                (BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath)
                BorrowBaselineLedger.projection.Value

        Assert.True(List.isEmpty failures, String.concat "\n" failures)

    [<Theory; InlineData("member"); InlineData("census")>]
    member _.``overlap projections keep admission and session evidence separate``(surface: string) =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath

        let memberPacket =
            BorrowBaselineLedger.read "roadmap/assessments/borrow-baseline-solver-evidence-001/consumer-records.json"

        let row (ledger: JsonNode) =
            BorrowBaselineLedger.items ledger.["rows"]
            |> List.find (fun row -> BorrowBaselineLedger.field "id" row = "claim/C05/pipeline-kill-at-write")

        Assert.Empty(
            BorrowBaselineLedger.overlapProjectionProblems
                (BorrowBaselineLedger.items memberPacket.["observations"])
                (BorrowBaselineLedger.items (row ledger).["historicalObservations"])
        )

        for fault in
            [ "stage"
              "diagnostic-id"
              "category"
              "diagnostic-stage"
              "diagnostic-count"
              "result-kind"
              "admission-id"
              "admission-stage"
              "admission-policy"
              "phase-facts-deleted"
              "projection-loss"
              "optional-tags-erased"
              "execution-identity"
              "internal-error-class" ] do
            let changedLedger = ledger.DeepClone()
            let changedMember = memberPacket.DeepClone()

            let observations =
                if surface = "member" then
                    changedMember.["observations"].AsArray()
                else
                    (row changedLedger).["historicalObservations"].AsArray()

            let observation =
                observations
                |> Seq.find (fun observation ->
                    BorrowBaselineLedger.field "caseId" observation = "solver-evidence/production/c05-overlap-control")

            let set (node: JsonNode) (name: string) (value: string) = node.[name] <- JsonValue.Create value

            match fault with
            | "stage" -> set observation "stage" "SemanticGeneric"
            | "diagnostic-id" -> observation.["diagnosticIds"] <- JsonNode.Parse("""["MIR061"]""")
            | "category" -> set observation.["phaseFacts"].["session"] "diagnosticCategory" "Invariant"
            | "diagnostic-stage" -> set observation.["phaseFacts"].["session"] "diagnosticStage" "lowering"
            | "diagnostic-count" -> observation.["phaseFacts"].["session"].["diagnosticCount"] <- JsonValue.Create 7
            | "result-kind" -> set observation.["phaseFacts"].["session"] "resultKind" "CompilerInvariantFailure"
            | "admission-id" ->
                set observation.["phaseFacts"].["independentAdmission"] "problem" "MIR051 unrelated invariant"
            | "admission-stage" -> set observation.["phaseFacts"].["independentAdmission"] "stage" "CodegenReady"
            | "admission-policy" ->
                set observation.["phaseFacts"].["independentAdmission"] "verificationPolicy" "Production"
            | "phase-facts-deleted" -> observation.AsObject().Remove("phaseFacts") |> ignore
            | "projection-loss" -> observations.Remove observation |> ignore
            | "optional-tags-erased" ->
                for tag in [ "oracleClass"; "replayResult"; "reconciliationPath" ] do
                    observation.AsObject().Remove tag |> ignore

                observation.["diagnosticIds"] <- JsonNode.Parse("""["MIR061"]""")
            | "execution-identity" -> set observation "tree" (String.replicate 40 "0")
            | "internal-error-class" -> set observation "outcome" "internal-error"
            | _ -> failwith "unowned overlap projection mutation"

            let failures =
                if surface = "member" then
                    BorrowBaselineLedger.overlapProjectionProblems
                        (BorrowBaselineLedger.items changedMember.["observations"])
                        (BorrowBaselineLedger.items (row changedLedger).["historicalObservations"])
                else
                    BorrowBaselineLedger.validate changedLedger BorrowBaselineLedger.projection.Value

            Assert.Contains(
                failures,
                fun failure -> failure.StartsWith("overlap reconciliation ", StringComparison.Ordinal)
            )

    [<Theory>]
    [<InlineData("row-loss")>]
    [<InlineData("stub-loss")>]
    [<InlineData("pin-loss")>]
    [<InlineData("duplicate-row")>]
    [<InlineData("duplicate-source")>]
    [<InlineData("duplicate-case")>]
    [<InlineData("input-drift")>]
    [<InlineData("source-input-drift")>]
    [<InlineData("header-drift")>]
    [<InlineData("source-drift")>]
    [<InlineData("closed-open-row")>]
    [<InlineData("self-twin")>]
    [<InlineData("missing-twin")>]
    [<InlineData("wrong-mechanism-twin")>]
    [<InlineData("residual-owner")>]
    [<InlineData("residual-trigger")>]
    [<InlineData("residual-repair")>]
    [<InlineData("ejected-residual")>]
    [<InlineData("unreviewed-shrinkage")>]
    [<InlineData("missing-ICE-id")>]
    [<InlineData("stale-observation")>]
    [<InlineData("unproducible-without-evidence")>]
    [<InlineData("case-spelling")>]
    [<InlineData("FR-exclusion")>]
    [<InlineData("historical-row-drift")>]
    [<InlineData("stub-variant-loss")>]
    [<InlineData("historical-source-marker-loss")>]
    [<InlineData("retained-count-drift")>]
    [<InlineData("member-source-loss")>]
    [<InlineData("member-stage-drift")>]
    [<InlineData("member-pin-drift")>]
    [<InlineData("open-count-drift")>]
    [<InlineData("stub-pin-drift")>]
    [<InlineData("closed-without-execution")>]
    [<InlineData("partition-count-drift")>]
    [<InlineData("present-pin-hash-drift")>]
    [<InlineData("present-pin-package-drift")>]
    [<InlineData("c33-adjudicated-on-acceptance")>]
    [<InlineData("join-a-shrinkage")>]
    [<InlineData("c33-non-detection")>]
    [<InlineData("duplicate-gap")>]
    [<InlineData("forged-contract-repair")>]
    [<InlineData("anchor-drift")>]
    [<InlineData("anchor-loss")>]
    [<InlineData("uncited-anchor")>]
    [<InlineData("markdown-whole-file-pin")>]
    member _.``injected reconciliation faults are refused``(fault: string) =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath
        let rows = ledger.["rows"].AsArray()
        let cases = ledger.["cases"].AsArray()

        let find prefix =
            rows
            |> Seq.find (fun row ->
                BorrowBaselineLedger.field "id" row
                |> fun id -> id.StartsWith(prefix, StringComparison.Ordinal))

        let row =
            find "precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-product-valid"

        let set (node: JsonNode) (name: string) (value: string) = node.[name] <- JsonValue.Create value

        match fault with
        | "row-loss" -> rows.Remove(find "live-matrix-mark/") |> ignore
        | "stub-loss" -> rows.Remove(find "internal/TEMPLATE-") |> ignore
        | "pin-loss" -> (find "qualification-historical/").["caseRefs"] <- JsonArray()
        | "duplicate-row" -> rows.Add(rows.[0].DeepClone())
        | "duplicate-source" -> set row "sourceKey" (BorrowBaselineLedger.field "sourceKey" rows.[0])
        | "duplicate-case" -> cases.Add(cases.[0].DeepClone())
        | "input-drift" -> set cases.[0] "inputSha256" (String.replicate 64 "0")
        | "source-input-drift" -> set cases.[0] "sourceSha256" (String.replicate 64 "0")
        | "header-drift" -> set cases.[0].["header"] "stage" "consumer"
        | "source-drift" -> set ledger.["sourceFiles"].[0] "sha256" (String.replicate 64 "0")
        | "anchor-drift" -> set ledger.["sourceFiles"].[0].["anchors"].[0] "sha256" (String.replicate 64 "0")
        | "anchor-loss" -> ledger.["sourceFiles"].[0].["anchors"].AsArray().RemoveAt 0
        | "uncited-anchor" ->
            let anchor = JsonObject()
            anchor.["line"] <- JsonValue.Create 1
            // A real line of the document that no row cites: it resolves, yet no row cites it.
            let source = ledger.["sourceFiles"].[0]

            let first =
                BorrowBaselineLedger.anchorLines (
                    Path.Combine(BorrowBaselineLedger.root, BorrowBaselineLedger.field "path" source)
                )
                |> List.head

            anchor.["sha256"] <- JsonValue.Create first
            ledger.["sourceFiles"].[0].["anchors"].AsArray().Add anchor
        | "markdown-whole-file-pin" ->
            let source = ledger.["sourceFiles"].[0].AsObject()
            source.Remove "anchors" |> ignore

            set
                source
                "sha256"
                (BorrowBaselineLedger.hash (
                    Path.Combine(BorrowBaselineLedger.root, BorrowBaselineLedger.field "path" source)
                ))
        | "closed-open-row" -> set row "status" "adjudicated"
        | "self-twin" ->
            set row.["unsafeTwinRefs"].[0] "caseId" (BorrowBaselineLedger.strings row.["caseRefs"] |> List.head)
        | "missing-twin" -> set row.["unsafeTwinRefs"].[0] "caseId" "absent.buk"
        | "wrong-mechanism-twin" -> set row.["unsafeTwinRefs"].[0] "mechanism" "unrelated"
        | "residual-owner" ->
            set row "partition" "residual"
            set row "owner" ""
        | "residual-trigger" ->
            set row "partition" "residual"
            set row.["mechanism"] "trigger" ""
        | "residual-repair" ->
            set ledger "phase" "post-performance"
            set row "partition" "residual"
        | "ejected-residual" ->
            set row "status" "ejected"
            set row "partition" "residual"
        | "unreviewed-shrinkage" -> set row "partition" "shrinkage"
        | "case-spelling" -> set cases.[0] "id" ((BorrowBaselineLedger.field "id" cases.[0]).Replace('/', '\\'))
        | "FR-exclusion" -> set (find "backlog/FR-").["applicability"] "state" "non-census"
        | "historical-row-drift" ->
            set (find "backlog/FR-").["sourceRecord"] "historicalRow" "invented historical verdict"
        | "stub-variant-loss" -> ((find "internal/CLEANUP-").["requiredVariants"]).AsArray().RemoveAt(0)
        | "historical-source-marker-loss" -> set rows.[0].["sourceRecord"] "status" "rewritten-current"
        | "retained-count-drift" -> ledger.["retainedSourceCounts"].["backlog"] <- JsonValue.Create 204
        | "member-source-loss" -> rows.Remove(find "member-observation/") |> ignore
        | "member-stage-drift" ->
            for observation in
                BorrowBaselineLedger.items (
                    (find "member-observation/").["sourceRecord"].["memberEvidence"].["observations"]
                ) do
                set observation "stage" "SemanticGeneric"
        | "member-pin-drift" ->
            set
                (find "member-observation/").["sourceRecord"].["memberEvidence"].["case"]
                "inputSha256"
                (String.replicate 64 "0")
        | "open-count-drift" -> ledger.["provisionalAccounting"].["linkedOpenObligationIds"] <- JsonValue.Create 0
        | "stub-pin-drift" ->
            let variant = (find "internal/CLEANUP-").["requiredVariants"].[0]
            let missing = JsonArray()
            missing.Add("absent-variant.buk")
            variant.["caseRefs"] <- missing
        | "closed-without-execution" ->
            set row "status" "adjudicated"
            row.["openGaps"] <- JsonArray()
            // The final re-triage records executed observations on open rows too; the fault is a closure
            // without one (FINAL-INT-12).
            row.["observations"] <- JsonArray()

            for twin in BorrowBaselineLedger.items row.["unsafeTwinRefs"] do
                twin.["reviewed"] <- JsonValue.Create true

            ledger.["provisionalAccounting"].["applicableOpenSourceRows"] <- JsonValue.Create 390
            ledger.["provisionalAccounting"].["linkedOpenObligationIds"] <- JsonValue.Create 390
        | "partition-count-drift" ->
            ledger.["provisionalAccounting"].["partitionCounts"].["unassigned"] <- JsonValue.Create 0
        | "present-pin-hash-drift" ->
            set (find "internal/VERIFIER-CONFORMANCE-").["historicalPins"].[0] "sourceSha256" (String.replicate 64 "0")
        | "present-pin-package-drift" ->
            (find "internal/VERIFIER-CONFORMANCE-").["historicalPins"].[0].["packageFiles"].["lib.buk"] <-
                JsonValue.Create(String.replicate 64 "0")
        | "c33-adjudicated-on-acceptance" ->
            // Closure by adjudication on an accepted observation, all other closure checks satisfied,
            // with C33's reviewed repair attached (BP-R90): the repair does not make it a closure.
            let c33 = find "claim/C33/c1"
            let observation, _ = BorrowBaselineLedger.observationFixture ledger c33
            set observation "outcome" "accepted"
            set c33 "status" "adjudicated"
            c33.["openGaps"] <- JsonArray()
        | "join-a-shrinkage" ->
            // Shrinkage is no closure without a reviewed repair; the fault removes JOIN's attached repair.
            let join = find "fallible-join/a/p-struct"
            join.["contractRepair"] <- null
            set join "partition" "shrinkage"
            join.["shrinkage"] <- JsonNode.Parse("""{"reason":"reviewed","reviewEvidence":"review.md"}""")
        | "duplicate-gap" ->
            let join = find "fallible-join/a/p-struct"

            join.["openGaps"]
                .AsArray()
                .Add(JsonValue.Create(BorrowBaselineLedger.strings join.["openGaps"] |> List.head))
        | "forged-contract-repair" ->
            // Unresolvable repair strings never lift the Sprint 1 guard.
            let join = find "fallible-join/a/p-struct"
            set join "partition" "shrinkage"
            join.["shrinkage"] <- JsonNode.Parse("""{"reason":"reviewed","reviewEvidence":"review.md"}""")

            join.["contractRepair"] <-
                JsonNode.Parse(
                    """{"slice":"FALLIBLE-JOIN-DISPOSITION-999","reviewEvidence":"roadmap/assessments/absent-review.md","reviewEvidenceSha256":"0000000000000000000000000000000000000000000000000000000000000000"}"""
                )
        | "c33-non-detection" ->
            // The kind relabel alone isolates the existing non-detection guard.
            let c33 = find "claim/C33/c1"
            let observation, _ = BorrowBaselineLedger.observationFixture ledger c33
            set observation "outcome" "non-detection"
            set c33 "censusKind" "control"

            ledger.["provisionalAccounting"].["candidateSourceRowsByKind"].["soundness"] <-
                JsonValue.Create(
                    ledger.["provisionalAccounting"].["candidateSourceRowsByKind"].["soundness"].GetValue<int>()
                    - 1
                )

            ledger.["provisionalAccounting"].["candidateSourceRowsByKind"].["control"] <-
                JsonValue.Create(
                    ledger.["provisionalAccounting"].["candidateSourceRowsByKind"].["control"].GetValue<int>()
                    + 1
                )
        | _ ->
            let observation, _ = BorrowBaselineLedger.observationFixture ledger row
            Assert.Empty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)

            if fault = "missing-ICE-id" then
                set observation "outcome" "internal-error"
            elif fault = "stale-observation" then
                set observation "inputSha256" (String.replicate 64 "0")
            else
                set observation "outcome" "unproducible"

        let failures =
            BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value

        Assert.False(List.isEmpty failures, "injected fault was accepted: " + fault)

        let expected =
            match fault with
            | "missing-ICE-id" -> "ICE diagnostic "
            | "stale-observation" -> "observation input "
            | "unproducible-without-evidence" -> "production reach evidence "
            | "stub-pin-drift" -> "missing variant case reference "
            | "closed-without-execution" -> "missing executed observation "
            | "partition-count-drift" -> "partition accounting drift "
            | "present-pin-hash-drift" -> "historical pin hash "
            | "present-pin-package-drift" -> "historical pin package drift "
            | "c33-adjudicated-on-acceptance" -> "soundness closure on an unrejected observation "
            | "join-a-shrinkage" -> "sprint 1 open soundness row "
            | "c33-non-detection" -> "C33 non-detection clearance "
            | "duplicate-gap" -> "duplicate gap "
            | "forged-contract-repair" -> "sprint 1 open soundness row "
            | "source-drift"
            | "markdown-whole-file-pin" -> "source pin kind "
            | "anchor-drift" -> "source anchor drift "
            | "anchor-loss" -> "unanchored citation "
            | "uncited-anchor" -> "uncited anchor "
            | _ -> ""

        if expected <> "" then
            Assert.Contains(failures, fun failure -> failure.StartsWith(expected, StringComparison.Ordinal))

    [<Theory>]
    [<InlineData("sourceCommit")>]
    [<InlineData("tree")>]
    [<InlineData("compilerSha256")>]
    [<InlineData("assemblySha256")>]
    [<InlineData("driverSha256")>]
    [<InlineData("verificationPolicy")>]
    [<InlineData("route")>]
    [<InlineData("command")>]
    [<InlineData("identityAfter")>]
    [<InlineData("evidenceSha256")>]
    [<InlineData("evidencePath")>]
    [<InlineData("resultCounts")>]
    [<InlineData("unrelated-case")>]
    [<InlineData("evidenceKind-deleted")>]
    [<InlineData("evidenceKind-swapped")>]
    [<InlineData("evidenceKind-unknown")>]
    member _.``portable observation anchors independently reject identity drift``(fault: string) =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath

        let row =
            BorrowBaselineLedger.items ledger.["rows"]
            |> List.find (fun row ->
                BorrowBaselineLedger.field "id" row = "precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-product-valid.buk")

        let observation, anchor = BorrowBaselineLedger.observationFixture ledger row
        Assert.Empty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)
        let set (node: JsonNode) (name: string) (value: string) = node.[name] <- JsonValue.Create value

        let expected =
            match fault with
            | "evidenceKind-deleted" ->
                anchor.AsObject().Remove "evidenceKind" |> ignore
                "anchor evidence kind "
            | "evidenceKind-swapped" ->
                set anchor "evidenceKind" "replay-collection"
                "anchor evidence kind "
            | "evidenceKind-unknown" ->
                set anchor "evidenceKind" "unknown-kind"
                "anchor evidence kind "
            | "unrelated-case" ->
                let other =
                    BorrowBaselineLedger.items ledger.["cases"]
                    |> List.find (fun case ->
                        BorrowBaselineLedger.field "id" case
                        <> BorrowBaselineLedger.field "caseId" observation)

                set observation "caseId" (BorrowBaselineLedger.field "id" other)
                set observation "inputSha256" (BorrowBaselineLedger.field "inputSha256" other)
                "observation unrelated case "
            | "identityAfter" ->
                set anchor.["identityAfter"] "compilerSha256" (String.replicate 64 "0")
                "anchor identityAfter compilerSha256 "
            | "evidenceSha256" ->
                set anchor "evidenceSha256" (String.replicate 64 "0")
                "execution evidence drift "
            | "evidencePath" ->
                set anchor "evidencePath" ".buk/previous-member/missing.json"
                "nonportable execution evidence "
            | "resultCounts" ->
                anchor.["resultCounts"].["attempted"] <- JsonValue.Create 2
                "anchor result counts "
            | _ ->
                set observation fault "stale"
                "observation anchor " + fault + " "

        let failures =
            BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value

        Assert.Contains(failures, fun failure -> failure.StartsWith(expected, StringComparison.Ordinal))

    [<Theory;
      InlineData("counts");
      InlineData("assemblyPath");
      InlineData("identityEvidence");
      InlineData("skipped");
      InlineData("notExecuted");
      InlineData("compiler-image");
      InlineData("policy");
      InlineData("route");
      InlineData("route-provenance-deleted")>]
    member _.``historical member TRX retains independent counts assembly provenance and identity evidence``
        (fault: string)
        =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath
        Assert.Empty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)

        let anchor =
            BorrowBaselineLedger.items ledger.["evidenceAnchors"]
            |> List.find (fun anchor ->
                BorrowBaselineLedger.field "evidenceKind" anchor = "member-evidence"
                && Path.GetExtension(BorrowBaselineLedger.field "evidencePath" anchor) = ".trx"
                && BorrowBaselineLedger.field "physicalRoute" anchor.["routeProvenance"] = "cli-source")

        let setIdentity (name: string) (value: string) =
            anchor.[name] <- JsonValue.Create value

            for boundary in [ "identityBefore"; "identityAfter" ] do
                anchor.[boundary].[name] <- JsonValue.Create value

        let expected =
            match fault with
            | "counts" ->
                anchor.["resultCounts"].["passed"] <-
                    JsonValue.Create(anchor.["resultCounts"].["passed"].GetValue<int>() + 1)

                "member harness counts "
            | "assemblyPath" ->
                anchor.["assemblyPath"] <- JsonValue.Create "/foreign/Buk.Tests.dll"
                "collection anchored evidence "
            | "identityEvidence" ->
                anchor.["identityEvidenceSha256"] <- JsonValue.Create(String.replicate 64 "0")
                "collection anchored evidence "
            | "skipped" ->
                anchor.["resultCounts"].["skipped"] <- JsonValue.Create 1
                "member harness counts anchor skipped "
            | "notExecuted" ->
                anchor.["resultCounts"].["notExecuted"] <- JsonValue.Create 1
                "member count schema anchor notExecuted "
            | "compiler-image" ->
                let packet =
                    BorrowBaselineLedger.read (BorrowBaselineLedger.field "identityEvidencePath" anchor)

                setIdentity "compilerSha256" (BorrowBaselineLedger.field "compilerSha256" packet.["identityBefore"])
                "member request compiler "
            | "policy" ->
                setIdentity "verificationPolicy" "Paranoid"
                "member request policy "
            | "route" ->
                setIdentity "route" "native"
                "member route provenance "
            | "route-provenance-deleted" ->
                anchor.AsObject().Remove "routeProvenance" |> ignore
                "member route provenance "
            | _ -> invalidOp "unlisted member evidence fault"

        Assert.Contains(
            BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value,
            fun problem -> problem.StartsWith(expected, StringComparison.Ordinal)
        )

    [<Theory; InlineData("skipped"); InlineData("skipped-deleted"); InlineData("notExecuted")>]
    member _.``retained member identity skipped counts agree with the sole harness owner``(fault: string) =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath

        let anchor =
            BorrowBaselineLedger.items ledger.["evidenceAnchors"]
            |> List.find (fun anchor -> Path.GetExtension(BorrowBaselineLedger.field "evidencePath" anchor) = ".trx")

        let identity =
            BorrowBaselineLedger.read (BorrowBaselineLedger.field "identityEvidencePath" anchor)

        let trx =
            Path.Combine(BorrowBaselineLedger.root, BorrowBaselineLedger.field "evidencePath" anchor)

        let actual =
            match BorrowBaselineLedger.readHarnessRun trx (BorrowBaselineLedger.field "assemblyPath" anchor) false with
            | Ok counts -> counts
            | Error error -> failwith error

        // Only isolated JsonNode projections change; authentic packet/TRX bytes stay untouched.
        anchor.["resultCounts"].["skipped"] <- actual.["skipped"].DeepClone()

        Assert.Empty(BorrowBaselineLedger.memberCountProblems anchor.["resultCounts"] identity.["resultCounts"] actual)

        let expected =
            match fault with
            | "skipped" ->
                identity.["resultCounts"].["skipped"] <- JsonValue.Create 1
                "member harness counts identity skipped"
            | "skipped-deleted" ->
                identity.["resultCounts"].AsObject().Remove "skipped" |> ignore
                "member harness counts identity skipped"
            | "notExecuted" ->
                identity.["resultCounts"].["notExecuted"] <- JsonValue.Create 1
                "member count schema identity notExecuted"
            | _ -> invalidOp "unlisted count projection fault"

        Assert.Contains(
            BorrowBaselineLedger.memberCountProblems anchor.["resultCounts"] identity.["resultCounts"] actual,
            fun problem -> problem.StartsWith(expected, StringComparison.Ordinal)
        )

    [<Fact>]
    member _.``historical route provenance gaps cannot qualify current observations``() =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath

        let row =
            BorrowBaselineLedger.items ledger.["rows"]
            |> List.find (fun row ->
                BorrowBaselineLedger.field "id" row = "precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-product-valid.buk")

        let observation, _ = BorrowBaselineLedger.observationFixture ledger row

        let anchor =
            BorrowBaselineLedger.items ledger.["evidenceAnchors"]
            |> List.find (fun anchor ->
                BorrowBaselineLedger.field "state" anchor.["routeProvenance"] = "historical-gap")

        observation.["anchorId"] <- anchor.["id"].DeepClone()

        for name in
            [ "sourceCommit"
              "tree"
              "compilerSha256"
              "assemblySha256"
              "driverSha256"
              "verificationPolicy"
              "route"
              "command"
              "evidencePath" ] do
            observation.[name] <- anchor.[name].DeepClone()

        Assert.Contains(
            BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value,
            fun problem -> problem.StartsWith("observation historical provenance gap ", StringComparison.Ordinal)
        )

    [<Fact>]
    member _.``ordinal permutation preserves counts and empty inventory loses obligations``() =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath
        let reversed = JsonArray()

        BorrowBaselineLedger.items ledger.["rows"]
        |> List.rev
        |> List.iter (fun row -> reversed.Add(row.DeepClone()))

        ledger.["rows"] <- reversed
        Assert.Empty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)
        ledger.["rows"] <- JsonArray()
        Assert.NotEmpty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)
        let one = JsonArray()
        one.Add(reversed.[0].DeepClone())
        ledger.["rows"] <- one
        Assert.NotEmpty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)

    [<Fact>]
    member _.``ledger-only changes select the reconciliation tests``() =
        let affinity = BorrowBaselineLedger.read "development/test-affinity.json"

        let matching =
            BorrowBaselineLedger.items affinity.["rules"]
            |> List.filter (fun rule ->
                Regex.IsMatch(BorrowBaselineLedger.ledgerPath, BorrowBaselineLedger.field "pattern" rule))

        Assert.Contains(
            matching,
            fun rule ->
                BorrowBaselineLedger.strings rule.["filters"]
                |> List.contains "Category=BorrowBaselineLedger"
        )

    // BORROW-CORE-001 integration (census affinity gap): editing any file the census pins by
    // hash (a source file, a case's input, a row's historical pin) must select the ledger
    // tests, or `test -Affected` misses the drift it causes. Ignored `.buk/` pins are never
    // a changed tracked path.
    [<Fact>]
    member _.``every census-pinned path selects the reconciliation tests``() =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath
        let affinity = BorrowBaselineLedger.read "development/test-affinity.json"

        let ledgerPatterns =
            BorrowBaselineLedger.items affinity.["rules"]
            |> List.filter (fun rule ->
                not (isNull rule.["filters"])
                && BorrowBaselineLedger.strings rule.["filters"]
                   |> List.contains "Category=BorrowBaselineLedger")
            |> List.map (BorrowBaselineLedger.field "pattern")

        let pinned =
            [ yield!
                  BorrowBaselineLedger.items ledger.["sourceFiles"]
                  |> List.map (BorrowBaselineLedger.field "path")
              yield!
                  BorrowBaselineLedger.items ledger.["cases"]
                  |> List.map (BorrowBaselineLedger.field "path")
              for row in BorrowBaselineLedger.items ledger.["rows"] do
                  if not (isNull row.["historicalPins"]) then
                      yield!
                          BorrowBaselineLedger.items row.["historicalPins"]
                          |> List.map (BorrowBaselineLedger.field "path") ]
            |> List.filter (fun path -> not (path.StartsWith ".buk/"))
            |> List.distinct

        Assert.NotEmpty pinned

        let unselected =
            pinned
            |> List.filter (fun path ->
                ledgerPatterns
                |> List.exists (fun pattern -> Regex.IsMatch(path, pattern))
                |> not)

        Assert.True(unselected.IsEmpty, sprintf "census-pinned paths no affinity rule selects: %A" unselected)

    [<Theory>]
    [<InlineData("{}")>]
    [<InlineData("\"bad\"")>]
    [<InlineData("[1]")>]
    [<InlineData("[\"\"]")>]
    member _.``metadata projection refuses malformed path arrays before discovery``(json: string) =
        let directory = Helpers.testArtifactRoot "borrow-baseline-invalid-paths"
        Directory.CreateDirectory directory |> ignore
        let manifest = Path.Combine(directory, "paths.json")
        let output = Path.Combine(directory, "projection.json")
        File.WriteAllText(manifest, json)

        let exit, log =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromSeconds 30.)
                [ BorrowMatrixTools.script "borrow-matrix.ps1"
                  "census"
                  "-CensusPaths"
                  manifest
                  "-Output"
                  output ]

        Assert.NotEqual(0, exit)
        Assert.Contains("census paths must be a JSON array of nonempty strings", log)
        Assert.False(File.Exists output)

    // C10 (rev-final-s4 r2 N1): a pin hashed from a CRLF working copy of an LF blob failed 43
    // ledger tests on every clean checkout. The census projection and the ledger refuse such
    // inputs in the checkout that would take the pin; the LF twin stays admitted.
    [<Fact>]
    member _.``pins from working bytes outside their committed form are refused``() =
        let directory = Helpers.testArtifactRoot "borrow-baseline-committed-form"

        let source =
            Path.Combine(BorrowBaselineLedger.root, "tests/borrow-matrix/box-take/assign-field-valid.buk")

        let lf = File.ReadAllText(source).Replace("\r\n", "\n")
        let lfPath = Path.Combine(directory, "lf-case.buk")
        let crlfPath = Path.Combine(directory, "crlf-case.buk")
        File.WriteAllText(lfPath, lf)
        File.WriteAllText(crlfPath, lf.Replace("\n", "\r\n"))

        let relative (path: string) =
            Path.GetRelativePath(BorrowBaselineLedger.root, path).Replace('\\', '/')

        Assert.Equal<Set<string>>(
            Set.singleton (relative crlfPath),
            BorrowBaselineLedger.uncommittedForm [ relative lfPath; relative crlfPath ]
        )

        let census (path: string) =
            let output =
                Path.Combine(directory, Path.GetFileNameWithoutExtension path + ".json")

            let exit, log =
                BorrowMatrixTools.pwsh
                    (TimeSpan.FromMinutes 2.)
                    [ BorrowMatrixTools.script "borrow-matrix.ps1"
                      "census"
                      "-Path"
                      path
                      "-Output"
                      output ]

            exit, log, File.Exists output

        let exit, log, written = census crlfPath
        Assert.NotEqual(0, exit)
        Assert.Contains("census inputs are not in their committed form", log)
        Assert.Contains(relative crlfPath, log)
        Assert.False written
        let exit, log, written = census lfPath
        Assert.True((exit = 0 && written), log)

        // The ledger refuses the incident's shape: a source pin equal to the CRLF working bytes.
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath
        let pin = JsonObject()
        pin.["path"] <- JsonValue.Create(relative crlfPath)
        pin.["sha256"] <- JsonValue.Create(BorrowBaselineLedger.hash crlfPath)
        ledger.["sourceFiles"].AsArray().Add(pin)

        let problems =
            BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value

        Assert.Contains("pin from working bytes not in committed form " + relative crlfPath, problems)
        Assert.DoesNotContain(problems, fun problem -> problem.StartsWith("source drift ", StringComparison.Ordinal))

    // CO-R10: a Markdown pin is content-anchored. An edit elsewhere in the pinned document (here a
    // copy of the plan with a new first line, so every cited line moves) keeps the ledger clean;
    // an edit of a cited line is refused as anchor drift and historical row drift.
    [<Fact>]
    member _.``content anchors admit unrelated document edits and refuse cited line edits``() =
        let directory = Helpers.testArtifactRoot "borrow-baseline-content-anchor"
        let original = "roadmap/borrow-final-plan.md"
        let text = File.ReadAllText(Path.Combine(BorrowBaselineLedger.root, original))
        let copy = Path.Combine(directory, "borrow-final-plan.md")

        let relative =
            Path.GetRelativePath(BorrowBaselineLedger.root, copy).Replace('\\', '/')

        let retarget () =
            let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath

            for source in BorrowBaselineLedger.items ledger.["sourceFiles"] do
                if BorrowBaselineLedger.field "path" source = original then
                    source.["path"] <- JsonValue.Create relative

            for row in BorrowBaselineLedger.items ledger.["rows"] do
                let record = row.["sourceRecord"]

                if not (isNull record) && BorrowBaselineLedger.field "sourcePath" record = original then
                    record.["sourcePath"] <- JsonValue.Create relative

            ledger

        File.WriteAllText(copy, "Unrelated new first line.\n" + text)
        Assert.Empty(BorrowBaselineLedger.validate (retarget ()) BorrowBaselineLedger.projection.Value)

        let ledger = retarget ()

        let cited =
            BorrowBaselineLedger.items ledger.["rows"]
            |> List.map (fun row -> row.["sourceRecord"])
            |> List.find (fun record ->
                not (isNull record)
                && BorrowBaselineLedger.field "sourcePath" record = relative
                && not (isNull record.["sourceLine"]))
            |> BorrowBaselineLedger.field "historicalRow"

        File.WriteAllText(copy, text.Replace(cited, "edited " + cited.Substring 1))

        let problems =
            BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value

        Assert.Contains(
            problems,
            fun problem -> problem.StartsWith("source anchor drift " + relative, StringComparison.Ordinal)
        )

        Assert.Contains(problems, fun problem -> problem.StartsWith("historical row drift ", StringComparison.Ordinal))

    // CO-R14: a case pin keys on the Std packages the case uses. The projected closure is exactly
    // the package graph the loader resolves for the package the runner writes (its `deps` as path
    // dependencies), and a case without deps resolves no package at all: the prelude (Result,
    // Option) is the compiler's, so no Std edit can reach such a case.
    [<Fact>]
    member _.``projected Std closures are the loader's package graph and the prelude loads none``() =
        let directory = Helpers.testArtifactRoot "borrow-baseline-library-closure"
        let target = Target.admittedHost () |> Helpers.get
        let libraryRoot = Path.Combine(BorrowBaselineLedger.root, "lib")

        let rec closure (snapshot: WorkspaceSnapshot) =
            snapshot.Dependencies
            |> List.collect (fun (_, dependency) ->
                Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath dependency.ManifestPath))
                :: closure dependency)

        let resolved (deps: string list) =
            let package =
                Path.Combine(directory, "pkg-" + (if deps.IsEmpty then "none" else String.concat "-" deps))

            Directory.CreateDirectory(Path.Combine(package, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(package, "src", "main.buk"),
                "module Main; export func Main(): i32 { return 42; }"
            )

            let lines =
                deps
                |> List.map (fun name ->
                    let relative =
                        Path.GetRelativePath(package, Path.Combine(libraryRoot, name)).Replace('\\', '/')

                    $"{name.ToLowerInvariant().Replace('.', '_')} = {{ path = \"{relative}\" }}")

            File.WriteAllText(
                Path.Combine(package, "buk.toml"),
                "[package]\nname = \"probe\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
                + (if lines.IsEmpty then
                       ""
                   else
                       "[dependencies]\n" + String.concat "\n" lines + "\n")
            )

            Loader.load (Path.Combine(package, "buk.toml")) target "debug" "test"
            |> Helpers.get
            |> closure
            |> List.distinct
            |> List.sort

        let closures =
            BorrowBaselineLedger.items BorrowBaselineLedger.projection.Value.["cases"]
            |> List.filter (fun case -> not (isNull case.["libraryPackages"]))
            |> List.map (fun case ->
                BorrowBaselineLedger.strings case.["header"].["deps"],
                BorrowBaselineLedger.strings case.["libraryPackages"])
            |> List.distinct

        Assert.Contains(closures, fun (deps, _) -> deps.IsEmpty)
        Assert.Contains(closures, fun (deps, _) -> deps.Length > 1)

        for deps, packages in closures do
            Assert.Equal<string list>(List.sort packages, resolved deps)

        // No package is loaded implicitly: without the Std.Kernel package even the canonical
        // prelude Result is unknown (it is Kernel's), while a program needing no Std binds alone.
        match
            Helpers.bind
                "module Main; func F(v: i32): Result[i32, bool] { return Result[i32, bool].Ok(v); } export func Main(): i32 { return match F(42) { .Ok(inner) => inner, .Err(_) => 0, }; }"
        with
        | Ok _ -> failwith "the prelude Result bound without the Std.Kernel package"
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun diagnostic -> diagnostic.Id = "SEM010" && diagnostic.Message.Contains "'Result'"
            )

        Helpers.bind "module Main; export func Main(): i32 { return 42; }"
        |> Helpers.get
        |> ignore

    // CO-R14: an edit of a Std package outside a case's closure keeps its pin; an edit inside
    // changes it; a deps-free case keeps its pin under any Std edit; and a closure that cannot be
    // read exactly (a target-specific source list) falls back to the whole library tree. A
    // package-directory case (C10b item 6) is first-class: its closure is its entry header's `deps`,
    // which the runner appends to its manifest, so a Std edit inside it moves its pin.
    [<Fact>]
    member _.``case pins change only with their own Std closure``() =
        let root = Helpers.testArtifactRoot "borrow-baseline-closure-pins"
        let library = Path.Combine(root, "lib")

        for source in Directory.GetDirectories(Path.Combine(BorrowBaselineLedger.root, "lib")) do
            for file in Directory.GetFiles(source, "*", SearchOption.AllDirectories) do
                let relative = Path.GetRelativePath(source, file)

                if not (relative.StartsWith(".buk", StringComparison.Ordinal)) then
                    let destination = Path.Combine(library, Path.GetFileName source, relative)
                    Directory.CreateDirectory(Path.GetDirectoryName destination) |> ignore
                    File.Copy(file, destination)

        let cases = Path.Combine(root, "cases")
        Directory.CreateDirectory cases |> ignore

        File.Copy(
            Path.Combine(BorrowBaselineLedger.root, "tests/borrow-matrix/box-take/assign-field-valid.buk"),
            Path.Combine(cases, "memory.buk")
        )

        File.WriteAllText(Path.Combine(cases, "plain.buk"), "module Main; export func Main(): i32 { return 42; }\n")

        // A two-module package case whose manifest declares no dependencies; its entry header names them.
        let package = Path.Combine(cases, "package")
        Directory.CreateDirectory(Path.Combine(package, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(package, "buk.toml"),
            "[package]\nname = \"probe\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.Copy(
            Path.Combine(BorrowBaselineLedger.root, "tests/borrow-matrix/box-take/assign-field-valid.buk"),
            Path.Combine(package, "src", "main.buk")
        )

        File.WriteAllText(
            Path.Combine(package, "src", "util.buk"),
            "module Main.Util;\nfunc One(): i32 { return 1; }\n"
        )

        let output = Path.Combine(root, "projection.json")

        let pins () =
            let exit, log =
                BorrowMatrixTools.pwsh
                    (TimeSpan.FromMinutes 2.)
                    [ BorrowMatrixTools.script "borrow-matrix.ps1"
                      "census"
                      "-RepositoryRoot"
                      root
                      "-Path"
                      cases
                      "-Output"
                      output ]

            Assert.True((exit = 0), log)

            BorrowBaselineLedger.items (JsonNode.Parse(File.ReadAllText output).["cases"])
            |> List.map (fun case ->
                Path.GetFileName(BorrowBaselineLedger.field "id" case),
                (BorrowBaselineLedger.field "inputSha256" case,
                 if isNull case.["libraryPackages"] then
                     None
                 else
                     Some(BorrowBaselineLedger.strings case.["libraryPackages"])))
            |> Map.ofList

        let edit (package: string) =
            let file =
                Directory.GetFiles(Path.Combine(library, package, "src"), "*.buk", SearchOption.AllDirectories)
                |> Array.sort
                |> Array.head

            File.AppendAllText(file, "\n// edited\n")

        let initial = pins ()
        Assert.Equal(Some [ "Std.Kernel"; "Std.Memory" ], snd initial.["memory.buk"])
        Assert.Equal(Some [ "Std.Kernel"; "Std.Memory" ], snd initial.["package"])
        Assert.Equal(Some [], snd initial.["plain.buk"])
        edit "Std.IO"
        Assert.Equal<Map<string, string * string list option>>(initial, pins ())
        edit "Std.Memory"
        let afterMemory = pins ()
        Assert.NotEqual<string>(fst initial.["memory.buk"], fst afterMemory.["memory.buk"])
        Assert.NotEqual<string>(fst initial.["package"], fst afterMemory.["package"])
        Assert.Equal(fst initial.["plain.buk"], fst afterMemory.["plain.buk"])

        File.AppendAllText(
            Path.Combine(library, "Std.Memory", "buk.toml"),
            "\n[source.targets.\"x86_64-pc-windows-msvc\"]\npaths = []\n"
        )

        let fallback = pins ()
        Assert.Equal(None, snd fallback.["memory.buk"])
        Assert.NotEqual<string>(fst afterMemory.["memory.buk"], fst fallback.["memory.buk"])
        Assert.Equal(fst initial.["plain.buk"], fst fallback.["plain.buk"])

    // BP-R9: identity capture never takes the shared worktree index lock, so concurrent captures
    // (parallel tests, pre-check and S3) cannot fail on index.lock or disagree on the tree.
    [<Fact>]
    member _.``concurrent identity captures never contend for the shared index``() =
        let directory = Helpers.testArtifactRoot "borrow-baseline-concurrent-identity"
        Directory.CreateDirectory directory |> ignore

        let indexPath =
            let start =
                Diagnostics.ProcessStartInfo(
                    "git",
                    "-C \""
                    + BorrowMatrixTools.root
                    + "\" rev-parse --path-format=absolute --git-path index",
                    RedirectStandardOutput = true,
                    UseShellExecute = false
                )

            use git = Diagnostics.Process.Start start
            let path = git.StandardOutput.ReadToEnd().Trim()
            git.WaitForExit()
            path

        Assert.True(File.Exists indexPath, indexPath)
        let before = File.GetLastWriteTimeUtc indexPath

        // Hold the shared index lock for the whole run, as a concurrent git user would: a capture
        // that wrote through the shared index fails deterministically ("index.lock: File exists").
        let trees =
            use _held =
                new FileStream(
                    indexPath + ".lock",
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    1,
                    FileOptions.DeleteOnClose
                )

            [ for round in 1..3 do
                  yield!
                      [ for worker in 1..6 ->
                            async {
                                let output = Path.Combine(directory, $"projection-{round}-{worker}.json")

                                let exit, log =
                                    BorrowMatrixTools.pwsh
                                        (TimeSpan.FromSeconds 120.)
                                        [ BorrowMatrixTools.script "borrow-matrix.ps1"
                                          "census"
                                          "-Path"
                                          "tools/borrow-matrix.ps1"
                                          "-CaptureExecutionIdentity"
                                          "-Output"
                                          output ]

                                Assert.True((exit = 0), log)

                                return BorrowBaselineLedger.field "sourceTree" (JsonNode.Parse(File.ReadAllText output))
                            } ]
                      |> Async.Parallel
                      |> Async.RunSynchronously ]

        Assert.Equal(18, trees.Length)
        Assert.Matches("^[0-9a-f]{40}$", trees.Head)
        Assert.Single(List.distinct trees) |> ignore
        Assert.Equal(before, File.GetLastWriteTimeUtc indexPath)

    [<Fact>]
    member _.``metadata captures source tree and exact current engine bytes``() =
        let directory = Helpers.testArtifactRoot "borrow-baseline-image-metadata"
        Directory.CreateDirectory directory |> ignore
        let output = Path.Combine(directory, "projection.json")

        let exit, log =
            BorrowMatrixTools.pwsh
                (TimeSpan.FromSeconds 30.)
                [ BorrowMatrixTools.script "borrow-matrix.ps1"
                  "census"
                  "-Path"
                  "tools/borrow-matrix.ps1"
                  "-CaptureExecutionIdentity"
                  "-Output"
                  output ]

        Assert.True((exit = 0), log)
        let projection = JsonNode.Parse(File.ReadAllText output)
        Assert.Equal(1, BorrowBaselineLedger.items projection.["cases"] |> List.length)
        Assert.Matches("^[0-9a-f]{40}$", BorrowBaselineLedger.field "sourceTree" projection)

        Assert.NotEqual<string>(
            BorrowBaselineLedger.field "sourceCommit" projection,
            BorrowBaselineLedger.field "sourceTree" projection
        )

        Assert.Equal(
            BorrowBaselineLedger.hash (typeof<BorrowBaselineLedgerTests>.Assembly.Location),
            BorrowBaselineLedger.field "sha256" projection.["executionIdentity"].["engineBinary"]
        )

        Assert.Equal(
            BorrowBaselineLedger.hash (BorrowMatrixTools.script "borrow-matrix.ps1"),
            BorrowBaselineLedger.field "runnerRevision" projection.["executionIdentity"]
        )
