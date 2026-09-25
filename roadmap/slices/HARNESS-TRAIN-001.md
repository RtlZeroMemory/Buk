# HARNESS-TRAIN-001: merge train with a batched S3

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | HARNESS-FLOW-001 (patch identity, carry-over, S3 slot), HARNESS-HARDEN-001, HARNESS-DOCS-001 |
| Unblocks | more parallel lanes without one full suite per landing; HARNESS-TRAIN-002 |
| Decisions | HT1–HT5; W1, W3, W4, HF1–HF5, HD1; the owner-approved lane H design (2026-09-24) |
| Profile | foundation |
| Status | landed |

## Goal

Land several ready slices with **one** full S3 on their combined tree instead of
one S3 per slice, without ever letting `main` break.

## Why now

With `land -Rebase`, a slice whose upstream only changed documents no longer
reruns the suite. Code slices landing in parallel still each pay a full S3
after every other code landing, because semantic interactions between disjoint
code changes are real. A merge train batches those runs and keeps every
correctness gate.

## Scope

This slice lands the safety core (decision HT1, a W4 split).
[HARNESS-TRAIN-002](HARNESS-TRAIN-002.md) owns attribution and ejection on red,
the flake quarantine, the richer entry gate and the metrics summary.

1. **Queue and entry gate.** `train-enqueue -Profile <profile> -ReviewReport
   <review.json>` on a clean slice branch. It requires:
   - an admitted tiered review for the declared profile;
   - a declared profile that builds and tests (a code member), or `docs` with
     every path docs-eligible (a docs member);
   - no solo path (item 5) and linear history;
   - the entry gate: `check` for a code member, `truth` and `diff-check` for a
     docs member.

   The entry binds `(branch, head, identity, patch identity, profile)` and a
   snapshot of the admitted attestation, reports and pre-review. The queue lives
   in the Git common directory. `train-leave` and `train-status` manage it.
2. **Stacking.** In the train worktree at `origin/main`, the train takes the
   queue in order. For each member it checks the branch head, the recorded
   identity and patch identity against Git, and the review snapshot. It
   re-admits the review, cherry-picks the member's commits (keeping them) and
   proves the carry-over at that position:
   - no path changed between the member's reviewed base and the stack below it
     (upstream or earlier members) collides with the member's paths;
   - the member's patch identity holds relative to the stack below it.

   A member failing any check is ejected with a recorded reason.
3. **One full S3** on the combined tree. One train runs at a time: `train` holds
   the train lock for its whole life and binds its process tree, and the train
   process holds the S3 slot from stacking to landing. Before the S3 the train
   issues the combined tree's Std grants when its profile has a numeric-policy
   step (HT5). If the S3 is green and every member's truth claims executed, the
   train writes the train receipt and lands in one atomic push: each member's
   branch copy (absent or an earlier version of its queued head, checked at
   enqueue and before the S3) moves to its stack commit by a lease pinned to
   that copy, and `main` fast-forwards to the stack top, with every commit
   preserved. If it is red, nothing moves and
   the queue is unchanged apart from members already ejected before the S3; the
   train stays blocked until a member leaves or is fixed.
4. **Composition (HT2).**
   - The train runs the declared profile of the oldest code member.
   - Code members declaring another profile wait for a later train.
   - Docs members ride a train that has a code member.
   - A docs-only queue is refused; those slices land alone with
     `validate -Profile docs`.
5. **Solo paths (HT3).** A slice that changes `tools/`, the profiles, the
   validation policy, the three hashed code standards or the shared build and
   restore definitions never joins a train. The harness refuses it at entry, in
   the train and in the receipt.
6. **Train receipts.** A train receipt lists:
   - every member's position, branch, queued head, reviewed identity, patch
     identity, stack base, commits, stack commit and tree, and admitted review;
   - the combined tree and stack top;
   - the full S3 evidence;
   - the ejections;
   - basic metrics: members, full runs, ejections, queue time.

   `land` accepts a train receipt only for the exact stack it names. It
   re-verifies every position from Git objects.

