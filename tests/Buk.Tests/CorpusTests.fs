// What this file is:
// The file-based corpus runner. `CorpusTests0` to `CorpusTests15` are the corpus domain's xUnit
// collections; each runs one shard of the cases, so the shards run in parallel.
// What it does:
// Discovers every .buk file and every package directory (one holding a buk.toml) under tests/corpus
// at run time, reads the header directives that state its oracle (a package case's header is its
// entry file's), builds it as an executable package through Service.build and checks the outcome:
// exit code and exact stdout for `run`, the exact multiset of diagnostic codes (each positioned
// expectation matched by its own diagnostic) for `fail`, and successful compilation for `check`.
// A package case also runs `facts check` and must report exactly the build's diagnostics (both clean,
// or the same IDs at the same positions): the semantic services bind a package as a build does.
// `CorpusHeaderTests` unit-tests the header parser and the diagnostic comparison without building.
// Why and how:
// A corpus case is one reviewable source file whose header is its expectation, in the style of lit
// or rustc UI tests, so a Buk-level regression needs no F#. The file is copied verbatim to
// src/main.buk of a fresh artifact root (deleted when the case passes), so diagnostic positions are
// the corpus file's own 1-based line and column; a package case is copied whole and its positions
// name a member file relative to the package root. Dependencies point at lib/ and receive the same
// resolved authority grant as the native suites; tests/corpus/README.md is the format reference.
// Every executed corpus case builds under the runtime oracle (NativeSupport.oracleRequest). The
// separate F# facts below that build their own packages through Service.build (generated
// producers, repaired copies, exact output bytes and startup reports) keep the ordinary request on
// purpose: they check ordinary-build bytes, and each corpus file they read also runs as a corpus
// case under the oracle (BORROW-BASELINE-001 T1.4, REV-BB-GATE final r1 F4).
namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.RegularExpressions
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

