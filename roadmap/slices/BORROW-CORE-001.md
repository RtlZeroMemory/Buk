# BORROW-CORE-001: Sprint 2, a sound and total core

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 2 of 5 in the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Minimum review tier | C (borrow solver, verifier, gate code) |
| Pre-review | recommended after M1 (solver contract) |
| Depends on | [BORROW-BASELINE-001](BORROW-BASELINE-001.md) landed, with its gate table complete |
| Unblocks | [BORROW-WITNESS-001](BORROW-WITNESS-001.md) |
| Decisions | FN1, FN4 (ratified) |
| Profile | stdlib-core |
| Status | landed at `6560eba58` (origin/main, 17 October 2026; sprint 2 of the accepted [Final Borrow Checker plan](../borrow-final-plan.md); record [integration-record.md](../assessments/borrow-core-001/integration-record.md)) |
| Absorbs | [RELATION-BUDGET-CAPACITY-001](RELATION-BUDGET-CAPACITY-001.md); the borrow targets of [FUZZ-001](FUZZ-001.md) |

Line numbers are those of `2d5e2a3b`; re-anchor by function name.

## Goal

The solver never crashes, never fails with an unlocated infrastructure error,
and its work is metered. The dead machinery is gone. The retained TOTAL
members' internal-error rows are closed; rows assigned to later sprints or
ejected under OR5 stay open until their owner lands. C33's contract-unsound
acceptance is fixed. Fuzz targets guard every later sprint.

## Members (integrated onto `slice/borrow-core-integration-001`)

| Member | Tasks / member specs |
| --- | --- |
| SOLVER | T2.1–T2.7 |
| EXITS | T2.8–T2.12, including [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md) |
| TOTAL | T2.13: [MATCH-TAKE-TRANSFER-PLACEMENT-001](MATCH-TAKE-TRANSFER-PLACEMENT-001.md), [SPAN-INDEX-VIEW-COPY-001](SPAN-INDEX-VIEW-COPY-001.md), [FORWARDED-LENDING-DEFAULT-ICE-001](FORWARDED-LENDING-DEFAULT-ICE-001.md), [CLOSURE-RAW-VIEW-EVIDENCE-001](CLOSURE-RAW-VIEW-EVIDENCE-001.md), [VERIFIER-CONFORMANCE-EMPTY-SLOT-001](VERIFIER-CONFORMANCE-EMPTY-SLOT-001.md), [MUSTDROP-INLINE-TAKE-ARG-001](MUSTDROP-INLINE-TAKE-ARG-001.md), [CLEANUP-JOIN-TAKE-001](CLEANUP-JOIN-TAKE-001.md), [ASYNC-GENERIC-CLOSURE-FRAME-001](ASYNC-GENERIC-CLOSURE-FRAME-001.md), [TEMPLATE-SUSPENSION-FACTS-001](TEMPLATE-SUSPENSION-FACTS-001.md) |
| FUZZ | T2.14 |

Integration order: SOLVER, EXITS, TOTAL, FUZZ.

## Milestones

- **M1 (solver contract and dead machinery):** T2.1–T2.5. Pre-review here.
- **M2 (budgets and metering):** T2.6–T2.7.
- **M3 (exits, claims and soundness):** T2.8–T2.12.
- **M4 (no internal errors):** T2.13.
- **M5 (fuzz targets):** T2.14.

## Tasks

### T2.1 Duplicate and invalid identities are data, not exceptions (C04)

- **WHERE.** `Relations.fs` access loop (~1141; `kinds[loan]` is read before
  the `isLive` guard), and `orderedLoans` (~766).
- **WHAT.** Iterate only loans present in `kinds`/`live`. A duplicate id always
  yields `DuplicateLoan`, including duplicates across `Loans` and
  `ChangeReservations`.
- **DONE WHEN.** The promoted C04 probes (T1.8) return `DuplicateLoan` and never
  throw.

### T2.2 Write-through needs a live authority (C05)

- **WHERE.** `Relations.fs` `authorizedByCarrier` (~1159-1170).
- **WHAT.** Add the authority-liveness conjunct, whatever T1.8 classified:
  - a reservation authority authorizes only while **active** (two-phase Change
    admits writes only from activation, `borrowing.md:57-64`);
  - an ordinary loan authorizes only while **live**, read with T2.3's
    coincident-point convention: an authority used at the write's own point
    (uses before kills) still authorizes it.

  The outcome of T1.8 decides the rest:
  - **(a) producible:** this is a soundness fix. Its production regression lands
    first in the sprint.
  - **(b) unproducible** and **(c) unresolved:** the conjunct is defence in
    depth. Corpus parity proves no production program relied on a dead
    authority. Any parity flip is adjudicated, with a reviewed reproduction,
    as either a soundness reproduction (split out as the earliest slice) or a
    conjunct false rejection (the conjunct is narrowed before landing).
