# GENERIC-CALLABLE-RESULT-001: a generic callable's result keeps its borrows

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [BORROW-STORY-001](BORROW-STORY-001.md) slice B3 |
| Unblocks | the BM1 exit criteria |
| Decisions | P1, DG1, OG1 |
| Profile | stdlib-core |
| Status | landed (BORROW-STORY-001 slice B3) |

## Goal

A callable whose result type is a type parameter is read by EL1 as a missing fact, not as independence, in every layer, so an instantiation whose result borrows keeps the borrow at the caller; the escape and callable-parameter forms give user diagnostics.

## Why now

Found by [BORROW-AUDIT-001](../assessments/borrow-audit-2026-09.md) (hole H-10, H-20), run on `076f5c1b`; owned by no
spec. P1: it is wrong code, so it lands before BORROW-SPLIT-001 (BM1).

## Reproduction

```buk
module Main;
func ReadS(s: Span[u8]): u8 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; }
func Apply[T](f: func(s: T): T, s: T): T { return f(s); }
func Id(s: Span[u8]): Span[u8] { return s; }
export func Main(): i32
{
    var a: [u8; 4] = [42; 4];
    let v = Apply(Id, a.AsSpan());
    a[0] = 7;
    return i32.From(ReadS(v));
}
```

## Likely owner

`BorrowClassifier`'s `isParameter` is `fun _ -> false` in `HirModel.fs:465`, `MirParameterPassing.fs:90` and `DeclarationCompletion.fs:2458` (real only at `BodyBinding.fs:862`), and `HirRelations.fs:782` gives an empty summary to results outside the relation-type set, which excludes type parameters; the application inherits the template's empty summary. `compiler/borrow-solver.md` says a path without a reading reaches MIR only through a substituted contract and is then loaned conservatively.

## Acceptance

| Case | Expected |
| --- | --- |
| the reproduction (exit 7 today); `Call[T](f: scoped func(): T)` with `\|\| a.AsSpan()`; the same in a loop; `Apply` from a library | SEM202 |
| `Call(\|\| local.AsSpan())` returned from a function (MIR062 today) | SEM351 |
| `ApplyG[T](f: func(change x: T), change x: T, v: Span[u8])` with `Grow` and a view of the list (MIR061 today) | SEM202 |
| the same programs without the conflicting write | build and run |
- Each case is a corpus case with its exact outcome, from source and, where the
  audit ran one, source-free; no case produces `internal compiler error` or
  `infrastructure:` text.

## Closed by

BORROW-STORY-001 slice B3 (`3d690cd4`, holes H-10, H-20); the take route of H-10 by slice M4 (`f7486de0`); the template contract reading moves to MIR with BORROW-OWNERS-001 (S1a, `3ebacc43`).
