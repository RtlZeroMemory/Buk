# ITER-TERMINAL-001: iterator terminals and span algorithms

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | ERROR-COMPOSE-001 (failure sets); DECL-VIEWS-001 (`Sort`, `SortBy` and `BinarySearch` are Span methods declared in Kernel); CAPSULE-PRIVATE-DISPATCH-001 and the import-once part of COMPILER-CACHE-001 (capacity rule, SB15). The cross-lane items are in the roadmap table. |
| Unblocks | idiomatic aggregation in FLAGSHIP-001 |
| Decisions | IT7, IT10, IT9, IT1–IT5, D2, P2, P5, SB1, SB15 |
| Profile | stdlib-core |
| Status | queued |

## Goal

The one Iterator gets the terminals programs use daily, and spans get sorting
and search. Today only `Collect` exists as a terminal (the `Iterator` interface
in `lib/Std.Kernel/src/kernel.buk`), and a fixture named "filter-map-fold" folds
by hand.

## Why now

Aggregation (`Fold`, `Count`, `Sum`, `Min`/`Max`) is what the flagship does
with every sequence. Terminals need only failure sets, not opaque results, so
they land before the adapters (IT7).

## Scope

- Terminals on `Iterator`: `Fold`, `Count`, `Any`, `All`, `Find`, `Position`,
  `Last`, `Min`/`Max` (requires `Ord`), `Sum` (integers; floats after
  FLOAT-001, with a design note on overflow: checked, panics).
- Callback modes (IT10): `Fold` takes the accumulator and the item by Take and
  returns the new accumulator; the predicates of `Any`, `All`, `Find` and
  `Position` observe the item by Look. Lambda parameter modes are inferred from
  the expected callable type; Copy-item call sites need no annotation.
- Terminals rely on the fused contract (IT9): a failure ends the aggregation
  and is propagated; they do not call `Next` again after `None` or a failure.
- Failure is `Self.Error | CallbackError` (terminals without a callback:
  `Self.Error`). Execution is Direct when the source is Direct (D2). Terminals
  aggregate without materializing and allocate nothing.
- Resource-bearing items: early-exit terminals (`Find`, `Any`, `All`,
  `Position`) handle residual obligations per `language/iteration.md`
  (discharge or return the residual iterator).
- `Sort`/`SortBy`/`BinarySearch` on `MutableSpan[T]`/`Span[T]`: stable merge
  sort with caller-supplied scratch storage, or unstable pdqsort; decide in the
  slice and state the allocation behavior.

## Out of scope

- Adapters (ITER-ADAPT-001).
- Generator bodies (CORE-GENERATOR-001).

## Design notes and known code sites

- The `Iterator` interface and `Collect` are in `lib/Std.Kernel/src/kernel.buk`;
  terminals are interface default members beside `Collect`.
- Early-exit residual handling follows the existing `Collect` MustDrop policy
  road in `language/iteration.md`.

## Acceptance

- Behavior tables for each terminal: empty, one, many, early exit.
- Fallible sources and fallible callbacks propagate the right member of
  `Self.Error | CallbackError` at the right element; a `Never` source with an
  infallible callback is infallible.
- `Fold` over MustDrop items takes each item and the accumulator and returns
  the new accumulator with no leak and no double discharge; a `Find` predicate
  that tries to take the item is rejected.
- Direct sources give Direct terminals (no `await` once EXEC-ERGO-001 has
  landed; before that, the current `await` rules apply); suspending sources
  work under `await`.
- `Sum` overflow panics (checked arithmetic); `Min`/`Max` and `Last` of an
  empty iterator are `None`.
- MustDrop items: no leak and no double discharge on early exit.
- Sort: stability (if stable), comparator failure propagation, empty and
  one-element spans; BinarySearch found, not found and insertion point.

## Tests

Corpus run and compile-fail cases; extend `IteratorTests` natively.

## Documents and ledgers to update

`language/iteration.md` (the implemented terminals list), `std/collections.md`,
`status/stdlib-capabilities.json`.

## Flagship use

Aggregation in the flagship's summary pass (`Fold`/`Sum`/`Max` over records).