// Corpus owns header parsing, package construction and outcome checks for one corpus case.
// Parsing is strict: an unknown, malformed or misplaced directive fails the case instead of being
// ignored, so a typo cannot silently drop an expectation.
module internal Corpus =
    type Mode =
        | Run
        | Fail
        | Check

    /// A diagnostic position: the file relative to the case package root, then line and column.
    type Position = string * int * int

    /// A header expectation. A position's file is None when the header gives only line:col,
    /// which names the header's own file.
    type ExpectedError =
        { Code: string
          Position: (string option * int * int) option }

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

    /// The entry file of a single-file case once it is copied into its package.
    let entryFile = "src/main.buk"

    /// Relative paths (forward slashes, ordinal order) of every corpus case: each .buk file outside
    /// a package case, and each package case directory (one that holds a buk.toml).
    let discover () =
        let root = directory ()

        let relative (path: string) =
            Path.GetRelativePath(root, path).Replace('\\', '/')

        let packages =
            Directory.EnumerateFiles(root, "buk.toml", SearchOption.AllDirectories)
            |> Seq.map Path.GetDirectoryName
            |> Seq.toList

        let insidePackage (path: string) =
            packages
            |> List.exists (fun package ->
                path.StartsWith(package + string Path.DirectorySeparatorChar, StringComparison.Ordinal))

        Directory.EnumerateFiles(root, "*.buk", SearchOption.AllDirectories)
        |> Seq.filter (insidePackage >> not)
        |> Seq.append packages
        |> Seq.map relative
        |> Seq.sortWith (fun left right -> String.CompareOrdinal(left, right))
        |> Seq.toList

    /// The number of xUnit classes the corpus runs as (CorpusTests0 to CorpusTests15).
    let shardCount = 16

    /// The theory rows of corpus shard `shard`: every `shardCount`-th case of `discover`, starting
    /// at index `shard`.
    let shardCases (shard: int) : obj array seq =
        discover ()
        |> Seq.indexed
        |> Seq.filter (fun (index, _) -> index % shardCount = shard)
        |> Seq.map (fun (_, path) -> [| box path |])

    let private directivePattern = Regex(@"^//\s*([a-z][a-z-]*):(.*)$")

    let private errorPattern =
        Regex(@"^([A-Z]+[0-9]+)(?:\s*@\s*(?:([^\s:]+\.buk):)?([0-9]+):([0-9]+))?$")

    // The directive keys the match in `parse` handles, with their separators removed. A comment
    // whose text starts with one of these, in any case and with `-`, `_` or spaces anywhere, is
    // directive-like: in the header it must be an exact directive, and after the header it is an
    // error, so `// Expect_exit 3` cannot pass as free text and silently drop an expectation.
    let private directiveStems =
        [ "corpus"; "deps"; "expect-exit"; "expect-stdout"; "expect-error" ]
        |> List.map _.Replace("-", "")

    let private separators = Regex(@"[\s_-]")

    let private directiveLike (commentText: string) =
        let squeezed = separators.Replace(commentText, "").ToLowerInvariant()

        directiveStems
        |> List.exists (fun stem -> squeezed.StartsWith(stem, StringComparison.Ordinal))

    // The text after every `//` on a line, so a trailing comment after code is seen as well.
    // A `//` inside a string literal can only add candidates, never hide the real comment.
    let private commentTexts (line: string) =
        let rec collect (start: int) texts =
            match line.IndexOf("//", start, StringComparison.Ordinal) with
            | -1 -> List.rev texts
            | index -> collect (index + 2) (line.Substring(index).TrimStart('/').Trim() :: texts)

        collect 0 []

    // Directive values drop exactly one separating space so `expect-stdout:  x` keeps the
    // second space as output; trailing carriage returns are never part of a value.
    let private value (raw: string) =
        if raw.StartsWith(' ') then raw.Substring 1 else raw

    /// Reads the leading comment block up to the first code line. Blank lines may separate
    /// directives; `// key: value` lines with an unknown key are rejected, and so is any other
    /// header comment that starts like a directive key, and any directive-like comment after the
    /// first code line.
    let parse (text: string) : Result<Case, string> =
        let mutable mode = None
        let dependencies = ResizeArray<string>()
        let mutable exitCode = None
        let stdout = ResizeArray<string>()
        let errors = ResizeArray<ExpectedError>()
        let problems = ResizeArray<string>()

        let lines = text.Split('\n') |> Array.map _.TrimEnd('\r')

        let headerLength =
            lines
            |> Array.tryFindIndex (fun line -> not (line.Trim() = "" || line.TrimStart().StartsWith("//")))
            |> Option.defaultValue lines.Length

        for line in lines[.. headerLength - 1] do
            let trimmed = line.TrimStart()
            let directive = directivePattern.Match trimmed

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
                                if expected.Groups[3].Success then
                                    let file =
                                        if expected.Groups[2].Success then
                                            Some expected.Groups[2].Value
                                        else
                                            None

                                    Some(file, int expected.Groups[3].Value, int expected.Groups[4].Value)
                                else
                                    None }
                    else
                        problems.Add
                            $"invalid expect-error '{raw}'; use CODE, CODE @ line:col or CODE @ path.buk:line:col"
                | other -> problems.Add $"unknown directive '{other}'"
            elif trimmed.StartsWith("//") && directiveLike (trimmed.TrimStart('/').Trim()) then
                problems.Add $"malformed directive '{trimmed}'; write `// key: value` with a lowercase key"

        for index in headerLength .. lines.Length - 1 do
            if commentTexts lines[index] |> List.exists directiveLike then
                problems.Add
                    $"directive-like comment on line {index + 1} after the first code line; directives belong in the header"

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

    /// Compares expected errors with the actual (code, position) of each diagnostic as multisets.
    /// Every code must occur exactly as often as the header lists it, and each positioned
    /// expectation needs its own diagnostic with that code at that position. Returns one line per
    /// mismatch; an empty list means the diagnostics match the header.
    /// Header expectations with every position naming its file; `headerFile` is the file a
    /// position without one names.
    let expectations headerFile (errors: ExpectedError list) =
        errors
        |> List.map (fun error ->
            error.Code,
            error.Position
            |> Option.map (fun (file, line, column) -> defaultArg file headerFile, line, column))

    let compareErrors (expected: (string * Position option) list) (actual: (string * Position option) list) =
        let count items = items |> List.countBy id |> Map.ofList

        let occurrences key counts =
            Map.tryFind key counts |> Option.defaultValue 0

        let expectedCodes = expected |> List.map fst |> count
        let actualCodes = actual |> List.map fst |> count

        let codeMismatches =
            Set.union (expectedCodes.Keys |> Set.ofSeq) (actualCodes.Keys |> Set.ofSeq)
            |> Seq.choose (fun code ->
                let wanted = occurrences code expectedCodes
                let found = occurrences code actualCodes

                if wanted = found then
                    None
                else
                    Some $"{code}: expected {wanted}, found {found}")
            |> List.ofSeq

        let actualPositioned =
            actual
            |> List.choose (fun (code, position) -> position |> Option.map (fun position -> code, position))
            |> count

        // A diagnostic has one code and one position, so the positioned expectations can each be
        // matched to a distinct diagnostic exactly when no (code, position) is wanted more often
        // than it occurs. Unpositioned expectations then take the remaining diagnostics of their
        // code, which the equal code counts guarantee exist.
        let positionMismatches =
            expected
            |> List.choose (fun (code, position) -> position |> Option.map (fun position -> code, position))
            |> count
            |> Map.toList
            |> List.choose (fun ((code, (file, line, column)) as key, wanted) ->
                let found = occurrences key actualPositioned

                if found >= wanted then
                    None
                else
                    Some $"{code} @ {file}:{line}:{column}: expected {wanted} diagnostic(s) there, found {found}")

        codeMismatches @ positionMismatches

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

    let grantedPackages dependencies =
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

    let private entryPattern =
        Regex(@"^\s*entry\s*=\s*""([^""]+)""", RegexOptions.Multiline)

    /// The file whose header states a case's expectations: the case file itself, or the entry
    /// file its package manifest names.
    let headerFile (casePath: string) =
        if Directory.Exists casePath then
            let manifest = File.ReadAllText(Path.Combine(casePath, "buk.toml"))
            let entry = entryPattern.Match manifest

            if not entry.Success then
                failwithf "%s: a package case needs an executable manifest with `entry`" casePath

            Path.Combine(casePath, entry.Groups[1].Value)
        else
            casePath

    let rec private copyTree (source: string) (target: string) =
        Directory.CreateDirectory target |> ignore

        for file in Directory.EnumerateFiles source do
            File.Copy(file, Path.Combine(target, Path.GetFileName file))

        for directory in Directory.EnumerateDirectories source do
            copyTree directory (Path.Combine(target, Path.GetFileName directory))

    /// Writes the executable package for case `casePath` under `root` and returns its manifest
    /// path. A file case becomes src/main.buk of a generated manifest; a package case directory is
    /// copied verbatim and its `deps` join its manifest as path dependencies.
    let writePackage root (casePath: string) (case: Case) =
        let dependencies =
            case.Dependencies
            |> List.map (fun dependency ->
                let alias = dependency.ToLowerInvariant().Replace('.', '_')

                let path =
                    Path.GetRelativePath(root, Path.Combine(repository (), "lib", dependency)).Replace('\\', '/')

                $"{alias} = {{ path = \"{path}\" }}\n")
            |> String.concat ""

        let manifest = Path.Combine(root, "buk.toml")

        if Directory.Exists casePath then
            copyTree casePath root

            if dependencies <> "" then
                if File.ReadAllText(manifest).Contains("[dependencies]") then
                    failwithf "%s: a package case declares its dependencies only through `deps`" casePath

                File.AppendAllText(manifest, "\n[dependencies]\n" + dependencies)
        else
            Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
            File.Copy(casePath, Path.Combine(root, entryFile))

            File.WriteAllText(
                manifest,
                $"[package]\nname = \"corpus\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"{entryFile}\"\n"
                + (if dependencies = "" then
                       ""
                   else
                       "[dependencies]\n" + dependencies)
            )

        match grantedPackages case.Dependencies with
        | [] -> ()
        | packages -> Service.grantResolvedAuthority manifest packages |> Helpers.get |> ignore

        manifest

    /// The member file (relative to the package root), line and column of a diagnostic, taken
    /// from the package's own member sources.
    let position root (sources: DiagnosticSource list) (diagnostic: Diagnostic) : Position option =
        match diagnostic.FileId |> Option.bind (Diagnostics.lookup sources), diagnostic.Range with
        | Some source, Some range ->
            let line, column = Text.lineAndColumn range.Start source.Content
            Some(Path.GetRelativePath(root, source.SourceFile).Replace('\\', '/'), line, column)
        | _ -> None

    /// The diagnostics `facts check` reports for the package at `root`, as (ID, position) in the
    /// form `position` gives a build diagnostic. A report failure is returned as is.
    let factsDiagnostics root manifest =
        Service.semanticReport "check" manifest
        |> Result.map (fun report ->
            report.Diagnostics
            |> List.map (fun diagnostic ->
                let position =
                    match diagnostic.File, diagnostic.Range with
                    | Some file, Some range ->
                        let content =
                            Text.admit (SourceFileId.create 1) (File.ReadAllBytes(Path.Combine(root, file)))
                            |> Helpers.get

                        let line, column = Text.lineAndColumn range.Start content
                        Some(file.Replace('\\', '/'), line, column)
                    | _ -> None

                diagnostic.Id, position))

    /// Renders diagnostics as `ID @ path:line:col: message`.
    let describe root (sources: DiagnosticSource list) (diagnostics: Diagnostic list) =
        diagnostics
        |> List.map (fun diagnostic ->
            let position =
                match position root sources diagnostic with
                | Some(file, line, column) -> $"{file}:{line}:{column}"
                | None -> "?"

            $"  {diagnostic.Id} @ {position}: {diagnostic.Message}")
        |> String.concat "\n"

    /// The message, notes and related-span labels of a diagnostic that show an internal
    /// identity such as `function#101` or `local #3`. User diagnostics name source entities.
    let internalIdentities (diagnostic: Diagnostic) =
        diagnostic.Message :: diagnostic.Notes
        @ (diagnostic.Related |> List.map _.Label)
        |> List.filter (fun text -> Regex.IsMatch(text, @"#\s*\d"))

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

