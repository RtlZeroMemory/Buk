# QUEUE-001: `Queue`, `Deque`, `PriorityQueue` and `BitSet`

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | RAWSTORAGE-001, HASHMAP-001 (lane order: new containers after the first RawStorage consumer); CAPSULE-PRIVATE-DISPATCH-001 and the import-once part of COMPILER-CACHE-001 (capacity rule, SB15) |
| Unblocks | breadth-first work lists, schedulers, top-k selection, dense flag sets |
| Decisions | SB11, SB15, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

The remaining ordinary collections of [collections](../../std/collections.md)
exist in Buk on `RawStorage`: `Deque[T]` (ring buffer), `Queue[T]` (a thin FIFO
over Deque), `PriorityQueue[T]` (binary heap over `Ord`) and `BitSet`.

## Why now

SB11 phase 3 implements new containers in Std first. Deque exercises
RawStorage's wrap-around views, which List does not.

## Scope

- Construction with `in:` storage and a captured `Discharge` policy, shared
  collection vocabulary (Add, Remove, Pop, Iter/Mut/IntoIter, Reserve).
- Deque front and back operations; `AsSpans` returning the two contiguous
  halves.
- PriorityQueue ordered by `Ord`, with a comparator variant only if the
  charter's API grammar admits it.
- BitSet with fixed and growable capacity.

## Out of scope

Concurrent queues (Runtime channels).

## Acceptance

- Wrap-around at capacity, growth preserving order, empty and one-element
  boundaries.
- MustDrop elements are discharged exactly once on abandonment.
- Allocation failure returns ownership (`Rejected`).

## Tests

Native tests and corpus run cases.

## Std use

None expected; Runtime's internal queues may adopt Deque later.

## Adoption list

None yet.

## Documents and ledgers to update

`std/collections.md`, `status/stdlib-capabilities.json`.

## Flagship use

A work list, if the flagship walks directories.
