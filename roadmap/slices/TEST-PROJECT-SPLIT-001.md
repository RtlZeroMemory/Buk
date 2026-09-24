# TEST-PROJECT-SPLIT-001: split `Buk.Tests` into domain test projects

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | B |
| Depends on | none (the corpus runner from the 2026-09-24 reconciliation stays in one project) |
| Unblocks | faster test-edit loops (about 20 s → about 5–7 s measured in a probe) |
| Decisions | P8 |
| Profile | foundation |
| Status | queued |

## Goal

Editing one test file no longer recompiles 68K lines of F# tests.

## Scope

- Split `tests/Buk.Tests` (68K lines) into 6–8 projects along the existing
  `Slice` traits (semantics, borrow, projection, native, runtime, std, harness,
  corpus). A shared `Buk.Tests.Support` project holds helpers.
- The harness builds independent test projects in one parallel MSBuild
  invocation. `test -Affected` maps paths to projects as well as filters.
- Reuse the COMPILER-PERF-001 probe results (split probe 21.1 s → 11.7 s) from
  `codex/compiler-perf-001`. Cherry-pick what applies instead of re-deriving it.

## Acceptance

- The same test inventory (count and names) before and after.
- The test-edit loop is measured before and after.
- The architecture ledger is updated.

## Documents and ledgers to update

`development/test-suite-mapping.md`, `development/testing-strategy.md`,
`status/compiler-architecture.json` (if test projects are listed).
