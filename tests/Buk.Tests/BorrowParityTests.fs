// What this file is:
// The source-free parity oracle of BORROW-QUALIFY-001 T5.1 (exit gate 5): its S3 sampled form and
// its negative control.
// What it does:
// `BorrowParitySampleTests` asks `borrow-matrix.ps1 parity-plan -Sample` for the sampled form of
// the named subset (every stored cross-package matrix pair, plus base-commit-seeded draws of the
// generated library cells and of the library-shaped corpus cases), checks the plan against an
// independent count of the subset's families, the spec's ceiling and the two sides of every case,
// builds every side in-process with `BorrowMatrixEngine` (the source-free side through
// `BorrowMatrixArtifact`), and fails when `parity-classify` reports a divergence.
// `BorrowParityControlTests` plans the fixture tests/fixtures/borrow-parity/source-only-fact, swaps
// the library its source-free side publishes for a variant without the source's relation fact, and
// requires the oracle to name that case as a source-free acceptance of a source rejection. The
// genuine fixture also judges its stored outcomes again through `parity-rejudge`.
// Why and how:
// borrow-matrix.ps1 stays the one owner of the subset, the plan and the judgement; this file only
// drives it, as BorrowMatrixSample does for the matrix sample. The full subset runs on demand
// (`pwsh ./tools/borrow-matrix.ps1 parity`) through the same engine and judge.
namespace Buk.Tests

open System
open System.IO
open System.Text.Json.Nodes
open Xunit
open Xunit.Abstractions

module internal BorrowParity =
    let private limit = TimeSpan.FromMinutes 45.0
    let private runner = BorrowMatrixTools.script "borrow-matrix.ps1"

    /// The spec's ceiling of the sampled form (BORROW-QUALIFY-001 T5.1), checked against the plan.
    [<Literal>]
    let SampleCeiling = 200

    let private repositoryPath (parts: string list) =
        Path.Combine(BorrowMatrixTools.root :: parts |> Array.ofList)

    /// Family 1, counted without the runner: every directory under tests/borrow-matrix holding
    /// main.buk and lib.buk.
    let storedPairs () =
        Directory.EnumerateFiles(repositoryPath [ "tests"; "borrow-matrix" ], "lib.buk", SearchOption.AllDirectories)
        |> Seq.filter (fun lib -> File.Exists(Path.Combine(Path.GetDirectoryName lib, "main.buk")))
        |> Seq.length

    /// Family 3, counted without the runner: every corpus .buk file outside a package case (a
    /// directory holding buk.toml) whose header names a non-empty deps.
    let corpusCases () =
        let corpus = repositoryPath [ "tests"; "corpus" ]

        let rec insidePackage (directory: string) =
            if Path.GetFullPath directory = Path.GetFullPath corpus then
                false
            else
                File.Exists(Path.Combine(directory, "buk.toml"))
                || insidePackage (Path.GetDirectoryName directory)

        let hasDeps (file: string) =
            File.ReadLines file
            |> Seq.map _.Trim()
            |> Seq.filter (fun line -> line <> "")
            |> Seq.takeWhile (fun line -> line.StartsWith("//", StringComparison.Ordinal))
            |> Seq.exists (fun line ->
                let text = line.TrimStart('/').Trim()

                text.StartsWith("deps:", StringComparison.Ordinal)
                && text.Substring(5).Split(',') |> Array.exists (fun dep -> dep.Trim() <> ""))

        Directory.EnumerateFiles(corpus, "*.buk", SearchOption.AllDirectories)
        |> Seq.filter (fun file -> not (insidePackage (Path.GetDirectoryName file)) && hasDeps file)
        |> Seq.length

    /// Writes a parity plan into a fresh run directory under `root`.
    let plan (root: string) (arguments: string list) =
        let run = Path.Combine(root, "run")

        let exitCode, output =
            BorrowMatrixTools.pwsh limit ([ runner; "parity-plan"; "-Output"; run ] @ arguments)

        Assert.True((exitCode = 0), $"borrow-matrix.ps1 parity-plan exited {exitCode}: {output}")
        run, output

    /// Builds every side of the plan in-process and returns the judge's exit code, its output and
    /// its parity.json.
    let buildAndJudge (run: string) =
        let planned = BorrowMatrixEngine.readPlan run
        BorrowMatrixEngine.writeEngine run
        BorrowMatrixEngine.buildPlan BorrowMatrixEngine.inProcess planned |> ignore

        let exitCode, output =
            BorrowMatrixTools.pwsh limit [ runner; "parity-classify"; "-Output"; run ]

        let path = Path.Combine(run, "parity.json")

        exitCode,
        output,
        (if File.Exists path then
             JsonNode.Parse(File.ReadAllText path)
         else
             null)

    /// Judges the stored outcomes of `run` again with the current judge (`parity-rejudge`), without
    /// building, into the new directory `report`; returns the exit code, output and parity.json.
    let rejudge (run: string) (report: string) =
        let exitCode, output =
            BorrowMatrixTools.pwsh limit [ runner; "parity-rejudge"; "-Baseline"; run; "-Output"; report ]

        let path = Path.Combine(report, "parity.json")

        exitCode,
        output,
        (if File.Exists path then
             JsonNode.Parse(File.ReadAllText path)
         else
             null)

    let readPlan (run: string) =
        JsonNode.Parse(File.ReadAllText(Path.Combine(run, "plan.json")))

    let family (plan: JsonNode) (name: string) (field: string) =
        let families = plan["families"]

        match families[name] with
        | null -> 0
        | node -> node[field].GetValue<int>()

