# BORROW-OWNERS-001: access and relation summaries produced once, on MIR

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md), [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md); part 0 and decision BA6 ratified |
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

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
### Part 0: the phase schedule (written during the story by its design lane)

MIR becomes the only producer (decision BA6) only after a phase schedule
covers every earlier consumer of contracts. The schedule states:
- inference on symbolic, unoptimized MIR before relation-dependent passing
  decisions: MIR lowering consults relation summaries for argument passing
  (`MirLowering.fs:3870`) and `MirParameterPassing.fs:109` chooses by-address
  Look passing from them; callable adoption and refinement need contracts too;
- published generic contracts that do not depend on which applications
  compiled locally, and specializations that refine them;
- recursive callees through converged summaries or conservative ceilings;
  provisional emptiness never proves purity;
- unavailable, provisional, verified-empty and explicit contracts as distinct
  states;
- accesses through local views, aliases, closure environments and returned
  carriers mapped back to their public sources;
- source origins kept for diagnostics.

Other corrections:
- Only executable capsules are re-verified locally; native-only imports keep
  the documented producer-trust boundary (`compiler/projection-interface.md`).
- Independent validation obligations stay (well-formed inputs, authority
  conservation, body-versus-contract refinement, valid origins, checks after
  transformations); only competing production algorithms are deleted.
- "Projection identities unchanged" applies to contracts the change does not
  correct; corrected contracts may change identity, and each change is listed.
