# CALLABLE-RESULT-BACKING-001: backing through nested callable results

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Status | queued precision follow-up; not implemented by qualification |
| Depends on | supported-core qualification; exact further dependencies set by the subsequent roadmap reconciliation |
| Canonical owners | BA2, `language/callables.md`, `language/borrowing.md`, `compiler/borrow-solver.md`; `BorrowCalls.closureEnvironmentPlaces`/call-result origin recovery, `BorrowExports`, `BorrowIssue` and statement temporary recovery |

The RR45 expression `IdS(Call(|| b.Bytes.AsSpan()))` nests a generic callable
result in a computed Look argument. The compiler conservatively reports
SEM354 because the outer call cannot recover the closure's borrowed capture
backing through the intervening result. This is a precision limitation, not a
language ban on returning a view into borrowed captures.

Retain the original
[RR45 probe](../assessments/borrow-re-review-2026-09-probes/rr45-generic-callable-result-nested-argument.buk)
and its oracle. Qualification's original S3 plan also selected
`generated/pairs/m-gcall-idfn-write-if-before-same.buk` (read before write:
intended accept42) and
`generated/pairs/m-gcall-idfn-change-while-after-generic.buk` (live view then
GPoke: intended rejectSEM202). Both reproduce SEM354 on PR59 and qualification.
Their exact input/result identities remain in the
[qualification evidence](../assessments/borrow-qualification-001/evidence.json).
The generator excludes the mechanism `C=gcall,K=idfn`, including its twins,
from admitted coverage. Exclusion does not implement this feature.

Repair one canonical result-source recovery mechanism. Preserve borrowed
Look/Change capture dependencies through nested/direct calls, locals, aggregate
carriers and package boundaries. Distinguish them from actual owned/Copy
capture storage whose temporary environment ends; no arbitrary temporary
lifetime extension, syntax exception or duplicate relation algorithm.

Required controls: original and generated read-before-write cases execute42;
live backing mutation rejectsSEM202; direct-call and named-carrier neighbors
agree; actual owned/Copy environment-backed escape stays rejected; transferred
captures retain backing and cleanup; empty/unavailable public contracts remain
distinct. Add source-free generic/callable neighbors and fresh/reused edited
result-source verification where affected. Observe actual bytes and exactly-once
cleanup/reclaim when claimed. Removing the generator exclusion requires this
behavioral evidence and the appropriate independent reviews.

This item does not alter the immediate order INFER-CALL-ANCHOR-001,
CALLABLE-THUNK-LINK-001, REVIEW-TIERS-001 and the trimmed MEMORY-SAFETY-003 work,
or any parked/frozen gate. The later owner roadmap pass places it among the
remaining precision work.
