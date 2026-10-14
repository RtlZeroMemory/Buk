# SOLVER design note (T2.1–T2.7)

**Owners.** `Relations.solve` (input record, validation, intervals, pair and access loops,
witnesses); `BorrowSolve.solveBoundaryLoans`/`inPointOrder` (tails), `BorrowSolve.relationInput`
(INT BR14: the one input builder); `MirBorrow`/`boundaryLoanProgram` (work threading); `Buk.Base`
`QueryCapacity` and the `QueryWork` capacity channel (the existing exit-4 route).

**Data flow.** `MirFlowVerification` → `verifyBoundaryLoansObserved` → `solveAccesses` → `relationInput`
→ `Relations.solve` → `solveBoundaryLoans`. Budget refusals and work leave the solver as values;
`BorrowSolve` (which knows the function) raises the typed capacity failure and charges work.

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

**From others.** FUZZ: post-T2.5 record, my pushed M1 commit, C05 control on my T2.2 commit. EXITS:
only `collectSharedClaims`. Capacity routes come to me via the coordinator; nobody else moves mirWork.

**Verdict flips expected.** None in production (C05 unresolved). Raw-level only: the C04 probe
(throw → `DuplicateLoan`), the C05 dead-alias and reserved-not-active probes (accepted → rejected).
Any corpus/matrix flip stops me with `BLOCKED` and the case.

**Risks.** (1) The conjunct rejects a sound program whose carrier authority is dead at the write
(a loan-use gap) — adjudicate and narrow, never land a false rejection. (2) Solver charges push a
program past `MaxMirWork` (10,000,000): a capacity verdict change; the divisor needs data. (3) A
body-wide `checkWork` charged from a worker is width-dependent. (4) INT moved the input builder.

**KILL plan.** Two failed C05 conjunct approaches → stop T2.2 with data, M1's other rows land. A
metering scale that changes a verdict at MaxMirWork → report with data, no budget raise.

**Evidence.** Filters BorrowRelation/MirBorrow/DenseParity/CompileHost; `Slice=architecture`; corpus
parity (heavy.ps1); matrix sample; BUK_JOBS 1/2/8; numeric policy (mirWork old/new); search; `check`.
