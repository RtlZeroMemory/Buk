// What this file is:
// The file-based corpus runner. `CorpusTests` is one xUnit collection in the corpus domain.
// What it does:
// Discovers every .buk file under tests/corpus at run time, reads the header directives that state
// its oracle, builds it as an executable package through Service.build and checks the outcome:
// exit code and exact stdout for `run`, the exact set of diagnostic codes (plus any line:col) for
// `fail`, and successful compilation for `check`.
// Why and how:
// A corpus case is one reviewable source file whose header is its expectation, in the style of lit
// or rustc UI tests, so a Buk-level regression needs no F#. The file is copied verbatim to
// src/main.buk of a fresh artifact root (deleted when the case passes), so diagnostic positions are
// the corpus file's own 1-based line and column. Dependencies point at lib/ and receive the same
// resolved authority grant as the native suites; tests/corpus/README.md is the format reference.
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.RegularExpressions
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

// Corpus owns header parsing, package construction and outcome checks for one corpus case.
// Parsing is strict: an unknown or misplaced directive fails the case instead of being ignored,
// so a typo cannot silently drop an expectation.
module internal Corpus =
    type Mode =
        | Run
        | Fail
        | Check

    type ExpectedError =
        { Code: string
          Position: (int * int) option }

    type Case =
        { Mode: Mode
          Dependencies: string list
          ExitCode: int
          Stdout: string option
          Errors: ExpectedError list }

    let private repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    let directory () =
        Path.Combine(repository (), "tests", "corpus")

    /// Relative paths (forward slashes, ordinal order) of every corpus case.
    let discover () =
        let root = directory ()

        Directory.EnumerateFiles(root, "*.buk", SearchOption.AllDirectories)
        |> Seq.map (fun path -> Path.GetRelativePath(root, path).Replace('\\', '/'))
        |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right))
        |> Seq.toList

    let private directivePattern = Regex(@"^//\s*([a-z][a-z-]*):(.*)$")
    let private errorPattern = Regex(@"^([A-Z]+[0-9]+)(?:\s*@\s*([0-9]+):([0-9]+))?$")

    // Directive values drop exactly one separating space so `expect-stdout:  x` keeps the
    // second space as output; trailing carriage returns are never part of a value.
    let private value (raw: string) =
        if raw.StartsWith(' ') then raw.Substring 1 else raw

    /// Reads the leading comment block up to the first code line. Blank lines may separate
    /// directives; `// key: value` lines with an unknown key are rejected.
    let parse (text: string) : Result<Case, string> =
        let mutable mode = None
        let dependencies = ResizeArray<string>()
        let mutable exitCode = None
        let stdout = ResizeArray<string>()
        let errors = ResizeArray<ExpectedError>()
        let problems = ResizeArray<string>()

        let header =
            text.Split('\n')
            |> Seq.map _.TrimEnd('\r')
            |> Seq.takeWhile (fun line -> line.Trim() = "" || line.TrimStart().StartsWith("//"))

        for line in header do
            let directive = directivePattern.Match(line.TrimStart())

            if directive.Success then
                let raw = value directive.Groups[2].Value

                match directive.Groups[1].Value with
                | "corpus" ->
                    match raw.Trim(), mode with
                    | _, Some _ -> problems.Add "duplicate `corpus` directive"
                    | "run", None -> mode <- Some Run
                    | "fail", None -> mode <- Some Fail
                    | "check", None -> mode <- Some Check
                    | other, None -> problems.Add $"unknown corpus mode '{other}'"
                | "deps" ->
                    for dependency in
                        raw.Split(',', StringSplitOptions.TrimEntries ||| StringSplitOptions.RemoveEmptyEntries) do
                        dependencies.Add dependency
                | "expect-exit" ->
                    match Int32.TryParse(raw.Trim()), exitCode with
                    | _, Some _ -> problems.Add "duplicate `expect-exit` directive"
                    | (true, code), None -> exitCode <- Some code
                    | _ -> problems.Add $"invalid exit code '{raw}'"
                | "expect-stdout" -> stdout.Add raw
                | "expect-error" ->
                    let expected = errorPattern.Match(raw.Trim())

                    if expected.Success then
                        errors.Add
                            { Code = expected.Groups[1].Value
                              Position =
                                if expected.Groups[2].Success then
                                    Some(int expected.Groups[2].Value, int expected.Groups[3].Value)
                                else
                                    None }
                    else
                        problems.Add $"invalid expect-error '{raw}'; use CODE or CODE @ line:col"
                | other -> problems.Add $"unknown directive '{other}'"

        match mode with
        | None -> problems.Add "missing `// corpus: run|fail|check` directive"
        | Some Run ->
            if errors.Count > 0 then
                problems.Add "`expect-error` applies only to fail cases"
        | Some Fail ->
            if errors.Count = 0 then
                problems.Add "a fail case needs at least one `expect-error`"

            if exitCode.IsSome || stdout.Count > 0 then
                problems.Add "`expect-exit`/`expect-stdout` apply only to run cases"
        | Some Check ->
            if errors.Count > 0 || exitCode.IsSome || stdout.Count > 0 then
                problems.Add "a check case takes no expectations; it must only compile"

        for dependency in dependencies do
            if not (File.Exists(Path.Combine(repository (), "lib", dependency, "buk.toml"))) then
                problems.Add $"unknown dependency '{dependency}'; name a lib/ package directory"

        if problems.Count > 0 then
            Error(String.Join("; ", problems))
        else
            Ok
                { Mode = mode.Value
                  Dependencies = List.ofSeq dependencies
                  ExitCode = defaultArg exitCode 42
                  Stdout =
                    if stdout.Count = 0 then
                        None
                    else
                        Some(String.Join("\n", stdout))
                  Errors = List.ofSeq errors }

    let private packageNamePattern =
        Regex(@"^\s*name\s*=\s*""([^""]+)""", RegexOptions.Multiline)

    let private libraryDependencyPattern = Regex(@"path\s*=\s*""\.\./([^""/]+)""")

    // Every Std package that requests RawFfi or trusted authority is named by one of the grant
    // lists the native suites already use; a case receives the part of that union that lies in
    // its lib/ dependency closure. A new authority-requesting Std package must join those lists.
    let private authorityPackages =
        set (
            Helpers.threadAuthorityPackages
            @ Helpers.platformAuthorityPackages
            @ [ "Buk.Std.Memory" ]
        )

    let private grantedPackages dependencies =
        let visited = Collections.Generic.HashSet<string>(StringComparer.Ordinal)
        let pending = Collections.Generic.Stack<string>(List.rev dependencies)
        let names = ResizeArray<string>()

        while pending.Count > 0 do
            let directory = pending.Pop()

            if visited.Add directory then
                let manifest =
                    File.ReadAllText(Path.Combine(repository (), "lib", directory, "buk.toml"))

                names.Add(packageNamePattern.Match(manifest).Groups[1].Value)

                for dependency in libraryDependencyPattern.Matches manifest do
                    pending.Push dependency.Groups[1].Value

        names
        |> Seq.filter authorityPackages.Contains
        |> Seq.distinct
        |> Seq.sort
        |> Seq.toList

    /// Writes the executable package for `source` under `root` and returns its manifest path.
    let writePackage root (sourcePath: string) (case: Case) =
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        File.Copy(sourcePath, Path.Combine(root, "src", "main.buk"))

        let dependencies =
            case.Dependencies
            |> List.map (fun dependency ->
                let alias = dependency.ToLowerInvariant().Replace('.', '_')

                let path =
                    Path.GetRelativePath(root, Path.Combine(repository (), "lib", dependency)).Replace('\\', '/')

                $"{alias} = {{ path = \"{path}\" }}\n")
            |> String.concat ""

        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"corpus\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
            + (if dependencies = "" then
                   ""
               else
                   "[dependencies]\n" + dependencies)
        )

        match grantedPackages case.Dependencies with
        | [] -> ()
        | packages -> Service.grantResolvedAuthority manifest packages |> Helpers.get |> ignore

        manifest

    /// Renders diagnostics as `ID @ line:col: message`, positions taken from the verbatim source.
    let describe (source: SourceText) (diagnostics: Diagnostic list) =
        diagnostics
        |> List.map (fun diagnostic ->
            let position =
                match diagnostic.Range with
                | Some range ->
                    let line, column = Text.lineAndColumn range.Start source
                    $"{line}:{column}"
                | None -> "?"

            $"  {diagnostic.Id} @ {position}: {diagnostic.Message}")
        |> String.concat "\n"

    let position (source: SourceText) (diagnostic: Diagnostic) =
        diagnostic.Range
        |> Option.map (fun range -> Text.lineAndColumn range.Start source)

    /// Runs `executable` in `directory` with empty stdin; returns exit code, stdout and stderr.
    let execute (executable: string) (directory: string) =
        let start =
            ProcessStartInfo(
                executable,
                UseShellExecute = false,
                WorkingDirectory = directory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = UTF8Encoding(false),
                StandardErrorEncoding = UTF8Encoding(false)
            )

        use child = Process.Start start
        child.StandardInput.Close()
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()

        if not (child.WaitForExit(TimeSpan.FromMinutes 2.0)) then
            child.Kill true
            failwithf "corpus executable did not exit within two minutes: %s" executable

        child.ExitCode, output.Result, error.Result

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests() =
    static member Cases: obj array seq =
        Corpus.discover () |> Seq.map (fun path -> [| box path |])

    [<Theory; MemberData(nameof CorpusTests.Cases)>]
    member _.``corpus case``(path: string) =
        let sourcePath = Path.Combine(Corpus.directory (), path)
        let bytes = File.ReadAllBytes sourcePath
        let source = Text.admit (SourceFileId.create 1) bytes |> Helpers.get

        let case =
            match Corpus.parse (Text.content source) with
            | Ok case -> case
            | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

        let name = "corpus-" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant()

        Helpers.withArtifactRoot name (fun root ->
            let manifest = Corpus.writePackage root sourcePath case
            let result = Service.build manifest (Path.Combine(root, "out"))

            match case.Mode, result with
            | Corpus.Check, Ok _ -> ()
            | Corpus.Run, Ok artifact ->
                let exitCode, stdout, stderr = Corpus.execute artifact.ExecutablePath root

                let expectedStdout =
                    case.Stdout
                    |> Option.forall (fun expected -> String.Equals(expected, stdout, StringComparison.Ordinal))

                if exitCode <> case.ExitCode || not expectedStdout then
                    let expected =
                        case.Stdout
                        |> Option.map (fun text -> $"\nexpected stdout: %A{text}")
                        |> Option.defaultValue ""

                    failwithf
                        "%s: run outcome differs from the header\nexpected exit: %d%s\nactual exit: %d\nactual stdout: %A\nactual stderr: %A"
                        path
                        case.ExitCode
                        expected
                        exitCode
                        stdout
                        stderr
            | Corpus.Fail, Error(UserDiagnostics diagnostics) ->
                let actualCodes = diagnostics |> List.map _.Id |> Set.ofList
                let expectedCodes = case.Errors |> List.map _.Code |> Set.ofList

                let missingPositions =
                    case.Errors
                    |> List.filter (fun expected ->
                        expected.Position.IsSome
                        && not (
                            diagnostics
                            |> List.exists (fun diagnostic ->
                                diagnostic.Id = expected.Code
                                && Corpus.position source diagnostic = expected.Position)
                        ))

                if actualCodes <> expectedCodes || not missingPositions.IsEmpty then
                    let expected =
                        case.Errors
                        |> List.map (fun error ->
                            match error.Position with
                            | Some(line, column) -> $"  {error.Code} @ {line}:{column}"
                            | None -> $"  {error.Code}")
                        |> String.concat "\n"

                    failwithf
                        "%s: diagnostics differ from the header\nexpected:\n%s\nactual:\n%s"
                        path
                        expected
                        (Corpus.describe source diagnostics)
            | Corpus.Fail, Ok _ -> failwithf "%s: expected compilation to fail, but it succeeded" path
            | _, Error(UserDiagnostics diagnostics) ->
                failwithf "%s: expected compilation to succeed, got:\n%s" path (Corpus.describe source diagnostics)
            | _, Error failure -> failwithf "%s: compiler failure: %A" path failure)
