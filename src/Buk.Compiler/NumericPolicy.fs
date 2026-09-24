// What this file is:
// NumericPolicy classifies integer tokens against parsed named-constant initializer ranges.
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

    /// True when an integer token spells a value in 0..MaximumExemptValue.
    /// The accumulator stops as soon as the value exceeds the exemption, so arbitrarily long
    /// spellings (for example many leading zeros) cannot overflow. Unrecognized digits are not
    /// exempt; the lexer reports them separately.
    let isExemptIntegerSpelling (text: string) =
        let digits = text.Replace("_", "")

        let radix, body =
            if digits.StartsWith("0x", System.StringComparison.OrdinalIgnoreCase) then
                16UL, digits.Substring 2
            elif digits.StartsWith("0b", System.StringComparison.OrdinalIgnoreCase) then
                2UL, digits.Substring 2
            else
                10UL, digits

        let digitValue character =
            if character >= '0' && character <= '9' then
                Some(uint64 character - uint64 '0')
            elif character >= 'a' && character <= 'f' then
                Some(uint64 character - uint64 'a' + 10UL)
            elif character >= 'A' && character <= 'F' then
                Some(uint64 character - uint64 'A' + 10UL)
            else
                None

        let mutable value = 0UL
        let mutable exempt = body.Length > 0
        let mutable index = 0

        while exempt && index < body.Length do
            match digitValue body[index] with
            | Some digit when digit < radix ->
                value <- value * radix + digit
                exempt <- value <= MaximumExemptValue
            | _ -> exempt <- false

            index <- index + 1

        exempt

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

        [ for lexeme in tree.Lexemes do
              cancellation.ThrowIfCancellationRequested()

              match lexeme with
              | Token token when token.Kind = Integer && not (isExemptIntegerSpelling token.Text) ->
                  while index < ranges.Length
                        && ranges[index].Start + ranges[index].Length <= token.Range.Start do
                      cancellation.ThrowIfCancellationRequested()
                      index <- index + 1

                  let contained =
                      index < ranges.Length
                      && ranges[index].Start <= token.Range.Start
                      && token.Range.Start + token.Range.Length
                         <= ranges[index].Start + ranges[index].Length

                  if not contained then
                      yield
                          { Id = "STD001"
                            Category = Semantic
                            Stage = "numeric-policy"
                            FileId = Some tree.FileId
                            Range = Some token.Range
                            Message = "numeric literal requires a meaningful named constant initializer"
                            Related = []
                            Notes = [] }
              | _ -> () ]
