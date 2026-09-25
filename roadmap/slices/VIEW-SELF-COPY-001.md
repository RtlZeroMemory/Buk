# VIEW-SELF-COPY-001: views into by-value Look receivers

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C |
| Depends on | none |
| Unblocks | RELATION-SOURCE-001 (lane C); the natural `buffer.Text()` method shape for fixed-buffer formatting (TEXT-001); any Std or user method that returns a view of a field of `self` |
| Decisions | P1 (correctness bugs first); VS1 (ratified by the owner), VS2, VS3, VS4, VS5, VS6 (W4 split) |
| Profile | stdlib-core |
| Status | landed |

## Goal

A method whose result borrows from a Look receiver of a Copy aggregate returns
a view that stays valid for as long as the caller's value does. Today the
compiler accepts such a method and generates wrong code.

## Why now

Found by TEXT-001. This is a soundness bug: the borrow checker accepts a view
whose backing is a by-value copy of `self` that lives in the callee's frame.
After the call returns, later calls reuse that stack memory and the view reads
garbage (the first bytes of `i64.MIN` text came out corrupted).

## Problem and regressions

1. **Wrong code (first regression).** Only Std.Kernel is needed (for
   `Option`, and `Range` for the slice expression). The program must exit 42; today it exits 1. Taking
   `buffer.Bytes.AsSpan()[buffer.Start..]` directly in `Main` instead of
   calling `Tail` exits 42.

   ```buk
   import Std.Kernel.{Range};

   struct Buffer
   {
       Bytes: [u8; 64];
       Start: usize;
       func Tail(self): Span[u8] { return self.Bytes.AsSpan()[self.Start..]; }
   }
   func Fill(): Buffer
   {
       var buffer = Buffer { Bytes: [0; 64], Start: 40 };
       var index: usize = 40;
       while index < 64 { buffer.Bytes[index] = 7; index = index + 1; }
       return buffer;
   }
   func Noise(depth: usize): usize
   {
       var filler: [u8; 64] = [9; 64];
       if depth == 0 { return usize.From(filler[3]); }
       return Noise(depth - 1) + usize.From(filler[5]);
   }
   func Sum(bytes: Span[u8]): usize
   {
       let noise = Noise(3);
       var total: usize = 0;
       var index: usize = 0;
       while index < bytes.Count()
       {
           let value: usize = match bytes.GetChecked(index) { .None => panic, .Some(item) => usize.From(item), };
           total = total + value;
           index = index + 1;
       }
       return total + noise - noise;
   }
   export func Main(): i32
   {
       let buffer = Fill();
       let total = Sum(buffer.Tail());
       if total != 168 { return 1; }
       return 42;
   }
   ```

2. **Internal error, receiver form (second regression).** The same kind of
   method written as
   `unsafe "…" { return StringView.FromTrustedUtf8(self.Bytes.AsSpan()[self.Start..self.End]); }`
   fails with `internal compiler error: MIR062 invalid inferred relation
   summary … inference failed`.

3. **Internal error, parameter form (third regression).** Relation inference
   also fails with MIR062, with no `self` involved, when the slice expression
   is written inside the unsafe call:

   ```buk
   func TrustedText(bytes: Span[u8], start: usize, end: usize): StringView
   {
       unsafe "ASCII only" { return StringView.FromTrustedUtf8(bytes[start..end]); }
   }
   ```

   Binding the slice to a local first (`let text = bytes[start..end];`) and
   passing the local compiles.

## Scope

- Design gate (delegated; record the choice in the decision log):
  - (a) a Look receiver (and a Look parameter) of a Copy aggregate whose
    result carries a borrow relation to it is passed by reference, because the
    relation claims a borrow of `self` and the ABI must honor it;
  - (b) reject a borrow-returning method on a by-value Copy receiver with a
    user diagnostic.

  Recommended: (a). The relation is the source of truth and codegen must
  follow it, and it keeps the natural API shape.
- Audit every by-value lowering of Look receivers and parameters whose results
  carry relations (MIR lowering, ABI plan, LLVM), including source-free
  instantiation.
- Relation inference for `FromTrustedUtf8` and similar trusted constructors
  applied to a slice or field expression: infer the relation, or report a user
  diagnostic, never MIR062.

## Out of scope

Relation inference for other shapes (DIAG-003 item 14 keeps the general
MIR062 classification).

## Acceptance

- Regression 1 returns 42.
- A hostile case: deep stack reuse after the call cannot corrupt the view
  (several calls with large frames between creating and reading the view).
