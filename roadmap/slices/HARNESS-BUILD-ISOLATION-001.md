# HARNESS-BUILD-ISOLATION-001: build reuse and test execution stay inside the invoking worktree

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | HARNESS-TRAIN-001 (landed) |
| Unblocks | trustworthy parallel reviews and trains across worktrees of one clone |
| Decisions | W1, HF1, HH2 |
| Profile | foundation |
| Status | landed |

## Goal

Every build decision, test run and piece of test evidence of a harness
invocation refers only to binaries inside the worktree the command was run in,
or to a content-addressed store verified byte for byte against that worktree's
build stamp. Another worktree's output directory is never used.

## Why now

During the IMPORT-ONCE-001 review, a reviewer ran `build` (a full rebuild) and
then `test` in their own worktree. `test` printed `BUILD reuse` and executed
`F:\Buk-worktrees\rev-import-once-001-5\tests\Buk.Tests\bin\Release\...\Buk.Tests.dll`,
the binaries of another reviewer's worktree at the same commit. The report is
`r1-admission-round2.md` of IMPORT-ONCE-001, lines 36 and 74. The evidence
happened to be valid because both trees were identical. With different trees it
would have certified a candidate with another candidate's binaries. If the other
worktree had been deleted or modified during the run, the run would have failed
or used changing bytes. Lanes, reviewers and the merge train's `.train` worktree
all build the same commits side by side, so this must be structurally
impossible, not merely unlikely.

## Owners and the likely mechanism

- **Root resolution.** `tools/buk.ps1` sets `$script:RepositoryRoot` from the
  location of the invoked script (`Split-Path -Parent $PSScriptRoot`), not from
  the current directory. Every path the build and test gates use derives from
  it:
  - `Get-BuildStampPath` and `Get-ReleaseBuildFacts` (`.buk/build/release.json`
    and the `bin/Release` outputs);
  - `Get-ProjectOutputDirectory`;
  - `Get-Workspace` (the solution given to `dotnet test --no-build` in
    `Invoke-Tests`).

  Running another worktree's `tools/buk.ps1` from inside one's own worktree
  therefore builds, reuses and tests the other worktree completely. That matches
  the observation exactly: this worktree's rebuild, then `BUILD reuse`, then the
  other worktree's DLL. It is the prime suspect. Reproduce it first.
- **Test execution.** `Invoke-Tests` runs `dotnet test <solution> --no-build`
  and trusts MSBuild's evaluation to pick the outputs. `Read-TestEvidence` and
  `Assert-ReceiptTestEvidence` verify TRX counts and hashes, but never where the
  test assembly was loaded from.
- **Secondary suspects,** to rule out with evidence: MSBuild node reuse or the
  build server carrying evaluation state between worktrees (HH4 disables reuse
  only for a bound validation), and a stale `obj/` or `project.assets.json`
  pointing across worktrees.

## Scope

1. **Reproduce the observation** with two worktrees at one commit. Record which
   mechanism produced it.
2. **One root per invocation.**
   - `buk.ps1` refuses to run when the current directory lies inside a different
     Git worktree of the clone than its own root, and names the right command
     (the worktree's own `tools/buk.ps1`). The worktree of the current directory
     is decided by Git (`git rev-parse --show-toplevel`), never by a path
     prefix: worktrees nest inside other checkouts' directories (for example
     `.claude/worktrees/`).
   - Harness-internal hand-offs set the child's working directory to the target
     root. These are the `land -Rebase` continuation, the train continuation and
     `profile-step`.
3. **Test assembly provenance.**
   - `Read-TestEvidence` verifies that every `UnitTest` `storage` path in the TRX
     is the current root's Release test assembly (full path, compared ignoring
     case on Windows).
   - `Assert-ReceiptTestEvidence` re-verifies the same fact.
   - A TRX that names another directory fails the run.
4. **Build reuse provenance.**
   - `Get-BuildDecision` returns `reuse` only when every stamped output lies
     under the current root. That already holds for relative stamp paths, so make
     it explicit and tested.
   - A future shared cache must be content-addressed and verified byte for byte
     against the current stamp before use.
5. **Fix the secondary mechanism** if the reproduction shows one. For example:
   disable MSBuild node reuse for every harness `dotnet` invocation, or pass an
   explicit, root-qualified test assembly.

## Acceptance

Hostile harness self-tests:
- two worktrees at one commit, both built: `test` in the first executes only the
  first worktree's assembly (TRX storage verified);
- the first worktree running the second worktree's `tools/buk.ps1` from its own
  directory is refused;
- a TRX whose storage path points at another worktree is refused by
  `Read-TestEvidence` and by receipt verification;
- the other worktree deleted, or its outputs modified, during a run of the first
  does not change the first run's result or evidence;
- the land and train continuations still run in their target worktree.

## Documents and ledgers to update

- `development/validation-policy.md`: build and test evidence (one root per
  invocation; TRX provenance).
- `CONTEXT.md` and the `buk-slice` skill: run a worktree's own `tools/buk.ps1`
  from inside it.

## Outcome (landed with HARNESS-GRANTS-001, decisions HG3 and HG4)

- **Reproduction.** Two built worktrees side by side: a scratch worktree at
  origin/main 009344a3 (the old harness) and this slice's worktree. From
  inside the slice worktree, `pwsh <scratch>/tools/buk.ps1 test -Filter ...` printed
  `BUILD reuse` and wrote a TRX whose storage was the scratch worktree's
  `buk.tests.dll`, and its evidence landed there. The slice worktree's own
  harness, run beside it, executed only its own assembly.
  The mechanism is root resolution from the script location. No MSBuild
  node-reuse or `obj/` mechanism was involved, so none was changed.
- **One root per invocation.** `buk.ps1` refuses to start unless Git places
  the current directory in its own worktree; outside every worktree it
  refuses too. The land and train continuations run through
  `Invoke-HarnessProcess` from inside the target worktree, and profile steps
  set the same working directory. After the change, running another
  worktree's harness from this one is refused with the right command.
- **Provenance.** Every TRX `UnitTest` storage path must be this worktree's
  test assembly: `/workspace/...` for the Linux lane, compared ignoring case
  on every host because the logger lowercases it. The evidence records the
  assembly, and receipt verification recomputes it. A symbolic link or
  junction under `src/` or `tests/` refuses the build facts. A selected run
  that leaves no TRX, or executes zero tests, fails (wave-3 item 1).
- **Self-tests.** `Test-InvocationRoot` uses the real harness files in a
  fixture clone with a nested and a sibling worktree. The other self-tests are
  `Test-TestEvidenceFixture`, `Test-BuildStampFixture` (linked paths),
  `Test-LinuxLane`, the land-continuation and train hand-off markers,
  `Test-ConcurrentProfileStep` (a real child started from another directory),
  and `Test-CompilerFixture` under `-WithCompiler`, where a real run executes
  this worktree's assembly.
- **Linux.** The Linux lane's lowercased storage is inferred from the
  Windows logger. It is checked the first time LINUX-LANE-001 runs the lane.