- **DONE WHEN.**
  - The promoted dead-alias and reserved-but-not-active raw probes are rejected.
  - Corpus and matrix verdict parity holds, except a recorded case (a) fix.

### T2.3 Coincident-point conventions are stated and pinned (C06, C07)

- **WHAT.** State two conventions in `compiler/borrow-solver.md`, each pinned by
  raw tests:
  - one point is one instruction, and uses are evaluated before kills at the
    same point;
  - a reservation used at its kill point is rejected, an asymmetry with
    ordinary loans.
- **DONE WHEN.** the use-at-kill and reservation-use-at-kill raw pins pass, and `compiler/borrow-solver.md` states both conventions.

### T2.4 Diagnostic tails cannot throw or reorder

- **WHERE.** `BorrowSolve.fs` `location` (~152) and the tails (~172).
- **WHAT.**
  - Replace the linear `Seq.find` with a reverse map built once, which cannot
    throw on an absent point.
  - Give equal sort keys a total tiebreak, so diagnostics do not depend on the
    schedule.
- **DONE WHEN.** an absent-point raw test does not throw, and a fixture with equal sort keys gives byte-identical diagnostics across repeated runs.

### T2.5 Delete the production-dead machinery (FN4)

- **WHERE.** `Relations.fs` (~1205-1422 and the input record ~181-214),
  `BorrowSolve.fs` (~400, ~417-423), raw tests, and the DenseParity fields.
- **WHAT.** Delete:
  - the solver inputs `Backings`, `PlaceBackings`, `Invalidations`,
    `RegionChildren`, `Marks`, `BackingsAfterMarks`, `Rewinds` and
    `DisjointPlaces`;
  - their validation and solver sections;
  - their test-only producers;
  - the `OriginId` wrapper, which always equals the `LoanId` (`BorrowIssue.fs`
    ~1027) and which nothing groups by.

  **Kept:**
  - the live boundary atoms `GenerationBound` and `InvalidatedBy`;
  - `GenerationBoundLoan`;
  - the access kinds `ResetAccess` and `RewindAccess` (the boundary-event route
    `BorrowAccesses.fs` ~1014-1031 can produce them).

  Record that `GenerationBoundLoan`'s one dedicated conflict is with
  `ResetAccess`, which no current producer mints. Correct
  `compiler/borrow-solver.md` (~1295-1308) and
  `roadmap/borrow-checker-finishing.md` to code truth.
- **DONE WHEN.**
  - A zero-reference search proof is recorded in the review.
  - Corpus and matrix verdict parity holds.
  - DenseParity is re-captured under the field-removal delta.

### T2.6 Budgets are located diagnostics on every route (C08, C11)

- **WHERE.**
  - `Relations.fs` `invalidOp BND001` (~466, ~479);
  - `BorrowSolve.fs`, `MirAdmission.fs`, `NativeBuild.fs` (~838-840);
  - `Program.fs` (~66, ~543-558), `CompileHost.fs` (~175-178, ~307);
  - `CompilerSession.fs` explain and session routes.
- **WHAT.** One typed capacity failure that carries the function location,
  reused by the build, session, explain and host routes.
  - Rejected alternative: per-route exception wrapping, which has already
    diverged between routes.
  - If T1.6 attributed the ~92 s, charge the uncharged prelude, or bound
    admission earlier, so time-to-refusal stays within the gate table.
- This absorbs RELATION-BUDGET-CAPACITY-001; that stub is marked landed with
  the sprint.
- **DONE WHEN.**
  - One-over-the-cap fails *located* on all four routes.
  - Exactly-at-the-cap behaves as today.
  - Refusal time is within the gate table.

### T2.7 Solver work is metered (C09, C10)

- **WHERE.** `BorrowSolve.fs` (~114), `MirBorrow.fs` signatures, and
  `Relations.fs` `RelationTelemetry` (~262).
- **WHAT.**
  - Thread the solver's work into `checkWork`/`mirWork`.
  - Make the charge proportional to pair-loop traffic. The C09 probe
    undercounts locally, by about 1500×.
  - Consume or delete `RelationTelemetry` in production.
- **DONE WHEN.** `mirWork` has a non-zero solver component, and the C09 probe's
  charge tracks its word operations. The gate-table time ceilings hold.

### T2.8 Resume-policy tripwire (C21)

- **WHAT.** The policy stays the hardcoded `SameExecutionContextSameNativeThread`
  (`BorrowSolve.fs` ~415). A test asserts that this is valid only while
  `Std.Runtime`'s `MaximumSupportedWorkers` is 1 (`runtime.buk` ~12), and the
  test fails the moment the bound changes.
- **Deferred.** Deriving the policy from runtime facts belongs to the async
  sprint that introduces multi-worker execution.
