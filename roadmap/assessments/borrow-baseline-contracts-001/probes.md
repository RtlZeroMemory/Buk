# C28 source probe disposition

Every source below is a bounded shape. Its bootstrap header is an intended
oracle until valid-source execution establishes today's verdict. The first L4
run failed parsing in all nine sources because `view` is a reserved identifier;
those original diagnostics are retained in [L4](evidence/l4/capture.json).
The coherent rename to `element` changes no borrowing mechanism. Current
borrow/native classifications remain pending.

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
| `run/borrow-baseline/get-or-insert-found.buk` | Terminal found return; no root write while returned token is used. Token Set and backing read must yield 42 | `fail/borrow-baseline/get-or-insert-live-view-write.buk` keeps a found token live over the same root write | Pending valid execution |
| `run/borrow-baseline/get-or-insert-missing.buk` | Lookup is absent; write precedes new token. Token Set and backing read must yield 42 | Same live-view-write sibling | Pending valid execution |
| `run/borrow-baseline/get-or-insert-option-join.buk` | Some arm returns its token; None arm has no token and writes before borrowing anew. Both booleans contribute to native 42 | Same live-view-write sibling; this candidate requires absence/branch correlation beyond the terminal spelling | Pending valid execution; any safe rejection stays census-open |
| `fail/borrow-baseline/get-or-insert-live-view-write.buk` | Actual Some token's later Get observes its backing after an overlapping root write, which must be rejected | Found/missing/Option-join sources end or exclude the earlier token before writing | Pending valid execution; SEM202 header is a hypothesis |
| `run/borrow-baseline/conditional-reborrow-ended.buk` | Child Set ends before parent write; both branch booleans contribute to native 42 | `fail/borrow-baseline/conditional-reborrow-live.buk` moves the write before the child's later Get | Pending valid execution |
| `fail/borrow-baseline/conditional-reborrow-live.buk` | Child is used after parent writes the same element, which must be rejected | Ended child sibling and disjoint-field control | Pending valid execution; SEM202 header is a hypothesis |
| `run/borrow-baseline/conditional-reborrow-loop-ended.buk` | Option child crosses a backedge; next iteration reads it before final parent write. Old value plus backing write yields 42 | `fail/borrow-baseline/conditional-reborrow-loop-carried.buk` writes before the next iteration's child read | Pending valid execution; any safe rejection stays census-open |
| `fail/borrow-baseline/conditional-reborrow-loop-carried.buk` | A child retained into the next iteration is live across the parent's overlapping write, which must be rejected | Loop-ended sibling places final write after the child read | Pending valid execution; SEM202 header is a hypothesis |
| `run/borrow-baseline/conditional-reborrow-disjoint.buk` | Live Left child and Right write refer to distinct fixed struct fields; both branch booleans contribute to 42 | Same-element conditional-live sibling | Pending valid execution |

Any safe rejection requires the complete actual diagnostics, this named contract
argument and its unsafe sibling to remain available to INT/CENSUS. The mechanism
verdict remains unresolved until owning facts distinguish a REPAIR from a NEW
correlation mechanism. An unsafe acceptance is reported immediately. Neither
case permits a compiler verdict change in this member.
