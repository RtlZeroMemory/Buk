# SPLIT-SOURCE-WRITE-001: a live `SplitAtMut` half keeps its source borrowed

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, partitions) |
| Depends on | MEMORY-SAFETY-002 |
| Unblocks | sound span partition algorithms |
| Decisions | P1, OG1, DG1 |
| Profile | stdlib-core |
| Status | queued (P1: wrong code) |

Lands standalone together with [TAKE-VIEW-RETURN-LOAN-001](TAKE-VIEW-RETURN-LOAN-001.md), ahead of [MEMORY-SAFETY-003](MEMORY-SAFETY-003.md), because P1 wrong-code fixes do not wait for the borrow-checker program (decision BM1; moved by WAVE3-CLOSE-001).

## Goal

A half produced by `SplitAtMut` (and every other partition of a span) keeps the
span's own source borrowed while the half is live.

## Why now

Found by MEMORY-SAFETY-002's evidence reviewer (round 1, F4); it reproduces on
main before that slice. The live exclusive half observes a direct write of the
array the span borrows:

```buk
var a: [u8; 4] = [42; 4];
var v = a.AsMutableSpan();
let (h, t) = v.SplitAtMut(2);
a[0] = 7;
let item: u8 = match h.GetChecked(0) { .None => 9, .Some(value) => value, };
return i32.From(item) + i32.Truncate(t.Count());
```

It builds and exits 9 (the write is visible through `h`); a `t` variant with
`a[2] = 7` exits 7. The same shape through `v[1..]` is rejected with SEM202.

## Acceptance

- Both variants are SEM202 at the write of `a`; the `v[1..]` form stays SEM202.
- The same through `GetDisjointMut` and a `MutableSpan` iterator's `Next`.
- Writing `a` after both halves' last use still runs (exit 42).
