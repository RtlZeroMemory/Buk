// What this file is:
// The BORROW-BASELINE-001 diagnostic before-image and C28 probe tests.
// What it does:
// Captures the existing CLI and service routes, checks exact files, and tests regeneration/drift.
// Why and how:
// Corpus owns source staging and grants. Capture writes private artifacts only; attributed
// recapture copies those files deliberately between harness runs, never from a comparison test.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Encodings.Web
open System.Text.Json
open System.Text.Json.Nodes
open System.Xml.Linq
open Buk.Base
open Buk.Compiler
open Xunit

[<Trait("Slice", "borrow"); Trait("Category", "BorrowBaselineContract")>]
type BorrowBaselineContractTests() =
    static let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    static let assessment =
        Path.Combine(repository, "roadmap/assessments/borrow-baseline-contracts-001")

    static let fixtures () =
        use manifest =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(assessment, "diagnostics/fixtures.json")))

        manifest.RootElement.GetProperty("cases").EnumerateArray()
        |> Seq.map (fun value ->
            [| box (value.GetProperty("id").GetString())
               box (value.GetProperty("family").GetString())
               box (value.GetProperty("path").GetString())
               box (value.GetProperty("sourceSha256").GetString()) |])
        |> Seq.toArray

    let lf (text: string) = text.Replace("\r\n", "\n")

    let compare name expected actual =
        Assert.True(String.Equals(expected, actual, StringComparison.Ordinal), $"{name}: before-image drift")

    let cli root format =
        let start =
            ProcessStartInfo(
                Helpers.compilerPath (),
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        // Each fresh fixture has an independent persistent store; the repeated run retains it.
        start.Environment["BUK_CACHE_DIR"] <- Path.Combine(root, "cache")
        start.Environment["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, "keys")

        [ "--diagnostics"
          format
          "build"
          Path.Combine(root, "buk.toml")
          "--out"
          Path.Combine(root, "out") ]
        |> List.iter start.ArgumentList.Add

        use child = Process.Start start
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()
        let output = output.GetAwaiter().GetResult()
        let error = error.GetAwaiter().GetResult()
        File.WriteAllText(Path.Combine(root, format + ".stdout.txt"), output)
        File.WriteAllText(Path.Combine(root, format + ".stderr.txt"), error)
        File.WriteAllText(Path.Combine(root, format + ".exit.txt"), string child.ExitCode)
        Assert.Equal(1, child.ExitCode)
        Assert.Equal("", output)
        lf error

    let portableJson (root: string) (text: string) =
        let value = JsonNode.Parse text

        let options =
            JsonSerializerOptions(Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping)

        let mutable portable = text

        let rec locations (node: JsonNode) =
            match node with
            | :? JsonObject as fields ->
                for field in fields |> Seq.toArray do
                    if field.Key = "path" && not (isNull field.Value) then
                        let path = field.Value.GetValue<string>()

                        Assert.True(
                            path.StartsWith(root + string Path.DirectorySeparatorChar, StringComparison.Ordinal)
                        )

                        let relative = Path.GetRelativePath(root, path).Replace('\\', '/')
                        let originalToken = "\"path\":" + JsonSerializer.Serialize(path, options)
                        let portableToken = "\"path\":" + JsonSerializer.Serialize(relative, options)
                        portable <- portable.Replace(originalToken, portableToken, StringComparison.Ordinal)
                    elif not (isNull field.Value) then
                        locations field.Value
            | :? JsonArray as values ->
                for child in values do
                    if not (isNull child) then
                        locations child
            | _ -> ()

        locations value
        portable

    let capture root family =
        let identities () =
            let hash path =
                ContentHash.ofBytes (File.ReadAllBytes path) |> ContentHash.value

            let compiler = Helpers.compilerPath ()
            let sourceCommit = Environment.GetEnvironmentVariable "BUK_BASELINE_SOURCE_COMMIT"
            let tree = Environment.GetEnvironmentVariable "BUK_BASELINE_SOURCE_TREE"

            let policy =
                match BuildRequest.ofProcess () |> BuildRequest.verification |> Helpers.get with
                | VerificationPolicy.Production -> "Production"
                | VerificationPolicy.Paranoid -> "Paranoid"
                | VerificationPolicy.Shadow ShadowRecord -> "Shadow"
                | VerificationPolicy.Shadow ShadowAssert -> "ShadowAssert"

            {| sourceCommit = sourceCommit
               tree = tree
               qualifyingSourcePin = not (String.IsNullOrWhiteSpace sourceCommit || String.IsNullOrWhiteSpace tree)
               compilerSha256 = hash (typeof<SemanticReportV1>.Assembly.Location)
               cliCompilerSha256 =
                hash (
                    Path.Combine(
                        Path.GetDirectoryName compiler,
                        Path.GetFileName(typeof<SemanticReportV1>.Assembly.Location)
                    )
                )
               cliApphostSha256 = hash compiler
               assemblySha256 = hash (Path.Combine(AppContext.BaseDirectory, "Buk.Tests.dll"))
               driverSha256 = hash (Path.Combine(repository, "tools/buk.ps1"))
               verificationPolicy = policy |}
            |> fun identity -> JsonSerializer.Serialize(identity, JsonSerializerOptions(WriteIndented = true))

        let before = identities ()
        File.WriteAllText(Path.Combine(root, "identity-before.json"), before)
        let human = cli root "human"
        File.WriteAllText(Path.Combine(root, "human.txt"), human)
        let json = cli root "json" |> portableJson root
        File.WriteAllText(Path.Combine(root, "cli.json"), json)
        use document = JsonDocument.Parse json

        Assert.Contains(
            document.RootElement.GetProperty("diagnostics").EnumerateArray(),
            fun diagnostic -> diagnostic.GetProperty("id").GetString() = family
        )

        let manifest = Path.Combine(root, "buk.toml")

        let report =
            match Service.semanticReport "check" manifest with
            | Ok report -> report
            | Error failure ->
                File.WriteAllText(
                    Path.Combine(root, "service-failure.json"),
                    Program.failureDocument (fun () -> Service.rootDiagnosticSource manifest) failure
                )

                failwith "the service route failed; its complete failure is retained privately"

        let service = Service.renderSemanticReport report |> lf |> (fun text -> text + "\n")
        File.WriteAllText(Path.Combine(root, "service.json"), service)
        Assert.Contains(report.Diagnostics, fun diagnostic -> diagnostic.Id = family)
        let after = identities ()
        File.WriteAllText(Path.Combine(root, "identity-after.json"), after)
        compare "capture image/source identities" before after
        [ "human.txt", human; "cli.json", json; "service.json", service ]

    let staged parent generation relative sourceHash =
        let path = Path.Combine(repository, relative)
        let header = Corpus.headerFile path
        Assert.Equal(sourceHash, ContentHash.ofBytes (File.ReadAllBytes header) |> ContentHash.value)
        let specification = File.ReadAllText header |> Corpus.parse |> Helpers.get
        let root = Path.Combine(parent, generation)
        Directory.CreateDirectory root |> ignore
        Corpus.writePackage root path specification |> ignore
        root

    let regenerated id family relative sourceHash =
        let parent = Helpers.testArtifactRoot ("borrow-baseline-contract-" + id)
        let firstRoot = staged parent "fresh-a" relative sourceHash
        let first = capture firstRoot family

        let second =
            staged parent "fresh-b" relative sourceHash |> fun root -> capture root family

        let retained = capture firstRoot family

        for (name, actual), (_, fresh), (_, repeated) in List.zip3 first second retained do
            compare (id + "/fresh/" + name) actual fresh
            compare (id + "/retained/" + name) actual repeated
            File.WriteAllText(Path.Combine(parent, name), actual)

        first

    // The checked route: a fresh capture compared byte for byte with the before-images in
    // `expectedDirectory` (the tracked diagnostics directory, or a drift test's mutated copy).
    let checkedRoute expectedDirectory id family relative sourceHash =
        let root = Helpers.testArtifactRoot ("borrow-baseline-compare-" + id)

        let actual =
            staged root "source" relative sourceHash |> fun staged -> capture staged family

        for name, text in actual do
            File.WriteAllText(Path.Combine(root, name), text)

            let expected =
                File.ReadAllText(Path.Combine(expectedDirectory, id + "." + name)) |> lf

            compare (id + "/" + name) expected text

    static member Cases = fixtures () :> obj array seq

    [<Theory; MemberData(nameof BorrowBaselineContractTests.Cases); Trait("Category", "BorrowBaselineCapture")>]
    member _.``explicit private capture regenerates deterministically``
        (id: string, family: string, relative: string, sourceHash: string)
        =
        regenerated id family relative sourceHash |> ignore

    [<Theory; MemberData(nameof BorrowBaselineContractTests.Cases)>]
    member _.``checked before-images preserve each complete diagnostic route``
        (id: string, family: string, relative: string, sourceHash: string)
        =
        checkedRoute (Path.Combine(assessment, "diagnostics")) id family relative sourceHash

    [<Fact>]
    member _.``diagnostic input identities include every package member``() =
        use manifest =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(assessment, "diagnostics/fixtures.json")))

        for fixture in manifest.RootElement.GetProperty("cases").EnumerateArray() do
            for input in fixture.GetProperty("inputs").EnumerateArray() do
                let path = Path.Combine(repository, input.GetProperty("path").GetString())

                Assert.Equal(
                    input.GetProperty("sha256").GetString(),
                    ContentHash.ofBytes (File.ReadAllBytes path) |> ContentHash.value
                )

    // `test -Affected` narrows an edit of any fixture input, golden or the manifest itself to
    // these tests: each path must match a test-affinity rule that selects this category.
    [<Fact>]
    member _.``every contract fixture input and golden selects the contract tests``() =
        use affinity =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "development/test-affinity.json")))

        let rules = affinity.RootElement.GetProperty("rules").EnumerateArray() |> Seq.toList

        let selects (path: string) =
            rules
            |> List.exists (fun rule ->
                RegularExpressions.Regex.IsMatch(path, rule.GetProperty("pattern").GetString())
                && (match rule.TryGetProperty "filters" with
                    | true, filters ->
                        filters.EnumerateArray()
                        |> Seq.exists (fun filter -> filter.GetString() = "Category=BorrowBaselineContract")
                    | _ -> false))

        use manifest =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(assessment, "diagnostics/fixtures.json")))

        let inputs =
            [ for fixture in manifest.RootElement.GetProperty("cases").EnumerateArray() do
                  for input in fixture.GetProperty("inputs").EnumerateArray() do
                      yield input.GetProperty("path").GetString() ]

        let assessmentFiles =
            Directory.GetFiles(assessment, "*", SearchOption.AllDirectories)
            |> Array.map (fun path -> Path.GetRelativePath(repository, path).Replace('\\', '/'))
            |> Array.toList

        Assert.NotEmpty inputs

        for path in inputs @ assessmentFiles do
            Assert.True(selects path, $"{path} selects no Category=BorrowBaselineContract affinity rule")

    [<Theory;
      InlineData("message");
      InlineData("range");
      InlineData("related");
      InlineData("notes");
      InlineData("severity");
      InlineData("order");
      InlineData("label")>]
    member _.``checked comparison rejects deliberate diagnostic drift``(field: string) =
        // One field of one before-image is mutated in a private copy of the goldens and the
        // checked route runs against that copy: it must fail on exactly that file.
        let id = if field = "label" then "sem202" else "sem354"
        let name = if field = "label" then "cli.json" else "service.json"

        let fixture = fixtures () |> Array.find (fun row -> unbox<string> row[0] = id)

        let family, relative, sourceHash =
            unbox<string> fixture[1], unbox<string> fixture[2], unbox<string> fixture[3]

        let goldens = Path.Combine(assessment, "diagnostics")
        let mutated = Helpers.testArtifactRoot ("borrow-baseline-drift-" + field)
        Directory.CreateDirectory mutated |> ignore

        for route in [ "human.txt"; "cli.json"; "service.json" ] do
            File.Copy(Path.Combine(goldens, id + "." + route), Path.Combine(mutated, id + "." + route))

        let path = Path.Combine(mutated, id + "." + name)
        let original = File.ReadAllText path |> lf

        // The golden's own serialization round-trips exactly, so the mutation is the only change.
        let serialize (options: JsonSerializerOptions) (node: JsonNode) = node.ToJsonString options + "\n"

        let options =
            [ JsonSerializerOptions(WriteIndented = true, NewLine = "\n")
              JsonSerializerOptions(Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping) ]
            |> List.find (fun options -> serialize options (JsonNode.Parse original) = original)

        let changed = JsonNode.Parse original
        let diagnostics = changed["diagnostics"].AsArray()
        let first = diagnostics[0]

        match field with
        | "message" -> first["message"] <- JsonValue.Create("deliberate drift")
        | "range" ->
            let range = first["range"]
            range["start"] <- JsonValue.Create(99999)
        | "related" -> first["related"].AsArray().Add(JsonNode.Parse("{\"start\":99999,\"length\":1}"))
        | "notes" -> first["notes"].AsArray().Add(JsonValue.Create("deliberate advice drift"))
        | "severity" -> first["severity"] <- JsonValue.Create("warning")
        | "label" ->
            let related = first["related"].AsArray()
            let note = related[0]
            note["label"] <- JsonValue.Create("deliberate label drift")
        | "order" ->
            Assert.True(diagnostics.Count > 1)
            let value = diagnostics[0]
            diagnostics.RemoveAt 0
            diagnostics.Add value
        | _ -> invalidOp "unlisted drift field"

        let text = serialize options changed
        Assert.NotEqual<string>(original, text)
        File.WriteAllText(path, text)

        let failure =
            Assert.ThrowsAny<Exception>(fun () -> checkedRoute mutated id family relative sourceHash)

        Assert.Contains(id + "/" + name + ": before-image drift", failure.Message)

    [<Theory;
      InlineData("run/borrow-baseline/get-or-insert-found.buk");
      InlineData("run/borrow-baseline/get-or-insert-missing.buk");
      InlineData("run/borrow-baseline/get-or-insert-option-join.buk");
      InlineData("fail/borrow-baseline/get-or-insert-live-view-write.buk");
      InlineData("run/borrow-baseline/conditional-reborrow-ended.buk");
      InlineData("fail/borrow-baseline/conditional-reborrow-live.buk");
      InlineData("fail/borrow-baseline/conditional-reborrow-loop-carried.buk");
      InlineData("run/borrow-baseline/conditional-reborrow-loop-ended.buk");
      InlineData("run/borrow-baseline/conditional-reborrow-disjoint.buk");
      InlineData("fail/borrow-baseline/conditional-reborrow-backedge-live.buk");
      InlineData("run/borrow-baseline/conditional-reborrow-backedge-ended.buk")>]
    member _.``C28 source probes retain today's corpus verdict``(path: string) =
        CorpusCase.run path

        let relative = "tests/corpus/" + path
        let source = File.ReadAllBytes(Path.Combine(repository, relative))
        let specification = Encoding.UTF8.GetString source |> Corpus.parse |> Helpers.get

        if specification.Mode = Corpus.Fail then
            let expected = specification.Errors |> List.exactlyOne

            let root =
                Helpers.testArtifactRoot ("borrow-baseline-probe-" + Path.GetFileNameWithoutExtension path)

            let hash = ContentHash.ofBytes source |> ContentHash.value

            staged root "source" relative hash
            |> fun package -> capture package expected.Code |> ignore

    [<Theory;
      InlineData("run/borrow-precision/constant-index-defer.buk");
      InlineData("run/edge-reclaim/aggregate-temporary-argument.buk");
      InlineData("run/edge-reclaim/aggregate-local-dropped.buk");
      InlineData("fail/memory-safety/capture-demand-defer-element-write-runtime-index.buk")>]
    member _.``truth repair native shapes execute on this provisional source``(path: string) = CorpusCase.run path

    [<Theory; InlineData("perf-products-001"); InlineData("perf-verify-001"); InlineData("perf-identity-001")>]
    member _.``historical receipt and TRX preserve authentic bytes and original counts``(owner: string) =
        use metadata =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(assessment, "evidence/historical-receipts.json")))

        let record =
            metadata.RootElement.GetProperty("receipts").EnumerateArray()
            |> Seq.find (fun receipt -> receipt.GetProperty("owner").GetString() = owner)

        let decoded =
            record.GetProperty("artifacts").EnumerateArray()
            |> Seq.map (fun artifact ->
                let path = Path.Combine(repository, artifact.GetProperty("path").GetString())
                let archive = File.ReadAllBytes path

                Assert.Equal(
                    artifact.GetProperty("archiveSha256").GetString(),
                    ContentHash.ofBytes archive |> ContentHash.value
                )

                use input = new MemoryStream(archive)
                use gzip = new GZipStream(input, CompressionMode.Decompress)
                use output = new MemoryStream()
                gzip.CopyTo output
                let bytes = output.ToArray()
                Assert.Equal(artifact.GetProperty("byteLength").GetInt64(), int64 bytes.Length)

                Assert.Equal(
                    artifact.GetProperty("sha256").GetString(),
                    ContentHash.ofBytes bytes |> ContentHash.value
                )

                artifact.GetProperty("kind").GetString(), bytes)
            |> Map.ofSeq

        use receipt = JsonDocument.Parse(Encoding.UTF8.GetString decoded["receipt"])
        Assert.Equal("passed", receipt.RootElement.GetProperty("result").GetString())

        Assert.Equal(
            record.GetProperty("tree").GetString(),
            receipt.RootElement.GetProperty("treeIdentity").GetString()
        )

        Assert.Equal(
            record.GetProperty("baseCommit").GetString(),
            receipt.RootElement.GetProperty("baseIdentity").GetString()
        )

        let steps =
            receipt.RootElement.GetProperty("results").EnumerateArray() |> Seq.toArray

        Assert.Equal(record.GetProperty("stepCount").GetInt32(), steps.Length)

        for step in steps do
            Assert.Equal("passed", step.GetProperty("result").GetString())

        let test =
            (steps |> Array.find (fun step -> step.GetProperty("step").GetString() = "tests")).GetProperty("tests")[0]

        let trxHash = ContentHash.ofBytes decoded["trx"] |> ContentHash.value
        Assert.Equal(record.GetProperty("boundTrxSha256").GetString(), trxHash)
        let boundReport = test.GetProperty("reports")[0]
        Assert.Equal(boundReport.GetProperty("sha256").GetString(), trxHash)
        use trxBytes = new MemoryStream(decoded["trx"])
        let trx = XDocument.Load trxBytes
        let ns = trx.Root.Name.Namespace
        let counters = trx.Descendants(ns + "Counters") |> Seq.exactlyOne
        let counts = record.GetProperty("resultCounts")

        for json, xml in [ "attempted", "executed"; "passed", "passed"; "failed", "failed" ] do
            Assert.Equal(counts.GetProperty(json).GetInt32(), int (counters.Attribute(XName.Get xml).Value))

        let rows = trx.Descendants(ns + "UnitTestResult") |> Seq.toArray

        for path in
            [ "run/borrow-precision/constant-index-defer.buk"
              "run/edge-reclaim/aggregate-temporary-argument.buk"
              "run/edge-reclaim/aggregate-local-dropped.buk" ] do
            let row =
                rows
                |> Array.find (fun row ->
                    row.Attribute(XName.Get "testName").Value.Contains(path, StringComparison.Ordinal))

            Assert.Equal("Passed", row.Attribute(XName.Get "outcome").Value)
