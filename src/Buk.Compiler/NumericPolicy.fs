// What this file is:
// NumericPolicy classifies integer tokens against parsed named-constant initializer ranges.
// What it does:
// Reports STD001 for numeric literal tokens outside those candidate initializer intervals.
// Why and how:
// Merged ordered intervals allow one forward token scan with cancellation checkpoints; ordinary
// package qualification must still establish that candidate initializers are valid source.
namespace Buk.Compiler

open System.Threading
open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module NumericPolicy =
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
              | Token token when token.Kind = Integer ->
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

    let admittedZeroSpans (zeros: TextRange list) =
        zeros |> Seq.map (fun range -> range.Start, range.Length) |> Set.ofSeq

    let isStructuralZeroExemption admitted id start length =
        id = "STD001" && Set.contains (start, length) admitted

    let exemptStructuralZeros (zeros: TextRange list) (problems: Diagnostic list) =
        let admitted = admittedZeroSpans zeros

        problems
        |> List.filter (fun problem ->
            match problem.Id, problem.Range with
            | id, Some range -> not (isStructuralZeroExemption admitted id range.Start range.Length)
            | _ -> true)

    let exemptSemanticStructuralZeros (zeros: TextRange list) (problems: SemanticDiagnosticV1 list) =
        let admitted = admittedZeroSpans zeros

        problems
        |> List.filter (fun problem ->
            match problem.Id, problem.Range with
            | id, Some range -> not (isStructuralZeroExemption admitted id range.Start range.Length)
            | _ -> true)
