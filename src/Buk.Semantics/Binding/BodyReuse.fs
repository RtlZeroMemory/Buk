// What this file is:
// BodyReuse, the position and input identities of body products kept across requests
// (PERF-IDENTITY-001 FRONT2, T4.7 c/d).
// What it does:
// Finds each ordinary body's braces in package space, encodes a product's source positions
// relative to its own body or in layer coordinates (the package text with every ordinary body
// removed), decodes them in a later binding, and computes the two input hashes of a `Body`
// product: its body text and the declaration layer it bound against. It also owns the inputs
// of one package binding: what a retaining binding keeps (`BodyReuseInputs`) and how its
// ordinary bodies execute (`BodyExecutionInputs`, T5.2), which are independent of each other.
// Why and how:
// A body product is reused only when its own text and the declaration layer are unchanged
// (stage 1 of the dependency rule, ruling R93): then the frozen import and declaration layers
// are identical, dense identities included, and only positions move. An edit moves every later
// position by the length change of the bodies before it, so a product stores positions relative
// to its body (the text is identical) or as layer coordinates (the text outside bodies is
// identical); a position inside another body has no stable coordinate and refuses reuse. The
// layer fingerprint is a hash of every lexeme outside the ordinary bodies at its layer
// coordinate, the member files and the binding environment the driver names (imports,
// authority, route), so equal fingerprints mean equal declaration inputs. The coordinate-only
// API is public for the HIR/MIR product boundary; binder key construction stays internal.
namespace Buk.Semantics

open System
open System.Security.Cryptography
open System.Text
open System.Threading
open Buk.Base
open Buk.SourceSyntax

/// What a driver supplies to a package binding that keeps body products across requests: the
/// retained executor the `Body` family lives on, the request's cancellation, the package and
/// the identity of everything outside the package source the binding reads (its imports'
/// identity, authority and route), which the layer fingerprint binds.
type BodyReuseInputs =
    { Queries: QueryExecutor
      Cancellation: CancellationToken
      Package: string
      Environment: string }

/// Raised inside a worker-private body attempt when its own recorded work for a limit
/// exceeds that limit's maximum: the attempt is incomplete, and its body binds fresh
/// through the canonical owner, which reproduces the exact capacity crossing.
exception BodyWorkIncomplete

/// One worker's private work capture over its own `QueryWorkRecorder`: `Check` records
/// one unit charge per call, `Charges` drains the recorded runs for canonical replay.
type WorkerWorkCapture =
    { Check: unit -> unit
      Charges: unit -> WorkCharge list }

/// How one package binding executes its ordinary bodies (T5.2), independent of whether
/// body products are retained across requests: the request's worker budget and width,
/// its cancellation, the canonical caller-only work check (the live executor's
/// `CheckWork`), the factory of worker-private work captures, and the canonical replay
/// of a worker's recorded charges (`QueryExecutor.ReplayWorkOrRaise`). Workers never
/// touch the query executor; only the canonical merge replays their charges into it.
type BodyExecutionInputs =
    { Workers: WorkerBudget
      Jobs: int
      Cancellation: CancellationToken
      CheckWork: unit -> unit
      WorkerWork: unit -> WorkerWorkCapture
      ReplayWork: WorkCharge list -> unit }

[<RequireQualifiedAccess>]
module BodyExecutionInputs =
    /// Serial execution under `checkWork`: one job; no worker capture is ever minted.
    let serial (checkWork: unit -> unit) : BodyExecutionInputs =
        { Workers = WorkerBudget.shared
          Jobs = 1
          Cancellation = CancellationToken.None
          CheckWork = checkWork
          WorkerWork =
            fun () ->
                { Check = checkWork
                  Charges = fun () -> [] }
          ReplayWork = ignore }

    /// The factory of worker-private captures for one work limit: each capture records
    /// its checks on its own recorder and trips `BodyWorkIncomplete` when its own
    /// recorded amount exceeds `maximum`, so a speculative attempt never runs unbounded.
    let workerWork (limit: string) (maximum: int) (cancellation: CancellationToken) () : WorkerWorkCapture =
        let recorder = QueryWorkRecorder()
        let mutable total = 0L

        { Check =
            fun () ->
                cancellation.ThrowIfCancellationRequested()
                recorder.Record(limit, maximum, 1L, 1L, None)
                total <- total + 1L

                if total > int64 maximum then
                    raise BodyWorkIncomplete
          Charges = fun () -> recorder.Take() }

