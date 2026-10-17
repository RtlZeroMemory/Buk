# MATCH-TAKE-TRANSFER-PLACEMENT-001: MIR056 for a take of a match binding in a returned match

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | returning a match whose arm takes its binding |
| Decisions | none yet |
| Profile | foundation |
| Status | closed as not reproducible at ffe430cce, with executed regressions on the TOTAL-MIR member branch of [BORROW-CORE-001](BORROW-CORE-001.md); lands with that sprint ([member matrix](../assessments/borrow-core-001/members/total-mir.md)) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

`return match Make() { .Some(value) => Drop(take value), .None => 0, };` in `Main` compiles or
is rejected with a user diagnostic; it never fails a verifier.

## Problem

FINAL-CONFREF r1 (outside its surface) found `internal compiler error: MIR056 invalid storage
transfer placement` for this shape, identical at the sprint base `efbff990`. `Make()` returns
an `Option` of an owned value and `Drop` takes it. The storage-transfer placement of the
taken binding in a match that is itself the returned value disagrees with what the verifier
expects.

## Scope

- Reproduce with a corpus case; trace the transfer placement lowering writes and the one
  MIR056 checks; fix their one owner.
- Regression in `tests/corpus/` (run case) and a negative neighbour.
