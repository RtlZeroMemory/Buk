# ATOMIC-SUB-001: atomic subtraction for every integer width

| Field | Value |
| --- | --- |
| Lane | Era 3 runtime and concurrency (no lane row) |
| Minimum review tier | B requested; the harness floor is C (LLVM, projection and `std/` paths) |
| Depends on | SCALAR-001 (landed; SC6 admits every integer in `Atomic[T]`) |
| Unblocks | readable Std.Runtime counters; ASYNC-FRAMES-001 (async Sprint 2), whose rewritten counters decrement with it |
| Decisions | SC6 |
| Profile | stdlib-core |
| Status | queued (Era 3) |

## Goal

`Atomic[T]` gains `FetchSub` and `Decrement` for every integer width, and
Std.Runtime stops decrementing by adding the usize maximum.

## Why now

SCALAR-001's review noted the gap: after SC6 admitted every integer in
`Atomic[T]`, subtraction is still spelled as a wrapping add of the maximum
value, which hides intent and does not generalize to signed widths.

## Scope

- `FetchSub(value, order)` and `Decrement(order)` on `Atomic[T]` for every
  ordinary integer (i8/i16/i32/i64/isize, u8/u16/u32/u64/usize), wrapping like
  `FetchAdd`.
- Migrate every Std.Runtime (and other first-party) decrement written as
  `FetchAdd` of a maximum constant to `FetchSub`/`Decrement`, and delete the
  constants that existed only for it.

## Out of scope

Other atomic operations; memory-order changes.

## Design notes and known code sites

- `Atomic[T]` is compiler-known: `src/Buk.Semantics/Binding/AtomicBinding.fs`
  binds its operations, `src/Buk.Backend.Llvm/LlvmAtomics.fs` lowers them, and
  HIR/MIR verification and projection rehydration know the operation set. Add
  subtraction beside `FetchAdd` in each of these owners (lowering to the
  existing atomic `sub` read-modify-write), not as a Std wrapper.
- `FetchAdd` decrements in `lib/Std.Runtime/src/` (for example the permit and
  ring counters) are the first-party uses to migrate.

## Acceptance

- `FetchSub`/`Decrement` return the previous value for each width, including
  wrap at the minimum.
- No first-party decrement is written as an add of a maximum value.
- Existing runtime tests pass unchanged in behavior.
- Negative: `FetchSub`/`Decrement` on a non-integer `Atomic[T]` (for example
  `bool`) are rejected.
- Source-free: a consumer compiled against `.bki` uses `FetchSub`/`Decrement`
  with the same behavior (projection rehydration and verifiers admit them).

## Tests

Corpus run cases per width; existing runtime tests.

## Documents and ledgers to update

`std/` atomic documentation, `status/stdlib-capabilities.json`.

## Flagship use

None required (runtime internals).
