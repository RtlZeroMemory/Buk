# SPAN-INDEX-VIEW-COPY-001: HIR054 for a Copy read through an indexed span element view

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | reading a Copy field through `items.AsSpan()[0].State.Get()` |
| Decisions | none yet |
| Profile | foundation |
| Status | queued (bug stub) |

## Goal

`items.AsSpan()[0].State.Get().Value` compiles or is rejected with a user diagnostic; it never
fails consumer verification.

## Problem

FINAL-CONFREF r1 (outside its surface; confirmed on the candidate) found that the expression
passes the front end and then fails consumer verification with `HIR054 invalid Copy read
through View` (exit 2, infrastructure). `items` is a `List` of a struct whose `State` field is
a `Shared[T]`; the span element is a view, and the Copy read of `Value` through the shared
claim's `Get()` is not admitted by HIR verification although binding accepted it.

## Scope

- Reproduce with a corpus case; decide whether the read is valid (binding and HIR must agree);
  fix the owner of the disagreement.
- Regression in `tests/corpus/`.
