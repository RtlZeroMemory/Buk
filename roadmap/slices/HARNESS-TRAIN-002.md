# HARNESS-TRAIN-002: attribution, flake quarantine, entry gate and train metrics

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | C (all of `tools/`) |
| Depends on | HARNESS-TRAIN-001 (landed), HARNESS-GRANTS-001, HARNESS-BUILD-ISOLATION-001 |
| Unblocks | unattended trains with more than a few members |
| Decisions | HT1–HT4; W1, W3, HF1–HF5 |
| Profile | foundation |
| Status | queued |

## Goal

Complete the merge train that HARNESS-TRAIN-001 landed as a safety core (HT1):
a red train finds and ejects its culprit by itself, flakes are handled by a
reviewed quarantine that never masks a real failure, the entry gate filters
more before the queue, and the nightly job reads train metrics.

## Why now

After HARNESS-TRAIN-001 a red train stays blocked until the operator reads the
combined evidence and a member leaves. That is safe but needs a person for
every red run, which limits how many members a train can carry.

## Scope

1. **Attribution on red.**
   - Read the failing tests from the combined S3's TRX.
   - Rerun only those tests on single-member trees (the train base plus that
     member alone), each built in its own worktree.
   - Eject every member that reproduces the failure alone, then rerun the
     remainder in full.
   - When no single member reproduces it, the failure belongs to an
     interaction: eject the latest member of the interacting set and continue.
   - The train receipt records every attribution run, its evidence and the
     ejections.
2. **Flake policy.**
   - A failing test is rerun once.
   - A test that then passes is recorded as a flake candidate.
   - Only a reviewed quarantine entry may mask it later. Entries live in a
     tracked file, and each has an owner, a reason and an expiry.
   - A quarantine entry never masks a failure that reproduces (fails on its
     rerun), and an expired entry masks nothing.
   - Quarantined failures still appear in the receipt.
   - Changing the quarantine file is a solo path.
3. **Entry gate.** Add `test -Affected`, the corpus cases the slice touches, the
   strict numeric policy and a dogfood build to the code member's entry gate.
   The member's entry record binds the results.
4. **Metrics summary.** Record queue time, full runs per landing, failure rate
   and attribution cost in a summary file that the nightly job reads, in
   addition to the per-receipt metrics that HARNESS-TRAIN-001 records.

## Out of scope

- Post-merge ("accumulated") S3. It is rejected, because it lets `main` break.
- Cross-clone or CI-hosted trains.

## Acceptance

Hostile self-tests:
- attribution ejects the right member for a single-member failure and for an
  interaction, and the remainder lands after one full rerun;
- a quarantine entry that would mask a real, reproducible failure is refused;
- an expired or unreviewed quarantine entry masks nothing;
- a quarantined flake appears in the receipt;
- the entry gate refuses a member whose affected tests fail.

The end-to-end fixture train covers a red run with automatic attribution.

## Documents and ledgers to update

- `development/validation-policy.md` (merge train: attribution, quarantine,
  entry gate, metrics).
- `CONTEXT.md` and the `buk-slice` skill, where they describe the train.
