// What this file is:
// SourceText and its Text admission/access module.
// What it does:
// Decodes strict UTF-8, retains a byte hash and maps text positions to line/column pairs.
// Why and how:
// A private record and byte copies keep admitted content stable for later query keys.
// Lexer positions index the decoded .NET string, so line starts use UTF-16 offsets,
// while the content hash covers the original UTF-8 bytes.

namespace Buk.SourceSyntax

open System
open System.Text
open Buk.Base

type SourceText =
    private
        { FileId: SourceFileId
          Text: string
          Utf8: byte array
          Hash: ContentHash
          LineStarts: int array }

[<RequireQualifiedAccess>]
module Text =
    let private strictUtf8 = UTF8Encoding(false, true)

    let admit fileId (bytes: byte array) =
        try
            let text = strictUtf8.GetString bytes
            // Zero is always a line start, including for empty input. A newline adds
            // the following position, so a trailing newline has an empty final line.
            let starts = ResizeArray [ 0 ]

            for index in 0 .. text.Length - 1 do
                if text[index] = '\n' then
                    starts.Add(index + 1)

            Ok
                { FileId = fileId
                  Text = text
                  Utf8 = Array.copy bytes
                  Hash = ContentHash.ofBytes bytes
                  LineStarts = starts.ToArray() }
        with :? DecoderFallbackException as error ->
            Error error.Message

    let content source = source.Text
    let bytes source = Array.copy source.Utf8
    let hash source = source.Hash
    let fileId source = source.FileId

    let lineAndColumn position source =
        let bounded = Math.Clamp(position, 0, source.Text.Length)
        let mutable low = 0
        let mutable high = source.LineStarts.Length - 1

        // Find the last line start <= the clamped position. The upper midpoint makes
        // low advance when two candidates remain; reported coordinates are one-based.
        while low < high do
            let middle = (low + high + 1) / 2

            if source.LineStarts[middle] <= bounded then
                low <- middle
            else
                high <- middle - 1

        low + 1, bounded - source.LineStarts[low] + 1
