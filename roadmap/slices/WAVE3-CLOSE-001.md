# WAVE3-CLOSE-001: wave-3 close-out and the owner's rulings on span reads and literal anchors

| Field | Value |
| --- | --- |
| Lane | none (orchestrator documentation slice) |
| Minimum review tier | A (decision log, CONTEXT, roadmap, assessments and slice specs only) |
| Depends on | the wave-3 landings; the delivery-order part waits for MEMORY-SAFETY-002 and RELATION-ANY-SOURCE-001 |
| Unblocks | the next wave's plan |
| Decisions | SX1 and LA1 (owner rulings), BM1, RT1 and NR1 (owner decisions at the close-out), all 2026-09-26 and recorded by this slice; SQ1, SQ2 |
| Profile | docs |
| Status | landed |

## Goal

Record the owner's two rulings of 26 September 2026 in their owners and queue
their implementation, then close wave 3: the Delivery order, the lane tables
and the finishing map show what landed and what comes next.

## Scope

Part 1, the owner's rulings:

- `development/decision-log.md`: SX1 (a `Span[T]` element is indexable for
  reading) and LA1 (a bare integer literal adopts the type a sibling argument
  fixes, whatever form that argument has), both ratified by the owner.
- The language documents change with the implementing slices, not here:
  VIEW-WRITE-001 adds SX1 to `language/arrays.md` and INFER-CALL-ANCHOR-001
  adds the LA1 example to `language/inference.md`. This keeps the slice at
  tier A.
- `roadmap/slices/VIEW-WRITE-001.md`: SX1 joins its scope and acceptance; it
  already owns span indexing for `MutableSpan[T]` and lands in
  MEMORY-SAFETY-003.
- `roadmap/slices/INFER-CALL-ANCHOR-001.md` (new, lane G): the implementation
  gap LA1 exposed, queued after COPY-BOUND-VIEW-READ-001 in the lane G rows of
  `roadmap/roadmap.md` and `roadmap/slices/README.md`.
- `roadmap/assessments/compile-scale-2026-09-26.md`: the two notes that
  called the literal behaviour "working as specified" and left span indexing
  open now point to LA1 and SX1.

Part 2, after the last wave-3 landings:

- `roadmap/roadmap.md`: the Delivery order marks the wave-3 landings, puts
  correctness first (P1), and lists the items that wait for the owner's
  decision (the consolidated performance slice with budgets CB1–CB7,
  R2R-BUILD-001, WARM-BUILD-002), queues REVIEW-TIERS-001 (RT1) at step 1 and
  the BM1 program with BORROW-AUDIT-001, and moves SPLIT-SOURCE-WRITE-001 out of
  MEMORY-SAFETY-003 to land standalone with the new TAKE-VIEW-RETURN-LOAN-001
  (BM1: P1 fixes do not wait); stale text is fixed.
- `roadmap/finishing-map.md` and `CONTEXT.md`: where Buk stands after wave 3,
  and the lane heads.

Part 3, the owner's decisions at the close-out:

- `development/decision-log.md`: BM1 (the borrow-checker program), RT1
  (reviewer counts follow risk) and NR1 (no .NET reflection in compiler
  code).
- New specs: BORROW-AUDIT-001 (BM1 stage 1, run by the owner in a separate
  session), REVIEW-TIERS-001 (RT1) and TAKE-VIEW-RETURN-LOAN-001 (a P1 found
  in MEMORY-SAFETY-002's last review).
- The lane heads and `nextGoal` stay as they are (a docs slice cannot change
  `status/project-state.json`); the Delivery order sets the new priority.

## Acceptance

- `validate -Profile docs` passes: truth (ledgers, lane tables, links and
  anchors) and diff-check.
- One tier-A review, clear.
