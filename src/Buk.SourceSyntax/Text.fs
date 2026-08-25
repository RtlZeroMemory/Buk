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

        while low < high do
            let middle = (low + high + 1) / 2

            if source.LineStarts[middle] <= bounded then
                low <- middle
            else
                high <- middle - 1

        low + 1, bounded - source.LineStarts[low] + 1
