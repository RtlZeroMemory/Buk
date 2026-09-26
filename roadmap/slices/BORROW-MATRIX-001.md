# BORROW-MATRIX-001: generated borrow tests with verdict and exit-code oracles

| Field | Value |
| --- | --- |
| Lane | H (with C) |
| Minimum review tier | C (part 2 changes the S3 gate); part 1 is tests and measurement tooling |
| Depends on | BORROW-AUDIT-001; part 2 after REVIEW-TIERS-001 |
| Unblocks | BORROW-SPLIT-001 (its verdict snapshot), every later borrow slice (`slice:` runs) |
| Decisions | BM1, BA3, P1, DG1 |
| Profile | stdlib-core (part 1); the harness profile checks for part 2 |
| Status | queued |

## Goal

Buk's borrow rules are tested by a generated matrix, not only by hand-written
cases: a seeded generator, an expected verdict and exit code for every program,
metamorphic and source-free twins, a verdict snapshot for refactors, a nightly
run and a deterministic sample in S3.

## Why now

Stage 2 of BM1. The audit's prototype of this generator (287 programs) found
two queued P1 families in 26 cells and four new internal-error and
false-rejection shapes; the hand-written corpus had tested the same holes in
their straight-line shape only ([audit](../assessments/borrow-audit-2026-09.md), sections 6 and 7).

## Scope

- **Part 1.** `tools/generate-borrow-matrix.ps1`, a pure function of `-Seed` and
  `-Selection` (`pairs`, `triples`, `slice:<dim>=<value>`, `full`), over the
  dimensions of the audit's section 6.1 (creation, carrier, access, context,
  use, boundary). Each program carries its coordinates and its expected
  outcome from the model of section 6.3 (reject with the D1 row's diagnostic;
  accept with an exit code; either, for precision-dependent cells).
- A corpus-runner directive for generated cases that accepts one of a set of
  diagnostic IDs (`expect-verdict: reject SEM202|SEM125` or
  `expect-verdict: accept 42`), and a runner that emits the eight metamorphic
  rewrites and the source-free twin of each program and compares verdicts.
  Any internal error fails a case whatever its expectation.
- A verdict snapshot command: the IDs, positions, messages and related spans of
  the corpus and a matrix selection, plus `bukc explain borrow` on the
  memory-safety corpus, written to a file and compared (BORROW-SPLIT-001 step
  S0).
- A nightly selection (the C × K × W product with the other dimensions
  pairwise, the metamorphic rewrites and the source-free twins).
- **Part 2.** The S3 profile runs the pairwise set plus a 100-case slice chosen
  by the base commit (deterministic and reproducible), about 40 s wall at 12
  threads. The full product runs weekly or on demand.

## Out of scope

The grammar-aware mutator of the audit's section 6.4 (FUZZ-001 takes it). Fixing
any hole the matrix finds (each goes to its owning spec).

## Acceptance

- Two runs with one seed produce identical files; a changed seed changes them.
- On today's `origin/main`, the pairwise run reproduces at least H-01, H-04 and
  H-14 of the audit and no false P1 (every accepted program's exit code matches
  the model).
- The metamorphic runner flags H-05 (a `let` and an argument order change the
  verdict) and the source-free runner flags H-07.
- A new generated case needs no F# change; `test-affinity.json` has a narrowing
  rule for the runner.
- Part 2: S3 time grows by at most 60 s; the slice is reproducible from the
  base commit alone.

## Documents and ledgers to update

`tests/corpus/README.md` (the generated-case directive),
`development/validation-policy.md` (part 2), `development/test-affinity.json`,
`compiler/borrow-solver.md` "Test closure".

## Revised after the cross-check

From the [audit](../assessments/borrow-audit-2026-09.md), section 12.
- In the story this is lane T (part 1), a tool rather than a gate; part 2 (the
  S3 sample) comes with story 2, when the gates return.
- The verdict model covers a stated fragment (known places, authority,
  explicit uses, controlled evaluation); anything outside it is reported as
  unsupported by the oracle, not guessed.
- "Either" applies only to programs that are safe either way; it measures
  precision, never soundness.
- An expected exit code does not prove memory safety (H-08 read freed memory
  and still returned 42): native cases are defined accepted controls, exact
  resource effects and, where supported, instrumented failures.
- Each metamorphic rewrite states its preconditions: evaluation order, moves,
  temporary backing, cleanup, bounds and the published contract are
  preserved. A rewrite that changes a contract is not an equivalence.
- The pairwise selection covers all six dimensions, the boundary included.
- Added dimensions: several simultaneous carriers, an overwrite with another
  alias surviving, parent and child reborrows, failure during argument
  evaluation, cleanup and `defer` uses, generic bounds, the OD2b downgrade,
  empty versus unavailable summaries; numeric boundaries (empty and adjacent
  ranges, zero-length arrays, checked affine overflow).
- Mutation tests: a compiler change that suppresses one access or dependency
  must make the suite fail. Skipped combinations are reported with reasons,
  and every real failure is minimized into a permanent regression.
- The S3 sample keeps a fixed core of all known-hole regressions beside the
  rotating slice and records seed, generator revision, cases, compiler
  identity and results.
