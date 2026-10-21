# BORROW-REPLAY-VERSIONED-001: Library-versioned borrow-baseline replay collections

| Field | Value |
| --- | --- |
| Lane | H |
| Minimum review tier | A (test tooling) |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | REPLAY-RECAPTURE1 (rulings BP-R234, BP-R234a) |
| Status | queued (follow-up stub; tooling residual of BORROW-FINAL-INTEGRATION-001) |

## Problem

`BorrowBaselineReplayConsumerTests` consumes a retained replay-path-repair collection whose
inputs bind the library tree (`libraryInputSha256`). Any Std edit, such as the Std.Kernel
`Collect` contract edit of CRS1, makes the ledger's staleness gate refuse the old observations, so
every library change needs a whole re-capture of the collection. BP-R234a re-captured it once on
the final tree of the Sprints 3-5 integration.

## Verdict

NEW tooling: key each retained collection by the library inputs it depends on, so a Std edit
invalidates only the observations whose inputs changed. The staleness gate stays as strict as it
is (BP-R234: never relaxed).

## Acceptance

An edit of one Std module re-captures only the affected observations; an untouched observation
keeps its hash pin; a stale or forged observation is still refused by the ledger gate.
