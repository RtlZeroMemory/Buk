# SEQUENCED-LEND-001: a lent Look argument before later arguments is not snapshotted

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR lowering, borrow soundness, Copy sequencing semantics) |
| Depends on | none across lanes (MEMORY-SAFETY-001 M3, after LOCAL-ESCAPE-001 in M2) |
| Unblocks | receiver methods with arguments that return a view of `self` (`buffer.TailFrom(skip)`) when the view is forwarded out of the calling function |
| Decisions | P1 (wrong code first), VS1, VS5, MS2 |
| Profile | stdlib-core |
| Status | queued (wrong code, P1) |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 4); lands only as part of it.

## Goal

A Look argument that a call lends by reference (VS1) reaches the callee as the
caller's place even when later arguments follow it, so a view the callee
derives from it is valid for as long as the caller's value. Today MIR lowering
copies such an argument into a hidden snapshot local before evaluating the
later arguments and lends the snapshot; the borrow checker ties the view to the
original place, so a view forwarded out of the calling function points into
that function's dead frame.

## Why now

Found by VIEW-SELF-COPY-001's final review (reviewer 3, round 2). That slice
fixed the single-argument and last-argument shapes and rejects a lent argument
that the same call also receives as `change` (VS5); this is the remaining
by-value path its audit named (Copy sequencing in `MirLowering.snapshotValue`
and `sequenceValue`). Every receiver method with an extra argument is affected,
because the receiver is always first.

## Problem and regression

Only Std.Kernel is needed. The program must exit 42; on the base compiler and
on VIEW-SELF-COPY-001 it builds and exits 5, because `tail` points into
`Outer`'s snapshot of `buffer`.

```buk
module Main;

import Std.Kernel.{Range};

struct Buffer
{
    Bytes: [u8; 64];
    Start: usize;
    func TailFrom(self, skip: usize): Span[u8] { return self.Bytes.AsSpan()[self.Start + skip..]; }
}

func Outer(buffer: Buffer): Span[u8] { return buffer.TailFrom(2); }

func Churn(depth: i32): i32 { var filler: [i32; 256] = [9; 256]; if depth == 0 { return filler[3]; } return Churn(depth - 1) + filler[5] - filler[7]; }

export func Main(): i32
{
    let buffer = Buffer { Bytes: [7; 64], Start: 40 };
    let tail = Outer(buffer);
    let noise = Churn(8);
    if noise != 9 { return 1; }
    if tail.Count() != 22 { return 2; }
    let item: u8 = match tail.GetChecked(5) { .None => 0, .Some(value) => value, };
    if item == 7 { return 42; }
    return 5;
}
```

Neighbours with the same owner: a free function with the lent argument first
(`TailFrom(buffer, 2)`); a lent argument followed by a disjoint `change`
argument (`TailWith(buffer, change start)`); a method with a `change` argument
of another place, forwarded. The lent argument last, or alone, already works.

## Scope

- Design gate, decided by MS2 (25 September 2026). The sequencing owner did
  not know the callee's passing plan, which is decided from relation facts
  after lowering. The options were (a) a lent Look argument is never
  snapshotted, and a later argument that writes its place is a borrow
  conflict, so a lent Copy aggregate passed as Look counts as a loan during
  argument evaluation; or (b) the snapshot decision moves after relation
  inference and consults the plan. The VIEW-SELF-COPY-001 writer recommended
  (a), the uniform rule that VS5 already applies to a direct `change` of the
  lent place. MS2 decides it: a Look argument that the callee's relation facts
  name as a borrow or backing source (a lent argument, VS1) is a loan from the
  point where it is evaluated. A later argument of the same call that changes
  or moves any part of that place is rejected with the SEM125 family, and no
  snapshot copy ever backs a returned view. Copy Look arguments that are not
  lent keep today's snapshot sequencing. `buffer.TailFrom(2)` is therefore
  sound, because `2` does not touch `buffer`.
- Fix the owner, not the call sites; the regression is the first test and must
  fail before the fix.

## Out of scope

Loop loan kills (LOOP-LOAN-KILL-001), lent temporaries (LENT-TEMPORARY-001),
returning a view of a local (LOCAL-ESCAPE-001).

## Acceptance

- The regression and its neighbours exit 42.
- A later argument that changes or moves any part of the lent place (a nested
  call taking it as `change`, or a `take`) is rejected with the SEM125 family
  when the result borrows the lent argument (MS2), and keeps Copy sequencing
  when it does not.
- No existing corpus, native or dogfood test changes behaviour.

## Tests

Corpus run cases in `tests/corpus/run/memory-safety/`, the umbrella's shared
directory, for each neighbour, forwarded through an enclosing function and read
after stack churn; a corpus fail case for the writing later argument.

## Documents and ledgers to update

`language/ownership.md` (Copy sequencing of lent arguments), `compiler/mir.md`,
`status/language-capabilities.json` (`lang.borrow-core`).

## Adoption

None.
