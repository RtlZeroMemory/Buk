// What this file is:
// MirSourceDiagnostics presents MIR admission rejections as compiler failures.
// What it does:
// Renders a source violation's borrow conflicts (SEM202) and suspension crossings (SEM349)
// as located user diagnostics with source names and labelled related spans, and reports every
// other rejection as a compiler invariant failure.
// Why and how:
// The MIR producer classifies each rejection (the table in compiler/diagnostics.md); this module
// never reclassifies by message text. Names come from the declaration ranges in the MIR source
// map: the first identifier of a binding's range that is not a keyword. A place without a
// recorded range is described in words, never by its MIR identity.
namespace Buk.Compiler

open System.Text.RegularExpressions
open Buk.Base
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax

module internal MirSourceDiagnostics =
    let private keywords = Set.ofList [ "change"; "in"; "let"; "take"; "using"; "var" ]

    // Name-first slots put the binding first (`change value: T`); taking the last token would
    // display the type. Local declarations also start with their binding name.
    let private placeName (source: SourceText) (origin: TextRange option) =
        let text = Text.content source

        origin
        |> Option.bind (fun range ->
            if range.Start < 0 || range.Length < 0 || range.Start + range.Length > text.Length then
                None
            else
                Regex.Matches(text.Substring(range.Start, range.Length), "[A-Za-z_][A-Za-z0-9_]*")
                |> Seq.cast<Match>
                |> Seq.map _.Value
                |> Seq.tryFind (keywords.Contains >> not))

    let private quoted fallback =
        function
        | Some name -> $"'{name}'"
        | None -> fallback

    /// The source operation that ends a loan of this kind.
    let conflictName =
        function
        | ResetInvalidationLoan
        | ResetRetentionLoan -> "reset"
        | RewindInvalidationLoan
        | RewindRetentionLoan -> "rewind"
        | ReleaseInvalidationLoan
        | ReleaseRetentionLoan -> "release"
        | _ -> "Next/Change"

    let private loanName =
        function
        | SharedLoan -> "a shared loan"
        | ExclusiveLoan -> "an exclusive lending loan"
        | BackingLoan -> "an authenticated backing"
        | InvalidationLoan
        | NextChangeRetentionLoan -> "a next-Change invalidator"
        | ResetInvalidationLoan
        | ResetRetentionLoan -> "a reset invalidator"
        | RewindInvalidationLoan
        | RewindRetentionLoan -> "a rewind invalidator"
        | ReleaseInvalidationLoan
        | ReleaseRetentionLoan -> "a release invalidator"
        | GenerationBoundLoan -> "a generation bound"

    let private rank (conflict: BorrowConflict) =
        match conflict.LoanKind with
        | ExclusiveLoan -> 0
        | InvalidationLoan
        | ResetInvalidationLoan
        | RewindInvalidationLoan
        | ReleaseInvalidationLoan -> 1
        | SharedLoan -> 2
        | BackingLoan -> 3
        | _ -> 4

    // One span keeps the first label that claims it, so a declaration that is also the
    // borrow site is not listed twice.
    let private related (spans: (TextRange option * string) list) =
        spans
        |> List.choose (fun (range, label) -> range |> Option.map (fun span -> { Span = span; Label = label }))
        |> List.distinctBy _.Span

    /// One SEM202 per conflicting activation of one borrowed item, using its most specific loan.
    /// The primary span is the activation; the borrow, the later use and the places are labelled.
    let borrowDiagnostics (source: SourceText) (conflicts: SourcedBorrowConflict list) =
        conflicts
        |> List.groupBy (fun sourced -> sourced.Borrow.FunctionId, sourced.Borrow.Item, sourced.Borrow.ConflictAt)
        |> List.map (fun (_, grouped) ->
            let sourced = grouped |> List.minBy (_.Borrow >> rank)
            let conflict = sourced.Borrow
            let origins = sourced.BorrowOrigins
            let sourceName = placeName source origins.SourceOrigin
            let itemName = placeName source origins.ItemOrigin
            let operation = conflictName conflict.LoanKind
            let sourceText = quoted "the borrowed place" sourceName
            let itemText = quoted "the borrowed item" itemName

            let backings =
                origins.BackingOrigins
                |> List.map (fun origin ->
                    let backing = quoted "this place" (placeName source origin)
                    origin, $"{backing} backs {itemText}")

            { Id = "SEM202"
              Category = Semantic
              Stage = "borrow"
              FileId = Some(Text.fileId source)
              Range = origins.ConflictOrigin |> Option.orElse origins.FunctionOrigin
              Message =
                $"conflicting {operation} on source place {sourceText} while yielded item {itemText} remains live"
              Related =
                related (
                    [ origins.IssuedOrigin, $"{sourceText} is borrowed here"
                      origins.WitnessUseOrigin, $"{itemText} is used later here"
                      origins.SourceOrigin, $"{sourceText} is declared here"
                      origins.ItemOrigin, $"{itemText} is declared here" ]
                    @ backings
                )
              Notes =
                [ $"{itemText} holds {loanName conflict.LoanKind} on {sourceText}; the {operation} here ends it"
                  + (if origins.WitnessUseOrigin.IsSome then
                         $" while {itemText} is still used"
                     else
                         $" while {itemText} is live") ] })
        |> Diagnostics.order

    /// One SEM349 per value and suspension. The primary span is the suspension; the value's
    /// declaration is labelled.
    let suspensionDiagnostics (source: SourceText) (conflicts: SourcedSuspensionConflict list) =
        conflicts
        |> List.distinctBy (fun sourced ->
            sourced.ValueOrigin, sourced.SuspensionOrigin, sourced.Suspension.Requirement)
        |> List.map (fun sourced ->
            let name = placeName source sourced.ValueOrigin
            let value = quoted "a value" name
            let theValue = quoted "the value" name

            let message, note =
                match sourced.Suspension.Requirement with
                | NoSuspendRequirement ->
                    $"{value} cannot stay live across this await: its type must not be held while the function is suspended",
                    $"release {theValue} before the await, or acquire it after the await"
                | RetainedSharedBackingRequirement ->
                    $"{value} is borrowed across this await without a backing that stays valid while the function is suspended",
                    "end the borrow before the await, or borrow from a place that outlives the suspension"
                | ContextRequirement fact ->
                    $"{value} requires {fact} context, which this await does not preserve",
                    "finish using the value before the await"

            { Id = "SEM349"
              Category = Semantic
              Stage = "borrow"
              FileId = Some(Text.fileId source)
              Range = sourced.SuspensionOrigin |> Option.orElse sourced.EnclosingFunctionOrigin
              Message = message
              Related = related [ sourced.ValueOrigin, $"{theValue} is declared here" ]
              Notes = [ note ] })
        |> Diagnostics.order

    /// The user diagnostics of a source violation, ordered for presentation.
    let violationDiagnostics source (violation: MirSourceViolation) =
        borrowDiagnostics source violation.Borrows
        @ suspensionDiagnostics source violation.Suspensions
        |> Diagnostics.order

    /// The compiler failure for a MIR rejection of the package whose source is `source`.
    let failure source =
        function
        | SourceViolation violation ->
            match violationDiagnostics source violation with
            | [] -> CompilerInvariantFailure violation.VerifierProblem
            | diagnostics -> UserDiagnostics diagnostics
        | InvariantViolation problem -> CompilerInvariantFailure problem
