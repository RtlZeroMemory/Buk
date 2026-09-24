# NIGHTLY-001: nightly verification job

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | retiring "qualification" slices (P6); LEDGER-GEN-001 inputs |
| Decisions | P6 |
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
  - the Linux Docker lane (`linux-test`);
  - fuzzing (after FUZZ-001);
  - `clean -Apply`.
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
