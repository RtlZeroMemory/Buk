// What this file is:
// The bounded source/native replay of the provisional census's 25 assessment inputs.
// What it does:
// Invokes the existing matrix snapshot owner, retains every outcome and before/after
// identity, validates their ledger consumption and reports failed verdicts separately.
// Why and how:
// BorrowBaselineReplay adds a harness selection, not another compiler or classifier.
// Its artifacts are evidence inputs for INT; capture completeness never clears safety.
namespace Buk.Tests

open System
open System.Collections.Generic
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

    // Exact original packet bytes are retained under scoped -text attributes;
    // the ordinary-text historical file and its execution identities stay intact.
    // BP-R234a/BP-R234b: this manifest is the historical one (original-replay-run-manifest-7308e3f5.json,
    // kept) plus the collection re-captured on the final integration tree and its synthetic fault
    // fixture (roadmap/assessments/borrow-final-integration-001/replay-recapture.py).
    let runManifestPath =
        "roadmap/assessments/borrow-baseline-001/evidence/replay-run-manifest-eaece913.json"

    /// The actual collection of the final integration tree (BP-R234a).
    let actualRun = "replay-final-integration"

    /// Its synthetic fault fixture (BP-R234b): the actual run with two wrong-code and two internal-error
    /// raw cases injected and its TRX recorded as failed, so every failure class the consumer refuses
    /// is exercised although the actual collection no longer reproduces them.
    let faultRun = "replay-final-integration-faults"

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

              if BorrowBaselineLedger.replayResult [ record ] = "failed" then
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

    let replayResult = BorrowBaselineLedger.replayResult

    // Admission projects authenticated collection facts into the existing ledger,
    // never into a second census. The canonical tool rejudges every raw class;
    // the ledger owner checks observations/anchors and keeps failed rows open.
    let validateCollection
        (ledger: JsonNode)
        (before: JsonNode)
        (after: JsonNode)
        (snapshot: JsonNode)
        (identityBefore: JsonNode)
        (identityAfter: JsonNode)
        (directory: string)
        =
        let field = BorrowBaselineLedger.field
        let items = BorrowBaselineLedger.items
        let problems = ResizeArray<string>()

        let check condition problem =
            if not condition then
                problems.Add problem

        let records = items snapshot.["cases"]
        let expected = Set.ofList caseIds
        let actual = records |> List.map (field "id")
        check (actual.Length = 25 && Set.ofList actual = expected) "collection discovery loss or duplication"
        check (JsonNode.DeepEquals(identityBefore, identityAfter)) "collection execution identity drift"
        check (JsonNode.DeepEquals(before.["cases"], after.["cases"])) "collection source/input/header drift"

        for projection, identity in [ before, identityBefore; after, identityAfter ] do
            check
                (field "sourceCommit" projection = field "sourceCommit" identity
                 && field "sourceTree" projection = field "tree" identity)
                "collection source identity drift"

            check
                (field "compilerSha256" (projection.["executionIdentity"].["compiler"]) = field
                    "compilerSha256"
                    identity
                 && field "sha256" (projection.["executionIdentity"].["engineBinary"]) = field "assemblySha256" identity)
                "collection loaded image drift"

        let pins =
            items ledger.["cases"]
            |> List.map (fun pin -> field "id" pin, pin)
            |> Map.ofList

        // CO-R14: the live projection's whole-library keys admit a collection recorded before it.
        let projected =
            items BorrowBaselineLedger.projection.Value.["cases"]
            |> List.map (fun case -> KeyValuePair(field "id" case, case))
            |> Dictionary

        let inputs =
            items before.["cases"]
            |> List.map (fun input -> field "id" input, input)
            |> Map.ofList

        for record in records do
            let id = field "id" record

            check
                (items ledger.["rows"]
                 |> List.exists (fun row -> BorrowBaselineLedger.strings row.["caseRefs"] |> List.contains id))
                ("collection unlinked census obligation " + id)

            match Map.tryFind id pins, Map.tryFind id inputs with
            | Some pin, Some input ->
                check
                    (field "inputSha256" record = field "inputSha256" input
                     && BorrowBaselineLedger.observedInput pin projected (field "inputSha256" input))
                    ("collection input drift " + id)

                check (field "sourceSha256" input = field "sourceSha256" pin) ("collection source drift " + id)

                check
                    (JsonNode.DeepEquals(input.["header"], pin.["header"])
                     && JsonNode.DeepEquals(record.["expected"], input.["header"].["verdict"]))
                    ("collection oracle drift " + id)

                check
                    (isNull record.["knownFailure"] && isNull input.["header"].["knownFailure"])
                    ("collection forbidden mark " + id)

                check
                    (List.isEmpty (items (input.["header"].["problems"])))
                    ("collection forbidden mark or invalid header " + id)
            | _ -> problems.Add("collection unpinned input " + id)

        for name in
            [ "compiler"
              "engineBinary"
              "libraryInputSha256"
              "driverSources"
              "runnerRevision"
              "generatorRevision" ] do
            check
                (JsonNode.DeepEquals(snapshot.[name], before.["executionIdentity"].[name]))
                ("collection matrix identity drift " + name)

        let compared, comparison = BorrowBaselineLedger.judgeSnapshot snapshot directory
        check (compared = 0) ("collection canonical judge: " + comparison)

        List.ofSeq problems

    let consumeCollection
        (ledger: JsonNode)
        (before: JsonNode)
        (after: JsonNode)
        (snapshot: JsonNode)
        (identityBefore: JsonNode)
        (identityAfter: JsonNode)
        (command: string)
        (resultCounts: JsonNode)
        (evidencePath: string)
        =
        let field = BorrowBaselineLedger.field
        let items = BorrowBaselineLedger.items
        let records = items snapshot.["cases"]

        let problems =
            ResizeArray<string>(
                validateCollection
                    ledger
                    before
                    after
                    snapshot
                    identityBefore
                    identityAfter
                    (Helpers.testArtifactRoot "brc")
            )

        let check condition problem =
            if not condition then
                problems.Add problem

        let authentic = BorrowBaselineLedger.read evidencePath
        check (JsonNode.DeepEquals(snapshot.["cases"], authentic.["cases"])) "collection authentic record drift"

        check
            (JsonNode.DeepEquals(identityBefore, authentic.["identityBefore"])
             && JsonNode.DeepEquals(identityAfter, authentic.["identityAfter"]))
            "collection authentic identity drift"

        if problems.Count = 0 then
            let runEvidencePath = runManifestPath

            let run =
                items ((BorrowBaselineLedger.read runEvidencePath).["runs"])
                |> List.find (fun run -> field "evidencePath" run = evidencePath)

            let anchor = JsonObject()
            anchor.["id"] <- JsonValue.Create "test-only/bounded-source-collection-consumer"
            anchor.["evidenceKind"] <- JsonValue.Create "replay-collection"

            for name in
                [ "sourceCommit"
                  "tree"
                  "compilerSha256"
                  "assemblySha256"
                  "driverSha256"
                  "verificationPolicy"
                  "route" ] do
                anchor.[name] <- identityBefore.[name].DeepClone()

            anchor.["command"] <- JsonValue.Create command
            anchor.["evidencePath"] <- JsonValue.Create evidencePath

            anchor.["evidenceSha256"] <-
                JsonValue.Create(BorrowBaselineLedger.hash (Path.Combine(BorrowBaselineLedger.root, evidencePath)))

            anchor.["identityBefore"] <- identityBefore.DeepClone()
            anchor.["identityAfter"] <- identityAfter.DeepClone()
            anchor.["runId"] <- run.["id"].DeepClone()
            anchor.["runEvidencePath"] <- JsonValue.Create runEvidencePath

            anchor.["runEvidenceSha256"] <-
                JsonValue.Create(BorrowBaselineLedger.hash (Path.Combine(BorrowBaselineLedger.root, runEvidencePath)))
            // Keep the actual original harness counts, including its failed native
            // Fact. A later passing consumer test cannot repin that execution.
            anchor.["resultCounts"] <- resultCounts.DeepClone()
            ledger.["evidenceAnchors"].AsArray().Add anchor

            for row in items ledger.["rows"] do
                let refs = BorrowBaselineLedger.strings row.["caseRefs"]

                for record in records do
                    if List.contains (field "id" record) refs then
                        let observation = BorrowBaselineLedger.collectedObservationFacts record
                        observation.["phase"] <- JsonValue.Create "provisional"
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

                        observation.["classificationArgument"] <-
                            JsonValue.Create
                                "Exact collected oracle class; actual compiler phase and Join(a) summary/publication/path proof remain open. Emitted IDs come from retained diagnostics/failure text."

                        row.["observations"].AsArray().Add observation

            for problem in BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value do
                problems.Add problem

        List.ofSeq problems

    let retainedCollection runId =
        let prefix = "roadmap/assessments/borrow-baseline-001/evidence/" + runId + "/"

        let run =
            BorrowBaselineLedger.items ((BorrowBaselineLedger.read runManifestPath).["runs"])
            |> List.find (fun run -> BorrowBaselineLedger.field "id" run = runId)

        BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath,
        BorrowBaselineLedger.read (prefix + "metadata-before.json"),
        BorrowBaselineLedger.read (prefix + "metadata-after.json"),
        BorrowBaselineLedger.read (prefix + "snapshot.json"),
        run

