# BORROW-FINAL-PLAN-001: Final Borrow Checker plan (audit, review consolidation, ratification)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (declared; language-semantics programme design) |
| Depends on | none to draft; the plan it lands depends on PERF-PARALLEL-001 landing |
| Unblocks | [BORROW-BASELINE-001](BORROW-BASELINE-001.md), Sprint 1 of the [Final Borrow Checker plan](../borrow-final-plan.md) |
| Decisions | FN1–FN7 (ratified by the owner, 13 October 2026; FN3 stage 2 ratifies named classes later, in Sprint 4) |
| Profile | docs |
| Status | accepted (owner instruction, 13 October 2026: consolidate the reviews, fix the plan, ratify it and cement it on `origin/main`) |

## Goal

Land an evidence-backed, ratified plan that makes the borrow checker production
ready. The plan runs right after the compiler performance programme and before
the Std rewrite, which builds on the qualified checker. The plan consists of:
- an audit;
- an adversarial Claims Register;
- a disposition matrix;
- five sprint specs;
- the roadmap order;
- decisions.

This slice changes no compiler, Std or language behaviour.

## Why now

The owner directed finishing the borrow checker properly before the Std rewrite,
starting right after compiler performance Sprint 5 (PERF-PARALLEL-001).

**Audit baseline.** The audit ran on `origin/main` `2d5e2a3b` (PERF-IDENTITY-001
landed, PR77). PERF-PARALLEL-001 had not landed, so every audit number carries
that commit, and Sprint 1 re-measures on the post-performance tree.

**History.** Muse Wonder drafted the proposal: 16 landings, FN1–FN7 proposed, PR
79 at `052b3e1d`. The Claude cross-model review, GPT Astra's review and Codex's
comments on PR 79 were then consolidated into this accepted revision, with the
plan compressed to five sprints. The plan's §9 maps every finding to its
resolution.

## Scope

1. The plan: [borrow-final-plan.md](../borrow-final-plan.md).
2. The audit assessment, the Claims Register and the retained probes, in
   [assessments/borrow-final-plan-001](../assessments/borrow-final-plan-001/README.md).
   The probes are runnable and were re-executed on 13 October 2026.
3. Five sprint specs:
   - [BORROW-BASELINE-001](BORROW-BASELINE-001.md);
   - [BORROW-CORE-001](BORROW-CORE-001.md);
   - [BORROW-WITNESS-001](BORROW-WITNESS-001.md);
   - [BORROW-PRECISION-001](BORROW-PRECISION-001.md);
   - [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md).
4. Membership notes in the absorbed existing specs. The proposal's nine
   superseded spec drafts are deleted:
   - BORROW-SOLVER-HARDEN-001;
   - BORROW-DEAD-FACTS-001;
   - BORROW-EXITS-CLAIMS-001;
   - BORROW-BA11-TRANSFER-001;
   - BORROW-BOUNDARY-GATE-001;
   - BORROW-BOUNDARY-JOIN-001;
   - BORROW-DIAG-WITNESS-001;
   - BORROW-VERIFY-PARITY-001;
   - BORROW-FINAL-QUALIFICATION-001.

   Their content now lives in the five sprint specs.
5. The roadmap delivery order and lane tables, and decisions FN1–FN7.

## Out of scope

- Any solver, Std or language implementation.
- The Std rewrite.
- Lane C's head and `status/project-state.json` `nextGoal`. A docs-profile
  slice cannot change status files; Sprint 1 task T1.9 moves both.

## Acceptance

- Every material thesis has a Claims Register verdict. No sprint rests on a
  REFUTED claim. UNRESOLVED claims drive only measurement or research tasks.
- Every prior borrow item and every borrow or ownership bug stub in lane C has
  exactly one disposition, with evidence.
- Every sprint spec carries:
  - its owners and members;
  - tasks with WHERE, WHAT and DONE WHEN;
  - acceptance, tests and metrics gates;
  - a review plan;
  - split criteria.
- Every review finding (Muse reviewers, Claude, Astra, Codex) has a recorded
  resolution (plan §9).
- `pwsh ./tools/buk.ps1 check` passes; the docs-profile S3 receipt and the
  Tier-C review report are recorded under `.buk/`.

## Tests

Docs only. `check` (truth, links, format, build, architecture, locks, diff) and
`validate -Profile docs` are the gates. No code or corpus changes.

## Std use

None.

## Adoption list

None.

## Documents and ledgers to update

- `roadmap/roadmap.md`;
- `roadmap/slices/README.md`;
- `CONTEXT.md`;
- `development/decision-log.md` (FN1–FN7, plus the BA13 status correction the
  audit evidenced);
- the member specs' plan notes, dependency and status fields.

No capability state changes: designed work is not promoted.

## Flagship use

None in this slice. The sprints name their own dogfood evidence.
