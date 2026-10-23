# BORROW-PROGRAMME-CLOSEOUT-DOCS-001: record the landed borrow programme and the next order

| Field | Value |
| --- | --- |
| Lane | C (documents only) |
| Minimum review tier | C (harness computed: `tools/buk.ps1` is publication-gate code; the other paths are A) |
| Depends on | [BORROW-FINAL-INTEGRATION-001](BORROW-FINAL-INTEGRATION-001.md) landed at `819d2461c` (PR #85) |
| Unblocks | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) as the current work |
| Decisions | CLOSEOUT-NEXT2 (owner, 22 October 2026) |
| Profile | foundation (`truth` ties `status/project-state.json` `nextGoal` to the lane C row, and no `status/` path is docs-eligible) |
| Status | in progress |

## Goal

Make the repository's orientation documents state the landed Final Borrow Checker
programme and the owner's next order: BORROW-CLOSEOUT-002, then the Std rewrite,
which replaces today's `lib/` Std.

## Scope

- `CONTEXT.md`: the borrow paragraph and the lane C and S rows.
- `roadmap/roadmap.md`: Delivery order, lane C and S rows, cross-lane prerequisites.
- The WITNESS, QUALIFY, integration, close-out and STD-REWRITE-OWNERS-001 spec headers;
  `roadmap/slices/README.md`. `roadmap/borrow-final-plan.md` and
  `roadmap/slices/BORROW-PRECISION-001.md` stay byte-identical: the census pins their
  hashes and line numbers as sources (`sourceFiles`), so their landed status lives in the
  roadmap, `CONTEXT.md` and the integration spec.
- `roadmap/assessments/borrow-qualify-001/README.md` gates 5 and 6: which code the parity
  run and the soak measured, and the one later code change (FINAL-FIX-10).
- `roadmap/stdlib-rewrite-plan.md` (start condition, §4 E0/E0b) and
  `roadmap/slices/STD-REWRITE-PLAN-001.md`: the rewrite waits for BORROW-CLOSEOUT-002.
- `development/decision-log.md`: row CLOSEOUT-NEXT2.
- `status/project-state.json`: the lane C entry of `nextGoal` only.
- `tools/buk.ps1`: the test-affinity self-test's no-tests example uses `language/syntax.md`
  instead of `language/ownership.md`, which the census rule now maps to
  `Category=BorrowBaselineLedger`; the example, not the rule, was stale.

Out of scope: any `status/*.json` capability or feature state, any gate state of the dated
record, compiler code and tests.

## Acceptance

- `pwsh ./tools/buk.ps1 check` passes; no changed path outside the scope above.
- The three lane tables name BORROW-CLOSEOUT-002 as lane C's next slice and the Std
  rewrite's start after it.
- No new capability or qualification claim.
- `test -Filter Category=BorrowBaselineLedger` passes on the candidate tree in both
  verification modes (the census pins `language/` and `roadmap/` sources).