[<Trait("Category", "BorrowBaselineReplay")>]
type BorrowBaselineReplayConsumerTests() =
    let consume ledger before after snapshot (run: JsonNode) =
        BorrowBaselineReplay.consumeCollection
            ledger
            before
            after
            snapshot
            run.["identityBefore"]
            run.["identityAfter"]
            (BorrowBaselineLedger.field "command" run)
            run.["resultCounts"]
            (BorrowBaselineLedger.field "evidencePath" run)

    let failedObservation (ledger: JsonNode) actual =
        [ for row in BorrowBaselineLedger.items ledger.["rows"] do
              for observation in BorrowBaselineLedger.items row.["observations"] do
                  if BorrowBaselineLedger.field "oracleClass" observation = actual then
                      yield row, observation ]
        |> List.head

    let recountOpen (ledger: JsonNode) =
        let openRows =
            BorrowBaselineLedger.items ledger.["rows"]
            |> List.filter (fun row ->
                BorrowBaselineLedger.field "status" row = "open"
                && BorrowBaselineLedger.field "state" row.["applicability"] <> "non-census")

        let links =
            openRows
            |> List.collect (fun row -> BorrowBaselineLedger.strings row.["applicability"].["censusRefs"])
            |> Set.ofList

        ledger.["provisionalAccounting"].["applicableOpenSourceRows"] <- JsonValue.Create openRows.Length
        ledger.["provisionalAccounting"].["linkedOpenObligationIds"] <- JsonValue.Create links.Count

    [<Fact>]
    member _.``genuine native marker125 survives both engines snapshot replay and census projection``() =
        if OperatingSystem.IsWindows() then
            Helpers.withArtifactRoot "marker125-engines" (fun artifacts ->
                let source =
                    "// expect-verdict: accept 125\n@link(marker) module Main; export extern unsafe func Corrupt(value: Ptr[C.Void]): C.Void; struct Cell { Bytes: [u8; 1]; } func Run(in storage: Allocator): i32 fails AllocError { use owner = try Shared[Cell].Create(Cell { Bytes: [42] }); let payload = owner.Get(); unsafe \"audited native control corrupts a retired allocation through this captured provider\" { Corrupt(payload.Bytes.AsSpan().AsPointer().Reinterpret[C.Void]()); } owner.Release(); return 125; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

                let cases =
                    [ for corrupt in [ false; true ] do
                          // The runner copies a package case alone and adds its header deps from
                          // lib/, so the case declares Std.Kernel by header, not by a sibling path.
                          let root = Helpers.testArtifactRoot "marker125-case"
                          Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
                          File.WriteAllText(Path.Combine(root, "src", "main.buk"), "// deps: Std.Kernel\n" + source)

                          let kernel =
                              Path
                                  .GetRelativePath(root, Path.Combine(BorrowMatrixTools.root, "lib", "Std.Kernel"))
                                  .Replace('\\', '/')

                          File.WriteAllText(
                              Path.Combine(root, "buk.toml"),
                              "[package]\nname = \"test\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
                          )

                          let native =
                              "#include <stddef.h>\ntypedef unsigned long long U; struct Table { U kind, allocate, resize, reclaim; }; struct Control { U strong, weak, provider, context; }; _Static_assert(sizeof(struct Control)==32, \"captured Shared header\"); void Corrupt(const void* value) { struct Control* c=(struct Control*)((const unsigned char*)value-32); struct Table* t=(struct Table*)c->provider;"
                              + (if corrupt then
                                     " unsigned char* p=((void* (*)(U,U,U))t->allocate)(c->context,8,1); if(!p) return; p[0]=42; ((_Bool (*)(U,void*))t->reclaim)(c->context,p); ((volatile unsigned char*)p)[0]=7;"
                                 else
                                     " (void)t;")
                              + " }"

                          NativeSupport.compileWindowsProbe Helpers.target.Triple root native |> ignore

                          File.AppendAllText(
                              Path.Combine(root, "buk.toml"),
                              $"\n[unsafe]\nraw_ffi = \"audited\"\nraw_ffi_modules = [\"Main\"]\n[native.marker.targets.\"{Helpers.target.Triple}\"]\norder = [{{ input = \"control\" }}]\n[native.marker.targets.\"{Helpers.target.Triple}\".inputs.control]\nkind = \"object-file\"\npath = \"probe.obj\"\n"
                          )

                          let caseManifest = File.ReadAllText(Path.Combine(root, "buk.toml"))

                          // The in-test witness build names the same lib/ dependency the runner adds.
                          File.AppendAllText(
                              Path.Combine(root, "buk.toml"),
                              $"[dependencies]\nstd_kernel = {{ path = \"{kernel}\" }}\n"
                          )

                          Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) [ "Buk.Std.Kernel"; "test" ]
                          |> Helpers.get
                          |> ignore

                          let witness =
                              NativeSupport.captureLink (Path.Combine(root, "witness")) (fun () ->
                                  Service.buildWithOptionsFor
                                      (NativeSupport.oracleRequest ())
                                      { Inspect = true }
                                      "baseline"
                                      (Path.Combine(root, "buk.toml"))
                                      (Path.Combine(root, "witness")))
                              |> Helpers.get

                          Assert.Contains(" = type { i64, i64, i64, i64, ", witness.RawLlvmText.Value |> Helpers.get)

                          File.WriteAllText(
                              Path.Combine(root, "actual-layout.ll"),
                              witness.RawLlvmText.Value |> Helpers.get
                          )

                          File.WriteAllText(Path.Combine(root, "buk.toml"), caseManifest)
                          Directory.Delete(Path.Combine(root, "witness"), true)

                          yield root, corrupt ]

                let runner = BorrowMatrixTools.script "borrow-matrix.ps1"

                for name, arguments in [ "in-process", []; "cli", [ "-Bukc"; Helpers.compilerPath () ] ] do
                    let output = Path.Combine(artifacts, name)

                    let exit, log =
                        BorrowMatrixTools.pwsh
                            (TimeSpan.FromMinutes 10.)
                            ([ runner
                               "snapshot"
                               "-Path"
                               String.concat "," (cases |> List.map fst)
                               "-Output"
                               output ]
                             @ arguments)

                    Assert.Equal(0, exit)
                    File.WriteAllText(Path.Combine(artifacts, name + ".log"), log)

                    let snapshot =
                        JsonNode.Parse(File.ReadAllText(Path.Combine(output, "snapshot.json")))

                    let records = BorrowBaselineLedger.items snapshot.["cases"]
                    Assert.Equal(2, records.Length)

                    for record in records do
                        let id = BorrowBaselineLedger.field "id" record

                        let corrupt =
                            cases
                            |> List.find (fun (path, _) ->
                                Path.GetFullPath(id, BorrowMatrixTools.root) = Path.GetFullPath path)
                            |> snd

                        Assert.Equal("accepted", BorrowBaselineLedger.field "outcome" record)
                        Assert.Equal("125", record.["runExit"].ToJsonString())

                        Assert.Equal(
                            (if corrupt then "wrong-code" else "ok"),
                            BorrowBaselineLedger.field "class" record
                        )

                        let projection = BorrowBaselineLedger.collectedObservationFacts record
                        Assert.Empty(BorrowBaselineLedger.collectedObservationProblems record projection "open")

                        if corrupt then
                            Assert.Equal("failed", BorrowBaselineLedger.field "replayResult" projection)

                            for fault in [ "failure-deleted"; "class-pass"; "closed" ] do
                                let changed = projection.DeepClone()
                                let status = if fault = "closed" then "closed" else "open"

                                if fault = "failure-deleted" then
                                    changed.AsObject().Remove "nativeFailure" |> ignore

                                if fault = "class-pass" then
                                    changed.["oracleClass"] <- JsonValue.Create "ok"

                                Assert.NotEmpty(
                                    BorrowBaselineLedger.collectedObservationProblems record changed status
                                )

                            for fault in [ "marker-deleted"; "class-pass" ] do
                                let altered = snapshot.DeepClone()

                                let row =
                                    BorrowBaselineLedger.items altered.["cases"]
                                    |> List.find (fun row -> BorrowBaselineLedger.field "id" row = id)

                                if fault = "marker-deleted" then
                                    row.["failure"] <- null
                                else
                                    row.["class"] <- JsonValue.Create "ok"

                                let judged, _ = BorrowBaselineLedger.judgeSnapshot altered artifacts
                                Assert.NotEqual(0, judged)

                            Assert.NotEmpty(BorrowBaselineReplay.verdictFailures [ record ])
                        else
                            Assert.Empty(BorrowBaselineReplay.verdictFailures [ record ]))

    [<Fact>]
    member _.``actual complete fault collection enters the ledger with failed replay rows still open``() =
        Assert.Equal(
            "eaece913cdecee7a649b3a0e5456b8e990ff85a422b41888d42e1410d3ff9552",
            BorrowBaselineLedger.hash (Path.Combine(BorrowBaselineLedger.root, BorrowBaselineReplay.runManifestPath))
        )

        // The actual collection enters the ledger; its counts come from the run (BP-R234b).
        let actualLedger, actualBefore, actualAfter, actualSnapshot, actualRun =
            BorrowBaselineReplay.retainedCollection BorrowBaselineReplay.actualRun

        Assert.Empty(consume actualLedger actualBefore actualAfter actualSnapshot actualRun)
        let actualRecords = BorrowBaselineLedger.items actualSnapshot.["cases"]
        Assert.Equal(25, actualRecords.Length)

        Assert.Equal(
            actualRun.["caseResultCounts"].["failed"].GetValue<int>(),
            BorrowBaselineReplay.verdictFailures actualRecords |> List.length
        )

        Assert.Equal(
            BorrowBaselineLedger.field "replayResult" actualRun,
            BorrowBaselineReplay.replayResult actualRecords
        )

        // The fault fixture holds every failure class the consumer must keep open.
        let ledger, before, after, snapshot, run =
            BorrowBaselineReplay.retainedCollection BorrowBaselineReplay.faultRun

        Assert.Empty(consume ledger before after snapshot run)
        let records = BorrowBaselineLedger.items snapshot.["cases"]
        Assert.Equal(25, records.Length)

        Assert.Equal(
            run.["caseResultCounts"].["failed"].GetValue<int>(),
            BorrowBaselineReplay.verdictFailures records |> List.length
        )

        Assert.Equal("failed", BorrowBaselineReplay.replayResult records)

        let observations =
            [ for row in BorrowBaselineLedger.items ledger.["rows"] do
                  for observation in BorrowBaselineLedger.items row.["observations"] do
                      yield row, observation ]

        for actual in [ "wrong-code"; "internal-error"; "wrong-diagnostic" ] do
            let failures =
                observations
                |> List.filter (fun (_, observation) -> BorrowBaselineLedger.field "oracleClass" observation = actual)

            Assert.NotEmpty failures

            Assert.Equal(
                run.["caseClassCounts"].[actual].GetValue<int>(),
                failures
                |> List.map (fun (_, observation) -> BorrowBaselineLedger.field "caseId" observation)
                |> Set.ofList
                |> Set.count
            )

            for row, observation in failures do
                Assert.Equal("open", BorrowBaselineLedger.field "status" row)
                Assert.Equal("failed", BorrowBaselineLedger.field "replayResult" observation)

        // A pre-stated unsupported outcome is a passing replay, never a failure to keep open.
        let unsupported =
            observations
            |> List.filter (fun (_, observation) ->
                BorrowBaselineLedger.field "oracleClass" observation = "unsupported")

        Assert.Equal(
            run.["caseClassCounts"].["unsupported"].GetValue<int>(),
            unsupported
            |> List.map (fun (_, observation) -> BorrowBaselineLedger.field "caseId" observation)
            |> Set.ofList
            |> Set.count
        )

        for _, observation in unsupported do
            Assert.Equal("passed", BorrowBaselineLedger.field "replayResult" observation)

        // Closing a row that holds a failed observation of any failure class is refused (BP-R234b).
        // The row is one whose every failed observation (of any anchor) has this class, so the refusal is
        // this class's own and not another observation's.
        for actual in [ "wrong-code"; "internal-error"; "wrong-diagnostic" ] do
            let failedRow, _ =
                observations
                |> List.find (fun (row, observation) ->
                    BorrowBaselineLedger.field "oracleClass" observation = actual
                    && BorrowBaselineLedger.items row.["observations"]
                       |> List.forall (fun other ->
                           BorrowBaselineLedger.field "replayResult" other <> "failed"
                           || BorrowBaselineLedger.field "oracleClass" other = actual))

            failedRow.["status"] <- JsonValue.Create "adjudicated"

            Assert.Contains(
                BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value,
                fun problem -> problem.StartsWith("failed replay closure ", StringComparison.Ordinal)
            )

            failedRow.["status"] <- JsonValue.Create "open"

    [<Fact>]
    member _.``raw failed cases stay open with absent optional tags and accept programme ejection``() =
        let ledger, before, after, snapshot, run =
            BorrowBaselineReplay.retainedCollection BorrowBaselineReplay.faultRun

        Assert.Empty(consume ledger before after snapshot run)
        let row, observation = failedObservation ledger "wrong-code"
        observation.AsObject().Remove "oracleClass" |> ignore
        observation.AsObject().Remove "replayResult" |> ignore
        Assert.Empty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)
        row.["status"] <- JsonValue.Create "ejected"
        row.["partition"] <- JsonValue.Create "programme-owned"

        row.["reentry"] <-
            JsonValue.Create
                "Still open: return with owning-summary/publication/every-failure-path evidence and reviewed unsafe twins."

        recountOpen ledger
        Assert.NotEmpty(BorrowBaselineLedger.items row.["openGaps"])
        Assert.Empty(BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value)

    [<Theory>]
    [<InlineData("replay-passed", "observation raw replayResult ")>]
    [<InlineData("replay-deleted", "failed replay closure ")>]
    [<InlineData("class-swapped", "observation raw oracleClass ")>]
    [<InlineData("counts-substituted", "collection harness counts ")>]
    [<InlineData("outcome-swapped", "observation raw outcome ")>]
    [<InlineData("exit-swapped", "observation raw exitCode ")>]
    [<InlineData("diagnostics-dropped", "observation raw diagnosticIds ")>]
    [<InlineData("run-pin-deleted", "collection anchored evidence ")>]
    [<InlineData("kind-deleted", "anchor evidence kind ")>]
    [<InlineData("kind-swapped", "anchor evidence kind ")>]
    [<InlineData("bindings-deleted", "anchor evidence kind ")>]
    member _.``consumed raw evidence refuses altered facts counts and failed case closure``
        (fault: string, expected: string)
        =
        let ledger, before, after, snapshot, run =
            BorrowBaselineReplay.retainedCollection BorrowBaselineReplay.faultRun

        Assert.Empty(consume ledger before after snapshot run)

        let row, observation =
            failedObservation
                ledger
                (if fault = "diagnostics-dropped" then
                     "internal-error"
                 else
                     "wrong-code")

        let anchor =
            BorrowBaselineLedger.items ledger.["evidenceAnchors"]
            |> List.find (fun anchor ->
                BorrowBaselineLedger.field "id" anchor = BorrowBaselineLedger.field "anchorId" observation)

        let originalEvidence = BorrowBaselineLedger.field "evidenceSha256" anchor

        match fault with
        | "replay-passed" -> observation.["replayResult"] <- JsonValue.Create "passed"
        | "replay-deleted" ->
            observation.AsObject().Remove "replayResult" |> ignore
            observation.AsObject().Remove "oracleClass" |> ignore
        | "class-swapped" -> observation.["oracleClass"] <- JsonValue.Create "ok"
        | "counts-substituted" ->
            anchor.["resultCounts"] <- JsonNode.Parse("""{"attempted":1,"passed":1,"failed":0,"skipped":0}""")
        | "outcome-swapped" -> observation.["outcome"] <- JsonValue.Create "rejected"
        | "exit-swapped" -> observation.["exitCode"] <- JsonValue.Create 0
        | "diagnostics-dropped" -> observation.["diagnosticIds"] <- JsonArray()
        | "run-pin-deleted" -> anchor.AsObject().Remove "runEvidencePath" |> ignore
        | "kind-deleted"
        | "kind-swapped"
        | "bindings-deleted" ->
            if fault = "kind-swapped" then
                anchor.["evidenceKind"] <- JsonValue.Create "member-evidence"
            else
                anchor.AsObject().Remove "evidenceKind" |> ignore

            if fault = "bindings-deleted" then
                for name in [ "runId"; "runEvidencePath"; "runEvidenceSha256" ] do
                    anchor.AsObject().Remove name |> ignore

            for name in [ "oracleClass"; "replayResult" ] do
                observation.AsObject().Remove name |> ignore

        | _ -> invalidArg "fault" fault
        // The live owner must independently refuse closure, even when other gaps
        // also remain. Merely obtaining some unrelated validation error is insufficient.
        row.["status"] <- JsonValue.Create "adjudicated"
        recountOpen ledger

        let failures =
            BorrowBaselineLedger.validate ledger BorrowBaselineLedger.projection.Value

        Assert.Contains(failures, fun problem -> problem.StartsWith(expected, StringComparison.Ordinal))
        Assert.Contains(failures, fun problem -> problem.StartsWith("failed replay closure ", StringComparison.Ordinal))
        Assert.Equal(originalEvidence, BorrowBaselineLedger.field "evidenceSha256" anchor)

    [<Fact>]
    member _.``original failed harness counts are measured without entering the strict publication gate``() =
        // The fault fixture's TRX records the retaining Fact as failed (BP-R234b): the strict gate refuses it.
        let _, _, _, snapshot, run =
            BorrowBaselineReplay.retainedCollection BorrowBaselineReplay.faultRun

        let artifact =
            BorrowBaselineLedger.items run.["artifacts"]
            |> List.find (fun artifact ->
                (BorrowBaselineLedger.field "path" artifact).EndsWith("/tests.trx", StringComparison.Ordinal))

        let trx =
            Path.Combine(BorrowBaselineLedger.root, BorrowBaselineLedger.field "path" artifact)

        Assert.Equal(BorrowBaselineLedger.field "sha256" artifact, BorrowBaselineLedger.hash trx)
        let assembly = BorrowBaselineLedger.field "path" snapshot.["engineBinary"]

        match BorrowBaselineLedger.readHarnessRun trx assembly false with
        | Ok actual ->
            Assert.Equal(1, actual.["executed"].GetValue<int>())
            Assert.Equal(0, actual.["passed"].GetValue<int>())
            Assert.Equal(1, actual.["failed"].GetValue<int>())
        | Error error -> Assert.Fail error

        match BorrowBaselineLedger.readHarnessRun trx assembly true with
        | Ok _ -> Assert.Fail "failed historical TRX entered strict publication evidence"
        | Error error -> Assert.Contains("incomplete or failed", error)

        // The actual collection's TRX passed and is measured as such.
        let _, _, _, actualSnapshot, actualRun =
            BorrowBaselineReplay.retainedCollection BorrowBaselineReplay.actualRun

        let actualTrx =
            BorrowBaselineLedger.items actualRun.["artifacts"]
            |> List.find (fun artifact ->
                (BorrowBaselineLedger.field "path" artifact).EndsWith("/tests.trx", StringComparison.Ordinal))
            |> BorrowBaselineLedger.field "path"

        match
            BorrowBaselineLedger.readHarnessRun
                (Path.Combine(BorrowBaselineLedger.root, actualTrx))
                (BorrowBaselineLedger.field "path" actualSnapshot.["engineBinary"])
                true
        with
        | Ok actual ->
            Assert.Equal(actualRun.["resultCounts"].["attempted"].GetValue<int>(), actual.["executed"].GetValue<int>())
            Assert.Equal(actualRun.["resultCounts"].["passed"].GetValue<int>(), actual.["passed"].GetValue<int>())
        | Error error -> Assert.Fail error

    [<Theory>]
    [<InlineData("dropped", "collection discovery")>]
    [<InlineData("duplicated", "collection discovery")>]
    [<InlineData("altered-class", "collection canonical judge")>]
    [<InlineData("identity", "collection execution identity drift")>]
    [<InlineData("input", "collection input drift")>]
    [<InlineData("mark", "collection forbidden mark")>]
    member _.``actual collection refuses loss class drift identity drift and forbidden marks``
        (fault: string, expected: string)
        =
        let ledger, before, after, snapshot, run =
            BorrowBaselineReplay.retainedCollection BorrowBaselineReplay.actualRun

        let originalAnchors = ledger.["evidenceAnchors"].DeepClone()
        let records = snapshot.["cases"].AsArray()

        match fault with
        | "dropped" -> records.RemoveAt 0
        | "duplicated" -> records.Add(records.[0].DeepClone())
        | "altered-class" ->
            // A class the canonical judge did not assign (the actual run's first case is ok, BP-R234b).
            records.[0].["class"] <-
                JsonValue.Create(
                    if BorrowBaselineLedger.field "class" records.[0] = "ok" then
                        "wrong-code"
                    else
                        "ok"
                )
        | "identity" -> run.["identityAfter"].["compilerSha256"] <- JsonValue.Create(String.replicate 64 "0")
        | "input" -> records.[0].["inputSha256"] <- JsonValue.Create(String.replicate 64 "0")
        | "mark" ->
            records.[0].["knownFailure"] <-
                JsonNode.Parse(
                    "{\"class\":\"wrong-code\",\"id\":\"SEM174\",\"reason\":\"test-only forbidden mark injection\"}"
                )
        | _ -> invalidArg "fault" fault

        Assert.Contains(
            consume ledger before after snapshot run,
            fun problem -> problem.StartsWith(expected, StringComparison.Ordinal)
        )

        Assert.True(JsonNode.DeepEquals(originalAnchors, ledger.["evidenceAnchors"]))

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
        // faults. Collection admission and the failed replay result are independent.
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

        let census = BorrowBaselineLedger.read BorrowBaselineLedger.ledgerPath

        let problems =
            ResizeArray<string>(
                if isNull snapshot then
                    [ "snapshot owner wrote no snapshot" ]
                else
                    BorrowBaselineReplay.validateCollection
                        census
                        before
                        after
                        snapshot
                        identityBefore
                        identityAfter
                        artifacts
            )

        if exit <> 0 then
            problems.Add("snapshot owner exited " + string exit + ": " + log)

        if
            BorrowBaselineLedger.field "assemblySha256" identityBefore
            <> BorrowBaselineLedger.hash (typeof<BorrowBaselineLedgerTests>.Assembly.Location)
        then
            problems.Add "matrix engine differs from loaded test assembly"

        for record in records do
            output.WriteLine(record.ToJsonString())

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
        summary.["replayResult"] <- JsonValue.Create(BorrowBaselineReplay.replayResult records)
        summary.["collectionResult"] <- JsonValue.Create(if problems.Count = 0 then "passed" else "failed")

        summary.["stageMeaning"] <-
            JsonValue.Create
                "snapshot stage=package is the source build route; actual compiler phase is unresolved unless owning evidence establishes it"

        summary.["joinAAdjudication"] <-
            JsonValue.Create
                "suspected until actual owning-summary and every-failure-path facts adjudicate; accepted/native42 alone supplies no Committed(Eat) proof"

        BorrowBaselineReplay.write (Path.Combine(artifacts, "replay-evidence.json")) summary
        output.WriteLine(summary.ToJsonString())
        Assert.True((problems.Count = 0), String.concat "\n" problems)
        Assert.Equal(25, records.Length)
