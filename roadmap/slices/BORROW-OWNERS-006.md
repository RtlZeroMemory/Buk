# BORROW-OWNERS-006: one may-panic and one cleanup-safety definition

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice B4 |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice B4) |

## Goal

Whether an operation may panic, and which operations are admitted in `@cleanup`, are each decided once; the binder's panic-edge check (SEM170), HIR046, MIR panic edges, `no_panic` verification and SEM168 call them.

## Why now

Stage 4 of BM1. Seven may-panic lists and three cleanup-safety lists disagree (BitNot, GetDisjointMut, ScratchAllocator, `a[i]` in `@cleanup`); H-24 is a false SEM170. VERIFY-CONSOLIDATE-001 item 4 names the same consolidation. ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- One operator classification (may panic, may trap, allocates) for primitive operations, and one function summary route for calls.
- The seven lists and three SEM168 lists call it.
- Coordinate with VERIFY-CONSOLIDATE-001 item 4, which then only moves the call-contract solve.

## Acceptance

- The H-24 program builds; a runtime index in `@cleanup` is rejected by all three layers alike.
- The replaced producer is deleted in the same change (greenfield); a search
  shows no remaining caller.
- BORROW-MATRIX-001's snapshot changes only where this spec says; every change
  is listed in the review report.

## Closes

BR-87; H-24; the D7 rows of section 9.4.

## Closed by

BORROW-STORY-001 slice B4 (`4dd681fc`): one effect table and one cleanup-action check for `@cleanup` and defers.