- The same pattern works across a source-free import of the method's package.
- Regressions 2 and 3 compile and run correctly, or give a user diagnostic;
  never an internal compiler error.

## Tests

Corpus run cases (`tests/corpus/run/`), with regression 1 first; a
source-free native test.

## Documents and ledgers to update

`language/borrowing.md` or `language/ownership.md` if the receiver-passing
rule becomes normative text; `compiler/mir.md`; `status/language-capabilities.json`.

## Adoption

TEXT-001's formatting cores take the caller's stack buffer
(`SignedText(value, change buffer)`) to avoid this bug. Once it is fixed they
may move to the natural shape (a small `FormattedText` value with a
`Text(self): StringView` method).

The move is on the adoption list of [TEXT-DEBUG-001](TEXT-DEBUG-001.md) (lane
S owns `lib/Std.Kernel`).

## Outcome

- VS1 (ratified by the owner): the relation facts decide passing, for a
  parameter whose own storage can back a view (handles stay by value). One
  owner, `MirParameterPassing`, maps a signature to by-value or by-address
  passing; the ABI plan records it and every declaration, call, adapter, thunk
  and async entry reads it.
- VS2: callable values and erased interface slots lend every borrow-capable
  Look argument by reference; adapters load for a by-value target.
- VS3: a caller treats a callable result without ownership or borrow facts as
  borrowing the callable and its borrow-source arguments (HIR and MIR inference
  and the borrow solver share `CallableContract.callerRelations`).
- VS4: a computed argument lent to a synchronous call is a caller-frame
  temporary; a string literal argument has static backing and takes no loan.
  Materializing computed arguments into a tracked local was withdrawn.
- VS5: a call whose result borrows a Look argument that it also receives as
  `change` is rejected (`SEM125`).
- Relation inference follows a transparent view (`FromTrustedUtf8`,
  `AsSpan`, `AsBytes`, …) over a computed operand such as a checked slice, so
  regressions 2 and 3 infer their relation.
- Found and specified, not fixed here: [LOOP-LOAN-KILL-001](LOOP-LOAN-KILL-001.md)
  (a loan killed on a loop backedge while still live; wrong code on the base
  compiler) and [LOCAL-ESCAPE-001](LOCAL-ESCAPE-001.md) (a returned view of the
  function's own local; wrong code on the base compiler), and, as this slice's
  own residual under W4, [SEQUENCED-LEND-001](SEQUENCED-LEND-001.md) (a lent
  argument followed by other arguments is snapshotted by Copy sequencing, so
  a view forwarded out of the caller dangles). Remaining
  computed-argument shapes moved to [LENT-TEMPORARY-001](LENT-TEMPORARY-001.md);
  interface methods returning a borrow without relation facts to
  [DIAG-003](DIAG-003.md) item 22, the duplicate SEM202 to item 23.

## What is fixed and what still dangles

"Landed" does not mean every view of a by-value receiver is safe. Fixed and
tested (`tests/corpus/run/views/`, `BorrowRelationNativeTests`):

- a view of a Look receiver or parameter (an aggregate: struct, union, tuple,
  opaque, fixed array) returned by a call whose only lent argument is that one,
  or whose lent argument is the last argument, whether the call is direct,
  generic, through a callable value, through an erased slot, suspending, or
  across a source-free package boundary;
- the same view read after deep stack reuse in the caller;
- a view of a computed receiver or argument used within the calling statement;
- a trusted UTF-8 view of a slice expression (regressions 2 and 3);
- a lent argument also passed as `change` in the same call is rejected
  (`SEM125`); a string literal argument is static backing.

Still wrong code or an internal error, each owned by a spec:

- a lent argument followed by other arguments (`buffer.TailFrom(2)`,
  `TailWith(buffer, change start)`) whose view the calling function returns:
  dangles, [SEQUENCED-LEND-001](SEQUENCED-LEND-001.md);
- a view of a per-iteration local kept across loop iterations: reads a later
  iteration, [LOOP-LOAN-KILL-001](LOOP-LOAN-KILL-001.md);
- a function returning a view of its own local: dangles,
  [LOCAL-ESCAPE-001](LOCAL-ESCAPE-001.md);
- a view of a computed argument bound past its statement, a move-only
  temporary, a function name as a borrowing callable, an async child borrowing
  a computed non-Copy argument: internal error or fail-closed infrastructure
  error, [LENT-TEMPORARY-001](LENT-TEMPORARY-001.md);
- an interface method returning a borrow without relation facts: HIR022,
  [DIAG-003](DIAG-003.md) item 22.
