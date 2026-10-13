# FIELD-STORE-LOAN-001: a view stored into a local holder's field carries its loans

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solve, memory safety) |
| Depends on | BORROW-PRECISION-CLOSEOUT-001 (PR69); proposed programme: BORROW-SOLVER-HARDEN-001 |
| Unblocks | precise local holder stores (groups 4 and 5 of the borrow precision queue) |
| Decisions | BA1, BA10, the PR69 coordinator ruling of 8 October 2026 (gated deferral) |
| Profile | stdlib-core |
| Status | queued |
| Deferral verdict | NEW (a field-store loan mechanism); ERA1 final review ruling D6 (9 October 2026) |

> **Programme (proposed, BORROW-FINAL-PLAN-001):** Proposed Final Borrow Checker Sprint 2 (see [programme plan](../borrow-final-plan.md); audit claim C14). Programme order adds BORROW-SOLVER-HARDEN-001 before this slice; acceptance unchanged, with one correction found by the audit: `fail/box-take/assign-field-write` must move to SEM202 at the write under this slice's own mechanism, not keep SEM351.

## Goal

Storing a view into a field of a local holder (`h.S = a.AsSpan()`,
`o.In.Span = h.Span`) is admitted when the holder does not escape. The stored
view's loans then live on the holder's field place, so a later conflicting write
to the source is reported as SEM202 at that write.

## Why

Today `BorrowForwarding.rejectEscapingStores` (its `| None -> [local …]` arm)
rejects every view stored into a field of a local holder with SEM351, as an
escape. The rule is conservative and sound: the borrow solve does not carry the
stored value's loans onto the holder's field place.
- A whole-local assignment carries them, through `MirStoreRecovery` reaching
  stores.
- A field store does not.

Dropping the rule alone is unsound. In PR69 run `6cf9642e` it accepted three
programs that must be rejected (see "Negatives").

## Mechanism

1. `MirStoreRecovery`: a store into a field place of a local holder records a
   reaching store for that field place, with the stored value's loans. A later
   read of the field (or of the whole holder) inherits them, as a whole-local
   assignment's reaching store does. An overwrite of the field kills the old
   field's loans at the store point.
2. `BorrowSolve`: the loans issued for the stored value stay live while the
   holder's field place (or any read of it) is live, using the existing
   liveness of the holder place. No new lifetime pass.
3. `BorrowForwarding.rejectEscapingStores`: the local-holder arm then rejects
   only a store whose holder itself escapes (a result, a failure payload, a
   store into a non-local place, a capture that outlives the source). The
   escape diagnostics stay SEM351.

## Cases (exact outcomes at PR69)

These cases fail the same way with the PR66 bukc and with PR69 HEAD. Each is
pinned at today's conservative outcome, with a header that names this slice.

| Case (PR69 location) | Today | Acceptance |
| --- | --- | --- |
| fail/borrow-precision/g4b2b4-field-store-product-valid | SEM351 @12:180 | back to run/, exit 42 |
| fail/borrow-precision/g4b2b4-field-store-token-valid | SEM351 @11:180 | back to run/, exit 42 |
| fail/borrow-precision/carrier-change-rearranges-field | SEM351 @16:5 | back to run/, exit 42 |
| fail/borrow-precision/box-take-assign-field-valid | SEM351 @16:5 | back to run/, exit 42 |
| fail/borrow-precision/field-carrier-source-still-live | SEM351 @13:5 | SEM202 at the write `a[0] = 7` |
| fail/borrow-precision/carrier-change-rearranges-field-live | SEM351 @16:5 | SEM202 at the later conflicting write |
| roadmap/assessments/borrow-re-review-2026-09-probes/rr19a-view-field-store-local-var | SEM351 (census) | exit 42 |
| roadmap/assessments/borrow-re-review-2026-09-probes/rr19b-view-field-store-fresh | SEM351 (census) | exit 42 |

## Negatives that must stay rejected

Run `6cf9642e` (PR69, the field-store rule dropped) accepted these, unsoundly:
- fail/box-take/assign-field-write;
- fail/borrow-fix-g4b2b4/g4b2b4-field-store-product-holder-live;
- fail/borrow-fix-g4b2b4/g4b2b4-field-store-token-holder-live.

Each must stay rejected. `fail/box-take/assign-field-write` reports SEM202
at the later conflicting write under this mechanism (its loan then exists;
corrected by BORROW-FINAL-PLAN-001 — the earlier "current diagnostic"
wording contradicted the two SEM202 rows above); the two holder-live cases
keep SEM351/SEM117 as pinned today, and the holder-escape cases (a holder
returned, stored in a non-local place or captured past its source) must
stay SEM351.

## Acceptance

- The four run rows above move back to `run/` and exit 42.
- The two fail rows report SEM202 at the later conflict.
- The three negatives and every holder-escape case stay rejected.
- The borrow corpus and the 291 PR69 F# rows show no other change.
