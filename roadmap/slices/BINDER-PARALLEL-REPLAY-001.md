# BINDER-PARALLEL-REPLAY-001: a parallel body merge replays a type its target already holds

| Field | Value |
| --- | --- |
| Lane | C |
| Owner | lane C (parallel body binding: `BinderNodes.mergeTask` / `replayCore`, `LayerMap`) |
| Minimum review tier | B |
| Depends on | [BORROW-QUALIFY-001](BORROW-QUALIFY-001.md) landed |
| Decisions | rulings BP-R257 (c), BP-R257e (21 October 2026) |
| Profile | stdlib-core |
| Status | absorbed into [BORROW-CLOSEOUT-002](BORROW-CLOSEOUT-002.md) as member C11 (decision CLOSEOUT-NEXT3, 23 October 2026); this file keeps the goal, evidence and done-when |

## Goal

Merging a body bound in parallel never adds a layer-table entry the target already holds.

## Why

A program with a generic template `FillView[I](change iterator: I, change items: List[I.Item]):
Span[I.Item] fails I.Error` and a second body using `Span[Resource]`/`List[Resource]` fails, in both
verification modes and with a fresh cache, with `CMP001 System.ArgumentException: An item with the
same key has already been added. Key: TypeId 231` at `LayerMap.Add` <- `BinderNodes.replayCore`
(`applyEntry`) <- `mergeTask`. It reproduces identically on landed main 6560eba58; `BinderNodes.fs`
and `LayerTable.fs` are unchanged in 6560eba58..d23d90e63. With `BUK_JOBS=1` the program binds and
reaches its real verdict, so the fault is the merge of a created entry whose counterpart an earlier
merged body already created (`skipWrites` reads only spelled entries). Fail-closed; no wrong code.
Census row `internal-error/binder-parallel-replay-duplicate-type` (unassigned); probe
`roadmap/assessments/borrow-final-ice-001/probes/binder-parallel-replay-span-open-item.buk`.

## Done when

The probe binds at the default job count with the same verdict as `BUK_JOBS=1` (native 42 and an
oracle build 42 on a tree with BP-R257e); a regression pins the merge; job-count parity holds.
