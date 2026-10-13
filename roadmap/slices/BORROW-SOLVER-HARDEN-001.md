# BORROW-SOLVER-HARDEN-001: Final Borrow Checker Sprint 1 — raw-contract robustness and honest budgets

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-BASELINE-001 |
| Unblocks | FIELD-STORE-LOAN-001, BORROW-BA11-TRANSFER-001, BORROW-EXITS-CLAIMS-001 |
| Decisions | FN1; absorbs RELATION-BUDGET-CAPACITY-001 |
| Profile | stdlib-core |
| Status | queued (proposal) |

## Goal

The solver never crashes, never fails with an unlocated infrastructure
error, and its work is metered — with identical verdicts on every program
accepted or rejected today.

## Why now / position in order

Every later precision Sprint builds on these producers; hardening the
contract first means a later regression is a diagnostic, not an ICE. It
follows Sprint 0 (its parity gate needs the frozen baseline), which follows
PERF-PARALLEL-001.

## Baseline evidence

C04 (duplicate-id crash, `Relations.fs:1141`), C05 (write-through authority
liveness, `Relations.fs:1159-1170`), C06/C07 (undocumented conventions),
C08 (`BND001` fates per route), C09/C10 (charge inexactness, discarded
telemetry), plus `BorrowSolve.fs:152` linear `Seq.find` that throws on an
absent point and O(K·P) diagnostic tails.

## Scope

1. **Duplicate/invalid identity robustness** (`Relations.fs` access loop):
   iterate only loans present in `kinds`/`live`; duplicate ids always yield
   `DuplicateLoan` data. Completion: raw regressions for duplicate+access
   and duplicate-across-loans/reservations beside
   `BorrowRelationTests.fs:4333`.
2. **Write-through authority liveness** (`Relations.fs:1160-1170`), sequenced
   by the Sprint-0 experiment's pre-stated outcome: (a) producible in
   production → this becomes a soundness fix and splits out first;
   (b) unproducible → land the conjunct reading the **active** set for
   reservation authorities (`active[authority].Contains access.Point`; a
   merely-reserved authority never authorizes a write — two-phase Change
   admits writes only from activation, `borrowing.md:57-64`) and `live` for
   ordinary loans, *or* pin the producer obligation with a regression — the
   Sprint-0 record chooses and says why; (c) still unresolved → this item
   does not land (research only). Completion: raw dead-alias and
   reserved-but-not-active regressions rejected; corpus parity.
3. **Coincident-point and reservation-use conventions** stated in
   `compiler/borrow-solver.md` and pinned by raw tests (use-at-kill;
   reservation use-at-kill asymmetry).
4. **Budgets as located diagnostics on every route** (absorbs
   RELATION-BUDGET-CAPACITY-001 **if that stub has not landed first** — it
   remains the owner until FN1 ratifies; if it lands first, this item
   shrinks to the route-completeness delta the stub did not cover): replace `invalidOp BND001` escapes with a
   capacity failure carrying the function location, on build, session,
   explain and host routes (owners: `Relations.fs`, `BorrowSolve.fs`,
   `MirAdmission.fs`, query/host error mapping). Charge the uncharged
   prelude or bound admission earlier so time-to-refusal is bounded.
5. **Metering**: thread solver work into `checkWork`/`mirWork` (owner:
   `BorrowSolve.fs` → `MirBorrow.fs` signatures); consume or delete
   `RelationTelemetry` production-wide; DenseParity goldens re-captured
   under a recorded delta if charge counts move.
6. **Diagnostic-tail safety**: `BorrowSolve.location` uses a built-once
   reverse map and cannot throw; equal-key ordering gets a total tiebreak
   so diagnostics are schedule-independent.

## Out of scope

Precision changes (any verdict flip is a stop, below); dead-field deletion
(Sprint 8); algorithmic replacement of the pair loop beyond a proven
root-disjoint fast path if Sprint-0 data demands it; diagnostics wording
(Sprint 9).

## Design notes and known code sites

Smallest complete owners: the access loop guard order, the authorization
clause, the budget error channel (one typed capacity failure reused by all
routes — rejected alternative: per-route exception wrapping, which S8/K5
show already diverged). Verdict parity is proven, not assumed: the whole
corpus + matrix sample + DenseParity solutions are compared before/after;
only work counts may move, under a recorded delta.

## Invariants

Identical accept/reject verdicts and conflict sets on the Sprint-0
baseline; fail-closed everywhere; deterministic ordering; no new primitive
or fact family.

## Acceptance

- Currently-rejected sound program accepted: **none by design** — this
  Sprint's acceptance is parity; its "unsafe twins" are the raw probes of
  C04/C05 now rejected as data.
- Forged/malformed raw inputs (duplicate ids, alien points, oversize
  facts) yield located errors, never exceptions — including via
  `tryAdmit*Unchecked` forged paths.
- Budget-boundary: admission at exactly the caps succeeds/fails as today;
  one-over fails located within the bounded refusal time measured in
  Sprint 0.
- Zero-sized/empty inputs (no loans, no accesses) unchanged; session and
  explain routes return the same located failure as build.

## Tests

Raw F# tests in `BorrowRelationTests.fs` (named above), forged-input tests
via `MirBorrowTests.fs`, corpus full run as parity oracle, matrix sample,
DenseParity. Commands: `test -Affected`, `test -Filter
"FullyQualifiedName~BorrowRelationTests"`, corpus category, then S3
stdlib-core. A compile-only check never suffices: parity includes native
corpus execution.

## Metrics gates

Verdict delta = 0; crash class count = 0 on the hostile raw suite; solver
work visible in `mirWork` (non-zero solver component); wall time within
Sprint-0 bounds (×1.1 per family); refusal time for the budget family
bounded and recorded.

## Review plan

Tier C, three surfaces: solver contract soundness (items 1–3), error-channel
completeness across routes (item 4), parity/metering evidence (items 5–6).
Each reviewer runs one hostile raw input and one route-level budget case
personally.

## Failure / split criteria

Any corpus verdict flip stops the Sprint: either the change is wrong or a
soundness reproduction exists — the latter is split out as its own earliest
slice with owner notification, never absorbed silently. Two rounds /
twelve hours per W4.

## Std use

None. No source idiom changes.

## Adoption list

None, beyond anything named under Std use above.

## Flagship use

None, beyond anything named under Std use above.

## Documents and ledgers to update

`compiler/borrow-solver.md` (conventions, budget contract),
`roadmap/slices/RELATION-BUDGET-CAPACITY-001.md` (absorbed marker),
`status/compiler-architecture.json` only if an owner moves (none expected).
