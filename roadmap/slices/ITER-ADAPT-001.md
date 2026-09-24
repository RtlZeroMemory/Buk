# ITER-ADAPT-001: common iterator adapters and terminals

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | none; EXEC-ERGO-001 removes `await` at call sites when it lands |
| Unblocks | FLAGSHIP-001, idiomatic data processing, ERROR-COMPOSE-001 (adapter consumers) |
| Decisions | P2, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

The one Iterator gets the adapters and terminals programs use daily. Today only
`Map`, `Filter`, `MapError` and `Collect` exist
(the `Iterator` interface in `lib/Std.Kernel/src/kernel.buk`), and a fixture named "filter-map-fold"
folds by hand.

## Scope

- Terminals: `Fold`, `Count`, `Any`, `All`, `Find`, `Position`, `Last`,
  `Min`/`Max` (requires `Ord`), `Sum` (integers; floats after FLOAT-001, which
  also needs a design note on overflow: checked, panics).
- Adapters: `Enumerate`, `Zip`, `Take`, `Skip`, `TakeWhile`, `SkipWhile`,
  `Chain`, `FilterMap`, `Peekable` (if the relation model admits it).
- `Sort`/`SortBy`/`BinarySearch` on `MutableSpan[T]`/`Span[T]` (stable merge sort
  with caller-supplied scratch storage, or unstable pdqsort; decide in the gate
  and state the allocation behavior).
- Each adapter carries correct execution (Direct when its sources are Direct),
  failure merging (existing strict rules until ERROR-COMPOSE-001) and relations.
- Resource-bearing items: early-exit terminals (`Find`, `Any`) handle residual
  obligations per `language/iteration.md` (discharge or return the residual
  iterator).

## Acceptance

- Behavior tables for each adapter (empty, one, many, early exit).
- Fallible sources propagate failure at the right element.
- Suspending sources work under `await for`.
- MustDrop items: no leak and no double discharge on early exit.

## Tests

Corpus run cases; extend `IteratorTests` natively.

## Documents and ledgers to update

`language/iteration.md` (the implemented adapters list), `std/collections.md`,
`status/stdlib-capabilities.json`.

## Flagship use

Aggregation pipelines.
