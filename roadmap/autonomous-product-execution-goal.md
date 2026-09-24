# Lane execution contract

**Owner authority, 24 September 2026.** This contract supersedes the
single-slice Luna/Sol/Astra dispatch contract, which is preserved in
[history/execution-contract-2026-09.md](history/execution-contract-2026-09.md).

## What runs

- Work is organized into the lanes of the [roadmap](roadmap.md#lanes): L1
  language surface, L2 types and data, S standard library, C compiler core, H
  harness/tests/tooling, F flagship.
- Each lane runs one slice at a time. Each slice has a spec in
  [slices/](slices/README.md).
- Lanes run in parallel. `origin/main` is the only integration point.
- Implementation sessions and reviews use Claude Code with Opus 5.5 at medium
  effort (decision W5). Independent lanes run as parallel agents, one writer per
  lane, each in its own `slice-start` worktree.

## Starting a lane

A coordinator (the owner, Astra, or a Claude session acting for the owner)
starts a lane by giving one session the lane name and its next slice ID. The
session follows the `buk-slice` skill (`.claude/skills/buk-slice/SKILL.md`):

1. `pwsh ./tools/buk.ps1 slice-start -Slice <ID>`: a dedicated worktree and a
   `slice/<id>` branch from `origin/main`.
2. Implement the full spec with corpus and focused tests.
3. Open a draft PR (`slice-pr`).
4. Run tiered reviews ([policy](../development/slice-review-policy.md)), then fix
   findings and get rechecks.
5. Run one S3 (`validate`), then `land`.
6. Report and stop, or continue with the lane's next slice if the coordinator
   authorized a multi-slice run.

## Rules

- **One writer per lane worktree.** Reviewers and research helpers are read-only.
- **Dependencies.** Cross-lane prerequisites are listed in the
  [roadmap](roadmap.md#lanes). A slice whose prerequisite has not landed does not
  start. Pick the next independent slice in the lane, or report.
- **Round cap (W4).** Split after two review rounds or twelve working hours. Land
  the clear part.
- **Decisions.** Open questions become `proposed` entries in the
  [decision log](../development/decision-log.md) with a default that
  auto-ratifies after 48 hours without objection. Independent work continues
  meanwhile.
- **Machine sharing.** One S3 or full suite at a time per machine. Focused tests
  may overlap.
- **Parked work.** Parked branches (DIST-001, formerly "D10"; COMPILER-PERF-001) are not resumed
  without an owner decision, except where a spec (REF-ASSEMBLY-001,
  TEST-PROJECT-SPLIT-001) salvages named parts.
- **Completion report.** A session reports:
  - the landed commit and PR URL;
  - the review tier, reviewers (models) and finding dispositions;
  - the tests added, and the receipt path;
  - follow-up specs, and the lane's next slice.

  A PR, a commit or a partial report is not completion; a verified land is.
