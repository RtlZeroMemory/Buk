# BORROW-OWNERS-001: access and relation summaries produced once, on MIR

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md), [BORROW-RE-REVIEW-001](BORROW-RE-REVIEW-001.md); part 0 and decision BA6 ratified |
| Unblocks | the program exit criteria of BM1; see the audit section 10.5 |
| Decisions | BM1, BA3, BA4, greenfield one-owner rule |
| Profile | stdlib-core |
| Status | done (story 2 slices S1a, relations, and S1b, access) |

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

Written by BORROW-STORY-001 slice D1 in
[borrow solver](../../compiler/borrow-solver.md#summary-production-on-mir-the-phase-schedule-design-ba6),
with the owner decisions it needs at the end of that document. MIR becomes
the only producer (decision BA6) only after a phase schedule covers every
earlier consumer of contracts. The schedule states:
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

What the schedule settles for this spec's scope and acceptance:
- Phases P0 to P8: binding and HIR read only Explicit and Unavailable
  contracts; MIR lowering keeps Look arguments of calls to local inferred
  callees pending; relation contracts per call-graph component (P3), then
  passing finalization (P4, the passing-dependent argument lowering of
  `MirLowering` moved into a MIR pass), then access contracts (P5), then
  verification (P6).
- SEM201 moves from the binder, and SEM356, SEM358 and SEM359 from HIR, to
  MIR verification, each located through the MIR source points.
- A specialization's contract is its template's contract with the type
  arguments substituted; inference of the materialized body only checks that
  it refines it. The "infer when the template's relations are empty" rule of
  `inferMaterializedRelationsWithWork` is deleted.
- Projection reads the admitted MIR contracts, so the HIR-only projection
  paths (`PackageCompilation.projectPackageInterface`,
  `CompilerSession.PublicProjection`) lower to MIR first.
- The acceptance adds: MIR's agreement check re-derives both summaries on the
  admitted body and requires equality with a Verified contract (it is no
  longer one way or skipped when empty); a focused test shows a recursive
  component converging from the bottom state and no phase after P3 reading a
  Provisional contract.

Other corrections:
- Only executable capsules are re-verified locally; native-only imports keep
  the documented producer-trust boundary (`compiler/projection-interface.md`).
- Independent validation obligations stay (well-formed inputs, authority
  conservation, body-versus-contract refinement, valid origins, checks after
  transformations); only competing production algorithms are deleted.
- "Projection identities unchanged" applies to contracts the change does not
  correct; corrected contracts may change identity, and each change is listed.

## Closed by

Story 2 slice S1a (`3ebacc43`): MIR is the sole producer of relation contracts (the summary scheduler, the ContractStates side table, P3b/P3c, P6 MIR062/SEM358/SEM356/SEM359, P8 projection from the admitted table with BKI225, undetermined passing; HIR inference deleted). Slice S1b (`ad9d8df5`): MIR is the sole producer of access summaries (mode-based, with the widened alias rule; `prepareAccess` and `HirSourceDiagnostics.fs` deleted). BA6 is complete. Deviation from D1: P5 ports the binder's mode-based access rule rather than transitive narrowing (decision BA9; PP-05). Residue in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
