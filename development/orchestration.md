# Orchestrating parallel work for velocity

This document owns how a coordinator runs several writers, reviewers and
integrations at once. It is orchestration guidance. It never replaces the
correctness gates in the [slice review policy](slice-review-policy.md), the
[validation policy](validation-policy.md), the [greenfield rules](greenfield-rules.md)
or the [agent workflow](agent-workflow.md). It is owner direction of 2026-10-08,
recorded as decisions OR1–OR5 in the [decision log](decision-log.md).

## Principle: spend every expensive step once

Correctness gates are never traded for speed. Tiered reviews, executed evidence,
an authentic S3 receipt and a fast-forward `land` stay mandatory. Velocity comes
from removing *repeated* and *idle* work:

| Waste | Replacement |
| --- | --- |
| Per-PR serial "merge predecessor → recheck → re-review → S3 → land" for PRs that share owners | One integration branch, one pre-check, one final review, one S3, one landing (§2) |
| The same migration, ledger or doc reconciliation done once per PR | Done once, on the combined tree (§2, phase 3) |
| Writers idle while predecessors land | Early review of settled PRs; dependent work moves to integration (§2) |
| Full rereads on every writer restart | Lean handoffs and lean successors (§4) |
| Reruns of unchanged passing selections; reviewers rerunning writer suites | Counted, targeted evidence; reviewers probe only (§6) |
| Failed S3 runs a cheaper check would have caught | One authorized full pre-check before S3 (§2, phase 4) |
| A whole wave blocked by one stuck member | The ejection rules (§3) |

## 1. Choose the shape of the work