[<RequireQualifiedAccess>]
module BodyReuse =
    let private rangeOf =
        function
        | Trivia(_, _, range) -> range
        | Token token -> token.Range

    let private textOf =
        function
        | Trivia(_, text, _) -> text
        | Token token -> token.Text

    let private tagOf =
        function
        | Trivia(Whitespace, _, _) -> "w"
        | Trivia(LineComment, _, _) -> "l"
        | Trivia(BlockComment, _, _) -> "b"
        | Token _ -> "t"

    /// The package's lexemes in position order.
    let internal lexemes (tree: SyntaxTree) =
        let values = tree.Lexemes

        let sorted =
            values
            |> Array.pairwise
            |> Array.forall (fun (left, right) -> (rangeOf left).Start <= (rangeOf right).Start)

        if sorted then
            values
        else
            values |> Array.sortBy (fun lexeme -> (rangeOf lexeme).Start)

    // The index of the last lexeme starting before `position` (-1 when none).
    let private lastBefore (lexemes: Lexeme array) position =
        let mutable low = 0
        let mutable high = lexemes.Length - 1
        let mutable found = -1

        while low <= high do
            let middle = low + (high - low) / 2

            if (rangeOf lexemes[middle]).Start < position then
                found <- middle
                low <- middle + 1
            else
                high <- middle - 1

        found

    /// The braces of a function body in package space, `[open, close end)`, when the function's
    /// source ends with its body; a generated or declaration-only function has none.
    let internal span (lexemes: Lexeme array) (syntax: FunctionSyntax) =
        let finish = syntax.Range.Start + syntax.Range.Length

        let rec closing index =
            if index < 0 then
                None
            else
                match lexemes[index] with
                | Trivia _ -> closing (index - 1)
                | Token token when token.Text = "}" && token.Range.Start + token.Range.Length = finish -> Some index
                | Token _ -> None

        let rec opening index depth =
            if index < 0 then
                None
            else
                match lexemes[index] with
                | Token token when token.Range.Start < syntax.Range.Start -> None
                | Token token when token.Text = "}" -> opening (index - 1) (depth + 1)
                | Token token when token.Text = "{" && depth = 1 -> Some token.Range.Start
                | Token token when token.Text = "{" -> opening (index - 1) (depth - 1)
                | _ -> opening (index - 1) depth

        if syntax.DeclarationOnly || syntax.Range.Length <= 0 then
            None
        else
            closing (lastBefore lexemes finish)
            |> Option.bind (fun close -> opening (close - 1) 1)
            |> Option.map (fun start -> start, finish)

    /// The ordinary bodies of one binding, sorted and disjoint, with prefix sums of their
    /// lengths and their starts in layer coordinates.
    type Spans =
        { Starts: int array
          Ends: int array
          Prefix: int array
          LayerStarts: int array }

    /// One explicitly known source body and its package's existing coordinate table.
    type Coordinates =
        { Spans: Spans
          Own: (int * int) option }

    /// One package binding's source coordinates: its one span table beside each known
    /// function's own span. The table lives beside the map, never inside every entry,
    /// so a structural fingerprint of a program carrying these coordinates walks the
    /// table once instead of once per function.
    type SourceCoordinates =
        { Spans: Spans
          Own: Map<FunctionId, (int * int) option> }

    /// The empty source coordinates of a one-shot binding (no table, no known bodies).
    let emptySourceCoordinates: SourceCoordinates =
        { Spans =
            { Starts = [||]
              Ends = [||]
              Prefix = [| 0 |]
              LayerStarts = [||] }
          Own = Map.empty }

    /// One function's coordinates in a binding's table, when its source body is known.
    let sourceCoordinate (coordinates: SourceCoordinates) functionId =
        coordinates.Own
        |> Map.tryFind functionId
        |> Option.map (fun own -> { Spans = coordinates.Spans; Own = own }: Coordinates)

    /// Applications inherit their explicit template's source owner. Declaration identities
    /// never follow application aliases; unequal owners of one identity refuse coordinates.
    let withApplications (applications: seq<FunctionId * FunctionId>) (coordinates: SourceCoordinates) =
        let mutable mapped = coordinates.Own
        let mutable refused = Set.empty

        for identity, template in applications do
            match Map.tryFind template coordinates.Own with
            | Some own when not (refused.Contains identity) ->
                match Map.tryFind identity mapped with
                | None -> mapped <- Map.add identity own mapped
                | Some previous when previous = own -> ()
                | Some _ ->
                    mapped <- Map.remove identity mapped
                    refused <- Set.add identity refused
            | _ -> ()

        { coordinates with Own = mapped }

    /// The spans of the given bodies; a span overlapping an earlier one is dropped (its body
    /// keeps no relative positions).
    let spans (bodies: (int * int) seq) =
        let accepted = ResizeArray<int * int>()

        for start, finish in bodies |> Seq.distinct |> Seq.sortBy fst do
            if accepted.Count = 0 || snd accepted[accepted.Count - 1] <= start then
                accepted.Add(start, finish)

        let starts = accepted |> Seq.map fst |> Seq.toArray
        let ends = accepted |> Seq.map snd |> Seq.toArray
        let prefix = Array.zeroCreate (starts.Length + 1)

        for index = 0 to starts.Length - 1 do
            prefix[index + 1] <- prefix[index] + (ends[index] - starts[index])

        { Starts = starts
          Ends = ends
          Prefix = prefix
          LayerStarts = Array.init starts.Length (fun index -> starts[index] - prefix[index]) }

    // The number of values not greater than `value` in an ascending array.
    let private countAtMost (values: int array) value =
        let mutable low = 0
        let mutable high = values.Length

        while low < high do
            let middle = low + (high - low) / 2

            if values[middle] <= value then
                low <- middle + 1
            else
                high <- middle

        low

    /// Whether the spans hold this exact body span.
    let holds (spans: Spans) (start, finish) =
        let index = countAtMost spans.Starts start - 1
        index >= 0 && spans.Starts[index] = start && spans.Ends[index] = finish

    /// The existing source/generated/application coordinate producer, shared by HIR lowering
    /// and retained bound capture. Empty one-shot source tables do no preparation.
    let coordinates (bound: BoundModule) =
        let sources = bound.Modules.SourceBodies

        if sources.IsEmpty then
            emptySourceCoordinates
        else
            let spans = sources |> Map.values |> spans

            let declared =
                sources
                |> Map.toSeq
                |> Seq.choose (fun (identity, own) -> if holds spans own then Some(identity, Some own) else None)
                |> Map.ofSeq

            let generated =
                bound.Modules.GeneratedFunctions
                |> Map.fold
                    (fun known identity origin ->
                        match Map.tryFind origin.Declaration declared with
                        | Some own -> Map.add identity own known
                        | None -> known)
                    declared

            bound.FunctionApplications
            |> Seq.map (fun application -> application.FunctionId, application.TemplateFunctionId)
            |> fun applications -> withApplications applications { Spans = spans; Own = generated }

    /// Encodes a position: relative to the body's own span (>= 0), else in layer coordinates
    /// (< 0); None for a position inside another body.
    let encode (spans: Spans) (own: (int * int) option) position =
        match own with
        | Some(start, finish) when position >= start && position <= finish -> Some(position - start)
        | _ ->
            let index = countAtMost spans.Starts position - 1

            if index >= 0 && position < spans.Ends[index] then
                None
            else
                Some(-1 - (position - spans.Prefix[index + 1]))

    /// Decodes an encoded position against the current spans and the body's current span.
    let decode (spans: Spans) (own: (int * int) option) value =
        if value >= 0 then
            match own with
            | Some(start, _) -> start + value
            | None -> invalidOp "BND007 a body-relative position for a body without a span"
        else
            let layer = -1 - value
            layer + spans.Prefix[countAtMost spans.LayerStarts layer]

    let private append (hash: IncrementalHash) (text: string) =
        let bytes = Encoding.UTF8.GetBytes text
        hash.AppendData(BitConverter.GetBytes bytes.Length)
        hash.AppendData bytes

    let private digest (hash: IncrementalHash) =
        Convert.ToHexStringLower(hash.GetHashAndReset())

    /// The declaration layer's fingerprint: every lexeme outside the ordinary bodies at its
    /// layer coordinate, the member files and the binding environment.
    let internal layerFingerprint (lexemes: Lexeme array) (tree: SyntaxTree) (spans: Spans) (environment: string) =
        use hash = IncrementalHash.CreateHash HashAlgorithmName.SHA256
        append hash "buk.body-layer.v1"
        append hash environment

        for module' in tree.Modules do
            append hash module'.File
            append hash (string (SourceFileId.value module'.FileId))

            for position in [ module'.Extent.Start; module'.Extent.Start + module'.Extent.Length ] do
                append hash (string (encode spans None position |> Option.defaultValue Int32.MinValue))

        let mutable span = 0

        for lexeme in lexemes do
            let range = rangeOf lexeme

            while span < spans.Starts.Length && spans.Ends[span] <= range.Start do
                span <- span + 1

            let inside = span < spans.Starts.Length && spans.Starts[span] <= range.Start

            if not inside then
                append hash (tagOf lexeme)
                append hash (textOf lexeme)
                append hash (string (range.Start - spans.Prefix[span]))

        digest hash

    /// The hash of one body's text: its lexemes with their positions relative to the body.
    let internal bodyHash (lexemes: Lexeme array) (start, finish) =
        use hash = IncrementalHash.CreateHash HashAlgorithmName.SHA256
        append hash "buk.body-text.v1"
        let mutable index = lastBefore lexemes start + 1

        while index < lexemes.Length && (rangeOf lexemes[index]).Start < finish do
            let lexeme = lexemes[index]
            append hash (tagOf lexeme)
            append hash (textOf lexeme)
            append hash (string ((rangeOf lexeme).Start - start))
            index <- index + 1

        digest hash

    /// The `Body` family key (rulings R93/R121): `Body:<declaration stable key>@<input hash>`, the
    /// input hash covering the body text and the declaration layer.
    let internal key (stableKey: string) (body: string) (layer: string) =
        use hash = IncrementalHash.CreateHash HashAlgorithmName.SHA256
        append hash body
        append hash layer
        $"Body:{stableKey}@{digest hash}"
