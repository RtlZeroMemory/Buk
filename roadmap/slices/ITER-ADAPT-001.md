# ITER-ADAPT-001: common iterator adapters with opaque results

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | OPAQUE-RESULT-001 (opaque adapter results), ERROR-COMPOSE-001 (failure sets); overrides of Iterator generic defaults need IFACE-GENERIC-DEFAULT-001; CAPSULE-PRIVATE-DISPATCH-001 and the import-once part of COMPILER-CACHE-001 (capacity rule, SB15) (cross-lane, see the roadmap table) |
| Unblocks | FLAGSHIP-001, idiomatic data processing, CORE-GENERATOR-001's adapter migration |
| Decisions | IT6, IT9, IT10, IT1–IT5, P2, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

The one Iterator gets the adapters programs use daily, and every Std adapter
returns an opaque result (IT6). Today only `Map`, `Filter` and `MapError` exist,
and they return named structs (`MapIterator`, `FilterIterator`,
`MapErrorIterator` in `lib/Std.Kernel/src/kernel.buk`).

## Why now

Pipelines beyond `Map`/`Filter` are written as hand loops. Opaque results keep
the implementer hidden, so the adapters can become generator bodies in
CORE-GENERATOR-001 without an API change.

Note: `Map`, `Filter`, `MapError` and `Collect` are method-generic `Iterator`
slots with default bodies. Until IFACE-GENERIC-DEFAULT-001 lands, a conformance
cannot override them (SEM380, decision IG4); new adapters that are ordinary
defaults are unaffected.

## Scope

- Adapters: `Enumerate`, `Zip`, `Take`, `Skip`, `TakeWhile`, `SkipWhile`,
  `Chain`, `FilterMap`, `Peekable` (if the relation model admits it).
- Every adapter, including the existing `Map`, `Filter` and `MapError`, returns
  `opaque Iterator[Item = …, Error = …]` with relation and execution projected
  (IT6). Delete the named public adapter structs they replace; implementers
  stay private.
- Failure: adapters with a callback compute `Self.Error | CallbackError`;
  `Zip`/`Chain` compute the set of both sources' errors (IT1, IT5). `MapError`
  is the only adapter-level error mapping.
- Each adapter carries correct execution (Direct when its sources are Direct)
  and relations.
- **Fused contract (IT9).** Update the Iterator contract text in
  `language/iteration.md`: once `Next` returns `None` or fails with
  `Iterator.Error`, every later `Next` returns `None`; `Iterator.Error` is fatal
  to the iteration, and recoverable per-item errors are `Result[T, E]` items
  (for example `Map(|line| attempt ParseRecord(line))`). Make the existing
  `Map`, `Filter` and `MapError` fused (done after a callback or source
  failure), make every new adapter fused, and add a fused-contract check to the
  adapter test kit that every Std source and adapter passes.
- **Callback modes (IT10).** `Map` and `FilterMap` callbacks receive the item by
  Take; the predicates of `Filter`, `TakeWhile` and `SkipWhile` observe by Look.
  Lambda parameter modes are inferred from the expected callable type, so
  `|line| Parse(line)` needs no annotation; Copy-item call sites do not change.
- Adapters that override an Iterator generic default member need
  IFACE-GENERIC-DEFAULT-001.

## Out of scope

- Terminals and span algorithms (ITER-TERMINAL-001).
- Generator bodies for the adapters (CORE-GENERATOR-001, IT8).

## Design notes and known code sites

- Today's adapters are `MapIterator`, `FilterIterator` and `MapErrorIterator`
  with their conformances and `Invoke*` helpers in
  `lib/Std.Kernel/src/kernel.buk`; they become private implementers.
- Opaque results come from OPAQUE-RESULT-001; do not add Std-specific
  exemptions to its owners.

## Acceptance

- Behavior tables for each adapter: empty, one, many, early exit; boundary
  cells `Zip` with unequal lengths, `Take(0)`, `Skip` past the end, `Chain`
  when the first source fails (the second is never advanced).
- `Peekable` is admitted only if the relation model can express a peeked item
  held across `Next`; otherwise the slice records the rejection reason and a
  follow-up spec.
- Fallible sources and callbacks propagate the right set member at the right
  element.
- Fused: after `None` or a failure (from the source or a callback), every later
  `Next` of every adapter returns `None`; the test-kit check covers each Std
  source and adapter, including `Map`, `Filter` and `MapError`.
- Per-item recovery through `Result` items: a pipeline mapping with
  `attempt` keeps iterating past a bad item and the consumer counts it.
- `Map` and `FilterMap` accept a MustDrop item by Take and produce a new owned
  value without an adapter-side discharge of the original; a predicate that
  tries to take the item is rejected.
- Suspending sources work under `await for`; Direct sources give Direct
  adapters (no `await` once EXEC-ERGO-001 has landed).
- MustDrop items: no leak and no double discharge on early exit.
- A source-free consumer uses the opaque adapter results from `.bki` with the
  same item, error, relation and execution; no named Std adapter struct appears
  in the public API.

## Tests

Corpus run cases; extend `IteratorTests` natively; source-free projection
tests for the opaque results.

## Documents and ledgers to update

`language/iteration.md` (the fused contract and `Result` items for per-item
errors, the implemented adapters list, callback modes, and adapters as opaque
results rather than ordinary structs), `std/collections.md`,
`status/stdlib-capabilities.json`.

## Flagship use

Record pipelines (`Enumerate`, `Zip`, `FilterMap`) in the flagship.
