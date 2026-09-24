# LEDGER-GEN-001: generated capability ledgers

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (touches publication truth checks) |
| Depends on | none |
| Unblocks | parallel lanes without hot-file conflicts in `status/*.json` |
| Decisions | W3 |
| Profile | foundation |
| Status | queued |

## Goal

Capability evidence is attached to tests, and ledgers are generated from test
results. Today 19 of the last 25 commits hand-edited `status/`,
`project-state.json` carried a 14 KB prose `blockers` changelog, and
`evidenceClaims` are mapped by hand in attestations.

## Scope

- An F# attribute `[<Evidence("lang.floats")>]` (one or more per test) replaces
  hand-maintained evidence arrays. Evidence IDs are test-derived.
- `buk.ps1 ledger` regenerates the `evidence` arrays in
  `status/language-capabilities.json` / `stdlib-capabilities.json` from the
  latest full-suite TRX plus the attribute metadata, deterministically sorted.
- Capability `state` stays a reviewed, human-edited field. The harness checks
  that `validated`/`implemented` rows have at least one passing evidence test
  (replacing the attestation `evidenceClaims` mapping).
- `project-state.json` keeps only structured current fields. History is derived
  from git and receipts.
- Existing symbolic evidence IDs (for example `ADVCONC001.crossing`) map to their
  tests once during migration.

## Acceptance

- Regeneration is idempotent.
- A state promotion without passing evidence is rejected.
- Two lanes adding evidence to different capabilities merge without conflicts:
  generated ordering is stable and regeneration happens at land time.

## Documents and ledgers to update

`development/agent-workflow.md`, `development/validation-policy.md`,
`tools/harness-state.ps1` truth evidence.
