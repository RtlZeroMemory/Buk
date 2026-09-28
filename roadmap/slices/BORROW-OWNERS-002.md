# BORROW-OWNERS-002: one-call argument authority produced once, on MIR

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md); the placement designed by [BORROW-STORY-001](BORROW-STORY-001.md) lane D |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | done (story 2 slice S2) |

## Goal

SEM125 (borrows created in one call's arguments and the places the call lends) has one definition, `ArgumentAuthority` in `Buk.Base`; MIR's `BorrowArguments` is its one user-diagnostic caller, and MIR033 and HIR027 (on capsule HIR) call it as agreement checks.

## Why now

Stage 4 of BM1. The rule is implemented four times (binder `ArgumentBinding.conflictAt`, HIR027, MIR033, MIR066); only the binder counts a Look write token as exclusive, and none counted closure-literal captures (H-05). ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- `ArgumentAuthority` (called by `BorrowArguments`) owns the rule over created borrows (views, borrowing-call results, closure captures, BA2) and lent places, with write tokens by Look as exclusive (OD2b).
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
  layer.

## Placement (settled by BORROW-STORY-001 slice D1)

From [borrow solver](../../compiler/borrow-solver.md#argument-authority-below-hir-and-mir-borrow-owners-002-placement):
- The rule is one module, `ArgumentAuthority`, in `Buk.Base` after
  `BoundaryRelations.fs`, generic over the layer's place type, with the
  layer's overlap predicate as an argument (the `BodylessReading` pattern).
  Write tokens come from each layer's `BorrowClassifier`.
- Facts: lent places (Exclusive for Change and for a Look write token, Shared,
  SharedCopyRead for a snapshotted Copy read, Moved), created borrows (views,
  borrowing-call results, closure captures under BA2), carried loans, and
  transient nested passes. Two rules: the reservation rule of today's
  binder, HIR027 and MIR033, and MIR066's created-borrow rule. A nested
  shared read during an earlier Change reservation stays legal
  (`x.Grow(Len(x))`).
- Callers: MIR `BorrowArguments`, the one producer of the user SEM125,
  located at the call; MIR033 as the invariant after every transformation;
  HIR027 on imported executable-capsule HIR only, as a partial firewall (on
  source HIR it would pre-empt MIR's SEM125 with an internal failure). The binder has no caller: its `conflictAt` and SEM125 are
  deleted, as the scope says (this settles the earlier "the binder, HIR027 and
  MIR call it" in favour of the scope).
- The acceptance adds: an adapter agreement test on identical inputs (capsule
  bodies whose conflicts need only lent facts and Explicit contracts); a test
  that a SEM125 corpus program reports MIR's SEM125 and no HIR027 once the
  binder check is gone; a `run` case `x.Grow(Len(x))`; corpus cases for the
  three differences from today's checks listed as owner decision 8 in the
  design.

## Closed by

Story 2 slice S2 (`bc64d331`): one ArgumentAuthority rule in Buk.Base; MIR `BorrowArguments` is the only producer of SEM125; MIR033 and HIR027 (capsules only) read the same rule; the binder's `conflictAt` deleted; D-1 to D-5 and the dynamic-index SEM125 (decision BA9). Residue in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
