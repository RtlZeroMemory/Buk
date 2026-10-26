// What this file is:
// The parity render hook of the BP-R150 re-capture (ruling BP-R258): a test-only writer that the
// text-hashing parity goldens (DenseParity t3-7, PathologyParity t4-11d, MirRenumbering t4-5, the
// ImportFacts T2.1 selection and the WireClosure T3.13 closure rows, BP-R259f) call with the exact
// string they hash. BUK_PARITY_RECAPTURE=<directory> (BP-R260) records the value each complete-hash
// parity assertion computes (`recapture`), for the one re-capture's apply script.
// What it does:
// When BUK_PARITY_RENDER names a directory, `write` stores one JSON file per golden row under
// `<directory>/<group>/` holding the row key, the hash the test computes and the hashed text
// itself; `missing` records a pinned row whose corpus file no longer exists. Unset, both do nothing.
// Why and how:
// The goldens pin hashes only, so a decided delta cannot be classified field by field from them.
// The hook adds no second render path: each caller passes the text its assertion already hashes
// (MirRenumbering's rank render of the sealed body, which also stands for the t1-4, t3-2, t3-3,
// t1-6, t1-5, t3-fp1 and sealed-phase rows' bodies). Running the same tests on a base compiler and
// on a candidate with the variable set gives two directories that a classifier
// (roadmap/assessments/borrow-final-integration-001/classify-parity.py) compares row by row.
namespace Buk.Tests

open System
open System.IO
open System.Text
open System.Text.Json

module internal ParityRender =
    let private directory () =
        match Environment.GetEnvironmentVariable "BUK_PARITY_RENDER" with
        | null
        | "" -> None
        | value -> Some value

    /// True when BUK_PARITY_RENDER is set: callers then compute every row instead of stopping at
    /// the first mismatch.
    let enabled () = (directory ()).IsSome

    let private fileName (key: string) =
        let builder = StringBuilder()

        for character in key do
            builder.Append(
                if Char.IsLetterOrDigit character || character = '-' || character = '.' then
                    character
                else
                    '_'
            )
            |> ignore

        builder.ToString() + ".json"

    let private store (group: string) (key: string) (hash: string) (text: string) =
        match directory () with
        | None -> ()
        | Some root ->
            let folder = Path.Combine(root, group)
            Directory.CreateDirectory folder |> ignore

            let row = dict [ "key", key; "hash", hash; "text", text ]

            File.WriteAllText(
                Path.Combine(folder, fileName key),
                JsonSerializer.Serialize(row, JsonSerializerOptions(WriteIndented = false)),
                UTF8Encoding(false)
            )

    /// The golden fixture file of one parity task.
    let goldenFile task =
        Path.Combine(
            Helpers.repositoryRoot AppContext.BaseDirectory,
            "tests",
            "fixtures",
            "perf-parity",
            task + ".json"
        )

    /// Writes a re-captured golden (`BUK_PERF_PARITY_CAPTURE=1`, via the harness
    /// `goldens` command) and keeps the file's `#` notes, first and in file order.
    /// With `replace`, only `rows` change and every other row keeps its value and
    /// place (a capture of one group of the file); otherwise `rows` are all its
    /// rows. The one golden writer: no capture site serializes a golden itself.
    let writeGolden task replace (rows: (string * string) list) =
        let path = goldenFile task

        // JsonDocument enumerates in file order (Dictionary enumeration does not
        // promise it), which is what keeps a no-op re-capture byte-stable.
        let current =
            use document = JsonDocument.Parse(File.ReadAllText path)

            document.RootElement.EnumerateObject()
            |> Seq.map (fun entry -> entry.Name, entry.Value.GetString())
            |> Seq.toList

        // Existing keys keep their file order (a no-op re-capture writes the
        // file back unchanged); without `replace`, rows not re-captured drop.
        let fresh = Map.ofList rows
        let seen = Collections.Generic.HashSet<string>()
        let output = Collections.Generic.Dictionary<string, string>()

        for key, value in current do
            if key.StartsWith '#' then
                output[key] <- value
            else
                match Map.tryFind key fresh with
                | Some value ->
                    output[key] <- value
                    seen.Add key |> ignore
                | None ->
                    if replace then
                        output[key] <- value

        for key, value in rows do
            if not (seen.Contains key) then
                output[key] <- value

        let options =
            JsonSerializerOptions(
                WriteIndented = true,
                NewLine = "\n",
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            )

        File.WriteAllText(path, JsonSerializer.Serialize(output, options) + "\n")

    /// Records golden row `key` of `group`: the hash its test computes and the text it hashes.
    let write group key hash text = store group key hash text

    /// Records that golden row `key` of `group` names a corpus file that no longer exists.
    let missing group key = store group key "missing" ""

    let private recaptureDirectory () =
        match Environment.GetEnvironmentVariable "BUK_PARITY_RECAPTURE" with
        | null
        | "" -> None
        | value -> Some value

    /// True when BUK_PARITY_RECAPTURE is set (the BP-R150 re-capture, ruling BP-R260).
    let recapturing () = (recaptureDirectory ()).IsSome

    /// Under BUK_PARITY_RECAPTURE, records the value golden `golden` row `key` computes, from the
    /// same function its assertion compares; the apply script rewrites the fixture from these rows.
    let recapture (golden: string) (key: string) (value: string) =
        match recaptureDirectory () with
        | None -> ()
        | Some root ->
            let folder = Path.Combine(root, golden)
            Directory.CreateDirectory folder |> ignore

            File.WriteAllText(
                Path.Combine(folder, fileName key),
                JsonSerializer.Serialize(dict [ "key", key; "hash", value ]),
                UTF8Encoding(false)
            )
