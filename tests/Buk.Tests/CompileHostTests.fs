namespace Buk.Tests

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.IO.Pipes
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading.Tasks
open Buk.Compiler
open Buk.Semantics
open Xunit

/// An in-test protocol client and host processes for CompileHostTests (the NativeAOT client
/// and the client-host end-to-end tests are CLIENT's and the integration's).
module internal HostClient =
    /// What a command produced: exit code, stdout text and stderr text.
    type Outcome =
        { Exit: int option
          Stdout: string
          Stderr: string }

    let private sha (bytes: byte array) =
        Convert.ToHexString(SHA256.HashData bytes).ToLowerInvariant()

    /// A private environment for one test root: this process's variables with a private store.
    let environment (root: string) =
        let variables = Dictionary<string, string>(BuildRequest.environmentComparer)

        for entry in BuildRequest.ofProcess().Environment do
            variables[entry.Key] <- entry.Value

        variables["BUK_CACHE_DIR"] <- Path.Combine(root, "cache")
        variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, "keys")
        variables.Remove "BUK_CACHE_MAX_BYTES" |> ignore
        variables

    let withVariable name value (variables: Dictionary<string, string>) =
        let copy = Dictionary<string, string>(variables, BuildRequest.environmentComparer)

        copy[name] <- value
        copy

    let private pairs (variables: Dictionary<string, string>) =
        variables |> Seq.map (fun entry -> entry.Key, entry.Value) |> List.ofSeq

    let private start (arguments: string list) directory (variables: Dictionary<string, string>) =
        let info =
            ProcessStartInfo(
                Helpers.compilerPath (),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = UTF8Encoding false,
                StandardErrorEncoding = UTF8Encoding false,
                WorkingDirectory = directory
            )

        arguments |> List.iter info.ArgumentList.Add
        info.Environment.Clear()

        for entry in variables do
            info.Environment[entry.Key] <- entry.Value

        Process.Start info

    /// The one-shot command with exactly `variables` in `directory`.
    let oneShot (arguments: string list) directory variables =
        use child = start arguments directory variables
        child.StandardInput.Close()
        let output = child.StandardOutput.ReadToEndAsync()
        let error = child.StandardError.ReadToEndAsync()
        child.WaitForExit()

        { Exit = Some child.ExitCode
          Stdout = output.Result
          Stderr = error.Result }

    /// A running `bukc host` on a private pipe; Dispose kills it if it is still running.
    type Host(pipe: string, process': Process) =
        let output = process'.StandardOutput.ReadToEndAsync()
        let error = process'.StandardError.ReadToEndAsync()
        member _.Pipe = pipe
        member _.Process = process'

        /// Waits for the host to exit; its exit code, stdout and stderr.
        member _.Exited(timeout: TimeSpan) =
            if process'.WaitForExit timeout then
                Some(process'.ExitCode, output.Result, error.Result)
            else
                None

        /// Stops the host and returns what it wrote to its own standard error.
        member _.StopAndReadError() =
            if not process'.HasExited then
                process'.Kill true
                process'.WaitForExit()

            error.Result

        interface IDisposable with
            member _.Dispose() =
                if not process'.HasExited then
                    process'.Kill true
                    process'.WaitForExit()

                process'.Dispose()

    let host (root: string) (settings: string list) variables =
        let pipe = "buk-test-" + Guid.NewGuid().ToString("N")
        let child = start ([ "host"; "--pipe"; pipe ] @ settings) root variables
        child.StandardInput.Close()
        new Host(pipe, child)

    /// A connected client of `pipe` (retrying while the host starts).
    let connect (pipe: string) =
        let client =
            new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.CurrentUserOnly)

        client.Connect 30000
        client

    /// Reads frames until the exit frame or the end of the stream.
    let receive (stream: Stream) =
        let stdout = StringBuilder()
        let stderr = StringBuilder()

        let rec loop () =
            match CompileHostProtocol.readFrame stream with
            | Ok None -> None
            | Error problem -> failwithf "malformed host frame: %s" problem
            | Ok(Some payload) ->
                use document = JsonDocument.Parse payload
                let root = document.RootElement

                match root.TryGetProperty "exit" with
                | true, code -> Some(code.GetInt32())
                | false, _ ->
                    let data =
                        CompileHostProtocol.outputText (root.GetProperty("data").GetString())
                        |> Result.defaultWith (failwithf "malformed host output: %s")

                    match root.GetProperty("stream").GetString() with
                    | "stdout" -> stdout.Append data |> ignore
                    | "stderr" -> stderr.Append data |> ignore
                    | other -> failwithf "unknown stream %s" other

                    loop ()

        let exit = loop ()

        { Exit = exit
          Stdout = stdout.ToString()
          Stderr = stderr.ToString() }

    /// Sends one request frame and returns the host's answer; a host that does not answer within
    /// `limit` fails the test instead of hanging it.
    let sendFrameWithin (limit: TimeSpan) pipe (payload: byte array) =
        use client = connect pipe
        CompileHostProtocol.writeFrame client payload
        let answer = Helpers.dedicated (fun () -> receive client)

        if not (answer.Wait limit) then
            failwith "the host never answered the request"

        answer.Result

    let sendFrame pipe payload =
        sendFrameWithin (TimeSpan.FromMinutes 10.0) pipe payload

    /// The command through the host with exactly `variables` in `directory`.
    let hosted (host: Host) (arguments: string list) directory variables =
        sendFrame host.Pipe (CompileHostProtocol.requestFrame arguments directory (pairs variables))

    // Every process signs the interfaces it writes with its own ephemeral projection signer, so
    // two one-shot builds already differ in each .bki's signing authority. Interfaces are compared
    // after resealing them with one signer: every section and the public contract stay exact.
    let private signer = fst (ProjectionAuthority.createEphemeral ())

    let private comparable (path: string) =
        if path.EndsWith(".bki", StringComparison.Ordinal) then
            Projection.readImage path
            |> Result.bind (Projection.reseal signer)
            |> Result.map Projection.imageBytes
            |> Result.mapError (sprintf "%s: %A" path)
            |> Helpers.get
        else
            File.ReadAllBytes path

    /// SHA-256 of every file under `directory` by relative path (empty when it does not exist).
    let contents (directory: string) =
        if Directory.Exists directory then
            Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            |> Array.map (fun path -> Path.GetRelativePath(directory, path), sha (comparable path))
            |> Array.sortBy fst
            |> List.ofArray
        else
            []

    /// Runs `arguments` one-shot, then through the host, with the same directory, environment and
    /// output directory, and asserts equal exit codes, stdout, stderr and output bytes.
    let assertParity (host: Host) label (arguments: string list) directory variables (output: string option) =
        let clean () =
            output
            |> Option.iter (fun path ->
                if Directory.Exists path then
                    Directory.Delete(path, true))

        clean ()
        let expected = oneShot arguments directory variables
        let expectedFiles = output |> Option.map contents
        clean ()
        let actual = hosted host arguments directory variables
        let actualFiles = output |> Option.map contents

        Assert.True(
            (expected = actual),
            $"{label}: host differs from one-shot\none-shot: %A{expected}\nhost: %A{actual}"
        )

        Assert.True((expectedFiles = actualFiles), $"{label}: output bytes differ")
        actual

[<Trait("Slice", "cli"); Trait("Category", "CompileHost")>]
type CompileHostTests() =
    static let file (directory: string) (name: string) (bytes: byte array) =
        let path = Path.Combine(directory, name)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllBytes(path, bytes)

    static let ascii (text: string) = Encoding.ASCII.GetBytes text

    // A package whose build needs a linker and nothing else.
    static let package root name (body: string) =
        let directory = Path.Combine(root, name)
        Directory.CreateDirectory(Path.Combine(directory, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(directory, "buk.toml"),
            $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"
        )

        File.WriteAllText(Path.Combine(directory, "src", "main.buk"), body)
        directory

    [<Fact>]
    member _.``the pipe identity follows the R31 fixtures``() =
        let root = Helpers.testArtifactRoot "host-identity"
        let r2r = Path.Combine(root, "r2r")
        file r2r "ready-to-run.json" (ascii "{\"schemaVersion\":1,\"fixture\":\"r2r\"}")
        file r2r "bukc-host.exe" (ascii "H")
        Assert.Equal("47041f529ec5b874", CompileHostProtocol.imageIdentity r2r)

        let il = Path.Combine(root, "il")

        for name, text in
            [ "a.dll", "A"
              "B.dll", "B"
              "c.json", "{}"
              "bukc-host.exe", "H"
              "notes.txt", "X"
              Path.Combine("sub", "d.dll"), "D" ] do
            file il name (ascii text)

        Assert.Equal("70c8e2005999ef28", CompileHostProtocol.imageIdentity il)

        Assert.Equal($"buk-{CompileHostProtocol.userIdentity ()}-47041f529ec5b874", CompileHostProtocol.pipeName r2r)

        if OperatingSystem.IsWindows() then
            Assert.StartsWith("S-1-5-", CompileHostProtocol.userIdentity ())

    [<Fact>]
    member _.``requests and frames decode exactly``() =
        let variables = [ "PATH", "p"; "BUK_X", "ü" ]
        let cwd = Path.GetFullPath "."

        let decoded =
            CompileHostProtocol.requestFrame [ "build"; "a b"; "--out"; "o" ] cwd variables
            |> CompileHostProtocol.decodeRequest
            |> Helpers.get

        Assert.Equal<string list>([ "build"; "a b"; "--out"; "o" ], decoded.Arguments)
        Assert.Equal(cwd, decoded.WorkingDirectory)
        Assert.Equal("ü", decoded.Environment["BUK_X"])

        let rejected (text: string) =
            Assert.True(Result.isError (CompileHostProtocol.decodeRequest (Encoding.UTF8.GetBytes text)), text)

        let cwdJson = JsonSerializer.Serialize cwd
        rejected "[]"
        rejected "{"
        rejected $"{{\"argv\":[],\"cwd\":{cwdJson}}}"
        rejected $"{{\"argv\":[1],\"cwd\":{cwdJson},\"env\":{{}}}}"
        rejected "{\"argv\":[],\"cwd\":\"relative\",\"env\":{}}"
        rejected $"{{\"argv\":[],\"cwd\":{cwdJson},\"env\":{{}},\"stdin\":\"\"}}"
        rejected $"{{\"argv\":[],\"cwd\":{cwdJson},\"env\":{{\"A\":1}}}}"

        if OperatingSystem.IsWindows() then
            rejected $"{{\"argv\":[],\"cwd\":{cwdJson},\"env\":{{\"Path\":\"a\",\"PATH\":\"b\"}}}}"

        // Each member once; strings that are not valid UTF-16 (an escaped unpaired surrogate)
        // anywhere in argv, cwd or env refuse the request (R46).
        rejected $"{{\"argv\":[],\"argv\":[\"build\"],\"cwd\":{cwdJson},\"env\":{{}}}}"
        rejected $"{{\"argv\":[\"\\ud800\"],\"cwd\":{cwdJson},\"env\":{{}}}}"
        rejected $"{{\"argv\":[\"a\\udc00b\"],\"cwd\":{cwdJson},\"env\":{{}}}}"
        rejected $"{{\"argv\":[],\"cwd\":{cwdJson},\"env\":{{\"\\udc00\":\"x\"}}}}"
        rejected $"{{\"argv\":[],\"cwd\":{cwdJson},\"env\":{{\"X\":\"\\ud800\"}}}}"
        let openCwd = cwdJson.Substring(0, cwdJson.Length - 1)
        rejected $"{{\"argv\":[],\"cwd\":{openCwd}\\ud800\",\"env\":{{}}}}"

        // Invalid UTF-8 inside a string.
        let invalidUtf8 =
            Array.concat
                [ Encoding.UTF8.GetBytes "{\"argv\":[\""
                  [| 0xFFuy; 0xFEuy |]
                  Encoding.UTF8.GetBytes $"\"],\"cwd\":{cwdJson},\"env\":{{}}}}" ]

        Assert.True(Result.isError (CompileHostProtocol.decodeRequest invalidUtf8))

        // Frame lengths: 0 and above 16 MiB are refused; a short stream is an error.
        let frame (length: uint32) =
            let header = Array.zeroCreate<byte> 4
            Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(), length)
            new MemoryStream(header)

        Assert.True(Result.isError (CompileHostProtocol.readFrame (frame 0u)))
        Assert.True(Result.isError (CompileHostProtocol.readFrame (frame 16777217u)))
        Assert.True(Result.isError (CompileHostProtocol.readFrame (frame 5u)))
        Assert.Equal(Ok None, CompileHostProtocol.readFrame (new MemoryStream()))

        // Output keeps write order, joins one stream's consecutive writes and never splits a
        // surrogate pair across frames.
        let output = HostOutput()
        let out = output.Writer "stdout"
        let err = output.Writer "stderr"
        out.Write "a"
        out.WriteLine "b"
        err.Write 'c'
        out.Write(String('x', CompileHostProtocol.MaximumDataChars - 1) + "😀" + "y")
        // Unpaired surrogates reach the client exactly (base64 of UTF-16LE code units, R46).
        // Built from chars: F# string literals do not keep unpaired surrogates.
        let lone = String [| 'a'; '\uD800'; 'b'; '\uDC00' |]
        err.Write lone
        err.Write '\uD83D'

        let frames =
            output.Frames()
            |> List.map (fun payload ->
                use document = JsonDocument.Parse(payload: byte array)

                document.RootElement.GetProperty("stream").GetString(),
                document.RootElement.GetProperty("data").GetString()
                |> CompileHostProtocol.outputText
                |> Helpers.get)

        Assert.Equal(5, frames.Length)
        Assert.Equal(("stdout", "ab" + Environment.NewLine), frames[0])
        Assert.Equal(("stderr", "c"), frames[1])
        Assert.Equal(CompileHostProtocol.MaximumDataChars - 1, (snd frames[2]).Length)
        Assert.Equal("😀y", snd frames[3])
        Assert.Equal("stderr", fst frames[4])
        Assert.Equal<char>(Array.append (lone.ToCharArray()) [| '\uD83D' |], (snd frames[4]).ToCharArray())
        Assert.True(Result.isError (CompileHostProtocol.outputText "AA=="))
        Assert.True(Result.isError (CompileHostProtocol.outputText "not base64"))

    [<Fact; Trait("Category", "Native"); Trait("Category", "Corpus")>]
    member _.``the host equals one-shot over corpus cases and the CLI surface``() =
        let root = Helpers.testArtifactRoot "host-parity"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables

        let cases =
            [ "run/", 8; "fail/", 8; "check/", 4 ]
            |> List.collect (fun (prefix, count) ->
                let matching =
                    Corpus.discover ()
                    |> List.filter (fun case -> case.StartsWith(prefix, StringComparison.Ordinal))

                let stride = max 1 (matching.Length / count)

                matching
                |> List.indexed
                |> List.filter (fun (index, _) -> index % stride = 0)
                |> List.truncate count
                |> List.map snd)

        Assert.Equal(20, cases.Length)

        for path in cases do
            let casePath = Path.Combine(Corpus.directory (), path)

            let case =
                Corpus.headerFile casePath
                |> File.ReadAllText
                |> Corpus.parse
                |> Result.mapError (failwithf "%s: %s" path)
                |> Helpers.get

            let directory =
                Path.Combine(root, "cases", path.Replace('/', '-').Replace(".buk", ""))

            Directory.CreateDirectory directory |> ignore
            Corpus.writePackage directory casePath case |> ignore
            let output = Path.Combine(directory, "out")

            HostClient.assertParity host path [ "build"; "buk.toml"; "--out"; "out" ] directory variables (Some output)
            |> ignore

            match case.Mode with
            | Corpus.Fail ->
                HostClient.assertParity
                    host
                    path
                    [ "build"; "buk.toml"; "--out"; "out"; "--diagnostics"; "json" ]
                    directory
                    variables
                    (Some output)
                |> ignore
            | Corpus.Check ->
                HostClient.assertParity host path [ "facts"; "check"; "buk.toml" ] directory variables None
                |> ignore
            | Corpus.Run -> ()

        // CLI surface outside builds: help, usage errors, emit and explain.
        let plain =
            package root "surface" "module Main; export func Main(): i32 { return 42; }"

        for arguments in
            [ [ "--help" ]
              [ "build"; "buk.toml" ]
              [ "explain"; "ownership"; "a"; "b"; "c" ]
              [ "emit"; "hir"; "buk.toml" ]
              [ "emit"; "llvm"; "buk.toml" ]
              [ "explain"; "ownership"; "buk.toml" ]
              [ "resolve"; "buk.toml" ]
              [ "build"; "missing.toml"; "--out"; "out" ] ] do
            HostClient.assertParity host (String.concat " " arguments) arguments plain variables None
            |> ignore

        Assert.Equal(None, host.Exited TimeSpan.Zero)

    // BORROW-CORE-001 T2.6: the relation budget's capacity outcome through the host equals
    // one-shot: exit 4, located at the function.
    [<Theory; InlineData("relation-retained-facts"); InlineData("relation-work"); Trait("Category", "BorrowCore")>]
    member _.``the host reports a function past the relation budget as one-shot does``(limit: string) =
        let root = Helpers.testArtifactRoot ("host-relation-budget-" + limit)
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables

        let directory =
            package
                root
                "budget"
                (match limit with
                 | "relation-work" -> RelationSolve.liveSpansProgram RelationSolve.workBudgetSpans
                 | _ -> RelationSolve.overBudgetProgram RelationSolve.overBudgetStatements)

        let outcome =
            HostClient.assertParity
                host
                "relation budget"
                [ "build"; "buk.toml"; "--out"; "out" ]
                directory
                variables
                (Some(Path.Combine(directory, "out")))

        Assert.Equal(Some 4, outcome.Exit)
        Assert.Contains($"{limit} limit ", outcome.Stderr)
        Assert.Contains("exceeded at borrow-relations in function ", outcome.Stderr)
        Assert.Equal(None, host.Exited TimeSpan.Zero)

    [<Fact; Trait("Category", "Native"); Trait("Category", "Dogfood")>]
    member _.``the host equals one-shot for bsum, Rift and Weave``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "host-dogfood"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables

        for package in [ "dogfood/bsum"; "dogfood/Rift"; "dogfood/Weave" ] do
            let manifest = TrackedPackages.copy repository package

            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get
            |> ignore

            let directory = Path.GetDirectoryName manifest
            let output = Path.Combine(directory, "out")

            // Cold for the host, then warm (the second request reuses the host's memory).
            for _ in 1..2 do
                let outcome =
                    HostClient.assertParity
                        host
                        package
                        [ "build"; "buk.toml"; "--out"; "out" ]
                        directory
                        variables
                        (Some output)

                Assert.True((outcome.Exit = Some 0), outcome.Stderr)

    [<Fact; Trait("Category", "Native")>]
    member _.``a disconnected request is cancelled and a retry equals one-shot``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "host-cancel"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables
        let manifest = TrackedPackages.copy repository "dogfood/bsum"

        Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
        |> Helpers.get
        |> ignore

        let bsum = Path.GetDirectoryName manifest

        let queued =
            package root "queued" "module Main; export func Main(): i32 { return 42; }"

        let build output =
            [ "build"; "buk.toml"; "--out"; output ]

        let abandon arguments directory =
            use client = HostClient.connect host.Pipe

            CompileHostProtocol.requestFrame
                arguments
                directory
                (variables |> Seq.map (fun entry -> entry.Key, entry.Value))
            |> CompileHostProtocol.writeFrame client

        // A request that disconnects while an earlier one (a cold bsum build) runs never runs.
        let first =
            Helpers.dedicated (fun () -> HostClient.hosted host (build "first") bsum variables)

        Threading.Thread.Sleep 500
        abandon (build "out") queued
        Assert.Equal(Some 0, first.Result.Exit)
        Assert.False(Directory.Exists(Path.Combine(queued, "out")))

        // A running request that disconnects is cancelled; the host keeps serving, and the retry
        // equals one-shot.
        abandon (build "out") bsum
        // Requests run one at a time, so this answer follows the abandoned request's end.
        Assert.Equal(Some 0, (HostClient.hosted host [ "--help" ] bsum variables).Exit)

        let outcome =
            HostClient.assertParity host "retry" (build "out") bsum variables (Some(Path.Combine(bsum, "out")))

        Assert.Equal(Some 0, outcome.Exit)
        Assert.Equal(None, host.Exited TimeSpan.Zero)

    [<Fact; Trait("Category", "Native")>]
    member _.``requests for two workspaces queue and both equal one-shot``() =
        let root = Helpers.testArtifactRoot "host-workspaces"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables

        let workspaces =
            [ package root "first" "module Main; export func Main(): i32 { return 1; }"
              package root "second" "module Main; export func Main(): i32 { return 2; }" ]

        let arguments = [ "build"; "buk.toml"; "--out"; "out" ]

        let expected =
            workspaces
            |> List.map (fun directory -> HostClient.oneShot arguments directory variables)

        for directory in workspaces do
            Directory.Delete(Path.Combine(directory, "out"), true)

        let actual =
            workspaces
            |> List.map (fun directory -> Task.Run(fun () -> HostClient.hosted host arguments directory variables))
            |> List.map _.Result

        Assert.Equal<HostClient.Outcome list>(expected, actual)

        for directory, exit in List.zip workspaces [ 1; 2 ] do
            Assert.Equal(
                exit,
                // `.exe` on Windows; elsewhere the one output with an execute bit (PERF-VERIFY-001 T3.15).
                Helpers.run (
                    Directory.GetFiles(Path.Combine(directory, "out"))
                    |> Array.filter (fun path ->
                        if OperatingSystem.IsWindows() then
                            path.EndsWith(".exe", StringComparison.Ordinal)
                        else
                            File.GetUnixFileMode path &&& UnixFileMode.UserExecute <> UnixFileMode.None)
                    |> Array.exactlyOne
                )
            )

    [<Fact; Trait("Category", "Native")>]
    member _.``a grant revoked between requests fails the second request``() =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory
        let root = Helpers.testArtifactRoot "host-grant"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables
        let manifest = TrackedPackages.copy repository "dogfood/bsum"
        let directory = Path.GetDirectoryName manifest

        let grant =
            Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
            |> Helpers.get

        let arguments = [ "build"; "buk.toml"; "--out"; "out" ]
        let output = Some(Path.Combine(directory, "out"))

        let granted =
            HostClient.assertParity host "granted" arguments directory variables output

        Assert.Equal(Some 0, granted.Exit)
        File.Delete grant

        let revoked =
            HostClient.assertParity host "revoked" arguments directory variables output

        Assert.Equal(Some 1, revoked.Exit)
        Assert.Contains("PRJ032", revoked.Stderr)

    [<Fact; Trait("Category", "Native")>]
    member _.``each request finds its linker on its own PATH``() =
        let root = Helpers.testArtifactRoot "host-path"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables

        let directory =
            package root "linked" "module Main; export func Main(): i32 { return 42; }"

        let arguments = [ "build"; "buk.toml"; "--out"; "out" ]
        let output = Some(Path.Combine(directory, "out"))
        Assert.Equal(Some 0, (HostClient.assertParity host "found" arguments directory variables output).Exit)

        // A PATH whose first lld-link.exe is another program: the request links with that one.
        let tools = Path.Combine(root, "tools")
        Directory.CreateDirectory tools |> ignore

        let other =
            if OperatingSystem.IsWindows() then
                File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(tools, "lld-link.exe"))
                HostClient.withVariable "PATH" (tools + ";" + Environment.SystemDirectory) variables
            else
                HostClient.withVariable "PATH" tools variables

        let substituted =
            HostClient.assertParity host "substituted" arguments directory other output

        Assert.NotEqual(Some 0, substituted.Exit)
        Assert.Equal(Some 0, (HostClient.assertParity host "restored" arguments directory variables output).Exit)

    // PERF-PRODUCTS-001 R53: a product the host serves from its memory is published to a request
    // store that lacks it, so requests with different stores end with the entries one-shot builds
    // leave, and `prepare` through the host fills its request's store.
    [<Fact; Trait("Category", "Native")>]
    member _.``each request's store receives what the host serves from memory``() =
        let root = Helpers.testArtifactRoot "host-stores"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables
        let library = Path.Combine(root, "lib")
        let app = Path.Combine(root, "app")
        file library "buk.toml" (ascii "[package]\nname = \"host-lib\"\nkind = \"library\"\nroot = \"src\"\n")
        file library "src/lib.buk" (ascii "module Host.Lib; export func Value(): i32 { return 40; }")

        file
            app
            "buk.toml"
            (ascii
                "[package]\nname = \"host-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nlib = { path = \"../lib\" }\n")

        file
            app
            "src/main.buk"
            (ascii "module Main; import Host.Lib.{Value}; export func Main(): i32 { return Value() + 2; }")

        let storeOf label = Path.Combine(root, "store-" + label)

        let inStore label =
            HostClient.withVariable "BUK_CACHE_DIR" (storeOf label) variables

        let entries label =
            let directory = LibraryArtifactStore.entriesDirectory (storeOf label)

            if Directory.Exists directory then
                Directory.GetFiles(directory, "*.entry")
                |> Array.map Path.GetFileName
                |> Array.sort
            else
                [||]

        // Link receipts are keyed by the linker's environment, which names the store.
        let products label =
            entries label
            |> Array.filter (fun name -> not (name.StartsWith("link-", StringComparison.Ordinal)))

        let libraries label =
            entries label
            |> Array.filter (fun name -> Path.GetFileNameWithoutExtension(name).Length = 64)

        let build = [ "build"; "buk.toml"; "--out"; "out" ]
        Assert.Equal(Some 0, (HostClient.oneShot build app (inStore "one-shot")).Exit)
        Assert.Equal(Some 0, (HostClient.hosted host build app (inStore "first")).Exit)
        Assert.Equal(Some 0, (HostClient.hosted host build app (inStore "second")).Exit)
        Assert.NotEmpty(libraries "one-shot")
        Assert.Equal<string array>(products "one-shot", products "first")
        Assert.Equal<string array>(products "one-shot", products "second")

        let prepared =
            HostClient.hosted host [ "prepare"; Path.Combine(library, "buk.toml") ] root (inStore "prepared")

        Assert.Equal(Some 0, prepared.Exit)
        Assert.Equal<string array>(libraries "one-shot", libraries "prepared")

    // PERF-PRODUCTS-001 R55: a request whose client disconnects while its child runs (a measured
    // program that never ends) kills the child's process tree, so the host is free for the next
    // request within a bound.
    [<Fact; Trait("Category", "Native")>]
    member _.``a cancelled request ends its running child and frees the host``() =
        let root = Helpers.testArtifactRoot "host-child-cancel"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables
        let name = "hang" + Guid.NewGuid().ToString("N").Substring(0, 12)

        let directory =
            package
                root
                name
                "module Main; export func Main(): i32 { let i = 0; var j = 0; while i < 1 { j = j + 1; if j > 1000 { j = 0; } } return i; }"

        let running () =
            let found = Process.GetProcessesByName name
            let count = found.Length

            for item in found do
                item.Dispose()

            count

        do
            use client = HostClient.connect host.Pipe

            CompileHostProtocol.requestFrame
                [ "measure"; "native"; "buk.toml"; "--out"; "sample.json" ]
                directory
                (variables |> Seq.map (fun entry -> entry.Key, entry.Value))
            |> CompileHostProtocol.writeFrame client

            let deadline = DateTime.UtcNow.AddMinutes 2.0

            while running () = 0 && DateTime.UtcNow < deadline do
                Threading.Thread.Sleep 50

            Assert.True(running () > 0, "the measured program never started")

        // The client is gone: the next request is answered and the program has ended.
        let next =
            HostClient.sendFrameWithin
                (TimeSpan.FromSeconds 60.0)
                host.Pipe
                (CompileHostProtocol.requestFrame
                    [ "--help" ]
                    root
                    (variables |> Seq.map (fun entry -> entry.Key, entry.Value)))

        Assert.Equal(Some 0, next.Exit)
        Assert.Equal(0, running ())
        Assert.Equal(None, host.Exited TimeSpan.Zero)

    [<Fact; Trait("Category", "Native")>]
    member _.``the host exits after a request above its heap ceiling``() =
        let root = Helpers.testArtifactRoot "host-ceiling"
        let variables = HostClient.environment root
        use host = HostClient.host root [ "--heap-ceiling"; "1" ] variables

        let directory =
            package root "ceiling" "module Main; export func Main(): i32 { return 42; }"

        let outcome =
            HostClient.hosted host [ "build"; "buk.toml"; "--out"; "out" ] directory variables

        Assert.Equal(Some 0, outcome.Exit)

        match host.Exited(TimeSpan.FromSeconds 30.0) with
        | Some(code, _, _) -> Assert.Equal(0, code)
        | None -> failwith "the host kept running above its heap ceiling"

    [<Theory; InlineData(false); InlineData(true)>]
    member _.``the host preserves its serving parent console snapshot over client inputs``(parentHasConsole: bool) =
        let pipe = "buk-test-" + Guid.NewGuid().ToString("N")
        let cwd = Path.GetFullPath(Helpers.testArtifactRoot "host-parent-console")
        use error = new StringWriter()

        let host =
            { BuildRequest.ofProcess () with
                ParentHasConsole = parentHasConsole
                Error = error }

        let options =
            { Pipe = pipe
              IdleTimeout = TimeSpan.FromMinutes 1.0
              HeapCeilingBytes = 1L }

        let execute (request: BuildRequest) =
            Assert.Equal(parentHasConsole, request.ParentHasConsole)

            let start =
                ProcessStartInfo(if OperatingSystem.IsWindows() then "cmd.exe" else "/bin/sh")

            ChildProcess.prepare request start
            Assert.Equal(not parentHasConsole, start.CreateNoWindow)

            request.Output.Write(
                if request.ParentHasConsole then
                    "associated"
                else
                    "detached"
            )

            Ok 0

        let served = Helpers.dedicated (fun () -> CompileHost.serve host options execute)

        let client =
            HostClient.sendFrame
                pipe
                (CompileHostProtocol.requestFrame
                    [ "probe" ]
                    cwd
                    [ "ParentHasConsole", (not parentHasConsole).ToString()
                      "PATH", Environment.GetEnvironmentVariable "PATH" ])

        Assert.Equal(Some 0, client.Exit)
        Assert.Equal((if parentHasConsole then "associated" else "detached"), client.Stdout)
        Assert.Equal("", client.Stderr)
        Assert.True(served.Wait(TimeSpan.FromSeconds 30.0), "the one-request host did not stop")
        Assert.Equal(0, served.Result)

    [<Fact>]
    member _.``an unhandled exception ends its connection without an exit frame and leaves the host``() =
        let pipe = "buk-test-" + Guid.NewGuid().ToString("N")
        let cwd = Path.GetFullPath(Helpers.testArtifactRoot "host-crash")

        // The server with a stand-in for Program.execute: one request writes and succeeds, the
        // other leaves with an exception.
        let execute (request: BuildRequest) =
            match request.Arguments with
            | [ "crash" ] ->
                request.Output.Write "partial"
                Error(Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(InvalidOperationException "boom"))
            | _ ->
                request.Output.Write "ok"
                Ok 0

        use error = new StringWriter()

        let options =
            { Pipe = pipe
              IdleTimeout = TimeSpan.FromMinutes 1.0
              HeapCeilingBytes = Int64.MaxValue }

        let served =
            Helpers.dedicated (fun () ->
                try
                    Ok(
                        CompileHost.serve
                            { BuildRequest.ofProcess () with
                                Error = error }
                            options
                            execute
                    )
                with problem ->
                    Error problem)

        let send arguments =
            HostClient.sendFrame pipe (CompileHostProtocol.requestFrame arguments cwd [])

        Assert.Equal(
            { HostClient.Exit = Some 0
              HostClient.Stdout = "ok"
              HostClient.Stderr = "" },
            send [ "first" ]
        )
        // No frame of the failed request reaches its client, which then runs the command one-shot.
        Assert.Equal(
            { HostClient.Exit = None
              HostClient.Stdout = ""
              HostClient.Stderr = "" },
            send [ "crash" ]
        )

        match served.Result with
        | Error(:? InvalidOperationException as problem) -> Assert.Equal("boom", problem.Message)
        | other -> failwithf "the host survived an unhandled exception: %A" other

    [<Fact>]
    member _.``host settings must be positive whole numbers``() =
        for flag, value in [ "--idle-timeout", "0"; "--heap-ceiling", "-1"; "--idle-timeout", "1.5" ] do
            use output = new StringWriter()
            use error = new StringWriter()

            let request =
                { BuildRequest.ofProcess () with
                    Arguments = [ "host"; flag; value ]
                    Output = output
                    Error = error
                    Warnings = RequestWarnings error }

            Assert.Equal(Ok Program.UsageExitCode, Program.execute request |> Result.mapError string)
            Assert.StartsWith($"bukc: '{flag}' must be a positive whole number, not '{value}'", error.ToString())
            Assert.Equal("", output.ToString())

    [<Fact>]
    member _.``an idle host exits``() =
        let root = Helpers.testArtifactRoot "host-idle"

        use host =
            HostClient.host root [ "--idle-timeout"; "1" ] (HostClient.environment root)

        match host.Exited(TimeSpan.FromSeconds 30.0) with
        | Some(code, _, _) -> Assert.Equal(0, code)
        | None -> failwith "the idle host kept running"

    [<Fact>]
    member _.``a host that served a request exits after its idle timeout``() =
        let root = Helpers.testArtifactRoot "host-idle-served"
        let variables = HostClient.environment root
        use host = HostClient.host root [ "--idle-timeout"; "2" ] variables
        Assert.Equal(Some 0, (HostClient.hosted host [ "--help" ] root variables).Exit)

        match host.Exited(TimeSpan.FromSeconds 30.0) with
        | Some(code, _, _) -> Assert.Equal(0, code)
        | None -> failwith "the host kept running after its last request"

    [<Fact>]
    member _.``cache clean through the host clears the store and ends the host``() =
        let root = Helpers.testArtifactRoot "host-clean"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables
        let entries = LibraryArtifactStore.entriesDirectory (Path.Combine(root, "cache"))
        Directory.CreateDirectory entries |> ignore
        File.WriteAllText(Path.Combine(entries, "stale.entry"), "x")
        let outcome = HostClient.hosted host [ "cache"; "clean" ] root variables
        Assert.Equal(Some 0, outcome.Exit)
        Assert.Empty(Directory.GetFiles(entries, "*.entry"))

        match host.Exited(TimeSpan.FromSeconds 30.0) with
        | Some(code, _, _) -> Assert.Equal(0, code)
        | None -> failwith "the host kept its memory after cache clean"

    // PERF-PRODUCTS-001 R30 as amended by R55: a refusal is no answer. The host closes the
    // connection without an exit frame (the client reruns the command one-shot) and writes the
    // reason to its own standard error.
    [<Fact>]
    member _.``malformed, drive-relative and host requests are refused``() =
        let root = Helpers.testArtifactRoot "host-refusal"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables

        let refused (outcome: HostClient.Outcome) =
            Assert.Equal(None, outcome.Exit)
            Assert.Equal("", outcome.Stderr)
            Assert.Equal("", outcome.Stdout)

        refused (HostClient.sendFrame host.Pipe (Encoding.UTF8.GetBytes "{\"argv\":[]}"))
        refused (HostClient.hosted host [ "host" ] root variables)

        // Text a JSON string cannot carry exactly (unpaired surrogates, invalid UTF-8) and
        // repeated members are refused, never left unanswered (R46); the client runs such a
        // command one-shot.
        let cwdJson = JsonSerializer.Serialize root
        let openCwd = cwdJson.Substring(0, cwdJson.Length - 1)
        let quick = HostClient.sendFrameWithin (TimeSpan.FromSeconds 60.0) host.Pipe

        for text in
            [ $"{{\"argv\":[\"\\ud800\"],\"cwd\":{cwdJson},\"env\":{{}}}}"
              $"{{\"argv\":[],\"cwd\":{cwdJson},\"env\":{{\"\\udc00\":\"x\"}}}}"
              $"{{\"argv\":[],\"cwd\":{openCwd}\\ud800\",\"env\":{{}}}}"
              $"{{\"argv\":[\"host\"],\"argv\":[\"--help\"],\"cwd\":{cwdJson},\"env\":{{}}}}" ] do
            refused (quick (Encoding.UTF8.GetBytes text))

        refused (
            quick (
                Array.concat
                    [ Encoding.UTF8.GetBytes "{\"argv\":[\""
                      [| 0xFFuy; 0xFEuy |]
                      Encoding.UTF8.GetBytes $"\"],\"cwd\":{cwdJson},\"env\":{{}}}}" ]
            )
        )

        if OperatingSystem.IsWindows() then
            refused (HostClient.hosted host [ "build"; "D:buk.toml"; "--out"; "out" ] root variables)

        // The host still serves well-formed requests.
        Assert.Equal(Some 0, (HostClient.hosted host [ "--help" ] root variables).Exit)
        let diagnostics = host.StopAndReadError()
        Assert.Contains("bukc host: refused request: a compile host does not serve 'host'", diagnostics)
        Assert.Contains("bukc host: refused request: ", diagnostics)

    [<Fact>]
    member _.``the pipe belongs to the current user and an existing pipe stops a second host``() =
        let root = Helpers.testArtifactRoot "host-pipe"
        let variables = HostClient.environment root
        use host = HostClient.host root [] variables

        do
            use client = HostClient.connect host.Pipe

            if OperatingSystem.IsWindows() then
                let security = PipesAclExtensions.GetAccessControl client
                use user = Security.Principal.WindowsIdentity.GetCurrent()

                let identities =
                    security.GetAccessRules(true, true, typeof<Security.Principal.SecurityIdentifier>)
                    |> Seq.cast<Security.AccessControl.AuthorizationRule>
                    |> Seq.map (fun rule -> rule.IdentityReference.Value)
                    |> Seq.distinct
                    |> List.ofSeq

                Assert.Equal<string list>([ user.User.Value ], identities)

        // A second host for the same pipe name (a squatter, or a host already serving) fails.
        let child =
            Process.Start(
                ProcessStartInfo(
                    Helpers.compilerPath (),
                    $"host --pipe {host.Pipe}",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                )
            )

        let error = child.StandardError.ReadToEnd()
        Assert.True(child.WaitForExit 30000)
        Assert.Equal(CompileHost.PipeUnavailableExitCode, child.ExitCode)
        Assert.Contains(host.Pipe, error)
