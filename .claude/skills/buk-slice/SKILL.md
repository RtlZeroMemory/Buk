---
name: buk-slice
description: Implement one Buk roadmap slice end to end - start its worktree, implement against the slice spec, test, get tiered reviews, validate (S3) and land on origin/main. Use when asked to implement, continue or land a slice such as SCALAR-001 or MODULES-001, or to "work on lane L1/L2/S/C/H/F".
---

# Buk slice lifecycle

A slice is one spec in `roadmap/slices/<ID>.md`. You are its only writer. Work
in its worktree, never in the main checkout.

## 1. Orient (5 minutes, no edits)

1. Run `pwsh ./tools/buk.ps1 context` and read `CONTEXT.md`.
2. Read `roadmap/slices/<ID>.md`: Depends on, Design notes, Acceptance.
3. If a dependency has not landed (`git log origin/main --oneline | grep <DEP>`),
   stop and report which lane it waits on.
4. Read the canonical owners the spec names (language/std/compiler docs) and the
   decision-log entries it cites.
5. If the spec has a **design gate**:
   - write the gate's options and your recommendation as a `proposed` entry in
     `development/decision-log.md` (48-hour default rule);
   - continue with the recommended option unless the gate touches irreversible
     public semantics. In that case, implement the independent parts first.

## 2. Start

```powershell
pwsh ./tools/buk.ps1 slice-start -SliceId <ID>
```

This creates `../Buk-worktrees/<id>` on branch `slice/<id>` from
`origin/main`. `cd` there, and run every later command from that worktree
with that worktree's own `pwsh ./tools/buk.ps1`. The harness refuses to run
from inside any other worktree (one root per invocation).

## 3. Implement (inner loop)

- Group coherent edits. Then:
  - `pwsh ./tools/buk.ps1 build` (reuses or rebuilds only changed projects;
    `build -Full` forces the locked restore and full rebuild);
  - `pwsh ./tools/buk.ps1 test -Affected`;
  - `pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~<Class>"`.
- Write corpus cases first for language and Std behavior (see the `buk-corpus`
  skill). They are the executable acceptance matrix.
- F# rules:
  - maintainer header on every new file;
  - add new files to the fsproj *and* `status/compiler-architecture.json`;
  - give a new test file a narrowing rule in `development/test-affinity.json`
    (`truth` refuses it otherwise);
  - FS1182 clean;
  - `pwsh ./tools/buk.ps1 format` before review, then `pwsh ./tools/buk.ps1 check`
    (truth and links, format -Check, build, architecture, tracked locks,
    diff --check).
- A Std source change changes the identity recorded in the tracked dogfood and
  fixture locks. Regenerate them with `pwsh ./tools/buk.ps1 locks -Apply` in
  the same slice.
- Greenfield: delete what you replace, and migrate every first-party use in the
  same slice.
- After two failures with the same symptom, stop editing. Dump the phase facts
  (`bukc emit hir|mir|llvm`, `bukc explain …`; see the `buk-debug` skill) and
  change your hypothesis.
- Commit in logical steps on `slice/<id>`. The message ends with the session's
  attribution line.

## 4. Evidence and docs

- Update the canonical documents listed in the spec (normative text only: no
  ticket IDs or dates in `language/`).
- Promote a capability `state` in `status/*.json` only with passing evidence
  tests.
- Update `CONTEXT.md` if the lane's next slice or a "rule that bites" changed.
- Mark the spec `Status: landed` in the reviewed candidate, before `validate`.
  `land` only fast-forwards `origin/main` to the validated commit; it creates no
  commit of its own, so the status must already be in the reviewed tree.

## 5. Review (tiered)

1. Run `pwsh ./tools/buk.ps1 context` to see the computed tier.
2. Freeze the candidate: commit, then run `pwsh ./tools/buk.ps1 identity`.
3. Follow the `buk-review` skill:
   - Tiers A/B: one final reviewer; no mandatory preliminary review.
   - Tier C: three reviewers on distinct attestation `surface` entries.
   - Run them in parallel as `buk-reviewer` subagents.
4. Consolidate the findings, fix the confirmed ones with regressions, and have
   the affected reviewers recheck.
5. Write `.buk/reviews/<id>/review.json` (schema in `development/slice-review-policy.md`).

## 6. Validate and land

```powershell
pwsh ./tools/buk.ps1 slice-pr                     # draft PR for visibility (optional but default)
pwsh ./tools/buk.ps1 grants                       # once per checkout/new graph: Std authority grants (-Manifest for dogfood)
pwsh ./tools/buk.ps1 validate -Profile stdlib-core -ReviewReport .buk/reviews/<id>/review.json
pwsh ./tools/buk.ps1 land -Rebase -Receipt <receipt path printed by validate>
```

- Run `validate` in the background; the `stdlib-core` profile takes about 20
  minutes.
- **Docs-only slices** use `validate -Profile docs`: it runs only `truth` and
  `diff-check`, takes no S3 slot and finishes in seconds. It is admitted only
  when every changed path is docs-eligible (the `buk-docs-paths` list in
  `development/validation-policy.md`, as published on `origin/main`: Markdown
  under `roadmap/`, `language/`, `std/`, `compiler/`, most of `development/`,
  plus `CONTEXT.md`, `README.md`, `AI.md`, `AGENTS.md`). `validate`, `land` and
  `publish` refuse it otherwise; use `foundation` or a building profile then.
  The review tier is unchanged (tier C under `language/` and `std/`).
- **Merge train.** When the coordinator runs a train instead of per-slice S3s,
  queue the reviewed slice with `train-enqueue -Profile <profile> -ReviewReport`
  `.buk/reviews/<id>/review.json` (it runs `check`, or truth and diff-check for
  a docs member) and do not move the branch until it lands (its remote copy may
  be absent or any earlier version); the train uses the review snapshot taken at
  enqueue, and `train-leave` takes it out. `train` stacks the queue with
  per-position patch-identity proofs, runs one full S3 and lands it; a red
  train moves neither main nor the queue (apart from members already ejected)
  and stays blocked until a member leaves or is fixed. Slices touching `tools/`, the profiles, the
  validation policy, the code standards or shared build definitions land solo.
- `validate` waits for the clone's S3 slot (one full suite at a time across all
  worktrees; `pwsh ./tools/buk.ps1 slot` shows the holder). The slot frees when
  its holder process exits. There is nothing to release by hand.
- `land -Rebase` absorbs an advanced `origin/main` itself:
  - **Review.** It carries over when upstream touched no slice path (patch
    identity).
  - **Evidence.** It carries over when every upstream path is inert (only
    truth, architecture and diff-check rerun). Otherwise the full profile
    reruns inside `land`, so run `land -Rebase` in the background too.
  - **Failures after the rebase.** If the continuation fails, the branch
    stays rebased. Fix the cause and rerun the same `land -Rebase -Receipt`
    to resume. The message names the pre-rebase commit.
  - **Refusals.** When upstream touched a slice path, or the rebase
    conflicts, the branch is left unchanged. Then rebase manually
    (`git rebase origin/main`), rerun affected tests, run `identity` again,
    have the reviewers issue new reports naming the new `treeIdentity`
    (delta-scoped reports are fine), write a new attestation and validate
    again. After such a manual rebase, update the branch's remote copy with
    `git push --force-with-lease`.
- Never force-push `main` or anyone else's branch.

## 7. Report

Report what landed (commit and PR URL), the tests added, the reviews (reviewer
models and findings), anything split into a follow-up spec, and the next slice
in the lane.
