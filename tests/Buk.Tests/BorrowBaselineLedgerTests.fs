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
open System.Text.Json.Nodes
open System.Text.RegularExpressions
open Xunit

module internal BorrowBaselineLedger =
    let root = BorrowMatrixTools.root
    let ledgerPath = "roadmap/assessments/borrow-baseline-001/census.json"
    let read (path: string) = JsonNode.Parse(File.ReadAllText(Path.Combine(root, path)))
    let items (node: JsonNode) = node.AsArray() |> Seq.toList
    let text (node: JsonNode) = if isNull node then "" else node.GetValue<string>()
    let field (name: string) (node: JsonNode) = if isNull node then "" else text node[name]
    let hash (path: string) = File.ReadAllBytes path |> SHA256.HashData |> Convert.ToHexStringLower
    let strings node = items node |> List.map text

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
        [ "a", [ "p-struct"; "p-tuple"; "p-let"; "p-letty"; "p-var"; "p-match"; "p-nested"; "p-assign" ]
          "b", [ "tk2"; "tk6"; "tk7"; "tk8"; "tk3"; "tk5" ]
          "c", [ "r4" ]
          "d", [ "r6" ] ]

    let baselineKeys =
        [ for name in stubNames -> "internal/" + name
          for group, names in joinNames do
              for name in names -> "fallible-join/" + group + "/" + name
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
                "C33/read-through-control" ] ->
              "claim/" + name ]

    let precisionKeys =
        [ for name in
              [ "g4b2b4-field-store-product-valid"
                "g4b2b4-field-store-token-valid"
                "carrier-change-rearranges-field"
                "box-take-assign-field-valid"
                "field-carrier-source-still-live"
                "carrier-change-rearranges-field-live"
                "call-result-span-of-indexed-element-field"
                "exchange-old-payload-backing" ] ->
              "precision/tests/corpus/fail/borrow-precision/" + name + ".buk"
          for name in [ "rr19a-view-field-store-local-var"; "rr19b-view-field-store-fresh"; "rr21-token-reach-flow-insensitive" ] ->
              "precision/roadmap/assessments/borrow-re-review-2026-09-probes/" + name + ".buk"
          for name in [ "parametric-tuple-swap-part-coarse"; "parametric-tuple-swap-fresh-part-coarse"; "parametric-method-part-coarse" ] ->
              "precision/tests/corpus/fail/relation-completion/" + name + ".buk"
          yield "precision/tests/corpus/fail/from-union-borrowed-case.buk"
          for name in [ "ra01-opaque-slot-result"; "ra03-union-payload-callable" ] ->
              "precision/roadmap/assessments/borrow-backlog-2026-09-probes/" + name + ".buk"
          for suffix in [ "match-guard"; "intervening-loop"; "intervening-block"; "complement" ] ->
              "precision/tests/corpus/fail/memory-safety/c10-evidence-limit-" + suffix + ".buk"
          for name in [ "g10r-from-take-ownedarray-of-span"; "g10r-generic-from-take-t-span-write"; "g10r-default-impl-take-span-write" ] ->
              "precision/BA11-unnamed-neighbor/" + name
          yield "precision/REPLACE-native-mutateOld-false" ]

    let documentaryKeys () =
        let backlog = File.ReadAllText(Path.Combine(root, "roadmap/assessments/borrow-backlog-2026-09.md"))
        let plan = File.ReadAllText(Path.Combine(root, "roadmap/borrow-final-plan.md"))
        let section = plan.Split("## 6. Disposition matrix (prior borrow work)")[1].Split("## 7.")[0]

        [ for m in Regex.Matches(backlog, @"(?m)^\| (?<id>(WC|IE|FR|DQ|DOC|PP|OOS|CS|TG)-[0-9]+[ab]?) \|") ->
              "backlog/" + m.Groups["id"].Value
          for row in items (read "roadmap/assessments/borrow-qualification-001/residual-scope.json")["cases"] ->
              "qualification-residual/" + field "id" row
          for row in items (read "roadmap/assessments/borrow-qualification-001/historical-reconciliation.json") ->
              "qualification-historical/" + field "originalId" row
          for row in items (read "roadmap/assessments/borrow-qualification-001/debt-reconciliation.json")["entries"] ->
              "qualification-debt/" + field "id" row
          for line in section.Split '\n' do
              if line.StartsWith("| ", StringComparison.Ordinal) && not (line.StartsWith("| ---") || line.StartsWith("| Source")) then
                  let title = line.Split('|')[1].Trim()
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

            for case in items ledger["cases"] do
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

            Assert.True(exit = 0, log)
            read (Path.GetRelativePath(root, output))

    let validate (ledger: JsonNode) (current: JsonNode) =
        let errors = ResizeArray<string>()
        let check condition message = if not condition then errors.Add message
        let named (kind: string) (records: JsonNode list) =
            let result = Dictionary<string, JsonNode>(StringComparer.Ordinal)

            for record in records do
                let id = field "id" record
                check (id <> "" && not (id.Contains '\\') && not (id.StartsWith "/") && not (id.Contains "../")) (kind + ": invalid id " + id)
                check (result.TryAdd(id, record)) (kind + ": duplicate id " + id)

            result

        let hex length (value: string) = Regex.IsMatch(value, "\\A[0-9a-f]{" + string length + "}\\z")
        let gap name (row: JsonNode) = strings row["openGaps"] |> List.contains name

        try
            check (field "schemaVersion" ledger = "buk.borrow-baseline-census.v1") "schema"
            check (field "phase" ledger = "provisional" || field "phase" ledger = "post-performance") "phase"
            check (hex 40 (field "baselineTree" ledger)) "baseline identity"
            check (field "libraryInputSha256" ledger = field "libraryInputSha256" current) "library identity drift"
            let cases = named "case" (items ledger["cases"])
            let actualCases = named "projection" (items current["cases"])
            let rows = named "row" (items ledger["rows"])
            let sourceKeys = HashSet<string>(StringComparer.Ordinal)

            for source in items ledger["sourceFiles"] do
                let path = field "path" source
                check (File.Exists(Path.Combine(root, path))) ("missing source " + path)
                if File.Exists(Path.Combine(root, path)) then
                    check (hash (Path.Combine(root, path)) = field "sha256" source) ("source drift " + path)
            let anchors = named "evidence anchor" (items ledger["evidenceAnchors"])

            let marks =
                [ for case in actualCases.Values do
                      if not (isNull case["header"]["knownFailure"]) then
                          yield "live-matrix-mark/" + field "id" case ]

            for key in documentaryKeys () @ baselineKeys @ precisionKeys @ marks do
                check (rows.ContainsKey key) ("missing source obligation " + key)

            for row in rows.Values do
                let id = field "id" row
                let key = field "sourceKey" row
                check (sourceKeys.Add key) ("duplicate source key " + key)
                check (id = key && field "sourceKey" row["sourceRecord"] = key) ("source identity " + id)
                let sourcePath = field "sourcePath" row["sourceRecord"]
                check (File.Exists(Path.Combine(root, sourcePath))) ("missing provenance " + id)
                let historicalRow = field "historicalRow" row["sourceRecord"]
                if historicalRow <> "" && (key.StartsWith("backlog/") || key.StartsWith("plan-disposition/")) then
                    check (File.ReadAllText(Path.Combine(root, sourcePath)).Contains(historicalRow, StringComparison.Ordinal)) ("historical row drift " + id)
                let status = field "status" row
                let kind = field "censusKind" row
                let applicability = row["applicability"]
                let applicabilityState = field "state" applicability
                check (List.contains applicabilityState [ "pending"; "linked"; "non-census" ]) ("applicability " + id)
                check (field "reason" applicability <> "") ("applicability reason " + id)
                if applicabilityState <> "non-census" then
                    check (not (List.isEmpty (strings applicability["censusRefs"]))) ("missing census applicability link " + id)
                for censusRef in strings applicability["censusRefs"] do
                    check (rows.ContainsKey censusRef && field "censusKind" rows[censusRef] <> "historical") ("lost census applicability " + id)
                if key.StartsWith("backlog/FR-") || (key.StartsWith("qualification-residual/") && field "class" row["sourceRecord"]["historicalKnownFailure"] = "false-rejection") then
                    check (applicabilityState <> "non-census" || partition = "shrinkage") ("unreviewed FR exclusion " + id)
                let partition = field "partition" row
                check (List.contains status [ "open"; "adjudicated"; "ejected" ]) ("status " + id)
                check (List.contains partition [ "programme-owned"; "residual"; "shrinkage"; "unassigned" ]) ("partition " + id)
                check (field "owner" row <> "") ("owner " + id)
                check (status <> "open" || not (List.isEmpty (items row["openGaps"]))) ("open gaps " + id)
                check (status <> "adjudicated" || List.isEmpty (items row["openGaps"])) ("adjudicated with gaps " + id)
                check (status <> "ejected" || (partition = "programme-owned" && field "reentry" row <> "")) ("ejected partition " + id)
                check (partition <> "shrinkage" || (not (isNull row["shrinkage"]) && field "reason" row["shrinkage"] <> "" && field "reviewEvidence" row["shrinkage"] <> "")) ("shrinkage review " + id)
                let mechanism = row["mechanism"]
                check (List.contains (field "verdict" mechanism) [ "REPAIR"; "NEW"; "unresolved" ]) ("mechanism verdict " + id)
                if partition = "residual" then
                    for name in [ "reason"; "trigger"; "stdImpact" ] do
                        check (field name mechanism <> "") ("residual " + name + " " + id)
                    check (field "verdict" mechanism <> "unresolved") ("residual verdict " + id)
                    check (field "phase" ledger <> "post-performance" || field "verdict" mechanism = "NEW") ("REPAIR residual " + id)
                if kind = "false-rejection" && status = "adjudicated" && partition <> "shrinkage" then
                    check (not (isNull row["contractArgument"]) && field "text" row["contractArgument"] <> "" && field "path" row["contractArgument"] <> "") ("missing safety argument " + id)
                    check (not (List.isEmpty (strings row["caseRefs"]))) ("missing pin " + id)
                    check (not (List.isEmpty (items row["unsafeTwinRefs"]))) ("missing unsafe twin " + id)
                if not (isNull row["contractArgument"]) then
                    check (File.Exists(Path.Combine(root, field "path" row["contractArgument"]))) ("contract owner " + id)
                if key.StartsWith("internal/") then
                    check (not (List.isEmpty (items row["requiredVariants"]))) ("lost stub variants " + id)
                    for variant in items row["requiredVariants"] do
                        if strings variant["caseRefs"] |> List.isEmpty then
                            check (gap ("variant:" + field "id" variant) row) ("lost variant gap " + id)
                    if field "rowKind" row = "verifier-tripwire" || field "rowKind" row = "template-stage" then
                        check (field "nullDiagnosticReason" row["sourceRecord"] <> "") ("non-ICE id reason " + id)
                    else
                        check (not (List.isEmpty (strings row["sourceRecord"]["historicalDiagnosticIds"]))) ("lost historical ICE id " + id)
                for pin in items row["historicalPins"] do
                    let path = field "path" pin
                    let exists = File.Exists(Path.Combine(root, path)) || Directory.Exists(Path.Combine(root, path))
                    check (pin["present"].GetValue<bool>() = exists) ("historical pin drift " + path)
                    check (exists || gap ("missing-pin:" + path) row) ("absent pin without gap " + id)
                for caseId in strings row["caseRefs"] do
                    check (cases.ContainsKey caseId) ("missing case reference " + caseId)
                // Documentary originals and successors cannot disappear by deleting caseRefs.
                for name in [ "id"; "successorId" ] do
                    let pin = field name row["sourceRecord"]
                    if (pin.StartsWith("roadmap/") || pin.StartsWith("tests/")) && (File.Exists(Path.Combine(root, pin)) || Directory.Exists(Path.Combine(root, pin))) then
                        check (strings row["caseRefs"] |> List.contains pin) ("lost source pin " + key)
                for twin in items row["unsafeTwinRefs"] do
                    let twinId = field "caseId" twin
                    check (cases.ContainsKey twinId) ("missing twin " + twinId)
                    check (not (strings row["caseRefs"] |> List.contains twinId)) ("self twin " + id)
                    check (field "mechanism" twin = field "owner" row && field "distinction" twin <> "") ("twin mechanism " + id)
                    check (status <> "adjudicated" || twin["reviewed"].GetValue<bool>()) ("unreviewed twin " + id)
                if key.StartsWith("live-matrix-mark/") then
                    let pin = field "id" row["sourceRecord"]
                    check (actualCases.ContainsKey pin) ("missing marked input " + pin)
                    if actualCases.ContainsKey pin && cases.ContainsKey pin then
                        check (JsonNode.DeepEquals(cases[pin]["header"]["knownFailure"], actualCases[pin]["header"]["knownFailure"])) ("mark drift " + pin)
                for observation in items row["observations"] do
                    let anchorId = field "anchorId" observation
                    check (anchors.ContainsKey anchorId) ("missing observation anchor " + id)
                    if anchors.ContainsKey anchorId then
                        let anchor = anchors[anchorId]
                        for identity in [ "tree"; "compilerSha256"; "assemblySha256"; "driverSha256"; "verificationPolicy"; "route"; "evidencePath" ] do
                            check (field identity observation = field identity anchor) ("observation anchor " + identity + " " + id)
                    let caseId = field "caseId" observation
                    check (cases.ContainsKey caseId) ("observation case " + id)
                    if cases.ContainsKey caseId then
                        check (field "inputSha256" observation = field "inputSha256" cases[caseId]) ("observation input " + id)
                    check (hex 40 (field "tree" observation)) ("observation tree " + id)
                    for identity in [ "compilerSha256"; "assemblySha256"; "driverSha256" ] do
                        check (hex 64 (field identity observation)) ("observation " + identity + " " + id)
                    for name in [ "verificationPolicy"; "route"; "command"; "evidencePath" ] do
                        check (field name observation <> "") ("observation " + name + " " + id)
                    let outcome = field "outcome" observation
                    if outcome = "internal-error" then
                        check (not (List.isEmpty (strings observation["diagnosticIds"]))) ("ICE diagnostic " + id)
                    if outcome = "unproducible" then
                        check (field "classificationArgument" observation <> "") ("production reach evidence " + id)
                    if key.StartsWith("claim/C33/") && outcome = "non-detection" then
                        check (status = "open" && kind = "soundness") ("C33 non-detection clearance " + id)
                    check (field "phase" observation <> "post-performance" || field "phase" ledger = "post-performance") ("observation phase " + id)
            for anchor in anchors.Values do
                let path = Path.Combine(root, field "evidencePath" anchor)
                check (File.Exists path && hash path = field "evidenceSha256" anchor) ("execution evidence drift " + field "id" anchor)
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
                        check (field "inputSha256" case = field "inputSha256" actualCases[id]) ("input drift " + id)
                        check (JsonNode.DeepEquals(case["header"], actualCases[id]["header"])) ("header drift " + id)
                    if id.StartsWith("tests/corpus/") then
                        match Corpus.headerFile (Path.Combine(root, id)) |> File.ReadAllText |> Corpus.parse with
                        | Ok _ -> ()
                        | Error problem -> errors.Add("corpus header " + id + ": " + problem)
        with ex ->
            errors.Add("malformed census: " + ex.Message)
        List.ofSeq errors

[<Trait("Category", "BorrowBaselineLedger")>]
type BorrowBaselineLedgerTests() =
    [<Fact>]
    member _.``retained sources live marks stubs and pins reconcile``() =
        let failures = BorrowBaselineLedger.validate (BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath) BorrowBaselineLedger.projection.Value
        Assert.True(List.isEmpty failures, String.concat "\n" failures)

    [<Theory>]
    [<InlineData("row-loss")>]
    [<InlineData("stub-loss")>]
    [<InlineData("pin-loss")>]
    [<InlineData("duplicate-row")>]
    [<InlineData("duplicate-source")>]
    [<InlineData("duplicate-case")>]
    [<InlineData("input-drift")>]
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
    member _.``injected reconciliation faults are refused``(fault: string) =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath
        let rows = ledger["rows"].AsArray()
        let cases = ledger["cases"].AsArray()
        let find prefix = rows |> Seq.find (fun row -> BorrowBaselineLedger.field "id" row |> fun id -> id.StartsWith(prefix, StringComparison.Ordinal))
        let row = find "precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-product-valid"
        let set (node: JsonNode) name value = node[name] <- JsonValue.Create(value: string)
        match fault with
        | "row-loss" -> rows.Remove(find "live-matrix-mark/") |> ignore
        | "stub-loss" -> rows.Remove(find "internal/TEMPLATE-") |> ignore
        | "pin-loss" -> (find "qualification-historical/")["caseRefs"] <- JsonArray()
        | "duplicate-row" -> rows.Add(rows[0].DeepClone())
        | "duplicate-source" -> set row "sourceKey" (BorrowBaselineLedger.field "sourceKey" rows[0])
        | "duplicate-case" -> cases.Add(cases[0].DeepClone())
        | "input-drift" -> set cases[0] "inputSha256" (String.replicate 64 "0")
        | "header-drift" -> set cases[0]["header"] "stage" "consumer"
        | "source-drift" -> set ledger["sourceFiles"][0] "sha256" (String.replicate 64 "0")
        | "closed-open-row" -> set row "status" "adjudicated"
        | "self-twin" -> set row["unsafeTwinRefs"][0] "caseId" (BorrowBaselineLedger.strings row["caseRefs"] |> List.head)
        | "missing-twin" -> set row["unsafeTwinRefs"][0] "caseId" "absent.buk"
        | "wrong-mechanism-twin" -> set row["unsafeTwinRefs"][0] "mechanism" "unrelated"
        | "residual-owner" -> set row "partition" "residual"; set row "owner" ""
        | "residual-trigger" -> set row "partition" "residual"; set row["mechanism"] "trigger" ""
        | "residual-repair" -> set ledger "phase" "post-performance"; set row "partition" "residual"
        | "ejected-residual" -> set row "status" "ejected"; set row "partition" "residual"
        | "unreviewed-shrinkage" -> set row "partition" "shrinkage"
        | "case-spelling" -> set cases[0] "id" ((BorrowBaselineLedger.field "id" cases[0]).Replace('/', '\\'))
        | "FR-exclusion" -> set (find "backlog/FR-")["applicability"] "state" "non-census"
        | "historical-row-drift" -> set (find "backlog/FR-")["sourceRecord"] "historicalRow" "invented historical verdict"
        | "stub-variant-loss" -> (find "internal/CLEANUP-")["requiredVariants"] <- JsonArray()
        | _ ->
            let observation = JsonNode.Parse("""{"phase":"provisional","caseId":"","inputSha256":"","tree":"","compilerSha256":"","assemblySha256":"","driverSha256":"","verificationPolicy":"Production","route":"source","command":"pwsh ./tools/buk.ps1 test","outcome":"rejected","diagnosticIds":[],"stage":null,"exitCode":null,"evidencePath":".buk/probe","classificationArgument":null}""")
            let caseId = BorrowBaselineLedger.strings row["caseRefs"] |> List.head
            let case = cases |> Seq.find (fun case -> BorrowBaselineLedger.field "id" case = caseId)
            set observation "caseId" caseId
            set observation "inputSha256" (BorrowBaselineLedger.field "inputSha256" case)
            set observation "tree" (String.replicate 40 "0")
            for identity in [ "compilerSha256"; "assemblySha256"; "driverSha256" ] do
                set observation identity (String.replicate 64 "0")
            if fault = "missing-ICE-id" then set observation "outcome" "internal-error"
            elif fault = "stale-observation" then set observation "inputSha256" (String.replicate 64 "0")
            else set observation "outcome" "unproducible"
            row["observations"].AsArray().Add observation
        let failures = BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value
        Assert.False(List.isEmpty failures, "injected fault was accepted: " + fault)

    [<Fact>]
    member _.``ordinal permutation preserves counts and empty inventory loses obligations``() =
        let ledger = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath
        let reversed = JsonArray()
        BorrowBaselineLedger.items ledger["rows"] |> List.rev |> List.iter (fun row -> reversed.Add(row.DeepClone()))
        ledger["rows"] <- reversed
        Assert.Empty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)
        ledger["rows"] <- JsonArray()
        Assert.NotEmpty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)
        let one = JsonArray()
        one.Add(reversed[0].DeepClone())
        ledger["rows"] <- one
        Assert.NotEmpty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)

    [<Fact>]
    member _.``ledger-only changes select the reconciliation tests``() =
        let affinity = BorrowBaselineLedger.read "development/test-affinity.json"
        let matching =
            BorrowBaselineLedger.items affinity["rules"]
            |> List.filter (fun rule -> Regex.IsMatch(BorrowBaselineLedger.ledgerPath, BorrowBaselineLedger.field "pattern" rule))
        Assert.Contains(matching, fun rule -> BorrowBaselineLedger.strings rule["filters"] |> List.contains "Category=BorrowBaselineLedger")
