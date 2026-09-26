# BORROW-OWNERS-001: access and relation summaries produced once, on MIR

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | BORROW-SPLIT-001 part C; CALL-ACCESS-001 |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | queued |

## Goal

A function's access summary and result-relation summary each have one producer, on MIR, derived from the same access and loan facts the borrow solver uses. SEM201 and SEM358 are reported from there.

## Why now

Stage 4 of BM1. Access summaries come from a binder walk that misses nested passes (H-06); relation summaries are inferred twice, by HIR (published to `.bki`) and by MIR (verified one way and skipped when empty), with seven known disagreements. ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- Derive the access summary of a body as the projection of `BorrowAccesses`' accesses on parameter roots (Look, Change, Take, Invalidate, Retain), and compare a stated ceiling with it (SEM201).
- Make `MirRelationInference` the only relation producer, for bodies and specializations; delete `HirRelations.inferRelations` and the HIR coverage check, and move SEM358 (located) to MIR.
- `.bki` projects the MIR-inferred facts; projection identities of today's Std and tests are unchanged.
- Narrow an exclusive loan against a callee summary as for a shared one (H-25).

## Acceptance

- H-25 builds; H-06 and H-07 stay rejected (CALL-ACCESS-001 closed them first).
- `FunctionSummaries.inferAccessSummary` and `HirRelations.inferRelations` are gone.
- The replaced producer is deleted in the same change (greenfield); a search
  shows no remaining caller.
- BORROW-MATRIX-001's snapshot changes only where this spec says; every change
  is listed in the review report.

## Closes

BR-34, BR-54, BR-66, BR-67, BR-68, BR-73; H-25.
