# LOCAL-ESCAPE-001: a function cannot return a view of its own local

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver soundness, relation inference) |
| Depends on | none |
| Unblocks | trustworthy view-returning APIs; LENT-TEMPORARY-001's escape cases |
| Decisions | P1 (wrong code first), VS1 |
| Profile | stdlib-core |
| Status | queued (wrong code, P1) |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 3); lands only as part of it.

## Goal

A function whose result borrows one of its own locals (or a temporary it
created) is rejected with a user diagnostic at the return, as
[borrowing](../../language/borrowing.md) requires for escaping borrowed views.
Today it builds and the caller reads freed stack memory.

## Why now

Found by VIEW-SELF-COPY-001's review (reviewer 1, probes s14, s5, s8, s17 and
s18). VIEW-SELF-COPY-001 makes a view of a lent receiver or parameter valid for
as long as the caller's value; a view of the callee's own storage has no such
owner and must not escape.

## Problem and regression

The program must be rejected with a user diagnostic (SEM351, a borrowed value
escaping into a result) at the `return`; on the base compiler it builds and
exits 3, because `tail` points into `Outer`'s dead frame.

```buk
module Main;

func Churn(depth: i32): i32 { var filler: [i32; 256] = [9; 256]; if depth == 0 { return filler[3]; } return Churn(depth - 1) + filler[5] - filler[7]; }
func Outer(seed: u8): Span[u8] { let local: [u8; 64] = [seed; 64]; return local.AsSpan(); }
export func Main(): i32
{
    let tail = Outer(7);
    let noise = Churn(8);
    if noise != 9 { return 1; }
    let item: u8 = match tail.GetChecked(3) { .None => 0, .Some(value) => value, };
    if item == 7 { return 42; }
    return 3;
}
```

Neighbours with the same owner: returning `Get(cell)` of a local `Cell` where
`Get(cell: Cell): View[i32]` borrows its parameter; returning
`Buffer { … }.Tail()` of a temporary; the same shapes beside an extra Span
parameter (which must not make the local look like a parameter source).

## Scope

- Find the owner (relation inference returning an empty or parameter-rooted
  summary for a result whose origin is a local, or the export check that should
  report SEM351) and fix it there; the regression is the first test and must
  fail before the fix.
- Diagnostics name the local and the return.

## Out of scope

Loop loan kills (LOOP-LOAN-KILL-001) and lent temporaries at call sites
(LENT-TEMPORARY-001).

## Acceptance

- The regression and its neighbours are rejected with a user diagnostic; none
  builds and none is an internal error.
- Returning a view of a parameter, of a lent receiver, of static data (a string
  literal) or of heap storage the result owns still builds.

## Tests

Corpus fail cases in `tests/corpus/fail/memory-safety/`, the umbrella's shared
directory, for each shape; corpus run cases for the valid neighbours.

## Documents and ledgers to update

`compiler/borrow-solver.md`, `status/language-capabilities.json`
(`lang.borrow-core`).

## Adoption

None.