[<Trait("Category", "BorrowParitySample")>]
[<Trait("Slice", "borrow")>]
type BorrowParitySampleTests(output: ITestOutputHelper) =
    [<Fact>]
    member _.``the sampled parity subset agrees from source and source-free``() =
        let root = Helpers.testArtifactRoot "borrow-parity-sample"
        let run, planOutput = BorrowParity.plan root [ "-Sample" ]
        output.WriteLine planOutput
        let plan = BorrowParity.readPlan run

        // The plan's subset is the spec's named subset, counted independently here.
        Assert.Equal("parity-sample", plan["plan"].GetValue<string>())
        Assert.Equal(BorrowParity.storedPairs (), BorrowParity.family plan "stored-pair" "subset")
        Assert.Equal(BorrowParity.storedPairs (), BorrowParity.family plan "stored-pair" "planned")
        Assert.Equal(BorrowParity.corpusCases (), BorrowParity.family plan "corpus" "subset")
        Assert.True(BorrowParity.family plan "library-cell" "subset" > 0)
        Assert.Equal(16, BorrowParity.family plan "library-cell" "planned")
        Assert.Equal(32, BorrowParity.family plan "corpus" "planned")
        let planned = plan["plannedCases"].GetValue<int>()
        Assert.True(planned <= BorrowParity.SampleCeiling, $"the sample holds {planned} cases")
        Assert.Equal(BorrowParity.SampleCeiling, plan["sampleCeiling"].GetValue<int>())

        // Every planned case has exactly its two sides, and the source-free side is the published
        // artifact route.
        let cases = plan["cases"].AsArray() |> Seq.toList
        Assert.Equal(2 * planned, cases.Length)

        for group in
            cases
            |> List.groupBy (fun case -> case["baseId"].GetValue<string>())
            |> List.map snd do
            let sides =
                group |> List.map (fun case -> case["side"].GetValue<string>()) |> List.sort

            Assert.Equal<string list>([ "source"; "source-free" ], sides)

            for case in group do
                if case["side"].GetValue<string>() = "source-free" then
                    Assert.Equal("published-artifact", case["kind"].GetValue<string>())
                else
                    Assert.NotEqual<string>("published-artifact", case["kind"].GetValue<string>())

        let timer = Diagnostics.Stopwatch.StartNew()
        let exitCode, judged, document = BorrowParity.buildAndJudge run
        output.WriteLine $"built {cases.Length} side(s) in {timer.Elapsed.TotalSeconds:F0} s"
        output.WriteLine judged
        Assert.True((exitCode = 0), $"borrow-matrix.ps1 parity-classify exited {exitCode}: {judged}")
        Assert.Equal(0, document["divergences"].GetValue<int>())

        // A pair whose library is rejected alike stops at its producer stage: it is counted as
        // not compared, never as an agreement (review F2).
        let notCompared = document["notCompared"].GetValue<int>()
        Assert.Equal(planned, document["agreements"].GetValue<int>() + notCompared)

        for row in document["rows"].AsArray() do
            let sourceFree = row["sourceFree"]

            if row["notCompared"].GetValue<bool>() then
                Assert.Equal("producer", sourceFree["stage"].GetValue<string>())
                Assert.Equal("rejected", sourceFree["signature"].GetValue<string>())
            else
                Assert.True(row["agree"].GetValue<bool>(), row.ToJsonString())
                Assert.Equal("consumer", sourceFree["stage"].GetValue<string>())
                Assert.True(sourceFree["sourceUnavailable"].GetValue<bool>(), row.ToJsonString())

        if Environment.GetEnvironmentVariable "BUK_KEEP_TEST_ARTIFACTS" <> "1" then
            Helpers.tryDeleteTree (DirectoryInfo root)

