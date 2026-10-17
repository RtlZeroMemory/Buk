# SOLVER design note (T2.1–T2.7), on the soundness bundle `ffe430cce`

**Owners.** `Relations.solve` (input record, validation, liveness, pair and access loops, witnesses);
`BorrowSolve.solveBoundaryLoans`/`inPointOrder` (tails) and `BorrowSolve.relationInput` (the one input
builder); `MirBorrow` (work threading); `Buk.Base.QueryCapacity` and the `QueryWork` capacity channel.

**Data flow.** `MirFlowVerification.verifyFunction checkWork` → `verifyBoundaryLoansObserved` →
`solveAccesses` → `relationInput` → `Relations.solve` → `solveBoundaryLoans`. The solver returns its
budget refusal and its traffic as values; `BorrowSolve`, which knows the function, raises the typed
capacity failure and charges the work through the function's `checkWork`.

**M1 (T2.1–T2.5).**
- T2.1: `orderedLoans` = the admitted (non-duplicate) ids, the keys of `kinds`; no `kinds[...]` read of
  an id outside them. Duplicates across `Loans` and `ChangeReservations` stay `DuplicateLoan`.
- T2.2: `authorizedByCarrier` gains the authority conjunct: a reservation only while active (no
  use-at-kill grace, C07); an ordinary loan while live or used at the write point (uses before kills,
  C06). The sibling rule (BP-R47) already has the reservation half.
- T2.3: C06 delivered by the bundle; C07 already stated; add a pin with the kill after activation.
- T2.4: one reverse point map; an absent point never throws: the conflict becomes an
  `UnwitnessedBorrowConflict` rule with no point, located at the enclosing function (BP-R17.5). Total
  tiebreak: (point key, `RelationError.compare`) for errors, plus witness loan and use for witnesses.
- T2.5: delete the eight inputs, their sections, the error cases only they produce, the types
  `Backing`, `BackingInvalidation`, `ArenaMark`, `ArenaRewind`, `RegionId`, `GenerationId`, `MarkId`,
  and `OriginId` with `LoanIssue.Origin` (one-line edits in BorrowIssue, BorrowAccesses,
  BorrowForwarding, BorrowRecovery). Kept: `BackingId`/`InvalidBacking`, boundary atoms,
  `GenerationBoundLoan`, `ResetAccess`/`RewindAccess`.

**M2 (T2.6–T2.7).**
- T2.6: `Relations.solve` returns `Result<RelationSolution, RelationCapacity>` (limit, maximum,
  observed); the at-cap comparisons are unchanged. `QueryCapacity` gains `Location: CapacityLocation
  option` (function name and origin), `Some` for every borrow refusal, rendered by every route.
- T2.7: the solver's work count (`worklistOperations`, already pair-loop proportional) is charged to
  the function's `checkWork` scaled by a measured divisor ruled by the coordinator. `RelationTelemetry`
  keeps only what the charge and tests read.

**From others.** FUZZ merges my pushed M1 commit and adds the C05 control on it. EXITS edits only
`collectSharedClaims`. Nobody else moves mirWork.

**Flips expected.** None in production (C05 unresolved, case (c)); raw only: C04 throw → `DuplicateLoan`,
C05 dead alias and reserved-not-active accepted → rejected. Any other flip: `BLOCKED`.

**Risks and KILL.** A conjunct false rejection: narrow, never land it; two failed approaches stop T2.2.
A metering scale that changes a verdict at MaxMirWork: report with data, never raise the budget.

**Evidence.** BorrowRelation/MirBorrow/DenseParity/PathologyParity/route tests in both modes; corpus,
matrix sample, BUK_JOBS 1/2/8, numeric policy (heavy); `Slice=architecture`; zero-reference search; `check`.
