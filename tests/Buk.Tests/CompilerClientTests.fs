namespace Buk.Tests

// What this file is:
// Tests of `bukc`, the NativeAOT compile client (PERF-PRODUCTS-001 T2.7(c), HOST1).
// What it does:
// Pins the pipe identity formula on the fixtures of PERF-PRODUCTS-001 R31, the route rule (BUK_HOST, IL
// images, `host`, drive-relative arguments), the 2 s connect window, the wire protocol against a
// fake host speaking PERF-PRODUCTS-001 R30's framing (buffered output, exit code, request contents, a
// broken connection) and, through the published client, exit-code, output and environment
// passthrough and BUK_HOST=0 parity with running bukc-host directly.
// Why and how:
// The client references no Buk assembly and no test starts a real host: in-process tests drive
// ClientRoute with their own streams, host start and one-shot runner; process tests run the
// image's bukc with BUK_HOST=0, or a copy of it beside a fixture manifest whose pipe only the
// test's fake host serves. Client and real host end to end are integration tests.

open System
open System.Buffers.Binary
open System.Collections
open System.Diagnostics
open System.IO
open System.IO.Pipes
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Buk.Client
open Xunit

module internal ClientFixture =
    /// A `.bki` archive without its signing fields. Every compiler process signs with its own
    /// ephemeral key, which changes only the manifest's `authority` and `signature` lines (and
    /// with them the manifest's index hash), so route parity compares the other manifest lines
    /// and every other section's name and bytes.
    let unsignedBundle (bytes: byte array) =
        let count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4))

        let signing (line: string) =
            line.StartsWith("authority\t", StringComparison.Ordinal)
            || line.StartsWith("signature\t", StringComparison.Ordinal)

        let rec sections index cursor =
            if index = count then
                []
            else
                let nameLength =
                    int (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor, 2)))

                let name = Encoding.UTF8.GetString(bytes, cursor + 2, nameLength)
                let entry = cursor + 2 + nameLength
                let offset = int (BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(entry, 8)))
                let length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(entry + 8, 4))
                let content = bytes[offset .. offset + length - 1]

                let kept =
                    if name = "manifest" then
                        (Encoding.UTF8.GetString content).Split('\n')
                        |> Array.filter (signing >> not)
                        |> fun lines -> Encoding.UTF8.GetBytes(String.Join("\n", lines))
                    else
                        content

                (name, kept) :: sections (index + 1) (entry + 12 + 64)

        Array.append
            bytes[..11]
            (sections 0 12
             |> List.toArray
             |> Array.collect (fun (name, kept) ->
                 Array.concat [ Encoding.UTF8.GetBytes(name + "\n"); BitConverter.GetBytes kept.Length; kept ]))

    let write (directory: string) (name: string) (text: string) =
        let path = Path.Combine(directory, name)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes text)

    /// PERF-PRODUCTS-001 R31's ReadyToRun fixture, or a unique one when `fixture` differs.
    let readyToRunImage (fixture: string) =
        let directory = Helpers.testArtifactRoot "client-r2r"
        write directory "ready-to-run.json" ("{\"schemaVersion\":1,\"fixture\":\"" + fixture + "\"}")
        write directory "bukc-host.exe" "H"
        directory

    /// PERF-PRODUCTS-001 R31's IL fixture.
    let ilImage () =
        let directory = Helpers.testArtifactRoot "client-il"

        for name, text in
            [ "a.dll", "A"
              "B.dll", "B"
              "c.json", "{}"
              "bukc-host.exe", "H"
              "notes.txt", "X"
              Path.Combine("sub", "d.dll"), "D" ] do
            write directory name text

        directory

    let writeFrame (stream: Stream) (payload: byte[]) =
        let header = Array.zeroCreate<byte> 4
        BinaryPrimitives.WriteUInt32LittleEndian(Span header, uint32 payload.Length)
        stream.Write(header, 0, 4)
        stream.Write(payload, 0, payload.Length)
        stream.Flush()

    let readFrame (stream: Stream) =
        let read (buffer: byte[]) =
            let mutable offset = 0

            while offset < buffer.Length do
                let count = stream.Read(buffer, offset, buffer.Length - offset)

                if count = 0 then
                    failwith "client closed the connection inside a frame"

                offset <- offset + count

        let header = Array.zeroCreate<byte> 4
        read header

        let payload =
            Array.zeroCreate<byte> (int (BinaryPrimitives.ReadUInt32LittleEndian(ReadOnlySpan header)))

        read payload
        payload

    let outputFrame (stream: string) (text: string) =
        use buffer = new MemoryStream()

        do
            use writer = new Utf8JsonWriter(buffer)
            writer.WriteStartObject()
            writer.WriteString("stream", stream)
            // PERF-PRODUCTS-001 R46: base64 of the UTF-16LE code units, exact for unpaired surrogates.
            let units = Array.zeroCreate<byte> (text.Length * 2)

            for index in 0 .. text.Length - 1 do
                BinaryPrimitives.WriteUInt16LittleEndian(Span(units, index * 2, 2), uint16 text[index])

            writer.WriteString("data", Convert.ToBase64String units)
            writer.WriteEndObject()

        buffer.ToArray()

    let exitFrame (code: int) =
        Encoding.UTF8.GetBytes("{\"exit\":" + string code + "}")

    /// A fake host on `pipe`: accepts one connection, hands the request payload to `answer`,
    /// writes the frames it returns and closes. The task yields the request payload.
    let fakeHost (pipe: string) (answer: byte[] -> byte[] list) =
        let server =
            new NamedPipeServerStream(
                pipe,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.CurrentUserOnly ||| PipeOptions.Asynchronous
            )

        Helpers.dedicated (fun () ->
            use server = server
            server.WaitForConnectionAsync().Wait(TimeSpan.FromSeconds 60.0) |> ignore

            if not server.IsConnected then
                failwith "the client never connected"

            let request = readFrame server

            for frame in answer request do
                writeFrame server frame

            request)

    let runtimeWith
        (image: string)
        (setting: string option)
        (output: TextWriter)
        (startHost: unit -> HostLaunch.StartedHost option)
        (oneShot: string[] -> int)
        =
        let environment = Hashtable()
        environment["BUK_CLIENT_ONLY"] <- "client value é"

        ClientRoute.ClientRuntime(
            image,
            setting,
            environment,
            image,
            output,
            output,
            startHost,
            TimeSpan.FromSeconds 2.0,
            oneShot,
            ignore
        )

    let runtime (image: string) (setting: string option) (output: TextWriter) (oneShot: string[] -> int) =
        runtimeWith image setting output (fun () -> None) oneShot

    let noOneShot (_: string[]) : int = failwith "the client ran one-shot"

    /// The published client of the harness's compiler image.
    let publishedClient () =
        let host = Helpers.compilerPath ()

        let client =
            Path.Combine(Path.GetDirectoryName host, (if OperatingSystem.IsWindows() then "bukc.exe" else "bukc"))

        if not (File.Exists client) then
            invalidOp $"the compiler image has no client beside {host}; run tests through the harness"

        host, client

    type ProcessResult =
        { ExitCode: int
          Stdout: byte[]
          Stderr: byte[] }

    /// Runs `file`; `clear` starts it with only `settings` as its environment.
    let runProcessWith
        (clear: bool)
        (file: string)
        (directory: string)
        (arguments: string list)
        (settings: (string * string) list)
        =
        let start =
            ProcessStartInfo(
                file,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        arguments |> List.iter start.ArgumentList.Add

        if clear then
            start.Environment.Clear()

        for name, value in settings do
            start.Environment[name] <- value

        use child = Process.Start start
        use output = new MemoryStream()
        use error = new MemoryStream()
        let copyOutput = child.StandardOutput.BaseStream.CopyToAsync output
        let copyError = child.StandardError.BaseStream.CopyToAsync error
        child.WaitForExit()
        copyOutput.Wait()
        copyError.Wait()

        { ExitCode = child.ExitCode
          Stdout = output.ToArray()
          Stderr = error.ToArray() }

    let runProcess = runProcessWith false

    /// A temporary image: a copy of the published client beside `host` (copied as bukc-host).
    let clientBeside (hostSource: string) =
        let _, client = publishedClient ()
        let directory = Helpers.testArtifactRoot "client-image"
        File.Copy(client, Path.Combine(directory, Path.GetFileName client))
        File.Copy(hostSource, PipeIdentity.hostExecutable directory)
        directory, Path.Combine(directory, Path.GetFileName client)

    /// Kernel32 functions the recording helper imports.
    let recorderImports =
        [ "GetCurrentDirectoryW"
          "GetEnvironmentVariableW"
          "GetStdHandle"
          "GetCommandLineW"
          "CreateFileW"
          "WriteFile"
          "CloseHandle"
          "Sleep"
          "GetFileAttributesW"
          "ExitProcess" ]

    /// A freestanding recording helper (no C runtime): see the HostLaunch test.
    let recorderSource =
        """typedef unsigned short wchar;
typedef unsigned long DWORD;
typedef void* HANDLE;
__declspec(dllimport) DWORD __stdcall GetCurrentDirectoryW(DWORD size, wchar* buffer);
__declspec(dllimport) DWORD __stdcall GetEnvironmentVariableW(const wchar* name, wchar* buffer, DWORD size);
__declspec(dllimport) HANDLE __stdcall GetStdHandle(DWORD which);
__declspec(dllimport) wchar* __stdcall GetCommandLineW(void);
__declspec(dllimport) HANDLE __stdcall CreateFileW(const wchar* name, DWORD access, DWORD share, void* security, DWORD disposition, DWORD flags, HANDLE templateFile);
__declspec(dllimport) int __stdcall WriteFile(HANDLE file, const void* data, DWORD count, DWORD* written, void* overlapped);
__declspec(dllimport) int __stdcall CloseHandle(HANDLE handle);
__declspec(dllimport) void __stdcall Sleep(DWORD milliseconds);
__declspec(dllimport) DWORD __stdcall GetFileAttributesW(const wchar* name);
__declspec(dllimport) void __stdcall ExitProcess(unsigned code);
static wchar line[8192];
static DWORD used;
static void put(const wchar* text) { while (*text && used < 8000) line[used++] = *text++; }
static void putHandle(DWORD which) { HANDLE handle = GetStdHandle(which); put(handle == 0 || handle == (HANDLE)-1 ? L"0" : L"1"); }
void Start(void) {
    static wchar buffer[4096];
    static wchar record[4096];
    static wchar release[4096];
    wchar* command = GetCommandLineW();
    int isHost = 0;
    put(command); put(L"\n");
    GetCurrentDirectoryW(4096, buffer); put(buffer); put(L"\n");
    buffer[0] = 0; GetEnvironmentVariableW(L"DOTNET_gcServer", buffer, 4096); put(buffer); put(L"\n");
    putHandle((DWORD)-10); putHandle((DWORD)-11); putHandle((DWORD)-12); put(L"\n");
    GetEnvironmentVariableW(L"BUK_RECORD", record, 4096);
    HANDLE file = CreateFileW(record, 4, 3, 0, 4, 0x80, 0);
    DWORD written;
    WriteFile(file, line, used * 2, &written, 0);
    CloseHandle(file);
    for (wchar* at = command; *at; at++)
        if (at[0] == L' ' && at[1] == L'h' && at[2] == L'o' && at[3] == L's' && at[4] == L't' && at[5] == 0) isHost = 1;
    /* As `host` it runs until the test creates BUK_RELEASE (at most 120 s), never for a fixed time. */
    GetEnvironmentVariableW(L"BUK_RELEASE", release, 4096);
    for (int waited = 0; isHost && waited < 600 && GetFileAttributesW(release) == (DWORD)-1; waited++) Sleep(200);
    ExitProcess(isHost ? 0 : 7);
}
"""

    /// A shell that exits with, or prints, what its arguments say: cmd.exe or /bin/sh.
    let shell () =
        if OperatingSystem.IsWindows() then
            Path.Combine(Environment.SystemDirectory, "cmd.exe")
        else
            "/bin/sh"

open ClientFixture

// The HostLaunch recorder is a freestanding Win32 helper. Elsewhere the fact is reported as
// skipped, never as a vacuous pass (the WindowsOnlyTheory convention of TestHelpers).
type WindowsHostLaunchFactAttribute() as this =
    inherit FactAttribute()

    do
        if not (OperatingSystem.IsWindows()) then
            this.Skip <-
                "Windows-only scenario: the recorder is a Win32 helper; the Linux setsid start runs in the integration's Linux lane"

[<Trait("Slice", "client"); Trait("Category", "CompilerClient")>]
type CompilerClientTests() =

    // PERF-PRODUCTS-001 R31: both sides pin the names they compute for the same fixtures.
    [<Fact>]
    member _.``pipe identity of the ReadyToRun fixture``() =
        let image = readyToRunImage "r2r"
        Assert.True(PipeIdentity.isReadyToRunImage image)
        Assert.Equal("47041f529ec5b874", PipeIdentity.imageIdentity image)
        Assert.Equal("buk-" + PipeIdentity.currentUser () + "-47041f529ec5b874", PipeIdentity.pipeName image)

    [<Fact>]
    member _.``pipe identity of the IL fixture binds every dll, json and host file``() =
        let image = ilImage ()
        Assert.False(PipeIdentity.isReadyToRunImage image)

        let expectedText =
            [ "B.dll", "B"; "a.dll", "A"; "bukc-host.exe", "H"; "c.json", "{}" ]
            |> List.map (fun (name, text) ->
                name
                + ":"
                + Convert
                    .ToHexString(Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes text))
                    .ToLowerInvariant()
                + "\n")
            |> String.concat ""

        Assert.Equal(expectedText, PipeIdentity.ilIdentityText image)
        Assert.Equal("70c8e2005999ef28", PipeIdentity.imageIdentity image)
        // A changed dependency changes the pipe; an excluded file does not.
        write image "notes.txt" "Y"
        write image (Path.Combine("sub", "d.dll")) "E"
        Assert.Equal("70c8e2005999ef28", PipeIdentity.imageIdentity image)
        write image "B.dll" "C"
        Assert.NotEqual<string>("70c8e2005999ef28", PipeIdentity.imageIdentity image)

    [<Fact>]
    member _.``route: BUK_HOST, IL images, the host command and drive-relative arguments``() =
        let route setting image argv =
            ClientRoute.route setting image argv image (Hashtable())

        let r2r = readyToRunImage "route"
        let il = ilImage ()
        let viaHost image = Ok(PipeIdentity.pipeName image)
        let oneShot (reason: string) : Result<string, string> = Error reason
        let build = [| "build"; "buk.toml" |]
        Assert.Equal(viaHost r2r, route None r2r build)
        Assert.Equal(viaHost r2r, route (Some "") r2r build)
        Assert.Equal(viaHost r2r, route (Some "1") r2r build)
        Assert.Equal(oneShot "BUK_HOST=0", route (Some "0") r2r build)
        // An IL development build uses the host only when asked (PERF-PRODUCTS-001 R5).
        Assert.Equal(oneShot "il-image", route None il build)
        Assert.Equal(oneShot "il-image", route (Some "yes") il build)
        Assert.Equal(viaHost il, route (Some "1") il build)
        // `host` itself, and drive-relative paths a host cannot resolve (R27), run one-shot.
        Assert.Equal(oneShot "host-command", route None r2r [| "host" |])
        // Global options may precede the command word (R50).
        Assert.Equal(oneShot "host-command", route None r2r [| "--diagnostics"; "json"; "host" |])
        Assert.Equal(oneShot "host-command", route None r2r [| "build"; "host" |])
        Assert.Equal(viaHost r2r, route None r2r [| "--diagnostics"; "json"; "build"; "hosts" |])

        for argument in [ "C:buk.toml"; "c:"; "Z:src\\buk.toml" ] do
            Assert.True(ClientRoute.isDriveRelative argument, argument)
            Assert.Equal(oneShot "drive-relative", route None r2r [| "build"; argument |])

        for argument in [ "C:\\buk.toml"; "c:/buk.toml"; "buk.toml"; "1:x"; ":"; "" ] do
            Assert.False(ClientRoute.isDriveRelative argument, argument)

    // PERF-PRODUCTS-001 R55: names equal under the platform comparer (`Path` and `PATH` on
    // Windows) run one-shot, where the compiler keeps the first by the OS rule.
    [<Fact>]
    member _.``environment names that repeat under the platform comparer run one-shot``() =
        let image = readyToRunImage "repeated"
        let block = Hashtable()
        block["Path"] <- "C:\\one"
        block["BUK_NAME"] <- "x"
        let build = [| "build"; "buk.toml" |]
        Assert.Equal(Ok(PipeIdentity.pipeName image), ClientRoute.route None image build image block)
        block["PATH"] <- "C:\\two"
        Assert.Equal(OperatingSystem.IsWindows(), ClientRoute.hasRepeatedNames block)

        if OperatingSystem.IsWindows() then
            Assert.Equal(Error "repeated-environment-name", ClientRoute.route None image build image block)

    // PERF-PRODUCTS-001 R56: the route record names the route an invocation took.
    [<Fact>]
    member _.``the route record names the host or the one-shot reason``() =
        let image = readyToRunImage "record"
        let recorded = ResizeArray<string>()

        let runtime setting =
            ClientRoute.ClientRuntime(
                image,
                setting,
                Hashtable(),
                image,
                TextWriter.Null,
                TextWriter.Null,
                (fun () -> None),
                TimeSpan.FromMilliseconds 100.0,
                (fun _ -> 7),
                recorded.Add
            )

        Assert.Equal(7, ClientRoute.run (runtime (Some "0")) [| "build" |])
        Assert.Equal(7, ClientRoute.run (runtime None) [| "host" |])
        // An R2R image whose host cannot be started or reached.
        Assert.Equal(7, ClientRoute.run (runtime None) [| "build" |])

        Assert.Equal<string list>(
            [ "one-shot BUK_HOST=0"; "one-shot host-command"; "one-shot no-host" ],
            List.ofSeq recorded
        )

        let file = Path.Combine(image, "route.txt")
        ClientRoute.writeRouteRecord file "host buk-x"
        Assert.Equal("host buk-x\n", File.ReadAllText file)
        // A record that cannot be written never changes the invocation.
        ClientRoute.writeRouteRecord (Path.Combine(image, "missing", "route.txt")) "one-shot x"

    [<Fact>]
    member _.``text with an unpaired surrogate runs one-shot``() =
        let image = readyToRunImage "surrogate"
        let pipe = Some(PipeIdentity.pipeName image)
        // Surrogates are built from code units: a lone surrogate in an F# literal did not survive (a
        // first run saw no unpaired surrogate in "a\uD800").
        let unit (code: int) = string (char code)
        let high, low = unit 0xD83D, unit 0xDE00
        let clean = Hashtable()
        clean["BUK_NAME"] <- "pair " + high + low + " ok"
        let build = [| "build"; "buk.toml" |]

        let route argv cwd environment =
            ClientRoute.route None image argv cwd environment |> Result.toOption

        Assert.Equal<string option>(pipe, route build image clean)

        for text in [ "a" + high; low + "b"; low + high; high + high ] do
            Assert.True(ClientRoute.hasUnpairedSurrogate text)
            Assert.Equal<string option>(None, route [| "build"; text |] image clean)
            Assert.Equal<string option>(None, route build (image + text) clean)
            let inValue = Hashtable(clean)
            inValue["BUK_VALUE"] <- text
            Assert.Equal<string option>(None, route build image inValue)
            let inName = Hashtable(clean)
            inName["BUK_" + text] <- "x"
            Assert.Equal<string option>(None, route build image inName)

        for text in [ ""; "plain"; high + low; "é €" ] do
            Assert.False(ClientRoute.hasUnpairedSurrogate text)

    [<Fact>]
    member _.``no host answers within the connect window: the client runs one-shot``() =
        let image = readyToRunImage (Guid.NewGuid().ToString "N")
        use output = new StringWriter()
        let mutable started = 0
        let mutable oneShot = [||]

        let silent = HostLaunch.StartedHost((fun () -> None), ignore)

        let runtime =
            runtimeWith
                image
                None
                output
                (fun () ->
                    started <- started + 1
                    Some silent)
                (fun argv ->
                    oneShot <- argv
                    17)

        let watch = Stopwatch.StartNew()
        Assert.Equal(17, ClientRoute.run runtime [| "build"; "buk.toml" |])
        watch.Stop()
        Assert.Equal(1, started)
        Assert.Equal<string[]>([| "build"; "buk.toml" |], oneShot)
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds 1.9, TimeSpan.FromSeconds 10.0)
        Assert.Equal("", output.ToString())

    [<Fact>]
    member _.``a host that exits without serving ends the wait at once``() =
        let image = readyToRunImage (Guid.NewGuid().ToString "N")
        use output = new StringWriter()

        let failed = HostLaunch.StartedHost((fun () -> Some 64), ignore)
        let runtime = runtimeWith image None output (fun () -> Some failed) (fun _ -> 5)

        let watch = Stopwatch.StartNew()
        Assert.Equal(5, ClientRoute.run runtime [| "build" |])
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds 1.5)

    [<Fact>]
    member _.``host frames are buffered and written in order when the exit frame arrives``() =
        let image = readyToRunImage (Guid.NewGuid().ToString "N")
        let pipe = PipeIdentity.pipeName image
        let large = String('x', 1048576) + "tail"
        // Unpaired surrogates (PERF-PRODUCTS-001 R46) survive the base64 transport exactly.
        let text =
            "é € 😀 \u0000 \r\n lone "
            + string (char 0xD800)
            + " and "
            + string (char 0xDC00)
            + " end"

        let host =
            fakeHost pipe (fun _ ->
                [ outputFrame "stdout" text
                  outputFrame "stderr" "error line\n"
                  outputFrame "stdout" (large.Substring(0, 1048576))
                  outputFrame "stdout" (large.Substring 1048576)
                  exitFrame 3 ])

        use output = new StringWriter()
        Assert.Equal(3, ClientRoute.run (runtime image None output noOneShot) [| "build"; "a b"; "é" |])
        Assert.Equal(text + "error line\n" + large, output.ToString())

        // The request carries argv without the program name, the cwd and the whole environment.
        use request = JsonDocument.Parse(host.Result)
        let root = request.RootElement

        Assert.Equal<string list>(
            [ "build"; "a b"; "é" ],
            [ for argument in root.GetProperty("argv").EnumerateArray() -> argument.GetString() ]
        )

        Assert.Equal(image, root.GetProperty("cwd").GetString())
        Assert.Equal("client value é", root.GetProperty("env").GetProperty("BUK_CLIENT_ONLY").GetString())

    [<Fact>]
    member _.``a connection that ends before the exit frame discards the output and runs one-shot``() =
        for frames in
            [ [ outputFrame "stdout" "partial\n" ]
              [ outputFrame "stdout" "partial\n"
                Encoding.UTF8.GetBytes "{\"stream\":\"other\",\"data\":\"x\"}" ]
              [ Encoding.UTF8.GetBytes "not json" ]
              // Output data that is not base64 of whole UTF-16 code units (PERF-PRODUCTS-001 R46).
              [ Encoding.UTF8.GetBytes "{\"stream\":\"stdout\",\"data\":\"plain text\"}" ]
              [ Encoding.UTF8.GetBytes "{\"stream\":\"stdout\",\"data\":\"QQ==\"}" ] ] do
            let image = readyToRunImage (Guid.NewGuid().ToString "N")
            let host = fakeHost (PipeIdentity.pipeName image) (fun _ -> frames)
            use output = new StringWriter()
            let mutable ranOneShot = false

            let code =
                ClientRoute.run
                    (runtime image None output (fun _ ->
                        ranOneShot <- true
                        9))
                    [| "build" |]

            host.Wait()
            Assert.Equal(9, code)
            Assert.True ranOneShot
            Assert.Equal("", output.ToString())

    // The published NativeAOT client in a temporary image whose pipe only this test serves:
    // output reaches the real standard streams and the exit code is the host's.
    [<Fact>]
    member _.``the published client passes host output and exit code through its process``() =
        let directory, client = clientBeside (shell ())

        File.WriteAllText(
            Path.Combine(directory, "ready-to-run.json"),
            "{\"fixture\":\"" + Guid.NewGuid().ToString "N" + "\"}"
        )

        let large = String.replicate 40000 "line of ascii output\n"

        let host =
            fakeHost (PipeIdentity.pipeName directory) (fun _ ->
                [ outputFrame "stdout" large
                  outputFrame "stderr" "diagnostic\n"
                  exitFrame 64 ])

        let result =
            runProcess client directory [ "build"; "buk.toml" ] [ "BUK_CLIENT_ONLY", "forwarded" ]

        use request = JsonDocument.Parse(host.Result)
        Assert.Equal(64, result.ExitCode)
        Assert.Equal<byte[]>(Encoding.ASCII.GetBytes large, result.Stdout)
        Assert.Equal<byte[]>(Encoding.ASCII.GetBytes "diagnostic\n", result.Stderr)

        Assert.Equal("forwarded", request.RootElement.GetProperty("env").GetProperty("BUK_CLIENT_ONLY").GetString())

    // PERF-PRODUCTS-001 R56, decision SGC1 as re-checked by PERF-VERIFY-001 T3.16(b): both routes see
    // the user's environment less the client's control variables: the request `env` the host
    // receives equals the environment of the one-shot child, and neither carries DOTNET_gcServer
    // unless the user set it (only a host start adds it). The shell copied as bukc-host prints its
    // environment; the shell's own defaults are preset so it adds nothing on Windows (on Linux its
    // PWD, SHLVL and `_` are dropped).
    [<Fact>]
    member _.``the host request and the one-shot child see the same environment``() =
        let directory, client = clientBeside (shell ())

        File.WriteAllText(
            Path.Combine(directory, "ready-to-run.json"),
            "{\"fixture\":\"" + Guid.NewGuid().ToString "N" + "\"}"
        )

        let printEnvironment =
            if OperatingSystem.IsWindows() then
                [ "/c"; "set" ]
            else
                [ "-c"; "env" ]

        let baseEnvironment =
            if OperatingSystem.IsWindows() then
                [ "SystemRoot", Environment.GetEnvironmentVariable "SystemRoot"
                  "COMSPEC", Path.Combine(Environment.SystemDirectory, "cmd.exe")
                  "PATHEXT", ".COM;.EXE;.BAT;.CMD"
                  "PROMPT", "$P$G" ]
            else
                [ "PATH", "/usr/bin:/bin" ]

        let shellOwn = set [ "PWD"; "OLDPWD"; "SHLVL"; "_" ]

        let parse (lines: string seq) =
            lines
            |> Seq.filter (fun line -> line.Length > 0)
            |> Seq.map (fun line ->
                let split = line.IndexOf '='
                line.Substring(0, split), line.Substring(split + 1))
            |> Seq.filter (fun (name, _) ->
                name <> "BUK_HOST"
                && (OperatingSystem.IsWindows() || not (shellOwn.Contains name)))
            |> Map.ofSeq

        for preset in [ None; Some "0" ] do
            let settings =
                baseEnvironment
                @ [ "BUK_PROBE", "probe value" ]
                @ (preset |> Option.map (fun value -> "DOTNET_gcServer", value) |> Option.toList)

            let host = fakeHost (PipeIdentity.pipeName directory) (fun _ -> [ exitFrame 0 ])
            let served = runProcessWith true client directory printEnvironment settings
            Assert.Equal(0, served.ExitCode)
            use request = JsonDocument.Parse(host.Result)

            let forwarded =
                request.RootElement.GetProperty("env").EnumerateObject()
                |> Seq.map (fun property -> property.Name + "=" + property.Value.GetString())
                |> parse

            let oneShot =
                runProcessWith true client directory printEnvironment (settings @ [ "BUK_HOST", "0" ])

            Assert.Equal(0, oneShot.ExitCode)

            let child =
                (Encoding.UTF8.GetString oneShot.Stdout).Split([| "\r\n"; "\n" |], StringSplitOptions.None)
                |> parse

            Assert.Equal<Map<string, string>>(forwarded, child)
            Assert.Equal(preset, Map.tryFind "DOTNET_gcServer" child)
            Assert.Equal(Some "probe value", Map.tryFind "BUK_PROBE" child)

    // Decision SGC1 (PERF-VERIFY-001 T3.16(b)): a host start adds DOTNET_gcServer=1 unless the user
    // set the variable under the platform comparer; every other name and value passes unchanged.
    [<Fact>]
    member _.``only the host start environment adds server GC unless the user set it``() =
        let block = Hashtable()
        block["BUK_PROBE"] <- "probe value"
        block["Path"] <- "one"
        let started = ClientRoute.hostStartEnvironment block
        Assert.Equal("1", started["DOTNET_gcServer"])
        Assert.Equal("probe value", started["BUK_PROBE"])
        Assert.Equal("one", started["Path"])
        Assert.Equal(3, started.Count)
        Assert.False(block.ContainsKey "DOTNET_gcServer")
        block["DOTNET_gcServer"] <- "0"
        Assert.Equal("0", (ClientRoute.hostStartEnvironment block)["DOTNET_gcServer"])

        if OperatingSystem.IsWindows() then
            let lower = Hashtable()
            lower["dotnet_gcserver"] <- "0"
            let preset = ClientRoute.hostStartEnvironment lower
            Assert.Equal(1, preset.Count)
            Assert.Equal("0", preset["DOTNET_gcServer"])

    // HS6 for the NativeAOT client (PERF-PRODUCTS-001 R50): the published bukc embeds neither the checkout
    // root nor its publish stage; on Windows its CodeView record names only bukc.pdb
    // (/PDBALTPATH, with /Brepro for content-derived stamps).
    [<Fact>]
    member _.``the published client embeds no checkout or stage path``() =
        let _, client = publishedClient ()

        let repository =
            (Helpers.repositoryRoot AppContext.BaseDirectory).TrimEnd('\\', '/')

        let bytes = File.ReadAllBytes client

        for encoding in [ Encoding.ASCII; Encoding.Unicode ] do
            let text = encoding.GetString bytes
            Assert.False(text.Contains(repository, StringComparison.OrdinalIgnoreCase), $"bukc embeds {repository}")

            Assert.False(
                text.Contains("client-", StringComparison.Ordinal)
                && text.Contains("\\native\\", StringComparison.Ordinal),
                "bukc embeds its publish stage"
            )

        if OperatingSystem.IsWindows() then
            use image = new Reflection.PortableExecutable.PEReader(new MemoryStream(bytes))

            let codeView =
                image.ReadDebugDirectory()
                |> Seq.filter (fun entry -> entry.Type = Reflection.PortableExecutable.DebugDirectoryEntryType.CodeView)
                |> Seq.exactlyOne
                |> image.ReadCodeViewDebugDirectoryData

            Assert.Equal("bukc.pdb", codeView.Path)

    // HostLaunch for real (Windows): the published client starts a recording helper as
    // bukc-host. The helper is freestanding C linked against a generated kernel32 import
    // library, so it needs no SDK; it appends its command line, working directory,
    // DOTNET_gcServer and whether it holds standard handles to BUK_RECORD, then serves nothing
    // (as `host` it runs until the test creates BUK_RELEASE, at most 120 s; otherwise it exits 7).
    // No step waits a fixed time: the host runs until released, so it still runs when the
    // client returns however slow the machine is, and the test waits for its exit with a generous
    // bound. The host must run in the image directory
    // with server GC and no standard handles, the one-shot fallback child without server GC
    // (decision SGC1, PERF-VERIFY-001 T3.16(b)), and the client's output must end while the host
    // still runs (no inherited pipe). The Linux start runs with the Linux lane.
    [<WindowsHostLaunchFact; Trait("Category", "Native")>]
    member _.``HostLaunch starts the host detached in the image directory with server GC``() =
        do
            let directory, client = clientBeside (shell ())
            File.Delete(PipeIdentity.hostExecutable directory)

            File.WriteAllText(
                Path.Combine(directory, "ready-to-run.json"),
                "{\"fixture\":\"" + Guid.NewGuid().ToString "N" + "\"}"
            )

            let work = Helpers.testArtifactRoot "client-launch"
            let source = Path.Combine(work, "recorder.c")
            File.WriteAllText(source, recorderSource)

            File.WriteAllText(
                Path.Combine(work, "kernel32.def"),
                "LIBRARY kernel32.dll\nEXPORTS\n" + String.Join("\n", recorderImports) + "\n"
            )

            let llvm = Path.GetDirectoryName(Helpers.nativeCCompiler ())

            let tool name (arguments: string list) =
                let result = runProcess (Path.Combine(llvm, name)) work arguments []

                Assert.True(
                    (result.ExitCode = 0),
                    name
                    + ": "
                    + Encoding.UTF8.GetString result.Stderr
                    + Encoding.UTF8.GetString result.Stdout
                )

            tool "llvm-dlltool.exe" [ "-m"; "i386:x86-64"; "-d"; "kernel32.def"; "-l"; "kernel32.lib" ]

            tool
                "clang.exe"
                [ "--target=x86_64-pc-windows-msvc"
                  "-ffreestanding"
                  "-fno-builtin"
                  "-fno-stack-protector"
                  "-O1"
                  "-c"
                  "recorder.c"
                  "-o"
                  "recorder.obj" ]

            tool
                "lld-link.exe"
                [ "/nologo"
                  "/nodefaultlib"
                  "/entry:Start"
                  "/subsystem:console"
                  "recorder.obj"
                  "kernel32.lib"
                  "/out:" + PipeIdentity.hostExecutable directory ]

            let record = Path.Combine(work, "record.txt")
            let release = Path.Combine(work, "release")
            let caller = Helpers.testArtifactRoot "client-caller"
            let settings = [ "BUK_RECORD", record; "BUK_RELEASE", release; "BUK_HOST", "" ]
            let result = runProcess client caller [ "build"; "x" ] settings

            let serving =
                Process.GetProcessesByName "bukc-host"
                |> Array.filter (fun hostProcess ->
                    try
                        String.Equals(
                            hostProcess.MainModule.FileName,
                            PipeIdentity.hostExecutable directory,
                            StringComparison.OrdinalIgnoreCase
                        )
                    with _ ->
                        false)

            // The client's output ended (its pipes closed) while the started host still runs: the
            // snapshot above found it; releasing it now cannot change that observation.
            File.WriteAllText(release, "")
            Assert.Equal(1, serving.Length)
            Assert.True(serving[0].WaitForExit 120000)
            Assert.Equal(7, result.ExitCode)

            let entries =
                Encoding.Unicode.GetString(File.ReadAllBytes record).Split('\n')
                |> Array.chunkBySize 4
                |> Array.filter (fun entry -> entry.Length = 4)

            let started =
                entries
                |> Array.find (fun entry -> entry[0].EndsWith(" host", StringComparison.Ordinal))

            let oneShot =
                entries
                |> Array.find (fun entry -> entry[0].EndsWith(" build x", StringComparison.Ordinal))

            Assert.Equal(2, entries.Length)
            Assert.Equal(Path.TrimEndingDirectorySeparator directory, started[1])
            Assert.Equal("1", started[2])
            Assert.Equal("000", started[3])
            Assert.Equal(Path.TrimEndingDirectorySeparator caller, oneShot[1])
            Assert.Equal("", oneShot[2])

    // BUK_HOST=0: the published client runs the image's bukc-host once and passes its exit code
    // through, including a crash code, and its environment reaches the child.
    [<Fact>]
    member _.``BUK_HOST=0 passes exit codes and the environment through to the one-shot child``() =
        let host, client = publishedClient ()
        let package = Helpers.tempPackage 42
        let manifest = Path.Combine(package, "buk.toml")
        let off = [ "BUK_HOST", "0" ]

        // Private stores: a test never publishes into or evicts from the user's store.
        let store =
            [ "BUK_CACHE_DIR", Path.Combine(package, "cache")
              "BUK_CACHE_KEY_DIR", Path.Combine(package, "cache", "key") ]

        let same arguments =
            let direct = runProcess host package arguments store
            let routed = runProcess client package arguments (store @ off)
            Assert.Equal(direct.ExitCode, routed.ExitCode)
            Assert.Equal<byte[]>(direct.Stderr, routed.Stderr)
            direct.ExitCode

        Assert.Equal(0, same [ "help" ])
        Assert.Equal(64, same [ "build" ])

        File.WriteAllText(
            Path.Combine(package, "src", "main.buk"),
            "module Main; export func Main(): i32 { return missing; }"
        )

        Assert.Equal(1, same [ "build"; manifest; "--out"; Path.Combine(package, "out") ])

        let directory, copied = clientBeside (shell ())

        let crash, printed, crashArguments, printArguments =
            if OperatingSystem.IsWindows() then
                -1073741819, "client-only\r\n", [ "/c"; "exit"; "-1073741819" ], [ "/c"; "echo"; "%BUK_CLIENT_ONLY%" ]
            else
                139, "client-only", [ "-c"; "kill -SEGV $$" ], [ "-c"; "printf %s \"$BUK_CLIENT_ONLY\"" ]

        Assert.Equal(crash, (runProcess copied directory crashArguments off).ExitCode)

        let echoed =
            runProcess copied directory printArguments (("BUK_CLIENT_ONLY", "client-only") :: off)

        Assert.Equal(0, echoed.ExitCode)
        Assert.Equal(printed, Encoding.UTF8.GetString echoed.Stdout)

        // A client without its bukc-host: one diagnostic and the defined exit code.
        let lonely = Helpers.testArtifactRoot "client-alone"
        let alone = Path.Combine(lonely, Path.GetFileName client)
        File.Copy(client, alone)
        let missing = runProcess alone lonely [ "build" ] off
        Assert.Equal(ClientRoute.HostMissing, missing.ExitCode)
        let diagnostic = Encoding.UTF8.GetString missing.Stderr
        Assert.StartsWith("bukc: cannot start the compiler " + PipeIdentity.hostExecutable lonely, diagnostic)
        Assert.Equal(1, diagnostic.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length)

    // BUK_HOST=0 equals running bukc-host directly: stdout, stderr, exit code and outputs (objects
    // and executables by bytes, `.bki` archives without their per-process signing fields), over a
    // run case and a fail case of the corpus and the bsum dogfood program.
    [<Theory; Trait("Category", "Native")>]
    [<InlineData("run/basic-exit.buk")>]
    [<InlineData("fail/borrow-structure-array-overlap.buk")>]
    [<InlineData("dogfood/bsum")>]
    member _.``BUK_HOST=0 output equals running bukc-host directly``(case: string) =
        let host, client = publishedClient ()
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let manifest =
            if case.StartsWith("dogfood/", StringComparison.Ordinal) then
                let manifest = TrackedPackages.copy repository case

                Buk.Compiler.Service.grantResolvedAuthority manifest Helpers.platformAuthorityPackages
                |> Helpers.get
                |> ignore

                manifest
            else
                let source = File.ReadAllText(Path.Combine(repository, "tests", "corpus", case))
                Path.Combine(Helpers.tempNamedSourcePackage "test" source, "buk.toml")

        let package = Path.GetDirectoryName manifest

        // Both routes write the same output directory (the compiler prints it); the first
        // route's outputs are read and removed before the second runs. Caches stay private.
        let build (compiler: string) (label: string) settings =
            let out = Path.Combine(package, "out")
            let cache = Path.Combine(package, "cache-" + label)

            let result =
                runProcess
                    compiler
                    package
                    [ "build"; manifest; "--out"; out ]
                    (settings
                     @ [ "BUK_CACHE_DIR", cache; "BUK_CACHE_KEY_DIR", Path.Combine(cache, "key") ])

            let outputs =
                if Directory.Exists out then
                    Directory.GetFiles out
                    |> Array.sort
                    |> Array.map (fun path ->
                        let bytes = File.ReadAllBytes path

                        Path.GetFileName path,
                        (if Path.GetExtension path = ".bki" then
                             unsignedBundle bytes
                         else
                             bytes))
                else
                    [||]

            if Directory.Exists out then
                Directory.Delete(out, true)

            result, outputs

        let direct, directOutputs = build host "direct" []
        let routed, routedOutputs = build client "client" [ "BUK_HOST", "0" ]
        Assert.Equal(direct.ExitCode, routed.ExitCode)
        Assert.Equal<byte[]>(direct.Stdout, routed.Stdout)
        Assert.Equal<byte[]>(direct.Stderr, routed.Stderr)
        Assert.Equal(directOutputs.Length, routedOutputs.Length)

        for (leftName, leftBytes), (rightName, rightBytes) in Array.zip directOutputs routedOutputs do
            Assert.Equal(leftName, rightName)
            Assert.Equal<byte[]>(leftBytes, rightBytes)
