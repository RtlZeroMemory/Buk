// What this file is:
// HostProtocol, the client side of the compile host's wire format (plan §10.3 T2.7(c), PERF-PRODUCTS-001 R30).
// What it does:
// Writes the one request frame {argv, cwd, env} and reads the host's frames: output text
// {stream, data} in write order, then exactly one {exit}. A frame is a 4-byte little-endian
// length N (1..16,777,216) followed by N bytes of a UTF-8 JSON object without BOM. `data` is
// base64 of the UTF-16LE code units the command wrote (PERF-PRODUCTS-001 R46), at most 1,048,576 of them.
// Why and how:
// The framing has one owner on each side; the server's copy lives in the compiler. JSON goes
// through Utf8JsonWriter/JsonDocument because reflection serialization is unavailable under
// NativeAOT. A JSON string cannot carry an unpaired surrogate (Utf8JsonWriter substitutes
// U+FFFD), so output text travels as base64 code units and decodes exactly. Anything that is
// not a well-formed frame is a host failure, never output.
module Buk.Client.HostProtocol

open System
open System.Buffers.Binary
open System.Collections
open System.IO
open System.Text.Json

/// The largest frame payload either side accepts.
[<Literal>]
let MaxFrameBytes = 16777216

/// The most UTF-16 code units one output frame carries.
[<Literal>]
let MaxFrameCodeUnits = 1048576

// F# unions and records carry a generated debugger display that formats through FSharp.Core's
// reflection printer, which NativeAOT rejects (IL3050), so the client's types are classes.

/// A frame the host sends: the exact UTF-16 text written to stdout or stderr, or the exit code.
[<Sealed>]
type HostFrame private (toError: bool, text: string, exitCode: int option) =
    /// True for stderr text, false for stdout text.
    member _.ToError = toError
    member _.Text = text
    /// Some code for the exit frame.
    member _.ExitCode = exitCode
    static member Output(toError: bool, text: string) = HostFrame(toError, text, None)
    static member Exit(code: int) = HostFrame(false, "", Some code)

/// Bytes that are not a frame of this protocol: the client treats them as a host failure.
let private failure (reason: string) : 'T = raise (InvalidDataException reason)

let private writeFrame (stream: Stream) (payload: byte[]) =
    if payload.Length < 1 || payload.Length > MaxFrameBytes then
        failure "request frame exceeds the frame limit"

    let header = Array.zeroCreate<byte> 4
    BinaryPrimitives.WriteUInt32LittleEndian(Span header, uint32 payload.Length)
    stream.Write(header, 0, header.Length)
    stream.Write(payload, 0, payload.Length)
    stream.Flush()

/// The request payload: argv without the program name, the absolute working directory and the
/// entire environment snapshot.
let requestPayload (argv: string[]) (cwd: string) (environment: IDictionary) =
    use buffer = new MemoryStream()

    do
        use writer = new Utf8JsonWriter(buffer)
        writer.WriteStartObject()
        writer.WriteStartArray "argv"

        for argument in argv do
            writer.WriteStringValue argument

        writer.WriteEndArray()
        writer.WriteString("cwd", cwd)
        writer.WriteStartObject "env"

        for entry in Seq.cast<DictionaryEntry> environment do
            let value =
                match entry.Value with
                | :? string as value -> value
                | _ -> ""

            writer.WriteString((entry.Key :?> string), value)

        writer.WriteEndObject()
        writer.WriteEndObject()

    buffer.ToArray()

/// Sends the one request frame of this connection.
let writeRequest (stream: Stream) (argv: string[]) (cwd: string) (environment: IDictionary) =
    writeFrame stream (requestPayload argv cwd environment)

/// The exact text of an output frame's `data`: base64 of little-endian UTF-16 code units,
/// decoded unit by unit so an unpaired surrogate survives (an Encoding would replace it).
let private outputText (data: string) =
    let bytes =
        try
            Convert.FromBase64String data
        with :? FormatException ->
            failure "host output data is not base64"

    if bytes.Length % 2 <> 0 then
        failure "host output data is not whole UTF-16 code units"

    if bytes.Length / 2 > MaxFrameCodeUnits then
        failure "host output frame exceeds the code-unit limit"

    String(
        Array.init (bytes.Length / 2) (fun index ->
            char (BinaryPrimitives.ReadUInt16LittleEndian(ReadOnlySpan(bytes, index * 2, 2))))
    )

let private readFrom (stream: Stream) (buffer: byte[]) (start: int) =
    let mutable offset = start

    while offset < buffer.Length do
        let read = stream.Read(buffer, offset, buffer.Length - offset)

        if read = 0 then
            failure "the host closed the connection inside a frame"

        offset <- offset + read

/// Decodes one frame payload.
let decodeFrame (payload: byte[]) =
    let document =
        try
            JsonDocument.Parse(ReadOnlyMemory payload)
        with :? JsonException as error ->
            failure ("malformed host frame: " + error.Message)

    use document = document
    let root = document.RootElement

    if root.ValueKind <> JsonValueKind.Object then
        failure "host frame is not an object"

    let mutable exit = Unchecked.defaultof<JsonElement>
    let mutable stream = Unchecked.defaultof<JsonElement>
    let mutable data = Unchecked.defaultof<JsonElement>

    if root.TryGetProperty("exit", &exit) then
        match exit.ValueKind with
        | JsonValueKind.Number ->
            match exit.TryGetInt32() with
            | true, code -> HostFrame.Exit code
            | _ -> failure "host exit code is not an int32"
        | _ -> failure "host exit code is not a number"
    elif
        root.TryGetProperty("stream", &stream)
        && root.TryGetProperty("data", &data)
        && data.ValueKind = JsonValueKind.String
    then
        match stream.ValueKind, stream.GetString() with
        | JsonValueKind.String, "stdout" -> HostFrame.Output(false, outputText (data.GetString()))
        | JsonValueKind.String, "stderr" -> HostFrame.Output(true, outputText (data.GetString()))
        | _ -> failure "host frame names an unknown stream"
    else
        failure "host frame is neither output nor exit"

/// Reads the next frame; None when the host closed the connection at a frame boundary.
let readFrame (stream: Stream) =
    let header = Array.zeroCreate<byte> 4
    let first = stream.Read(header, 0, header.Length)

    if first = 0 then
        None
    else
        readFrom stream header first
        let length = BinaryPrimitives.ReadUInt32LittleEndian(ReadOnlySpan header)

        if length < 1u || length > uint32 MaxFrameBytes then
            failure "host frame length is outside the frame limit"

        let payload = Array.zeroCreate<byte> (int length)
        readFrom stream payload 0
        Some(decodeFrame payload)
