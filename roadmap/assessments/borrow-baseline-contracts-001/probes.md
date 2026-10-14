# C28 source probe disposition

Every source below is a bounded shape. Valid-source L7 execution established
six native acceptances (exit 42), two SEM202 rejections and one earlier SEM123
binding rejection. The first L4
run failed parsing in all nine sources because `view` is a reserved identifier;
those original diagnostics are retained in [L4](evidence/l4/capture.json).
The coherent rename to `element` changed no borrowing mechanism. The original
SEM202 hypothesis for the loop-carried case failed in [L7](evidence/l7/comparison.json).
Its exact observed SEM123 header passed the [one-case recheck](evidence/l7-delta/result.json).

[Borrowing](../../../language/borrowing.md), opening loan/liveness rules, owns
the safety argument: overlapping exclusive loans forbid writes, loans end at
their last reachable use, backedges preserve later uses, and distinct struct
fields are separate places. The precise conservative CFG may-liveness scope
is independent of the older paragraph's general conditional-correlation claim.
Arrays' [index/MutView rules](../../../language/arrays.md#indexing-mutation-and-ownership)
own the non-owning Copy-element Get/Set operations. No source uses raw addresses,
ownership fabrication, trusted bypasses or resource-bearing elements.

| Source relative to `tests/corpus` | Intended safety / behavioral oracle | Unsafe sibling / boundary | Current disposition |
| --- | --- | --- | --- |
| `run/borrow-baseline/get-or-insert-found.buk` | Terminal found return; no root write while returned token is used. Token Set and backing read must yield 42 | `fail/borrow-baseline/get-or-insert-live-view-write.buk` keeps a found token live over the same root write | Accepted; native 42, L7 |
| `run/borrow-baseline/get-or-insert-missing.buk` | Lookup is absent; write precedes new token. Token Set and backing read must yield 42 | Same live-view-write sibling | Accepted; native 42, L7 |
| `run/borrow-baseline/get-or-insert-option-join.buk` | Some arm returns its token; None arm has no token and writes before borrowing anew. Both booleans contribute to native 42 | Same live-view-write sibling; the result is limited to this exact Option/match spelling | Accepted; native 42, L7 |
| `fail/borrow-baseline/get-or-insert-live-view-write.buk` | Actual Some token's later Get observes its backing after an overlapping root write, which must be rejected | Found/missing/Option-join sources end or exclude the earlier token before writing | Rejected; exact single SEM202 corpus assertion passed, L7 |
| `run/borrow-baseline/conditional-reborrow-ended.buk` | Child Set ends before parent write; both branch booleans contribute to native 42 | `fail/borrow-baseline/conditional-reborrow-live.buk` moves the write before the child's later Get | Accepted; native 42, L7 |
| `fail/borrow-baseline/conditional-reborrow-live.buk` | Child is used after parent writes the same element, which must be rejected | Ended child sibling and disjoint-field control | Rejected; exact single SEM202 corpus assertion passed, L7 |
| `run/borrow-baseline/conditional-reborrow-loop-ended.buk` | Option child crosses a backedge; next iteration reads it before final parent write. Old value plus backing write yields 42 | `fail/borrow-baseline/conditional-reborrow-loop-carried.buk` writes before the next iteration's child read | Accepted; native 42, L7 |
| `fail/borrow-baseline/conditional-reborrow-loop-carried.buk` | Intended overlapping write precedes next iteration's child use; the moving match also retires outer `held` without restoration on a continuing path | Loop-ended sibling returns from the path that consumes `held` | Rejected earlier by SEM123 binding; borrow-backedge reach unresolved. Exact SEM123 @13:5 header passed one-case recheck |
| `run/borrow-baseline/conditional-reborrow-disjoint.buk` | Live Left child and Right write refer to distinct fixed struct fields; both branch booleans contribute to 42 | Same-element conditional-live sibling | Accepted; native 42, L7 |

Any safe rejection requires the complete actual diagnostics, this named contract
argument and its unsafe sibling to remain available to INT/CENSUS. The mechanism
verdict remains unresolved until owning facts distinguish a REPAIR from a NEW
correlation mechanism. An unsafe acceptance is reported immediately. Neither
case permits a compiler verdict change in this member. No safe rejection or
unsafe acceptance was observed in these nine shapes. The SEM123 earlier gate
follows [ownership's loop rule](../../../language/ownership.md) and
`BodyState.finishLoop`; it does not establish SEM202 or borrow-backedge coverage.
The recheck retains complete human/CLI JSON/service DTO: stage `binding`, range
start 354/length 261, 13:5 through 22:6, message "loop body cannot retire an outer
binding", and empty related/advice lists. The previous header/source/failure are
retained unchanged. New supplemental full-route capture in the two unchanged
SEM202 C28 cases awaits integration's affected run; their earlier strict corpus
ID/count assertions remain valid at their original tuple.
