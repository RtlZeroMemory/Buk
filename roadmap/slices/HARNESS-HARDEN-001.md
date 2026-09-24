# HARNESS-HARDEN-001: close the harness review residuals

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | none |
| Unblocks | stronger publication gates before lanes scale up |
| Decisions | W1, W2 |
| Profile | foundation |
| Status | queued |

## Goal

Close the four minor residuals the 2026-09-24 harness review deferred.

## Scope

1. **Ignored shared build inputs.** `Get-BuildProjectGraph` now refuses ignored
   explicit MSBuild items, but `Get-SharedBuildInputs`/`Get-BuildInputFacts` still
   admit an ignored `Directory.Build.props`, `Directory.Packages.props`,
   `packages.lock.json`, `global.json` or `NuGet.Config`. Require every existing
   shared or restore input to be in `Get-ProspectiveTrackedFiles`. Regression: an
   ignored `src/Directory.Build.props` is refused.
2. **Ledger that is a test input.** `status/compiler-primitives.json` is read by
   `CompilerPrimitiveInventoryTests`. Add it to `Assert-ProfileCoversChanges`, so
   a change to it needs a profile that builds and tests. Regression included.
3. **Tier self-certification.** A candidate that edits `Get-ReviewTier` is judged
   by the edited function. Also evaluate the base commit's tier patterns and take
   the maximum (the same way `Assert-NoStrictNumericDowngrade` reads base
   profiles). Add a positive detection fixture for the duplicate-function guard.
4. **Linux lane copies.** Create the `.buk/linux-lane/<guid>` copy inside the
   `try` in `Invoke-LinuxLane`, and add `.buk/linux-lane` to `clean` targets.

## Acceptance

- Each item has a regression that fails on the current code.
- `harness-test` passes; `truth` passes.

## Documents and ledgers to update

`development/validation-policy.md` (shared-input rule, primitives ledger),
`development/slice-review-policy.md` (tier computed against the base as well).
