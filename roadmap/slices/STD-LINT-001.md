# STD-LINT-001: mechanical Std gates

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (`tools/`, compiler command line) |
| Depends on | E0 of the [Std rewrite plan](../stdlib-rewrite-plan.md) (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001); nothing else. The idiom gate uses the canonical fixes that `bukc facts` reports |
| Unblocks | STD-CORE-001 M2 and every later slice of the [Std rewrite plan](../stdlib-rewrite-plan.md); enforcement of SB3, SB5, SB6, SB7 and SB15 without reviewer attention |
| Decisions | SB9, SB3, SB5, SB6, SB7, SB15, P6; SR3 (the lint starts as a ratchet); SR26; SR33 |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (readiness slice of the Std rewrite plan) |

## Goal

The architecture and API rules of the Std program are checked by the harness,
not only by reviewers.

## Scope

Every rule starts as a **ratchet** (SR3): the gate records each rule's existing
violations at landing in an exemption list keyed to the rewrite slice that
removes them (for example the 50 exported externs of the old Sys packages to
STD-PLATFORM-002). A new violation fails; an exemption can only be removed, and
the owning slice removes its entries. The package graph is checked against
the packages that exist, with the plan's target graph as the reference for
new packages.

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
   - the charter's API grammar as SR33 states it: the canonical verb where one
     applies, no aliases, and `Try*` only for a non-blocking variant of a
     blocking or suspending operation (the `TryFrom` protocol and existing
     iterator protocol names keep their spelling);
   - unsafe code only in the modules a manifest lists under `[unsafe] modules`,
     with counts per module (SR26);
   - no raw pointer or native handle in a safe exported signature (SR26);
   - a per-capsule size report for Std bundles (SB15). Each rewrite slice
     records the session-import trend against the limit (plan §13).
2. **`bukc fix` and the idiom gate (SB7):** a `bukc fix <buk.toml>` command
   applies the machine-applicable canonical fixes that `bukc facts` reports
   (with a report-only mode), and S3 fails when canonical-fix findings remain
   in `lib/` or `dogfood/`.
3. **API diff:** every slice PR shows the `.bki` diff of the Std public surface
   (`slice-pr` and `validate` print it; the receipt records its hash). The diff
   includes FFI boundary facts (extern signatures, error channels, the variadic
   flag), which `ProjectionApiDiff.semanticDiff` does not compare today.
4. **Export coverage:** every exported Std function is referenced by at least
   one test; the report lists the uncovered ones, and the gate starts as a
   ratchet (the uncovered count may not grow).

Parts 3 and 4 may land separately under W4.

## Out of scope

Doc code-block checking (DOC-LINT-001); doc-comment examples, which `bukc
test` runs as doc-tests (STD-CORE-001 M1); trend reports.

## Acceptance

- Each rule has a hostile fixture that the gate rejects and a clean fixture it
  admits.
- The gate passes on `lib/` at landing, with every existing violation in the
  ratchet's exemption lists and its owning slice named.
- Removing a violation without removing its exemption entry fails, so the
  lists cannot go stale.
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
