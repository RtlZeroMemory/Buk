# STD-MINMAX-001: generic `Min` and `Max` over `Ord + Copy`

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | GENERIC-COPY-BOUND-001 (the `Copy` predicate bound); STD-KERNEL-001 (landed) |
| Unblocks | bsum PAIN-POINTS #23 (the local `Larger[T]` in `dogfood/bsum/src/output.buk`) |
| Decisions | GC4 (unproven T behind a Look parameter is borrowed), SB7, SB15, P3 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`Std.Kernel.Functions` `Min` and `Max` work for every ordered, copyable
scalar, not only `i32`.

## Why now

`Min` and `Max` take only `i32` today. The flagship needs the maximum of two
`usize` column widths and carries its own `Larger[T] requires T: Ord + Copy`
(PAIN-POINTS #23). GENERIC-COPY-BOUND-001 made the generic form expressible:
returning a Look parameter of type T needs `requires T: Copy` (GC4).

## Scope

- Replace the `i32` `Min` and `Max` with
  `Min[T](left: T, right: T): T requires T: Ord + Copy` and the matching
  `Max`. Ties return `left` for `Min` and `right` for `Max`, or the reverse;
  the spec's implementer picks one, documents it in `std/foundation-api.md`
  and pins it with a test.
- Migrate every first-party use (`lib/`, `dogfood/`, `tests/`) in the same
  slice (SB7), including bsum's `Larger`, which is deleted (P3).

## Out of scope

`Clamp`, `MinBy`/`MaxBy` with a comparison callable, and float ordering
(FLOAT-001 owns partial order).

## Acceptance

- Corpus `run` cases, executed natively: `Min`/`Max` for `i8`, `u8`, `i32`,
  `i64`, `usize`, `Rune` and a user struct that conforms to `Ord` and is
  `Copy`, including equal arguments (the documented tie rule) and the
  minimum and maximum of each signed width.
- Corpus `fail` case: `Min` on a `@move_only` type that conforms to `Ord`
  reports the unsatisfied `Copy` bound at the call.
- A source-free consumer instantiates the projected `Min` for `usize`.

## Documents and ledgers to update

`std/foundation-api.md` (Kernel functions), `status/stdlib-capabilities.json`,
`dogfood/bsum/PAIN-POINTS.md` (#23 resolved).
