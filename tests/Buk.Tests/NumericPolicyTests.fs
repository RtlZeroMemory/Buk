// What this file is:
// Numeric-policy classification and whole-package qualification tests.
// What it does:
// Checks named initializer ranges, source coverage and authenticated report inputs.
// Why and how:
// Original token ranges distinguish code inside interpolation holes from literal text;
// qualification establishes that syntactic constant ranges belong to valid source.
namespace Buk.Tests

open System
open System.IO
open System.Text
open System.Threading
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.SourceSyntax
open Xunit

[<Trait("Category", "SemanticCore"); Trait("Category", "SourceErgonomics")>]
[<Trait("Slice", "architecture")>]
type NumericPolicyTests() =
    let diagnose source =
        let tree = Helpers.parse source
        tree, NumericPolicy.diagnostics CancellationToken.None tree

    let inventory root limits =
        Loader.sourceInventoryWithPolicy CancellationToken.None limits root

    let createPackage root name sourceRoot (source: string) =
        let directory = Path.Combine(root, name)
        Directory.CreateDirectory(Path.Combine(directory, sourceRoot)) |> ignore
        let manifest = Path.Combine(directory, "buk.toml")
        File.WriteAllText(manifest, $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"{sourceRoot}\"\n")
        let sourcePath = Path.Combine(directory, sourceRoot, "main.buk")
        File.WriteAllText(sourcePath, source)
        manifest, sourcePath

    let temporaryInventory () =
        let root =
            Path.Combine(Path.GetTempPath(), "buk-numeric-policy-" + Guid.NewGuid().ToString("N"))

        Directory.CreateDirectory root |> ignore
        root

    [<Theory>]
    [<InlineData("const Answer = 42;")>]
    [<InlineData("const Answer: f32 = 1.25; const Zero: f64 = -0.0;")>]
    [<InlineData("struct Owner { const Answer = 42; }")>]
    [<InlineData("struct Owner[T] { const Answer = 42; }")>]
    [<InlineData("enum Owner { Case, const Answer = 42; }")>]
    [<InlineData("opaque Owner: i32 { const Answer = 42; }")>]
    [<InlineData("interface Owner { const Answer: i32 = 42; const Required: i32; }")>]
    [<InlineData("struct Owner {} interface Valued { const Answer: i32; } conform Owner to Valued { const Answer: i32 = 42; }")>]
    [<InlineData("func Read() { const Answer = 42; { const Next = 43; } if true { const First = 44; } else { const Second = 45; } while false { const Limit = 46; } defer { const Saved = 47; } }")>]
    [<InlineData("func Read() { let work = || { const Answer = 42; return Answer; }; }")>]
    [<InlineData("const Answer = (42); // 43\nfunc Read() { let text = \"44 {45} \\\"46\\\"\"; /* 47 */ }")>]
    member _.``numeric policy locates named values across declaration and lexical owners``(declarations: string) =
        let tree, problems = diagnose $"module Policy; {declarations}"
        Assert.Empty tree.Diagnostics
        Assert.NotEmpty tree.ConstantInitializers
        Assert.Empty problems

    [<Theory>]
    [<InlineData("func Read(): i32 { return 42; }", "42")>]
    [<InlineData("func Read() { let values = [42; 3]; }", "42,3")>]
    [<InlineData("func Read() { let value: [u8; 3] = [0; 3]; }", "3,3")>]
    [<InlineData("const Values: [u8; 3] = [0; 3];", "3")>]
    [<InlineData("@align(16) struct Cell { Value: i32; }", "16")>]
    [<InlineData("func Read() { let pair = (41,42); pair.0; }", "41,42")>]
    [<InlineData("func Read() { values[3]; Generic[42](); }", "3,42")>]
    [<InlineData("func Read(value: i32) { match value { 1 => value, 2..=4 => value, _ => value, }; }", "4")>]
    [<InlineData("func Read(): i32 { return 3 + 0003 + 12 + 0010; }", "3,0003,12,0010")>]
    [<InlineData("func Read() { let value = 0.0 + 1.0 + 2.0 + 1e-45 + 3_4.5; }", "0.0,1.0,2.0,1e-45,3_4.5")>]
    [<InlineData("func Read() { let text = $\"1.25 {2.0:.2} {42}\"; }", "2.0,42")>]
    [<InlineData("func Read() { let text = $\"{2.0:>12.3} {7:<1_0} {1.5:.2g} {3:x}\"; }", "2.0,12,3,7,1_0,1.5,3")>]
    member _.``numeric policy reports original token ranges outside initializer values``
        (declarations: string, expected: string)
        =
        let source = $"module Policy; {declarations}"
        let tree, problems = diagnose source
        Assert.Empty tree.Diagnostics

        let actual =
            problems
            |> List.map (fun problem -> source.Substring(problem.Range.Value.Start, problem.Range.Value.Length))

        Assert.Equal<string list>(expected.Split(',') |> Array.toList, actual)
        Assert.All(problems, fun problem -> Assert.Equal("STD001", problem.Id))

    [<Theory>]
    [<InlineData("const = 42; func Read(): i32 { return 43; }")>]
    [<InlineData("const Answer 42; func Read(): i32 { return 43; }")>]
    [<InlineData("const Answer = ; func Read(): i32 { return 43; }")>]
    [<InlineData("const Answer = 42 func Read(): i32 { return 43; }")>]
    member _.``numeric policy malformed constant recovery cannot exempt following code``(declarations: string) =
        let source = $"module Policy; {declarations}"
        let tree, problems = diagnose source
        Assert.NotEmpty tree.Diagnostics
        let following = source.LastIndexOf("43", StringComparison.Ordinal)
        Assert.Contains(problems, fun problem -> problem.Range.Value.Start = following)

    [<Fact>]
    member _.``a failed value if tail speculation records each initializer once``() =
        // The arm block's leading `if` is first tried as a value tail; that attempt fails
        // (a statement follows) and must leave no candidate behind for the reparse.
        let tree, _ =
            diagnose
                "module Policy; func F(flag: bool): i32 { return match flag { true => { if flag { const Width: i32 = 40; return Width + 2; } 1 }, false => 0, }; }"

        Assert.Empty tree.Diagnostics
        Assert.Equal(1, tree.ConstantInitializers.Length)

    [<Fact>]
    member _.``numeric policy merges nested initializer spans and observes cancellation``() =
        let tree, problems =
            diagnose "module Policy; const Outer = || { const Inner = 42; return 43; };"

        Assert.Empty tree.Diagnostics
        Assert.Equal(2, tree.ConstantInitializers.Length)
        Assert.Empty problems
        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()

        Assert.Throws<OperationCanceledException>(fun () -> NumericPolicy.diagnostics cancellation.Token tree |> ignore)
        |> ignore

    [<Theory>]
    [<InlineData("func Read(): i32 { return 0; }")>]
    [<InlineData("func Read(): i32 { return 1; }")>]
    [<InlineData("func Read(): i32 { return 2; }")>]
    [<InlineData("func Read(): i32 { return -1; }")>]
    [<InlineData("func Read(): i32 { return -2; }")>]
    [<InlineData("func Read(): i32 { return 00; }")>]
    [<InlineData("func Read(): i32 { return 0002; }")>]
    [<InlineData("func Read() { let values: [u8; 2] = [0; 1]; values[1]; }")>]
    [<InlineData("func Read(values: Span[u8]) { let head = values[0..2]; let tail = values[1..]; }")>]
    [<InlineData("func Read(value: i32): i32 { match value { 0 => 1, 1..=2 => 0, _ => 2, }; }")>]
    [<InlineData("@align(2) struct Cell { Value: i32; } func Read() { let pair = (0, 1); pair.1; }")>]
    member _.``numeric policy exempts integer tokens valued zero one and two everywhere``(declarations: string) =
        let tree, problems = diagnose $"module Policy; {declarations}"
        Assert.Empty tree.Diagnostics
        Assert.Empty problems

    [<Theory>]
    [<InlineData("0", true)>]
    [<InlineData("1", true)>]
    [<InlineData("2", true)>]
    [<InlineData("000", true)>]
    [<InlineData("0002", true)>]
    [<InlineData("0x2", true)>]
    [<InlineData("0x_02", false)>]
    [<InlineData("0X02", false)>]
    [<InlineData("2_", false)>]
    [<InlineData("0b10", true)>]
    [<InlineData("0b0_1", true)>]
    [<InlineData("0_0_2", true)>]
    [<InlineData("3", false)>]
    [<InlineData("0003", false)>]
    [<InlineData("10", false)>]
    [<InlineData("20", false)>]
    [<InlineData("0x3", false)>]
    [<InlineData("0b11", false)>]
    [<InlineData("1_0", false)>]
    [<InlineData("18446744073709551617", false)>]
    [<InlineData("0x", false)>]
    [<InlineData("0b2", false)>]
    [<InlineData("", false)>]
    member _.``numeric policy exemption depends on the literal value in every spelling``
        (spelling: string, exempt: bool)
        =
        Assert.Equal(exempt, NumericPolicy.isExemptIntegerSpelling spelling)

    [<Fact>]
    member _.``numeric policy reports every non exempt literal including range bounds``() =
        let source =
            "module Policy; const Limit = 64; func Read(values: Span[u8]): bool { let first = values[0..5]; let within = 1..=Limit; return 3 > 2; }"

        let tree, problems = diagnose source
        Assert.Empty tree.Diagnostics

        let reported =
            problems
            |> List.map (fun problem -> source.Substring(problem.Range.Value.Start, problem.Range.Value.Length))

        Assert.Equal<string list>([ "5"; "3" ], reported)

    [<Fact>]
    member _.``numeric policy report reader rejects the superseded v2 schema``() =
        let hash = String.replicate 64 "a"

        let json =
            sprintf
                """{"schemaVersion":"buk.numeric-policy.v2","root":"C:/policy-root","inventoryIdentity":"%s","strict":false,"compliant":true,"violations":0,"mirWork":0,"importedBytes":0,"inputs":[],"files":[],"qualifications":[],"unqualifiedSources":[]}"""
                hash

        let path = Path.Combine(temporaryInventory (), "report.json")
        File.WriteAllText(path, json)
        Assert.True(Service.readNumericPolicyReport path |> Result.isError)

    [<Fact>]
    member _.``numeric policy inventory discovers all roots targets and generated source``() =
        let root = temporaryInventory ()

        let manifest, shared =
            createPackage root "first" "code" "module First; const Answer = 42;"

        let generated =
            Path.Combine(Path.GetDirectoryName shared, "nested", "generated.buk")

        Directory.CreateDirectory(Path.GetDirectoryName generated) |> ignore
        File.WriteAllText(generated, "module Generated; const Answer = 43;")
        File.WriteAllText(Path.Combine(root, ".gitignore"), "**/generated.buk\n")

        File.AppendAllText(
            manifest,
            "[source.targets.\"x86_64-pc-windows-msvc\"]\npaths = [\"code/main.buk\"]\n[source.targets.\"x86_64-unknown-linux-gnu\"]\npaths = [\"code/main.buk\"]\n"
        )

        let before = inventory root QueryLimits.defaults |> Helpers.get
        Assert.Equal(2, before.Sources.Length)
        Assert.Equal(2, before.Packages.Head.Manifest.TargetSources.Length)
        Assert.Contains(before.Sources, fun (path, _) -> path = generated)

        let _, added =
            createPackage root "disconnected" "src" "module Added; const Answer = 44;"

        let after = inventory root QueryLimits.defaults |> Helpers.get
        Assert.Equal(2, after.Packages.Length)
        Assert.Equal(3, after.Sources.Length)
        Assert.Contains(after.Sources, fun (path, _) -> path = added)
        Assert.NotEqual(before.Identity, after.Identity)
        let renamed = Path.Combine(Path.GetDirectoryName generated, "renamed.buk")
        File.Move(generated, renamed)
        Assert.NotEqual(after.Identity, (inventory root QueryLimits.defaults |> Helpers.get).Identity)

    [<Theory>]
    [<InlineData("[source.targets.\"x86_64-unknown-linux-gnu\"]\n", "PRJ005")>]
    [<InlineData("[source.targets.\"x86_64-unknown-linux-gnu\"x\npaths = [\"src/main.buk\"]\n", "PRJ003")>]
    [<InlineData("[source.targets.\"x86_64-unknown-linux-gnu\"]\npaths = [\"src/missing.buk\"]\n", "PRJ012")>]
    [<InlineData("[source.targets.\"x86_64-unknown-linux-gnu\"]\npaths = [\"../outside.buk\"]\n", "PRJ011")>]
    [<InlineData("[native.api..]\n", "PRJ002")>]
    [<InlineData("[native.api.targets.\"x86_64-unknown-linux-gnu\".inputs.bad.extra]\n", "PRJ002")>]
    [<InlineData("[native.api.targets.\"x86_64-unknown-linux-gnu\"]\n", "PRJ005")>]
    [<InlineData("[native.api.targets.\"x86_64-unknown-linux-gnu\"]\norder = []\n[native.api.targets.\"x86_64-unknown-linux-gnu\".inputs.empty]\n",
                 "PRJ002")>]
    member _.``numeric policy inventory rejects invalid inactive target declarations``
        (suffix: string, expected: string)
        =
        let root = temporaryInventory ()

        let manifest, _ =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        File.AppendAllText(manifest, suffix)

        match inventory root QueryLimits.defaults with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = expected)
        | Ok _ -> failwith "invalid inactive source declaration disappeared from inventory"

    [<Theory>]
    [<InlineData("headers", "[[]]")>]
    [<InlineData("headers", "[\"first\" \"second\"]")>]
    [<InlineData("order", "[{ unsupported = \"x\" }]")>]
    [<InlineData("order", "[{ group = [0] }]")>]
    [<InlineData("order", "{ input = \"system\" }")>]
    [<InlineData("runtime", "[[]]")>]
    [<InlineData("runtime", "[{ id = \"x\" path = \"x\", destination = \"x\", loader = \"x\" }]")>]
    member _.``numeric policy rejects complete malformed native values through the manifest owner``
        (field: string, value: string)
        =
        let root = temporaryInventory ()

        let manifest, _ =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        File.AppendAllText(manifest, "[native.api]\n")

        if field = "headers" then
            File.AppendAllText(manifest, $"headers = {value}\n")

        for target in Target.admittedTargets do
            File.AppendAllText(manifest, $"[native.api.targets.\"{target.Triple}\"]\n")
            let order = if field = "order" then value else "[]"
            File.AppendAllText(manifest, $"order = {order}\n")

            if field = "runtime" then
                File.AppendAllText(manifest, $"runtime = {value}\n")

        match inventory root QueryLimits.defaults with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ003")
        | Ok _ -> failwith "malformed native value disappeared from inventory"

        match Service.numericPolicy root true with
        | Error(Helpers.Diagnosed problems) -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ003")
        | result -> failwithf "malformed native value reached qualification: %A" result

    [<Fact>]
    member _.``numeric policy inventory preserves native order groups repetitions and trailing commas``() =
        let root = temporaryInventory ()

        let manifest, _ =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        File.AppendAllText(
            manifest,
            "[native.api]\nheaders = []\n[native.api.targets.\"x86_64-unknown-linux-gnu\"]\norder = [{ input = \"first\" }, { group = [\"first\", \"second\",] }, { whole_archive = \"second\" }, { input = \"first\" },]\n[native.api.targets.\"x86_64-unknown-linux-gnu\".inputs.first]\nkind = \"static-archive\"\npath = \"first.a\"\n[native.api.targets.\"x86_64-unknown-linux-gnu\".inputs.second]\nkind = \"static-archive\"\npath = \"second.a\"\n"
        )

        let found = inventory root QueryLimits.defaults |> Helpers.get

        Assert.Equal<ManifestNativeOrder list>(
            [ ManifestInput "first"
              ManifestGroup [ "first"; "second" ]
              ManifestWholeArchive "second"
              ManifestInput "first" ],
            found.Packages.Head.Manifest.NativeDependencies.Head.Targets.Head.Order
        )

    [<Theory; InlineData("src"); InlineData("code")>]
    member _.``numeric policy inventory rejects orphan production source and invalid UTF8``(orphanRoot: string) =
        let root = temporaryInventory ()

        let _, source =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        let orphan = Path.Combine(root, "orphan", orphanRoot, "orphan.buk")
        Directory.CreateDirectory(Path.GetDirectoryName orphan) |> ignore
        File.WriteAllText(orphan, "module Orphan;")

        match inventory root QueryLimits.defaults with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Message.Contains("no manifest owner"))
        | Ok _ -> failwith "orphan production source was omitted"

        File.Delete orphan
        File.WriteAllBytes(source, [| 0xffuy |])

        match inventory root QueryLimits.defaults with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ013")
        | Ok _ -> failwith "invalid source encoding was admitted"

    [<Fact>]
    member _.``numeric policy inventory rejects conflicting nested package owners``() =
        let root = temporaryInventory ()
        let manifest, _ = createPackage root "parent" "." "module Parent;"

        createPackage (Path.GetDirectoryName manifest) "child" "src" "module Child;"
        |> ignore

        match inventory root QueryLimits.defaults with
        | Error problems ->
            Assert.Contains(problems, fun problem -> problem.Message.Contains("multiple manifest owners"))
        | Ok _ -> failwith "nested package source acquired conflicting owners"

    [<Fact>]
    member _.``numeric policy inventory bounds files bytes depth and cancellation``() =
        let root = temporaryInventory ()
        let manifest, source = createPackage root "library" "src" "module Library;"
        let sourceBytes = File.ReadAllBytes(source).Length
        let manifestBytes = File.ReadAllBytes(manifest).Length

        let exact =
            { QueryLimits.defaults with
                MaxPackages = 1
                MaxSourceEntries = 5
                MaxSourceDepth = 3
                MaxSourceBytes = sourceBytes
                MaxTotalSourceBytes = sourceBytes
                MaxManifestBytes = manifestBytes }

        inventory root exact |> Helpers.get |> ignore

        for limits, expected in
            [ { exact with MaxPackages = 0 }, "packages"
              { exact with MaxSourceEntries = 4 }, "source-entries"
              { exact with MaxSourceDepth = 2 }, "source-depth"
              { exact with
                  MaxSourceBytes = sourceBytes - 1 },
              "source-bytes"
              { exact with
                  MaxTotalSourceBytes = sourceBytes - 1 },
              "total-source-bytes"
              { exact with
                  MaxManifestBytes = manifestBytes - 1 },
              "manifest-bytes" ] do
            match inventory root limits with
            | Error problems ->
                Assert.Contains(
                    problems,
                    fun problem ->
                        match problem.Kind with
                        | Capacity capacity -> capacity.Limit = expected
                        | _ -> false
                )
            | Ok _ -> failwithf "inventory ignored %s" expected

        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()

        match Loader.sourceInventoryWithPolicy cancellation.Token exact root with
        | Error problems -> Assert.Contains(problems, fun problem -> problem.Kind = Cancelled)
        | Ok _ -> failwith "cancelled inventory succeeded"

    [<Fact>]
    member _.``numeric policy inventory rejects a reparse source directory``() =
        let root = temporaryInventory ()
        let _, source = createPackage root "library" "src" "module Library;"
        let target = temporaryInventory ()
        let link = Path.Combine(Path.GetDirectoryName source, "linked")

        try
            Directory.CreateSymbolicLink(link, target) |> ignore
        with
        | :? IOException
        | :? UnauthorizedAccessException when OperatingSystem.IsWindows() ->
            let start =
                Diagnostics.ProcessStartInfo("cmd.exe", UseShellExecute = false, CreateNoWindow = true)

            [ "/d"; "/c"; "mklink"; "/J"; link; target ] |> List.iter start.ArgumentList.Add
            use child = Diagnostics.Process.Start start
            child.WaitForExit()
            Assert.Equal(0, child.ExitCode)

        try
            match inventory root QueryLimits.defaults with
            | Error problems -> Assert.Contains(problems, fun problem -> problem.Id = "PRJ011")
            | Ok _ -> failwith "reparse production directory was followed"
        finally
            Directory.Delete link

    [<Fact>]
    member _.``numeric policy qualifies real imported library constants for both targets without Main``() =
        let root = temporaryInventory ()

        createPackage
            root
            "numbers"
            "src"
            "module Numbers; export const Answer: i32 = 42; export const Fraction: f32 = 1.5; export const SignedZero: f64 = -0.0;"
        |> ignore

        let manifest, source =
            createPackage
                root
                "consumer"
                "src"
                "module Consumer; import Numbers.{Answer}; export func Read(): i32 { return Answer; }"

        File.AppendAllText(manifest, "[dependencies]\nnumbers = { path = \"../numbers\" }\n")
        let report = Service.numericPolicy root true |> Helpers.get
        Assert.True(report.Compliant, sprintf "%A" report.Qualifications)
        Assert.Equal(0, report.Violations)
        Assert.Equal(4, report.Qualifications.Length)
        Assert.Empty report.UnqualifiedSources
        Assert.All(report.Qualifications, fun value -> Assert.True value.Passed)

        Assert.Contains(
            report.Inputs,
            fun value ->
                value.Path = source
                && value.Sha256 = (File.ReadAllBytes source |> ContentHash.ofBytes |> ContentHash.value)
        )

    // MW1: the package table partitions mirWork by compiled (package, target). A dependency
    // is compiled once per target (own) and replayed into each dependent's qualification.
    [<Fact>]
    member _.``numeric policy package table sums to mirWork with own work counted once``() =
        let root = temporaryInventory ()

        createPackage root "numbers" "src" "module Numbers; export const Answer: i32 = 42;"
        |> ignore

        let manifest, _ =
            createPackage
                root
                "consumer"
                "src"
                "module Consumer; import Numbers.{Answer}; export func Read(): i32 { return Answer; }"

        File.AppendAllText(manifest, "[dependencies]\nnumbers = { path = \"../numbers\" }\n")
        let report = Service.numericPolicy root true |> Helpers.get
        Assert.True(report.Compliant, sprintf "%A" report.Qualifications)
        Assert.True(report.MirWork > 0L)

        let targets =
            report.Qualifications |> List.map _.Target |> List.distinct |> List.sort

        Assert.Equal(2, targets.Length)

        Assert.Equal<(string * string) list>(
            [ for package in [ "consumer"; "numbers" ] do
                  for target in targets -> package, target ],
            report.Packages |> List.map (fun row -> row.Package, row.Target)
        )

        Assert.Equal(report.MirWork, report.Packages |> List.sumBy (fun row -> row.OwnMirWork + row.ReplayedMirWork))
        Assert.Equal(report.DistinctMirWork, report.Packages |> List.sumBy _.OwnMirWork)
        Assert.All(report.Packages, fun row -> Assert.True(row.OwnMirWork > 0L, sprintf "%A" row))

        for row in report.Packages do
            if row.Package = "numbers" then
                // Its own qualification compiles it; the consumer's replays the retained trace.
                Assert.Equal(2L, row.Charges)
                Assert.Equal(row.OwnMirWork, row.ReplayedMirWork)
            else
                Assert.Equal(1L, row.Charges)
                Assert.Equal(0L, row.ReplayedMirWork)

    // R31: the report is a function of its inputs, not of what the process compiled before. A
    // second run in the same process over the same packages compiles them again in its own
    // memo and reports the same own, replayed and distinct work.
    [<Fact>]
    member _.``numeric policy reports equal own and distinct work when run twice in one process``() =
        let root = temporaryInventory ()

        createPackage root "numbers" "src" "module Numbers; export const Answer: i32 = 41;"
        |> ignore

        let manifest, _ =
            createPackage
                root
                "consumer"
                "src"
                "module Consumer; import Numbers.{Answer}; export func Read(): i32 { return Answer + 1; }"

        File.AppendAllText(manifest, "[dependencies]\nnumbers = { path = \"../numbers\" }\n")
        let first = Service.numericPolicy root true |> Helpers.get
        let second = Service.numericPolicy root true |> Helpers.get
        Assert.True(first.DistinctMirWork > 0L)
        Assert.All(second.Packages, fun row -> Assert.True(row.OwnMirWork > 0L, sprintf "%A" row))
        Assert.Equal<NumericPolicyPackageV1 list>(first.Packages, second.Packages)
        Assert.Equal(first.DistinctMirWork, second.DistinctMirWork)
        Assert.Equal(first.MirWork, second.MirWork)
        Assert.Equal(first, second)

    [<Theory>]
    [<InlineData("own")>]
    [<InlineData("distinct")>]
    [<InlineData("duplicate")>]
    [<InlineData("charges")>]
    member _.``numeric policy report reader rejects a package table that does not partition mirWork``(change: string) =
        let root = temporaryInventory ()

        createPackage root "library" "src" "module Library; const Answer = 42;"
        |> ignore

        let report = Service.numericPolicy root true |> Helpers.get
        let output = Path.Combine(temporaryInventory (), "report.json")
        Service.writeNumericPolicyReport output report |> Helpers.get |> ignore
        Service.readNumericPolicyReport output |> Helpers.get |> ignore
        let node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText output)
        let packages = node["packages"].AsArray()
        let first = packages[0]

        match change with
        | "own" ->
            first["ownMirWork"] <- System.Text.Json.Nodes.JsonValue.Create(first["ownMirWork"].GetValue<int64>() + 1L)
        | "distinct" ->
            node["distinctMirWork"] <-
                System.Text.Json.Nodes.JsonValue.Create(node["distinctMirWork"].GetValue<int64>() + 1L)
        | "duplicate" ->
            // Sums still hold; only the repeated (package, target) key is wrong.
            let copy = first.DeepClone()
            copy["ownMirWork"] <- System.Text.Json.Nodes.JsonValue.Create(0L)
            copy["replayedMirWork"] <- System.Text.Json.Nodes.JsonValue.Create(0L)
            packages.Add copy
        | _ -> first["charges"] <- System.Text.Json.Nodes.JsonValue.Create(0L)

        File.WriteAllText(output, node.ToJsonString())
        Assert.True(Service.readNumericPolicyReport output |> Result.isError)

    [<Fact>]
    member _.``numeric policy qualifies canonical usize range Start zero end to end``() =
        let root = temporaryInventory ()
        let packageRoot = Path.Combine(root, "Std.Kernel")
        let manifest = Path.Combine(packageRoot, "buk.toml")
        Helpers.copyStdPackage "Std.Kernel" packageRoot

        for target in Target.admittedTargets do
            Service.grantResolvedAuthorityForTarget target.Triple manifest [ "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

        let report = Service.numericPolicy root true |> Helpers.get

        Assert.True(report.Compliant, sprintf "%A" report)
        Assert.Equal(0, report.Violations)
        Assert.Empty report.UnqualifiedSources

        Assert.All(
            report.Qualifications,
            fun qualification -> Assert.True(qualification.Passed, sprintf "%A" qualification)
        )

    [<Theory>]
    [<InlineData("const Byte: u8 = 255 + 1;", "SEM323")>]
    [<InlineData("const First = Second; const Second = First;", "SEM325")>]
    [<InlineData("func Runtime(): bool { return true; } const Value = Runtime();", "SEM322")>]
    [<InlineData("func Read(runtime: i32): i32 { const Value = runtime; return Value; }", "SEM322")>]
    member _.``numeric policy rejects zero debt when ordinary constant evaluation fails``
        (declarations: string, expected: string)
        =
        let root = temporaryInventory ()
        createPackage root "library" "src" $"module Library; {declarations}" |> ignore
        let report = Service.numericPolicy root true |> Helpers.get
        Assert.Equal(0, report.Violations)
        Assert.False report.Compliant

        Assert.All(
            report.Qualifications,
            fun value ->
                Assert.False value.Passed
                Assert.Equal(Some "diagnostics", value.FailureKind)
                Assert.Contains(value.Diagnostics, fun problem -> problem.Id = expected)
        )

    [<Theory>]
    [<InlineData("const Value: bool = 1;")>]
    [<InlineData("const Value = 1.5 + 2.0;")>]
    [<InlineData("const Value = [1, 2];")>]
    [<InlineData("const Value = 0xfg;")>]
    [<InlineData("const Value = $\"123\";")>]
    [<InlineData("func Runtime(value: i32): bool { return true; } const Value = false and Runtime(true);")>]
    [<InlineData("func Incomplete(")>]
    member _.``numeric policy cannot clear malformed unsupported or ill typed source``(declarations: string) =
        let root = temporaryInventory ()
        createPackage root "library" "src" $"module Library; {declarations}" |> ignore
        let report = Service.numericPolicy root true |> Helpers.get
        Assert.False report.Compliant

        Assert.All(
            report.Qualifications,
            fun value ->
                Assert.False value.Passed
                Assert.Equal(Some "diagnostics", value.FailureKind)
                Assert.NotEmpty value.Diagnostics
        )

    [<Fact>]
    member _.``numeric policy preserves ordinary typed short circuit``() =
        let root = temporaryInventory ()

        createPackage
            root
            "library"
            "src"
            "module Library; func Runtime(): bool { return true; } export const Value = false and Runtime();"
        |> ignore

        let report = Service.numericPolicy root true |> Helpers.get
        Assert.True(report.Compliant, sprintf "%A" report.Qualifications)
        Assert.Equal(0, report.Violations)

    [<Fact>]
    member _.``numeric policy retains failed target and unselected source coverage``() =
        let root = temporaryInventory ()

        let manifest, source =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        let rejected = Path.Combine(Path.GetDirectoryName source, "linux.buk")
        let unselected = Path.Combine(Path.GetDirectoryName source, "generated.buk")
        File.WriteAllText(rejected, "module Library; const Answer: bool = 42;")
        File.WriteAllText(unselected, "module Generated;")

        File.AppendAllText(
            manifest,
            "[source.targets.\"x86_64-pc-windows-msvc\"]\npaths = [\"src/main.buk\"]\n[source.targets.\"x86_64-unknown-linux-gnu\"]\npaths = [\"src/linux.buk\"]\n[source.targets.\"aarch64-apple-darwin\"]\npaths = [\"src/generated.buk\"]\n"
        )

        // generated.buk belongs only to a target that is not admitted, so no qualification covers it.
        let report = Service.numericPolicy root true |> Helpers.get
        Assert.Equal(0, report.Violations)
        Assert.False report.Compliant
        Assert.Contains(unselected, report.UnqualifiedSources)
        Assert.Contains(report.Qualifications, fun value -> value.Target = "x86_64-pc-windows-msvc" && value.Passed)

        Assert.Contains(
            report.Qualifications,
            fun value -> value.Target = "x86_64-unknown-linux-gnu" && not value.Passed
        )

    [<Fact>]
    member _.``numeric policy report mode retains literal debt and strict failure``() =
        let root = temporaryInventory ()

        createPackage root "library" "src" "module Library; export func Read(): i32 { return 42; }"
        |> ignore

        let report = Service.numericPolicy root false |> Helpers.get
        Assert.False report.Strict
        Assert.False report.Compliant
        Assert.Equal(1, report.Violations)
        Assert.All(report.Qualifications, fun value -> Assert.True(value.Passed, sprintf "%A" value))

    [<Fact>]
    member _.``numeric policy preserves request capacity and cancellation outcomes``() =
        let root = temporaryInventory ()

        createPackage
            root
            "library"
            "src"
            "module Library; const Answer = 42; export func Read(): i32 { return Answer; }"
        |> ignore

        for limits, expected in
            [ { QueryLimits.defaults with
                  MaxMirWork = 0 },
              "mir-work"
              { QueryLimits.defaults with
                  MaxImportedBytes = 0 },
              "imported-bytes"
              { QueryLimits.defaults with
                  MaxLoadDepth = 0 },
              "load-depth"
              { QueryLimits.defaults with
                  MaxSyntaxCharacters = 0 },
              "syntax-characters" ] do
            match Service.numericPolicyWithPolicy CancellationToken.None limits root true with
            | Error(CompilationCapacity capacity) -> Assert.Equal(expected, capacity.Limit)
            | result -> failwithf "numeric qualification ignored %s capacity: %A" expected result

        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()

        match Service.numericPolicyWithPolicy cancellation.Token QueryLimits.defaults root true with
        | Error CompilationCancelled -> ()
        | result -> failwithf "numeric qualification lost cancellation: %A" result

    [<Fact>]
    member _.``numeric policy uses independent explicit target authority and rejects stale grants``() =
        let root = temporaryInventory ()

        let manifest, source =
            createPackage
                root
                "authority"
                "src"
                "module Authority; export trusted func Boundary(value: i32): i32 { return value; }"

        let before = Service.numericPolicy root true |> Helpers.get
        Assert.False before.Compliant

        let paths =
            Target.admittedTargets
            |> List.map (fun target ->
                Service.grantResolvedAuthorityForTarget target.Triple manifest [ "authority" ]
                |> Helpers.get)

        Assert.Equal(2, paths |> List.distinct |> List.length)
        let after = Service.numericPolicy root true |> Helpers.get
        Assert.True(after.Compliant, sprintf "%A" after.Qualifications)
        File.AppendAllText(source, "\n// changed source identity")
        let stale = Service.numericPolicy root true |> Helpers.get
        Assert.False stale.Compliant
        Assert.All(stale.Qualifications, fun value -> Assert.False value.Passed)

    [<Fact>]
    member _.``library work accounting preserves missing published artifact diagnostics``() =
        let missing = Path.Combine(temporaryInventory (), "missing.bki")
        let source = Encoding.UTF8.GetBytes "module Consumer;"

        let result =
            Service.compilePublishedSourceFree
                (Target.admittedHost () |> Helpers.get)
                (SourceFileId.create 1)
                source
                [ Buk.Semantics.StableKey.create "missing" |> Helpers.get, missing, false ]

        match result with
        | Error(ConsumerVerification message) -> Assert.Contains("BKI126", message)
        | result -> failwithf "missing bundle lost its artifact failure: %A" result

    [<Fact>]
    member _.``numeric policy accumulates exact MIR and imported byte budgets across targets``() =
        let root = temporaryInventory ()

        createPackage
            root
            "library"
            "src"
            "module Library; const Answer = 42; export func Read(): i32 { return Answer; }"
        |> ignore

        let report = Service.numericPolicy root true |> Helpers.get
        Assert.True report.Compliant
        Assert.True(report.MirWork > 0L)
        Assert.True(report.ImportedBytes > 0L)

        let exact =
            { QueryLimits.defaults with
                MaxMirWork = int report.MirWork
                MaxImportedBytes = int report.ImportedBytes }

        Assert.True(
            (Service.numericPolicyWithPolicy CancellationToken.None exact root true
             |> Helpers.get)
                .Compliant
        )

        for limits, expected in
            [ { exact with
                  MaxMirWork = exact.MaxMirWork - 1 },
              "mir-work"
              { exact with
                  MaxImportedBytes = exact.MaxImportedBytes - 1 },
              "imported-bytes" ] do
            match Service.numericPolicyWithPolicy CancellationToken.None limits root true with
            | Error(CompilationCapacity capacity) -> Assert.Equal(expected, capacity.Limit)
            | result -> failwithf "aggregate %s work was reset: %A" expected result

    [<Fact>]
    member _.``numeric policy report round trips and rejects changed source membership and bytes``() =
        let root = temporaryInventory ()

        let _, source =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        let report = Service.numericPolicy root true |> Helpers.get
        let output = Path.Combine(temporaryInventory (), "report.json")
        Service.writeNumericPolicyReport output report |> Helpers.get |> ignore
        let saved = Service.readNumericPolicyReport output |> Helpers.get
        Assert.Equal<NumericPolicyReportV1>(report, saved)
        Service.verifyNumericPolicyInputs root saved |> Helpers.get |> ignore
        let generated = Path.Combine(Path.GetDirectoryName source, "generated.buk")
        File.WriteAllText(generated, "module Generated;")
        Assert.True(Service.verifyNumericPolicyInputs root saved |> Result.isError)
        File.Delete generated
        Service.verifyNumericPolicyInputs root saved |> Helpers.get |> ignore
        File.Move(source, generated)
        Assert.True(Service.verifyNumericPolicyInputs root saved |> Result.isError)
        File.Move(generated, source)
        File.AppendAllText(source, "\n// changed bytes")
        Assert.True(Service.verifyNumericPolicyInputs root saved |> Result.isError)
        File.Delete source
        Assert.True(Service.verifyNumericPolicyInputs root saved |> Result.isError)

    [<Fact>]
    member _.``numeric policy input verification covers absent added changed and removed authority receipts``() =
        let root = temporaryInventory ()

        let _, source =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        let original = Service.numericPolicy root true |> Helpers.get

        let paths =
            original.Qualifications
            |> List.collect _.AuthorityInputs
            |> List.map _.Path
            |> List.distinct

        Assert.Contains(source + ".receipt.json", paths)

        for path in paths do
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, "{}")
            Assert.True(Service.verifyNumericPolicyInputs root original |> Result.isError)
            let present = Service.numericPolicy root true |> Helpers.get
            Service.verifyNumericPolicyInputs root present |> Helpers.get |> ignore
            File.AppendAllText(path, " ")
            Assert.True(Service.verifyNumericPolicyInputs root present |> Result.isError)
            File.Delete path
            Assert.True(Service.verifyNumericPolicyInputs root present |> Result.isError)
            Service.verifyNumericPolicyInputs root original |> Helpers.get |> ignore

    [<Theory>]
    [<InlineData("null")>]
    [<InlineData("{}")>]
    [<InlineData("{\"schemaVersion\":\"buk.numeric-policy.v1\",\"schemaVersion\":\"duplicate\"}")>]
    [<InlineData("not json")>]
    member _.``numeric policy report reader rejects malformed and incomplete artifacts``(text: string) =
        let path = Path.Combine(temporaryInventory (), "report.json")
        File.WriteAllText(path, text)
        Assert.True(Service.readNumericPolicyReport path |> Result.isError)

    [<Fact>]
    member _.``numeric policy compiler command records report debt and fails strict mode``() =
        let root = temporaryInventory ()

        createPackage root "library" "src" "module Library; export func Read(): i32 { return 42; }"
        |> ignore

        let output = Path.Combine(temporaryInventory (), "report.json")
        Assert.Equal(0, Program.main [| "numeric-policy"; root; "--out"; output |])
        Assert.False((Service.readNumericPolicyReport output |> Helpers.get).Compliant)
        Assert.Equal(1, Program.main [| "numeric-policy"; root; "--out"; output; "--strict" |])
        Assert.True((Service.readNumericPolicyReport output |> Helpers.get).Strict)
        Assert.Equal(0, Program.main [| "numeric-policy"; "verify-inputs"; root; output |])

    [<Fact>]
    member _.``numeric policy rejects a grant copied across target filenames``() =
        let root = temporaryInventory ()

        let manifest, _ =
            createPackage
                root
                "authority"
                "src"
                "module Authority; export trusted func Boundary(value: i32): i32 { return value; }"

        let paths =
            Target.admittedTargets
            |> List.map (fun target ->
                Service.grantResolvedAuthorityForTarget target.Triple manifest [ "authority" ]
                |> Helpers.get)

        File.Copy(paths[0], paths[1], true)
        let report = Service.numericPolicy root true |> Helpers.get
        Assert.False report.Compliant
        Assert.True report.Qualifications[0].Passed
        Assert.False report.Qualifications[1].Passed

    [<Theory>]
    [<InlineData("files")>]
    [<InlineData("inputs")>]
    [<InlineData("unqualifiedSources")>]
    [<InlineData("qualifications")>]
    [<InlineData("diagnostics")>]
    [<InlineData("loadInputs")>]
    [<InlineData("root")>]
    [<InlineData("negative")>]
    member _.``numeric policy report rejects explicit null members and negative counters``(field: string) =
        let root = temporaryInventory ()

        createPackage root "library" "src" "module Library; const Answer = 42;"
        |> ignore

        let report = Service.numericPolicy root true |> Helpers.get
        let output = Path.Combine(temporaryInventory (), "report.json")
        Service.writeNumericPolicyReport output report |> Helpers.get |> ignore
        let node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText output)

        match field with
        | "diagnostics"
        | "loadInputs" ->
            let qualifications = node["qualifications"].AsArray()
            let qualification = qualifications[0]
            qualification[field] <- null
        | "negative" -> node["mirWork"] <- System.Text.Json.Nodes.JsonValue.Create(-1L)
        | field -> node[field] <- null

        File.WriteAllText(output, node.ToJsonString())
        Assert.True(Service.readNumericPolicyReport output |> Result.isError)

    [<Fact>]
    member _.``numeric policy report output cannot replace audited inputs or add source membership``() =
        let root = temporaryInventory ()

        let manifest, source =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        let report = Service.numericPolicy root true |> Helpers.get
        let originalSource = File.ReadAllBytes source
        let originalManifest = File.ReadAllBytes manifest

        for path in
            [ source
              manifest
              source + ".receipt.json"
              Path.Combine(Path.GetDirectoryName source, "generated.buk") ] do
            Assert.True(Service.writeNumericPolicyReport path report |> Result.isError)

        Assert.Equal<byte>(originalSource, File.ReadAllBytes source)
        Assert.Equal<byte>(originalManifest, File.ReadAllBytes manifest)

        let driveReport =
            { report with
                Root = Path.GetPathRoot root }

        let outsidePackage = Path.Combine(temporaryInventory (), "drive-report.json")
        Assert.True(Service.writeNumericPolicyReport outsidePackage driveReport |> Result.isError)
        Assert.False(File.Exists outsidePackage)
        Service.verifyNumericPolicyInputs root report |> Helpers.get |> ignore

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``numeric policy output preserves external dependency source and manifest``(strict: bool) =
        let root = temporaryInventory ()
        let audit = Path.Combine(root, "audit")

        let manifest, _ =
            createPackage
                audit
                "consumer"
                "src"
                "module Consumer; import Outside.{Answer}; export func Read(): i32 { return Answer; }"

        let outsideManifest, outsideSource =
            createPackage root "outside" "src" "module Outside; export const Answer = 42;"

        File.AppendAllText(manifest, "[dependencies]\noutside = { path = \"../../outside\" }\n")
        let report = Service.numericPolicy audit strict |> Helpers.get
        Assert.False report.Compliant
        Assert.All(report.Qualifications, fun value -> Assert.False value.Passed)

        for input in [ outsideSource; outsideManifest ] do
            let original = File.ReadAllBytes input
            Assert.True(Service.writeNumericPolicyReport input report |> Result.isError)
            Assert.Equal<byte>(original, File.ReadAllBytes input)

        let output = Path.Combine(root, "outside", "report.json")
        Service.writeNumericPolicyReport output report |> Helpers.get |> ignore

        Service.readNumericPolicyReport output
        |> Helpers.get
        |> Service.verifyNumericPolicyInputs audit
        |> Helpers.get

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``numeric policy retains partial dependency inputs and verifies their bytes``(strict: bool) =
        let root = temporaryInventory ()
        let audit = Path.Combine(root, "audit")
        let manifest, _ = createPackage audit "consumer" "src" "module Consumer;"

        let outsideManifest, outsideSource =
            createPackage root "outside" "src" "module Outside; export const Answer = 42;"

        File.AppendAllText(
            manifest,
            "[dependencies]\na = { path = \"../../outside\" }\nz = { path = \"../../missing\" }\n"
        )

        let missingManifest = Path.Combine(root, "missing", "buk.toml")
        let report = Service.numericPolicy audit strict |> Helpers.get
        Assert.All(report.Qualifications, fun value -> Assert.True value.LoadFailure.IsSome)

        for input in [ outsideManifest; outsideSource ] do
            let original = File.ReadAllBytes input
            Assert.True(Service.writeNumericPolicyReport input report |> Result.isError)
            Assert.Equal<byte>(original, File.ReadAllBytes input)

        Assert.True(Service.writeNumericPolicyReport missingManifest report |> Result.isError)
        Assert.False(File.Exists missingManifest)
        let original = File.ReadAllBytes outsideSource
        File.AppendAllText(outsideSource, " // changed under the same missing dependency failure")
        Assert.True(Service.verifyNumericPolicyInputs audit report |> Result.isError)
        File.WriteAllBytes(outsideSource, original)
        Service.verifyNumericPolicyInputs audit report |> Helpers.get

        let omitted =
            { report with
                Qualifications = report.Qualifications |> List.map (fun value -> { value with LoadInputs = [] }) }

        Assert.True(Service.verifyNumericPolicyInputs audit omitted |> Result.isError)
        let output = Path.Combine(root, "report.json")
        Service.writeNumericPolicyReport output report |> Helpers.get |> ignore

        Service.readNumericPolicyReport output
        |> Helpers.get
        |> Service.verifyNumericPolicyInputs audit
        |> Helpers.get

    [<Theory; InlineData(false, false); InlineData(true, false); InlineData(false, true); InlineData(true, true)>]
    member _.``numeric policy output preserves external native inputs and directory membership``
        (strict: bool, missingHeader: bool)
        =
        let root = temporaryInventory ()
        let audit = Path.Combine(root, "audit")
        let manifest, _ = createPackage audit "consumer" "src" "module Consumer;"

        let outsideManifest, outsideSource =
            createPackage root "outside" "src" "module Outside; export const Answer = 42;"

        File.AppendAllText(manifest, "[dependencies]\noutside = { path = \"../../outside\" }\n")
        let vendor = Path.Combine(root, "outside", "vendor")
        let includeRoot = Path.Combine(vendor, "include")
        Directory.CreateDirectory includeRoot |> ignore
        let archive = Path.Combine(vendor, "input.lib")
        let runtime = Path.Combine(vendor, "input.dll")
        let header = Path.Combine(vendor, "api.h")
        let included = Path.Combine(includeRoot, "nested.h")

        for path in [ archive; runtime; header; included ] do
            File.WriteAllText(path, "int answer(void);\n")

        let absent = Path.Combine(vendor, "absent.h")

        let headers =
            if missingHeader then
                "\"vendor/api.h\", \"vendor/absent.h\""
            else
                "\"vendor/api.h\""

        File.AppendAllText(
            outsideManifest,
            $"\n[native.api]\nheaders = [{headers}]\ninclude_roots = [\"vendor/include\"]\ntreaties = []\n"
        )

        for target in Target.admittedTargets do
            File.AppendAllText(
                outsideManifest,
                $"\n[native.api.targets.\"{target.Triple}\"]\norder = [{{ input = \"api\" }}]\nruntime = [{{ id = \"payload\", path = \"vendor/input.dll\", destination = \"input.dll\", loader = \"input.dll\" }}]\n[native.api.targets.\"{target.Triple}\".inputs.api]\nkind = \"import-library\"\npath = \"vendor/input.lib\"\ndeployment = \"packaged\"\nloader = \"input.dll\"\nruntime = \"payload\"\n"
            )

        let report = Service.numericPolicy audit strict |> Helpers.get

        Assert.All(
            report.Qualifications,
            fun value ->
                Assert.False value.Passed
                Assert.Equal(missingHeader, value.LoadFailure.IsSome)
        )

        for input in [ outsideManifest; outsideSource; archive; runtime; header; included ] do
            let original = File.ReadAllBytes input
            Assert.True(Service.writeNumericPolicyReport input report |> Result.isError)
            Assert.Equal<byte>(original, File.ReadAllBytes input)

        for input in
            [ Path.Combine(includeRoot, "report.json")
              Path.Combine(includeRoot, "new", "report.json") ] do
            Assert.True(Service.writeNumericPolicyReport input report |> Result.isError)
            Assert.False(File.Exists input)

        if missingHeader then
            Assert.True(Service.writeNumericPolicyReport absent report |> Result.isError)
            Assert.False(File.Exists absent)

        let original = File.ReadAllBytes included
        File.AppendAllText(included, "int changed(void);\n")
        Assert.True(Service.verifyNumericPolicyInputs audit report |> Result.isError)
        File.WriteAllBytes(included, original)
        let output = Path.Combine(vendor, "report.json")
        Service.writeNumericPolicyReport output report |> Helpers.get |> ignore

        Service.readNumericPolicyReport output
        |> Helpers.get
        |> Service.verifyNumericPolicyInputs audit
        |> Helpers.get

    [<Fact>]
    member _.``numeric policy authority inputs obey exact and exceeded byte limits``() =
        let root = temporaryInventory ()

        let manifest, source =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        let maximum = File.ReadAllBytes(manifest).Length

        let limits =
            { QueryLimits.defaults with
                MaxManifestBytes = maximum }

        let receipt = source + ".receipt.json"
        File.WriteAllBytes(receipt, Array.create maximum 0x20uy)

        Assert.True(
            (Service.numericPolicyWithPolicy CancellationToken.None limits root true
             |> Helpers.get)
                .Compliant
        )

        File.AppendAllText(receipt, " ")

        match Service.numericPolicyWithPolicy CancellationToken.None limits root true with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("authority-bytes", capacity.Limit)
            Assert.Equal(int64 maximum + 1L, capacity.Observed)
        | result -> failwithf "authority bytes exceeded the request limit: %A" result

    [<Fact>]
    member _.``numeric policy input verification binds authenticated authority outcomes``() =
        let root = temporaryInventory ()

        let manifest, _ =
            createPackage
                root
                "authority"
                "src"
                "module Authority; export trusted func Boundary(value: i32): i32 { return value; }"

        Target.admittedTargets
        |> List.iter (fun target ->
            Service.grantResolvedAuthorityForTarget target.Triple manifest [ "authority" ]
            |> Helpers.get
            |> ignore)

        let report = Service.numericPolicy root true |> Helpers.get
        Assert.True report.Compliant

        Assert.All(
            report.Qualifications,
            fun qualification -> Assert.Contains(qualification.AuthorityState, fun value -> value.Trusted)
        )

        let changed =
            { report with
                Qualifications =
                    report.Qualifications
                    |> List.map (fun qualification ->
                        { qualification with
                            AuthorityState =
                                qualification.AuthorityState
                                |> List.map (fun value -> { value with Trusted = false }) }) }

        Assert.True(Service.verifyNumericPolicyInputs root changed |> Result.isError)

    [<Fact>]
    member _.``numeric policy revalidates native header bytes outside the source inventory``() =
        let root = temporaryInventory ()

        let manifest, _ =
            createPackage root "library" "src" "module Library; const Answer = 42;"

        let vendor = Path.Combine(Path.GetDirectoryName manifest, "vendor")
        Directory.CreateDirectory vendor |> ignore
        let header = Path.Combine(vendor, "api.h")
        File.WriteAllText(header, "int answer(void);\n")
        let originalHeader = File.ReadAllBytes header

        File.AppendAllText(
            manifest,
            """
[native.api]
headers = ["vendor/api.h"]
[native.api.targets."x86_64-pc-windows-msvc"]
order = [{ input = "system" }]
[native.api.targets."x86_64-pc-windows-msvc".inputs.system]
kind = "system-library"
name = "Kernel32.lib"
[native.api.targets."x86_64-unknown-linux-gnu"]
order = [{ input = "system" }]
[native.api.targets."x86_64-unknown-linux-gnu".inputs.system]
kind = "system-library"
name = "c"
"""
        )

        let originalInventory = inventory root QueryLimits.defaults |> Helpers.get
        let report = Service.numericPolicy root true |> Helpers.get
        Assert.True report.Compliant
        Service.verifyNumericPolicyInputs root report |> Helpers.get

        File.AppendAllText(header, "int next(void);\n")
        Assert.Equal(originalInventory.Identity, (inventory root QueryLimits.defaults |> Helpers.get).Identity)

        match Service.verifyNumericPolicyInputs root report with
        | Error(InfrastructureFailure message) ->
            Assert.Contains("target, snapshot or authority inputs changed", message)
        | result -> failwithf "changed native header was not rejected: %A" result

        File.WriteAllBytes(header, originalHeader)
        Service.verifyNumericPolicyInputs root report |> Helpers.get

    [<Fact>]
    member _.``numeric policy shared invalid dependency graphs terminate without multiplying paths``() =
        let root = temporaryInventory ()
        let target = Target.admittedHost () |> Helpers.get

        let create name source dependencies =
            let manifest, _ = createPackage root name "src" source

            File.AppendAllText(
                manifest,
                $"[source.targets.\"{target.Triple}\"]\npaths = [\"src/main.buk\"]\n[dependencies]\n"
            )

            for dependency in dependencies do
                File.AppendAllText(manifest, $"{dependency} = {{ path = \"../{dependency}\" }}\n")

        create "leaf" "module Leaf; const First = Second; const Second = First;" []
        let mutable dependencies = [ "leaf" ]

        for level in 1..24 do
            let names = [ $"level{level}a"; $"level{level}b" ]

            for name in names do
                create name $"module {name}; const Answer = 42;" dependencies

            dependencies <- names

        use cancellation = new CancellationTokenSource(TimeSpan.FromSeconds 30.0)

        let report =
            Service.numericPolicyWithPolicy cancellation.Token QueryLimits.defaults root true
            |> Helpers.get

        Assert.False report.Compliant
        Assert.Equal(0, report.Violations)
        Assert.Equal(49, report.Qualifications.Length)

        Assert.All(
            report.Qualifications,
            fun value ->
                Assert.False value.Passed
                Assert.Contains(value.Diagnostics, fun problem -> problem.Id = "SEM325")
        )

    [<Fact>]
    member _.``numeric policy child verification authenticates current authority context``() =
        let root = temporaryInventory ()

        let manifest, _ =
            createPackage
                root
                "authority"
                "src"
                "module Authority; export trusted func Boundary(value: i32): i32 { return value; }"

        let target = Target.admittedHost () |> Helpers.get
        File.AppendAllText(manifest, $"[source.targets.\"{target.Triple}\"]\npaths = [\"src/main.buk\"]\n")

        let compiler = Helpers.compilerPath ()

        let run key arguments expected =
            let start =
                Diagnostics.ProcessStartInfo(
                    compiler,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            start.Environment["BUK_AUTHORITY_SIGNING_KEY"] <- key
            arguments |> List.iter start.ArgumentList.Add
            use child = Diagnostics.Process.Start start
            let stdout = child.StandardOutput.ReadToEndAsync()
            let stderr = child.StandardError.ReadToEndAsync()
            child.WaitForExit()
            let output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult()
            Assert.True(child.ExitCode = expected, $"expected exit {expected}, got {child.ExitCode}: {output}")
            output

        let key = "numeric-policy-fixture-" + Guid.NewGuid().ToString("N")
        let changedKey = "numeric-policy-fixture-" + Guid.NewGuid().ToString("N")
        let outputRoot = temporaryInventory ()
        let output = Path.Combine(outputRoot, "report.json")
        let changedOutput = Path.Combine(outputRoot, "changed.json")

        run key [ "authority"; "grant"; "--target"; target.Triple; manifest; "authority" ] 0
        |> ignore

        run key [ "numeric-policy"; root; "--out"; output; "--strict" ] 0 |> ignore
        let report = Service.readNumericPolicyReport output |> Helpers.get
        Assert.True report.Compliant
        Assert.True report.Qualifications.Head.AuthorityState.Head.Trusted
        let verify = [ "numeric-policy"; "verify-inputs"; root; output ]
        run key verify 0 |> ignore

        let changedVerification =
            run changedKey verify (if OperatingSystem.IsWindows() then 0 else 2)

        if not (OperatingSystem.IsWindows()) then
            Assert.Contains("target, snapshot or authority inputs changed", changedVerification)

        run
            changedKey
            [ "numeric-policy"; root; "--out"; changedOutput; "--strict" ]
            (if OperatingSystem.IsWindows() then 0 else 1)
        |> ignore

        let changed = Service.readNumericPolicyReport changedOutput |> Helpers.get
        Assert.Equal<NumericPolicyInputV1 list>(report.Inputs, changed.Inputs)
        Assert.Equal(report.Qualifications.Head.SnapshotIdentity, changed.Qualifications.Head.SnapshotIdentity)

        Assert.Equal<NumericPolicyAuthorityInputV1 list>(
            report.Qualifications.Head.AuthorityInputs,
            changed.Qualifications.Head.AuthorityInputs
        )

        Assert.Equal(OperatingSystem.IsWindows(), changed.Qualifications.Head.AuthorityState.Head.Trusted)
        Assert.Equal(OperatingSystem.IsWindows(), changed.Compliant)
        run key verify 0 |> ignore
