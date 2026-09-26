// What this file is:
// The self-test of the borrow-matrix tooling (BORROW-MATRIX-001 part 1): tools/generate-borrow-matrix.ps1
// and tools/borrow-matrix.ps1.
// What it does:
// Runs the generator twice with one seed and once with another in child pwsh processes, and checks
// that one seed reproduces every file byte for byte, that another seed changes the pairwise
// selection, that every case states its coordinates and expected verdict, that only the closure-argument
// cases declare the one function the model rejects, and that a fully fixed slice: selection writes
// exactly its one case. It also runs the
// runner's compiler-free self-test (header grammar, verdict classes, twin comparison, and the audit
// store's headers).
// Why and how:
// The matrix is a measurement tool, not a gate: no borrow program is compiled here. A generated case
// needs no F# change, so this file checks only the properties the tools promise: determinism, the
// case format and the oracle's classes. tests/borrow-matrix/README.md is the format reference.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Xunit

[<Trait("Category", "BorrowMatrix")>]
type BorrowMatrixToolTests() =
    let root = Helpers.repositoryRoot AppContext.BaseDirectory

    let pwsh (arguments: string list) =
        let start =
            ProcessStartInfo("pwsh", [ "-NoProfile"; "-NonInteractive"; "-File" ] @ arguments)

        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
        start.UseShellExecute <- false
        start.WorkingDirectory <- root
        use child = Process.Start start
        let output = child.StandardOutput.ReadToEndAsync()
        let errors = child.StandardError.ReadToEndAsync()

        // A hung child fails the test instead of stalling the run.
        if not (child.WaitForExit(TimeSpan.FromMinutes 5.0)) then
            child.Kill true
            failwithf "pwsh %A did not exit within five minutes" arguments

        child.ExitCode, output.Result + errors.Result

    let generate (selection: string) (directory: string) (seed: int) =
        let exitCode, output =
            pwsh
                [ Path.Combine(root, "tools", "generate-borrow-matrix.ps1")
                  "-Selection"
                  selection
                  "-Seed"
                  string seed
                  "-Twins"
                  "-OutputDirectory"
                  directory ]

        Assert.True((exitCode = 0), $"generate-borrow-matrix.ps1 exited {exitCode}: {output}")

        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        |> Seq.map (fun path -> Path.GetRelativePath(directory, path).Replace('\\', '/'), File.ReadAllBytes path)
        |> Seq.sortWith (fun (left, _) (right, _) -> String.CompareOrdinal(left, right))
        |> Seq.toList

    [<Fact>]
    member _.``one seed reproduces the generated files and another seed changes them``() =
        Helpers.withArtifactRoot "borrow-matrix-generator" (fun artifacts ->
            let first = generate "pairs" (Path.Combine(artifacts, "first")) 1
            let again = generate "pairs" (Path.Combine(artifacts, "again")) 1
            let other = generate "pairs" (Path.Combine(artifacts, "other")) 2
            Assert.Equal<string list>(List.map fst first, List.map fst again)

            for (path, bytes), (_, repeated) in List.zip first again do
                Assert.True((bytes = repeated), $"{path} differs between two runs with seed 1")

            Assert.NotEqual<string list>(List.map fst first, List.map fst other)

            let programs =
                first
                |> List.filter (fun (path, _) -> path.EndsWith(".buk", StringComparison.Ordinal))

            Assert.NotEmpty programs

            for path, bytes in programs do
                let text = Text.Encoding.UTF8.GetString bytes
                Assert.False(text.Contains '\r', $"{path} has a carriage return")

                if path.EndsWith("lib.buk", StringComparison.Ordinal) then
                    Assert.StartsWith("module Lib;\n", text)
                else
                    Assert.Contains("\n// expect-verdict: ", "\n" + text)
                    Assert.Contains("\n// matrix: C=", text)

                    // The one declaration the model rejects appears only in the case whose access it is.
                    if text.Contains("func ActClosureArg", StringComparison.Ordinal) then
                        Assert.Contains(" W=closurearg ", text)

            // Every boundary value and at least one metamorphic and one source-free twin are present.
            let names = programs |> List.map fst

            for boundary in [ "-same"; "-helper"; "-generic"; "-library/" ] do
                Assert.Contains(names, (fun name -> name.Contains(boundary, StringComparison.Ordinal)))

            for rewrite in
                [ "~let-bind"
                  "~reorder"
                  "~block"
                  "~closure.buk"
                  "~generic"
                  "~helper"
                  "~library/"
                  "~parenthesize" ] do
                Assert.Contains(names, (fun name -> name.Contains(rewrite, StringComparison.Ordinal))))

    [<Fact>]
    member _.``a fully fixed slice selection writes exactly its one case``() =
        Helpers.withArtifactRoot "borrow-matrix-slice" (fun artifacts ->
            let directory = Path.Combine(artifacts, "cell")

            let bases =
                generate "slice:C=split,K=direct,W=write,X=plain,U=after,B=helper" directory 1
                |> List.map fst
                |> List.filter (fun path -> path.EndsWith(".buk", StringComparison.Ordinal) && not (path.Contains '~'))

            Assert.Equal<string list>([ "m-split-direct-write-plain-after-helper.buk" ], bases)
            Assert.Contains("\"skipped\": 0", File.ReadAllText(Path.Combine(directory, "matrix.json"))))

    [<Fact>]
    member _.``the runner's self-test passes``() =
        let exitCode, output =
            pwsh [ Path.Combine(root, "tools", "borrow-matrix.ps1"); "selftest" ]

        Assert.True((exitCode = 0), $"borrow-matrix.ps1 selftest exited {exitCode}: {output}")
        Assert.Contains("PASS borrow-matrix selftest", output)
