# Orchestrating parallel work for velocity

This document owns how a coordinator runs several writers, reviewers and
integrations at once. It is guidance for orchestration. It never replaces the
correctness gates in the [slice review policy](slice-review-policy.md), the
[validation policy](validation-policy.md), the [greenfield rules](greenfield-rules.md)
or the [agent workflow](agent-workflow.md). Owner direction of 2026-10-08,
recorded as decisions OR1–OR4 in the [decision log](decision-log.md).

## Principle: spend every expensive step once

Correctness gates are never traded for speed: tiered reviews, executed evidence,
an authentic S3 receipt and a fast-forward `land` stay mandatory. Velocity comes
from removing *repeated* work:

- serial per-PR cycles of "merge predecessor, recheck, re-review, S3, land" for
  PRs that share owners;
- the same migration or doc reconciliation done once per PR instead of once per wave;
- writers idling while they wait for predecessors, or rereading the project on
  every restart;
- reruns of unchanged passing selections, and failed S3 runs that a cheaper
  pre-check would have caught.

Each expensive step runs once, at the point where its inputs are final.

## 1. Choose the shape of the wave

| Situation | Shape |
| --- | --- |
| One slice, or slices with no shared owner and no shared migration | Ordinary slice flow: `validate`, then `land -Rebase` |
| Several independent, already reviewed slices that are eligible for batching | The [merge train](validation-policy.md#merge-train): one combined S3 |
| Several PRs that share semantic owners, depend on each other, or share a migration (the normal case for a language or borrow wave) | **Integration branch** (default, section 2) |

When unsure, use the integration branch. Its cost is one extra merge writer; its
saving is every serial recheck and every S3 but one.

## 2. The integration-branch wave

### Phase 0: plan

- Base every PR on the current `origin/main`.
- Partition the work by owning mechanism, not by file. For every mechanism that
  two PRs touch, name its earliest owning PR. Dependents adopt that owner's
  design at integration; they never build a competing one.
- List the wave-wide work that must happen exactly once on the final sources:
  source migrations, wave-level docs, ledgers and status, and features that need
  several PRs' code. That work belongs to the integration phase.
- Write a coordinator journal (numbered rulings, agent registry, events) and one
  common writer brief. Give each writer only its own packet plus the shared
  contracts.

### Phase 1: parallel implementation

- One writer per PR worktree (`slice-start`). Each merges `origin/main` once at
  the start, then stays on that base. Do not chase every landing.
- Each writer first writes a completion matrix: one row per assigned item, with
  the dispositions `done`, `invalid-input`, `obsolete-oracle`, `dependency(...)`
  and `gated(<spec>)`. Blanket deferral is not allowed.
- Soundness before precision: unsound acceptances, wrong code and compiler
  invariant failures come first.
- Evidence is focused and counted (section 6). No S3, and no full suite unless
  the coordinator authorizes a pre-check.
- A PR is *feature-complete* when its matrix is evidence-backed, its docs and
  ledgers are current, `check` passed, and its writer has stopped mutating.

### Phase 2: early review of settled PRs (recommended)

When a PR is feature-complete and its writer would otherwise wait for
predecessors, run its tier-C review now. Use three independent reviewers on
distinct surfaces, in parallel. The writer fixes the confirmed findings on the
PR branch. The **same** reviewers are then resumed for rechecks of the delta
(section 5). This moves review latency off the critical path.

### Phase 3: integration

- Create one branch, `slice/<wave>-integration-001`, from the current `origin/main`.
  Give it one integration writer. Raise that writer's effort if the owner
  approves (section 3).
- Merge the PR branches in dependency order with `git merge --no-ff`. Never
  squash or rebase them. Every PR head then becomes an ancestor of `main`, so
  the hosting service records each PR as merged when the integration branch lands.
- Resolve every conflict at its semantic owner. Never take ours or theirs
  wholesale, and never overwrite either side of a file. Reconcile:
  - every visitor, serializer and verifier of a changed schema;
  - F# compile order and `status/compiler-architecture.json`;
  - the primitive inventory;
  - ledgers (keep all rows) and decision-log rows (unique IDs);
  - gate allowlists, `development/test-affinity.json` and the projection cohort.

  A clean textual merge does not prove the mechanisms agree.
- After each merge, build and run the interaction tests of the owners that met.
  Record every conflict decision in a tracked integration record beside the
  wave's assessments.
- Then do the wave-wide work once, on the combined tree: dependent features,
  the source migration, and docs and status. Apply the findings forwarded from
  Phase 2.

### Phase 4: one pre-check

- Run `test -Affected`. If it cannot narrow (a base primitive changed), the
  coordinator authorizes **one** `test -Affected -AllowFullSuite`. A full
  pre-check now costs about 13–16 minutes, which is cheaper than a failed S3.
- Include the borrow-matrix sample and `Category=BorrowMatrix` in that run.
- Run the Linux lane where platform or ABI claims exist, plus the strict
  numeric policy.
- Fix every failure at its owner, or show with evidence that the oracle is
  obsolete. Then run `check` once.

### Phase 5: one final review

- Run tier-C reviews over the combined diff, with three or more independent
  reviewers on distinct surfaces, in parallel.
- Earlier per-PR reviews are inputs, not clearance. The final pass covers:
  - everything not yet reviewed;
  - every integration resolution;
  - every change made after the earlier reviews.
- Every final report names the combined tree identity, and the round cap
  applies.
- Write one attestation for the combined candidate. Merge all the PRs'
  evidence claims into one file, regenerated from the final full run.

### Phase 6: one S3, one landing

Run `build -Full`, then `grants`, then `validate -Profile <profile>` (section 7),
then `land` (fast-forward). Update the PR descriptions to the delivered result.
A failed S3 emits no receipt: fix the cause, settle the changed candidate, and
run its S3 again.

## 3. Writers

- **One writer per worktree.** Reviewers and helpers are read-only. The
  coordinator keeps a registry of the current writer per worktree and never
  messages a retired writer: a message resumes it, which puts two writers in one
  tree.
- **Event protocol** (compact, no narrative):
  - `QUESTION`: carries a recommendation and evidence; the writer keeps working
    on independent items.
  - `BLOCKED`
  - `IMPLEMENTED`: a checkpoint, pushed.
  - `READY`: identity triple, tier, evidence-claims path and reviewer entry points.
  - `ROTATED`
- **Effort.** Writers and reviewers run at medium effort by default (decision W5).
  With owner approval, the coordinator may raise the critical-path writer, such
  as the integration writer or the PR that gates the others, to a higher
  effort. Reviewers stay at medium.
- **Helpers.** A writer may use at most two read-only investigation helpers at a
  time. Each returns a compact diagnosis (owner, causal fact, proposed fix),
  never a file dump.

## 4. Context rotation

- Rotate a writer at about 650k tokens of context. Never let one pass about
  750k. Measure context exactly from the agent's own usage records, with a
  background watcher that fires at about 630k, rather than estimating.
- Rotate at a natural boundary: after a checkpoint, or while the writer is idle
  waiting on a dependency or a review.
- The outgoing writer:
  1. commits (with a `WIP:` subject if the tree does not build) and pushes;
  2. updates the matrix;
  3. writes a handoff of at most 250 lines: state, work in progress, last runs,
     diagnoses, every coordinator ruling verbatim, next steps, cautions;
  4. ends with `ROTATED <commit> <handoff>`.
- The successor starts lean. It reads the common brief, its handoff and the
  matrix rows it needs, never the whole project, and greps for functions instead
  of reading whole large files.

## 5. Coordinator duties

- **Rulings.** Answer routine questions at once. Number every ruling in the
  journal and quote it in later prompts. Pre-rule predictable questions in the
  writer's prompt.
- **Public semantics.** A semantic choice that fixes public behaviour gets a
  `proposed` decision-log entry with a conservative, reversible default, and is
  listed for the owner. Independent work never blocks on it.
- **Deferrals need a verdict table.** Before any row moves to a follow-up spec,
  the writer gives a verdict per group: owner, missing fact, and REPAIR of an
  existing mechanism versus a NEW mechanism. Repairs are done in the PR. Only
  NEW mechanisms get a written follow-up spec, with pinned current outcomes. A
  wrong-code (unsound) acceptance is never deferred.
- **Reviews.**
  - Launch independent reviewers in parallel.
  - Save each report verbatim.
  - Write one consolidation per round: confirmed, rejected with evidence,
    duplicate, out of scope.
  - For rechecks, resume the same reviewers with only the delta, the identity
    and their own findings; their context is preserved, so this is cheap.
  - Every recheck is a new report that names the new tree.
- **Critical path first.** Keep the PR that gates the others moving. Start
  reviews of settled work while integration proceeds, and rotate writers before
  their context degrades.

## 6. Evidence and test economics

- **Count executed rows.** Display-name filters truncate parameterized names and
  silently match nothing. Prefer `FullyQualifiedName~…` or
  `Category=Corpus&DisplayName~<file stem>`, and count the rows in the TRX.
- **Hand-picked filters are inner-loop evidence only.** They are never the
  final pre-check: the final pre-check is `test -Affected`, or the authorized
  full selection.
- **Do not rerun unchanged passing selections.** Reviewers do not rerun the
  writer's suites; they run bounded probes in their own temporary worktrees.
- **Regressions must fail before their fix.** Show the failure on the base, for
  example with the current `main` compiler, and pair each fix with its valid twin.
- **One heavy run at a time per writer.** Avoid two full suites at once on one
  host: they inflate each other's time.

## 7. S3 and landing procedure

- Run S3 and full pre-checks **without** `DOTNET_PROCESSOR_COUNT=1`. Keep the
  stack-size variables.
- The order is `build -Full`, then `grants`, then `validate`. Grants bind the
  compiler's identity, and builds are deterministic (decision HS3), so the S3
  rebuild reproduces the granted build.
- Run one S3 per settled candidate, never on a stale base. `land` is
  fast-forward only. Integrate by merging, so a validated branch already
  descends from `origin/main`.

## 8. Anti-patterns seen in practice

- Landing interdependent PRs one by one, each with its own merge, re-review and S3.
- Treating a hand-picked filter as final evidence. A full pre-check once found 23
  failures that weeks of narrow selections had missed.
- Letting writers run past the context budget, or restarting them with a full reread.
- Blanket deferrals, and allowlist entries a writer grants itself to pass a gate.
- Running S3 under a processor-count cap (it once serialized a 24-minute test),
  or issuing grants against a different build than the one S3 makes.
- Messaging a retired writer.
