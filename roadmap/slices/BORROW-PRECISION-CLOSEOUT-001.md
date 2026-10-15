# BORROW-PRECISION-CLOSEOUT-001: remaining borrow precision

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | BORROW-QUALIFICATION-001; CALLABLE-RESULT-BACKING-001; INFER-CALL-ANCHOR-001 (landed); MEMORY-SAFETY-003 and REVIEW-TIERS-001 before final integration |
| Decisions | Owner parallel delivery authorization, 7 October 2026; EL1, EL1a, RE3, RE6, BA1, BA2, BA9, BA10, BA12, BA13, BA16, DG1, DG2, OG1 |
| Profile | stdlib-core |
| Status | landed |

## Contract

One consolidated PR closes the six groups in the [remaining precision queue](../roadmap.md#remaining-borrow-precision-queue). The dated [completion manifest](../assessments/borrow-precision-closeout-001/manifest.json) maps exact probes and requirements to current mechanisms and evidence. Original qualification evidence is preserved.

1. View, field, container and callback propagation, including surviving [RELATION-ANY-SOURCE-002](RELATION-ANY-SOURCE-002.md).
2. Overwritten carrier and retention-target lifetime, outside the exact [RELATION-INFER-REASSIGN-001](RELATION-INFER-REASSIGN-001.md) member.
3. Scalar nested-argument retention (f09/FR08).
4. Indexed element and token alias precision (i13/FR25, holder and affine survivors).
5. Nested storage and pattern reclamation ([EDGE-RECLAIM-001](EDGE-RECLAIM-001.md)), temporary Box and complete-product loop survivors.
6. Borrow-specific [DIAG-003](DIAG-003.md), constant-index effects (BA13), and the complete [CALLABLE-IDENTITY-EL1-001](CALLABLE-IDENTITY-EL1-001.md) contract.

[MEMORY-SAFETY-003](MEMORY-SAFETY-003.md) owns every exact finding assigned to VIEW-WRITE-001, VIEW-TOKEN-EDGE-001 and RELATION-INFER-REASSIGN-001. These remain explicit dependencies, never duplicate repairs. CALLABLE-THUNK-LINK-001 owns linkage. RR45 backing landed in PR61 and is not repeated.

Public failure-root algebra, generic Send, opaque associated-item facilities, stable escaping closure environments, pending runtime containment and frozen Phase-8 BORROW-FINISH retain their separate design/dependency gates. Invalid MustDrop, authority, source-retirement and superseded oracle cases remain invalid with exact evidence.

## Acceptance and evidence

Repair existing fact producers and consumers at their shared owner. Preserve evaluation order, explicit authority, backing and exact cleanup; do not add parallel inference, weakening or empty-fact workarounds. Every surviving gap has behavioral, negative and boundary coverage. Reads and mutations use distinct values; cleanup claims require native counters. Public relations and identity include real source-free import. Diagnostics pin identity, location and authority detail.

Focused checks precede three independent reviews on semantic consistency, architecture/standards and tests/evidence. Final authentic stdlib-core S3 follows orchestrator integration direction. This worker opens one draft PR and does not land it. The manifest records actual outcomes and all material decisions; no whole-language completion claim follows from this finite precision work.

## Interim handoff, 7 October 2026

The human authorized opening the incomplete draft PR before final clearance so
Astra can integrate the remaining workers and one new Sol consolidation session
can complete the combined implementation and normal reviews/validation. The
[tracked handoff](../assessments/borrow-precision-closeout-001/consolidation-handoff-2026-10-07.md)
separates exercised repairs, unverified changes, missing EL1 functionality,
evidence gaps, assigned dependencies and preserved failed runs. This supersedes
the worker's earlier REVIEWED/READY pause for this interim PR only; it supplies
no S3 or final review clearance.

## Delivered (PR69, 8 October 2026)

The [completion matrix](../assessments/borrow-precision-closeout-001/completion-matrix.md)
records every repair with its owner, its regressions and the executed runs, and
`manifest.json` gives all 74 census rows and the eight umbrella requirements a
disposition with evidence. [CALLABLE-IDENTITY-EL1-001](CALLABLE-IDENTITY-EL1-001.md)
and the SEM151 part of [EDGE-RECLAIM-001](EDGE-RECLAIM-001.md) landed with this
slice. Rows this slice does not close are gated on queued follow-ups, each pinned
at today's diagnostic:
- [FIELD-STORE-LOAN-001](FIELD-STORE-LOAN-001.md): views stored into fields of
  local holders (six rows, SEM351);
- [REPLACE-RESULT-BACKING-001](REPLACE-RESULT-BACKING-001.md): Replace results that
  follow the prior payload (two exchange rows, SEM202, accepted for soundness);
- [BORROW-PRECISION-SURVIVORS-001](BORROW-PRECISION-SURVIVORS-001.md): flow-sensitive
  write-token reach (rr21);
- [DIAG-INLINE-ORIGIN-001](DIAG-INLINE-ORIGIN-001.md): the diagnostic columns that
  BA13 inline lowering moved;
- the existing failure-root algebra (BA8) and RR15 gates.

The decisions taken here are BP-SCRATCH-EXIT, BP-CAPTURE-INHERIT,
BP-VIEW-ALIAS-RETENTION, BP-FIELD-STORE-CALL, BP-PRODUCED-RANGE, BP-NESTED-STORAGE
and BP-REPLACE-RECEIVER in the decision log.
