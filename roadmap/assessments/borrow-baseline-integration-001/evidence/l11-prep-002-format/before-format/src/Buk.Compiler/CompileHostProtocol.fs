// What this file is:
// CompileHostProtocol, the wire format and pipe identity shared by the compile host and its client.
// What it does:
// Names the host's pipe (user and compiler-image identity, PERF-PRODUCTS-001 R5), reads and writes the
// length-prefixed JSON frames of one request, decodes a client's request into argv, directory and
// environment, and collects a request's output as ordered stdout/stderr frames.
// Why and how:
// A host serves only clients running the same compiler image as the same user, so the pipe name
// binds both: `buk-<SID or uid>-<identity>`, where the identity is the first 16 lowercase hex
// digits of SHA-256 over the image's `ready-to-run.json` bytes, or, for an image without one,
// over UTF-8 lines `<file name>:<lowercase hex SHA-256>\n` of its top-level `*.dll`, `*.json`
// and host executable in ordinal name order (PERF-PRODUCTS-001 R23, R31). The framing is fixed (R30; the
// text is in compiler/incremental-compilation.md): a frame is a 4-byte little-endian length of
// 1 to 16 MiB followed by that many bytes of UTF-8 JSON. The client sends one request
// `{argv, cwd, env}`; the host answers with `{stream, data}` frames in write order and one
// `{exit}`. `data` is base64 of the UTF-16LE code units the command wrote (PERF-PRODUCTS-001 R46): exact for
// every string, including an unpaired surrogate that a JSON string cannot carry. A frame holds at
// most 1,048,576 code units and never splits a surrogate pair, so the client's console writers
// produce the bytes a one-shot process would. A request is refused (malformed) unless it is valid
// UTF-8 JSON with each member once and every argv, cwd and environment string valid UTF-16; such
// a command line or environment runs one-shot. A refusal is no answer: the host closes the
// connection without an exit frame and the client reruns the command one-shot
// (PERF-PRODUCTS-001 R30 as amended by R55). JSON is read with JsonDocument and written with
// Utf8JsonWriter (no reflection serialization).
namespace Buk.Compiler

open System
open System.Buffers.Binary
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Encodings.Web
open System.Text.Json

/// A decoded client request: the command line after the program name, the client's absolute
/// working directory and its whole environment block.
type HostRequest =
    { Arguments: string list
      WorkingDirectory: string
      Environment: Collections.Generic.IReadOnlyDictionary<string, string> }

