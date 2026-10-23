# BORROW-CLOSEOUT-002-C11-001: give the four unassigned internal errors to BORROW-CLOSEOUT-002

| Field | Value |
| --- | --- |
| Lane | C (documents only) |
| Minimum review tier | A (roadmap and decision-log documents; the harness computes the floor) |
| Depends on | [BORROW-PROGRAMME-CLOSEOUT-DOCS-001](BORROW-PROGRAMME-CLOSEOUT-DOCS-001.md) landed at `036b7c5a9` |
| Unblocks | [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) with member C11 |
| Decisions | CLOSEOUT-NEXT3 (owner, 23 October 2026, on the coordinator's recommendation) |
| Profile | docs |
| Status | in progress |

## Goal

The four internal errors that the Final Borrow Checker programme found, and proved pre-existing
outside its own code, get an owner: BORROW-CLOSEOUT-002, as member C11. The Std rewrite then starts on
a compiler with no known internal error.

| Error | Stub |
| --- | --- |
| CMP001 | BINDER-PARALLEL-REPLAY-001 |
| HIR023 | CLOSURE-ENV-CONSTRAINTS-001 |
| MIR056 | OPAQUE-VIEW-TAKE-STORE-001 |
| MIR032 | MATCH-BORROWED-MOVE-OUT-001 |

## Scope

- `roadmap/slices/BORROW-CLOSEOUT-002.md`:
  - the Decisions row and the member list;
  - the Goal sentence on internal errors;
  - a new section `### C11`, with the four rows, the done-when and the reason;
  - the review plan's soundness surface;
  - the census-list member range;
  - C2's test-adequacy bullet, which now points CMP001 and HIR023 to C11 (one owner).
- The four stubs: Status only. Each stays the owner of its goal, evidence and done-when.
- `roadmap/roadmap.md` and `roadmap/slices/README.md`:
  - the stubs' annotations in the L2, C and G lane rows now point to C11;
  - the Delivery order row (2b) and the lane C rows name CLOSEOUT-NEXT3 and C11.
- `development/decision-log.md`: the row CLOSEOUT-NEXT3.

Out of scope:
- the census rows' `owner` strings in `census.json` (C11 reassigns them by script, with the ledger
  run as evidence);
- every `status/*.json` file;
- compiler code and tests.

## Acceptance

- `pwsh ./tools/buk.ps1 check` passes.
- `validate -Profile docs` passes.
- No changed path is a census `sourceFiles` entry.
- No new capability or qualification claim.
