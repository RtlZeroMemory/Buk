# SPLIT-SOURCE-WRITE-001: a live `SplitAtMut` half keeps its source borrowed

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, partitions) |
| Depends on | MEMORY-SAFETY-002 |
| Unblocks | sound span partition algorithms |
| Decisions | P1, OG1, DG1 |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slices M1 and M4) |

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

## Added by BORROW-AUDIT-001

The [audit](../assessments/borrow-audit-2026-09.md) (holes H-01, H-02, H-11) ran these on `076f5c1b`; each is an
acceptance case of this slice:
- the half kept live across `Poke(change a)` (exit 7), across a write inside a
  `while` loop (exit 14), and stored in a struct (exit 7), and every access kind
  of the generated matrix (read, write, `change` call, method, whole
  assignment, `take`) through an alias, a closure, `Option`, an identity
  function and a generic: SEM202;
- a write between `var s = a.AsMutableSpan()` and `s.SplitAtMut(2)` while `s` is
  still live (exit 7): SEM202; the split must not delete the source's loans
  (`MirBorrow.collectLoans` 2628-2633, 2762-2767, 2864-2869);
- a `var` alias of a half (`var both = h; a[0] = 7;`, exit 7): SEM202
  (`forwardLoans` 5226-5227);
- two live exclusive subslices `(change ms)[0..3]` and `(change ms)[1..4]`
  (exit 7), and an exclusive subslice live while its source span is read:
  SEM202 (`recoverBorrowValues` 1907 takes the narrowing arm first, so
  `MirMutableSpanSlice` issues no reborrow and no creation write).

Runs as [BORROW-STORY-001](BORROW-STORY-001.md) slice M1.

## Closed by

BORROW-STORY-001 slice M1 (`903f7d29`, holes H-01, H-02, H-11) and slice M4 (`f7486de0`, the identity and generic cells that needed H-04). Remainders (an exclusive subslice kept past its span's scope, source-free variants, affine cells for defer and suspension captures) are in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).