- **Rejected now.** A compiler↔Std.Runtime fact contract ahead of both the Std
  rewrite and that sprint.
- **DONE WHEN.** the tripwire test passes at `MaximumSupportedWorkers = 1` and fails in a test fixture that raises the bound.

### T2.9 Claims per reaching definition (C19), only on evidence

- **WHERE.** `BorrowSolve.collectSharedClaims` (~250-337) and `BorrowIssue`
  backing binding.
- **WHAT.** If the T1.1 census contains a claim-loss false rejection:
  - a redefined local's earlier claim is no longer overwritten;
  - each view binds the backing of the definition that reaches it.

  Repair the producer, not the solver. Otherwise land only the adversarial
  pins (the two-allocation CE1 shape) and the documentation.
- **DONE WHEN.** Either the census row flips and its unsafe twin stays SEM202,
  or the pins land and the sprint record says why no repair was needed.

### T2.10 Cancellation planned points (C20), only on evidence

- **WHAT.** If T1.8 classified the place-cleanup summary probe as producible,
  graft cancellation snapshot executions as planned points
  (`BorrowAccesses.withPlannedPoints`, `MirReclaimPlan`), and let such
  cleanups' accesses enter summaries (`MirSummaryScheduler.fs` ~1281-1291).
  If classified unproducible, pin the proof that such cleanups cannot target
  parameter places. If unresolved, retain the probe and open row, name a
  bounded follow-up and its owner, and carry it into the next sprint; absence
  of a witness is not a cannot-target proof.
- **DONE WHEN.** Either the cancellation planned-point witness exists (a cleanup capturing `change x` on a cancel edge conflicts with a live loan) and the probe's accesses enter summaries, or the cannot-target proof is pinned by a test. An unresolved row is an explicit carry, not task completion, and blocks final qualification.

### T2.11 Field-carrier reassignment

- **WHERE.** `BorrowAccesses.fs` (~1841-1891, ~530-543).
- **WHAT.** Document the reaching-definition argument and pin it with
  adversarial tests. Emit path-keyed carrier kills only if a pin fails.
- **DONE WHEN.** the reaching-definition argument is in `compiler/borrow-solver.md`, and the adversarial reassignment pins pass (or the carrier kills land and the pins pass).

### T2.12 The suspected accepted-unsound row (C33)

- **MEMBER.** [SCRATCH-CLAIM-CONTAINER-ESCAPE-001](SCRATCH-CLAIM-CONTAINER-ESCAPE-001.md).
- **WHAT.** Accepting probes c1/c3 already breaks the language contract:
  scratch storage cannot escape (`language/memory-allocation.md`). C33 is
  therefore an accepted-unsound row **whatever the T1.4 oracle shows**.
  - Fix it unconditionally, at the owning retention/backing mechanism, to the
    stub's own goal: SEM351, as the direct escape is. This holds even when the
    shape uses a compiler-owned container. Wrong code is never deferred, and the
    Std rewrite carries the shape as a must-pass regression.
  - The applicability probe (user struct, Box, Option, generics) only widens the
    fix: every general shape is rejected too.
- **DONE WHEN.** c1, c3 and their general neighbours are SEM351. The direct and
  generic-`Next` escapes stay SEM351. The T1.4 scratch-escape control is caught
  before the fix and rejected at compile time after it.

### T2.13 No internal errors on the borrow and ownership paths (C34)

- **MEMBERS.** The TOTAL row above. Each member keeps its spec's acceptance:
  accepted, or rejected with a located user diagnostic, never an internal error
  or verifier failure. Fix the owning phase; never weaken a verifier.
- **DONE WHEN.** Each member's internal-error census row is closed by an
  executed regression.

### T2.14 Borrow fuzz targets (FUZZ-001 borrow realization)

- **WHERE.**
  - `pwsh ./tools/buk.ps1 fuzz`, created here with the borrow targets
    `relation`, `borrow-program` and `bki-relation`. FUZZ-001's general
    targets (parser, bki, mir) later reuse the same command.
  - `tests/fuzz/` and its test class, with a test-affinity rule.

  This member lands on the integration branch with the sprint; it is not a
  parallel lane-H change.
- **WHAT.**
  - **Relation-input mutation.** An independent naive reference checker in
    test code agrees on accept/reject for small inputs. It is an exhaustive
    liveness/conflict enumeration with no code shared with `Relations.solve`.
  - **Structure-aware Buk generation.** It covers the borrow-matrix dimensions,
    including their `notCovered` cells.
  - **`.bki`/descriptor mutation.** Forgeries fail closed, and the genuine twin
    still admits and still rejects its violation.
  - **Native differential execution.** It runs under the T1.4 oracle.
