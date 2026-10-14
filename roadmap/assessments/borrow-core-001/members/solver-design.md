# SOLVER design note (T2.1–T2.7)

**Owners.** `Relations.solve` (`src/Buk.Mir/Relations.fs`: input record, validation, loan/reservation
intervals, pair loop, access loop, witnesses); `BorrowSolve.solveBoundaryLoans`/`inPointOrder`
(diagnostic tails) and `BorrowSolve.relationInput` (INT, BR14: the one production input builder);
`MirBorrow`/`BorrowModel.boundaryLoanProgram` (work threading); `Buk.Base` `QueryCapacity` and the
`QueryWork` capacity channel (the existing exit-4 route).

**Data flow.** `MirFlowVerification` → `verifyBoundaryLoansObserved` → `solveAccesses` → `relationInput`
→ `Relations.solve` → `solveBoundaryLoans` (problem string, conflicts, rules). Budgets and work
leave the solver as values; `BorrowSolve` (which knows the function) turns a refusal into the typed
capacity failure and charges work through the function's `checkWork`.

**M1 plan.**
- T2.1: `orderedLoans` = the ids of `validLoans`/`validReservations` (the keys of `kinds`); every
  `kinds[...]` read becomes a read of a valid id. Duplicate detection stays the countBy over both lists.
- T2.2: in `authorizedByCarrier`, `authority` must be active at the write (reservation: `active`
  contains the point; no use-at-kill grace, C07) or live there (ordinary loan: `live` contains the
  point, or the authority is used at that point, uses before kills, C06). T1.8: C05 **unresolved**
  → case (c), defence in depth; parity adjudicates every flip.
- T2.3: two conventions written in `compiler/borrow-solver.md` "Baseline fixed-point semantics";
  the C06/C07 INT probes become the pins.
- T2.4: one reverse map (`inPointOrder` already builds it lazily) shared by `location`; an error at a
  point without a location stays a rejection (problem string; rule with `Location = None`) and builds
  no located record. Sort key becomes (point key, `RelationError.key`, witness loan, witness use).
- T2.5: delete the eight inputs, their sections, the error cases only they produce
  (`DuplicateBacking`, `InvalidMark`, `DuplicateMark`, `CyclicRegion`, `MultipleRegionParents`,
  `InvalidGeneration`, `ContradictoryDisjoint`, `InvalidatedLiveBacking`), the types `Backing`,
  `BackingInvalidation`, `ArenaMark`, `ArenaRewind`, `RegionId`, `GenerationId`, `MarkId`, and
  `OriginId` with `LoanIssue.Origin` (11 producers). Kept: `BackingId`/`InvalidBacking` (shared-claim
  releases), the boundary atoms, `GenerationBoundLoan`, `ResetAccess`/`RewindAccess` (route now in
  `BorrowCalls.fs` ~1031). Raw tests of the deleted sections are deleted, not rewritten.

**M2 plan.**
- T2.6: `Relations.solve` returns its budget refusal as a typed value (limit, maximum, observed)
  instead of `invalidOp`; `BorrowSolve` raises it once through `QueryWork.raiseCapacity` with a
  `QueryCapacity` that carries the function and its source location, so build, session, explain and
  host routes all report the existing `CompilationCapacity` (exit 4) with the location. At-cap
  comparisons (`>`) are unchanged. Refusal time: if the gate table attributes the C11 ~92 s to the
  uncharged prelude, charge it (T2.7) or check the input size before access generation.
- T2.7: the solver keeps its internal BND001 count exactly as today (at-cap unchanged) and adds a
  separate traffic count (pair-loop pairs, per-point coexistence work, dense-set word operations);
  it is charged to the function's `checkWork` (the task's own recorder under `MirWork.mapCanonical`,
  so job width never changes it). `RelationTelemetry`: delete the unread fields; keep only what the
  charge and tests read (or delete it whole if the charge supersedes it).

**From other members.** FUZZ consumes the post-T2.5 record and my pushed M1 commit, and adds the
C05-conjunct control on my T2.2 commit. EXITS edits only `collectSharedClaims` in `BorrowSolve.fs`.
Any member needing a capacity route reports it to me via the coordinator. Nobody else changes mirWork.

**Verdict flips expected.** None in production (C05 unresolved). Raw-level only: the C04 probe
(throw → `DuplicateLoan`), the C05 dead-alias and reserved-not-active probes (accepted → rejected).
Any corpus/matrix flip stops me with `BLOCKED` and the case.

**Risks.** (1) The conjunct rejects a sound production program that writes through a carrier whose
authority is dead at the write (a liveness gap in loan uses, not a soundness gap) — adjudicate,
narrow the conjunct, never land a false rejection. (2) Solver charges push a large program past
`MaxMirWork` (10,000,000) — a capacity verdict change; the divisor needs data. (3) Parallel
verification: charging through a body-wide closure from a worker would make work width-dependent.
(4) INT moved the input builder; my deletion edits `relationInput` after the merge.

**KILL plan.** Two failed approaches to the C05 conjunct (parity flips I cannot narrow) → stop T2.2,
report data; M1's other rows land. A metering scale that cannot keep stdlib-core under MaxMirWork
without changing verdicts → report with data, no budget raise.

**Evidence plan.** `test -Filter` BorrowRelationTests, MirBorrowTests, DenseParityTests,
CompileHostTests route cases; `Slice=architecture`; corpus borrow slices and full corpus verdict
parity via heavy.ps1; matrix sample; BUK_JOBS 1/2/8 parity on the equal-key fixture and mirWork;
numeric policy (old/new mirWork with attribution); zero-reference search; `check`.
