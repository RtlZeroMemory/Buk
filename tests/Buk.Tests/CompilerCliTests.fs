namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

// CLI grammar, human/JSON diagnostic presentation and the missing-authority gate.
[<Trait("Slice", "cli")>]
type CompilerCliTests() =

    let describe arguments =
        match CommandLine.parse arguments with
        | CommandLine.Run invocation ->
            let options =
                invocation.Options
                |> Map.toList
                |> List.map (fun (flag, value) -> $"{flag}={value}")

            let switches = invocation.Switches |> Set.toList
            let positionals = String.concat ";" invocation.Positionals

            String.concat " " ((String.concat " " invocation.Path + $" [{positionals}]") :: options @ switches)
        | CommandLine.Help -> "help"
        | CommandLine.UsageError(message, _) -> $"usage: {message}"

    let compiler () = Helpers.compilerPath ()

    let runCompilerWith (settings: (string * string) list) (directory: string) (arguments: string list) =
        let start =
            ProcessStartInfo(compiler (), UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory)

        arguments |> List.iter start.ArgumentList.Add

        for name, value in settings do
            start.Environment[name] <- value

        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
        use child = Process.Start start
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()
        child.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult()

    let runCompilerIn directory arguments = runCompilerWith [] directory arguments

    let runCompiler arguments =
        runCompilerIn (Path.GetTempPath()) arguments

    let source (text: string) =
        Text.admit (SourceFileId.create 1) (Encoding.UTF8.GetBytes text) |> Helpers.get

    let diagnostic range related notes : Diagnostic =
        { Id = "SEM015"
          Category = Semantic
          Stage = "binding"
          FileId = Some(SourceFileId.create 1)
          Range = range
          Message = "unknown value 'missing'"
          Related = related
          Fixes = []
          Notes = notes }

    let kernelApplication (source: string) =
        let root = Helpers.testArtifactRoot "cli-authority"
        let app = Path.Combine(root, "App")
        let kernel = Path.Combine(root, "Std.Kernel")
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore
        Helpers.copyStdPackage "Std.Kernel" kernel

        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = { path = \"../Std.Kernel\" }\n"
        )

        File.WriteAllText(Path.Combine(app, "src", "main.buk"), source)
        root, manifest

    let kernelMain = "module Main; export func Main(): i32 { return 42; }"

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("numeric-policy|lib|--out|r.json", "numeric-policy [lib] --out=r.json")>]
    [<InlineData("numeric-policy|lib|--out|r.json|--strict", "numeric-policy [lib] --out=r.json --strict")>]
    [<InlineData("numeric-policy|--strict|--out|r.json|lib", "numeric-policy [lib] --out=r.json --strict")>]
    [<InlineData("numeric-policy|verify-inputs|lib|r.json", "numeric-policy verify-inputs [lib;r.json]")>]
    [<InlineData("cache|clean", "cache clean []")>]
    [<InlineData("cache|clean|--rotate-key", "cache clean [] --rotate-key")>]
    [<InlineData("build|m|--out|o", "build [m] --out=o")>]
    [<InlineData("build|m|--out|o|--profile|o2", "build [m] --out=o --profile=o2")>]
    [<InlineData("build|m|--profile|o2|--out|o", "build [m] --out=o --profile=o2")>]
    [<InlineData("build|m|--out|o|--locked", "build [m] --out=o --locked")>]
    [<InlineData("build|--locked|m|--out|o", "build [m] --out=o --locked")>]
    [<InlineData("build|m|--out|o|--locked|--profile|o3", "build [m] --out=o --profile=o3 --locked")>]
    [<InlineData("build|m|--locked|--profile|o3|--out|o", "build [m] --out=o --profile=o3 --locked")>]
    [<InlineData("build|--locked|m|--out|o|--profile|o3", "build [m] --out=o --profile=o3 --locked")>]
    [<InlineData("build|--locked|--profile|o3|m|--out|o", "build [m] --out=o --profile=o3 --locked")>]
    [<InlineData("--out|o|build|m", "build [m] --out=o")>]
    [<InlineData("measure|native|m|--out|s", "measure native [m] --out=s")>]
    [<InlineData("build|m|--out|b|--report|s", "build [m] --out=b --report=s")>]
    [<InlineData("build|m|--out|b|--native-link-evidence|l.json", "build [m] --native-link-evidence=l.json --out=b")>]
    [<InlineData("measure|native|m|--out|s|--profile|size", "measure native [m] --out=s --profile=size")>]
    [<InlineData("measure|native|m|--profile|size|--out|s", "measure native [m] --out=s --profile=size")>]
    [<InlineData("measure|native|m|--out|s|--build-out|b", "measure native [m] --build-out=b --out=s")>]
    [<InlineData("measure|native|m|--build-out|b|--out|s", "measure native [m] --build-out=b --out=s")>]
    [<InlineData("measure|native|m|--out|s|--build-out|b|--profile|o2",
                 "measure native [m] --build-out=b --out=s --profile=o2")>]
    [<InlineData("measure|native|m|--profile|o2|--out|s|--build-out|b",
                 "measure native [m] --build-out=b --out=s --profile=o2")>]
    [<InlineData("measure|native|m|--build-out|b|--out|s|--profile|o2",
                 "measure native [m] --build-out=b --out=s --profile=o2")>]
    [<InlineData("measure|native|m|--build-out|b|--profile|o2|--out|s",
                 "measure native [m] --build-out=b --out=s --profile=o2")>]
    [<InlineData("measure|session|m|--out|s", "measure session [m] --out=s")>]
    [<InlineData("measure|session|m|--out|s|--requests", "measure session [m] --out=s --requests")>]
    [<InlineData("resolve|m", "resolve [m]")>]
    [<InlineData("resolve|m|--profile|o2", "resolve [m] --profile=o2")>]
    [<InlineData("resolve|--profile|o2|m", "resolve [m] --profile=o2")>]
    [<InlineData("resolve|m|--locked", "resolve [m] --locked")>]
    [<InlineData("resolve|--locked|m|--profile|o2", "resolve [m] --profile=o2 --locked")>]
    [<InlineData("package|m|--out|a.zip", "package [m] --out=a.zip")>]
    [<InlineData("package|m|--out|a.zip|--profile|o2", "package [m] --out=a.zip --profile=o2")>]
    [<InlineData("package|m|--profile|o2|--out|a.zip", "package [m] --out=a.zip --profile=o2")>]
    [<InlineData("emit|hir|m", "emit hir [m]")>]
    [<InlineData("emit|mir|m", "emit mir [m]")>]
    [<InlineData("emit|llvm|m", "emit llvm [m]")>]
    [<InlineData("emit|c-header|m", "emit c-header [m]")>]
    [<InlineData("emit|llvm|m|--profile|o2", "emit llvm [m] --profile=o2")>]
    [<InlineData("emit|llvm|m|--profile|o2|--raw", "emit llvm [m] --profile=o2 --raw")>]
    [<InlineData("emit|llvm|m|--raw|--profile|o2", "emit llvm [m] --profile=o2 --raw")>]
    [<InlineData("ffi|bindgen|h.h|--module|M|--link|d|--out|f", "ffi bindgen [h.h] --link=d --module=M --out=f")>]
    [<InlineData("ffi|bindgen|buk.toml|--link|d|--module|M|--out|f",
                 "ffi bindgen [buk.toml] --link=d --module=M --out=f")>]
    [<InlineData("ffi|verify|m", "ffi verify [m]")>]
    [<InlineData("authority|grant|m|p1", "authority grant [m;p1]")>]
    [<InlineData("authority|grant|m|p1|p2", "authority grant [m;p1;p2]")>]
    [<InlineData("authority|grant|--target|t|m|p1", "authority grant [m;p1] --target=t")>]
    [<InlineData("authority|grant|m|p1|--target|t", "authority grant [m;p1] --target=t")>]
    [<InlineData("unsafe-map|m", "unsafe-map [m]")>]
    [<InlineData("unsafe-map|--json|m", "unsafe-map [m] --json")>]
    [<InlineData("unsafe-map|m|--json", "unsafe-map [m] --json")>]
    [<InlineData("explain|api|b|a", "explain [api;b;a]")>]
    [<InlineData("explain|api|b|a|--json", "explain [api;b;a] --json")>]
    [<InlineData("explain|ownership|--json|m", "explain [ownership;m] --json")>]
    [<InlineData("explain|ownership|m|--json", "explain [ownership;m] --json")>]
    [<InlineData("explain|ffi|m", "explain [ffi;m]")>]
    [<InlineData("explain|concurrency|m", "explain [concurrency;m]")>]
    [<InlineData("concurrency-map|m", "concurrency-map [m]")>]
    [<InlineData("facts|check|m", "facts [check;m]")>]
    [<InlineData("build|m|--out|o|--diagnostics|json", "build [m] --diagnostics=json --out=o")>]
    [<InlineData("--diagnostics|human|emit|hir|m", "emit hir [m] --diagnostics=human")>]
    member _.``every accepted command form parses independent of flag order``(arguments: string, expected: string) =
        Assert.Equal(expected, describe (arguments.Split '|'))

    [<Theory; Trait("Category", "Query"); Trait("Category", "Inference")>]
    [<InlineData("Span[T]", "data.AsSpan()")>]
    [<InlineData("[T; 3]", "[data[0], 2, 3]")>]
    [<InlineData("[T; 3]", "[data[0]; 3]")>]
    member _.``edited structural call anchors agree in fresh and retained sessions``(contract: string, array: string) =
        let source =
            $"module Main; func Pick[T](values: {contract}, seed: T): T requires T: Copy {{ return seed; }} export func Main(): i32 {{ let data: [i64; 3] = [1,2,3]; let value = Pick(seed: 300, values: {array}); let expected: i64 = value; if expected > 0 {{ return 42; }} return 1; }}"

        let root = Helpers.tempSourcePackage source

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        session.CodegenUnit() |> Helpers.get |> ignore

        let check text expected =
            let admitted =
                Text.admit
                    (Text.fileId (PackageSources.text session.Snapshot.Sources))
                    (Encoding.UTF8.GetBytes(text: string))
                |> Helpers.get

            let sources =
                PackageSources.replace
                    (PackageSources.primary session.Snapshot.Sources).RelativePath
                    admitted
                    session.Snapshot.Sources
                |> Helpers.get

            let snapshot =
                { session.Snapshot with
                    Sources = sources
                    Identity = Text.hash admitted }

            let fresh =
                PackageCompilation.sessionFromSnapshot
                    LibraryCompilationMemo.shared
                    (BuildRequest.ofProcess ())
                    (QueryExecutor())
                    snapshot
                |> Helpers.get

            let retained = session.Candidate(snapshot, QueryExecutor())
            let diagnostics = fresh.Diagnostics() |> Helpers.get
            Assert.Equal<Diagnostic list>(diagnostics, retained.Diagnostics() |> Helpers.get)
            Assert.Equal<string list>(expected, diagnostics |> List.map _.Id)

            for diagnostic in diagnostics do
                Assert.Equal("300", text.Substring(diagnostic.Range.Value.Start, diagnostic.Range.Value.Length))

            if expected.IsEmpty then
                fresh.CodegenUnit() |> Helpers.get |> ignore
                retained.CodegenUnit() |> Helpers.get |> ignore

        check source []
        check (source.Replace("i64", "u8")) [ "SEM006" ]

    // A reaped Linux child has no readable processor time: ChildProcess reports None there
    // instead of throwing (every `bukc authority grant` in the Linux lane crashed with exit
    // 139 before), and Windows still observes it through the open handle.
    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``edited callable result backing agrees in fresh and retained sessions``() =
        let source =
            "module Main; func Call[T](f: scoped func(): T): T { return f(); } func Id(s: Span[i32]): Span[i32] { return s; } func Borrow(left: [i32; 2], right: [i32; 2]): Span[i32] { return Id(Call(|| left.AsSpan())); } func Read(s: Span[i32]): i32 { unsafe \"test span is nonempty\" { return s.AsPointer().Read(); } } export func Main(): i32 { var left = [42,11]; var right = [7,31]; let s = Borrow(left,right); right[0] = 9; return Read(s); }"

        let root = Helpers.tempSourcePackage source

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        session.CodegenUnit() |> Helpers.get |> ignore

        let snapshotOf text =
            let admitted =
                Text.admit
                    (Text.fileId (PackageSources.text session.Snapshot.Sources))
                    (Encoding.UTF8.GetBytes(text: string))
                |> Helpers.get

            let sources =
                PackageSources.replace
                    (PackageSources.primary session.Snapshot.Sources).RelativePath
                    admitted
                    session.Snapshot.Sources
                |> Helpers.get

            { session.Snapshot with
                Sources = sources
                Identity = Text.hash admitted }

        let check text expected =
            let snapshot = snapshotOf text

            let fresh =
                PackageCompilation.sessionFromSnapshot
                    LibraryCompilationMemo.shared
                    (BuildRequest.ofProcess ())
                    (QueryExecutor())
                    snapshot
                |> Helpers.get

            let retained = session.Candidate(snapshot, QueryExecutor())
            let freshDiagnostics = fresh.Diagnostics() |> Helpers.get
            let retainedDiagnostics = retained.Diagnostics() |> Helpers.get
            Assert.Equal<Diagnostic list>(freshDiagnostics, retainedDiagnostics)
            Assert.Equal<string list>(expected, freshDiagnostics |> List.map _.Id)

        check source []
        check (source.Replace("|| left.AsSpan()", "|| right.AsSpan()")) [ "SEM202" ]

    [<Fact>]
    member _.``a tool run returns its exit code and optional processor time on every host``() =
        let start =
            if OperatingSystem.IsWindows() then
                ProcessStartInfo("cmd.exe", "/c exit 3")
            else
                ProcessStartInfo("/bin/sh", "-c \"exit 3\"")

        let captured = ChildProcess.run (BuildRequest.ofProcess ()) start
        Assert.Equal(3, captured.ExitCode)

        if OperatingSystem.IsWindows() then
            Assert.True(captured.ProcessorTime.IsSome)

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("", "usage: missing command")>]
    [<InlineData("frob|m", "usage: unknown command 'frob'")>]
    [<InlineData("build|m", "usage: 'build' requires '--out'")>]
    [<InlineData("build|m|--out", "usage: flag '--out' requires a value")>]
    [<InlineData("build|m|--out|a|--out|b", "usage: duplicate flag '--out'")>]
    [<InlineData("build|m|--out|a|--locked|--locked", "usage: duplicate flag '--locked'")>]
    [<InlineData("build|m|--out|a|--bogus", "usage: unknown flag '--bogus'")>]
    [<InlineData("build|m|--out|a|--json", "usage: 'build' does not accept '--json'")>]
    [<InlineData("resolve|m|--out|a", "usage: 'resolve' does not accept '--out'")>]
    [<InlineData("build|m|n|--out|a", "usage: 'build' has too many arguments")>]
    [<InlineData("build|--out|a", "usage: 'build' is missing an argument")>]
    [<InlineData("measure|m|--out|a", "usage: unknown command 'measure'")>]
    [<InlineData("authority|grant|m", "usage: 'authority grant' is missing an argument")>]
    [<InlineData("numeric-policy|verify-inputs|lib", "usage: 'numeric-policy verify-inputs' is missing an argument")>]
    [<InlineData("ffi|bindgen|h.h|--module|M|--out|f", "usage: 'ffi bindgen' requires '--link'")>]
    [<InlineData("cache|clean|x", "usage: 'cache clean' has too many arguments")>]
    [<InlineData("build|m|--out|a|--rotate-key", "usage: 'build' does not accept '--rotate-key'")>]
    [<InlineData("build|m|--out|a|--diagnostics|xml", "usage: '--diagnostics' must be 'human' or 'json', not 'xml'")>]
    member _.``malformed invocations are usage errors``(arguments: string, expected: string) =
        let values = if arguments = "" then [||] else arguments.Split '|'
        Assert.Equal(expected, describe values)

    // `--diagnostics json` read before the error selects JSON; a flag after the first
    // classification error is never read, and an invalid format value is itself human.
    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("--diagnostics|json|build|m", "'build' requires '--out'", true)>]
    [<InlineData("build|m|--diagnostics|json|--out|a|--out|b", "duplicate flag '--out'", true)>]
    [<InlineData("build|m|--out|a|--out|b|--diagnostics|json", "duplicate flag '--out'", false)>]
    [<InlineData("--diagnostics|json|frob", "unknown command 'frob'", true)>]
    [<InlineData("--diagnostics|json", "missing command", true)>]
    [<InlineData("build|m|--out|a|--diagnostics|xml", "'--diagnostics' must be 'human' or 'json', not 'xml'", false)>]
    [<InlineData("build|m", "'build' requires '--out'", false)>]
    member _.``usage errors keep the diagnostics format read before them``
        (arguments: string, expected: string, json: bool)
        =
        match CommandLine.parse (arguments.Split '|') with
        | CommandLine.UsageError(message, format) ->
            Assert.Equal(expected, message)

            Assert.Equal(
                (if json then
                     CommandLine.DiagnosticFormat.Json
                 else
                     CommandLine.DiagnosticFormat.Human),
                format
            )
        | outcome -> failwithf "expected a usage error, got %A" outcome

    [<Theory; Trait("Category", "NativeSpine")>]
    [<InlineData("help")>]
    [<InlineData("--help")>]
    [<InlineData("build|--help")>]
    [<InlineData("help|build")>]
    member _.``help is available as a command and a flag``(arguments: string) =
        Assert.Equal("help", describe (arguments.Split '|'))

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``the entry point maps help usage and command failures to exit codes``() =
        Assert.Equal(0, Program.main [| "--help" |])
        Assert.Equal(Program.UsageExitCode, Program.main [||])
        Assert.Equal(Program.UsageExitCode, Program.main [| "build"; "m"; "--out"; "a"; "--bogus" |])
        Assert.Equal(Program.UsageExitCode, Program.main [| "emit"; "llvm"; "m"; "--raw" |])
        Assert.Equal(Program.UsageExitCode, Program.main [| "explain"; "ownership"; "a"; "b" |])
        Assert.Contains("64 usage error", CommandLine.usage)

    // `facts check` prints its report either way and exits 1 exactly when the report holds an
    // error diagnostic; a package with a dependency binds it as a build does.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``facts check exits 1 exactly when it reports an error diagnostic``() =
        let facts source =
            let _, manifest = kernelApplication source

            Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
            |> Helpers.get
            |> ignore

            runCompiler [ "facts"; "check"; manifest ]

        let status, output, error =
            facts "module Main; export func Main(): i32 { let value: Option[i32] = Option.Some(42); return 42; }"

        Assert.True((0 = status), $"clean facts check: {status}\n{output}\n{error}")

        Assert.Contains("\"diagnostics\": []", output)

        let status, output, error =
            facts "module Main; export func Main(): i32 { return Missing; }"

        Assert.True((1 = status), $"failing facts check: {status}\n{output}\n{error}")

        Assert.Contains("\"id\": \"SEM015\"", output)
        Assert.Contains("\"severity\": \"error\"", output)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``source rendering locates the span and underlines it``() =
        let text =
            source "module Main;\n\texport func Main(): i32 {\n\t\treturn missing;\n}\n"

        let start = (Text.content text).IndexOf "missing"
        let related = (Text.content text).IndexOf "Main("

        let sources fileId =
            if SourceFileId.value fileId = 1 then
                Some
                    { SourceFile = "src/main.buk"
                      Content = text }
            else
                None

        let rendered =
            diagnostic
                (Some(TextRange.create start 7))
                [ { Span = TextRange.create related 4
                    Label = "'Main' is declared here" } ]
                [ "values are resolved lexically" ]
            |> Diagnostics.renderWithSource sources

        Assert.Equal(
            "src/main.buk:3:10: SEM015 [binding] unknown value 'missing'\n"
            + " 3 | \t\treturn missing;\n"
            + "   | \t\t       ^^^^^^^\n"
            + "  note: src/main.buk:2:14: 'Main' is declared here\n"
            + "  note: values are resolved lexically",
            rendered
        )

        let location =
            Diagnostics.tryLocation sources (diagnostic (Some(TextRange.create start 7)) [] [])
            |> Option.get

        Assert.Equal(
            { File = "src/main.buk"
              Line = 3
              Column = 10
              EndLine = 3
              EndColumn = 17 },
            location
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``multi line and empty spans underline their first line``() =
        let text = source "func A() {\r\n  return;\r\n}"

        let sources _ =
            Some { SourceFile = "a.buk"; Content = text }

        Assert.Equal(
            "a.buk:1:1: SEM015 [binding] unknown value 'missing'\n 1 | func A() {\n   | ^^^^^^^^^^",
            diagnostic (Some(TextRange.create 0 (Text.content text).Length)) [] []
            |> Diagnostics.renderWithSource sources
        )

        Assert.Equal(
            "a.buk:2:3: SEM015 [binding] unknown value 'missing'\n 2 |   return;\n   |   ^",
            diagnostic (Some(TextRange.create 14 0)) [] []
            |> Diagnostics.renderWithSource sources
        )

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``unknown files and ranges outside the text keep the structural form``() =
        let text = source "module Main;"

        let known _ =
            Some { SourceFile = "a.buk"; Content = text }

        let outside = diagnostic (Some(TextRange.create 10 50)) [] []
        Assert.Equal(Diagnostics.render outside, Diagnostics.renderWithSource known outside)
        let located = diagnostic (Some(TextRange.create 0 6)) [] []
        Assert.Equal(Diagnostics.render located, Diagnostics.renderWithSource (fun _ -> None) located)
        Assert.Equal("SEM015 [binding] file1:10+50: unknown value 'missing'", Diagnostics.render outside)

        let project =
            { outside with
                FileId = None
                Range = None }

        Assert.Equal(Diagnostics.render project, Diagnostics.renderWithSource known project)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``CLI renders root and dependency diagnostics at their own source paths``() =
        let root = Helpers.testArtifactRoot "cli-render"
        let library = Path.Combine(root, "numbers")
        let app = Path.Combine(root, "app")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"numbers\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let librarySource = Path.Combine(library, "src", "numbers.buk")

        File.WriteAllText(
            librarySource,
            "module Numbers;\nexport func Answer(): i32 {\n    return undefinedThing;\n}\n"
        )

        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nnumbers = { path = \"../numbers\" }\n"
        )

        let appSource = Path.Combine(app, "src", "main.buk")

        File.WriteAllText(
            appSource,
            "module Main;\nimport Numbers.{Answer};\nexport func Main(): i32 {\n    return Answer();\n}\n"
        )

        // Human paths are relative to the working directory when beneath it.
        let exitCode, _, error =
            runCompilerIn root [ "build"; manifest; "--out"; Path.Combine(root, "out") ]

        Assert.Equal(1, exitCode)
        Assert.Contains(Path.Combine("numbers", "src", "numbers.buk") + ":3:12: SEM015 [binding] ", error)
        Assert.Contains(" 3 |     return undefinedThing;\n   |            ^^^^^^^^^^^^^^", error.Replace("\r\n", "\n"))
        Assert.DoesNotContain("file1:", error)

        let exitCode, _, error =
            runCompiler
                [ "--diagnostics"
                  "json"
                  "build"
                  manifest
                  "--out"
                  Path.Combine(root, "out") ]

        Assert.Equal(1, exitCode)
        use document = JsonDocument.Parse(error)
        let payload = document.RootElement
        Assert.Equal("buk.cli-diagnostics.v1", payload.GetProperty("schemaVersion").GetString())
        Assert.Equal("diagnostics", payload.GetProperty("failure").GetString())

        let unknown =
            payload.GetProperty("diagnostics").EnumerateArray()
            |> Seq.find (fun item -> item.GetProperty("id").GetString() = "SEM015")

        Assert.Equal(librarySource, unknown.GetProperty("path").GetString())
        Assert.Equal(3, unknown.GetProperty("line").GetInt32())
        Assert.Equal(12, unknown.GetProperty("column").GetInt32())
        Assert.Equal(3, unknown.GetProperty("endLine").GetInt32())
        Assert.Equal(26, unknown.GetProperty("endColumn").GetInt32())
        Assert.Equal("binding", unknown.GetProperty("stage").GetString())
        Assert.Equal(File.ReadAllText(librarySource).IndexOf "undefinedThing", unknown.GetProperty("start").GetInt32())
        Assert.Equal(14, unknown.GetProperty("length").GetInt32())
        Assert.False(String.IsNullOrWhiteSpace(unknown.GetProperty("message").GetString()))
        Assert.Equal(JsonValueKind.Array, unknown.GetProperty("notes").ValueKind)

        // A root error renders against the root entry, not the dependency sharing its file id.
        File.WriteAllText(librarySource, "module Numbers;\nexport func Answer(): i32 {\n    return 7;\n}\n")

        File.WriteAllText(
            appSource,
            "module Main;\nimport Numbers.{Answer};\nexport func Main(): i32 {\n    return missing;\n}\n"
        )

        let exitCode, _, error =
            runCompiler [ "build"; manifest; "--out"; Path.Combine(root, "out") ]

        Assert.Equal(1, exitCode)
        Assert.Contains($"{appSource}:4:12: SEM015 [binding] ", error)

    // HARNESS-HARDEN-001: `resolve --locked` verifies a lock read-only. A missing lock
    // (PRJ023) and a lock stale against a changed dependency (PRJ024) fail with exit 1
    // and leave the lock bytes untouched; plain `resolve` rewrites it; `measure native`
    // never writes it.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``resolve locked verifies the lock without writing it``() =
        let root = Helpers.testArtifactRoot "cli-resolve-locked"
        let library = Path.Combine(root, "numbers")
        let app = Path.Combine(root, "app")
        Directory.CreateDirectory(Path.Combine(library, "src")) |> ignore
        Directory.CreateDirectory(Path.Combine(app, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(library, "buk.toml"),
            "[package]\nname = \"numbers\"\nkind = \"library\"\nroot = \"src\"\n"
        )

        let librarySource = Path.Combine(library, "src", "numbers.buk")
        File.WriteAllText(librarySource, "module Numbers;\nexport func Answer(): i32 {\n    return 42;\n}\n")
        let manifest = Path.Combine(app, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nnumbers = { path = \"../numbers\" }\n"
        )

        File.WriteAllText(
            Path.Combine(app, "src", "main.buk"),
            "module Main;\nimport Numbers.{Answer};\nexport func Main(): i32 {\n    return Answer();\n}\n"
        )

        let lock = Path.Combine(app, "buk.lock")

        let missing, _, missingError =
            runCompilerIn root [ "resolve"; "--locked"; manifest ]

        Assert.Equal(1, missing)
        Assert.Contains("PRJ023", missingError)
        Assert.False(File.Exists lock)

        let buildReport = Path.Combine(root, "build-report.json")

        let buildArguments =
            [ "build"
              manifest
              "--out"
              Path.Combine(root, "out")
              "--report"
              buildReport ]

        let missingBuild, _, missingBuildError =
            runCompilerIn root (buildArguments @ [ "--locked" ])

        Assert.Equal(1, missingBuild)
        Assert.Contains("PRJ023", missingBuildError)
        Assert.False(File.Exists lock)
        use missingReport = JsonDocument.Parse(File.ReadAllText buildReport)
        Assert.Equal("error", missingReport.RootElement.GetProperty("outcome").GetString())

        let resolved, _, _ = runCompilerIn root [ "resolve"; manifest ]
        Assert.Equal(0, resolved)
        Assert.True(File.Exists lock)
        let current, _, _ = runCompilerIn root [ "resolve"; manifest; "--locked" ]
        Assert.Equal(0, current)

        let written = File.ReadAllBytes lock

        let currentBuild, _, currentBuildError =
            runCompilerIn root (buildArguments @ [ "--locked" ])

        Assert.True((currentBuild = 0), currentBuildError)
        Assert.Equal<byte[]>(written, File.ReadAllBytes lock)
        File.WriteAllText(librarySource, "module Numbers;\nexport func Answer(): i32 {\n    return 43;\n}\n")
        let stale, _, staleError = runCompilerIn root [ "resolve"; "--locked"; manifest ]
        Assert.Equal(1, stale)
        Assert.Contains("PRJ024", staleError)
        Assert.Equal<byte[]>(written, File.ReadAllBytes lock)

        let staleBuild, _, staleBuildError =
            runCompilerIn root (buildArguments @ [ "--locked" ])

        Assert.Equal(1, staleBuild)
        Assert.Contains("PRJ024", staleBuildError)
        Assert.Equal<byte[]>(written, File.ReadAllBytes lock)

        // A measurement never writes the lock, even over a stale one.
        runCompilerIn root [ "measure"; "native"; manifest; "--out"; Path.Combine(root, "sample.json") ]
        |> ignore

        Assert.Equal<byte[]>(written, File.ReadAllBytes lock)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``ordinary report preserves source and profile failures and never launches the product``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        let report = Path.Combine(root, "report.json")
        let output = Path.Combine(root, "out")
        let arguments = [ "build"; manifest; "--out"; output; "--report"; report ]

        let profile, _, profileError =
            runCompilerIn root (arguments @ [ "--profile"; "unknown-profile" ])

        Assert.Equal(2, profile)
        Assert.Contains("unsupported", profileError)
        Assert.False(Directory.Exists output)

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; export func Main(): i32 { return missing; }"
        )

        let invalid, _, invalidError = runCompilerIn root arguments
        Assert.Equal(1, invalid)
        Assert.Contains("SEM015", invalidError)
        use invalidReport = JsonDocument.Parse(File.ReadAllText report)
        Assert.Equal("error", invalidReport.RootElement.GetProperty("outcome").GetString())
        Assert.False(Directory.Exists output)
        // Launching this built product would never return. Bound the compiler
        // process and kill its tree on failure, so the regression cannot hang tests.
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), "module Main; export func Main(): i32 { loop {} }")

        let start =
            ProcessStartInfo(
                compiler (),
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        arguments |> List.iter start.ArgumentList.Add
        use child = Process.Start start
        let stdout = child.StandardOutput.ReadToEndAsync()
        let stderr = child.StandardError.ReadToEndAsync()
        let completed = child.WaitForExit(30_000)

        if not completed then
            child.Kill(true)
            child.WaitForExit()

        Assert.True(completed, "ordinary build launched the nonterminating product")
        Assert.True((child.ExitCode = 0), stdout.Result + stderr.Result)
        Assert.True(File.Exists(Path.Combine(output, if OperatingSystem.IsWindows() then "test.exe" else "test")))
        use completedReport = JsonDocument.Parse(File.ReadAllText report)
        Assert.Equal(JsonValueKind.Null, completedReport.RootElement.GetProperty("executionExitCode").ValueKind)

    [<Theory; Trait("Category", "Query")>]
    [<InlineData(true)>]
    [<InlineData(false)>]
    member _.``session request measurement retains work and partial outcomes``(valid: bool) =
        let source =
            if valid then
                "module Main; export func Main(): i32 { return 42; }"
            else
                "module Main; export func Main(): i32 { return missing; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let sample = Path.Combine(root, "requests.json")
        let result = Service.measureSessionRequests manifest sample
        Assert.Equal(valid, Result.isOk result)
        use document = JsonDocument.Parse(File.ReadAllText sample)

        let operations =
            document.RootElement.GetProperty("sessionOperations").EnumerateArray()
            |> Seq.toArray

        Assert.Equal((if valid then 7 else 3), operations.Length)
        Assert.Equal("cold-check", operations[0].GetProperty("label").GetString())
        Assert.Equal("retained-repeat-check", operations[1].GetProperty("label").GetString())
        Assert.Equal(0L, operations[1].GetProperty("executedQueries").GetInt64())
        Assert.True(operations[1].GetProperty("cacheHits").GetInt64() > 0L)

        Assert.Equal(
            operations[0].GetProperty("requestWork").GetRawText(),
            operations[1].GetProperty("requestWork").GetRawText()
        )

        for operation in operations do
            Assert.True(operation.GetProperty("wallMilliseconds").GetDouble() >= 0.0)
            Assert.True(operation.GetProperty("currentThreadAllocatedBytes").GetInt64() >= 0L)

        for operation in
            operations
            |> Array.filter (fun item -> item.GetProperty("label").GetString() <> "released") do
            let phases =
                operation.GetProperty("phases").EnumerateArray()
                |> Seq.map (fun phase ->
                    phase.GetProperty("name").GetString(), phase.GetProperty("callCount").GetInt64())
                |> Map.ofSeq

            Assert.Equal(1L, phases["consumer-imports"])
            Assert.Equal(1L, phases["source-binding"])

            for phase in
                [ "import-library-environment"
                  "import-dependencies"
                  "import-load-closure"
                  "import-selection"
                  "import-overlay"
                  "import-wire-closure"
                  "import-wire-merge" ] do
                Assert.Equal(1L, phases[phase])

            // FRONT5 I1 (whole-closure import layer, members/front5-imports.md): the prepared
            // import layer is a process-wide single-flight product. Each operation prepares it
            // (a miss, or the unadmitted bypass) or is served it (a hit), never both, and a hit
            // runs none of the preparation phases.
            let count name =
                phases |> Map.tryFind name |> Option.defaultValue 0L

            let preparation =
                [ "import-type-catalog"; "import-declarations"; "import-generic-inventory" ]

            if count "import-layer-hit" = 1L then
                Assert.Equal(0L, count "import-layer-miss")
                Assert.Equal(0L, count "import-layer-refusal")

                for phase in preparation do
                    Assert.Equal(0L, count phase)
            else
                Assert.Equal(0L, count "import-layer-hit")
                Assert.True(count "import-layer-miss" + count "import-layer-refusal" <= 1L)

                for phase in preparation do
                    Assert.Equal(1L, count phase)

        let last = Array.last operations

        if valid then
            Assert.Empty(last.GetProperty("phases").EnumerateArray())

            Assert.Equal<string array>(
                [| "cold-check"
                   "retained-repeat-check"
                   "explain-after-check"
                   "retained-repeat-explain"
                   "codegen-after-explain"
                   "retained-repeat-codegen"
                   "released" |],
                operations
                |> Array.map (fun operation -> operation.GetProperty("label").GetString())
            )

            for original, repeated in [ 2, 3; 4, 5 ] do
                Assert.Equal(0L, operations[repeated].GetProperty("executedQueries").GetInt64())
                Assert.True(operations[repeated].GetProperty("cacheHits").GetInt64() > 0L)

                Assert.Equal(
                    operations[original].GetProperty("requestWork").GetRawText(),
                    operations[repeated].GetProperty("requestWork").GetRawText()
                )

            Assert.Equal("released", last.GetProperty("label").GetString())
            Assert.Equal(0, last.GetProperty("retainedBackingGenerations").GetInt32())
            Assert.Equal(0, last.GetProperty("queries").GetArrayLength())
            let defaultSample = Path.Combine(root, "default.json")
            Service.measureSession manifest defaultSample |> Helpers.get
            use ordinary = JsonDocument.Parse(File.ReadAllText defaultSample)
            Assert.DoesNotContain("sessionOperations", ordinary.RootElement.EnumerateObject() |> Seq.map _.Name)
        else
            Assert.Equal("explain-after-check", last.GetProperty("label").GetString())
            Assert.Equal("error", last.GetProperty("outcome").GetString())
            Assert.Contains("SEM015", last.GetProperty("failure").GetString())

    [<Fact; Trait("Category", "Query")>]
    member _.``session request measurement preserves a workspace load failure``() =
        let root = Helpers.testArtifactRoot "measure-load-failure"
        Directory.CreateDirectory root |> ignore
        let sample = Path.Combine(root, "requests.json")

        Assert.True(
            Service.measureSessionRequests (Path.Combine(root, "absent.toml")) sample
            |> Result.isError
        )

        use document = JsonDocument.Parse(File.ReadAllText sample)
        Assert.Equal("error", document.RootElement.GetProperty("outcome").GetString())
        Assert.NotEmpty(document.RootElement.GetProperty("failure").GetString())
        Assert.Equal(0, document.RootElement.GetProperty("sessionOperations").GetArrayLength())

    [<Theory; Trait("Category", "Query"); InlineData(true); InlineData(false)>]
    member _.``edited session measurement compares fresh binding and retained borrow proofs``(valid: bool) =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Answer(): i32 { return 42; } func Stay(): i32 { return 0; } export func Main(): i32 { return Answer() + Stay(); }"

        let replacement = Path.Combine(root, "replacement.buk")

        File.WriteAllText(
            replacement,
            if valid then
                "module Main; func Answer(): i32 { return 43; } func Stay(): i32 { return 0; } export func Main(): i32 { return Answer() + Stay(); }"
            else
                "module Main; export func Main(): i32 { return missing; }"
        )

        let sample = Path.Combine(root, "edit.json")

        let result =
            Service.measureSessionEditRequests "src/main.buk" replacement (Path.Combine(root, "buk.toml")) sample

        Assert.Equal(valid, Result.isOk result)
        use document = JsonDocument.Parse(File.ReadAllText sample)

        let operations =
            document.RootElement.GetProperty("sessionOperations").EnumerateArray()
            |> Seq.toArray

        Assert.Equal("edited-snapshot", operations[6].GetProperty("label").GetString())
        Assert.Equal("edited-fresh-codegen", operations[7].GetProperty("label").GetString())

        Assert.NotEqual<string>(
            operations[0].GetProperty("snapshotIdentity").GetString(),
            operations[7].GetProperty("snapshotIdentity").GetString()
        )

        if valid then
            Assert.Equal("edited-reused-codegen", operations[8].GetProperty("label").GetString())

            Assert.Equal(
                operations[7].GetProperty("snapshotIdentity").GetString(),
                operations[8].GetProperty("snapshotIdentity").GetString()
            )

            Assert.Equal(
                operations[7].GetProperty("requestWork").GetRawText(),
                operations[8].GetProperty("requestWork").GetRawText()
            )

            Assert.NotEqual<string>("not-emitted", document.RootElement.GetProperty("codegenIdentity").GetString())
            Assert.Equal("released", (Array.last operations).GetProperty("label").GetString())
        else
            Assert.Equal(8, operations.Length)
            Assert.Equal("error", operations[7].GetProperty("outcome").GetString())
            Assert.Contains("SEM015", operations[7].GetProperty("failure").GetString())

    [<Theory; Trait("Category", "Query"); InlineData("--edit-member"); InlineData("--edit-source")>]
    member _.``session edit CLI requires both inputs and fresh requests``(flag: string) =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")

        for arguments in
            [ [ "measure"
                "session"
                manifest
                "--out"
                Path.Combine(root, "sample.json")
                "--requests"
                flag
                "unused" ]
              [ "measure"
                "session"
                manifest
                "--out"
                Path.Combine(root, "sample.json")
                "--edit-member"
                "src/main.buk"
                "--edit-source"
                "unused" ] ] do
            let code, _, error = runCompilerIn root arguments
            Assert.Equal(64, code)
            Assert.Contains("session edits require", error)

    // HS5: compiler builds query no source control, so no compiler assembly embeds the source
    // revision (an informational version `1.0.0+<sha>` changes every MVID, and with it the grant
    // identity, on commits that change no compiler source).
    [<Fact>]
    member _.``compiler assemblies embed no source revision``() =
        let assemblies =
            [ typeof<ContentHash>
              typeof<SourceText>
              typeof<Buk.Project.WorkspaceSnapshot>
              typeof<QueryExecutor>
              typeof<Buk.Mir.VerifiedCodegenReady>
              typeof<Buk.Codegen.CodegenUnit>
              typeof<Buk.Backend.Llvm.BackendArtifact>
              typeof<NumericPolicyReportV1> ]
            |> List.map _.Assembly
            |> List.distinct

        Assert.Equal(8, assemblies.Length)

        for assembly in assemblies do
            let version =
                assembly.GetCustomAttributes(typeof<Reflection.AssemblyInformationalVersionAttribute>, false)
                |> Array.exactlyOne
                :?> Reflection.AssemblyInformationalVersionAttribute

            Assert.False(
                version.InformationalVersion.Contains '+',
                $"{assembly.GetName().Name}: {version.InformationalVersion}"
            )

    // HS6: compiler builds are path-independent. The checkout root maps to the fixed root `/_/`
    // in the CodeView PDB path of every compiler assembly and in every PDB document, so two
    // checkouts of the same sources build the same MVIDs and image bytes.
    [<Fact>]
    member _.``compiler assemblies embed no checkout path``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let assemblies =
            [ typeof<ContentHash>
              typeof<SourceText>
              typeof<Buk.Project.WorkspaceSnapshot>
              typeof<QueryExecutor>
              typeof<Buk.Mir.VerifiedCodegenReady>
              typeof<Buk.Codegen.CodegenUnit>
              typeof<Buk.Backend.Llvm.BackendArtifact>
              typeof<NumericPolicyReportV1> ]
            |> List.map _.Assembly
            |> List.distinct

        Assert.Equal(8, assemblies.Length)

        let mapped (path: string) =
            path.StartsWith("/_/", StringComparison.Ordinal)
            && not (path.Contains(repository.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))

        for assembly in assemblies do
            use image =
                new Reflection.PortableExecutable.PEReader(File.OpenRead assembly.Location)

            let codeView =
                image.ReadDebugDirectory()
                |> Seq.filter (fun entry -> entry.Type = Reflection.PortableExecutable.DebugDirectoryEntryType.CodeView)
                |> Seq.exactlyOne
                |> image.ReadCodeViewDebugDirectoryData

            Assert.True(mapped codeView.Path, $"{assembly.GetName().Name}: {codeView.Path}")

            use pdb =
                Reflection.Metadata.MetadataReaderProvider.FromPortablePdbStream(
                    File.OpenRead(Path.ChangeExtension(assembly.Location, ".pdb"))
                )

            let reader = pdb.GetMetadataReader()

            for handle in reader.Documents do
                let name = reader.GetString(reader.GetDocument(handle).Name)
                Assert.True(mapped name, $"{assembly.GetName().Name}: {name}")

            // fsc does not apply --pathmap to the source path of a match-failure node, so a match
            // it cannot prove complete embeds the checkout path as an IL string literal.
            let metadata = Reflection.Metadata.PEReaderExtensions.GetMetadataReader image
            let mutable handle = Reflection.Metadata.Ecma335.MetadataTokens.UserStringHandle 1

            while not handle.IsNil do
                let text = metadata.GetUserString handle

                Assert.False(
                    text.Contains(repository.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase),
                    $"{assembly.GetName().Name} embeds the checkout path in the string \"{text}\": an fsc "
                    + "match-failure node embeds the source path (pathmap does not apply to it); make that "
                    + "match complete without a failure node (nested match or if instead of guarded or-patterns)"
                )

                handle <- Reflection.Metadata.Ecma335.MetadataReaderExtensions.GetNextHandle(metadata, handle)

    // PERF-REDUNDANT-001 T1.1: both measurement producers (the native/ordinary build report and
    // the session sample) write schema buk.measure.v2 with the process's absolute JIT and GC
    // counters. A collection of a higher generation also counts for every lower one.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``measurement reports carry absolute JIT and GC process counters``() =
        let root = Helpers.tempPackage 42
        let manifest = Path.Combine(root, "buk.toml")
        let buildReport = Path.Combine(root, "build-report.json")
        let sessionReport = Path.Combine(root, "session-report.json")

        let built, _, builtError =
            runCompilerIn
                root
                [ "build"
                  manifest
                  "--out"
                  Path.Combine(root, "out")
                  "--report"
                  buildReport ]

        Assert.True((built = 0), builtError)

        let measured, _, measuredError =
            runCompilerIn root [ "measure"; "session"; manifest; "--out"; sessionReport ]

        Assert.True((measured = 0), measuredError)

        for path in [ buildReport; sessionReport ] do
            use document = JsonDocument.Parse(File.ReadAllText path)
            let report = document.RootElement
            Assert.Equal("buk.measure.v2", report.GetProperty("schemaVersion").GetString())
            Assert.True(report.GetProperty("jitCompiledMethods").GetInt64() > 0L, path)
            Assert.True(report.GetProperty("jitMilliseconds").GetDouble() > 0.0, path)
            Assert.True(report.GetProperty("gcPauseMilliseconds").GetDouble() >= 0.0, path)
            let gen0 = report.GetProperty("gcGen0Collections").GetInt32()
            let gen1 = report.GetProperty("gcGen1Collections").GetInt32()
            let gen2 = report.GetProperty("gcGen2Collections").GetInt32()
            Assert.True(gen0 >= gen1 && gen1 >= gen2 && gen2 >= 0, $"{path}: {gen0} {gen1} {gen2}")

    // COMPILE-SCALE-001: `measure native` splits the root package compile into one span per
    // phase (sf-*), each entered once for a package without dependency libraries, and a
    // plain build of the same package produces the same object bytes.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``measure native reports each package compile phase once``() =
        let root = Helpers.testArtifactRoot "cli-measure-phases"
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "numbers.buk"),
            "module Numbers;\ninternal func Answer(): i32 {\n    return 42;\n}\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main;\nimport Numbers.{Answer};\nexport func Main(): i32 {\n    return Answer();\n}\n"
        )

        let sample = Path.Combine(root, "sample.json")
        let measuredOut = Path.Combine(root, "measured")

        let measured, _, measuredError =
            runCompilerWith
                [ "BUK_CACHE_MAX_BYTES", "0" ]
                root
                [ "measure"; "native"; manifest; "--out"; sample; "--build-out"; measuredOut ]

        Assert.True((measured = 0), measuredError)
        use document = JsonDocument.Parse(File.ReadAllText sample)
        Assert.Equal(42, document.RootElement.GetProperty("executionExitCode").GetInt32())

        let calls =
            document.RootElement.GetProperty("phases").EnumerateArray()
            |> Seq.map (fun phase -> phase.GetProperty("name").GetString(), phase.GetProperty("callCount").GetInt32())
            |> Map.ofSeq

        for name in
            [ "sf-import-prepare"
              "sf-parse"
              "sf-bind"
              "sf-hir-lower"
              "sf-hir-verify"
              "sf-mir-lower"
              "sf-mir-instantiate"
              "sf-mir-specialize"
              "sf-mir-primitive"
              "sf-mir-codegen-ready" ] do
            Assert.Equal(Some 1, Map.tryFind name calls)

        // An executable root is not projected, so the library-only span never appears.
        Assert.False(calls.ContainsKey "sf-projection")

        let unreportedOut = Path.Combine(root, "unreported")

        let plain, _, plainError =
            runCompilerWith [ "BUK_CACHE_MAX_BYTES", "0" ] root [ "build"; manifest; "--out"; unreportedOut ]

        Assert.True((plain = 0), plainError)
        let plainOut = Path.Combine(root, "plain")
        let buildReport = Path.Combine(root, "build-report.json")

        let built, _, builtError =
            runCompilerWith
                [ "BUK_CACHE_MAX_BYTES", "0" ]
                root
                [ "build"; manifest; "--out"; plainOut; "--report"; buildReport ]

        Assert.True((built = 0), builtError)
        use reported = JsonDocument.Parse(File.ReadAllText buildReport)
        let report = reported.RootElement
        Assert.Equal("build", report.GetProperty("mode").GetString())
        Assert.Equal("ok", report.GetProperty("outcome").GetString())
        Assert.Equal(JsonValueKind.Null, report.GetProperty("executionExitCode").ValueKind)
        Assert.Equal(JsonValueKind.Null, report.GetProperty("runtimeWallMilliseconds").ValueKind)
        Assert.Equal(0, report.GetProperty("measuredRawLlvmChars").GetInt32())
        Assert.Equal(0, report.GetProperty("measuredLlvmChars").GetInt32())
        Assert.False(File.Exists(Path.ChangeExtension(buildReport, ".raw.ll")))
        Assert.False(File.Exists(Path.ChangeExtension(buildReport, ".optimized.ll")))
        Assert.True(Guid.TryParse(report.GetProperty("operationId").GetString()) |> fst)

        Assert.True(
            DateTimeOffset.Parse(report.GetProperty("startedUtc").GetString())
            <= DateTimeOffset.Parse(report.GetProperty("completedUtc").GetString())
        )

        for field in
            [ "gcAllocatedBytes"
              "estimatedManagedLiveBytes"
              "workingSetBytes"
              "privateMemoryBytes" ] do
            Assert.True(report.GetProperty(field).GetInt64() > 0L, field)

        let objectExtension = if OperatingSystem.IsWindows() then ".obj" else ".o"

        let objects directory =
            NativeSupport.packageObjects directory "app" objectExtension

        let objectBytes directory =
            objects directory |> List.map File.ReadAllBytes

        Assert.Equal<string list>(
            objects measuredOut |> List.map Path.GetFileName,
            objects plainOut |> List.map Path.GetFileName
        )

        Assert.Equal<byte array list>(objectBytes measuredOut, objectBytes plainOut)
        Assert.Equal<byte array list>(objectBytes unreportedOut, objectBytes plainOut)

        let executableName = if OperatingSystem.IsWindows() then "app.exe" else "app"

        Assert.Equal<byte[]>(
            File.ReadAllBytes(Path.Combine(unreportedOut, executableName)),
            File.ReadAllBytes(Path.Combine(plainOut, executableName))
        )

    // COMPILE-SCALE-001: a library with a dependency is compiled through the same package
    // compile, so its phases are spans too, and only a library is projected (sf-projection).
    // The persistent cache is off, so the libraries compile in this process.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``measure native spans a dependency library compile and its projection``() =
        let root = Helpers.testArtifactRoot "cli-measure-library-phases"

        let package (name: string) (kind: string) (dependencies: string) (modulePath: string) (text: string) =
            let directory = Path.Combine(root, name)
            Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

            let entry =
                if kind = "executable" then
                    "entry = \"src/main.buk\"\n"
                else
                    ""

            File.WriteAllText(
                Path.Combine(directory, "buk.toml"),
                $"[package]\nname = \"{name}\"\nkind = \"{kind}\"\nroot = \"src\"\n{entry}{dependencies}"
            )

            File.WriteAllText(Path.Combine(directory, "src", modulePath), text)
            Path.Combine(directory, "buk.toml")

        package "base" "library" "" "base.buk" "module Base;\nexport func Seed(): i32 {\n    return 40;\n}\n"
        |> ignore

        package
            "middle"
            "library"
            "[dependencies]\nbase = { path = \"../base\" }\n"
            "middle.buk"
            "module Middle;\nimport Base.{Seed};\nexport func Answer(): i32 {\n    return Seed() + 2;\n}\n"
        |> ignore

        let manifest =
            package
                "app"
                "executable"
                "[dependencies]\nmiddle = { path = \"../middle\" }\n"
                "main.buk"
                "module Main;\nimport Middle.{Answer};\nexport func Main(): i32 {\n    return Answer();\n}\n"

        let sample = Path.Combine(root, "sample.json")

        let measured, _, measuredError =
            runCompilerWith
                [ "BUK_CACHE_MAX_BYTES", "0" ]
                root
                [ "measure"
                  "native"
                  manifest
                  "--out"
                  sample
                  "--build-out"
                  Path.Combine(root, "out") ]

        Assert.True((measured = 0), measuredError)
        use document = JsonDocument.Parse(File.ReadAllText sample)
        Assert.Equal(42, document.RootElement.GetProperty("executionExitCode").GetInt32())

        let calls =
            document.RootElement.GetProperty("phases").EnumerateArray()
            |> Seq.map (fun phase -> phase.GetProperty("name").GetString(), phase.GetProperty("callCount").GetInt32())
            |> Map.ofSeq

        // The leaf library compiles on its own route; the middle library and the root go
        // through the package compile, and only the middle library is projected.
        Assert.Equal(Some 2, Map.tryFind "sf-parse" calls)
        Assert.Equal(Some 2, Map.tryFind "sf-mir-codegen-ready" calls)
        Assert.Equal(Some 1, Map.tryFind "sf-projection" calls)

    // DIAG-002: a MIR borrow rejection is a source diagnostic (exit 1) whose related spans
    // say what happened there, in human and JSON form alike.
    [<Fact; Trait("Category", "NativeSpine"); Trait("Category", "BorrowCore")>]
    member _.``a borrow conflict renders labelled related spans and exits 1``() =
        let root = Helpers.testArtifactRoot "cli-borrow-labels"
        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore
        let manifest = Path.Combine(root, "buk.toml")

        File.WriteAllText(
            manifest,
            "[package]\nname = \"app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main;\n"
            + "view struct TestView { Value: i32; }\n"
            + "struct Cell { Value: i32; }\n"
            + "func Borrow(source: Cell): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; }\n"
            + "func Reset(change source: Cell) [invalidated_by(source, reset(source))] { source.Value = 42; }\n"
            + "export func Main(): i32 {\n"
            + "    var cell = Cell { Value: 0 };\n"
            + "    let borrowed = Borrow(cell);\n"
            + "    Reset(change cell);\n"
            + "    return borrowed.Value;\n"
            + "}\n"
        )

        let file = Path.Combine("src", "main.buk")

        let exitCode, _, error =
            runCompilerIn root [ "build"; manifest; "--out"; Path.Combine(root, "out") ]

        let error = error.Replace("\r\n", "\n")
        Assert.Equal(1, exitCode)

        Assert.Contains(
            $"{file}:9:5: SEM202 [borrow] 'cell' is reset here while 'borrowed', which borrows from it, is still live",
            error
        )

        Assert.Contains($"  note: {file}:8:5: 'cell' is borrowed here", error)
        Assert.Contains($"  note: {file}:10:5: 'borrowed' is used later here", error)
        Assert.DoesNotContain("related span", error)
        Assert.DoesNotContain("infrastructure", error)

        let exitCode, _, error =
            runCompilerIn
                root
                [ "--diagnostics"
                  "json"
                  "build"
                  manifest
                  "--out"
                  Path.Combine(root, "out") ]

        Assert.Equal(1, exitCode)
        use document = JsonDocument.Parse(error)

        let conflict =
            document.RootElement.GetProperty("diagnostics").EnumerateArray()
            |> Seq.exactlyOne

        let labels =
            conflict.GetProperty("related").EnumerateArray()
            |> Seq.map (fun related -> related.GetProperty("line").GetInt32(), related.GetProperty("label").GetString())
            |> Seq.toList

        Assert.Contains((8, "'cell' is borrowed here"), labels)
        Assert.Contains((10, "'borrowed' is used later here"), labels)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``a package bound without its requested authority reports the grant command``() =
        let root, manifest = kernelApplication kernelMain
        let output = Path.Combine(Path.GetDirectoryName manifest, "out")
        let kernelSources = Helpers.packageSourceFiles (Path.Combine(root, "Std.Kernel"))

        match Service.build manifest output with
        | Error(PackageDiagnostics(sources, [ diagnostic ])) ->
            // The package-level diagnostic carries every member source of the multi-module package.
            Assert.Equal<string list>(kernelSources, sources |> List.map _.SourceFile |> List.sort)
            Assert.Equal("PRJ032", diagnostic.Id)
            Assert.Equal(Project, diagnostic.Category)
            Assert.Equal(None, diagnostic.Range)

            Assert.Equal(
                $"package 'Buk.Std.Kernel' requires a resolved-authority grant for this build graph; run: bukc authority grant {manifest} Buk.Std.Kernel",
                diagnostic.Message
            )

            Assert.Contains("Buk.Std.Kernel needs canonical semantics authority", diagnostic.Notes)

            Assert.Contains(
                diagnostic.Notes,
                fun note -> note.StartsWith("binding Buk.Std.Kernel without it reported", StringComparison.Ordinal)
            )

            Assert.Contains(
                diagnostic.Notes,
                fun note -> note.StartsWith("no grant exists at", StringComparison.Ordinal)
            )
        | result -> failwithf "expected one PRJ032 diagnostic, got %A" result

        Assert.False(File.Exists(Path.Combine(output, "app.exe")))

        // The gate never writes authority; granting is the explicit human step it names.
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName manifest, ".buk")))

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest output |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        // Ordinary application edits preserve the graph grant in both service and CLI.
        let appSource = Path.Combine(Path.GetDirectoryName manifest, "src", "main.buk")
        File.WriteAllText(appSource, File.ReadAllText(appSource).Replace("return 42;", "return 43;"))
        let edited = Service.build manifest output |> Helpers.get
        Assert.Equal(43, Helpers.run edited.ExecutablePath)

        let editedStatus, _, editedError =
            runCompiler [ "build"; manifest; "--out"; output ]

        Assert.True((editedStatus = 0), editedError)

        // A requesting package's private source remains bound and is reported stale.
        let kernelSource =
            Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName manifest), "Std.Kernel", "src", "kernel.buk")

        File.AppendAllText(kernelSource, "\n// bound requesting package source edit")

        match Service.build manifest output with
        | Error(PackageDiagnostics(_, [ diagnostic ])) ->
            Assert.Equal("PRJ032", diagnostic.Id)
            Assert.Contains(diagnostic.Notes, fun note -> note.StartsWith("existing grant", StringComparison.Ordinal))
        | result -> failwithf "expected a stale-grant PRJ032 diagnostic, got %A" result

        let exitCode, _, error = runCompiler [ "build"; manifest; "--out"; output ]
        Assert.Equal(1, exitCode)
        Assert.StartsWith("PRJ032 [project] package 'Buk.Std.Kernel' requires", error)

        // One diagnostic: the suppressed cascade appears only in a note, never as a line of its own.
        let lines =
            error.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.filter (fun line -> not (line.StartsWith(" ", StringComparison.Ordinal)))

        Assert.Equal<string array>([| lines[0] |], lines)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``native builds render HIR and MIR only when requested``() =
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return 42; }"

        let manifest = Path.Combine(root, "buk.toml")
        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.False(artifact.HirText.IsValueCreated)
        Assert.False(artifact.MirText.IsValueCreated)
        Assert.Equal(Service.emitHir manifest |> Helpers.get, artifact.HirText.Value |> Helpers.get)
        Assert.True(artifact.HirText.IsValueCreated)
        Assert.False(artifact.MirText.IsValueCreated)
        Assert.Equal(Service.emitMir manifest |> Helpers.get, artifact.MirText.Value |> Helpers.get)
        Assert.True(artifact.MirText.IsValueCreated)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``an ungranted canonical owner that binds correctly does not fail the build``() =
        let root, manifest = kernelApplication kernelMain
        let memory = Path.Combine(root, "Std.Memory")
        Helpers.copyStdPackage "Std.Memory" memory

        File.AppendAllText(manifest, "memory = { path = \"../Std.Memory\" }\n")

        // Std.Memory owns the canonical BoundsError identity but this build never relies on it.
        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``trusted declarations require authority while builtin protocol spellings do not``() =
        let trusted =
            Helpers.tempSourcePackage
                "module Main; export trusted func Boundary(value: i32): i32 { return value; } export func Main(): i32 { return Boundary(42); }"

        // A bare `trusted` declaration is the suspend-execution primitive, so once granted its
        // un-awaited call is an error no grant fixes: D3-6 (BORROW-CLOSEOUT-002 C9) keeps that
        // SEM230 beside PRJ032 instead of hiding it behind the grant command.
        match Service.emitHir (Path.Combine(trusted, "buk.toml")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let diagnostic =
                diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "PRJ032")

            Assert.Contains("test needs trusted primitives authority", diagnostic.Notes)

            Assert.Equal<string list>([ "PRJ032"; "SEM230" ], diagnostics |> List.map _.Id |> List.sort)
        | result -> failwithf "expected PRJ032 for an ungranted trusted declaration, got %A" result

        // Declaring a builtin protocol name requests canonical meaning but binds as an
        // ordinary declaration without it, so it is not gated.
        let ordinary =
            Helpers.tempSourcePackage "module Main; interface Iterator { } export func Main(): i32 { return 42; }"

        let artifact =
            Service.build (Path.Combine(ordinary, "buk.toml")) (Path.Combine(ordinary, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``an ungranted package keeps its located syntax errors beside the grant command``() =
        let text =
            "module Main; export trusted func Boundary(value: i32): i32 { return value; } export func Main(): i32 { let x: i32 = ; return Boundary(x); }"

        let package = Helpers.tempSourcePackage text

        match Service.emitHir (Path.Combine(package, "buk.toml")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            // The broken `Main` is dropped and the clean `trusted` declaration still binds
            // (DIAG-003 item 1); its authority cascade is what PRJ032 explains (item 6).
            let syntax, rest =
                diagnostics
                |> List.partition (fun diagnostic -> diagnostic.Category = DiagnosticCategory.Syntax)

            Assert.NotEmpty syntax

            for diagnostic in syntax do
                Assert.Equal("syntax", diagnostic.Stage)
                Assert.True(diagnostic.FileId.IsSome)
                Assert.True(diagnostic.Range.IsSome)

            Assert.Contains(
                syntax,
                fun diagnostic -> diagnostic.Range.Value.Start = text.IndexOf("= ;", StringComparison.Ordinal) + 2
            )

            match rest with
            | [ grant ] ->
                Assert.Equal("PRJ032", grant.Id)
                Assert.Contains("test needs trusted primitives authority", grant.Notes)
            | other -> failwithf "expected PRJ032 beside the syntax diagnostics, got %A" other
        | result -> failwithf "expected syntax diagnostics plus PRJ032, got %A" result

    // BORROW-CLOSEOUT-002 C9 D3-6 (CO-R73 shape 2): a binder error that no grant fixes is kept
    // beside PRJ032. The package is bound once more with its requested authority, for the
    // explanation only; what that binding reports again stays located in place. Before, PRJ032
    // replaced it and the user saw only the grant command. The same package without the
    // genuine error keeps the lone PRJ032 (the pins above), and no grant is written.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``an ungranted package keeps a genuine binding error beside the grant command``() =
        let text =
            "module Main; export trusted func Boundary(value: i32): i32 { return value; } export func Main(): i32 { return Boundary(Missing); }"

        let package = Helpers.tempSourcePackage text

        match Service.emitHir (Path.Combine(package, "buk.toml")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            let grant, rest =
                diagnostics |> List.partition (fun diagnostic -> diagnostic.Id = "PRJ032")

            Assert.Contains("test needs trusted primitives authority", (List.exactlyOne grant).Notes)

            let genuine =
                rest
                |> List.find (fun diagnostic -> diagnostic.Range.IsSome && diagnostic.Message.Contains("Missing"))

            Assert.Equal(DiagnosticCategory.Semantic, genuine.Category)
            Assert.Equal(text.IndexOf("Missing", StringComparison.Ordinal), genuine.Range.Value.Start)
        | result -> failwithf "expected the genuine binding error beside PRJ032, got %A" result

        // The explanation's counterfactual binding never writes a grant.
        Assert.False(Directory.Exists(Path.Combine(package, ".buk")))

        // A Std-shaped canonical owner (a dependency library) with a genuine error keeps it too.
        let root, manifest = kernelApplication kernelMain

        let kernelSource =
            Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName manifest), "Std.Kernel", "src", "kernel.buk")

        File.AppendAllText(kernelSource, "\nfunc C9Broken(): i32 { return C9Missing; }\n")

        match Service.build manifest (Path.Combine(root, "out")) with
        | Error(PackageDiagnostics(_, diagnostics)) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "PRJ032")

            Assert.Contains(
                diagnostics,
                fun diagnostic -> diagnostic.Range.IsSome && diagnostic.Message.Contains("C9Missing")
            )
        | result -> failwithf "expected the kernel's genuine error beside PRJ032, got %A" result

    // D1 of the 2026-09-24 review: a Flag whose spelling the parser tables miss would be
    // dropped silently. The arity tables derive from Flag; the command table spells flags,
    // so each spelling there must be a Flag of the arity the parser gives it.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``every Flag spelling is parsed and every command-table flag is a Flag``() =
        let spellings = CommandLine.allFlags |> List.map CommandLine.spelling |> set
        Assert.Equal(22, spellings.Count)
        Assert.Equal<Set<string>>(spellings, Set.union CommandLine.optionFlags CommandLine.switchFlags)
        Assert.Empty(Set.intersect CommandLine.optionFlags CommandLine.switchFlags)

        for command in CommandLine.commands do
            for option in command.Options @ command.RequiredOptions do
                Assert.Contains(option, CommandLine.optionFlags)

            for required in command.RequiredOptions do
                Assert.Contains(required, command.Options)

            for switch in command.Switches do
                Assert.Contains(switch, CommandLine.switchFlags)

        // The parser recognizes every spelling with its arity: `emit hir` accepts only the
        // global --diagnostics and --help, so every other flag reaches the command check and
        // is rejected as not accepted, never as unknown or as a missing value.
        for flag in CommandLine.allFlags do
            let spelling = CommandLine.spelling flag

            let arguments =
                if CommandLine.optionFlags.Contains spelling then
                    [| "emit"; "hir"; "m"; spelling; "json" |]
                else
                    [| "emit"; "hir"; "m"; spelling |]

            match flag, CommandLine.parse arguments with
            | CommandLine.Flag.Diagnostics, CommandLine.Run _
            | CommandLine.Flag.Help, CommandLine.Help -> ()
            | _, CommandLine.UsageError(message, _) -> Assert.Equal($"'emit hir' does not accept '{spelling}'", message)
            | _, outcome -> failwithf "%s: unexpected parse outcome %A" spelling outcome

    // Every non-diagnostic failure category has one exact JSON shape.
    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``JSON failures carry their category fields``() =
        let parse (text: string) =
            use document = JsonDocument.Parse text
            let root = document.RootElement

            root.EnumerateObject()
            |> Seq.map (fun property ->
                property.Name,
                match property.Value.ValueKind with
                | JsonValueKind.Number -> property.Value.GetRawText()
                | _ -> property.Value.GetString())
            |> Seq.toList

        let schema = "schemaVersion", "buk.cli-diagnostics.v1"
        let noSources _ = None

        Assert.Equal<(string * string) list>(
            [ schema
              "failure", "infrastructure"
              "message", "TOOL001 native linker was not found" ],
            Program.failureJson noSources (InfrastructureFailure "TOOL001 native linker was not found")
            |> parse
        )

        Assert.Equal<(string * string) list>(
            [ schema
              "failure", "internal"
              "message", "MIR012 invalid block/local identity" ],
            Program.failureJson noSources (CompilerInvariantFailure "MIR012 invalid block/local identity")
            |> parse
        )

        // Human output and the exit code of an internal compiler error.
        Assert.Equal(5, Program.exitCode (CompilerInvariantFailure "MIR012 invalid block/local identity"))

        Assert.Equal<string list>(
            [ "internal compiler error: MIR012 invalid block/local identity"
              Program.InternalErrorHint ],
            Program.humanFailure noSources (CompilerInvariantFailure "MIR012 invalid block/local identity")
        )

        Assert.Equal(1, Program.exitCode (UserDiagnostics []))
        Assert.Equal(2, Program.exitCode (InfrastructureFailure "TOOL001 native linker was not found"))

        Assert.Equal<(string * string) list>(
            [ schema; "failure", "cancelled" ],
            Program.failureJson noSources CompilationCancelled |> parse
        )

        Assert.Equal<(string * string) list>(
            [ schema
              "failure", "capacity"
              "key", "ParsePackage"
              "limit", "syntax-characters"
              "maximum", "4"
              "observed", "5" ],
            Program.failureJson
                noSources
                (CompilationCapacity
                    { Key = "ParsePackage"
                      Limit = "syntax-characters"
                      Maximum = 4
                      Observed = 5L
                      Location = None })
            |> parse
        )

        Assert.Equal<(string * string) list>(
            [ schema; "failure", "usage"; "message", "'build' requires '--out'" ],
            Program.usageJson "'build' requires '--out'" |> parse
        )

    // BORROW-CORE-001 T2.6 (C08): a function past the relation solve's admission budget is the
    // request's capacity outcome (exit 4), located at that function, on the one-shot build, the
    // explain route and the session API; never an infrastructure or internal failure. Both
    // refusal kinds are pinned: the retained-fact admission limit, and the work budget crossed
    // during the solve (review F1).
    [<Theory; InlineData("relation-retained-facts"); InlineData("relation-work"); Trait("Category", "BorrowCore")>]
    member _.``a function past the relation budget is a located capacity outcome on build explain and session``
        (limit: string)
        =
        let program, maximum =
            match limit with
            | "relation-work" -> RelationSolve.liveSpansProgram RelationSolve.workBudgetSpans, 8388608
            | _ -> RelationSolve.overBudgetProgram RelationSolve.overBudgetStatements, 2097152

        Helpers.withArtifactRoot ("relation-budget-routes-" + limit) (fun root ->
            Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

            File.WriteAllText(
                Path.Combine(root, "buk.toml"),
                "[package]
name = \"relation-budget\"
kind = \"executable\"
root = \"src\"
entry = \"src/main.buk\"
"
            )

            File.WriteAllText(Path.Combine(root, "src", "main.buk"), program)

            let located (text: string) =
                Assert.Contains($"{limit} limit {maximum} exceeded at borrow-relations in function ", text)

                Assert.Contains("/function/Main (source offset ", text)

            let exitCode, _, error = runCompilerIn root [ "build"; "buk.toml"; "--out"; "out" ]
            Assert.Equal(4, exitCode)
            located error
            Assert.DoesNotContain("BND001", error)

            let jsonExit, _, jsonError =
                runCompilerIn root [ "--diagnostics"; "json"; "build"; "buk.toml"; "--out"; "out" ]

            Assert.Equal(4, jsonExit)

            do
                use document = JsonDocument.Parse jsonError
                let payload = document.RootElement
                Assert.Equal("capacity", payload.GetProperty("failure").GetString())
                Assert.Equal(limit, payload.GetProperty("limit").GetString())
                Assert.EndsWith("/function/Main", payload.GetProperty("function").GetString())
                Assert.True(payload.GetProperty("sourceOffset").GetInt32() >= 0)

            let explainExit, _, explainError =
                runCompilerIn root [ "explain"; "borrow"; "buk.toml" ]

            Assert.Equal(4, explainExit)
            located explainError

            let executionExit, _, executionError =
                runCompilerIn root [ "explain"; "execution"; "buk.toml" ]

            Assert.Equal(4, executionExit)
            located executionError

            let session, _ =
                PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

            // The session's diagnostics run the verified MIR spine, where the borrow solve runs.
            match session.Diagnostics() with
            | Error(CompilationCapacity capacity) ->
                Assert.Equal(limit, capacity.Limit)
                Assert.True(capacity.Location.IsSome)
                located ("capacity: " + QueryCapacity.describe capacity)
            | other -> failwithf "expected the relation capacity outcome, got %A" (other |> Result.map List.length))

    [<Fact; Trait("Category", "NativeSpine")>]
    member _.``the CLI writes usage and infrastructure failures as one JSON object``() =
        let exitCode, output, error = runCompiler [ "--diagnostics"; "json"; "build"; "m" ]
        Assert.Equal(Program.UsageExitCode, exitCode)
        Assert.Equal("", output)

        do
            use document = JsonDocument.Parse error
            let payload = document.RootElement
            Assert.Equal("buk.cli-diagnostics.v1", payload.GetProperty("schemaVersion").GetString())
            Assert.Equal("usage", payload.GetProperty("failure").GetString())
            Assert.Equal("'build' requires '--out'", payload.GetProperty("message").GetString())

        // Without the flag the same error is human text followed by the usage summary.
        let exitCode, _, error = runCompiler [ "build"; "m" ]
        Assert.Equal(Program.UsageExitCode, exitCode)
        Assert.StartsWith("bukc: 'build' requires '--out'", error)
        Assert.Contains(CommandLine.usage.Replace("\r\n", "\n"), error.Replace("\r\n", "\n"))

        let root = Helpers.testArtifactRoot "cli-json-infrastructure"
        let header = Path.Combine(root, "missing.h")

        let exitCode, _, error =
            runCompiler
                [ "--diagnostics"
                  "json"
                  "ffi"
                  "bindgen"
                  header
                  "--module"
                  "Missing"
                  "--link"
                  "missing"
                  "--out"
                  Path.Combine(root, "missing.buk") ]

        Assert.Equal(2, exitCode)
        use document = JsonDocument.Parse error
        let payload = document.RootElement
        Assert.Equal("infrastructure", payload.GetProperty("failure").GetString())
        Assert.Equal($"header does not exist: {header}", payload.GetProperty("message").GetString())

    [<Fact; Trait("Category", "Query")>]
    member _.``changed Copy descriptor source produces fresh and retained equivalent current relations``() =
        let source selected =
            $"module Main; view struct H {{ S: Span[u8]; }} func Choose(change left: H, change right: H): H {{ return {selected}; }} func Get[T](change slot: T): T requires T: Copy {{ return slot; }} func Read(s: Span[u8]): u8 {{ return match s.GetChecked(0) {{ .Some(v) => v, .None => 0, }}; }} func Stay(): i32 {{ return 0; }} export func Main(): i32 {{ let a: [u8; 2] = [42; 2]; let b: [u8; 2] = [1; 2]; var l = H {{ S: a.AsSpan() }}; var r = H {{ S: b.AsSpan() }}; var chosen = Choose(change l, change r); return i32.From(Read(Get(change chosen).S)) + Stay(); }}"

        let root = Helpers.tempKernelSourcePackage (source "left")
        let replacement = Path.Combine(root, "replacement.buk")
        File.WriteAllText(replacement, source "right")
        let sample = Path.Combine(root, "edit.json")

        Service.measureSessionEditRequests "src/main.buk" replacement (Path.Combine(root, "buk.toml")) sample
        |> Helpers.get

        use document = JsonDocument.Parse(File.ReadAllText sample)

        let operations =
            document.RootElement.GetProperty("sessionOperations").EnumerateArray()
            |> Seq.toArray

        Assert.Equal("edited-fresh-codegen", operations[7].GetProperty("label").GetString())
        Assert.Equal("edited-reused-codegen", operations[8].GetProperty("label").GetString())

        Assert.NotEqual<string>(
            operations[0].GetProperty("snapshotIdentity").GetString(),
            operations[7].GetProperty("snapshotIdentity").GetString()
        )

        Assert.Equal(
            operations[7].GetProperty("snapshotIdentity").GetString(),
            operations[8].GetProperty("snapshotIdentity").GetString()
        )

        Assert.Equal(
            operations[7].GetProperty("requestWork").GetRawText(),
            operations[8].GetProperty("requestWork").GetRawText()
        )

        Assert.Equal("released", (Array.last operations).GetProperty("label").GetString())

        Assert.NotEqual<string>("not-emitted", document.RootElement.GetProperty("codegenIdentity").GetString())
        File.Copy(replacement, Path.Combine(root, "src", "main.buk"), true)

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "edited-out"))
            |> Helpers.get

        Assert.Equal(1, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``changed Copy descriptor callee invalidates an unchanged caller loan proof``() =
        let source =
            "module Main; view struct H { S: Span[u8]; } func Choose(change left: H, change right: H): H { return left; } func Get[T](change slot: T): T requires T: Copy { return slot; } func Read(s: Span[u8]): u8 { return match s.GetChecked(0) { .Some(v) => v, .None => 0, }; } export func Main(): i32 { let a: [u8; 2] = [42; 2]; var b: [u8; 2] = [1; 2]; var l = H { S: a.AsSpan() }; var r = H { S: b.AsSpan() }; var chosen = Choose(change l, change r); let copied = Get(change chosen); b[0] = 7; return i32.From(Read(copied.S)); }"

        let root = Helpers.tempKernelSourcePackage source

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let snapshotOf (text: string) =
            let admitted =
                Text.admit (Text.fileId (PackageSources.text session.Snapshot.Sources)) (Encoding.UTF8.GetBytes text)
                |> Helpers.get

            let sources =
                PackageSources.replace
                    (PackageSources.primary session.Snapshot.Sources).RelativePath
                    admitted
                    session.Snapshot.Sources
                |> Helpers.get

            { session.Snapshot with
                Sources = sources
                Identity = Text.hash admitted }

        session.CodegenUnit() |> Helpers.get |> ignore
        let unchanged = session.Candidate(snapshotOf source, QueryExecutor(measure = true))
        unchanged.Mir() |> Helpers.get |> ignore

        // Only Choose changes: the live copied descriptor now makes the same write invalid.
        let edited = snapshotOf (source.Replace("{ return left; }", "{ return right; }"))

        let fresh =
            PackageCompilation.sessionFromSnapshot
                LibraryCompilationMemo.shared
                (BuildRequest.ofProcess ())
                (QueryExecutor())
                edited
            |> Helpers.get

        let reused = session.Candidate(edited, QueryExecutor())
        let freshDiagnostics = fresh.Diagnostics() |> Helpers.get
        let reusedDiagnostics = reused.Diagnostics() |> Helpers.get
        Assert.Contains(freshDiagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        Assert.Equal<Diagnostic list>(freshDiagnostics, reusedDiagnostics)

    [<Fact; Trait("Category", "Query"); Trait("Category", "MIR")>]
    member _.``changed Copy descriptor callee forces a miss of the unchanged caller loan proof it reused``() =
        // The non-Kernel variant, where SemanticGeneric certificates hit (POLICY Q6, ruling R44).
        let source =
            "module Main; view struct H { S: Span[u8]; } func Choose(change left: H, change right: H): H { return left; } func Get[T](change slot: T): T requires T: Copy { return slot; } export func Main(): i32 { let a: [u8; 2] = [42; 2]; var b: [u8; 2] = [1; 2]; var l = H { S: a.AsSpan() }; var r = H { S: b.AsSpan() }; var chosen = Choose(change l, change r); let copied = Get(change chosen); b[0] = 7; if copied.S.Count() == 2 { return 42; } return 0; }"

        let root = Helpers.tempSourcePackage source

        let session, _ =
            PackageCompilation.createSession (Path.Combine(root, "buk.toml")) |> Helpers.get

        let snapshotOf (text: string) =
            let admitted =
                Text.admit (Text.fileId (PackageSources.text session.Snapshot.Sources)) (Encoding.UTF8.GetBytes text)
                |> Helpers.get

            let sources =
                PackageSources.replace
                    (PackageSources.primary session.Snapshot.Sources).RelativePath
                    admitted
                    session.Snapshot.Sources
                |> Helpers.get

            { session.Snapshot with
                Sources = sources
                Identity = Text.hash admitted }

        session.CodegenUnit() |> Helpers.get |> ignore
        let unchanged = session.Candidate(snapshotOf source, QueryExecutor(measure = true))
        unchanged.Mir() |> Helpers.get |> ignore

        // Only Choose changes: the live copied descriptor now makes the same write invalid.
        let edited = snapshotOf (source.Replace("{ return left; }", "{ return right; }"))

        let fresh =
            PackageCompilation.sessionFromSnapshot
                LibraryCompilationMemo.shared
                (BuildRequest.ofProcess ())
                (QueryExecutor())
                edited
            |> Helpers.get

        let reused = session.Candidate(edited, QueryExecutor())
        let freshDiagnostics = fresh.Diagnostics() |> Helpers.get
        let reusedDiagnostics = reused.Diagnostics() |> Helpers.get
        Assert.Contains(freshDiagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        // A reused proof of Main would accept it: the seeded candidate's rejection is the forced miss.
        Assert.Equal<Diagnostic list>(freshDiagnostics, reusedDiagnostics)