- **Sensitivity controls.** Freeze a target-specific control matrix and
  detection budgets in the gate table:
  - `relation` must detect both the removed exclusive-write conflict check
    and, after T2.2 lands, the removed authority-liveness conjunct, using raw
    inputs and the independent reference checker;
  - `borrow-program` must detect the removed exclusive-write check using a
    production-reachable program and its native oracle. Add the C05 mutant
    here only if T1.8 proves a production-reachable witness;
  - `bki-relation` must detect removal of a named structural/admission check
    using an otherwise valid descriptor that violates that check, plus a
    genuine twin and a consumer violating the genuine contract. Producer-
    trusted conclusions remain within FN7's trust boundary.

  Each applicable control must be found within its budget. An unreachable
  cross-target mutant is recorded as inapplicable with evidence, never as a
  passed detection or a substitute for that target's required control.
- **Soaks.** Soaks are recorded manual runs: command, tree, gate-table
  budgets. One runs at this sprint's landing and at each later sprint's
  landing; Sprint 5 records the qualifying soak. No gate depends on a
  schedule.
- **DONE WHEN.**
  - Every required target-specific control is found within its budget.
  - The landing soak completes its budgets with 0 unresolved crashes.
  - Every minimised finding has landed as a regression.

## Out of scope

- Precision changes (Sprint 4). Any verdict flip outside T2.2(a), T2.9, T2.12
  and the TOTAL members is a stop.
- Diagnostics wording (Sprint 3).
- Algorithmic replacement of the pair loop, beyond a root-disjoint fast path
  proven necessary by the gate table.

## Invariants

- Identical accept/reject verdicts and conflict sets on the Sprint-1 baseline,
  except the recorded flips above.
- Fail closed everywhere.
- Deterministic ordering.
- No new primitive or fact family.

## Acceptance

- **Hostile raw inputs.** Duplicate ids, alien points and oversize facts, also
  via the `tryAdmit*Unchecked` forged paths, yield located errors, never
  exceptions.
- **C05.** The dead-alias and reserved-but-not-active probes are rejected.
- **Budgets.** One-over-the-cap fails located on the build, session, explain and
  host routes. Exactly-at-the-cap is unchanged.
- **Dead machinery.** Zero references to the deleted fields remain.
- **Metering.** `mirWork` shows solver work.
- **Census.** C33 is closed by executed SEM351 regressions regardless of the
  oracle outcome. Every retained TOTAL member's internal-error row is closed;
  ejected rows remain open with their next integration owner recorded.
- **Fuzz.** All required target-specific controls are found, and the landing soak is
  recorded.
- **Parity.** Corpus, matrix sample and dogfood verdicts are unchanged apart
  from the recorded flips. Parity includes native corpus execution, so a
  compile-only check never suffices.

## Tests

- Raw tests in `BorrowRelationTests.fs`.
- Forged-input tests via `MirBorrowTests.fs`.
- Route tests for budgets (CLI build, session, explain, host).
- Each member spec's corpus cases.
- DenseParity.
- The fuzz test class.

Commands: `test -Affected`,
`test -Filter "FullyQualifiedName~BorrowRelationTests"`, the corpus category,
the matrix sample, then S3 stdlib-core.

## Metrics gates

- Verdict delta = 0 apart from the recorded flips.
- Crash class count = 0 on the hostile raw suite.
- Wall time and memory within the gate-table ceilings.
- Refusal time within its row.
- Solver work visible in `mirWork`.

## Review plan

Final Tier-C review on three surfaces:
1. solver contract soundness and the deletion's completeness (T2.1–T2.5);
2. error channels and metering across routes (T2.6–T2.7) together with
   internal-error closure (T2.13);
3. exits, claims, the soundness row and fuzz-oracle independence (T2.8–T2.12,
   T2.14).

Each reviewer runs one hostile raw input, one route-level budget case and the
zero-reference search personally.

## Failure / split criteria

- **Verdict flip.** A corpus verdict flip outside the recorded set stops the
  sprint. Either the change is wrong, or a soundness reproduction exists; the
  latter splits out as the earliest slice, with owner notification.
- **Non-converging member.** A TOTAL member not converging after two rounds is
  ejected (OR5). Its census row stays programme-owned and open, and the member
  re-enters the next sprint's integration (plan §8).

## Std use

None. No source idiom changes. Std.Runtime is read by the T2.8 tripwire test
only.

## Adoption list

None.

## Flagship use

None.

## Documents and ledgers to update

- `compiler/borrow-solver.md` (conventions, budget contract, deletion);
- `roadmap/borrow-checker-finishing.md`;
- `status/compiler-architecture.json`, if an owner moves;
- `status/language-capabilities.json` blockers, with evidence;
- `tests/fuzz/README.md`;
- each absorbed member spec and RELATION-BUDGET-CAPACITY-001, marked landed.
