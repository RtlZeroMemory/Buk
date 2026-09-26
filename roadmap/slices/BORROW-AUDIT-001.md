# BORROW-AUDIT-001: audit of the borrow checker and of cross-layer semantic definitions

| Field | Value |
| --- | --- |
| Lane | C (analysis only; changes no code) |
| Minimum review tier | A (an assessment and slice specs) |
| Depends on | MEMORY-SAFETY-002 and RELATION-ANY-SOURCE-001 (landed) |
| Unblocks | BORROW-MATRIX-001, BORROW-SPLIT-001 and BORROW-OWNERS-001…, whose specs this slice writes; MEMORY-SAFETY-003, CALLABLE-IDENTITY-EL1-001 and RELATION-ANY-SOURCE-002 resume on the restructured checker |
| Decisions | BM1 (owner, 2026-09-26), greenfield one-owner rule, P1 |
| Profile | docs |
| Status | delivered for review (2026-09-26): assessment `roadmap/assessments/borrow-audit-2026-09.md` and the specs it names; the owner's second-model cross-check and one tier-A review follow |

## Goal

Stage 1 of the borrow-checker program (BM1). Produce one analysis, backed by
programs that were actually compiled and run, that the later stages act on.
It covers the borrow checker's rules, where each rule is implemented, how the
code should be split, how it should be tested, and where the binder, HIR and
MIR repeat semantic definitions.

## Why now

About eight of the ten memory-safety bugs of wave 3 had one shape: the rule was
specified, but one fact walker did not handle one source form. Examples are
index subexpressions in a Change argument, a List mutator through a `change`
parameter, two borrows created in one call's arguments, pattern bindings
outliving their scope, a closure capture across a loop, and a view outliving
its block. One was a real rule gap (MS-C1).

The rules are implemented more than once. Binder summaries and checks
(`BodyBinding`, `FunctionSummaries`, `BoundFlow`, `ClosureBinding`,
`HirRelations`) and the MIR solver and verifiers (`MirBorrow`,
`MirRelationInference`, `MirFlowVerification`, `MirFacts`,
`BoundaryRelations`) come to about 30k lines. Where the copies disagree, the
result is an internal error; where both miss a form, it is wrong code.
`BodyBinding.prepareDefinition` is a single function of about 10,400 lines, and four
`MirBorrow` functions are about 600–1,000 lines long (measured on `076f5c1b`). The same drift appears outside
borrows: the Copy predicate has one core
(`OwnershipObligations.isDispositionCopy`), but at least five layers assemble
its inputs separately. 147 call sites in 14 files pass an empty proven-bounds
set, which is the shape of the HIR054 bug (COPY-BOUND-VIEW-READ-001).

## Deliverables

One assessment, `roadmap/assessments/borrow-audit-2026-09.md`, plus specs.

- **D1. The rule table.** The borrow calculus as a finite table. Each rule
  carries a stable ID, its normative owner, every place that implements it,
  the tests that cover it, and a status: implemented, partial, missing,
  contradicted, or implemented twice. Rule gaps become `proposed` decisions
  with a recommended default.
- **D2. The producer/consumer map.** For every borrow fact, who produces and
  who consumes it. Mark duplicate producers and cross-layer disagreements.
  Classify each fail-open catch-all in a fact producer as safe or suspect.
- **D3. The split plan.** Target modules with one responsibility each, a
  justified function-size ceiling, and mechanical steps, each verifiable by
  identical verdicts. It also says which binder checks move to MIR, and fits
  in the top compile-time fix: build `verifyBoundaryExports`' maps once.
- **D4. The test program.**
  - Matrix dimensions and cardinality, and a seeded generator.
  - Oracles: the expected verdict from D1; an exit-code model for accepted
    programs, where accepted but exiting wrong means a soundness bug; and
    metamorphic equivalences between let, temporary, block, closure,
    generic, function-split and `.bki` spellings.
  - A fuzzing layer, and a measured cost budget: check-only verdict cases,
    the full set nightly, a deterministic sample in S3.
  - Coverage of today's tests against D1.
- **D5. The hole list.** Each suspected bug with a minimal program that was
  actually run, the observed and expected result, a severity (P1 wrong code,
  P2 internal error, P3 false rejection or misleading diagnostic) and a
  suspected owner.
- **D6. Follow-up specs.** BORROW-MATRIX-001, BORROW-SPLIT-001 and
  BORROW-OWNERS-001…, plus bug specs for unowned P1 and P2 holes, with a
  proposed order that folds in the queued borrow slices.
- **D7. A duplication census beyond borrows.** Semantic predicates and fact
  definitions that several layers use: Copy, MoveOnly, MustDrop and
  obligations; place overlap; substitution and normalization; relation and
  effect summaries; cleanup requirements. Classify each as one shared
  definition, a shared core with separately assembled inputs, or an
  independent reimplementation.
  - Keep deliberate independent checking (the HIR and MIR verifiers, capsule
    re-verification at a `.bki` boundary) apart from drift. Those checkers
    should share definitions, not algorithms.
  - Propose a "one definition, many checkers" consolidation ranked by
    soundness risk, and an architecture-test gate against new local copies.

- **D8. The execution plan.** This is what the next coordinator launches
  without further analysis.
  - Waves in order, with the slices that can run in parallel (listing the
    files each touches), those that must run alone, and suggested bundles.
  - Per slice: its goal, the rules and holes it closes, its files and
    dependencies, its RT1 tier, a size estimate, its done criterion, and the
    gate it adds.
  - Where the queued P1 fixes and the performance slice fit.
  - Measurable exit criteria for the program, and when the paused borrow
    features resume.
  - The owner decisions needed before wave 1, with recommended defaults.

## Acceptance

- Every D5 entry was run. No claim rests only on reading code, and each entry
  says which it is.
- D1 names an owner and a status for every rule, and D6's specs follow the
  repository's spec format and pass `truth`.
- A second model family cross-checks D1, D5 and D7 before the review (the
  owner runs it). One tier-A review, clear.
- No file under `src/`, `lib/`, `tests/` or `tools/` changes.
