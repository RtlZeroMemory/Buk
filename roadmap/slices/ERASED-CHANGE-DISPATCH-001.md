# ERASED-CHANGE-DISPATCH-001: erased interface dispatch with Change authority

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (language semantics, borrow solver, projection) |
| Depends on | MEMORY-SAFETY-001 (callable and interface result contracts, MS-EC1) |
| Unblocks | erased interface slots that return exclusive views of their receiver or of a `change` argument |
| Decisions | MS-EC1, OC3, OD3, OD2b; P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | queued (design gate) |

## Goal

A call through an `erased` interface value may use a slot whose result is an
exclusive view (for example `MutView[T]` or `MutableSpan[T]`) backed by the
erased receiver or by a `change` argument, with the exclusive authority and
backing checked as for a direct call, from source and source-free.

## Why now

MEMORY-SAFETY-001 kept erased dispatch Look-receiver-only (MS-EC1): a shared
result keeps exact backing facts, but a slot whose exclusive result needs Change
authority is rejected at declaration or erasure (SEM193 or SEM201). That is
sound, but it leaves no erased route for mutable lending APIs.

## Design gate

- How an erased object is reborrowed exclusively: whether erasure of a `change`
  place yields a Change-receiver erased value, and how its loan is tracked
  against the erased value's own backing.
- How exclusive result facts of a slot are projected and re-verified for an
  erased call in a `.bki` consumer.
- Whether a Look-held write token (OD2b) passed to an erased slot lends
  exclusive authority through the erased boundary.

## Acceptance

- An erased slot returning an exclusive view of its receiver, and one returning
  an exclusive view of a `change` argument, run natively from source and
  source-free (exit 42), with a conflicting use while the result is live
  rejected as SEM202 on both routes.
- A weakened or dropped exclusive fact in a hostile `.bki` is rejected by
  projection verification.
- MS-EC1's rejection is removed only for the shapes the chosen design admits;
  every other shape keeps a located diagnostic.
