# HARNESS-TRAIN-001: merge train with a batched S3

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | HARNESS-FLOW-001 (patch identity, carry-over, S3 slot), HARNESS-HARDEN-001 |
| Unblocks | more parallel lanes without one full suite per landing |
| Decisions | W1, W3, HF1–HF5; the owner-approved lane H design (2026-09-24) |
| Profile | stdlib-core |
| Status | queued |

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

1. **Queue entry gate** (per slice, about 3–5 minutes). It runs these steps
   against the slice's own candidate:
   - `build`, `test -Affected` and the corpus cases the slice touches;
   - `check`;
   - the strict numeric policy;
   - lock currency (`locks`);
   - a dogfood build.

   A slice enters the queue with:
   - its admitted tiered review;
   - its patch identity, and the review carries over by patch identity
     (HARNESS-FLOW-001) to every combined tree it joins;
   - an entry receipt.
2. **Stacking.** The train rebases the queued slices, in queue order, onto
   `origin/main`. It keeps each slice's commits. For each member, it proves
   the member's patch identity on its position in the stack:
   - no upstream or earlier-member path collides with the member's paths;
   - otherwise the member leaves the train and needs a manual rebase and new
     reviews.
3. **One full S3** on the combined tree, holding the S3 slot. If it is green,
   the train fast-forwards `main` to the stack top, with per-slice commits
   preserved, and pushes each member's branch copy by lease.
4. **Attribution on red.** Rerun only the failing tests on single-member trees
   (base plus that member alone), eject the culprit or culprits, and rerun the
   remainder in full. When no single member reproduces the failure, the
   failure belongs to an interaction: eject the latest member of the
   interacting set and continue.
5. **Flake policy.**
   - A failing test is rerun once.
   - A test that then passes is recorded as a flake in a reviewed quarantine
     list (a tracked file with an owner, a reason and an expiry). Only a
     reviewed quarantine entry may mask it later.
   - Failures are never ignored silently. A quarantined failure still appears
     in the receipt.
6. **Solo-land flag.** A slice with a wide blast radius, such as the harness
   itself, the profiles, build definitions or the numeric policy, declares
   solo landing and never joins a train.
7. **Train receipts.** A train receipt lists:
   - every member's attestation, patch identity and position;
   - the combined tree;
   - the full S3 evidence;
   - attributions and ejections;
   - quarantine hits.

   `land` accepts a train receipt only for the exact stack it names.
8. **Metrics.** Record queue time, full runs per landing, failure rate and
   attribution cost in the train receipts and in a summary the nightly job
   reads.

## Out of scope

- Post-merge ("accumulated") S3, which lands first and validates later. This
  is rejected, because `main` could break.
- Cross-clone or CI-hosted trains. The first train runs on the one machine
  that holds the S3 slot.

## Design notes

- The train is one harness command (for example `train`). The queue lives in
  the Git common directory next to the S3 slot, so worktrees of one clone
  share it.
- A member is identified by `(slice branch, patch identity, entry receipt)`.
  If a member's branch moves after entry, the member leaves the queue.
- The combined tree is validated with the harness of the stack top (the
  HARNESS-FLOW-001 rule that the tree being landed runs its own gates).

## Acceptance

Hostile self-tests:
- a forged member (attestation or patch identity not matching its branch);
- a member whose tree at its stack position differs from what the combined
  tree contains;
- a member skipped in the stack but listed in the receipt;
- a quarantine entry masking a real, reproducible failure (refused);
- attribution that ejects the right member for a single-member failure and
  for an interaction;
- red S3 never moves `main`.

An end-to-end fixture train (two fixture slices on a fixture origin, one
combined fixture S3, landing both with commits preserved) passes in
`harness-test`. The train itself lands solo (item 6). The lane H writer then
records the first real train of two or more slices in the roadmap.

## Documents and ledgers to update

- `development/validation-policy.md`: the train, quarantine and solo landing.
- `development/slice-review-policy.md`: carry-over across the stack.
- `CONTEXT.md`, the `buk-slice` skill and `.claude/agents/buk-lane-writer.md`.
