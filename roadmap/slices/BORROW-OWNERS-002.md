# BORROW-OWNERS-002: one-call argument authority produced once, on MIR

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md); the placement designed by [BORROW-STORY-001](BORROW-STORY-001.md) lane D |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | queued |

## Goal

SEM125 (borrows created in one call's arguments and the places the call lends) has one definition, in `BorrowArguments`; HIR027 and MIR033 call it as agreement checks.

## Why now

Stage 4 of BM1. The rule is implemented four times (binder `ArgumentBinding.conflictAt`, HIR027, MIR033, MIR066); only the binder counts a Look write token as exclusive, and none counted closure-literal captures (H-05). ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- `BorrowArguments` owns the rule over created borrows (views, borrowing-call results, closure captures, BA2) and lent places, with write tokens by Look as exclusive (OD2b).
- Delete the binder's `conflictAt` and its SEM125; HIR027's argument check and MIR033 call the shared definition.
- `f(w, w)` with a write token is rejected in a capsule body too.

## Acceptance

- Every SEM125 corpus case keeps its outcome and location (or the review report lists the moved locations).
- A forged HIR capsule passing one token to two Look parameters is rejected.
- The replaced producer is deleted in the same change (greenfield); a search
  shows no remaining caller.
- BORROW-MATRIX-001's snapshot changes only where this spec says; every change
  is listed in the review report.

## Closes

BR-52, BR-60, BR-80.

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
- The first draft said HIR027 and MIR033 call `BorrowArguments`. That is
  impossible: `Buk.Mir` depends on `Buk.Semantics`, so HIR cannot call a MIR
  module. The rule is defined over neutral place and authority facts in a lower
  layer (`Buk.Base` or `Buk.Semantics`) and the binder, HIR027 and MIR call it.
