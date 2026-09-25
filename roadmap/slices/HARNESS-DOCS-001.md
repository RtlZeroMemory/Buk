# HARNESS-DOCS-001: a `docs` validation path for documentation-only slices

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`, the profiles and the validation policy) |
| Depends on | HARNESS-HARDEN-001 (landed) |
| Unblocks | WAVE2-DECISIONS-001 and every later documentation-only slice |
| Decisions | HD1; W1, W2, HF3–HF5 |
| Profile | foundation |
| Status | landed |

## Goal

A documentation-only candidate validates with `validate -Profile docs`, which
runs only `truth` and `diff-check`, takes no S3 slot and still lands through
`land`/`land -Rebase` with a receipt. The owner ruled on 25 September 2026 that
documentation-only slices need neither S3 nor heavy checks.

## Why now

Every documentation slice currently runs `foundation`: doctor and the full
harness self-test on top of truth. The wave-2 decision records
(WAVE2-DECISIONS-001) and later docs slices wait on a path that costs seconds.
This slice is itself a `tools/` change, so it takes the tier-C route and a
`foundation` S3 one last time.

## Scope

1. **Profile.** `docs` in `development/agent-workflow-profiles.json` with
   exactly `truth` and `diff-check`. It has no building step, so it takes no
   S3 slot (the slot stays reserved for `release-build`, `tests` and
   `linux-native`).
2. **Eligible list.** A fenced `buk-docs-paths` block in
   `development/validation-policy.md`, in the `buk-inert-paths` format
   (`+`/`-` anchored, case-sensitive .NET regular expressions), parsed by the
   same parser (`ConvertFrom-PathRuleBlock`) and read from the candidate base
   on `origin/main` (`Get-PublishedPathRules`), so a candidate's own edit takes
   effect only after it lands. `truth` rejects a missing, duplicated or
   malformed block.
3. **Floor.** `Test-DocsPath` admits only `.md` paths, never
   `development/validation-policy.md`, and nothing under `status/`, `tools/`,
   `src/`, `tests/`, `lib/`, `dogfood/`, `.claude/` or `.agents/` (compared
   ignoring case), whatever the list says.
4. **Gate.** `Assert-ProfileCoversChanges` derives what a profile may validate
   from its steps: a profile with neither `release-build`+`tests` nor
   `harness-self-test` may validate only docs-eligible paths under the list at
   the candidate base. `validate` (`Invoke-Profile`), `land`, `land -Rebase`
   and `publish` (`Assert-PublishableReceipt`) all run it. Renames and
   deletions count at both paths (`Get-ChangedPaths` uses `--no-renames`).
5. **Receipt and rebase.** A `docs` receipt is an ordinary receipt. Under
   `land -Rebase` the review carries over by patch identity as before; the
   evidence steps are exactly the cheap rerun steps, so `truth` and
   `diff-check` rerun on the rebased tree (inert upstream), or the whole
   profile reruns (any other upstream, which includes a change of the list).
   Either way the receipt is re-admitted against the rebased base, which
   re-checks eligibility against the list published there.
6. **Truth owns what docs edits can break.** The agent-guide check
   (`Get-AgentDefinitionErrors`: no machine path or retired helper in
   `CONTEXT.md`, `AGENTS.md`, `CLAUDE.md`, `.claude/`, `.agents/`) moves from
   the harness self-test into `truth`, because `CONTEXT.md` and `AGENTS.md`
   are docs-eligible and `truth` is the only gate the `docs` profile runs.
   The guides are enumerated from Git (tracked or unignored), so an ignored
   Claude Code worktree under `.claude/worktrees/` is never read.

## Out of scope

- Review tiers and lenses: unchanged. Documents under `language/` and `std/`
  stay tier C; the rest is tier A.
- The merge train (HARNESS-TRAIN-001) and parser-checked documentation
  (DOC-LINT-001). When DOC-LINT-001 makes a document a test input, it removes
  that document from the list in the same slice.

## Design notes and known code sites

- Readers of Markdown found by searching `tests/`, `src/` and `tools/` for
  `.md` names and directory enumerations: no test or compiler code reads a
  document (compiler comments cite `compiler/diagnostics.md`,
  `compiler/services-tooling.md` and `language/borrowing.md` only as prose).
  The harness reads `roadmap/roadmap.md` and `CONTEXT.md` (truth lane tables),
  `development/validation-policy.md` (both path lists; excluded by the floor),
  the three code standards (hashed by review attestations; excluded by the
  list), `.claude/` and `.agents/` (floor), `development/agent-workflow.md`
  and `validation-policy.md` as review-lens triggers only, and the slice spec
  heading for `slice-pr` (not a gate). `tests/corpus/README.md` and the
  `dogfood/` and `lib/` READMEs sit under floor directories. The harness
  self-test `Test-TruthDetection` mutates copies of the live roadmap and
  `CONTEXT.md` lane tables (lanes F and H); a docs candidate cannot change the
  lanes, because `truth` ties them to `status/project-state.json` `nextGoal`,
  which is not eligible.
- Path-list excludes compare ignoring case (`Test-PathRules`, both lists), so
  a case variant of an excluded standard, which a case-insensitive checkout
  would write over the hashed file, stays excluded.
- `tools/harness-state.ps1`: `ConvertFrom-PathRuleBlock`,
  `Get-PublishedPathRules`, `Test-PathRules`, `Test-DocsPath`,
  `Assert-ProfileCoversChanges`, `Test-DocsProfileFixture`.
- `tools/buk.ps1`: `Get-TruthErrors` (both blocks), `Invoke-Truth` (agent
  guides), `Invoke-Profile`, `Test-TruthDetection`, `Test-AgentDefinitions`.

## Acceptance

- `validate -Profile docs` over a docs-only candidate runs `truth` and
  `diff-check` only, without the S3 slot, and writes a `docs` receipt that
  `land` accepts.
- `validate`, `land` and `publish` refuse `docs` when any changed path is
  compiler source, a harness script, a status ledger, a hashed code standard,
  the validation policy, agent configuration, a floor directory's Markdown or
  one side of a rename out of a floor directory.
- The candidate's own edit of the list does not widen its eligibility.
- A stale `docs` receipt is refused by `land`; `land -Rebase` reruns `truth`
  and `diff-check` on the rebased tree and lands; an upstream list change that
  drops a slice path refuses the rebased landing.
- `truth` rejects a missing, duplicated or malformed `buk-docs-paths` block.

## Tests

Harness self-tests (`pwsh ./tools/buk.ps1 harness-test`):
`Test-DocsProfileFixture` (list, floor, block format, coverage including a
rename, validate/publish/land refusals, the self-widened list, a clean docs
validation without the slot, forged receipts, stale receipt, inert
`land -Rebase`, and the upstream list narrowing), plus three new
`Test-TruthDetection` cases for the docs block. No corpus or F# tests: the
change is harness-only.

## Documents and ledgers to update

`development/validation-policy.md` (docs profile section and list),
`development/agent-workflow.md`, `development/decision-log.md` (HD1),
`CONTEXT.md` (slice workflow), `.claude/skills/buk-slice/SKILL.md`,
`.claude/agents/buk-lane-writer.md`, the roadmap lane H row.

## Flagship use

None: harness-only.
