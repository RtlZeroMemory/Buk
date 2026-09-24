# STD-LINT-001: mechanical Std gates

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (`tools/`, compiler command line) |
| Depends on | none; the idiom gate uses the canonical fixes that `bukc facts` reports |
| Unblocks | enforcement of SB3, SB5, SB6, SB7 and SB15 without reviewer attention |
| Decisions | SB9, SB3, SB5, SB6, SB7, SB15, P6 |
| Profile | stdlib-core |
| Status | queued |

## Goal

The architecture and API rules of the Std program are checked by the harness,
not only by reviewers.

## Scope

1. **Std lint** (a harness step, and part of S3 for paths under `lib/`):
   - the package chain of [package architecture](../../std/package-architecture.md)
     (tiers, acyclicity, declared dependencies);
   - no exported `extern` outside the Sys ABI base packages;
   - no public fields on guard or resource types (`@must_drop` or
     `@move_only` owners in the Platform tier and Runtime);
   - generated-file freshness (`Std.Kernel.Scalars`, SB5), run inside `truth`
     as SB5 states;
   - doc comments on exports, phased in per package with a recorded list of
     packages still exempt;
   - the charter's API grammar (canonical verbs, no Try twins, no aliases);
   - a per-capsule size report for Std bundles (SB15). The session-import
     trend against the limit is NIGHTLY-001's.
2. **`bukc fix` and the idiom gate (SB7):** a `bukc fix <buk.toml>` command
   applies the machine-applicable canonical fixes that `bukc facts` reports
   (with a report-only mode), and S3 fails when canonical-fix findings remain
   in `lib/` or `dogfood/`.
3. **API diff:** every slice PR shows the `.bki` diff of the Std public surface
   (`slice-pr` and `validate` print it; the receipt records its hash).
4. **Export coverage:** every exported Std function is referenced by at least
   one test; the report lists the uncovered ones, and the gate starts as a
   ratchet (the uncovered count may not grow).

Parts 3 and 4 may land separately under W4.

## Out of scope

Doc code-block checking (DOC-LINT-001); nightly trends (NIGHTLY-001).

## Acceptance

- Each rule has a hostile fixture that the gate rejects and a clean fixture it
  admits.
- The gate passes on `lib/` at landing, with any phased exemptions listed.
- The API diff of a slice that changes no Std export is empty.

## Tests

Harness self-tests with fixtures for each rule.

## Std use

Enforces the Std rules; fixes any violation in `lib/` found at landing, or
lists it as a phased exemption with its owning slice.

## Adoption list

None.

## Documents and ledgers to update

`development/validation-policy.md`, `development/agent-workflow.md`,
`std/package-architecture.md` (mechanical checks), `tools/` help text.

## Flagship use

The idiom gate covers `dogfood/`.
