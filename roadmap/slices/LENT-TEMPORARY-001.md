# LENT-TEMPORARY-001: a borrow of a computed argument that outlives its statement

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, MIR lowering) |
| Depends on | LOOP-LOAN-KILL-001 (MEMORY-SAFETY-001 M1, earlier in the same slice: a lent temporary is sound only once loop loans are) |
| Unblocks | the natural `let view = Make().View();` shape for non-Copy values; callable arguments written as function names |
| Decisions | P1 (correctness bugs first), DG1, VS1, VS3, VS4, VS5 |
| Profile | stdlib-core |
| Status | queued (correctness first, P1) |

Umbrella: [MEMORY-SAFETY-001](MEMORY-SAFETY-001.md) (item 5); lands only as part of it.

## Goal

When a call's result borrows an argument that is a computed value rather than a
place, and the result is bound and used after the statement, the program either
builds and runs with the borrow tracked on a caller-owned place, or it is
rejected with a user diagnostic that says to bind the argument first. It is
never an internal compiler error or an infrastructure failure.

## Why now

Found by VIEW-SELF-COPY-001. A computed argument that a call lends by
reference lives in a caller-frame temporary (VS4), so a view of it used within
the enclosing statement works (`Sum(Fill().Tail())`). Binding that view past
the statement fails at the compiler's own invariants, because the borrowed
source has no place for the borrow solver to issue a loan on (`boundaryPlace`
in `MirBorrow` returns nothing). VIEW-SELF-COPY-001 first materialized a
computed Copy argument into a tracked local, but withdrew it: with the loop
loan-kill defect (LOOP-LOAN-KILL-001) the tracked local was rewritten on the
next iteration while an earlier view still read it (silent wrong code). A
string literal argument is already handled: its backing is static.

## Problem and regressions

Each needs only Std.Kernel. Each program must exit 42 (or be rejected with a
user diagnostic); today each reports the failure shown.

0. A computed Copy receiver or argument whose view is bound to a local:
   `let tail = Fill().Tail(); Use(tail);` and `let tail = TailOf(Fill());`
   report `internal compiler error: MIR061 invalid imported boundary place`.
   In a loop that keeps the first iteration's view
   (`let tail = Make(index).Tail(); if index == 0 { previous = tail; }`) the
   result must be a user diagnostic or fresh storage per iteration, never a
   view of a later iteration's value.

1. A computed move-only receiver: `internal compiler error: MIR061 invalid
   imported boundary place`.

   ```buk
   import Std.Kernel.{Range};

   @move_only
   struct Owner
   {
       Bytes: [u8; 64];
       func Head(self): Span[u8] { return self.Bytes.AsSpan()[0..4]; }
   }
   func Make(seed: u8): Owner { return Owner { Bytes: [seed; 64] }; }
   export func Main(): i32
   {
       let head = Make(5).Head();
       if head.Count() != 4 { return 1; }
       return 42;
   }
   ```

2. A function name passed where a callable is expected, when the callee's
   result borrows the callable (VS3 makes an unspecified callable result borrow
   the callable's environment): `internal compiler error: MIR061 invalid
   imported boundary place`. Binding the callable to a local first
   (`let project: func(Buffer): Span[u8] = TailOf;`) builds and runs
   (`tests/corpus/run/views/callable-forwarded-view.buk`).

   ```buk
   func TailOf(buffer: Buffer): Span[u8] { return buffer.Bytes.AsSpan()[buffer.Start..]; }
   func Forward(func project(buffer: Buffer): Span[u8], buffer: Buffer): Span[u8] { return project(buffer); }
   // in Main:
   let tail = Forward(TailOf, buffer);
   ```

3. A view of a field of a computed value: `let bytes = Fill().Bytes.AsSpan();`
   reports `infrastructure: ConsumerVerification "HIR058 invalid fixed-array
   span construction"`.

## Scope

- Decide per shape, at the owner (MIR lowering materializes the argument into a
  borrow-tracked caller local as VS4 does for Copy aggregates, or the borrow
  solver reports a user diagnostic): a non-Copy computed argument has cleanup
  obligations that the materialized local must carry, so materializing it is a
  semantic decision, not a code-generation detail. A function address has no
  environment; a callable with no environment may lend nothing.
- Any user diagnostic names the computed argument and says to bind it to a
  local first.

## Out of scope

The general MIR062 classification (DIAG-003 item 14) and the source-free place
round trip (DIAG-003 item 13).

## Acceptance

- Regressions 0 to 3 build and run, or each reports a user diagnostic with its
  span; none is an internal compiler error or an infrastructure failure.
- A loop that rebinds such a view while an earlier one is live is rejected with
  a user diagnostic, never accepted.
- An async caller that awaits a call lending such an argument keeps the lent
  place in its frame across the suspension (today the backend fails closed
  with an infrastructure error: an async child may borrow only a place the
  caller's async frame retains).

## Tests

Corpus run or fail cases for each regression (`tests/corpus/run/memory-safety/`,
`tests/corpus/fail/memory-safety/`, the umbrella's shared directory), the loop
case and one async case.

## Documents and ledgers to update

`language/ownership.md` (the computed-argument sentence), `compiler/mir.md`,
`status/language-capabilities.json`.

## Adoption

None.
