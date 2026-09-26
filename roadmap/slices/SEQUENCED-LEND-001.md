# SEQUENCED-LEND-001: a lent Look argument before later arguments is not snapshotted

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR lowering, borrow soundness, Copy sequencing semantics) |
| Depends on | none across lanes (MEMORY-SAFETY-001 M3, after LOCAL-ESCAPE-001 in M2) |
| Unblocks | receiver methods with arguments that return a view of `self` (`buffer.TailFrom(skip)`) when the view is forwarded out of the calling function |
| Decisions | P1 (wrong code first), VS1, VS5, MS2; OD1 and OC4 (owner rulings, 2026-09-25, amendment 1), OG1 |
| Profile | stdlib-core |
| Status | landed |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 4); lands only as part of it.

Landed residuals (MS3): the Change-argument access-summary gap (a callee's
element write is not in its summary) and the fail-closed HIR053 and MIR061
internal errors (boundaries r2 F1, F2) were forwarded to MEMORY-SAFETY-002.
MEMORY-SAFETY-002 closed the summary gap; the internal errors moved to
MEMORY-SAFETY-003 (VIEW-TOKEN-EDGE-001).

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

- Design gate, decided by MS2 and ratified with amendment 1 by the owner on
  25 September 2026 (OD1, OC4). The sequencing owner did not know the callee's
  passing plan, which is decided from relation facts after lowering. The
  options were (a) a lent Look argument is never snapshotted, and a later
  argument that writes its place is a borrow conflict, so a lent Copy aggregate
  passed as Look counts as a loan during argument evaluation; or (b) the
  snapshot decision moves after relation inference and consults the plan. The
  owner chose (a), with these requirements:
  - Argument sequencing uses the existing relation-driven passing owner (VS1,
    one owner that maps a signature's modes, types and relations to by-value or
    by-address passing). Sequencing consults that owner; it does not compute a
    second classification.
  - A Look argument that the callee's relation facts name as a borrow or
    backing source (a lent argument) is a loan from the point where it is
    evaluated, and the callee receives the caller's place.
  - A returned borrow is never backed by a hidden snapshot of the borrowed
    owner, on any route (direct, method receiver, generic instantiation,
    capsule, source-free).
  - Overlapping conflicting accesses in one call are rejected with the SEM125
    family: any other argument of the call, before or after the lent one, that
    changes, moves (`take`) or invalidates an overlapping part of the lent
    place, directly or through a nested call.
  - Unrelated arguments are admitted (`buffer.TailFrom(2)`, a disjoint
    `change start`), and so is a valid single-Change operation that mutates its
    argument and then returns a borrow of it (`buffer.Grow(extra)` returning a
    `MutableSpan[u8]` of `buffer` from `change self`): one exclusive access is
    no conflict.
  - Copy Look arguments that are not lent keep today's snapshot sequencing.
- Fix the owner, not the call sites; the regression is the first test and must
  fail before the fix. No second sequencing path, no special case for receivers
  and no weakened MIR verifier (OG1).

## Out of scope

Loop loan kills (LOOP-LOAN-KILL-001), lent temporaries (LENT-TEMPORARY-001),
returning a view of a local (LOCAL-ESCAPE-001).

## Acceptance

Each row is a corpus case unless it names another route. Every run case
forwards the view out of an enclosing function and reads it after stack churn
(the regression's `Churn`), so a dangling view cannot pass by accident.

| Case | Expected |
| --- | --- |
| The regression (`buffer.TailFrom(2)` forwarded out of `Outer`) | exits 42, natively |
| Free function with the lent argument first (`TailFrom(buffer, 2)`) | exits 42 |
| Lent argument followed by a disjoint `change` argument (`TailWith(buffer, change start)`) | exits 42 |
| Method with a `change` argument of another place, forwarded | exits 42 |
| Lent argument followed by a Look of the same place (two shared accesses) | exits 42 |
| Single-Change operation that mutates and returns a borrow of its argument (`change self` returning `MutableSpan[u8]` of `self.Bytes`) | exits 42; the result keeps exclusive authority, so a use of the place while it is live is SEM202 |
| Later argument takes the lent place, or a field of it, as `change` | SEM125 family at the later argument, naming the lent place |
| Later argument moves the lent place (`take buffer`) or a non-Copy field of it | SEM125 family |
| Later argument changes the lent place through a nested call (`f(buffer, g(change buffer.Start))`) | SEM125 family |
| Earlier argument takes the lent place, or a field of it, as `change` (`Pick(change buffer.Start, buffer)` whose result borrows `buffer`) | SEM125 family |
| Later argument invalidates the lent place's backing through a nested Change call (growing a `List` field of the lent aggregate) | SEM125 family |
| Two-phase boundary: `buffer.Grow(buffer.Start)` with `Grow(change self, extra: usize): MutableSpan[u8]` | builds (a shared read during the Change reservation), exits 42 |
| A later argument that fails (`try`) after the lent loan began, handled by the caller's `catch` | the loan ends with the abandoned call; the place is writable in the `catch` arm and after it; exits 42 |
| The regression shape through a callable value (`let tail = pick(buffer, 2);` with a `func(Buffer, usize): Span[u8]` that states its result facts) and through an erased interface slot | exits 42, natively; the conflict rows are rejected on both routes |
| The same shapes through a bounded generic call and through an imported generic's capsule, from source and source-free (package tests) | the run rows exit 42; the conflict rows are rejected at the same argument |
| Copy Look argument that is not lent (the callee's result does not borrow it) followed by a `change` of its place | builds; the callee sees the value as it was before the later argument (snapshot sequencing unchanged) |
| Lent argument last, or alone | unchanged (exits 42) |

- No existing corpus, native or dogfood test changes behaviour.
- None of these cases produces `internal compiler error` or `infrastructure:`
  text (DG1).

## Tests

Corpus run and fail cases in `tests/corpus/{run,fail}/memory-safety/`, the
umbrella's shared directory, one file per row; package tests for the generic,
capsule and source-free rows. Run cases execute natively.

## Documents and ledgers to update

`language/ownership.md` (the sequencing rule is already stated as accepted
design; confirm it matches what landed), `compiler/mir.md`,
`status/language-capabilities.json` (`lang.borrow-core`: remove the
SEQUENCED-LEND-001 blocker only with executed evidence).

## Adoption

None.