[<RequireQualifiedAccess>]
module CompileHostProtocol =
    /// The largest frame payload in bytes (16 MiB).
    [<Literal>]
    let MaximumFrameBytes = 16777216

    /// The most UTF-16 code units one output frame carries.
    [<Literal>]
    let MaximumDataChars = 1048576

    [<Literal>]
    let private IdentityHexDigits = 16

    let private hex (bytes: byte array) =
        Convert.ToHexString(bytes).ToLowerInvariant()

    /// The image identity of the compiler in `directory` (R5, R31).
    let imageIdentity (directory: string) =
        let readyToRun = Path.Combine(directory, "ready-to-run.json")

        let bytes =
            if File.Exists readyToRun then
                File.ReadAllBytes readyToRun
            else
                Directory.GetFiles directory
                |> Array.map Path.GetFileName
                |> Array.filter (fun name ->
                    name.EndsWith(".dll", StringComparison.Ordinal)
                    || name.EndsWith(".json", StringComparison.Ordinal)
                    || name = "bukc-host"
                    || name = "bukc-host.exe")
                |> Array.sortWith (fun left right -> String.CompareOrdinal(left, right))
                |> Array.map (fun name ->
                    $"{name}:{hex (SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, name))))}\n")
                |> String.concat ""
                |> Encoding.UTF8.GetBytes

        (hex (SHA256.HashData bytes)).Substring(0, IdentityHexDigits)

    /// The current user's identity in pipe names: the SID on Windows, the effective uid elsewhere.
    let userIdentity () =
        if OperatingSystem.IsWindows() then
            use identity = Security.Principal.WindowsIdentity.GetCurrent()
            identity.User.Value
        else
            string (LibraryCacheKey.geteuid ())

    /// The pipe a host of the compiler image in `directory` serves for the current user.
    let pipeName directory =
        $"buk-{userIdentity ()}-{imageIdentity directory}"

    /// Reads one frame's payload; None at end of stream before the first length byte.
    let readFrame (stream: Stream) =
        let header = Array.zeroCreate<byte> 4
        let first = stream.ReadAtLeast(header.AsSpan(), 4, false)

        if first = 0 then
            Ok None
        elif first < 4 then
            Error "the stream ended inside a frame length"
        else
            let length = BinaryPrimitives.ReadUInt32LittleEndian(ReadOnlySpan header)

            if length = 0u || length > uint32 MaximumFrameBytes then
                Error $"frame length {length} is outside 1..{MaximumFrameBytes}"
            else
                let payload = Array.zeroCreate<byte> (int length)

                if stream.ReadAtLeast(payload.AsSpan(), payload.Length, false) < payload.Length then
                    Error "the stream ended inside a frame"
                else
                    Ok(Some payload)

    /// Writes one frame (length prefix and payload) and flushes it.
    let writeFrame (stream: Stream) (payload: byte array) =
        if payload.Length = 0 || payload.Length > MaximumFrameBytes then
            invalidArg (nameof payload) $"frame length {payload.Length} is outside 1..{MaximumFrameBytes}"

        let header = Array.zeroCreate<byte> 4
        BinaryPrimitives.WriteUInt32LittleEndian(Span header, uint32 payload.Length)
        stream.Write(header, 0, header.Length)
        stream.Write(payload, 0, payload.Length)
        stream.Flush()

    let private json (write: Utf8JsonWriter -> unit) =
        use buffer = new MemoryStream()

        do
            use writer =
                new Utf8JsonWriter(buffer, JsonWriterOptions(Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping))

            writer.WriteStartObject()
            write writer
            writer.WriteEndObject()

        buffer.ToArray()

    /// The request frame a client sends (tests and the client use the same encoding).
    let requestFrame (arguments: string list) (workingDirectory: string) (environment: (string * string) seq) =
        json (fun writer ->
            writer.WriteStartArray "argv"

            for argument in arguments do
                writer.WriteStringValue argument

            writer.WriteEndArray()
            writer.WriteString("cwd", workingDirectory)
            writer.WriteStartObject "env"

            for name, value in environment do
                writer.WriteString(name, value)

            writer.WriteEndObject())

    /// The UTF-16LE code units of `text`, unpaired surrogates included (an Encoding would replace them).
    let private codeUnits (text: string) =
        let bytes = Array.zeroCreate<byte> (text.Length * 2)

        for index in 0 .. text.Length - 1 do
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(index * 2), uint16 text[index])

        bytes

    /// One output frame: `stream` is "stdout" or "stderr"; `data` carries `text` as base64 of its
    /// UTF-16LE code units.
    let outputFrame (stream: string) (text: string) =
        json (fun writer ->
            writer.WriteString("stream", stream)
            writer.WriteBase64String("data", ReadOnlySpan(codeUnits text)))

    /// The text of an output frame's `data`: the exact code units, unpaired surrogates included.
    let outputText (data: string) =
        try
            let bytes = Convert.FromBase64String data

            if bytes.Length % 2 <> 0 then
                Error "'data' is not a whole number of UTF-16 code units"
            else
                Ok(
                    String(
                        Array.init (bytes.Length / 2) (fun index ->
                            char (BinaryPrimitives.ReadUInt16LittleEndian(ReadOnlySpan(bytes, index * 2, 2))))
                    )
                )
        with :? FormatException ->
            Error "'data' is not base64"

    /// The final frame of a response.
    let exitFrame (code: int) =
        json (fun writer -> writer.WriteNumber("exit", code))

    /// Decodes a request frame: exactly `argv` (strings), `cwd` (a fully qualified path) and
    /// `env` (string values; names unique under the platform comparer), each once. Invalid UTF-8
    /// and strings that are not valid UTF-16 (an escaped unpaired surrogate) refuse the request.
    let decodeRequest (payload: byte array) =
        try
            use document = JsonDocument.Parse(ReadOnlyMemory payload)
            let root = document.RootElement

            let property name =
                match root.TryGetProperty(name: string) with
                | true, value -> Ok value
                | false, _ -> Error $"missing '{name}'"

            if root.ValueKind <> JsonValueKind.Object then
                Error "the request is not a JSON object"
            elif
                root.EnumerateObject()
                |> Seq.exists (fun member' -> member'.Name <> "argv" && member'.Name <> "cwd" && member'.Name <> "env")
            then
                Error "the request has a member other than argv, cwd and env"
            elif
                root.EnumerateObject()
                |> Seq.countBy _.Name
                |> Seq.exists (fun (_, count) -> count > 1)
            then
                Error "the request repeats a member"
            else
                property "argv"
                |> Result.bind (fun argv ->
                    if
                        argv.ValueKind = JsonValueKind.Array
                        && argv.EnumerateArray()
                           |> Seq.forall (fun item -> item.ValueKind = JsonValueKind.String)
                    then
                        Ok(argv.EnumerateArray() |> Seq.map _.GetString() |> List.ofSeq)
                    else
                        Error "'argv' is not an array of strings")
                |> Result.bind (fun arguments ->
                    property "cwd"
                    |> Result.bind (fun cwd ->
                        match cwd.ValueKind with
                        | JsonValueKind.String when Path.IsPathFullyQualified(cwd.GetString()) ->
                            Ok(arguments, cwd.GetString())
                        | _ -> Error "'cwd' is not a fully qualified path"))
                |> Result.bind (fun (arguments, cwd) ->
                    property "env"
                    |> Result.bind (fun env ->
                        if
                            env.ValueKind = JsonValueKind.Object
                            && env.EnumerateObject()
                               |> Seq.forall (fun variable -> variable.Value.ValueKind = JsonValueKind.String)
                        then
                            env.EnumerateObject()
                            |> Seq.map (fun variable -> variable.Name, variable.Value.GetString())
                            |> List.ofSeq
                            |> BuildRequest.environment
                        else
                            Error "'env' is not an object of strings")
                    |> Result.map (fun environment ->
                        { Arguments = arguments
                          WorkingDirectory = cwd
                          Environment = environment }))
        with
        | :? JsonException as problem -> Error $"invalid JSON: {problem.Message}"
        // JsonElement.GetString and JsonProperty.Name reject text that is not valid UTF-16 or
        // UTF-8; such a request cannot be run exactly here.
        | :? InvalidOperationException as problem -> Error $"invalid text: {problem.Message}"
        | :? ArgumentException as problem -> Error $"invalid text: {problem.Message}"

