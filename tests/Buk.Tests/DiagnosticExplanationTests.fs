// What this file is:
// Tests of the curated `bukc explain <code>` catalogue (DIAG-003 item 2).
// What it does:
// Compiles every entry's example (it must report exactly the entry's code) and its fix (it
// must build), and checks the CLI route for a covered, an uncovered and a subject argument.
// Why and how:
// The catalogue's advice is executed, never asserted: a fix that does not build, or an
// example that reports another code, fails here.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Compiler
open Xunit

[<Trait("Slice", "cli")>]
type DiagnosticExplanationTests() =
    static let runCompiler (arguments: string list) =
        let start =
            ProcessStartInfo(
                Helpers.compilerPath (),
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            )

        arguments |> List.iter start.ArgumentList.Add
        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
        use child = Process.Start start
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()
        child.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult()

    static member Codes: obj array seq =
        DiagnosticExplanations.entries |> Seq.map (fun entry -> [| box entry.Code |])

    static member private Build (entry: DiagnosticExplanations.Entry) (name: string) (source: string) =
        if entry.Dependencies.IsEmpty then
            let root = Helpers.tempNamedSourcePackage name source

            entry.Member
            |> Option.iter (fun (path, text) -> File.WriteAllText(Path.Combine(root, path), text))

            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        else
            RuntimeSupport.buildThread name source

    [<Theory; Trait("Category", "DiagnosticExplanations")>]
    [<MemberData(nameof DiagnosticExplanationTests.Codes)>]
    member _.``an explained code's example reports it and its fix builds``(code: string) =
        let entry = DiagnosticExplanations.tryFind code |> Option.get
        let slug = code.ToLowerInvariant()

        match DiagnosticExplanationTests.Build entry $"explain-{slug}-example" entry.Example with
        | Error(UserDiagnostics diagnostics)
        | Error(PackageDiagnostics(_, diagnostics)) ->
            Assert.NotEmpty diagnostics
            Assert.All(diagnostics, fun diagnostic -> Assert.Equal(code, diagnostic.Id))
        | result -> failwithf "the %s example did not report %s: %A" code code result

        match DiagnosticExplanationTests.Build entry $"explain-{slug}-fix" entry.Fix with
        | Ok _ -> ()
        | Error failure -> failwithf "the %s fix does not build: %A" code failure

    [<Fact; Trait("Category", "DiagnosticExplanations")>]
    member _.``the catalogue covers the most frequent codes once each``() =
        let codes = DiagnosticExplanations.entries |> List.map _.Code
        Assert.Equal(30, codes.Length)
        Assert.Equal(codes.Length, (List.distinct codes).Length)
        Assert.Contains("SEM202", codes)
        Assert.Contains("SEM349", codes)

        for code in codes do
            Assert.True(DiagnosticExplanations.isCode code, code)

        // No explain subject takes a code's shape, so a code is never ambiguous with one.
        for subject in Set.toList SemanticExplanations.subjects @ [ "ffi"; "concurrency" ] do
            Assert.False(DiagnosticExplanations.isCode subject, subject)

    [<Fact; Trait("Category", "DiagnosticExplanations")>]
    member _.``bukc explain prints a covered code and rejects an uncovered one``() =
        let exitCode, output, _ = runCompiler [ "explain"; "SEM202" ]
        Assert.Equal(0, exitCode)
        Assert.StartsWith("SEM202: ", output)
        Assert.Contains("Example (reports this code):", output)
        Assert.Contains("Fix:", output)

        let exitCode, output, error = runCompiler [ "explain"; "SEM999" ]
        Assert.Equal(Program.UsageExitCode, exitCode)
        Assert.Equal("", output)
        Assert.Contains("no curated explanation for 'SEM999'", error)
