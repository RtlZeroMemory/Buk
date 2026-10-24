// What this file is:
// MirSourceDiagnostics presents MIR admission rejections as compiler failures.
// What it does:
// Locates a source violation's witnesses against the SemanticGeneric source map and renders
// borrow conflicts (SEM202), suspension crossings (SEM349) and user-caused rules reported
// without a witness pair (SEM202, SEM350-SEM352, SEM397, and the unsupported SEM353) as user diagnostics with source names and
// labelled related spans. Every other rejection is a compiler invariant failure.
// Why and how:
// The MIR producer classifies each rejection by its rule (the table in
// compiler/diagnostics.md); this module never reclassifies by message text. A place or
// function is named by the first identifier token, as the canonical lexer reads it, of its
// declaration range, so keywords such as `use`, `let` or `take` are never taken for names.
// An entity without a recorded range is described in words, never by its MIR identity.
namespace Buk.Compiler

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax

module internal MirSourceDiagnostics =
    // The tokens of one source text, lexed once per rendered rejection.
    let private tokensOf (source: SourceText) =
        Lexer.lex source
        |> fst
        |> Array.choose (function
            | Token token -> Some token
            | _ -> None)

    let private tokensIn (tokens: Token array) (range: TextRange) =
        tokens
        |> Array.filter (fun token ->
            token.Range.Start >= range.Start
            && TextRange.finish token.Range <= TextRange.finish range)

    // A binding's declaration range starts with its keywords (`use`, `let`, `take`, ...)
    // and then its name, so the name is the range's first identifier token.
    let private nameIn tokens (origin: TextRange option) =
        origin
        |> Option.bind (fun range ->
            tokensIn tokens range
            |> Array.tryFind (fun token -> token.Kind = Identifier)
            |> Option.map _.Text)

    // A declared function's range starts with its attributes and modifiers, then `func` and
    // its name. A closure's range starts with its capture list or parameters and has no name.
    let private functionNameIn tokens (origin: TextRange option) =
        origin
        |> Option.bind (fun range ->
            let inRange = tokensIn tokens range

            match Array.tryHead inRange with
            | Some first when
                (match first.Kind with
                 | FuncKeyword
                 | ExportKeyword
                 // An `internal` function (package-wide) is named like an exported one (joins-gate O6).
                 | InternalKeyword
                 | UnsafeKeyword
                 | TrustedKeyword
                 | ExternKeyword
                 | At -> true
                 | _ -> false)
                ->
                inRange
                |> Array.tryFindIndex (fun token -> token.Kind = FuncKeyword)
                |> Option.bind (fun index -> Array.tryItem (index + 1) inRange)
                |> Option.filter (fun token -> token.Kind = Identifier)
                |> Option.map _.Text
            | _ -> None)

    // An allocator destination parameter is declared `in storage: Allocator`: the `in` keyword
    // starts its declaration or stands right before its range (source ergonomics, D-alloc).
    let private allocatorDeclaration (tokens: Token array) (origin: TextRange option) =
        origin
        |> Option.exists (fun range ->
            match tokensIn tokens range |> Array.tryHead with
            | Some first when first.Kind = InKeyword -> true
            | _ ->
                tokens
                |> Array.filter (fun token -> TextRange.finish token.Range <= range.Start)
                |> Array.tryLast
                |> Option.exists (fun token -> token.Kind = InKeyword))

    // The callee a call range names: the identifier just before its first argument list
    // (`scope.Spawn(...)` is 'Spawn'). None for a range that does not start with a call.
    let private callNameIn tokens (origin: TextRange option) =
        origin
        |> Option.bind (fun range ->
            let inRange = tokensIn tokens range

            inRange
            |> Array.tryFindIndex (fun token -> token.Kind = LeftParen)
            |> Option.filter (fun index -> index > 0)
            |> Option.map (fun index -> inRange[index - 1])
            |> Option.filter (fun token -> token.Kind = Identifier)
            |> Option.map _.Text)

    let private quoted fallback =
        function
        | Some name -> $"'{name}'"
        | None -> fallback

    /// The source operation that ends a loan of this kind, as explanations name it.
    let conflictName =
        function
        | ResetInvalidationLoan
        | ResetRetentionLoan -> "reset"
        | RewindInvalidationLoan
        | RewindRetentionLoan -> "rewind"
        | ReleaseInvalidationLoan
        | ReleaseRetentionLoan -> "release"
        | _ -> "Next/Change"

    // What happens to the borrowed place at the conflicting activation.
    let private conflictVerb =
        function
        | ResetInvalidationLoan
        | ResetRetentionLoan -> "reset"
        | RewindInvalidationLoan
        | RewindRetentionLoan -> "rewound"
        | ReleaseInvalidationLoan
        | ReleaseRetentionLoan -> "released"
        | _ -> "changed"

    // How `item` borrows from `source`, as one clause.
    let private holds loanKind item source =
        match loanKind with
        | SharedLoan -> $"{item} holds a shared borrow of {source}"
        | ExclusiveLoan -> $"{item} holds an exclusive borrow of {source}"
        | BackingLoan -> $"{item} borrows the storage of {source}"
        | InvalidationLoan
        | NextChangeRetentionLoan -> $"{item} borrows from {source} until {source} is changed"
        | ResetInvalidationLoan
        | ResetRetentionLoan -> $"{item} borrows from {source} until {source} is reset"
        | RewindInvalidationLoan
        | RewindRetentionLoan -> $"{item} borrows from {source} until {source} is rewound"
        | ReleaseInvalidationLoan
        | ReleaseRetentionLoan -> $"{item} borrows from {source} until {source} is released"
        | GenerationBoundLoan -> $"{item} is bound to the current generation of {source}"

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

    let private crossingText =
        function
        | NoSendRequired
        | ThreadLocalRequired -> "must stay on the thread that holds it"
        | NoSuspendRequired -> "must not be held while the function is suspended"
        | StableAddressRequired -> "must keep a stable address"
        | SendRequired -> "must be able to move to another thread"
        | ShareRequired
        | SyncRequired -> "must be shareable between threads"

    // The crossing fact as a crossing requirement names it (`crossing_requirement(value, send)`).
    let private crossingFactName =
        function
        | ShareRequired -> "share"
        | SendRequired -> "send"
        | SyncRequired -> "sync"
        | ThreadLocalRequired -> "thread_local"
        | NoSendRequired -> "no_send"
        | NoSuspendRequired -> "no_suspend"
        | StableAddressRequired -> "stable_address"

    // One span keeps the first label that claims it, so a declaration that is also the
    // borrow site is not listed twice.
    let private related (spans: (TextRange option * string) list) =
        spans
        |> List.choose (fun (range, label) -> range |> Option.map (fun span -> { Span = span; Label = label }))
        |> List.distinctBy _.Span

    // SEM354: a borrowed result outlives a computed argument, whether no place holds the
    // argument (BorrowedTemporaryResult) or the statement temporary holding it ends.
    let private temporaryResultMessage functionName =
        $"a borrowed result in {functionName} outlives its computed argument"

    let private temporaryResultAdvice =
        "bind the argument to a local first, then borrow from that local"

    // The source text of a range, on one line (a multi-line expression is joined by spaces).
    let private textOf (source: SourceText) (range: TextRange) =
        let content = Text.content source

        if range.Start >= 0 && range.Start + range.Length <= content.Length then
            Some(
                content.Substring(range.Start, range.Length).Split([| '\r'; '\n' |])
                |> Array.map _.Trim()
                |> Array.filter ((<>) "")
                |> String.concat " "
            )
        else
            None

    // CAN023, bind the temporary (BORROW-WITNESS-001 T3.4, FN5): the one repair of a statement
    // temporary whose borrowed result outlives the statement is to bind it to a local first. The
    // edit is proved from the witness and the statement's tokens alone, never from rendered text:
    // the loan is issued in a `let`/`var` statement whose initializer starts with the temporary,
    // and the temporary is the receiver of a member access (`Make(...).Get()`). Then nothing in
    // the statement is evaluated before the temporary, so hoisting it into `let temporary = ...;`
    // keeps the evaluation order, and the only change is that the temporary lives to the end of
    // the enclosing block instead of its statement. That is semantics-preserving when nothing in
    // its type runs user cleanup code (machine-applicable); otherwise the later cleanup is an
    // observable change (maybe-incorrect). Any other shape gets no candidate.
    let private bindTemporaryFix tokens (source: SourceText) (origins: BorrowConflictOrigins) =
        match origins.IssuedOrigin, origins.TemporaryOrigin with
        | Some statement, Some temporary when
            temporary.Start > statement.Start
            && TextRange.finish temporary < TextRange.finish statement
            ->
            let inStatement = tokensIn tokens statement
            let content = Text.content source

            let binding =
                match Array.toList inStatement with
                | keyword :: name :: _ when
                    (keyword.Kind = LetKeyword || keyword.Kind = VarKeyword)
                    && name.Kind = Identifier
                    ->
                    inStatement |> Array.tryFindIndex (fun token -> token.Kind = Equal)
                | _ -> None

            let startsInitializer =
                binding
                |> Option.bind (fun equal -> Array.tryItem (equal + 1) inStatement)
                |> Option.exists (fun first -> first.Range.Start = temporary.Start)

            let receiver =
                inStatement
                |> Array.tryFind (fun token -> token.Range.Start >= TextRange.finish temporary)
                |> Option.exists (fun next -> next.Kind = Dot)

            let terminated =
                inStatement
                |> Array.tryLast
                |> Option.exists (fun last -> last.Kind = Semicolon)

            if startsInitializer && receiver && terminated then
                let taken =
                    tokens
                    |> Array.choose (fun token -> if token.Kind = Identifier then Some token.Text else None)
                    |> Set.ofArray

                let name =
                    Seq.initInfinite (fun index -> if index = 0 then "temporary" else $"temporary{index}")
                    |> Seq.find (taken.Contains >> not)

                let lineStart =
                    if statement.Start = 0 then
                        0
                    else
                        content.LastIndexOf('\n', statement.Start - 1) + 1

                let indent = content.Substring(lineStart, statement.Start - lineStart)

                let separator =
                    if String.forall System.Char.IsWhiteSpace indent then
                        "\n" + indent
                    else
                        " "

                let expression = content.Substring(temporary.Start, temporary.Length)
                let prefix = content.Substring(statement.Start, temporary.Start - statement.Start)

                Some
                    { Id = "CAN023"
                      Applicability =
                        if origins.TemporaryCleanupIsStorageOnly then
                            MachineApplicable
                        else
                            MaybeIncorrect
                      Range = TextRange.create statement.Start (TextRange.finish temporary - statement.Start)
                      Replacement = $"let {name} = {expression};{separator}{prefix}{name}"
                      Message = $"bind the temporary `{expression}` to the local '{name}' before this statement"
                      Facts =
                        [ "proof", "statement-temporary-receiver"
                          "temporary", expression
                          "local", name ] }
            else
                None
        | _ -> None

    // A computed value lent by a call lives in a hidden local of its statement
    // (ownership.md: it lends within its call statement); that local has no source
    // declaration. A loan of it still live where its scope ends is a view kept past the
    // statement: SEM354, located at the call that lent it. The message names the temporary's
    // own expression when lowering recorded it (C25: the receiver whose result dies, not an
    // argument), and the advice is the repair for that expression.
    let private temporaryResultDiagnostic tokens (source: SourceText) (sourced: SourcedBorrowConflict) =
        let origins = sourced.BorrowOrigins
        let functionName = quoted "a closure" (functionNameIn tokens origins.FunctionOrigin)

        let range =
            origins.IssuedOrigin
            |> Option.orElse origins.ConflictOrigin
            |> Option.orElse origins.FunctionOrigin

        let expression = origins.TemporaryOrigin |> Option.bind (textOf source)
        let fix = bindTemporaryFix tokens source origins

        let message, fact, advice =
            match expression with
            | Some expression ->
                $"a borrowed result in {functionName} outlives the temporary value of `{expression}`, which is dropped at the end of its statement",
                $"the result borrows from the temporary value of `{expression}`",
                $"help: bind `{expression}` to a local before this statement, then borrow from that local"
            | None ->
                temporaryResultMessage functionName,
                "the result borrows from a computed value that its statement drops",
                "help: " + temporaryResultAdvice

        { Id = "SEM354"
          Category = Semantic
          Stage = "borrow"
          // A diagnostic without a source range is package-level (decision MD3).
          FileId = range |> Option.map (fun _ -> Text.fileId source)
          Range = range
          Message = message
          Related =
            related
                [ origins.TemporaryOrigin, "the temporary value is created here"
                  origins.WitnessUseOrigin, "the borrowed result is used here, after the statement"
                  origins.ConflictOrigin, "the temporary value is dropped here, at the end of its statement" ]
          Fixes = Option.toList fix
          Notes = [ fact; advice ] }

    let private outlivesStatementTemporary (sourced: SourcedBorrowConflict) =
        match sourced.Borrow.Error with
        | ConflictingAccess(_, _, ScopeEndAccess) -> sourced.BorrowOrigins.SourceIsStatementTemporary
        | _ -> false

    // One source conflict is one report: the conflicting source point and the borrowed
    // place. Several MIR activations of one source operation, several items borrowing the
    // place (an alias, a carrier, a hidden temporary) and every instance of one generic
    // template conflict there once. A conflict whose point has no source range keeps its
    // MIR identity.
    let private conflictKey (sourced: SourcedBorrowConflict) =
        let origins = sourced.BorrowOrigins

        match origins.ConflictOrigin with
        // A write's MIR points span its place read and the whole store; both start where
        // the source operation starts.
        | Some point ->
            Choice1Of2(
                origins.FunctionOrigin,
                point.Start,
                origins.SourceOrigin,
                (if origins.SourceOrigin.IsNone then
                     Some(sourced.Borrow.FunctionId, sourced.Borrow.Source)
                 else
                     None)
            )
        | None -> Choice2Of2(sourced.Borrow.FunctionId, sourced.Borrow.Item, sourced.Borrow.ConflictAt)

    // The witness a report names: an access that changes, moves or ends the place before a
    // read of it (a write reads its place first), then a loan whose later use the source
    // names, then one held by a named item other than the place itself (the view the user
    // must end), and only then the most specific loan. A loan the operation issues on its
    // own place has no later use and names only the place, so it never hides the live view.
    let private witnessPreference tokens (sourced: SourcedBorrowConflict) =
        let origins = sourced.BorrowOrigins
        let itemName = nameIn tokens origins.ItemOrigin

        (match sourced.Borrow.Error with
         | ConflictingAccess(_, _, ReadAccess) -> 1
         | _ -> 0),
        origins.WitnessUseOrigin.IsNone,
        (itemName.IsNone || itemName = nameIn tokens origins.SourceOrigin),
        rank sourced.Borrow

    // What happens to the borrowed place at the conflicting access (DQ-03): a read, a move,
    // the end of its scope, or the loan's own ending operation or a change.
    let private happensAt (conflict: BorrowConflict) =
        match conflict.Error with
        | ConflictingAccess(_, _, ScopeEndAccess) -> "goes out of scope"
        | ConflictingAccess(_, _, ReadAccess) -> "is read"
        | ConflictingAccess(_, _, MoveAccess) -> "is moved"
        | _ -> $"is {conflictVerb conflict.LoanKind}"

    // One borrow of a named place is one report (DIAG-003 item 23, audit H-22): every later
    // access that conflicts with the same live borrow (the borrowed result moved into a
    // binding, a reborrow, a scope end, each use of an overlapping borrow) is a consequence
    // of the one mistake, so it becomes a related note of the earliest located conflict. A
    // conflict located only by its function's start (no source point) ranks last. A loan
    // without a named source or issue point keeps one report per conflict point and
    // borrowed place, so distinct places never merge.
    let private oneReportPerBorrow (reports: (SourcedBorrowConflict * Diagnostic) list) =
        let borrowKey (sourced: SourcedBorrowConflict, diagnostic: Diagnostic) =
            let origins = sourced.BorrowOrigins

            match origins.SourceOrigin, origins.IssuedOrigin with
            | Some place, Some issued ->
                Choice1Of2(diagnostic.Id, origins.FunctionOrigin, origins.InstantiationOrigin, place, issued)
            | _ -> Choice2Of2(sourced.Borrow.FunctionId, sourced.Borrow.ConflictAt, sourced.Borrow.Source, diagnostic)

        let unlocated (sourced: SourcedBorrowConflict, _) =
            match sourced.BorrowOrigins.ConflictOrigin with
            | None -> true
            | Some point -> sourced.BorrowOrigins.FunctionOrigin = Some point

        reports
        |> List.groupBy borrowKey
        |> List.map (fun (_, group) ->
            let ordered =
                group
                |> List.sortBy (fun ((_, diagnostic) as report) ->
                    unlocated report, diagnostic.Range |> Option.map _.Start |> Option.defaultValue 0)

            let primarySource, primary = List.head ordered

            let consequences =
                ordered.Tail
                |> List.filter (unlocated >> not)
                |> List.choose (fun (_, diagnostic) -> diagnostic.Range)
                |> List.filter (fun range -> Some range <> primary.Range)
                |> List.distinct
                |> List.map (fun range ->
                    { Span = range
                      Label = "the same borrow also conflicts here" })

            primarySource,
            { primary with
                Related = primary.Related @ consequences |> List.distinctBy _.Span })

    let private conflictDiagnosticsWith tokens (source: SourceText) (conflicts: SourcedBorrowConflict list) =
        conflicts
        |> List.groupBy conflictKey
        |> List.map (fun (_, grouped) ->
            let sourced = grouped |> List.minBy (witnessPreference tokens)
            let conflict = sourced.Borrow
            let origins = sourced.BorrowOrigins
            let sourceName = nameIn tokens origins.SourceOrigin
            let itemName = nameIn tokens origins.ItemOrigin

            // A place is named by its root and the field path below it (T3.2); a statement
            // temporary by the expression that produced it.
            let sourceText =
                match sourceName, origins.TemporaryOrigin |> Option.bind (textOf source) with
                | Some name, _ -> $"'{name}{origins.SourcePath}'"
                | None, Some expression -> $"the temporary value of `{expression}`"
                | None, None -> "the borrowed place"

            let happens = happensAt conflict

            // A capture that borrows a place carries that place's name; naming both would
            // say the place borrows from itself.
            let selfNamed =
                conflict.Item = conflict.Source || (itemName.IsSome && itemName = sourceName)

            // A structured child's Change reservation (BP-R98) has no carrier: the child holds it.
            let reservation = conflict.ActivatedLocation.IsSome && conflict.Carriers.IsEmpty

            let itemText =
                if selfNamed then
                    "the borrow"
                else
                    itemName
                    |> Option.map (fun name -> $"'{name}{origins.ItemPath}'")
                    |> Option.defaultValue "the borrowed value"

            // A borrow that carries the place's own name (a capture of it, a structured
            // child's reservation) is named by the call that took it (DIAG-003 item 16).
            // The call that started the reserving child names it (DIAG-003 item 16; BP-R268: the
            // FN4 loan facts keep the reservation's issue point, the start call).
            let startCall = callNameIn tokens origins.IssuedOrigin

            let message =
                if reservation then
                    match startCall with
                    | Some call ->
                        $"{sourceText} {happens} here while the structured child started by the call to '{call}' still reserves it"
                    | None -> $"{sourceText} {happens} here while a structured child's reservation of it is still live"
                else
                    match selfNamed, callNameIn tokens origins.IssuedOrigin with
                    | true, Some call ->
                        $"{sourceText} {happens} here while the borrow taken by the call to '{call}' is still live"
                    | true, None -> $"{sourceText} {happens} here while a borrow of it is still live"
                    | false, _ -> $"{sourceText} {happens} here while {itemText}, which borrows from it, is still live"

            let backings =
                origins.BackingOrigins
                |> List.map (fun origin ->
                    let backing = quoted "this place" (nameIn tokens origin)
                    origin, $"{backing} holds the storage {itemText} borrows")

            let otherBorrows =
                grouped
                |> List.filter (fun other ->
                    other <> sourced
                    && other.BorrowOrigins.WitnessUseOrigin.IsSome
                    && (other.Borrow.WitnessUse |> Option.exists ((<>) other.Borrow.ConflictAt)))
                |> List.collect (fun other ->
                    let otherOrigins = other.BorrowOrigins
                    let otherName = nameIn tokens otherOrigins.ItemOrigin
                    let sameName = otherName.IsSome && otherName = sourceName

                    let otherItem =
                        if sameName then
                            "another borrow"
                        else
                            quoted "another borrowed value" otherName

                    let issued =
                        if sameName then
                            $"another borrow of {sourceText} is held here"
                        else
                            $"{otherItem} also borrows {sourceText} here"

                    [ otherOrigins.IssuedOrigin, issued
                      otherOrigins.WitnessUseOrigin, $"{otherItem} is also used later here" ])

            let scratchScopeEnd =
                match conflict.Error, conflict.LoanKind with
                | ConflictingAccess(_, _, ScopeEndAccess), BackingLoan -> origins.SourceIsScratchAllocator
                | _ -> false

            let id = if scratchScopeEnd then "SEM329" else "SEM202"

            // The facts (what holds what) are kept apart from the advice (`help:`), which is
            // derived from what happens at the conflict (T3.3). A change has two repairs that
            // both compile and observe different values (C26): using the borrow before the
            // change, or borrowing again after it; the advice names both, and no fix is offered.
            let fact =
                if reservation then
                    $"a structured child reserves {sourceText} for its change until the child joins"
                else
                    holds conflict.LoanKind itemText sourceText

            let advice =
                match origins.WitnessUseOrigin, conflict.Error with
                | _ when reservation ->
                    [ $"help: access {sourceText} after the structured child joins, or give the child a separate place to change" ]
                // A statement temporary ends inside its statement: no use can move before that,
                // so the repair is the one SEM354 names, binding it to a local (C25).
                | Some _, _ when sourceName.IsNone && origins.TemporaryOrigin.IsSome ->
                    origins.TemporaryOrigin
                    |> Option.bind (textOf source)
                    |> Option.map (fun expression ->
                        $"help: bind `{expression}` to a local before this statement, then borrow from that local")
                    |> Option.toList
                | None, _ -> []
                | Some _, _ when scratchScopeEnd ->
                    [ $"help: end that use of {itemText} inside the scratch block, or allocate what it holds outside the scratch region" ]
                | Some _, ConflictingAccess(_, _, ScopeEndAccess) ->
                    [ $"help: end that use of {itemText} before {sourceText} goes out of scope, or declare {sourceText} in a scope that outlives that use" ]
                | Some _, ConflictingAccess(_, _, (ReadAccess | MoveAccess)) ->
                    [ $"help: end that use of {itemText} before {sourceText} {happens}" ]
                | Some _, _ ->
                    [ $"help: end that use of {itemText} before {sourceText} {happens}, or borrow from {sourceText} again after it"
                      "no automatic fix: the two repairs compile and observe different values (the value before the change, or after it)" ]

            sourced,
            { Id = id
              Category = Semantic
              Stage = "borrow"
              // A diagnostic without a source range is package-level (decision MD3).
              FileId =
                (origins.ConflictOrigin |> Option.orElse origins.FunctionOrigin)
                |> Option.map (fun _ -> Text.fileId source)
              Range = origins.ConflictOrigin |> Option.orElse origins.FunctionOrigin
              Message = message
              Related =
                related (
                    [ origins.IssuedOrigin,
                      (match reservation, startCall with
                       | true, Some call ->
                           $"the call to '{call}' starts a structured child that reserves {sourceText} here"
                       | _ -> $"{sourceText} is borrowed here")
                      origins.ActivatedOrigin, $"the structured child's change of {sourceText} becomes active here"
                      origins.WitnessUseOrigin, $"{itemText} is used later here"
                      origins.SourceOrigin, $"{sourceText} is declared here"
                      origins.TemporaryOrigin, "the temporary value is created here"
                      origins.ItemOrigin, $"{itemText} is declared here" ]
                    @ backings
                    @ otherBorrows
                    @ [ origins.InstantiationOrigin, "this call instantiates the generic body" ]
                )
              Fixes = []
              Notes = fact :: advice })
        |> oneReportPerBorrow
        |> List.distinctBy (fun (sourced, diagnostic) ->
            let unnamedSource =
                if sourced.BorrowOrigins.SourceOrigin.IsNone then
                    Some(sourced.Borrow.FunctionId, sourced.Borrow.Source)
                else
                    None

            unnamedSource, diagnostic)
        |> List.map snd

    // A scope-end conflict of a statement temporary is SEM354, one per lending call; every
    // other conflict is SEM202.
    let private borrowDiagnosticsWith tokens (source: SourceText) (conflicts: SourcedBorrowConflict list) =
        let temporaries, others = conflicts |> List.partition outlivesStatementTemporary

        (temporaries
         |> List.distinctBy (fun sourced -> sourced.Borrow.FunctionId, sourced.Borrow.IssuedAt)
         |> List.map (temporaryResultDiagnostic tokens source))
        @ conflictDiagnosticsWith tokens source others

    let private suspensionDiagnosticsWith tokens (source: SourceText) (conflicts: SourcedSuspensionConflict list) =
        conflicts
        |> List.distinctBy (fun sourced ->
            sourced.ValueOrigin, sourced.SuspensionOrigin, sourced.Suspension.Requirement)
        |> List.map (fun sourced ->
            let name = nameIn tokens sourced.ValueOrigin
            let value = quoted "a value" name
            let theValue = quoted "the value" name

            let message, note =
                match sourced.Suspension.Requirement with
                | NoSuspendRequirement ->
                    $"{value} cannot stay live across this await: its type must not be held while the function is suspended",
                    $"help: release {theValue} before the await, or acquire it after the await"
                | RetainedSharedBackingRequirement ->
                    $"{value} is borrowed across this await without a backing that stays valid while the function is suspended",
                    "help: end the borrow before the await (move its later use before it), or borrow from a place that outlives the suspension"
                | ClosureEnvironmentRequirement ->
                    $"{value} holds a closure across this await whose environment is created again while an earlier one from the same closure expression is still held, so one frame slot cannot keep both",
                    "help: finish using the earlier closures before the await, or create the closure once outside the loop"
                | ErasedSelectableDispatchRequirement ->
                    $"this call's execution stays Selectable after specialization: no single execution is fixed for {value} it invokes, and runtime-erased Selectable dispatch is not supported",
                    "help: give the callable type the execution its values have (no marker for Direct, 'suspends always' for Suspending), keep the values it carries inside this package, or call a function whose execution is not Selectable"
                | ContextRequirement fact ->
                    $"{value} {crossingText fact}, which this await does not guarantee",
                    "help: finish using the value before the await"

            { Id =
                match sourced.Suspension.Requirement with
                | ErasedSelectableDispatchRequirement -> "SEM421"
                | _ -> "SEM349"
              Category = Semantic
              Stage = "borrow"
              // A diagnostic without a source range is package-level (decision MD3).
              FileId =
                (sourced.SuspensionOrigin |> Option.orElse sourced.EnclosingFunctionOrigin)
                |> Option.map (fun _ -> Text.fileId source)
              Range = sourced.SuspensionOrigin |> Option.orElse sourced.EnclosingFunctionOrigin
              Message = message
              Related =
                related
                    [ sourced.LaterUseOrigin, $"{theValue} is used here, after the await, so it is live across it"
                      sourced.ValueOrigin, $"{theValue} is declared here" ]
              Fixes = []
              Notes = [ note ] })

    let private contractDiagnostic
        tokens
        (sourced: SourcedRuleViolation)
        functionName
        (witness: ContractMismatchWitness)
        =
        // The contract's environment is the callable value's; only the supplied side can name
        // a captured one (joins-gate O5).
        let placeOn contractSide (place: BoundaryPlace) =
            let name =
                sourced.ContractInputs
                |> List.filter (fun (root, _) -> root = place.Root)
                |> List.choose (snd >> nameIn tokens)
                |> List.distinct
                |> String.concat ", "

            let root =
                if place.Root = ReceiverRoot then
                    "the receiver 'self'"
                elif name <> "" then
                    $"'{name}'"
                else
                    match place.Root with
                    | ReceiverRoot -> "the receiver 'self'"
                    | EnvironmentRoot when contractSide -> "the callable's environment"
                    | EnvironmentRoot -> "the captured environment"
                    | ParameterRoot _ -> "an input"
                    | ResultRoot -> "the result"

            root + (place.Path |> List.map (fun name -> "." + name) |> String.concat "")

        let place = placeOn false

        let namesOn contractSide places =
            places |> List.map (placeOn contractSide) |> List.distinct |> String.concat ", "

        let names = namesOn false

        let cause, advice =
            match witness.Mismatch with
            | ResultRelationMismatch(supplied, contract) ->
                $"its result relation over {names supplied} does not match the published result contract over {namesOn true contract}",
                "return from a permitted source with the permitted authority, or state the required result relation on the contract"
            | BackingMismatch(target, sources) ->
                $"it backs {place target} by the allocation of {names sources}, which its interface contract does not state",
                "state that backing on the interface method (`backed_by(...)`) or an associated relation that includes it"
            | RetentionMismatch places ->
                $"it retains {names places} beyond the retention permitted by the contract",
                "stop retaining that input, or state the retention into the receiver or Change input on the contract"
            | AccessMismatch access ->
                let operation =
                    match access.AccessKind with
                    | AccessLook -> "reads"
                    | AccessChange -> "changes"
                    | AccessTake -> "takes"
                    | AccessInvalidate -> "invalidates"
                    | AccessRetain -> "retains"

                $"it {operation} {place access.Target} beyond the contract's access ceiling",
                "remove that access or permit it in the contract's access summary"
            | UninhabitableCallable places ->
                $"the required callable type is uninhabitable: it states a shared borrow of {names places}, a writable result path, which no implementation can supply",
                "state exclusive authority for the writable result path, or use a read-only result"
            | UndeterminedAssociatedRelation ->
                "its associated relation cannot be derived from the interface members",
                "state an exact associated relation that all members refine"

        let id, subject =
            match sourced.Violation.Rule with
            | ConformanceRelationNotRefined _ -> "SEM356", functionName
            | _ -> "SEM359", $"the callable coercion in {functionName}"

        id, $"{subject} does not refine its contract: {cause}", advice

    // A source-free implementation may retain only its genuine consumer contract.
    // Use that origin consistently for the primary location and related-file identity.
    let private ruleOrigin (sourced: SourcedRuleViolation) =
        sourced.PointOrigin
        |> Option.orElse sourced.EnclosingFunctionOrigin
        |> Option.orElse sourced.SuppliedContractOrigin
        |> Option.orElse sourced.ContractOrigin

    // Rules keep their source point and any known local backing witness.
    let private ruleDiagnosticsWith tokens (source: SourceText) (violations: SourcedRuleViolation list) =
        violations
        |> List.map (fun sourced ->
            // A function with no source name of its own is a dependency's generic body
            // (named by its declaration key, TemplateName) or a closure.
            let functionName =
                quoted
                    "a closure"
                    (functionNameIn tokens sourced.EnclosingFunctionOrigin
                     |> Option.orElse sourced.TemplateName)

            // A heap-owned local's backing resolves to its allocator, which is not what the
            // escaping value outlives: the escape then names no source (DIAG-003 item 10).
            let allocatorSource =
                match sourced.Violation.Rule with
                | BorrowedResultEscape _ -> allocatorDeclaration tokens sourced.SourceOrigin
                | _ -> false

            let sourceOrigin = if allocatorSource then None else sourced.SourceOrigin

            let backing = quoted "what it borrows from" (nameIn tokens sourceOrigin)
            // A write token's referent is the caller's storage: the token names it.
            let targetInput =
                match sourced.Violation.Rule with
                | AllocationBackingEscape(RetainedPastScratchRegion _) ->
                    quoted "the write token" (nameIn tokens sourced.TargetOrigin)
                | _ -> quoted "the Change input" (nameIn tokens sourced.TargetOrigin)

            let lentArgument = quoted "an argument" (nameIn tokens sourced.SourceOrigin)
            let escapingValue = quoted "the borrowed value" (nameIn tokens sourced.ValueOrigin)
            let holder = quoted "an owner" (nameIn tokens sourced.SourceOrigin)

            let id, message, advice =
                match sourced.Violation.Rule with
                | UnwitnessedBorrowConflict ->
                    "SEM202",
                    $"a borrowed value in {functionName} is still live when what it borrows from is changed",
                    "end the borrow before the conflicting change"
                // The crossing value and the fact its type lacks (DIAG-003 item 9).
                | UnprovenCrossingRequirement fact ->
                    let value = quoted "a value" (nameIn tokens sourced.SourceOrigin)

                    "SEM350",
                    $"{value} in {functionName} crosses a thread or task boundary, but its type does not prove the crossing requirement `{crossingFactName fact}`: the value {crossingText fact}",
                    $"cross only a value whose type proves `{crossingFactName fact}`, or keep {value} on this side"
                // A view of a statement temporary (a hidden local with no source
                // declaration) returned or stored past its statement.
                | BorrowedResultEscape _ when sourced.SourceIsStatementTemporary ->
                    "SEM354", temporaryResultMessage functionName, temporaryResultAdvice
                // The escaping value, where it goes and what it borrows from (DIAG-003 item 10).
                | BorrowedResultEscape escape ->
                    let value = quoted "a borrowed value" (nameIn tokens sourced.ValueOrigin)
                    let destination = quoted "storage" (nameIn tokens sourced.TargetOrigin)

                    match escape.Destination with
                    // BP-R232 (a11): nothing escapes; the reborrow loses the backing it needs.
                    // BP-R255: the value is read out of a view whose source bukc did not trace.
                    | ReturnFromUntracedView ->
                        let view = quoted "a view" (nameIn tokens sourced.SourceOrigin)

                        "SEM351",
                        $"{value} in {functionName} is returned here, but it is read out of {view}, and bukc cannot trace it to an input the function's result relation lists",
                        "list every input whose values may reach this return in the result relation (`backed_by(result, <source>)`), or return an owned value"
                    | BackingNotKept ->
                        let place = quoted "the place it borrows from" (nameIn tokens sourced.SourceOrigin)

                        "SEM351",
                        $"a value borrowed through {value} in {functionName} is used here, but it needs the allocation backing of {place}, which bukc cannot track through {value}",
                        $"read the value through {place} directly, or move it out of {place} before borrowing it"
                    | _ ->
                        let into, advice =
                            match escape.Destination with
                            | EscapesIntoPlace _ ->
                                $"into {destination}",
                                "store an owned value instead: a Change input keeps only what an input already holds (retention), never a new borrow of that input"
                            | EscapesByReturn ->
                                "through this return", "return an owned value instead of the borrowed one"
                            | EscapesByFailure ->
                                "through this failure", "fail with an owned value instead of the borrowed one"
                            | _ ->
                                "into storage, a result or a failure",
                                "return or store an owned value instead of the borrowed one"

                        "SEM351", $"{value} in {functionName} escapes {into}, which outlives {backing}", advice
                | AllocationBackingEscape(IntoChangeInput(_, sourceMode)) ->
                    let mode =
                        match sourceMode with
                        | Look -> "Look"
                        | Change -> "Change"
                        | Take -> "Take"

                    let inputName = nameIn tokens sourced.SourceOrigin
                    let targetName = nameIn tokens sourced.TargetOrigin

                    // A dependency's body has no source names: the inputs are then named by mode.
                    let input =
                        match inputName with
                        | Some name -> $"{mode} input '{name}'"
                        | None -> $"one {mode} input"

                    let into =
                        match targetName with
                        | Some name -> $"Change input '{name}'"
                        | None -> "another Change input"

                    let stated =
                        $"""`backed_by({targetName |> Option.defaultValue "target"}, {inputName |> Option.defaultValue "source"})`"""

                    "SEM351",
                    $"{functionName} stores a value that keeps the allocation backing of {input} into {into}",
                    // A Change source is retained for its allocation backing only (CRS1).
                    $"state the retention in the contract ({stated}), or store the value in the caller"
                // Through a write token whose referent no retention reaches (BP-R89 to BP-R92):
                // no contract can name that referent, so the advice names no `backed_by`.
                | AllocationBackingEscape(ThroughWriteToken(_, tokenPath, nested, sourceMode, holderMode)) ->
                    let modeName mode =
                        match mode with
                        | Look -> "Look"
                        | Change -> "Change"
                        | Take -> "Take"

                    let input =
                        match nameIn tokens sourced.SourceOrigin with
                        | Some name when allocatorDeclaration tokens sourced.SourceOrigin -> $"allocator '{name}'"
                        | Some name -> $"{modeName sourceMode} input '{name}'"
                        | None -> $"one {modeName sourceMode} input"

                    let holder = nameIn tokens sourced.TargetOrigin

                    let token =
                        match holder, tokenPath with
                        | Some holder, "" -> $"'{holder}'"
                        | Some holder, path -> $"'{holder}.{path}'"
                        | None, "" -> "a write token"
                        | None, path -> $"'{path}'"

                    let owner =
                        match holder with
                        | Some holder -> $"{modeName holderMode} input '{holder}'"
                        | None -> $"one {modeName holderMode} input"

                    let through =
                        match nested, tokenPath with
                        | true, "" -> $"through a write token inside the referent of write token {token}, {owner}"
                        | true, _ ->
                            $"through a write token inside the referent of write token {token}, which {owner} holds"
                        | false, "" -> $"through write token {token}, {owner}"
                        | false, _ -> $"through write token {token}, which {owner} holds"

                    // A top-level token's referent is one the caller retains into (BP-R75); the
                    // escape is the source's: its value was read through a write token held inside
                    // that input, whose referent the caller keeps no backing of (BP-R91, R3-1).
                    let cause =
                        match nested, tokenPath with
                        | false, "" ->
                            "; that backing comes through a write token held inside the input, whose referent the caller keeps no backing of"
                        | _ -> "; the caller cannot retain into that token's referent"

                    "SEM351",
                    $"{functionName} stores a value that keeps the allocation backing of {input} {through}{cause}",
                    "pass each write token as its own parameter, or store the value in the caller"
                | AllocationBackingEscape PastScratchRegion
                | AllocationBackingEscape(RetainedPastScratchRegion _) ->
                    let region = quoted "a scratch region" (nameIn tokens sourced.SourceOrigin)

                    "SEM351",
                    $"a value in {functionName} keeps the allocation backing of scratch region {region} and leaves the region",
                    "keep the value and what it holds inside the scratch block, or allocate what it keeps outside the scratch region"
                | ScratchRegionExitHolder ->
                    "SEM329",
                    $"this exit from a scratch block in {functionName} ends its scratch region while {holder} still holds storage allocated in it; dropping that owner later would use the freed scratch allocator",
                    "replace, move or release the owner before this exit, or allocate it outside the scratch region"
                | FrameEnvironmentEscape ->
                    "SEM351",
                    $"a closure in {functionName} escapes into storage, a result or a failure that outlives the function, but its captured environment lives in the function's frame",
                    "use the closure within the function, or pass it down to a call; a capturing closure cannot leave the frame that builds it"
                | BorrowedTemporaryResult -> "SEM354", temporaryResultMessage functionName, temporaryResultAdvice
                // The owner the failure edge leaves live (DIAG-003 item 11); the primary span
                // is the failing exit.
                | FallibleTakeOwnerEscape ->
                    let owner = quoted "an owner" (nameIn tokens sourced.SourceOrigin)

                    "SEM352",
                    $"{owner}, taken by a fallible call in {functionName}, is still live when the call fails here",
                    $"on this failure path, return, transfer, discharge or commit {owner} before the failure leaves {functionName}"
                | UninferredBoundaryEvent ->
                    "SEM353",
                    $"{functionName} invalidates a borrowed parameter through this call, but its contract does not state that invalidation",
                    $"state the invalidation with `invalidated_by(...)` on {functionName}, or leave its contract to inference"
                | ArgumentBorrowConflict advice ->
                    "SEM125",
                    CallAuthorityText.conflict (Some functionName) lentArgument,
                    CallAuthorityText.advice
                    + (if advice.HoistTransient then
                           "; compute the transient access in an earlier statement so it ends before this call"
                       else
                           "")
                    + (if advice.CopyLookParameter then
                           "; a Copy bound on the conflicting Look parameter's type lets that argument be read into a copy"
                       else
                           "")
                    + (if advice.WholeRootCapture then
                           "; the closure captures the whole root, including the place used by the other argument; capture a separate field value before the call"
                       else
                           "")
                | SharedTokenWrite source ->
                    let through =
                        match source with
                        | SharedTokenSource.LookParameter -> "a Look parameter"
                        | SharedTokenSource.ImmutableLocal -> "an immutable local"
                        | SharedTokenSource.SharedView -> "a View or Span"
                        | SharedTokenSource.ChangeParameter -> "a copy stored out of a Change parameter"
                        | SharedTokenSource.InPlaceAggregate ->
                            "a field read in place into an aggregate it hands on, while the holder keeps the token"

                    "SEM202",
                    $"this use needs write authority, but {functionName} reaches the write token only through shared access: {through}",
                    "pass the write token itself, or the container by `change`"
                | ReturnOutsideStatedRelation false ->
                    "SEM358",
                    $"this return in {functionName} borrows from a source outside the function's stated result relation",
                    "return from a listed source or list this one"
                | ReturnOutsideStatedRelation true ->
                    "SEM358",
                    $"this return in {functionName} depends on the allocation backing of a listed source, which the function's stated result relation does not state",
                    "add `backed_by(result, <source>)` beside `borrows`, or state `.SharedFrom(<source>)` or `.ExclusiveFrom(<source>)`, which include it"
                // No failure fact is stated: the payload must be owned (BP-R245 F4, rev-final-s2 r2 N2).
                | FailOutsideStatedRelation(_, true) ->
                    "SEM358",
                    $"this fail in {functionName} fails with a borrowed value, but {functionName} states no failure relation, so its failure payload must be owned",
                    "fail with an owned value, or state the borrow on the function: `borrows(failure, <source>), backed_by(failure, <source>)`"
                | FailOutsideStatedRelation(false, false) ->
                    "SEM358",
                    $"this fail in {functionName} borrows from a source outside the function's stated failure relation",
                    "fail with a value from a listed source, or list this one: `borrows(failure, <source>), backed_by(failure, <source>)`"
                | FailOutsideStatedRelation(true, false) ->
                    "SEM358",
                    $"this fail in {functionName} depends on the allocation backing of a listed source, which the function's stated failure relation does not state",
                    "add `backed_by(failure, <source>)` beside `borrows(failure, <source>)`"
                | IrreducibleResultRelation(MixedBorrowAuthorities target) ->
                    let path =
                        "result"
                        + (target.Path |> List.map (fun name -> "." + name) |> String.concat "")

                    "SEM410",
                    $"{functionName} cannot infer a reducible public relation for {path}: shared and exclusive borrows occupy the same public path, and a shared source contains an exclusive one",
                    "borrow the containing source exclusively, return a field-visible result with separate shared and exclusive paths, return ownership, or use an authenticated unsafe/trusted boundary; a relation annotation cannot represent a shared source that contains an exclusive one"
                | ConformanceRelationNotRefined witness
                | CallableRelationNotRefined witness -> contractDiagnostic tokens sourced functionName witness
                | AccessOutsideStatedSummary ->
                    "SEM201",
                    $"this access in {functionName} is outside the function's stated access summary",
                    "list the accessed place in the function's `[access ...]` summary, or remove the access"
                | RawReconstructionUnproven gap ->
                    let missing, advice =
                        match gap with
                        | MissingProvenance ->
                            "provenance",
                            "derive the pointer from a live place, or assert its provenance in an `unsafe` function's reason"
                        | MissingBacking ->
                            "live backing", "reconstruct only while the place the pointer came from is still live"
                        | MissingInitialization ->
                            "initialization",
                            "point at initialized elements, or assert initialization in an `unsafe` function's reason"
                        | MissingAlignment ->
                            "alignment",
                            "reconstruct the pointer's own element type, or assert alignment in an `unsafe` function's reason"
                        | MissingChangeAccess ->
                            "change access", "reconstruct a mutable view or span only from a mutable pointer"
                        | MissingExtent ->
                            "extent",
                            "prove that the pointer covers every reconstructed element (a view needs one), or assert the extent in an `unsafe` function's reason"

                    "SEM397",
                    $"this raw reconstruction in {functionName} does not prove the pointer's {missing}",
                    advice

            { Id = id
              Category =
                match sourced.Violation.Rule with
                | UninferredBoundaryEvent
                | IrreducibleResultRelation _ -> Unsupported
                | _ -> Semantic
              Stage = "borrow"
              // A diagnostic without a source range is package-level (decision MD3).
              FileId = ruleOrigin sourced |> Option.map (fun _ -> Text.fileId source)
              Range = ruleOrigin sourced
              Message = message
              Related =
                related
                    [ sourceOrigin, $"{backing} is declared here"
                      sourced.TargetOrigin, $"{targetInput} is declared here"
                      sourced.ValueOrigin, $"{escapingValue} is declared here"
                      sourced.RetentionOrigin,
                      $"""the value is retained through write token {quoted "a write token" (nameIn tokens sourced.TargetOrigin)} here"""
                      sourced.InstantiationOrigin, "this call instantiates the generic body"
                      sourced.ContractOrigin, "the interface contract is declared here"
                      sourced.SuppliedContractOrigin, "the supplied implementation's contract is declared here"
                      sourced.EnclosingFunctionOrigin, $"{functionName} is declared here" ]
              Fixes = []
              Notes =
                // A rule broken inside a dependency's generic body is located at the
                // consumer call that instantiates it; the note names that body.
                let instantiatedBody =
                    match sourced.InstantiationOrigin, sourced.EnclosingFunctionOrigin with
                    | Some _, None ->
                        [ match sourced.TemplateName with
                          | Some name -> $"the operation is in the body of '{name}', instantiated by this call"
                          | None -> "the operation is in a dependency's generic body, instantiated by this call" ]
                    | _ -> []

                if (ruleOrigin sourced).IsSome then
                    instantiatedBody @ [ advice ]
                else
                    instantiatedBody
                    @ [ advice; "bukc does not yet report the exact spans for this rule" ] })

    /// The user diagnostics of a located source violation, ordered for presentation. Witnesses
    /// that render to the same diagnostic (instances of one generic template, several MIR
    /// points of one source operation) are reported once.
    let violationDiagnostics source (violation: LocatedSourceViolation) =
        let tokens = tokensOf source

        // Borrow grouping keeps semantic places even when two anonymous witnesses
        // render alike. Only rule/suspension duplicates are presentation duplicates.
        borrowDiagnosticsWith tokens source violation.LocatedBorrows
        @ ((suspensionDiagnosticsWith tokens source violation.LocatedSuspensions
            @ ruleDiagnosticsWith tokens source violation.LocatedRules)
           |> List.distinct)
        |> Diagnostics.order

    /// The compiler failure for a MIR rejection of the package whose source is `source` and
    /// whose SemanticGeneric body is `generic`.
    let failure source generic =
        function
        | SourceViolation violation ->
            match violationDiagnostics source (Pipeline.locateSourceViolation generic violation) with
            | [] -> CompilerInvariantFailure violation.VerifierProblem
            | diagnostics -> UserDiagnostics diagnostics
        | InvariantViolation problem -> CompilerInvariantFailure problem
