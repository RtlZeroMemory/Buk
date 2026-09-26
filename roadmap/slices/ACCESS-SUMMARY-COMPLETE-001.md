# ACCESS-SUMMARY-COMPLETE-001: a callee's access summary names every place it may change

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (access summaries, borrow solver) |
| Depends on | MEMORY-SAFETY-001 |
| Unblocks | VIEW-WRITE-001 (its writes through local exclusive views of parameter places need these accesses) |
| Decisions | P1, OG1, OD2b; `language/borrowing.md` (Access summaries, the disjoint-field rule) |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-002](MEMORY-SAFETY-002.md) (member 1); lands only as part of it.

## Goal

A Change argument conflicts with every live loan of a place that the callee may
write, as `language/borrowing.md` (Access summaries) requires. The inferred
summary of a body-bearing function records every write it performs on a
parameter place, including writes nested inside an assignment target and the
creation of an exclusive view of a parameter place.

## Why now

MEMORY-SAFETY-001's loans reviewer (round 2, F1) found that the inferred
summary (`FunctionSummaries.inferAccessSummary`) drops Change accesses:
- the index subexpressions of an assignment target are never walked, so
  `buffer.Other[Wipe(change buffer.Bytes)] = 5` inside a `change buffer`
  callee loses the nested `change buffer.Bytes`. With the element place
  summarized precisely, a caller's live view of `buffer.Bytes` survives the
  call and sees the write (the program exited 230 on the MEMORY-SAFETY-001
  candidate, which therefore reverted the precise element place);
- creating an exclusive view of a parameter place (`AsMutableSpan`,
  `GetMutChecked`, `GetDisjointMut` and friends) is recorded as a Look, so the
  writes that VIEW-WRITE-001 makes expressible through that view are missing
  from the summary.

## Scope

- Walk the index subexpressions of an assignment target, and a computed target
  root.
- Record the creation of an exclusive view (and every other exclusive borrow
  operator) of a parameter place as `AccessChange`.
- Summarize an element write as a change of its whole array (summary paths
  name fields only), keeping the disjoint-field rule.
- The summary is inferred once and projected, so source-free imports get the
  same accesses.

## Acceptance

- The three Change-argument live-loan fail cases that MEMORY-SAFETY-001 removed
  with its revert are restored and pass:
  `sequenced-lend-change-{argument,field,self}-live-loan`; so does the
  source-free case 8 of `NativeCallableTests` (an imported `Set` followed by a
  live imported `View`).
- `fail/memory-safety/sequenced-lend-change-index-call-live-loan.buk`: the
  `Wipe(change buffer.Bytes)` shape is SEM202 at the caller's call.
- A caller's live loan of a parameter field conflicts with a Change argument
  whose callee creates an exclusive view of that field (a direct call and a
  `change self` method).
- A write to a disjoint field of the same Change argument still builds and runs
  (disjoint-field rule).
- A source-free import of such a callee gives the same SEM202.
- Every mutating operator changes its receiver in the summary, through one
  classification shared with closure capture inference (`BoundFlow.changedReceiver`):
  `List.Reserve` and `AddReserved` through a Change parameter are SEM202 at the
  caller while a view of the List is live.
