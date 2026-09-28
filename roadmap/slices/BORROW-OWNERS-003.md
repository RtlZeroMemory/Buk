# BORROW-OWNERS-003: the OD2b shared downgrade as a MIR place fact

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md) (story 2) |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | done (story 2 slice S3) |

## Goal

Whether a write token was reached through Look access to a container is a MIR place fact, checked on every write, split and exclusive reborrow, and re-derived by HIR verification.

## Why now

Stage 4 of BM1. Only the binder enforces the downgrade (`BodyBinding.sharedDowngrade`, three receiver paths without the guard), and HIR admits writes through any token (`compiler/borrow-solver.md` "Verification firewall"), so capsule bodies rely on the producing binder. ([audit](../assessments/borrow-audit-2026-09.md), sections 4, 5.6 and 9).

## Scope

- A MIR place loaded through a Look-derived path of a token type carries the downgrade; writes, `SplitAtMut`, `GetMutChecked`, exclusive subslices and Look lending of such a token are SEM202 from MIR.
- HIR records the downgrade on locals and rejects a forged write (VIEW-TOKEN-EDGE-001's hostile HIR case).
- Delete the binder's downgrade checks.

## Acceptance

- The downgrade corpus cases keep their outcome; forwarding through generics, callables and `.bki` is covered by corpus cases (BR-81 has no accepted case today).
- The replaced producer is deleted in the same change (greenfield); a search
  shows no remaining caller.
- BORROW-MATRIX-001's snapshot changes only where this spec says; every change
  is listed in the review report.

## Closes

BR-81.

## Closed by

Story 2 slice S3 (`4c585e24`): TokenReach in Buk.Base with the MIR adapter `BorrowTokenReach` (SEM202) and the HIR adapter `HirTokenReach` (HIR086, capsules only); the binder downgrade checks deleted; D-1 to D-6 (decision BA9). Residue in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
