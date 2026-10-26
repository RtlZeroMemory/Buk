# BORROW-FINISH-PLAN-001: the borrow audit of October 2026, the serial plan to finish the borrow checker, and the harness strictness fixes

| Field | Value |
| --- | --- |
| Lane | C (documents) + H (harness code in `tools/`, census/golden test code in `tests/`) |
| Minimum review tier | C (harness gates in `tools/`, controlling policies in `development/`; computed by the harness — the coordinator floor is C regardless of the docs share) |
| Depends on | nothing to land; it records the state of origin/main `3cf422e1c`, the integration branch `c02c84907` and the member branches of BORROW-CLOSEOUT-002 on 25 October 2026 |
| Decisions | FOUNDATION-1..FOUNDATION-9 and CONTRACT-1..CONTRACT-6 (decision log; owner decisions recorded 2026-10-26); the CO-R import (decision log, same section) |
| Status | audit delivered by the Fable 5.1 session of 25 October 2026; amended 2026-10-26 by the Muse re-verification (serial execution FOUNDATION-9, Std gate at qualification T, fail-closed CONTRACT-4/6, replication gate L-0, harness strictness fixes below); lands solo through `validate` (building profile) and `slice-pr`; the owner merges |

## Goal

Answer, with evidence, what Buk's borrow semantics are meant to be, where the checker stands, how it is tested and
why the tests find nothing first, and how it is developed and what bottlenecks it; deliver an executable,
serial plan that removes the causes of the recurring accepted-wrong-code class rather than its symptoms; and
land the harness strictness fixes the audit's process findings require, so the serial sprint runs on the fixed
harness from its first card.

## Deliverables

- The audit record [roadmap/assessments/borrow-audit-2026-10](../assessments/borrow-audit-2026-10/README.md): the
  seven workstream findings (semantics, architecture, fact ownership, defects, testing, process, operation
  catalog) with their executed probe results, the diagnosis, the target architecture, the test strategy, the
  process (serial, amended), the adversarial re-check reports and their reconciliation.
- The draft checker contract [compiler/borrow-contract.md](../../compiler/borrow-contract.md): fact vocabulary,
  body judgments, transfer rules per operation class, summary semantics, the soundness statement, the operation
  and type-property catalogs and the semantics-change checklist.
- The sprint [BORROW-FOUNDATION-001](BORROW-FOUNDATION-001.md) with its ten member specs and their 87 task
  cards in one total serial order (§4), the replication gate L-0, the staged landing of BORROW-CLOSEOUT-002,
  exit gates G1-G16 with qualification T (§6), agentic-unit costs (§10) and recorded owner decisions (§12).
- The decision rows, the imported CO-R rulings, the roadmap, lane-table and `CONTEXT.md` pointers.
- The harness strictness fixes (this slice, code + policy):
  - **P1-only review blocking:** `unresolvedConfirmedFindings` entries carry a severity; only P1 (or a legacy
    bare string, read as P1) blocks admission; P2/P3 are bound into the receipt record and land with a
    follow-up. Policy text in `development/slice-review-policy.md` and `development/validation-policy.md`.
  - **`review-init`:** the harness generates the `review.json` skeleton (identities, paths, tier, standards
    with current hashes, required lenses) and report stubs carrying an admission-rejected placeholder marker;
    reviewers fill identity, verdict and findings only.
  - **Run configuration:** the blame hang timeout is selection-proportional (full-suite runs get the long
    limit a borrow-matrix shard needs; filtered runs keep the tight one); documented suite times corrected to
    the measured 37-38 compute-minutes (`CLAUDE.md`, `CONTEXT.md`, `development/orchestration.md`); the
    `-Affected` refusal lists at most 20 wide paths plus a count.
  - **Census de-anchoring:** census schema v2 — `sourceFiles` carry path+status, not content hashes, and
    absent historical pins drop per-file hashes. Present pins and test-method cases stay content-bound:
    review showed no presence derivation identifies a test-method case's pinned input the way its file
    hash does, and the present pin packages are named by no `cases[]` entry. Case input hashes and
    evidence-anchor hashes stay: they bind executed evidence and are not bookkeeping.
  - **Work-count pins become ceilings:** `ContractScheduleTests` exact work charges become one coarse ceiling
    beside the relative properties that already exist there.
  - **`goldens` command:** recapture outside S3 (the S3 test step never mutates the candidate), changed
    goldens classified by file class — codegen/ABI rows reported for manual LLVM/objdiff review and never
    auto-applied; inference-text/work rows listed as apply candidates for the writer to accept.
  - **Process policy:** FOUNDATION-9's serial exemption recorded beside OR1 in
    `development/orchestration.md`; one-brief-plus-card and fresh-writer-per-card rules in
    `development/agent-workflow.md`.

## Residual harness cards (first in the serial queue, sprint §4)

- **H-1 Semantic golden classifier.** Promote the `classify-parity.py` diff/tag engine (without its
  ruling-specific table) into `tools/`, wire `ParityRender` text for every non-native row, and add the
  negative suite goldens lack today (a deliberate semantic change must classify B; an identity-only change
  must classify A). Acceptance: mutation tests green; `buk.ps1 goldens` uses it for inference-text rows.
  Size M. Tier C.
- **H-2 Work-count hash split.** `DenseParityTests` case hashes exclude `work=`/telemetry (verdicts,
  diagnostics and witnesses only); work is asserted as a bound. One classified golden re-capture. Size M.
  Tier A/C.
- **H-3 ExplainBorrow text structure.** The `.json` document stays byte-exact (it is the public explain
  document); the `.txt` rendering is asserted structurally (key lines), not as a full string. Size S. Tier A.

## Acceptance

- `pwsh ./tools/buk.ps1 check` passes; `pwsh ./tools/buk.ps1 harness-test` passes (including the new
  P1-only, `review-init` round-trip, blame-timeout and goldens-classification fixtures); the census ledger
  category passes on schema v2.
- Tier C review: three independent reviewers on distinct surfaces (plan/serial correctness; harness code and
  gates; census/goldens/evidence), none of them the audit's author family — this review is also the
  non-Fable re-check `20-reconciliation.md` required before merge. Findings consolidated; P1s fixed and
  rechecked by their reviewer.
- `validate` on a building profile (solo; `tools/` slices never ride the train) writes its receipt;
  `slice-pr` updates PR #86. The owner merges; this slice does not `land`.
- Every open item of BORROW-CLOSEOUT-002 (spec rows, census rows, the coordinator handoff queue, the open rows on
  every branch, the reviews' P3s, C12, C78 phase 3, the viewed-storage unification) appears in the sprint's
  absorption ledger as a task, merged into a task, or dropped with a recorded reason (CO-R56).
- The plan contains no wave execution, no integration branch for the borrow sprint, and no human-calendar
  estimates: costs are writer-runs, reviewer-runs and compute minutes.

## What this slice does not change

`language/*.md`, `std/*.md` (the sprint's CONTRACT member lands them), `src/` compiler code (every checker pin
and probe named here is a sprint card), `status/*.json` (LANDING L-0 scopes `lang.borrow-core` on executed
replication evidence; CONTRACT C-4 completes D-05), and the census-pinned `roadmap/borrow-final-plan.md` and
`roadmap/slices/BORROW-PRECISION-001.md`. `tests/` changes are limited to the census validator, the
work-count ceilings and their fixtures above.