## Out of scope

- Post-merge ("accumulated") S3. It is rejected, because it lets `main` break.
- Cross-clone or CI-hosted trains. The first train runs on the one machine that
  holds the S3 slot.
- Attribution, the flake quarantine, the richer entry gate and the metrics
  summary (HARNESS-TRAIN-002).

## Design notes

- `tools/harness-train.ps1` owns the train. buk.ps1 dot-sources it after
  `harness-state.ps1`, and the function-owner guard covers all three files.
- `Invoke-ProfileRun` (buk.ps1) is the executed part of an S3, shared by
  `validate` and the train. `Invoke-Check` is `check`, shared with the entry
  gate. `Get-TruthClaims` reads both sides from Git objects, so the train checks
  each member's claims at its own stack position.
- The train worktree is `<parent of the main checkout>/Buk-worktrees/.train`.
  `train` run elsewhere prepares that worktree and hands the run to a fresh
  harness process there (HT4), so the combined tree runs the gates of the
  `origin/main` it lands on. Solo paths guarantee that no member changes those
  gates.

## Acceptance

Hostile self-tests in `harness-test` (`Test-TrainFixture`):
- enqueue refuses a solo path, a forged attestation, a profile without build and
  tests, an ineligible docs member and a duplicate entry; the refused members
  never reach the entry gate;
- a docs-only queue is refused with main and the queue unchanged; a held train
  lock refuses a second train before it binds or prepares anything;
- forged train receipts are refused: a member tree that is not its stack
  position, a member skipped in the stack but listed, an unlisted member,
  swapped members, a forged patch identity, a foreign reviewed tree, a profile
  mix, a code member declared docs, a wrong combined tree, a `main` or
  duplicated member branch, a foreign remote copy, an unexecuted truth claim, a
  solo member and a changed review report; `land` refuses to rebase a train
  receipt or to land it outside the train worktree, and retries it there;
- an unmapped truth claim of a member and a red S3 each move neither `main`,
  nor a branch copy, nor the queue;
- one train ejects a moved branch, a forged patch identity, an upstream and an
  earlier-member collision, two solo spellings, a changed snapshot, a foreign
  tree, a merge commit, a profile without build and tests, a review-file
  collision, an attestation outside the snapshot, an escaping snapshot path, a
  foreign remote copy and a docs path the published list no longer admits,
  while the valid members land and a member of another profile waits;
- `origin/main` advancing before the run or during the S3 refuses the landing
  and keeps the queue;
- a branch copy moved during the S3 refuses the atomic landing with nothing moved;
  a reconciled retry holding the train lock lands with a copy already moved, and
  a retry under a held lock is refused;
- an inner train is refused without its outer process's token, with a held lock
  and no or another token; enqueue refuses a foreign remote copy; a forged base
  that is not an ancestor is ejected; a receipt whose queued head is not the
  reviewed tree is refused; the grants follow the profile's numeric-policy step;
  `train-leave` warns during a run; a finished train leaves no owner token.

An end-to-end fixture train (a docs member and two code members, one with two
commits, each code member promoting a capability, one with an earlier remote
branch copy, on a fixture origin) binds first, grants, runs exactly one combined
fixture S3 under the slot and lands every commit in queue order, with the branch
copies moved by lease. The
train itself lands solo. The first real train of two or more slices is for a
later wave.

## Documents and ledgers to update

- `development/validation-policy.md`: the merge train and solo landing.
- `development/slice-review-policy.md`: carry-over across the stack.
- `development/decision-log.md`: HT1–HT5.
- `CONTEXT.md`, the `buk-slice` skill and `.claude/agents/buk-lane-writer.md`.
- The roadmap lane H row and the slices README.
- `development/test-affinity.json`: the rule for
  `tests/Buk.Tests/ImportAdmissionTests.fs`, which fixes main's harness-test
  regression from IMPORT-ONCE-001 (the gate gap itself belongs to
  HARNESS-GRANTS-001).
