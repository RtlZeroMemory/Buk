# BORROW-RE-REVIEW-001: one review of the whole borrow checker after the story

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | five reviewers on distinct surfaces |
| Depends on | the last slice of [BORROW-STORY-001](BORROW-STORY-001.md) landed and the full test suite run |
| Unblocks | the fix round ([BORROW-FIX-ROUND-001](BORROW-FIX-ROUND-001.md)); then the strict harness returns (BA5, BA7) |
| Decisions | BA5, BM1 |
| Profile | docs for the report; the fixes run as BA5 slices |
| Status | done (2026-09-28): [Claude report](../assessments/borrow-re-review-2026-09.md), [Astra report](../assessments/borrow-re-review-2026-09-astra.md), [consolidated findings](../assessments/borrow-re-review-2026-09-consolidated.md); the fixes are [BORROW-FIX-ROUND-001](BORROW-FIX-ROUND-001.md) |

## Goal

Review all borrow-checker code and behaviour once, after the story's relaxed
slices (BA5), together with the owner's cross-model review, and fix what the
review finds before the gates return.

## Surfaces

1. The D1 rules of the [audit](../assessments/borrow-audit-2026-09.md) against the implementation: regrade
   every row; re-probe every row graded contradicted or partial.
2. The fixed holes and their respellings, and the matrix: the pairwise and
   triples selections, the metamorphic rewrites with their preconditions,
   source-free twins, and the mutation tests of BORROW-MATRIX-001.
3. The hole classes the cross-check named (audit section 12): dependencies in
   moved containers and closures, deferred and implicit uses, pending
   operations and cancellation, Shared/Weak and guard-backed views, iterator
   authority across calls, forged guarantees through `.bki`, temporal identity,
   invalidation without mutation, recursive summaries, cold and warm builds,
   source-deleted imports.
4. Structure: the coarse split, the ownership definitions, remaining fail-open
   arms and duplicated definitions.
5. The backlog of non-blocking findings from the story's slice reviews.

## Acceptance

- A report under `roadmap/assessments/` with every surface covered.
- Every P1 and P2 it finds is fixed under BA5 before BORROW-MATRIX-001 part 2
  brings the gates back; the rest is queued as specs.
