# Risk-tiered slice reviews

**Owner direction, 24 September 2026 (decision W1).** Review depth follows risk.
The harness mode is `tiered` (`development/agent-workflow-profiles.json`).
It computes the minimum tier from the changed paths; a slice may declare a
higher tier but never a lower one. Historical `strict` (three reviewers for
every slice, S13–S20) and `deferred-combined` receipts remain valid history.

## Tiers

| Tier | When (computed from changed paths) | Required reviews |
| --- | --- | --- |
| **C** | Any path under `language/`, `std/`, `src/Buk.Semantics/Projection/`, `src/Buk.Semantics/Imports/`, `src/Buk.Codegen/`, `src/Buk.Backend.Llvm/`, `src/Buk.Mir/` borrow/relations/async/admission owners, `lib/Std.Sys.*`, `status/compiler-primitives.json`, `tools/harness-state.ps1`, `development/agent-workflow-profiles.json` | Three distinct reviewers on distinct surfaces |
| **B** | Everything that is neither A nor C (most compiler and Std changes, `tools/buk.ps1`) | One final reviewer **plus** a mid-slice adversarial pre-review (`preReview`) |
| **A** | Only Markdown outside `language/`/`std/`, `tests/`, `roadmap/`, capability/project/architecture ledgers, `.claude/`, `CONTEXT.md` | One reviewer |

The exact patterns live in `Get-ReviewTier` in `tools/harness-state.ps1`. That
function is the single owner. Change the patterns there and in this table
together.

The **pre-review** (tier B) happens once the slice's design and first vertical
path work, before the remaining breadth is built. It asks: "is this the right
owner, and which negative cases will break it?" Its report is recorded as
`preReview { reviewer, report }` in the final attestation. Finding problems
early is the point; do not run it at the end as a formality.

## What every reviewer checks

Every review entry includes the exact lenses `spec-alignment`,
`strategic-maintainability` and `test-adequacy`. They are individual obligations
and are never satisfied by another reviewer's coverage.

- **Spec alignment.**
  - Derive expected behavior from the canonical owners, the slice spec and the
    [decision log](decision-log.md), not from the implementation.
  - Reject ad-hoc shims, misplaced intrinsics, duplicated owners, weakened checks
    and unapproved semantic drift, even when tests pass.
  - Apply [specification alignment and strategic fixes](agent-workflow.md#specification-alignment-and-strategic-fixes).
- **Strategic maintainability.** The repair sits at the owning mechanism.
  Siblings sharing the owner are checked. Standards are applied. Maintainer
  headers match the behavior. No dead or parallel paths remain.
- **Test adequacy.**
  - Reconstruct the [required scenario matrix](testing-strategy.md#required-scenario-matrix)
    from the contract and look for missing boundary classes, invalid-state
    neighbors and interacting ownership/phase paths.
  - Check that a revert or a plausible broken invariant would fail the tests.
    Compile-only probes do not prove runtime or cleanup claims.

Collectively the reports cover `correctness` and `architecture`, plus
`buk-source-ergonomics` when Buk source, language documents or standards change,
and `harness` when `tools/` or the workflow/validation policies change.

Each report:
- names its reviewer (real model and agent), the candidate identity, its scope,
  the invariants checked and the commands run;
- gives each finding a location, impact, expected versus actual behavior, a
  reproduction or exact argument, the owner to fix and the missing regression;
- treats finding no defect as a valid result, but never counts an unperformed
  check as clearance.

Reviewers use the [review language policy](review-language-policy.md).

## Executable reviews

Reviewers may build and run focused tests and probe programs against the
frozen candidate (the writer is idle during review). They never edit tracked
files; scratch programs go under
`.buk/product-workers/<slice>/reviewers/<reviewer>/`. Every confirmed finding
must come with a failing test or reproduction the writer turns into a
regression. For Claude Code, use the `buk-reviewer` subagent
(`.claude/agents/buk-reviewer.md`) and the `buk-review` skill. Codex, Claude or
human reviewers are all valid; the report must name the real reviewer.

## Consolidation, repair and round limits

1. Preserve every original report. Consolidate findings into one ledger,
   deduplicate root causes, and verify each finding independently. Record it as
   confirmed, rejected-with-evidence, duplicate, or out-of-scope-with-rationale.
   Reviewer majority is not proof.
2. Fix confirmed defects at their owner. Behavioral fixes get a regression that
   fails before the fix, plus its negative neighbor.
3. The reviewer who owns a finding rechecks its repair. Reopen a whole surface
   only when its earlier analysis was invalidated.
4. **Round cap (W4).** A slice that is not clear after two review rounds, or
   after twelve working hours, is split. The clear part lands, and the rest gets
   a follow-up spec. Do not grind through twenty rounds.
5. Zero unresolved confirmed in-scope findings, the required clear reports for
   the tier, current standards hashes and complete collective lenses together
   permit the attestation and the terminal S3.

## Attestation format

`buk.review.v1` JSON, read by `Read-TieredReviewEvidence` in
`tools/harness-state.ps1`. The template is in the `buk-review` skill
(`.claude/skills/buk-review/SKILL.md`). Required fields:
- `tier`;
- the candidate identity triple;
- `paths` (the complete changed tree);
- `reviews[]` (reviewer, verdict `clear`, lenses, report path, standards with
  SHA-256);
- `preReview` for tier B;
- `unresolvedConfirmedFindings: []`;
- `evidenceClaims` for capability-state or evidence changes.
