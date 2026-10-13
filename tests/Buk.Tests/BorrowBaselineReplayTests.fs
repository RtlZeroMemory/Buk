// What this file is:
// The bounded source/native replay of the provisional census's 25 assessment inputs.
// What it does:
// Invokes the existing matrix snapshot owner, retains every outcome and before/after
// identity, then refuses actual wrong-code, internal errors or other failed oracles.
// Why and how:
// BorrowBaselineReplay adds a harness selection, not another compiler or classifier.
// Its artifacts are evidence inputs for INT; capture completeness never clears safety.
namespace Buk.Tests

open System
open System.IO
open System.Text.Json.Nodes
open Buk.Base
open Buk.Compiler
open Xunit
open Xunit.Abstractions

module internal BorrowBaselineReplay =
    let scopes =
        [ "roadmap/assessments/borrow-baseline-001/fallible-probes"
          "roadmap/assessments/borrow-baseline-001/internal-probes" ]

    let caseIds =
        [ for group, names in BorrowBaselineLedger.joinNames do
              for name in names do
                  yield scopes.[0] + "/join-" + group + "-" + name + ".buk"
          for name in
              [ "cleanup-opposite-order"
                "cleanup-same-order"
                "cleanup-single-branch"
                "forwarded-q1"
                "forwarded-q1d"
                "forwarded-live-after-write"
                "async-two-closures"
                "returned-match-take"
                "span-index-shared-field" ] do
              yield scopes.[1] + "/" + name + ".buk" ]

    let driverPath = "tests/Buk.Tests/BorrowBaselineReplayTests.fs"

    let reproductionCommand =
        "pwsh ./tools/buk.ps1 test -Filter Category=BorrowBaselineReplay"

    let write path (node: JsonNode) =
        File.WriteAllText(path, node.ToJsonString())

    let array (values: string list) =
        JsonArray([| for value in values -> JsonValue.Create value :> JsonNode |])

    // Identity bytes are supplied by the matrix metadata owner. The wrapper adds its
    // own driver and the actual process request policy; it never rebuilds or repins them.
    let identity (projection: JsonNode) =
        let execution = projection.["executionIdentity"]

        let policy =
            BuildRequest.ofProcess ()
            |> BuildRequest.verification
            |> Result.defaultWith invalidOp
            |> VerificationPolicy.name

        let node = JsonObject()
        node.["sourceCommit"] <- projection.["sourceCommit"].DeepClone()
        node.["tree"] <- projection.["sourceTree"].DeepClone()
        node.["compilerSha256"] <- execution.["compiler"].["compilerSha256"].DeepClone()
        node.["assemblySha256"] <- execution.["engineBinary"].["sha256"].DeepClone()

        node.["driverSha256"] <-
            JsonValue.Create(BorrowBaselineLedger.hash (Path.Combine(BorrowBaselineLedger.root, driverPath)))

        node.["verificationPolicy"] <- JsonValue.Create policy
        node.["route"] <- JsonValue.Create "source"
        node :> JsonNode

    // The snapshot's canonical judge has already classified every source/native
    // outcome. Only ordinary ok and explicitly pre-stated unsupported cells pass;
    // an unsupported header still cannot suppress an actual internal-error class.
    let verdictFailures (records: JsonNode list) =
        [ for record in records do
              let actual = BorrowBaselineLedger.field "class" record

              if
                  not (List.contains actual [ "ok"; "unsupported" ])
                  || not (isNull record.["knownFailure"])
              then
                  let ids =
                      BorrowBaselineLedger.items record.["diagnostics"]
                      |> List.map (BorrowBaselineLedger.field "id")
                      |> String.concat ","

                  let nativeExit =
                      if isNull record.["runExit"] then
                          "null"
                      else
                          record.["runExit"].ToJsonString()

                  yield
                      BorrowBaselineLedger.field "id" record
                      + ": "
                      + actual
                      + "; snapshot route stage="
                      + BorrowBaselineLedger.field "stage" record
                      + "; diagnostics="
                      + ids
                      + "; native exit="
                      + nativeExit ]

[<Trait("Category", "BorrowBaselineReplay")>]
type BorrowBaselineReplayPolicyTests() =
    [<Theory>]
    [<InlineData("wrong-code", "verdict")>]
    [<InlineData("internal-error", "verdict")>]
    [<InlineData("internal-error", "unsupported")>]
    member _.``captured source faults fail replay even outside a stated verdict``(actual: string, expected: string) =
        let record = JsonObject()
        record.["id"] <- JsonValue.Create "test-only/fault-injection"
        record.["class"] <- JsonValue.Create actual
        record.["stage"] <- JsonValue.Create "package"
        record.["diagnostics"] <- JsonArray()
        record.["runExit"] <- null
        record.["knownFailure"] <- null
        let oracle = JsonObject()
        oracle.["kind"] <- JsonValue.Create expected
        record.["expected"] <- oracle

        Assert.Single(BorrowBaselineReplay.verdictFailures [ record :> JsonNode ])
        |> ignore

    [<Fact>]
    member _.``ordinary and pre-stated unsupported rows remain distinct passing replay outcomes``() =
        let records =
            [ for actual in [ "ok"; "unsupported" ] do
                  let record = JsonObject()
                  record.["class"] <- JsonValue.Create actual
                  record.["knownFailure"] <- null
                  yield record :> JsonNode ]

        Assert.Empty(BorrowBaselineReplay.verdictFailures records)