// CorpusCase runs one corpus case; the CorpusTests0..CorpusTests15 classes below are its xUnit entry
// points.
module internal CorpusCase =
    /// Builds corpus case `path` (relative to tests/corpus, forward slashes) and fails unless its
    /// outcome is exactly the one its header states.
    let run (path: string) =
        let casePath = Path.Combine(Corpus.directory (), path)
        let headerPath = Corpus.headerFile casePath

        let source =
            Text.admit (SourceFileId.create 1) (File.ReadAllBytes headerPath) |> Helpers.get

        // `@ line:col` without a file names the header's own file inside the case package.
        let headerFile =
            if Directory.Exists casePath then
                Path.GetRelativePath(casePath, headerPath).Replace('\\', '/')
            else
                Corpus.entryFile

        let case =
            match Corpus.parse (Text.content source) with
            | Ok case -> case
            | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

        let expected = Corpus.expectations headerFile case.Errors

        let name = "corpus-" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant()

        Helpers.withArtifactRoot name (fun root ->
            let manifest = Corpus.writePackage root casePath case
            Helpers.labelShadowCase root ("corpus/" + path)

            let result =
                NativeSupport.captureLink (Path.Combine(root, "out")) (fun () ->
                    Service.buildWithOptionsFor
                        (NativeSupport.oracleRequest ())
                        { Inspect = false }
                        "baseline"
                        manifest
                        (Path.Combine(root, "out")))

            // One resolution route: `facts check` reports exactly what the build reports.
            if Directory.Exists casePath then
                let built =
                    match result with
                    | Ok _ -> []
                    | Error(Helpers.DiagnosedIn(sources, diagnostics)) ->

                        diagnostics
                        |> List.map (fun diagnostic -> diagnostic.Id, Corpus.position root sources diagnostic)
                    | Error failure -> failwithf "%s: compiler failure: %A" path failure

                match Corpus.factsDiagnostics root manifest with
                | Ok facts when List.sort facts = List.sort built -> ()
                | Ok facts -> failwithf "%s: facts check and build disagree\nbuild: %A\nfacts: %A" path built facts
                | Error failure -> failwithf "%s: facts check failed: %A" path failure

            match case.Mode, result with
            | Corpus.Check, Ok _ -> ()
            | Corpus.Run, Ok artifact ->
                Assert.Contains("|poison-quarantine-v1|", artifact.CodegenIdentity)

                let stable =
                    NativeSupport.recordRuntimeInstrumentation
                        "poison-quarantine-v1"
                        (Path.Combine(root, "out", "native-link-evidence.json"))
                        artifact.ExecutablePath
                        root

                let exitCode, stdout, stderr = Corpus.execute artifact.ExecutablePath root
                stable ()

                let expectedStdout =
                    case.Stdout
                    |> Option.forall (fun expected -> String.Equals(expected, stdout, StringComparison.Ordinal))

                if
                    exitCode <> case.ExitCode
                    || not expectedStdout
                    || NativeSupport.hasRuntimeOracleViolation stderr
                then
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
            | Corpus.Fail, Error(Helpers.DiagnosedIn(sources, diagnostics)) ->
                match diagnostics |> List.collect Corpus.internalIdentities with
                | [] -> ()
                | texts -> failwithf "%s: diagnostics show internal identities:\n%s" path (String.concat "\n" texts)


                let mismatches =
                    diagnostics
                    |> List.map (fun diagnostic -> diagnostic.Id, Corpus.position root sources diagnostic)
                    |> Corpus.compareErrors expected

                if not mismatches.IsEmpty then
                    let expected =
                        expected
                        |> List.map (fun (code, position) ->
                            match position with
                            | Some(file, line, column) -> $"  {code} @ {file}:{line}:{column}"
                            | None -> $"  {code}")
                        |> String.concat "\n"

                    failwithf
                        "%s: diagnostics differ from the header\n%s\nexpected:\n%s\nactual:\n%s"
                        path
                        (mismatches |> List.map (fun mismatch -> "  " + mismatch) |> String.concat "\n")
                        expected
                        (Corpus.describe root sources diagnostics)
            | Corpus.Fail, Ok _ -> failwithf "%s: expected compilation to fail, but it succeeded" path
            | _, Error(Helpers.DiagnosedIn(sources, diagnostics)) ->
                failwithf
                    "%s: expected compilation to succeed, got:\n%s"
                    path
                    (Corpus.describe root sources diagnostics)
            | _, Error failure -> failwithf "%s: compiler failure: %A" path failure)