| Situation | Shape |
| --- | --- |
| One slice, or slices with no shared owner and no shared migration | Ordinary slice flow: `validate`, then `land -Rebase` |
| Several independent, already-reviewed slices that are eligible for batching | The [merge train](validation-policy.md#merge-train): one combined S3 |
| PRs that share semantic owners, depend on each other, or share a migration (the normal case for language, borrow and Std waves) | **Integration branch** (default, §2) |
| A single serial programme whose cards share owner files and form one dependency chain (BORROW-FOUNDATION-001) | **Serial ordinary flow** (FOUNDATION-9, owner-decided 2026-10-26): one writer, cards landed in bounded-context batches onto `origin/main` (Stage 0 once from its integration branch); a scoped exemption from the integration-branch default (OR1), which is unchanged for independent work |
| An urgent fix needed on `main` during a wave | Ordinary slice flow for the fix. The integration branch merges the new `main` once, at its next clean point (§5) |

When unsure, use the integration branch. It costs one integration writer, and
saves every serial recheck and every S3 but one. The serial shape above is the
exception, not a new default: choose it only when one programme's cards are a
single chain over shared owner files, where integration buys merge defects
instead of parallelism (CLOSEOUT-002 measured the integration writer alone at
19.5% of writer time).

## 2. The integration-branch wave

### Phase 0: plan (coordinator)

- **Base.** Base every member PR on the current `origin/main`.
- **Partition by owning mechanism, not by file.** For every mechanism that two
  members touch, name the earliest owning member. Dependents adopt that owner's
  design at integration and never build a competitor.
- **List the integration-only work.** This is work that must happen exactly once
  on the final sources: source migrations, wave-level docs, ledgers and status,
  and features that need several members' code.
- **Write the coordination files:**
  - a coordinator journal holding the agent registry, numbered rulings and events;
  - one common writer brief;
  - per-member packets: assignment, handoff and the contracts that member owns.
    Give each writer only its own packet plus the shared contracts.

### Phase 1: parallel implementation (one writer per member)

- Each writer merges `origin/main` once at the start and then stays on that base.
  Do not chase every landing.
- Before substantial work, each writer produces a completion matrix with one row
  per assigned item. Allowed dispositions:
  - `done`, with evidence;
  - `invalid-input`, keeping the exact negative;
  - `obsolete-oracle`, with the reason;
  - `dependency(member or spec)`;
  - `gated(spec)`.

  Blanket deferral is never allowed (§5).
- Order of work: wrong code, unsound acceptances and compiler invariant failures
  first; then false rejections and diagnostics; then features; then docs.
- Evidence is focused and counted (§6). No S3, and no full suite unless the
  coordinator authorizes a pre-check.
- **Feature-complete** means all four of these hold:
  - the matrix is evidence-backed;
  - docs and ledgers are current;
  - `check` passed;
  - the writer reports `READY` and stops mutating.

### Phase 2: early review of settled members (default when a writer would idle)

As soon as a member is feature-complete, run its tier-C review: three or more
independent reviewers on distinct surfaces, in parallel. Then:

- the writer, or the integration writer once integration has started, fixes the
  confirmed findings;
- the **same** reviewers are resumed to recheck the delta.

This takes review latency off the critical path, and makes the final pass a
delta review.

### Phase 3: integration (one integration writer)

- **Branch.** Create one branch, `slice/<wave>-integration-001`, from the current
  `origin/main`, with its own worktree. The critical-path effort exception (§4)
  applies to this writer.
- **Merge order.** Merge the member branches in dependency order, each as its own
  `git merge --no-ff`. Never squash or rebase the members:
  - every member head becomes an ancestor of `main`, so the hosting service records
    each PR as merged when the branch lands;
  - each member stays a separate, bisectable merge commit.
- **Resolve every conflict at its semantic owner.** Never take ours or theirs
  wholesale. Reconcile:
  - every visitor, serializer and verifier of a changed schema;
  - the F# compile order and `status/compiler-architecture.json`;
  - the primitive inventory;
  - ledgers: keep every row;
  - decision-log rows: give colliding IDs new unique IDs;
  - gate allowlists, `development/test-affinity.json` and the projection cohort.

  A clean textual merge does not prove that the mechanisms agree.
- **After each merge:** build, then run the interaction tests for the owners that
  met. Record every conflict decision in a tracked integration record beside the
  wave's assessments.
- **Then, once, on the combined tree:** dependent features, then the source
  migration, then wave docs, ledgers and status. Apply the review findings from
  phase 2.
- **Commit hygiene.** Make member fixes made during integration as commits on the
  integration branch, never on the member branches. Those branches stay frozen at
  their reviewed heads.

### Phase 4: one pre-check

- **The selection.** Run `test -Affected`. If it cannot narrow (a base primitive
  changed), the coordinator authorizes **one** `test -Affected -AllowFullSuite`.
  It takes about 37–38 compute-minutes at full power (measured; loaded runs
  are slower) — still cheaper than a failed S3.
- **Also run:**
  - the borrow-matrix sample and `Category=BorrowMatrix`;
  - the Linux lane, wherever there are platform or ABI claims;
  - the strict numeric policy against the whole-library budget.
- **Fix every failure at its owner**, or show that the oracle is obsolete, with
  evidence that it passes on `main`. Rerun only the affected selection, then run
  `check` once.

### Phase 5: one final review

- **Reviewers.** Run tier-C reviews over the combined diff: three or more
  independent reviewers on distinct surfaces, in parallel.
- **Earlier per-member reviews are inputs, not clearance.** The final pass covers:
  - every integration resolution;
  - every change made after an earlier review;
  - integration-only work, such as the migration;
  - in full, any member that was never reviewed on its own. Such a member gets a
    dedicated surface, so it is not lost in the combined diff.
- Every final report names the combined tree identity. The round cap applies.
- **Attestation.** Write one attestation for the combined candidate. Combine every
  member's evidence claims into one file, regenerated from the final pre-check.

### Phase 6: one S3, one landing

1. Run `grants`, then `validate` (§6).
2. If `origin/main` has moved, merge it first.
3. `land` fast-forwards `main`. The members' PRs show as merged.
4. Update each PR's description to what it delivered, and record the merge
   commit in the journal.

## 3. Ejection: keep the wave from becoming all-or-nothing

A member is **ejected** when keeping it would delay the others more than it is
worth. The coordinator decides; the owner is told.

**Triggers.** Any one is enough:
- A member is still not feature-complete when every other member is ready for
  phase 4. Small residues the integration writer can finish within the pre-check
  window do not count.
- A member's confirmed review findings survive two rounds (W4).
- A member's work needs a new semantic decision that only the owner can make, and
  the owner has not answered.
- The pre-check or S3 fails, bisection points at one member, and its fix is not
  local.

**Mechanics,** in order of preference:
1. **Before integration starts:** leave the member out of the merge list.
2. **After integration, before review:** rebuild the integration branch from
   `origin/main` without that member's merge, re-applying the other members'
   integration commits. The alternative is `git revert -m 1 <member merge>`. A
   revert keeps history, but the member's later re-merge must then revert the
   revert, so prefer the rebuild unless the integration work is large.
3. **After the final review:** an ejection changes the candidate. Reviewers
   recheck only the removal delta, then run S3.

**Consequences:**
- The ejected PR stays open on its own branch, with its matrix and handoff
  intact.
- Integration-only work that depended on it moves to the next wave or into that
  PR. Examples: the migration of its idiom, or a dependent feature of another
  member.
- If a remaining member needs the ejected one, eject both, or move the smallest
  prerequisite into the earlier member with provenance recorded.
- Never land a member as a partial feature behind a disabled check, and never
  move its unfinished items to "deferred" to make it fit. The ejection itself is
  the honest disposition.

**Bisection.** Each member is a separate `--no-ff` merge commit. To attribute a
failure, test the integration branch at each merge commit, or check out the merge
parent plus one member. Bisect with focused selections, not the full suite.

## 4. Writers

- **One writer per worktree.**
  - Reviewers and helpers are read-only.
  - The coordinator keeps a registry of the current writer of each worktree, and
    never messages a retired writer: a message resumes it, which puts two writers
    in one tree. If that happens anyway, stop the stray writer at once, then check
    its transcript for actions taken since the message.
- **Event protocol.** Compact, no narrative. Every event that changes the tree is
  pushed.
  - `QUESTION`: includes a recommendation and evidence; the writer continues
    independent work.
  - `BLOCKED`
  - `IMPLEMENTED`: a checkpoint.
  - `READY`: the identity triple, tier, evidence-claims path and reviewer entry
    points.
  - `ROTATED`: the commit and the handoff path.
- **Effort.** Writers and reviewers run at medium effort by default (W5). With the
  owner's approval, the critical-path writer may run at higher effort through its
  own agent definition. The critical-path writer is the integration writer, or the
  member that gates the others. Reviewers stay at medium.
- **Helpers.** At most two read-only investigation helpers per writer. Each
  returns a compact diagnosis: the owner, the causal fact and a proposed fix.
  Never a file dump.

## 5. Coordinator duties and edge cases

**Rulings and decisions**
- Answer routine questions at once. Number every ruling in the journal, quote it
  in later prompts, and pre-rule questions that are predictable.
- A choice that fixes public behaviour gets a `proposed` decision-log entry with a
  conservative, reversible default, and is listed for the owner. Independent work
  never blocks on it.
- **No blanket deferral.** Before anything moves to a follow-up spec, the writer
  gives a per-group verdict: owner, missing fact, and REPAIR of an existing
  mechanism versus a NEW mechanism. Repairs are done in place. Only NEW mechanisms
  get a written follow-up spec, with pinned current outcomes and acceptance. A
  wrong-code acceptance is never deferred.

**Reviews**
- Launch independent reviewers in parallel and save each report verbatim.
- Write one consolidation file per round, giving each finding one of: confirmed,
  rejected with evidence, duplicate, or out of scope with rationale.
- Recheck by resuming the same reviewers with only the delta and their own
  findings. Every recheck is a new report naming the new tree.
- Minor findings that cost little are fixed in the same pass. Purely optional
  wording findings may be rejected with rationale, so that a tree change does not
  force another round.

**Edge cases**

| Case | Rule |
| --- | --- |
| `origin/main` moves during the wave | Members do not chase it. The integration branch merges it once, at its next clean point, and always before its final `check` (`land` is fast-forward only). |
| Docs-only owner commit on `main` | Same as above. Keep both sides of guide and table conflicts. |
| Two members need opposite semantics | The earliest owner's settled contract wins. If no contract settles it, it is a `proposed` decision for the owner, and dependents pause only that item. |
| A member needs a mechanism another member owns | Adopt it at integration, never re-implement it. If the integration writer must change it, the change is reviewed against both members' contracts. |
| A shared mechanism has a cycle (A needs B, B needs A) | Move the smallest prerequisite into the earlier member. Pause both writers during the transfer and record provenance. |
| Integration writer near the context limit mid-merge | Finish the current merge and its build first. Rotate before the next merge. The handoff lists every merged and pending member. |
| The combined `test -Affected` cannot narrow | One authorized full pre-check (§2, phase 4). |
| Pre-check failure that also fails on `main` | Not a wave regression. Record it with that evidence; fix it if it sits in a member's owner, otherwise gate it. |
| Pre-check failure that passes on `main` | A wave regression. Bisect it by member merge commit (§3), then fix it at the owner. |
| S3 fails only in a policy step (numeric policy, locks, truth) | Fix the cause and settle the changed candidate. Rerun S3; never edit around the receipt. |
| A member PR shows "draft" after landing | It is merged once its head is an ancestor of `main`. Update its description; draft state does not matter. |
| The owner asks for an urgent independent landing | Land it normally. The integration branch merges it once. |

## 6. Evidence, test economics and S3

- **Count executed rows.** Display-name filters truncate parameterized names and
  silently match nothing. Prefer `FullyQualifiedName~…` or
  `Category=Corpus&DisplayName~<file stem>`, and count the rows in the TRX.
- **Hand-picked filters are inner-loop evidence only.** Final evidence is
  `test -Affected`, or the one authorized full pre-check.
- **No reruns of unchanged passing selections.** Reviewers do not rerun writer
  suites. They run bounded probes in their own temporary worktrees, which they
  remove afterwards.
- **Regressions fail before the fix.** Show the failure on the base, for example
  with the current `main` compiler, and pair every fix with its valid twin.
- **One heavy run at a time per writer.** Avoid two full suites at once on one
  host; they inflate each other's time.
- **S3 and full pre-checks run without `DOTNET_PROCESSOR_COUNT=1` and without
  any external processor/affinity cap** (a machine governor once held runs at
  75% for a whole sprint). Keep the stack-size variables.
- **S3 order:**
  1. `grants`;
  2. `validate`, whose locked restore and full Release rebuild is the one
     rebuild of S3 (no `build -Full` before it).

  Grants bind the compiler's identity, and builds are deterministic (HS3), so
  grants issued on the incremental build stay valid across that rebuild. One S3
  per settled candidate, never on a stale base.

## 7. Context rotation

- **Thresholds.** Rotate a writer at about 650k tokens of context; never let one
  pass about 750k.
- **Measure, don't estimate.** Read the agent's own usage records, with a
  background watcher that fires at about 630k.
- **Natural boundaries.** Rotate after a checkpoint or while the writer is idle,
  never mid-merge.
- **The outgoing writer:**
  1. commits, using a `WIP:` subject if the tree does not build, and pushes;
  2. updates the matrix;
  3. writes a handoff of at most 250 lines: state, work in progress, last runs,
     diagnoses, every coordinator ruling verbatim, next steps, cautions;
  4. ends with `ROTATED <commit> <handoff>`.
- **The successor** reads only the common brief, its handoff and the matrix rows
  it needs. It greps for functions and never reads whole large files.

## 8. Per-wave checklist (coordinator)

1. **Plan.** Shape (§1); members; owner map; integration-only work list;
   coordination files (journal, writer brief, per-member packets); context watcher
   started.
2. **Members.** Writers launched; matrices received; rulings journaled;
   feature-complete members reviewed early.
3. **Integration.** Branch created; members merged `--no-ff` in order;
   integration record kept; ejection triggers checked at each member merge.
4. **Integration-only work.** Dependent features done; migration done once; wave
   docs and status reconciled.
5. **Pre-check.** `test -Affected` or the one full pre-check; BorrowMatrix; Linux
   lane where needed; numeric policy; `check`.
6. **Final review.** Unreviewed members get dedicated surfaces; one attestation;
   one evidence-claims file.
7. **S3 and landing.** `grants`, `validate`, `land`; PR
   descriptions updated; journal records the merge commit; ejected members
   handed to the next wave.

## 9. Anti-patterns seen in practice

- Landing interdependent PRs one by one, each with its own merge, re-review and S3.
- Using a hand-picked filter as final evidence. A full pre-check once found 23
  failures that weeks of narrow selections had missed.
- Letting writers run past the context budget, or restarting them with a full reread.
- Blanket deferrals, and allowlist entries a writer granted itself to pass a gate.
- Running S3 under a processor-count cap (it once serialized a 24-minute test).
- Issuing grants against a different build than the one S3 makes.
- Messaging a retired writer.
- Holding finished members hostage to a stuck one instead of ejecting it.
