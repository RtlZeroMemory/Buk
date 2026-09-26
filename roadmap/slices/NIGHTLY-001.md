# NIGHTLY-001: nightly verification job

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | retiring "qualification" slices (P6); LEDGER-GEN-001 inputs; MIGRATE-HEAP-001 (the parity gates use its performance infrastructure) |
| Decisions | P6, SB9, SB15 |
| Profile | foundation |
| Status | queued |

## Goal

Measurement, qualification and slow checks run automatically every night on the
latest `origin/main`, instead of as publication slices.

## Scope

- `pwsh ./tools/buk.ps1 nightly` runs, in a fresh worktree of `origin/main`:
  - full suite;
  - paranoid verification (after VERIFY-CONSOLIDATE-001);
  - the S18/S19 measurement corpus (`measure native` for baseline/O2);
  - the compile-time scaling corpus: `pwsh ./tools/buk.ps1 scale`
    (COMPILE-SCALE-001).
    - It writes `results.json` (`buk.compile-scale.v1`), plus
      `results.partial.json` after each round.
    - It records the compiler's SHA-256 and the repository commit.
    - Trend it on the budgets CB1–CB7 once the owner rules on them. Use a
      noise rule: the three-round spread reached 31% on the shared machine, so
      compare process CPU time or the minimum of N, not a 10% wall-clock
      delta.
    - The Rust cells need `cargo`; run with `-SkipRust` where it is absent.
  - the Linux Docker lane (`linux-test`);
  - fuzzing (after FUZZ-001);
  - `clean -Apply`.
- Scorecards (trends, not gates; SB9 and SB15):
  - legacy patterns in `lib/` (free helpers standing in for methods, exported
    externs outside the Sys ABI base, public fields on guard types, hand-written
    scalar conformances);
  - the compiler substrate budget: the number of compiler-owned identities in
    `status/compiler-primitives.json` and of special-case references to them in
    `src/`, expected to trend down;
  - numeric-policy session imports against the limit.
- Results go to `.buk/nightly/<date>/summary.json` plus a short Markdown
  summary. Regressions against the previous night are flagged: test failures,
  more than 10% compile-time regression on the corpus, more than 5% native
  runtime regression.
- Scheduling: a Windows Task Scheduler entry created by
  `buk.ps1 nightly -Install` (documented, opt-in), or the owner's scheduled Claude
  task. Do not add a second scheduler inside the harness.
- Optional: open a GitHub issue on regression with `gh issue create`, if the
  owner enables it.

## Acceptance

- One manual run produces the summary.
- An injected failing test is reported.
- A synthetic 20% slowdown (environment knob) is flagged.

## Documents and ledgers to update

`development/validation-policy.md` (qualification is nightly output),
`development/agent-workflow.md`.
