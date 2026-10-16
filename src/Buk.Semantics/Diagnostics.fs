// What this file is:
// Diagnostic records and the Diagnostics presentation module.
// What it does:
// Renders diagnostics structurally (file id and offsets) or, when the admitted source text is
// known, as path:line:column with the source line, a caret span and located, labelled
// related spans. Orders diagnostics for presentation.
// Why and how:
// Stage owners supply meaning, source ranges and the label of each related span; rendering
// preserves their text while ordering uses file/start/stage/id rather than traversal order. The structural `render` is
// the identity form used by query fingerprints and tests. Source rendering is presentation
// only: it maps UTF-16 offsets through SourceText line starts, and falls back to the
// structural form whenever the file is unknown or a range does not fit the supplied text.

namespace Buk.Semantics

open System
open Buk.Base
open Buk.SourceSyntax

type DiagnosticCategory =
    | Syntax
    | Semantic
    | Project
    | Unsupported
    | Infrastructure
    | Invariant

/// A secondary span in the primary diagnostic's file, with the stage's statement of its role
/// (for example "'items' is borrowed here").
type RelatedSpan = { Span: TextRange; Label: string }

type CanonicalFixCandidate =
    { Id: string
      Range: TextRange
      Replacement: string
      Message: string
      Facts: (string * string) list }

/// A stage's problem. `Fixes` are the repairs the stage itself proved from its own facts
/// (BORROW-WITNESS-001 T3.4, decision BP-R99), in the package source space like every
/// canonical fix candidate: never derived from the rendered text, empty for
/// a stage that proves none.
type Diagnostic =
    { Id: string
      Category: DiagnosticCategory
      Stage: string
      FileId: SourceFileId option
      Range: TextRange option
      Message: string
      Related: RelatedSpan list
      Notes: string list
      Fixes: CanonicalFixCandidate list }

/// The admitted source text that a diagnostic's FileId and ranges index, with its display path.
type DiagnosticSource =
    { SourceFile: string
      Content: SourceText }

/// One-based line/column coordinates of a range; the end is the exclusive end position.
type DiagnosticLocation =
    { File: string
      Line: int
      Column: int
      EndLine: int
      EndColumn: int }

