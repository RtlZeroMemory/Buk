# BORROW-FINISH-PLAN-001: the borrow audit of October 2026 and the plan to finish the borrow checker

| Field | Value |
| --- | --- |
| Lane | C (documents only) |
| Minimum review tier | A (ordinary Markdown: roadmap, assessments, `compiler/`, the decision log, `CONTEXT.md`; no `language/`, `std/`, `status/`, `tests/` or code path) |
| Depends on | nothing to land; it records the state of origin/main `3cf422e1c`, the integration branch `c02c84907` and the member branches of BORROW-CLOSEOUT-002 on 25 October 2026 |
| Decisions | proposes FOUNDATION-1..FOUNDATION-8 and CONTRACT-1..CONTRACT-6 (decision log, 25 October 2026) |
| Status | delivered by the Fable 5.1 audit session of 25 October 2026 (owner instruction: `fable-audit-prompt.md`); lands through `validate -Profile docs` and `slice-pr`; the owner merges |

## Goal

Answer, with evidence, what Buk's borrow semantics are meant to be, where the checker stands, how it is tested and
why the tests find nothing first, and how it is developed and what bottlenecks it; then deliver an executable plan
that removes the causes of the recurring accepted-wrong-code class rather than its symptoms.

## Deliverables

- The audit record [roadmap/assessments/borrow-audit-2026-10](../assessments/borrow-audit-2026-10/README.md): the
  seven workstream findings (semantics, architecture, fact ownership, defects, testing, process, operation
  catalog) with their executed probe results, the diagnosis, the target architecture, the test strategy, the
  process, the adversarial re-check reports (Fable 5.1 at high effort under the recorded budget fallback) and their
  reconciliation.
- The draft checker contract [compiler/borrow-contract.md](../../compiler/borrow-contract.md): fact vocabulary,
  body judgments, transfer rules per operation class, summary semantics, the soundness statement, the operation
  and type-property catalogs and the semantics-change checklist.
- The sprint [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md) with its ten member specs and their task cards, the
  staged landing of BORROW-CLOSEOUT-002, the exit gates, waves, cost and risks.
- The proposed decision rows, the roadmap, lane-table and `CONTEXT.md` pointers.

## Acceptance

- `pwsh ./tools/buk.ps1 check` passes (truth, links, anchors, diff-check); every changed path is docs-eligible
  ([docs profile](../../development/validation-policy.md#docs-profile)).
- One Tier A review (`buk-reviewer`; Fable 5.1 at high effort under the recorded budget fallback: the shared weekly
  limit stood at 96% against the audit's 98% stop) on the "plan and docs" surface, clear; the Opus 5.5 xhigh re-check
  `20-reconciliation.md` recommends is posted on the PR before the owner merges; `validate -Profile docs` receipt;
  `slice-pr` opened. The owner lands.
- Every open item of BORROW-CLOSEOUT-002 (spec rows, census rows, the coordinator handoff queue, the open rows on
  every branch, the reviews' P3s, C12, C78 phase 3, the viewed-storage unification) appears in the sprint's
  absorption ledger as a task, merged into a task, or dropped with a recorded reason (CO-R56).

## What this slice does not change

`language/*.md`, `std/*.md` (tier C; the sprint's CONTRACT member lands them), `status/*.json` (the ledger
downgrade of `lang.borrow-core` is a sprint task), `tests/` and `src/` (every pin and probe named here is a sprint
task), and the census-pinned `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md`.
