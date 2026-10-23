# BORROW-FINAL-INTEGRATION-001: one integration branch for Sprints 3, 4 and 5

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (diagnostic IDs and structured output, borrow relations, projection, ownership, verifier and trust base, publication evidence) |
| Depends on | [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2; this branch was stacked on its integration branch until it landed at `6560eba58`) |
| Delivers | [BORROW-WITNESS-001](BORROW-WITNESS-001.md) (Sprint 3), [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4), [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) (Sprint 5) |
| Unblocks | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md), then the Std rewrite ([STD-REWRITE-OWNERS-001](STD-REWRITE-OWNERS-001.md); CLOSEOUT-NEXT2) |
| Decisions | FN1–FN7; programme rulings BP-R127 and BP-R140 (landing grouping) |
| Profile | stdlib-core |
| Status | landed at `819d2461c` via [PR #85](https://github.com/RtlZeroMemory/Buk/pull/85) (S3 stdlib-core passed; full suite 13622/13622) |

## Goal

Land the last three sprints of the [Final Borrow Checker plan](../borrow-final-plan.md) as
one candidate: one integration branch, one final Tier C review with distinct surfaces per
sprint, one pre-check, the qualifying soak and the dated qualification record on the
integrated tree, one S3 and one landing. The three sprint specs keep their own tasks,
acceptance and member records; this slice owns only their integration.

## Members

Merged with `git merge --no-ff` in this order, each when its writer reports READY (and again
for later FIXED heads), so every member head is an ancestor of the landing:

| Sprint | Members (branch `slice/borrow-<sprint>-<member>-001`) |
| --- | --- |
| 3 WITNESS | WITNESS, DIAG, EXPLAIN |
| 4 PRECISION | PLACES, RELATIONS, OWNERSHIP, RESIDUALS, JOINS, REPAIRS |
| 5 QUALIFY | PARITY, FORGERY, TRUST (T5.1–T5.4) |

The sprint specs name per-sprint integration branches; under BP-R140 this one branch replaces
them. JOINS and the OWNERSHIP members with an unratified T1.10 row stay ejectable (OR5)
without blocking the others.

## Stacked base

The branch starts from origin/main `6383be76b` plus the Sprint 2 integration head
(`slice/borrow-core-integration-001`). It merges every later Sprint 2 integration head, and
origin/main once Sprint 2 lands, so it never waits for Sprint 2's S3. Its landing then
carries only Sprints 3–5 over the landed Sprint 2.

## What the integration does

- Resolves member conflicts at their owners (BorrowRecovery, BorrowCalls, BoundaryRelations,
  MirSummaryScheduler, BorrowExports, Relations, MirSourceDiagnostics, SemanticServices,
  CanonicalFixes, the census and the `.bki` format), keeping each member's semantics.
- Reruns the DIAG item-3 rewrite script after the merges (BP-R100); sets `Fixes = []` at
  member-added diagnostic sites (BP-R99); takes the three Sprint 4 `.bki` changes
  (PriorBackedBy, Reclaimed, CRS1) as one format step; re-captures the EXPLAIN/SOLVER
  perf-parity goldens once with the recorded commands (BP-R128).
- Re-pins the census source hashes once on the integrated tree with a recorded script, keeping
  every member's rows and adjudications.
- Checks interactions: every member's corpus and matrix pins together, and a borrow-matrix
  store snapshot against origin/main. Every verdict move must be one a member documented.
- Runs T5.5 (the qualifying fuzz soak) and T5.6 (the gate record, dated assessment and truth
  reconciliation) on the integrated tree, including the VC1 boundary line in the trusted-base
  inventory (BP-R130).

## Acceptance

- Each sprint's acceptance holds on the combined tree, with the dispositions of the member
  records; ejected members' rows stay programme-owned and open.
- No undocumented verdict move against main; the census ledger tests pass on the re-pinned
  census.
- One authorized full pre-check (`test -FullSuite` under `BUK_VERIFY=shadow-assert`) and
  `check` pass; then one final Tier C review, one S3 and one landing.

## Record

The [integration record](../assessments/borrow-final-integration-001/integration-record.md)
owns the conflict map, merge provenance, resolutions, intake items, the verdict-move table and
the pre-check evidence. The sprint assessments own their members' detail.