[<RequireQualifiedAccess>]
module Diagnostics =
    let render diagnostic =
        let location =
            match diagnostic.FileId, diagnostic.Range with
            | Some fileId, Some range -> $"file{SourceFileId.value fileId}:{range.Start}+{range.Length}: "
            | _ -> ""

        let details =
            (diagnostic.Related
             |> List.map (fun related -> $"related: {related.Span.Start}+{related.Span.Length}: {related.Label}"))
            @ (diagnostic.Notes |> List.map (fun note -> $"note: {note}"))
            |> List.map (fun detail -> $"\n  {detail}")
            |> String.concat ""

        $"{diagnostic.Id} [{diagnostic.Stage}] {location}{diagnostic.Message}{details}"

    /// Locates `range` in `source`, or None when the range does not fit its text.
    let locate (source: DiagnosticSource) (range: TextRange) =
        let length = (Text.content source.Content).Length

        if range.Start < 0 || range.Length < 0 || range.Start + range.Length > length then
            None
        else
            let line, column = Text.lineAndColumn range.Start source.Content
            let endLine, endColumn = Text.lineAndColumn (TextRange.finish range) source.Content

            Some
                { File = source.SourceFile
                  Line = line
                  Column = column
                  EndLine = endLine
                  EndColumn = endColumn }

    /// The source location of a diagnostic's primary range when its file is known.
    let tryLocation (sources: SourceFileId -> DiagnosticSource option) diagnostic =
        match diagnostic.FileId, diagnostic.Range with
        | Some fileId, Some range -> sources fileId |> Option.bind (fun source -> locate source range)
        | _ -> None

    /// Related ranges share the primary diagnostic's file.
    let relatedLocations (sources: SourceFileId -> DiagnosticSource option) diagnostic =
        match diagnostic.FileId with
        | Some fileId ->
            match sources fileId with
            | Some source -> diagnostic.Related |> List.map (_.Span >> locate source)
            | None -> diagnostic.Related |> List.map (fun _ -> None)
        | None -> diagnostic.Related |> List.map (fun _ -> None)

    // One source line plus a caret underline. Tabs before the span are copied into the
    // underline so the carets align however the terminal expands them. A span that
    // continues past its first line is underlined to that line's end.
    let private excerpt (source: DiagnosticSource) (range: TextRange) (location: DiagnosticLocation) =
        let text = Text.content source.Content
        let lineStart = range.Start - (location.Column - 1)

        let lineEnd =
            match text.IndexOf('\n', lineStart) with
            | -1 -> text.Length
            | index -> index

        let lineText = text.Substring(lineStart, lineEnd - lineStart).TrimEnd('\r')
        let startIndex = min (location.Column - 1) lineText.Length

        let endIndex =
            if location.EndLine = location.Line then
                min (location.EndColumn - 1) lineText.Length
            else
                lineText.Length

        let padding =
            lineText.Substring(0, startIndex)
            |> String.map (fun character -> if character = '\t' then '\t' else ' ')

        let carets = String.replicate (max 1 (endIndex - startIndex)) "^"
        let number = string location.Line
        let gutter = String.replicate number.Length " "
        $"\n {number} | {lineText}\n {gutter} | {padding}{carets}"

    /// Renders `path:line:column: ID [stage] message`, the source excerpt, related spans as
    /// located notes and the stage's notes. Unknown files use the structural form.
    let renderWithSource (sources: SourceFileId -> DiagnosticSource option) diagnostic =
        match diagnostic.FileId |> Option.bind sources, diagnostic.Range, tryLocation sources diagnostic with
        | Some source, Some range, Some location ->
            let related =
                relatedLocations sources diagnostic
                |> List.zip diagnostic.Related
                |> List.map (fun (related, located) ->
                    match located with
                    | Some value -> $"\n  note: {value.File}:{value.Line}:{value.Column}: {related.Label}"
                    | None -> $"\n  note: {related.Label} (offset {related.Span.Start}+{related.Span.Length})")
                |> String.concat ""

            let notes =
                diagnostic.Notes
                |> List.map (fun note -> $"\n  note: {note}")
                |> String.concat ""

            $"{location.File}:{location.Line}:{location.Column}: {diagnostic.Id} [{diagnostic.Stage}] {diagnostic.Message}{excerpt source range location}{related}{notes}"
        | _ -> render diagnostic

    /// The member files of a package, as diagnostic sources keyed by their member file ids.
    let packageSources (sources: PackageSources) =
        PackageSources.members sources
        |> List.map (fun member' ->
            { SourceFile = member'.Path
              Content = member'.Source })

    /// Finds the source a diagnostic's file id names among `sources`.
    let lookup (sources: DiagnosticSource list) fileId =
        sources |> List.tryFind (fun source -> Text.fileId source.Content = fileId)

    /// Moves a diagnostic from a multi-member package's composite source space to the member
    /// file that contains its primary range. Related ranges in that file are kept; others become
    /// located notes. Diagnostics of a one-member package are unchanged.
    let localize (sources: PackageSources) (diagnostic: Diagnostic) =
        match diagnostic.FileId, diagnostic.Range with
        // A producer marks a problem without a source location by giving it no file; in a
        // multi-member package it is reported against the package manifest.
        | None, _ when PackageSources.isComposite sources ->
            let note = $"package: {PackageSources.manifest sources}"

            if List.contains note diagnostic.Notes then
                diagnostic
            else
                { diagnostic with
                    Notes = diagnostic.Notes @ [ note ] }
        | Some fileId, Some range when PackageSources.isComposite sources && fileId = PackageSources.fileId sources ->
            match PackageSources.localize range sources with
            | None -> diagnostic
            | Some(member', local) ->
                let related =
                    diagnostic.Related
                    |> List.map (fun related ->
                        match PackageSources.localize related.Span sources with
                        | Some(owner, local) when owner.RelativePath = member'.RelativePath ->
                            Choice1Of2 { related with Span = local }
                        | Some(owner, local) ->
                            let line, column = Text.lineAndColumn local.Start owner.Source
                            Choice2Of2 $"{related.Label}: {owner.RelativePath}:{line}:{column}"
                        | None ->
                            Choice2Of2 $"{related.Label}: package offset {related.Span.Start}+{related.Span.Length}")

                { diagnostic with
                    FileId = Some(Text.fileId member'.Source)
                    Range = Some local
                    Related =
                        related
                        |> List.choose (function
                            | Choice1Of2 range -> Some range
                            | Choice2Of2 _ -> None)
                    Notes =
                        diagnostic.Notes
                        @ (related
                           |> List.choose (function
                               | Choice2Of2 note -> Some note
                               | Choice1Of2 _ -> None)) }
        | _ -> diagnostic

    let order diagnostics =
        diagnostics
        |> List.sortBy (fun value ->
            value.FileId
            |> Option.map SourceFileId.value
            |> Option.defaultValue Int32.MaxValue,
            value.Range |> Option.map _.Start |> Option.defaultValue Int32.MaxValue,
            value.Stage,
            value.Id)
