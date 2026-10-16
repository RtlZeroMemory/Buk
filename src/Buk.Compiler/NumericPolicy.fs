// What this file is:
// NumericPolicy classifies numeric tokens, including interpolation spec digits, against parsed
// named-constant initializer ranges.
// What it does:
// Reports STD001 for integer literal tokens outside those candidate initializer intervals,
// except tokens whose value is 0, 1 or 2, which are exempt everywhere (owner decision D5).
// Why and how:
// Merged ordered intervals allow one forward token scan with cancellation checkpoints; ordinary
// package qualification must still establish that candidate initializers are valid source.
// The small-value exemption depends only on the token's integer value, never on nearby names
// or the binder's typed shape, so decimal, hexadecimal, binary and separated spellings of the
// same value classify identically. A negative literal is unary minus applied to its token.
namespace Buk.Compiler

open System.Threading
open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module NumericPolicy =
    /// Largest integer literal value exempt from the named-constant rule.
    [<Literal>]
    let MaximumExemptValue = 2UL

    /// True when an integer token spells a value in 0..MaximumExemptValue. The lexer's
    /// IntegerLiteral owner decodes every spelling; malformed or oversized ones are not exempt.
    let isExemptIntegerSpelling (text: string) =
        IntegerLiteral.tryValue text
        |> Option.exists (fun value -> value <= MaximumExemptValue)

    /// Initializer containment is provisional until ordinary package compilation succeeds.
    let diagnostics (cancellation: CancellationToken) (tree: SyntaxTree) =
        cancellation.ThrowIfCancellationRequested()

        // Adjacent or overlapping initializer ranges form one interval. The later cursor
        // advances only forward because lexer tokens and these merged ranges are ordered.
        let ranges =
            tree.ConstantInitializers
            |> List.sortBy _.Start
            |> List.fold
                (fun ranges current ->
                    cancellation.ThrowIfCancellationRequested()

                    match ranges with
                    | previous :: rest when current.Start <= previous.Start + previous.Length ->
                        TextRange.create
                            previous.Start
                            (max (previous.Start + previous.Length) (current.Start + current.Length)
                             - previous.Start)
                        :: rest
                    | _ -> current :: ranges)
                []
            |> List.rev
            |> List.toArray

        let mutable index = 0

        // Static interpolation spec widths and precisions are decimal integer literals too
        // (grammar), so each digit run of a spec token classifies like an integer token.
        let specDigits (token: Token) =
            System.Text.RegularExpressions.Regex.Matches(token.Text, "[0-9](?:_?[0-9])*")
            |> Seq.filter (fun digits -> not (isExemptIntegerSpelling digits.Value))
            |> Seq.map (fun digits -> TextRange.create (token.Range.Start + digits.Index) digits.Length)
            |> Seq.toList

        [ for lexeme in tree.Lexemes do
              cancellation.ThrowIfCancellationRequested()

              let candidates =
                  match lexeme with
                  | Token token when
                      token.Kind = Floating
                      || (token.Kind = Integer && not (isExemptIntegerSpelling token.Text))
                      ->
                      [ token.Range ]
                  | Token token when token.Kind = InterpolationSpec -> specDigits token
                  | _ -> []

              for range in candidates do
                  while index < ranges.Length
                        && ranges[index].Start + ranges[index].Length <= range.Start do
                      cancellation.ThrowIfCancellationRequested()
                      index <- index + 1

                  let contained =
                      index < ranges.Length
                      && ranges[index].Start <= range.Start
                      && range.Start + range.Length <= ranges[index].Start + ranges[index].Length

                  if not contained then
                      yield
                          { Id = "STD001"
                            Category = Semantic
                            Stage = "numeric-policy"
                            FileId = Some tree.FileId
                            Range = Some range
                            Message = "numeric literal requires a meaningful named constant initializer"
                            Related = []
                            Fixes = []
                            Notes = [] } ]
