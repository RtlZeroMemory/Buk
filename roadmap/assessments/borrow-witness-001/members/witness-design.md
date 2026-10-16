# WITNESS member design note (BORROW-WITNESS-001, T3.1–T3.5)

Owning functions (edits stay inside them; BP-R95):
- `BorrowSolve.solveBoundaryLoans` (`addConflict`, the `rules` unwitnessed arm). Sprint 2 SOLVER's
  T2.4 also edits `location` and the tails here: my edit is the conflict record and the arm only.
- `MirModel.fs` `BorrowConflict`: `Loan: LoanId`, `Carriers: Place list` (full chain); `Item` is the
  carrier holding the loan at the witness use (WC-1), not `Seq.tryHead`.
- `BorrowDiagnostics.sourcedBorrowConflict`/`borrowConflictOrigins` (field paths, carrier origins).
- `MirSourceDiagnostics`: `temporaryResultDiagnostic`, `conflictDiagnosticsWith` rendering (not its
  `conflictKey` grouping, DIAG), `suspensionDiagnosticsWith`, and the `ThroughWriteToken` and
  allocator-naming arms of `ruleDiagnosticsWith` (R3-1 only; the rest of that function is DIAG's).
- `SemanticServices.semanticDiagnostic` + `ServiceModel.SemanticDiagnosticV1` (labelled related spans,
  severity from the diagnostic); `Program.failureJson` reads the same projection.
- `CanonicalFixes`: one new producer `borrowFixes` beside `rejectedSourceFixes`, fed by structured
  fix facts the renderer attaches to the borrow diagnostic (no label parsing; CAN022 not extended).

Data flow: Relations witnesses -> BorrowSolve `BorrowConflict` (loan, carriers, item, spans) ->
`BorrowDiagnostics.locate` (origins per carrier and projection) -> `MirSourceDiagnostics` text, with
facts (names, spans) kept apart from the advice -> `Diagnostic` -> service DTO / CLI JSON (one
projection) -> `CanonicalFixes.borrowFixes` (bind-the-temporary only, when the temporary's expression
range is unique and the binding is a plain `let` statement; otherwise a "no fix: <reason>" note).
Diagnostics never feed admission: `rejection` still keys on non-empty witnesses; no verdict moves.

Unwitnessed conflicts stay `Rules` (`UnwitnessedBorrowConflict`) of the same rejection, one per
distinct error point not already rendered by a witnessed conflict (answered to EXPLAIN).
Reservations: production has no `StructuredReservations` producer (zero `.Add`); their errors stay
invariants; recorded with a zero-producer proof (QUESTION).

Contracts: SOLVER T2.4 (tails) and T2.6 (capacity) are not rendered here. EXPLAIN reads Borrows +
Rules. DIAG keys item 16/23 on the new `Loan`/`Carriers` fields after integration.

Risks: text moves in many corpus `expect-error` notes (headers pin IDs and positions, not text, so
few should move); goldens re-pinned with a reviewed diff. A position move is a bug unless explained.
Fix uniqueness: if bind-the-temporary cannot be proved unique syntactically, the family ships advice
only and the gate is reported unmet (spec failure criterion).

KILL: two failed approaches to one item stop it and carry it with data. Any verdict move on the
matrix sample or corpus reverts the change.

Evidence: BorrowDiagnosticTests + new WitnessDiagnosticTests (raw two-conflict function, executed
repairs, fix apply-and-recompile with runtime result, DTO/CLI parity), BorrowBaselineContract goldens,
corpus borrow slices, matrix sample (BP-R38), BUK_JOBS 1/2/8, both verification modes, check.
