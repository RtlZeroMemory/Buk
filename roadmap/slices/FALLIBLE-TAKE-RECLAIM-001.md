# FALLIBLE-TAKE-RECLAIM-001: a fallible Take owner discarded before its failure points

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (published ownership contract, projection schema) |
| Depends on | ERA1-INTEGRATION-001 (the `_ =` owner move, FR1 C1) |
| Unblocks | `_ = owner` as the disposition of a concrete fallible Take owner |
| Decisions | K58 (`_ =` reclaims), the ERA1 final review ruling on FR1 C2 (9 October 2026); a new decision row, proposed and flagged for the owner (it changes the published schema) |
| Profile | stdlib-core |
| Status | queued |
| Deferral verdict | NEW (published disposition vocabulary); ERA1 final review ruling on FR1 C2 (9 October 2026) |

## Goal

A fallible function may dispose of a Take owner whose type is a storage owner by
discarding it with `_ = name;` before its first later failure point:

```buk
func Save(v: i32, take items: List[i32]): i32 fails Problem
{
    _ = items;
    return try Store(v);
}
```

The discard reclaims the owner where its statement ends (ownership.md, the discard
rule), so on every later failure edge the owner is already gone: it is "Committed
before any later failure point" in the sense of the fallible Take law. Today the
function is SEM174, because the published disposition vocabulary has no entry for a
reclaim by the compiler.

## Why

`TakeFailureDisposition` is `Returned | Transferred | Discharged | EnvironmentDischarged
| Committed | Invoked`. Discharged and Committed name a cleanup or consuming function
that HIR re-derives and checks; a List, Box or storage struct has none. Transferred
means the owner survives, which is false here and would mislead the generative-carrier
check (SEM309). The ERA1 integration fixed the discard itself (FR1 C1: the owner moves
into the discard's hidden local and retires) and the generic form with a `fail e`
branch (FR1 C2), and pinned this concrete form at SEM174.

## Mechanism

1. `TakeFailureDisposition` gains `Reclaimed of TypeId`: the owner is a storage owner
   whose explicit `_ =` discard (a statement-end reclaim) completes before the first
   later failure point on that path.
2. Binder (`FunctionSummaries.analyzeParameter`): the discard's hidden-local
   declaration of a retiring whole-parameter transfer records `Reclaimed parameter.Type`.
   Only the discard counts: a move into a named local (`let x = p;`) keeps the owner
   alive at the later failure point and stays SEM174 (ruling FR1 C2, item 1).
3. HIR mirror (`HirCallContracts`): the same derivation and the validity check
   (`Reclaimed typeId` names the parameter's own type, a storage owner without a
   MustDrop root).
4. Imports and capsules: substitution of `Reclaimed` in imported templates, the `.bki`
   codec and the projection cohort.
5. The generative-carrier predicate counts `Reclaimed` as destroyed, like Discharged
   and Committed.
6. A decision row, proposed and flagged for the owner.

## Cases

| Case | Today | Acceptance |
| --- | --- | --- |
| fail/control/discard-take-parameter-before-failure | SEM174 @12:16 | moves to run/, exit 42 |
| fail/control/fallible-take-let-move-unreclaimed | SEM149, SEM174 x2 | unchanged (intended) |
| fail/control/discard-take-parameter-mixed-paths (the generic `fail e` + `_ = e` forms and the concrete `Eat(take l)` + `_ = l` form) | SEM174 x3 (ERA1 FR2 R2-4: an incomplete disposition rejects; FR1 C2 had admitted the generic form) | moves to run/ with a per-path `Reclaimed` beside `Returned`/`Committed`, exit 42 |
| run/control/take-parameter-committed-all-paths | 42 | unchanged |
| fail/control/take-parameter-moved-into-aggregate-mixed-paths (`Eat(take l)` on one path; `let h = H { L: l }` or `let t = (l, 1)` then `try FA(v)` on the other) | SEM174 x2 (ERA1 FR3 R3-1: the dispositions must hold on every path that reaches a failure edge) | unchanged unless `Reclaimed` covers an aggregate's scope-exit reclaim, which this spec must decide |
| run/control/take-parameter-moved-into-aggregate-without-failure (the aggregate move on a path that reaches no failure edge) | 42 | unchanged |

Plus a source-free twin: a library exporting `Save` with the published `Reclaimed`
disposition, consumed from source and source-free, and an HIR test that forges a
`Reclaimed` disposition on a parameter the body does not discard (rejected).
