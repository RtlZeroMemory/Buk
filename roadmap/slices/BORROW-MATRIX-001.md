# BORROW-MATRIX-001: generated borrow tests with verdict and exit-code oracles

| Field | Value |
| --- | --- |
| Lane | H (with C) |
| Minimum review tier | C (part 2 changes the S3 gate); part 1 is tests and measurement tooling |
| Depends on | BORROW-AUDIT-001; part 2 after REVIEW-TIERS-001 (waived: part 2 ran under BA7's sprint process, which suspends the tier floor) |
| Unblocks | BORROW-SPLIT-001 (its verdict snapshot), every later borrow slice (`slice:` runs) |
| Decisions | BM1, BA3, P1, DG1 |
| Profile | stdlib-core (part 1); the harness profile checks for part 2 |
| Status | done (parts 1 and 2, BORROW-STORY-001 slices T1 and T2; follow-ups BORROW-MATRIX-003, story 2 slice S5a) |

## Goal

Buk's borrow rules are tested by a generated matrix, not only by hand-written
cases: a seeded generator, an expected verdict and exit code for every program,
metamorphic and source-free twins, a verdict snapshot for refactors, broad
runs on demand and a deterministic sample in S3.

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
- A broad selection, run on demand (the C × K × W product with the other
  dimensions pairwise, the metamorphic rewrites and the source-free twins).
- **Part 2.** The S3 profile runs the pairwise set plus a 100-case slice chosen
  by the base commit (deterministic and reproducible), about 40 s wall at 12
  threads. The broad selection and the full product run on demand only: Buk has
  no scheduled or CI run (owner direction, 27 September 2026).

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
- Part 2: the sample takes about 2 to 3 minutes on the owner's machine (the
  coordinator's budget for slice T2, 27 September 2026, replacing the audit's
  estimate of 60 s of S3 growth; measured: about two minutes alone); the slice
  is reproducible from the base commit alone.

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

## Part 2 as built

Built as slice T2 (BORROW-MATRIX-002) of story 2, under BA7.
- The S3 sample is `BorrowMatrixSampleTests` in the full suite, so it runs in
  the `tests` step of every building profile, `stdlib-core` among them; no
  profile step was added. It holds the pairwise set of seed 1, `sample:100`
  (100 distinct programs of the full product, seeded by the base commit's first
  eight hexadecimal digits) and the fixed core of the store's programs with a
  `hole:` directive. `validate` and the train set `BUK_BORROW_MATRIX_BASE` to
  the candidate's base identity.
- The verdict check moved in-process for the gate: `borrow-matrix.ps1 plan`
  writes the cases, the test builds and runs them in-process, and
  `borrow-matrix.ps1 classify` classifies them and fails on an internal error,
  wrong code or a tool error. The runner stays the one owner of the case
  format, the oracle and the classes; the command-line route stays for `run`
  and `snapshot`.
- Measured: 417 cases in about 100 s with 8 in-process workers, about two
  minutes for the test alone (16 hardware threads). From the command line the
  pairwise set alone took two minutes, so the budget needs the in-process
  route; the growth inside a full suite was not measured separately (the
  sample adds about 14 minutes of thread time to the suite).
- The broad selection is `run -Selection triples -Twins`, on demand; there is
  no nightly or weekly run. The `nightly` selection name was removed. Part 1's
  `triples` selection placed no row (its cover over X, U and B tested each tail
  as a whole program); it now places 1,464.
- Not done here: the mutation tests of the cross-check (a compiler change that
  suppresses one access must fail the suite).

## Follow-ups as built (BORROW-MATRIX-003)

Built as slice S5a (BORROW-MATRIX-003) of story 2, under BA7.
- A case limit: each case's compile (grants, build and, for a snapshot, the
  explanation) must finish within `$CaseSeconds` of `tools/borrow-matrix.ps1`
  (360 s, passed to the in-process engine through plan.json; its derivation
  is in the README). A compile over it
  is an internal error, `timed out after N s`: the command line kills bukc's
  process tree by PID; in-process the engine abandons the compile's thread and
  judges the next case, so one hanging compile never holds the suite. After
  three timed-out compiles an engine (each command-line worker, or the
  in-process engine as a whole) builds no further case (tool errors that say
  why), so a compiler that hangs everywhere costs at most three limits.
- The fixed core also holds every hand-written regression: each stored
  program outside `audit/` (`m6/`, `m7/`, `m8/`, `t1/` and any directory added
  beside them), by path, with no tag to maintain. A case with a known failure
  outside the sprint carries a `known-failure: <class> <ID> <reason>` mark: it
  is reported, not gated, while it still fails that way, and turns the sample
  red (`stale-known-failure`) when it passes or fails differently.
- Measured on 2026-09-27 (8 in-process workers, 16 hardware threads, the
  machine loaded by other lanes): the regressions add 131 cases (548 in all)
  and 561 s of the sample's 2,716 s of compile thread time (21 %), about 80 s
  of the 378 s the in-process build took.

## Closed by

BORROW-STORY-001 slice T1 (`49c1e8b0`, the tool and the 518 audit programs) and slice T2 (`2d4edd82`, BORROW-MATRIX-002: the S3 sample, no nightly run). The per-case time limit and the regressions in the S3 sample landed as BORROW-MATRIX-003 (S5a, `1b855497`).
