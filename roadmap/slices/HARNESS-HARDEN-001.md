# HARNESS-HARDEN-001: close the harness review residuals

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | HARNESS-FLOW-001 |
| Unblocks | stronger publication gates before lanes scale up; HARNESS-TRAIN-001 |
| Decisions | W1, W2, HF1–HF6, HH1–HH4 |
| Profile | stdlib-core |
| Status | landed |

## Goal

Close the residuals that the 2026-09-24 harness review and HARNESS-FLOW-001
deferred, and the harness gaps that wave 1 exposed.

## Scope

1. **Ignored shared build inputs.**
   - `Get-BuildProjectGraph` already refuses ignored explicit MSBuild items.
     `Get-SharedBuildInputs`/`Get-BuildInputFacts` still admit an ignored
     `Directory.Build.props`, `Directory.Packages.props`,
     `packages.lock.json`, `global.json` or `NuGet.Config`.
   - Require every existing shared or restore input to be in
     `Get-ProspectiveTrackedFiles`.
   - Regression: an ignored `src/Directory.Build.props` is refused.
   - MSBuild's automatic imports (`<project>.user`, and
     `obj/<project>.*.props|targets` other than NuGet's generated pair) are
     refused. A `NuGet.Config` on a project's ancestor chain is a restore
     input.
2. **Ledger that is a test input.** `status/compiler-primitives.json` is read by
   `CompilerPrimitiveInventoryTests`.
   - Add it to `Assert-ProfileCoversChanges`, so that a change to it needs a
     profile that builds and tests.
   - A regression is included.
3. **Tier self-certification.** A candidate that edits `Get-ReviewTier` is
   judged by the edited function.
   - Also evaluate the base commit's `Get-ReviewTier` and take the maximum,
     the same way `Assert-NoStrictNumericDowngrade` reads base profiles.
4. **Linux lane copies.**
   - Create the `.buk/linux-lane/<guid>` copy inside the `try` in
     `Invoke-LinuxLane`.
   - Add `.buk/linux-lane` to the `clean` targets.
5. **Duplicate-function guard.** The guard does not see functions defined
   inside dot-sourced script blocks (`. { function X {} }`).
   - Count every function that lands in script scope: top level, inside
     statement blocks and inside dot-sourced script blocks. Do not count
     functions nested in other functions or in invoked script blocks.
   - Add positive detection fixtures, including the case from item 3.
6. **Agent definitions.**
   - Pin `effort: medium` in `.claude/agents/buk-reviewer.md`.
   - Add a project `.claude/agents/buk-lane-writer.md`, generalized from the
     coordinator's machine-local brief with no machine paths. It describes the
     in-harness flow (`slice-start`, `grants`, `validate` with its S3 slot,
     `land -Rebase`) and the rule that reviewers run in the foreground:
     background and resumed reviewer reports go to the coordinator, not to the
     writer.
   - Remove the references to the retired coordinator helpers
     (`s3-lock.ps1`, `grant-std.ps1`) wherever they remain.
7. *(Delivered by HARNESS-FLOW-001: the in-harness S3 slot and `grants`.)*
8. **Diff-check outside slice branches.**
   - `check`'s diff-check covers the committed diff only on a clean slice
     branch. On any other branch, or on a dirty slice branch, it misses
     committed whitespace errors that S3 then rejects.
   - Always also check `merge-base(HEAD, origin/main)..HEAD` when
     `origin/main` is known.
9. **Tests never write tracked files.**
   - `NativeDogfoodTests` builds `dogfood/Rift`, `dogfood/Weave` and
     `dogfood/bsum` in place. When a compiler change moves projected
     identities, that rewrites their tracked `buk.lock`, and validate then
     fails with "settled identity changed".
   - The harness `native-run` step builds `tests/fixtures/native-spine/basic`
     in place the same way.
   - No test, measurement or validation writes a tracked file:
     - the dogfood tests build private copies of `lib/` and the package;
     - `native-run` builds with `--locked`;
     - `bukc measure native` never writes a lock.

     Tracked locks record the host target and toolchain, so they are not
     portable (LOCK-PORTABLE-001).
10. **Stale tracked locks.**
    - A read-only `bukc resolve --locked <buk.toml>` verifies a lock without
      writing it.
    - A `locks` harness command verifies every tracked `buk.lock`;
      `locks -Apply` regenerates the stale ones.
    - The Std profiles gain a concurrent `lock-check` step, and `check` runs
      the same verification.
    - Library packages under `lib/` do not commit locks (decision HH1). Their
      tracked locks are deleted and ignored.
11. **`nextGoal` bookkeeping.**
    - `status/project-state.json` `nextGoal` lists each lane's next slice from
      the roadmap lane table.
    - `truth` rejects a `nextGoal` or a `CONTEXT.md` lane table that
      differs from the roadmap's lane rows, and a lane that appears twice in
      the roadmap.
12. **HARNESS-FLOW-001 round-2 residuals.**
    - The S3 slot's "held" classification is a tested predicate.
    - A slot left held by `Test-ProfileSlotFixture` is released and reported
      by the fixture itself, not by a cleanup error.
    - On Windows, a validation holding the slot binds its process tree to a
      kill-on-close job, so a killed `validate` cannot leave an orphaned
      suite running.
    - The `land -Rebase` resume path requires linear slice history (no merge
      commits between `origin/main` and HEAD). It also requires a passing
      receipt of the current schema.
    - A failed landing continuation names the pre-rebase commit.
    - The production continuation's exit path is tested with a stub harness.
13. **HARNESS-TRAIN-001 spec.** Write the merge-train spec from the approved
    design and add it to the lane H row after this slice. Its implementation
    is out of scope.
14. **LOCK-PORTABLE-001 spec.** Write the follow-up spec that removes host facts
    from tracked locks (decision LP1), and add it to lane L1 after
    MODULES-003.

## Acceptance

- Each item has a regression that fails on the code before the fix (item 6:
  the content check of the agent files).
- `harness-test` passes, `truth` passes, and every tracked `buk.lock` is
  current.

## Documents and ledgers to update

- `development/validation-policy.md`: the shared-input rule, the primitives
  ledger, lock currency and the `lock-check` step, and the kill-on-close
  binding.
- `development/slice-review-policy.md`: the tier is computed against the base
  as well.
- `CONTEXT.md`, the `buk-slice` skill and `status/project-state.json`.
- `roadmap/roadmap.md`, `roadmap/slices/README.md`: the lane H row.
- `development/decision-log.md`: HH1–HH4, LP1.
- `compiler/services-tooling.md`, `language/modules-packages.md`: `resolve --locked`
  and measurement never writing the lock.