// This separate category keeps compiler-free ledger selections free of native replay.
// testArtifactRoot is retained on both pass and failure for portable evidence copying.
[<Trait("Category", "BorrowBaselineReplay")>]
type BorrowBaselineReplayTests(output: ITestOutputHelper) =
    [<Fact>]
    member _.``all twenty five assessment source outcomes are retained before replay assertions``() =
        // Keep the existing helper's root short enough for Windows native launches
        // of the assessment's long, exact source IDs (first-run paths exceeded260).
        let artifacts = Helpers.testArtifactRoot "br"
        output.WriteLine("Borrow baseline replay artifacts: " + artifacts)
        let runner = BorrowMatrixTools.script "borrow-matrix.ps1"
        let paths = Path.Combine(artifacts, "additional-scope.json")
        BorrowBaselineReplay.write paths (BorrowBaselineReplay.array [ BorrowBaselineReplay.scopes.[1] ])

        let capture boundary =
            let file = Path.Combine(artifacts, "metadata-" + boundary + ".json")

            let arguments =
                [ runner
                  "census"
                  "-Path"
                  BorrowBaselineReplay.scopes.[0]
                  "-CensusPaths"
                  paths
                  "-CaptureExecutionIdentity"
                  "-Output"
                  file ]

            let exit, log = BorrowMatrixTools.pwsh (TimeSpan.FromSeconds 60.) arguments
            File.WriteAllText(Path.Combine(artifacts, "metadata-" + boundary + ".log"), log)
            Assert.True((exit = 0), log)
            let projection = JsonNode.Parse(File.ReadAllText file)
            let identity = BorrowBaselineReplay.identity projection
            let evidence = JsonObject()
            evidence.["identity"] <- identity.DeepClone()
            evidence.["arguments"] <- BorrowBaselineReplay.array arguments
            evidence.["metadataSha256"] <- JsonValue.Create(BorrowBaselineLedger.hash file)
            BorrowBaselineReplay.write (Path.Combine(artifacts, boundary + ".json")) evidence
            projection, identity

        let before, identityBefore = capture "before"
        let beforeCases = BorrowBaselineLedger.items before.["cases"]
        let expectedIds = Set.ofList BorrowBaselineReplay.caseIds

        // Refuse changed discovery scope before starting a compiler; a new probe is
        // never accidentally admitted to this fixed 25-input selection.
        Assert.Equal(25, beforeCases.Length)
        Assert.Equal<Set<string>>(expectedIds, beforeCases |> List.map (BorrowBaselineLedger.field "id") |> Set.ofList)

        let snapshotDirectory = Path.Combine(artifacts, "snapshot")

        let arguments =
            [ runner
              "snapshot"
              "-Path"
              String.concat "," BorrowBaselineReplay.scopes
              "-Output"
              snapshotDirectory ]

        let exit, log = BorrowMatrixTools.pwsh (TimeSpan.FromMinutes 20.) arguments
        File.WriteAllText(Path.Combine(artifacts, "snapshot.log"), log)

        // Capture all 25 outcomes and both identity boundaries before any verdict
        // assertion. The existing snapshot owner deliberately exits0 for recorded
        // faults; this wrapper must fail them after retaining the complete evidence.
        let after, identityAfter = capture "after"
        let snapshotPath = Path.Combine(snapshotDirectory, "snapshot.json")

        let snapshot =
            if File.Exists snapshotPath then
                JsonNode.Parse(File.ReadAllText snapshotPath)
            else
                null

        let records =
            if isNull snapshot then
                []
            else
                BorrowBaselineLedger.items snapshot.["cases"]

        let problems = ResizeArray<string>()

        let check condition problem =
            if not condition then
                problems.Add problem

        check (exit = 0) ("snapshot owner exited " + string exit + ": " + log)
        check (not (isNull snapshot)) "snapshot owner wrote no snapshot"
        check (records.Length = 25) ("captured row count " + string records.Length + ", expected25")

        check
            ((records |> List.map (BorrowBaselineLedger.field "id") |> Set.ofList) = expectedIds)
            "captured case IDs differ from fixed25 scope"

        check
            (JsonNode.DeepEquals(identityBefore, identityAfter))
            "source/image/driver/request identity drift after replay"

        check (JsonNode.DeepEquals(before.["cases"], after.["cases"])) "source/header/input drift after replay"

        check
            (BorrowBaselineLedger.field "assemblySha256" identityBefore = BorrowBaselineLedger.hash (
                typeof<BorrowBaselineLedgerTests>.Assembly.Location
            ))
            "matrix engine differs from loaded test assembly"

        let census = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath

        let canonical =
            BorrowBaselineLedger.items census.["cases"]
            |> List.map (fun case -> BorrowBaselineLedger.field "id" case, case)
            |> Map.ofList

        let inputs =
            beforeCases
            |> List.map (fun case -> BorrowBaselineLedger.field "id" case, case)
            |> Map.ofList

        for record in records do
            let id = BorrowBaselineLedger.field "id" record

            match Map.tryFind id inputs, Map.tryFind id canonical with
            | Some input, Some pin ->
                check
                    (BorrowBaselineLedger.field "inputSha256" record = BorrowBaselineLedger.field "inputSha256" input)
                    ("snapshot input drift " + id)

                check
                    (BorrowBaselineLedger.field "inputSha256" input = BorrowBaselineLedger.field "inputSha256" pin)
                    ("canonical input drift " + id)

                check
                    (BorrowBaselineLedger.field "sourceSha256" input = BorrowBaselineLedger.field "sourceSha256" pin)
                    ("canonical source drift " + id)

                check (JsonNode.DeepEquals(input.["header"], pin.["header"])) ("canonical oracle drift " + id)

                check
                    (JsonNode.DeepEquals(record.["expected"], input.["header"].["verdict"]))
                    ("snapshot oracle drift " + id)

                check (isNull record.["knownFailure"]) ("marked assessment replay " + id)
            | _ -> problems.Add("unmatched replay source " + id)

            output.WriteLine(record.ToJsonString())

        if not (isNull snapshot) then
            for name in
                [ "compiler"
                  "engineBinary"
                  "libraryInputSha256"
                  "driverSources"
                  "runnerRevision"
                  "generatorRevision" ] do
                check
                    (JsonNode.DeepEquals(snapshot.[name], before.["executionIdentity"].[name]))
                    ("snapshot execution identity " + name)

            // Canonical snapshot validation rejudges classes, diagnostics and twins.
            // Comparing this immutable file to itself adds no compiler invocation.
            let compareArguments =
                [ runner; "compare"; "-Baseline"; snapshotPath; "-Output"; snapshotPath ]

            let compared, comparison =
                BorrowMatrixTools.pwsh (TimeSpan.FromMinutes 1.) compareArguments

            File.WriteAllText(Path.Combine(artifacts, "compare.log"), comparison)
            check (compared = 0) ("canonical snapshot validation: " + comparison)

        let failures = BorrowBaselineReplay.verdictFailures records
        let summary = JsonObject()
        summary.["schemaVersion"] <- JsonValue.Create "buk.borrow-baseline-replay-evidence.v1"
        summary.["phase"] <- JsonValue.Create "provisional"
        summary.["reproductionCommand"] <- JsonValue.Create BorrowBaselineReplay.reproductionCommand
        summary.["snapshotArguments"] <- BorrowBaselineReplay.array arguments
        summary.["identityBefore"] <- identityBefore.DeepClone()
        summary.["identityAfter"] <- identityAfter.DeepClone()

        summary.["snapshotSha256"] <-
            if isNull snapshot then
                null
            else
                JsonValue.Create(BorrowBaselineLedger.hash snapshotPath)

        summary.["snapshotExitCode"] <- JsonValue.Create exit
        summary.["cases"] <- JsonArray([| for record in records -> record.DeepClone() |])
        let counts = JsonObject()
        counts.["attempted"] <- JsonValue.Create records.Length
        counts.["passed"] <- JsonValue.Create(records.Length - failures.Length)
        counts.["failed"] <- JsonValue.Create failures.Length
        summary.["caseResultCounts"] <- counts
        summary.["validationFailures"] <- BorrowBaselineReplay.array (List.ofSeq problems)
        summary.["replayFailures"] <- BorrowBaselineReplay.array failures

        summary.["stageMeaning"] <-
            JsonValue.Create
                "snapshot stage=package is the source build route; actual compiler phase is unresolved unless owning evidence establishes it"

        summary.["joinAAdjudication"] <-
            JsonValue.Create
                "suspected until actual owning-summary and every-failure-path facts adjudicate; accepted/native42 alone supplies no Committed(Eat) proof"

        BorrowBaselineReplay.write (Path.Combine(artifacts, "replay-evidence.json")) summary
        output.WriteLine(summary.ToJsonString())
        Assert.True((problems.Count = 0), String.concat "\n" problems)
        Assert.True(List.isEmpty failures, String.concat "\n" failures)
