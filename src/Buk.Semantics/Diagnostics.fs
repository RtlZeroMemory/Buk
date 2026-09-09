// What this file is:
// Diagnostic records and the Diagnostics presentation module.
// What it does:
// Renders locations, related spans and notes, and orders diagnostics for presentation.
// Why and how:
// Stage owners supply meaning and source ranges; rendering preserves their messages
// while ordering uses file/start/stage/id rather than traversal order.

namespace Buk.Semantics

open Buk.Base

type DiagnosticCategory =
    | Syntax
    | Semantic
    | Project
    | Unsupported
    | Infrastructure
    | Invariant

type Diagnostic =
    { Id: string
      Category: DiagnosticCategory
      Stage: string
      FileId: SourceFileId option
      Range: TextRange option
      Message: string
      Related: TextRange list
      Notes: string list }

type CanonicalFixCandidate =
    { Id: string
      Range: TextRange
      Replacement: string
      Message: string
      Facts: (string * string) list }

[<RequireQualifiedAccess>]
module Diagnostics =
    let render diagnostic =
        let location =
            match diagnostic.FileId, diagnostic.Range with
            | Some fileId, Some range -> $"file{SourceFileId.value fileId}:{range.Start}+{range.Length}: "
            | _ -> ""

        let details =
            (diagnostic.Related
             |> List.map (fun range -> $"related: {range.Start}+{range.Length}"))
            @ (diagnostic.Notes |> List.map (fun note -> $"note: {note}"))
            |> List.map (fun detail -> $"\n  {detail}")
            |> String.concat ""

        $"{diagnostic.Id} [{diagnostic.Stage}] {location}{diagnostic.Message}{details}"

    let order diagnostics =
        diagnostics
        |> List.sortBy (fun value ->
            value.FileId
            |> Option.map SourceFileId.value
            |> Option.defaultValue System.Int32.MaxValue,
            value.Range |> Option.map _.Start |> Option.defaultValue System.Int32.MaxValue,
            value.Stage,
            value.Id)
