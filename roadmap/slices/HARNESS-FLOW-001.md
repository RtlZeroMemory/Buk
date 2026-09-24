# HARNESS-FLOW-001: in-harness S3 slot, grants and rebase-tolerant landing

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | none |
| Unblocks | HARNESS-HARDEN-001, HARNESS-TRAIN-001 |
| Decisions | W1, W2, W3, HF1–HF6 |
| Profile | foundation |
| Status | landed |

## Goal

Stop wasting full S3 cycles on coordination. The S3 slot and the Std grants
move from out-of-repository helper scripts into the harness. A ready slice
whose base advanced lands without new reviewer rechecks, and without a full
suite rerun when upstream only changed inert documents.

## Why now

In wave 1, two full suites overlapped for about 13 minutes because the
coordinator's lock was released by owner name. A leftover `release` from an
earlier attempt deleted a later attempt's lock. Every landing on `main` also
forced every other ready slice to rebase, get reviewer delta rechecks and rerun
the roughly 7-minute full suite, even when `main` had only gained
documentation. DIAG-002 and IFACE-GENERIC-001 each lost a full cycle this way.

## Scope

1. **S3 slot (item 7a).**
   - `validate` of a profile with a `release-build`, `tests` or `linux-native`
     step holds the clone's S3 slot for the whole run. The slot lives in the
     Git common directory, so every worktree of one clone serializes.
   - The slot belongs to the holding process: an exclusive operating-system
     handle on `buk-s3-slot.lock`. The holder record (`buk-s3-slot.json`) names
     the process ID, its start time, a random token, the owner and the
     worktree.
   - Only the holder, presenting its token, can release the slot. The slot is
     stale exactly when the holder process is gone (the operating system drops
     the handle), never because of wall-clock age.
   - `validate -WaitMinutes <n>` waits for the slot and prints the holder. A
     new `slot` command shows the status.
2. **Grants (item 7b).** A `grants` command replaces the coordinator's
   `grant-std.ps1`.
   - It runs the strict numeric policy over `lib`, or `bukc facts check` of
     one `-Manifest` (for example `dogfood/bsum/buk.toml`).
   - It executes the PRJ032 `bukc authority grant` commands the result names,
     and repeats until none remains (at most three grant passes).
   - It admits only the exact grant command form, with a manifest that is a
     tracked `buk.toml` of the repository. It never uses a shell.
3. **Rebase-tolerant landing (item 11).**
   - (a) `land -Rebase` rebases the slice onto freshly fetched `origin/main`.
     A conflict aborts the rebase and leaves the branch, worktree and remotes
     unchanged. After a successful rebase, a fresh harness process of the
     rebased tree finishes the landing. A failed continuation leaves the
     branch rebased, and `land -Rebase` resumes from it.
   - (b) **Review carry-over.** A review binds to the slice's patch identity
     and its changed-path set. The patch identity is the SHA-256 of the
     base-to-tree raw diff: paths, modes and blob IDs, without rename
     detection. The review carries over to the rebased candidate when three
     conditions hold:
     - the upstream commits since the reviewed base touch no path in the
       slice's changed set;
     - the rebased candidate has the same patch identity;
     - the reviewed base is an ancestor of the new base.

     The attestation, reports and standards hashes must stay unchanged.
   - (c) **Evidence carry-over.** When every path that differs between the
     tree the evidence ran on and the rebased tree is inert, `land` reuses the
     S3 evidence. It reruns only `truth`, `architecture` and `diff-check` (the
     ones the profile contains) on the rebased tree. The inert-path list is a
     fenced `buk-inert-paths` block in `development/validation-policy.md`,
     read from the published `origin/main` version.
   - (d) Otherwise the review still carries over, and the full profile reruns
     on the rebased tree inside `land`, holding the S3 slot.
   - (e) Receipts record which carry-over rule applied. `land` and `publish`
     print why they accepted a receipt, and refusals name the failing rule.
4. **Documentation.** `CONTEXT.md`, the `buk-slice` skill,
   `development/validation-policy.md` and
   `development/slice-review-policy.md` describe the new flow.
   `development/validation-policy.md` becomes a review-tier C path, because it
   owns the inert-path gate input.

## Out of scope

- The merge train (HARNESS-TRAIN-001).
- The gate fixes of HARNESS-HARDEN-001.
- Serializing S3 across separate clones on one machine (one clone per machine
  is the supported setup).

## Design notes and known code sites

- `tools/harness-state.ps1`:
  - `Invoke-Profile` (via `tools/buk.ps1`);
  - `Invoke-SliceLand`;
  - `Assert-PublishableReceipt`;
  - `Read-ReviewEvidence`;
  - `Get-ReviewTier`.
- Receipts stay `buk.validation-receipt.v3`, and a new optional `carryOver`
  record marks a carried receipt. A carried receipt's review record keeps the
  original attestation, report hashes and reviewed identity. Its
  `evidenceIdentity` names the tree the tests actually ran on, so a chain of
  rebases always compares against the original review and evidence.
- `land -Rebase` replaces the remote slice branch only when it is an earlier
  version of the slice, using `--force-with-lease` pinned to that commit. It
  then fast-forwards `main` without force.

## Acceptance

- Hostile harness self-tests:
  - **Slot:** a second holder is refused while a live holder exists; a killed
    holder frees the slot at once; an old `acquiredUtc` on a live holder never
    frees it; a stale handle's release does not affect a newer holder.
  - **Grants:** a report whose grant command has extra tokens, an untracked
    or foreign manifest or a non-grant verb is refused; a compliant report
    issues no grants; three noncompliant passes fail; the manifest route
    grants from PRJ032 diagnostics.
  - **Carry-over:** a forged patch identity is refused; an upstream path in
    the slice's set is refused, with no change; a non-inert path claimed inert
    is refused; a rebase conflict aborts with no change; a non-inert upstream
    reruns the full profile; chained rebases keep the original review and
    evidence identities; a changed standard refuses review carry-over.
- `harness-test` and `truth` pass.

## Tests

`pwsh ./tools/buk.ps1 harness-test` (self-tests in `tools/`).

## Documents and ledgers to update

- `development/validation-policy.md`: slot, grants, carry-over rules and the
  inert-path list.
- `development/slice-review-policy.md`: review carry-over, and the tier C row
  for `development/validation-policy.md`.
- `CONTEXT.md` and `.claude/skills/buk-slice/SKILL.md`: workflow.
- `roadmap/roadmap.md`, `roadmap/slices/README.md`: the lane H row.
- `development/decision-log.md`: HF1–HF6.

## Flagship use

None (harness).
