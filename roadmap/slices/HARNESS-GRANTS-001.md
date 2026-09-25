# HARNESS-GRANTS-001: fail-closed gates (`grants` and test-affinity coverage)

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | HARNESS-TRAIN-001 (landed); MEMORY-SAFETY-001 (MS1: the next wave starts after it lands) |
| Unblocks | trustworthy authority setup for dogfood programs and the flagship's build-time measurements; LINUX-LANE-001 (the container's grants route) |
| Decisions | HF1–HF6 context; new decisions get the next free IDs |
| Profile | foundation |
| Status | queued |

## Goal

`pwsh ./tools/buk.ps1 grants` and `grants -Manifest <buk.toml>` report PASS
only when the build graph they check really needs no further grant. Any other
outcome fails and names the underlying diagnostic or failure.

## Repro (found by IMPORT-ONCE-001, origin/main 5cb0635 and a36f673, Windows host)

1. `pwsh ./tools/buk.ps1 grants -Manifest dogfood/bsum/buk.toml` prints the
   `bukc facts check` diagnostics document to stdout. The document contains
   one error, `SEM010` "unknown type 'ConsoleError'" (`src/main.buk`, range
   start 658, length 12, stage `binding`). The command then prints
   `PASS grants: dogfood/bsum/buk.toml needs no further grant after 0 grant pass(es)`.
2. No grant was issued. `bukc build dogfood/bsum/buk.toml --out <dir>` then
   fails with `PRJ032 package 'Buk.Std.Kernel' requires a resolved-authority grant for this build graph; run: bukc authority grant <repo>\dogfood\bsum\buk.toml Buk.Std.Kernel Buk.Std.Sys.Arguments Buk.Std.Sys.Console Buk.Std.Sys.Environment Buk.Std.Sys.Files Buk.Std.Sys.Process Buk.Std.Sys.Time`.
   It also notes that no grant exists at `dogfood\bsum\.buk\resolved-authority.x86_64-pc-windows-msvc.grant.json`.
   Running that command by hand fixes the build.

## Cause

`Get-PendingGrants` in `tools/buk.ps1` (the `-Manifest` branch) parses
diagnostics only when `bukc facts check` exits non-zero. `facts check` exits 0
here even though it reports an error-severity diagnostic. The facts half of the
defect is FACTS-MODULES-001; `facts check` exiting 0 on an error diagnostic
belongs to it too. The harness then sees no PRJ032, treats the run as
satisfied and prints PASS. `facts check` also never reaches the authority step
for a program whose check fails earlier, so it cannot find a missing build
grant at all. The numeric-policy branch (`grants` without `-Manifest`) already
fails closed: a missing report throws, and a non-compliant report that names no
grant goes to `remaining` and fails. It keeps that behavior and gains hostile
self-tests.

## Scope

- Derive the pending grants from the route whose authority the build actually
  checks: the build graph's PRJ032 diagnostics, not a `facts check` that may
  stop before authority. If the chosen route has a check-only mode, use it; do
  not add a compiler primitive for this.
- Fail closed on every outcome other than "no PRJ032 and no other diagnostic":
  an error diagnostic without PRJ032, a malformed or missing diagnostics
  document, a non-zero exit without a document, and a PRJ032 message without a
  parsable command. The failure names the first underlying diagnostic (ID,
  file, message).
- Keep the existing grant-command refusal rules (`ConvertTo-GrantArguments`).
- **Test-affinity coverage fails closed in every profile that can change
  `tests/`.** The check that every test file has a narrowing rule in
  `development/test-affinity.json` (`Test-TestAffinity`) runs only inside the
  harness self-test, so a `stdlib-core` slice can add an unmapped test file and
  land, and every later `foundation` S3 then fails. IMPORT-ONCE-001 did exactly
  that with `tests/Buk.Tests/ImportAdmissionTests.fs`; HARNESS-TRAIN-001 added
  the missing rule. Move the live coverage check into `truth` or `check` (and so
  into every profile that can change `tests/`), keeping its fixtures in the
  harness self-test.

## Acceptance (hostile harness self-tests with the compiler stubbed)

- A non-PRJ032 error diagnostic (as in the repro) fails `grants`, naming it,
  whatever the exit code.
- Malformed output (not JSON, JSON without `diagnostics`, truncated) fails.
- A new test file without an affinity rule makes `check` fail, and the
  `stdlib-core` profile fail, not only the harness self-test.
- A PRJ032 plus another diagnostic issues the grant, then fails on the rest.
- A zero-grant run that really is clean passes with "0 grant pass(es)".
- On the real tree: `grants -Manifest dogfood/bsum/buk.toml` either issues
  the bsum grants or fails naming the SEM010 until FACTS-MODULES-001 lands.

## Documents and ledgers to update

`development/validation-policy.md` (the grants section and the checks `truth`/
`check` own), `CONTEXT.md` (the grant rule that bites).
