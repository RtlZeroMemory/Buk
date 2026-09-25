# WAVE3-START-001: parallel waves re-enabled (SQ2)

| Field | Value |
| --- | --- |
| Lane | none (orchestrator documentation slice) |
| Minimum review tier | A (roadmap, decision log, CONTEXT and slice specs only) |
| Depends on | FINISHING-MAP-001 (landed) |
| Unblocks | the wave-3 slices: MODULES-NAMESPACE-001 with FACTS-MODULES-001, GENERIC-CATCH-ARGUMENT-001 with GENERIC-CONFORMANCE-DEFAULT-001, MATCH-LITERAL-JOIN-001 with NESTED-EXHAUSTIVE-001, and MEMORY-SAFETY-001 in parallel |
| Decisions | SQ2 (recorded by this slice) |
| Profile | docs |
| Status | landed |

## Goal

Record the owner's decision of 25 September 2026 that re-enables parallel
work (SQ2), and make the delivery documents show that wave 3 runs four slices
at once. The Delivery order stays the priority order (SQ1) and the finishing
map stays the big picture.

## Scope

- `development/decision-log.md`: SQ2, ratified by the owner; SQ1's
  one-slice-at-a-time mode and MS1's "first and alone" are marked superseded
  (MS1's umbrella, round cap and drop rule stay).
- `roadmap/roadmap.md`:
  - the Delivery order: the four wave-3 rows are marked "now (wave 3)", and
    the later steps are renumbered 1–5;
  - the merge-train rule (optional now that parallel slices exist);
  - the wave-2 "Next" note and the rulings section gain a line on SQ2;
  - the Lanes introduction and the lane C row;
  - the cross-lane row that made every other lane head wait for
    MEMORY-SAFETY-001 is removed.
- The "Depends on" fields that cited that row: FACTS-MODULES-001,
  FILE-ERROR-KIND-001, FLAGSHIP-001, GENERIC-CATCH-ARGUMENT-001,
  HARNESS-GRANTS-001, MATCH-LITERAL-JOIN-001 and TEXT-DEBUG-001.
  MODULES-NAMESPACE-001 notes that FACTS-MODULES-001 is bundled into it.
- `roadmap/finishing-map.md`: "Where Buk stands" and the step references.
- `roadmap/slices/README.md` and `CONTEXT.md`: the delivery mode and the
  lane C wording.

`roadmap/slices/MEMORY-SAFETY-001.md` still says that it runs first and alone.
That file is deliberately left unchanged: the external implementer's branch
(`slice/memory-safety-001`) is editing it. Its wording is reconciled with SQ2
when that slice is integrated.

## Acceptance

`truth` and `diff-check` pass (docs profile). The tier-A review confirms that
the documents match the owner's decision, that no second owner of the order
was created, and that every "Depends on" field agrees with the cross-lane
table.