[<Trait("Category", "BorrowParity")>]
[<Trait("Slice", "borrow")>]
type BorrowParityControlTests(output: ITestOutputHelper) =
    [<Fact>]
    member _.``a source-only relation fact is caught as a source-free acceptance``() =
        let root = Helpers.testArtifactRoot "borrow-parity-control"

        let fixture =
            Path.Combine(BorrowMatrixTools.root, "tests", "fixtures", "borrow-parity", "source-only-fact")

        let run, planOutput = BorrowParity.plan root [ "-Path"; fixture ]
        output.WriteLine planOutput
        let plan = BorrowParity.readPlan run
        let cases = plan["cases"].AsArray() |> Seq.toList
        Assert.Equal(2, cases.Length)
        Assert.Equal(1, BorrowParity.family plan "paths" "subset")

        // The deliberately introduced source-only fact: the source-free side publishes a library
        // whose Pick result is not borrowed from its first input.
        let freeSide =
            cases |> List.find (fun case -> case["side"].GetValue<string>() = "source-free")

        let published =
            Path.Combine(freeSide["directory"].GetValue<string>(), "lib", "src", "lib.buk")

        Assert.True(File.Exists published, published)
        File.Copy(Path.Combine(fixture, "lib.source-free.buk"), published, true)

        let exitCode, judged, document = BorrowParity.buildAndJudge run
        output.WriteLine judged
        Assert.Equal(1, exitCode)
        Assert.Equal(1, document["divergences"].GetValue<int>())
        Assert.Equal(1, document["sourceFreeAccepts"].GetValue<int>())
        let row = document["rows"].AsArray() |> Seq.exactlyOne
        Assert.Equal("tests/fixtures/borrow-parity/source-only-fact", row["id"].GetValue<string>())
        Assert.Equal("source-free-accepts", row["direction"].GetValue<string>())
        let source = row["source"]
        let sourceFree = row["sourceFree"]
        Assert.Equal("rejected", source["signature"].GetValue<string>())
        Assert.Equal<string list>([ "SEM202" ], source["ids"].AsArray() |> Seq.map _.GetValue<string>() |> Seq.toList)
        Assert.Equal("accepted exit 42", sourceFree["signature"].GetValue<string>())

        if Environment.GetEnvironmentVariable "BUK_KEEP_TEST_ARTIFACTS" <> "1" then
            Helpers.tryDeleteTree (DirectoryInfo root)

    [<Fact>]
    member _.``the genuine fixture agrees from source and source-free``() =
        let root = Helpers.testArtifactRoot "borrow-parity-genuine"

        let fixture =
            Path.Combine(BorrowMatrixTools.root, "tests", "fixtures", "borrow-parity", "source-only-fact")

        let run, _ = BorrowParity.plan root [ "-Path"; fixture ]
        let exitCode, judged, document = BorrowParity.buildAndJudge run
        output.WriteLine judged
        Assert.True((exitCode = 0), judged)
        Assert.Equal(1, document["agreements"].GetValue<int>())
        Assert.Equal(0, document["notCompared"].GetValue<int>())
        let row = document["rows"].AsArray() |> Seq.exactlyOne
        let sourceFree = row["sourceFree"]
        Assert.Equal("rejected", sourceFree["signature"].GetValue<string>())
        Assert.Equal("consumer", sourceFree["stage"].GetValue<string>())
        Assert.True(sourceFree["sourceUnavailable"].GetValue<bool>())

        // The judge-only route reads the same stored outcomes through the same judge.
        let rejudgedExit, rejudged, again =
            BorrowParity.rejudge run (Path.Combine(root, "rejudged"))

        output.WriteLine rejudged
        Assert.True((rejudgedExit = 0), rejudged)
        Assert.Equal(1, again["agreements"].GetValue<int>())
        Assert.Equal(0, again["divergences"].GetValue<int>())
        Assert.False(isNull again["rejudgedFrom"])

        if Environment.GetEnvironmentVariable "BUK_KEEP_TEST_ARTIFACTS" <> "1" then
            Helpers.tryDeleteTree (DirectoryInfo root)