/// Collects one request's output in write order as stdout/stderr segments. Consecutive writes
/// to one stream join one segment; `Frames` splits segments into frames of at most
/// MaximumDataChars code units, never inside a surrogate pair.
[<Sealed>]
type HostOutput() =
    let segments = Collections.Generic.List<string * StringBuilder>()

    member internal _.Append(stream: string, text: string) =
        if not (String.IsNullOrEmpty text) then
            lock segments (fun () ->
                if segments.Count > 0 && fst segments[segments.Count - 1] = stream then
                    (snd segments[segments.Count - 1]).Append text |> ignore
                else
                    segments.Add((stream, StringBuilder(text))))

    /// The output frames in write order.
    member _.Frames() =
        lock segments (fun () ->
            [ for stream, builder in segments do
                  let text = builder.ToString()
                  let mutable start = 0

                  while start < text.Length do
                      let mutable length = min CompileHostProtocol.MaximumDataChars (text.Length - start)

                      if start + length < text.Length && Char.IsHighSurrogate text[start + length - 1] then
                          length <- length - 1

                      yield CompileHostProtocol.outputFrame stream (text.Substring(start, length))
                      start <- start + length ])

    /// A writer whose text joins `stream`'s segments.
    member this.Writer(stream: string) =
        new HostOutputWriter(this, stream) :> TextWriter

and [<Sealed>] HostOutputWriter internal (output: HostOutput, stream: string) =
    inherit TextWriter()

    override _.Encoding = Encoding.UTF8
    override _.Write(value: char) = output.Append(stream, string value)
    override _.Write(value: string) = output.Append(stream, value)

    override _.Write(buffer: char array, index: int, count: int) =
        output.Append(stream, String(buffer, index, count))
