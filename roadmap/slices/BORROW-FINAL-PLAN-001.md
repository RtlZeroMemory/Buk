# BORROW-FINAL-PLAN-001: Final Borrow Checker programme proposal (no implementation)

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (declared; language-semantics programme design) |
| Depends on | none to draft; the programme it proposes depends on PERF-PARALLEL-001 landing |
| Unblocks | BORROW-BASELINE-001 and the Final Borrow Checker programme, after owner approval |
| Decisions | FN1–FN7 (proposed in this slice) |
| Profile | docs |
| Status | active (proposal; draft PR for owner review — landing is not authorised by this slice's brief) |

## Goal

Produce an evidence-backed, owner-reviewable programme — audit, adversarial
Claims Register, disposition matrix, Sprint specs, roadmap order and proposed
decisions — that, when later executed after the compiler performance
programme, makes the borrow checker production-ready. This slice changes no
compiler, Std or language behaviour.

## Why now

The owner directed finishing borrow-checker work properly before the Std
rewrite. Audit baseline: `origin/main` `2d5e2a3b` (PERF-IDENTITY-001
landed, PR77). PERF-PARALLEL-001 has **not** landed at drafting time, so all
audit numbers carry this commit and the programme's Sprint 0 re-measures on
the post-performance baseline.

## Scope

1. Programme plan: [borrow-final-plan.md](../borrow-final-plan.md).
2. Deep audit assessment and Claims Register:
   [assessments/borrow-final-plan-001](../assessments/borrow-final-plan-001/README.md).
3. Ten new Sprint specs (BORROW-BASELINE-001, BORROW-SOLVER-HARDEN-001, BORROW-BOUNDARY-GATE-001,
   BORROW-BA11-TRANSFER-001, BORROW-EXITS-CLAIMS-001,
   BORROW-BOUNDARY-JOIN-001, BORROW-DEAD-FACTS-001, BORROW-DIAG-WITNESS-001,
   BORROW-VERIFY-PARITY-001, BORROW-FINAL-QUALIFICATION-001) plus
   re-sequencing of existing slices (FIELD-STORE-LOAN-001,
   BORROW-PRECISION-SURVIVORS-001, REPLACE-RESULT-BACKING-001, DIAG-003,
   EXPLAIN-BORROW-QUERY-001, FUZZ-001).
4. Roadmap delivery order, lane and cross-lane updates; proposed decisions
   FN1–FN7.

## Out of scope

Any solver/Std/language implementation; retiring any slice by fiat
(retirements are proposed decisions); landing this proposal (owner review
first); the Std rewrite.

## Design notes and known code sites

The audit and skeptic evidence behind every Sprint is in the assessment; each
Sprint spec cites Claims Register IDs and current code sites. Method: eleven
Phase-1 audit surfaces at `2d5e2a3b`, then six independent skeptic roles with
executed probes (raw solver probes via `dotnet fsi`, corpus batches, `bukc`
diagnostic-repair probes). One audit file (S4, boundary inference) was
truncated mid-sentence; its material claims used here were re-verified from
code by skeptics (K3/K4), and the gap is recorded as unresolved.

## Acceptance

- Every material thesis has a Claims Register verdict; no Sprint rests on a
  REFUTED claim; UNRESOLVED claims drive only baseline/research tasks.
- Every prior borrow item has exactly one disposition with evidence.
- Every Sprint spec is independently landable and carries owners, acceptance,
  tests, metrics gates, review plan and split criteria.
- `pwsh ./tools/buk.ps1 check` passes in this worktree (executed; the
  final run, its tree identity and the PR number are recorded in the draft
  PR body, since they cannot be recorded in the tree they describe); the
  draft PR is opened with `slice-pr` and explicitly not landed.

## Tests

Docs-only: `check` (truth/links/format/build/architecture/locks/diff) is the
gate. No code or corpus changes.

## Std use

None (proposal only).

## Adoption list

None.

## Documents and ledgers to update

This slice itself updates `roadmap/roadmap.md`, `roadmap/slices/README.md`,
`development/decision-log.md` (proposed rows only) and cross-link notes in
absorbed specs. No capability state changes: designed work is not promoted.

## Flagship use

None in this slice; Sprints name their own flagship/dogfood evidence.