// The corpus runs as `Corpus.shardCount` classes. xUnit runs the rows of one theory one after another
// and runs only different classes (collections) in parallel, so a single corpus class kept every case
// on one thread. Each class takes every `Corpus.shardCount`-th case of the ordered case list, so the
// shards stay balanced as cases are added; `CorpusHeaderTests` checks that they partition the corpus.
[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests0() =
    static member Cases: obj array seq = Corpus.shardCases 0

    [<Theory; MemberData(nameof CorpusTests0.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests1() =
    static member Cases: obj array seq = Corpus.shardCases 1

    [<Theory; MemberData(nameof CorpusTests1.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests2() =
    static member Cases: obj array seq = Corpus.shardCases 2

    [<Theory; MemberData(nameof CorpusTests2.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests3() =
    static member Cases: obj array seq = Corpus.shardCases 3

    [<Theory; MemberData(nameof CorpusTests3.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests4() =
    static member Cases: obj array seq = Corpus.shardCases 4

    [<Theory; MemberData(nameof CorpusTests4.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests5() =
    static member Cases: obj array seq = Corpus.shardCases 5

    [<Theory; MemberData(nameof CorpusTests5.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests6() =
    static member Cases: obj array seq = Corpus.shardCases 6

    [<Theory; MemberData(nameof CorpusTests6.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests7() =
    static member Cases: obj array seq = Corpus.shardCases 7

    [<Theory; MemberData(nameof CorpusTests7.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests8() =
    static member Cases: obj array seq = Corpus.shardCases 8

    [<Theory; MemberData(nameof CorpusTests8.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests9() =
    static member Cases: obj array seq = Corpus.shardCases 9

    [<Theory; MemberData(nameof CorpusTests9.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests10() =
    static member Cases: obj array seq = Corpus.shardCases 10

    [<Theory; MemberData(nameof CorpusTests10.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests11() =
    static member Cases: obj array seq = Corpus.shardCases 11

    [<Theory; MemberData(nameof CorpusTests11.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests12() =
    static member Cases: obj array seq = Corpus.shardCases 12

    [<Theory; MemberData(nameof CorpusTests12.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests13() =
    static member Cases: obj array seq = Corpus.shardCases 13

    [<Theory; MemberData(nameof CorpusTests13.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests14() =
    static member Cases: obj array seq = Corpus.shardCases 14

    [<Theory; MemberData(nameof CorpusTests14.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusTests15() =
    static member Cases: obj array seq = Corpus.shardCases 15

    [<Theory; MemberData(nameof CorpusTests15.Cases)>]
    member _.``corpus case``(path: string) = CorpusCase.run path

// CorpusHeaderTests checks the header parser and the diagnostic comparison directly, so a weakened
// rule fails here even while every checked-in corpus file still passes.
[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusHeaderTests() =
    static let body = "module Main;\n\nexport func Main(): i32\n{\n    return 42;\n}\n"

    static let rejection text =
        match Corpus.parse text with
        | Error problem -> problem
        | Ok case -> failwithf "expected the header to be rejected, got %A" case

    static let error code (position: Corpus.Position option) = code, position

    // The corpus header pins IDs and positions; the specs also fix these wordings: what is
    // admitted, the failure type or obligation named, and the located Main diagnostic.
    [<Theory>]
    [<InlineData("fail/text/constant-local.buk",
                 "SEM322",
                 "text constants are admitted only at module and inherent scope")>]
    [<InlineData("fail/text/constant-associated.buk", "SEM322", "associated StringView constants are not admitted")>]
    [<InlineData("fail/text/constant-call.buk", "SEM322", "a text constant takes a single string literal")>]
    [<InlineData("fail/text/constant-missing-type.buk", "SEM322", "requires an explicit StringView annotation")>]
    [<InlineData("fail/patterns/alternative-binding-names.buk", "SEM047", "pattern alternatives must both bind 'left'")>]
    [<InlineData("fail/patterns/alternative-binding-types.buk",
                 "SEM047",
                 "differ in type or take mode for binding 'value'")>]
    [<InlineData("fail/control/discard-mustdrop.buk", "SEM167", "discard of 'Resource' would drop a MustDrop obligation")>]
    [<InlineData("fail/control/fallible-main-mustdrop-no-cleanup.buk",
                 "SEM138",
                 "Main failure type 'Problem' has MustDrop obligations")>]
    [<InlineData("fail/control/fallible-main-display-missing-platform.buk",
                 "SEM005",
                 "declare the Std.Platform dependency")>]
    member _.``spec-mandated diagnostics keep their wording``(path: string, id: string, wording: string) =
        let casePath = Path.Combine(Corpus.directory (), path)

        let case =
            match Corpus.parse (File.ReadAllText casePath) with
            | Ok case -> case
            | Error problem -> failwithf "%s: invalid corpus header: %s" path problem

        Helpers.withArtifactRoot "corpus-wording" (fun root ->
            let manifest = Corpus.writePackage root casePath case

            match Service.build manifest (Path.Combine(root, "out")) with
            | Error(Helpers.Diagnosed diagnostics) ->
                Assert.Contains(
                    diagnostics,
                    fun diagnostic ->
                        diagnostic.Id = id
                        && diagnostic.Range.IsSome
                        && diagnostic.Message.Contains(wording, StringComparison.Ordinal)
                )
            | other -> failwithf "%s: expected %s, got %A" path id other)

    [<Fact>]
    member _.``exact directives and free-text comments parse``() =
        let header =
            "// corpus: run\n// expect-exit: 7\n// expect-stdout: a\n// expect-stdout:\n// A free-text line explains the case.\n"

        match Corpus.parse (header + body) with
        | Ok case ->
            Assert.Equal(Corpus.Run, case.Mode)
            Assert.Equal(7, case.ExitCode)
            Assert.Equal(Some "a\n", case.Stdout)
        | Error problem -> failwithf "a valid header was rejected: %s" problem

    [<Theory>]
    [<InlineData("// expect-exit 3")>]
    [<InlineData("// Expect-exit: 3")>]
    [<InlineData("// expect_stdout: x")>]
    [<InlineData("// expect-stdout : x")>]
    [<InlineData("// EXPECT-ERROR: SEM001")>]
    [<InlineData("/// expect-exit: 3")>]
    [<InlineData("// Corpus: run")>]
    [<InlineData("// deps Std.Kernel")>]
    member _.``a near-miss directive in the header fails the case``(line: string) =
        let problem = rejection ("// corpus: run\n" + line + "\n" + body)
        Assert.Contains("malformed directive", problem)

    [<Theory>]
    [<InlineData("// expect-exit: 3")>]
    [<InlineData("// Expect_stdout: late")>]
    [<InlineData("// corpus: fail")>]
    [<InlineData("export func Helper(): i32 { return 1; } // expect-exit: 3")>]
    member _.``a directive after the first code line fails the case``(line: string) =
        let problem = rejection ("// corpus: run\nmodule Main;\n" + line + "\n" + body)
        Assert.Contains("after the first code line", problem)

    [<Fact>]
    member _.``diagnostic codes compare as multisets``() =
        let unpositioned = error "SEM001" None

        Assert.Empty(
            Corpus.compareErrors
                [ unpositioned; unpositioned ]
                [ ("SEM001", Some("m.buk", 1, 1)); ("SEM001", Some("m.buk", 2, 1)) ]
        )
        // One expectation does not cover a duplicate diagnostic, and two need two.
        Assert.NotEmpty(
            Corpus.compareErrors [ unpositioned ] [ ("SEM001", Some("m.buk", 1, 1)); ("SEM001", Some("m.buk", 2, 1)) ]
        )

        Assert.NotEmpty(Corpus.compareErrors [ unpositioned; unpositioned ] [ ("SEM001", Some("m.buk", 1, 1)) ])

        Assert.NotEmpty(
            Corpus.compareErrors [ unpositioned ] [ ("SEM001", Some("m.buk", 1, 1)); ("SEM002", Some("m.buk", 1, 1)) ]
        )

    [<Fact>]
    member _.``each positioned expectation needs its own diagnostic``() =
        let at line column =
            error "SEM001" (Some("m.buk", line, column))

        // Two expectations at one position cannot share the single diagnostic there.
        Assert.NotEmpty(
            Corpus.compareErrors [ at 1 1; at 1 1 ] [ ("SEM001", Some("m.buk", 1, 1)); ("SEM001", Some("m.buk", 2, 1)) ]
        )

        Assert.Empty(
            Corpus.compareErrors [ at 1 1; at 1 1 ] [ ("SEM001", Some("m.buk", 1, 1)); ("SEM001", Some("m.buk", 1, 1)) ]
        )
        // A positioned and an unpositioned expectation take different diagnostics.
        Assert.Empty(
            Corpus.compareErrors
                [ at 1 1; error "SEM001" None ]
                [ ("SEM001", Some("m.buk", 2, 1)); ("SEM001", Some("m.buk", 1, 1)) ]
        )

        Assert.NotEmpty(Corpus.compareErrors [ at 3 1 ] [ ("SEM001", Some("m.buk", 1, 1)) ])
        // A diagnostic without a position cannot satisfy a positioned expectation.
        Assert.NotEmpty(Corpus.compareErrors [ at 1 1 ] [ ("SEM001", None) ])

    [<Fact>]
    member _.``internal identities in diagnostic text are detected``() =
        let diagnostic message notes labels : Diagnostic =
            { Id = "SEM230"
              Category = Semantic
              Stage = "execution"
              FileId = None
              Range = None
              Message = message
              Related =
                labels
                |> List.map (fun label ->
                    { Span = TextRange.create 0 1
                      Label = label })
              Fixes = []
              Notes = notes }

        Assert.Empty(Corpus.internalIdentities (diagnostic "call to 'Read' is Direct" [ "see 'value'" ] [ "here" ]))

        for shown in
            [ diagnostic "call to 'function#101' is Direct" [] []
              diagnostic "ok" [ "local #3 is live" ] []
              diagnostic "ok" [] [ "type#7 is declared here" ] ] do
            Assert.NotEmpty(Corpus.internalIdentities shown)

    [<Fact>]
    member _.``positions name their file and default to the header file``() =
        let header =
            "// corpus: fail
// expect-error: SEM363 @ src/util.buk:3:5
// expect-error: SEM001 @ 2:1
// expect-error: SEM002 @ src/main.buk:4:1
"

        // In a package case whose header lives in src/app.buk, an explicit src/main.buk position
        // stays src/main.buk; only a position without a file names the header's file.
        match Corpus.parse (header + body) with
        | Ok case ->
            Assert.Equal<(string * Corpus.Position option) list>(
                [ error "SEM363" (Some("src/util.buk", 3, 5))
                  error "SEM001" (Some("src/app.buk", 2, 1))
                  error "SEM002" (Some("src/main.buk", 4, 1)) ],
                Corpus.expectations "src/app.buk" case.Errors
            )
        | Error problem -> failwithf "a valid header was rejected: %s" problem

        // The same line and column in another file is a different position.
        Assert.NotEmpty(
            Corpus.compareErrors
                [ error "SEM363" (Some("src/util.buk", 3, 5)) ]
                [ ("SEM363", Some("src/main.buk", 3, 5)) ]
        )

    [<Fact>]
    member _.``the corpus shards run every case exactly once``() =
        // Each shard has its own class; a shard without one would silently skip its cases.
        let classes =
            typeof<CorpusHeaderTests>.Assembly.GetTypes()
            |> Array.filter (fun shardClass -> Regex.IsMatch(shardClass.Name, "^CorpusTests[0-9]+$"))

        Assert.Equal(Corpus.shardCount, classes.Length)

        // The rows the classes actually run cover every case once, so a class that names another
        // class's shard (one shard twice, one never) fails here.
        let rows =
            [ for shardClass in classes do
                  let cases = shardClass.GetProperty("Cases").GetValue(null) :?> seq<obj array>

                  for row in cases -> row[0] :?> string ]
            |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))

        Assert.Equal<string list>(Corpus.discover (), rows)

[<Trait("Slice", "syntax")>]
type EntryFailureNativeTests() =
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``private text edit rebuilds native and source deleted consumers``() =
        Helpers.withArtifactRoot "private-text-invalidation" (fun root ->
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            for package in Directory.GetDirectories(Path.Combine(repository, "lib")) do
                if File.Exists(Path.Combine(package, "buk.toml")) then
                    Helpers.copyStdPackage (Path.GetFileName package) (Path.Combine(root, Path.GetFileName package))

            let library = Path.Combine(root, "texts")
            let app = Path.Combine(root, "app")

            for directory in [ library; app ] do
                Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            let producer = Path.Combine(library, "src", "texts.buk")

            File.WriteAllText(
                Path.Combine(library, "buk.toml"),
                "[package]\nname = \"private-texts\"\nkind = \"library\"\nroot = \"src\"\n"
            )

            let source =
                "module Main; import Texts.{Read}; import Std.Platform.{Output}; export func Main(): i32 { Output.Standard.WriteLine(Read(0)) catch { _ => panic, }; return 42; }"

            let appSource = Path.Combine(app, "src", "main.buk")
            File.WriteAllText(appSource, source)
            let manifest = Path.Combine(app, "buk.toml")

            File.WriteAllText(
                manifest,
                "[package]\nname = \"text-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ntexts = { path = \"../texts\" }\nkernel = { path = \"../Std.Kernel\" }\nplatform = { path = \"../Std.Platform\" }\n"
            )

            let output = Path.Combine(root, "out")

            let build literal =
                File.WriteAllText(
                    producer,
                    $"module Texts; const Hidden: StringView = \"{literal}\"; export func Read[T](marker: T): StringView {{ marker; return Hidden; }}"
                )

                Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
                |> Helpers.get
                |> ignore

                let artifact = Service.build manifest output |> Helpers.get
                let code, stdout, stderr = Corpus.execute artifact.ExecutablePath root
                Assert.Equal(42, code)
                Assert.Equal(literal + "\n", stdout)
                Assert.Equal("", stderr)
                artifact

            build "first" |> ignore
            let artifact = build "second"

            for path in Directory.GetFiles(root, "*.buk", SearchOption.AllDirectories) do
                Assert.StartsWith(Path.GetFullPath root + string Path.DirectorySeparatorChar, Path.GetFullPath path)
                File.Delete path
                Assert.False(File.Exists path)

            let dependencies =
                Directory.GetFiles(output, "*.bki")
                |> Array.filter (fun path -> Path.GetFileNameWithoutExtension path <> "text-app")
                |> Array.map (fun path ->
                    StableKey.create (Path.GetFileNameWithoutExtension path) |> Helpers.get, path, true)
                |> Array.toList

            let compiled =
                Service.compilePublishedSourceFree
                    (Target.admittedHost () |> Helpers.get)
                    (SourceFileId.create 924)
                    (Encoding.UTF8.GetBytes(source.Replace("Read(0)", "Read(false)")))
                    dependencies
                |> Helpers.get

            let executable =
                NativeSupport.linkPublishedConsumer
                    artifact
                    compiled.Artifact.Objects
                    []
                    (Path.Combine(root, "source-free"))

            let code, stdout, stderr = Corpus.execute executable root
            Assert.Equal(42, code)
            Assert.Equal("second\n", stdout)
            Assert.Equal("", stderr))

    [<Fact; Trait("Category", "Native")>]
    member _.``text constants print exact SC3 bytes``() =
        Helpers.withArtifactRoot "text-constant-bytes" (fun root ->
            let source =
                File.ReadAllText(
                    Path.Combine(
                        Helpers.repositoryRoot AppContext.BaseDirectory,
                        "tests",
                        "corpus",
                        "run",
                        "text",
                        "literal-constant-escapes.buk"
                    )
                )
                |> fun source ->
                    source
                        .Replace("// deps: Std.Kernel", "// deps: Std.Kernel, Std.Platform")
                        .Replace("module Main;", "module Main; import Std.Platform.{Output};")
                        .Replace("return 42;", "Output.Standard.Write(Escaped) catch { _ => panic, }; return 42;")

            let case = Corpus.parse source |> Helpers.get
            let path = Path.Combine(root, "bytes.buk")
            File.WriteAllText(path, source)
            let manifest = Corpus.writePackage root path case
            let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
            let code, stdout, stderr = Corpus.execute artifact.ExecutablePath root
            Assert.Equal(42, code)
            Assert.Equal("\u0000\t\n\r\\\"'λ", stdout)
            Assert.Equal("", stderr))

    [<WindowsOnlyTheory;
      InlineData("normal");
      InlineData("panic");
      InlineData("trap");
      InlineData("sink-failure");
      Trait("Category", "Native")>]
    member _.``startup reporting orders Main cleanup formatting and error cleanup``(scenario: string) =
        Helpers.withArtifactRoot "entry-order" (fun root ->
            Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
            Directory.CreateDirectory(Path.Combine(root, "vendor")) |> ignore
            let target = Target.admittedHost () |> Helpers.get

            let native =
                """
__declspec(dllimport) void* __stdcall GetStdHandle(unsigned);
__declspec(dllimport) void* __stdcall GetModuleHandleA(const char*);
__declspec(dllimport) void* __stdcall GetProcAddress(void*, const char*);
typedef int (__stdcall *NativeWrite)(void*, const void*, unsigned, unsigned*, void*);
static NativeWrite original(void) { return (NativeWrite)GetProcAddress(GetModuleHandleA("kernel32.dll"), "WriteFile"); }
int Mark(int code) { char text[3] = {'[', (char)code, ']'}; unsigned written; original()(GetStdHandle((unsigned)-12), text, 3, &written, 0); return 0; }
int __stdcall WriteFile(void* handle, const void* text, unsigned count, unsigned* written, void* overlapped) {
    if (FAIL_SINK && count == 7 && ((const char*)text)[0] == 'e') { *written = 0; return 0; }
    return original()(handle, text, count, written, overlapped);
}
"""
                |> fun text -> text.Replace("FAIL_SINK", (if scenario = "sink-failure" then "1" else "0"))

            NativeSupport.compileWindowsProbe target.Triple (Path.Combine(root, "vendor")) native
            |> ignore

            let action =
                match scenario with
                | "panic" -> "panic;"
                | "trap" -> "trap;"
                | _ -> "try writer.Write(\"owned\");"

            let source =
                $"""@link(trace) module Main;
import Std.Kernel.Format.{{DisplayFormat, TextWriter}};
export extern unsafe func Mark(code: i32): i32 [noalloc, no_panic, no_trap];
func Record(code: i32) [noalloc, no_panic, no_trap] {{ unsafe "the native test probe writes an ordering marker without acquiring ownership" {{ Mark(code); }} }}
@must_drop struct Marker {{ @cleanup func Close(take self) {{ Record(77); }} }}
@must_drop struct Problem {{ @cleanup func Close(take self) {{ Record(69); }} }}
conform Problem to DisplayFormat {{ func Display[W](self, change writer: W) fails W.Error requires W: TextWriter {{ Record(70); {action} }} }}
export func Main() fails Problem {{ use inside = Marker {{}}; fail Problem {{}}; }}
"""

            File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)
            let repository = Helpers.repositoryRoot AppContext.BaseDirectory

            let dependency name =
                Path.GetRelativePath(root, Path.Combine(repository, "lib", name)).Replace('\\', '/')

            let kernel = dependency "Std.Kernel"
            let platform = dependency "Std.Platform"
            let manifest = Path.Combine(root, "buk.toml")

            File.WriteAllText(
                manifest,
                $"""[package]
name = "entry-order"
kind = "executable"
root = "src"
entry = "src/main.buk"
[dependencies]
kernel = {{ path = "{kernel}" }}
platform = {{ path = "{platform}" }}
[unsafe]
raw_ffi = "audited"
raw_ffi_modules = ["Main"]
[native.trace]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []
[native.trace.targets."{target.Triple}"]
order = [{{ input = "probe" }}]
[native.trace.targets."{target.Triple}".inputs.probe]
kind = "static-archive"
path = "vendor/probe.lib"
"""
            )

            Service.grantResolvedAuthority manifest (Helpers.platformAuthorityPackages @ [ "entry-order" ])
            |> Helpers.get
            |> ignore

            let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
            let code, stdout, stderr = Corpus.execute artifact.ExecutablePath root

            let expected =
                match scenario with
                | "panic" -> "[M]error: [F][E]"
                | "trap" -> "[M]error: [F]"
                | "sink-failure" -> "[M][E]"
                | _ -> "[M]error: [F]owned\n[E]"

            // Trap stays fatal without cleanup: the original error is never discharged.
            match scenario with
            | "panic" -> Assert.Equal(101, code)
            | "trap" -> Assert.DoesNotContain(code, [ 0; 1; 101 ])
            | _ -> Assert.Equal(1, code)

            Assert.Equal("", stdout)
            Assert.Equal(expected, stderr))

    [<Fact; Trait("Category", "Native")>]
    member _.``canonical prelude repair preserves unrelated imports and rechecks``() =
        Helpers.withArtifactRoot "prelude-repair" (fun root ->
            let source =
                "module Main; import Std.Kernel.{Option, Result, From, Range}; enum Error { Bad } func Read(): i32 fails Error { return 42; } export func Main(): i32 { let outcome: Result[i32, Error] = attempt Read(); let maybe: Option[i32] = .Some(42); return match outcome { .Ok(value) => value, .Err(_) => 0, }; }"

            let case =
                Corpus.parse ("// corpus: run\n// deps: Std.Kernel\n// expect-exit: 42\n" + source)
                |> Helpers.get

            let casePath = Path.Combine(root, "prelude-repair.buk")
            File.WriteAllText(casePath, source)
            let manifest = Corpus.writePackage root casePath case
            let report = Service.semanticReport "check" manifest |> Helpers.get
            // Resolved identities before the repair: the HIR names types by identity.
            let before = Service.emitHir manifest |> Helpers.get
            let fixes = report.Fixes |> List.filter (fun fix -> fix.Id = "CAN011")
            Assert.Single fixes |> ignore

            let repaired =
                Service.applySemanticFixes (System.Text.Encoding.UTF8.GetBytes source) fixes
                |> Helpers.get
                |> System.Text.Encoding.UTF8.GetString

            Assert.Contains("import Std.Kernel.{From, Range};", repaired)
            Assert.DoesNotContain("{Option", repaired)
            Assert.DoesNotContain(", Result", repaired)
            File.WriteAllText(Path.Combine(Path.GetDirectoryName manifest, "src", "main.buk"), repaired)
            let rechecked = Service.semanticReport "check" manifest |> Helpers.get
            Assert.Empty rechecked.Diagnostics
            Assert.DoesNotContain(rechecked.Fixes, fun fix -> fix.Id = "CAN011")
            Assert.Equal(before, Service.emitHir manifest |> Helpers.get)
            let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
            Assert.Equal(42, Helpers.run artifact.ExecutablePath))

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("fallible-main-type-name", "error: Problem\n")>]
    [<InlineData("fallible-main-lookalike-format", "error: Problem\n")>]
    [<InlineData("fallible-main-display", "error: formatted\n")>]
    [<InlineData("fallible-main-display-owned", "error: owned\n")>]
    [<InlineData("fallible-main-display-panic", "error: ")>]
    member _.``startup reports the selected error to stderr``(name: string, expected: string) =
        Helpers.withArtifactRoot "entry-failure" (fun root ->
            let path =
                Path.Combine(
                    Helpers.repositoryRoot AppContext.BaseDirectory,
                    "tests",
                    "corpus",
                    "run",
                    "failure",
                    name + ".buk"
                )

            let case = File.ReadAllText path |> Corpus.parse |> Helpers.get
            let manifest = Corpus.writePackage root path case
            let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
            let code, stdout, stderr = Corpus.execute artifact.ExecutablePath root
            Assert.Equal((if name.EndsWith("panic") then 101 else 1), code)
            Assert.Equal("", stdout)
            Assert.Equal(expected, stderr))

    [<Fact; Trait("Category", "Native")>]
    member _.``typed stderr failure discharges the original escaped error``() =
        Helpers.withArtifactRoot "entry-write-failure" (fun root ->
            let path =
                Path.Combine(
                    Helpers.repositoryRoot AppContext.BaseDirectory,
                    "tests",
                    "corpus",
                    "run",
                    "failure",
                    "fallible-main-display-owned.buk"
                )

            let case = File.ReadAllText path |> Corpus.parse |> Helpers.get
            let manifest = Corpus.writePackage root path case
            let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
            // Both Main's box and the escaped box must be discharged before the
            // startup allocator-balance check, even when stderr is unavailable.
            Assert.Equal(1, NativeSupport.runWithClosedStandardInput artifact.ExecutablePath))

/// Corpus headers pin codes and positions only; these pin the rendered text of reviewed
/// diagnostics (BORROW-CLOSEOUT-002 C9: the joins-gate J-1, J-5 and J-6 renderer rows on live
/// cases, census row diagnostic/j-renderer-pins-removed, and the C9 wording rows). Each case is
/// built through the corpus package route, so a package case and a one-file case read the same way.
[<Trait("Category", "Corpus")>]
[<Trait("Slice", "corpus")>]
type CorpusDiagnosticTextTests() =
    [<Theory;
      InlineData("fail/diagnostics/j1-stated-exclusive-pair-conflict.buk",
                 "SEM201",
                 "'result' is stated as two different borrows (shared and exclusive, or exclusive from different sources); one path can carry only one borrow",
                 "ConflictingBoundaryBorrow");
      InlineData("fail/borrow-joins/callable-owned-for-borrowing-reading.buk",
                 "SEM359",
                 "the callable coercion in 'Main' does not refine its contract: its result relation over the result does not match the published result contract over the result.A, the callable's environment, 'a', the result.B.Some",
                 "captured environment");
      InlineData("fail/borrow-closeout/replace-span-payload-put-before.buk",
                 "SEM351",
                 "a borrowed value in 'Swap' is returned here, but it is read out of 'span', and bukc cannot trace it to an input the function's result relation lists",
                 "outlives");
      InlineData("fail/diagnostics/j6-internal-producer-named.buk",
                 "SEM358",
                 "this return in 'Make' borrows from a source outside the function's stated result relation",
                 "a closure")>]
    member _.``a reviewed diagnostic renders user text``(path: string, id: string, text: string, absent: string) =
        let casePath = Path.Combine(Corpus.directory (), path)

        Helpers.withArtifactRoot ("corpus-text-" + id.ToLowerInvariant()) (fun root ->
            let case =
                File.ReadAllText(Corpus.headerFile casePath) |> Corpus.parse |> Helpers.get

            let manifest = Corpus.writePackage root casePath case

            let value =
                match Service.build manifest (Path.Combine(root, "out")) with
                | Error(Helpers.Diagnosed diagnostics) ->
                    diagnostics |> List.filter (fun value -> value.Id = id) |> List.exactlyOne
                | other -> failwithf "%s: expected %s, got %A" path id other

            Assert.Equal(text, value.Message)
            Assert.DoesNotContain(absent, value.Message + String.concat " " value.Notes))
