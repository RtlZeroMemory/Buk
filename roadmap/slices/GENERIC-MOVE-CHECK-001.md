# GENERIC-MOVE-CHECK-001: storing a named non-Copy value moves and retires it

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C |
| Depends on | none |
| Unblocks | located diagnostics instead of MIR internal errors for reused moved values |
| Decisions | DG1, P1; GC4 owns the generic Look part |
| Profile | stdlib-core |
| Status | landed (bundled with GENERIC-CATCH-ARGUMENT-001) |

## Goal

Storing a named non-Copy value in an aggregate moves it: the binding retires,
and a later use is a located SEM117 at that use. The binder never hands MIR a
copy of a non-Copy value or a use of a retired local.

## Why now

Found by the GENERIC-CATCH-ARGUMENT-001 reviewers (surface 3, N1). Both shapes
reproduce on the base b3726b6:

```buk
struct Crate[T] { B: i32; V: T; }
func Count[T](value: T, n: i32): i32 { return n; }
func Wrap[T](value: T): i32 { let c = Crate { B: 1, V: value }; return Count(value, c.B); }
```

fails with `internal compiler error: MIR015 unresolved or invalid Copy
snapshot`; two literals that both store `value` fail with `MIR032 use of
retired local`. The same happens for a concrete `@move_only` value passed with
`take`.

## Owner

`bindOrdinaryTransfer` (`BodyBinding.fs`) is the storage-transfer rule for
struct fields, tuple elements, sum payloads and fixed-array elements. For a
named value that is neither Copy nor MustDrop and has no explicit `take`, it
returned the value unchanged: MIR moved it, the binder did not retire it. It
now transfers the owner exactly as an explicit `take` does
(`StorageBinding.transferOwner`): SEM117 for a retired binding, SEM207 for a
borrowed pattern binding, SEM155 for a binding an active defer needs. MustDrop
values still need an explicit `take`.

An unannotated tuple element has no expected type; it is bound first and then
transferred at its own type through the same rule.

The Take-argument rule (`ArgumentBinding`) now rejects `take` of a Look
parameter with SEM207 at the argument; a concrete one was an infrastructure
HIR027 before.

Review found that the loop rule counted every retirement in a loop body,
including one on a path that returns, so `if c { return value; }` inside a
loop became SEM123 once `return value` retires. The loop rule now follows the
control flow (`language/borrowing.md`): at an `if` join, the retirements of a
branch that leaves the function (return, failure, panic; not `break` or
`continue`, which reach the loop's exit or backedge) are not counted, and a
loop body that always leaves the function never reaches its backedge. HIR's
loop check (`HirOwnershipVerification`, HIR027) skips such a body in the same
way. This also admits the explicit `return take value` in a loop, which
was rejected before.

## Out of scope

A borrowed value of an unproven generic type (a Look parameter, a field
reached through one, a Change place) is exempt from the borrow check today, so
a generic body can still copy or move it out: a generic read of a Look
parameter's field silently duplicates a `@move_only` value, and a move fails
with MIR032 at a `@move_only` instantiation. The design is decided (GC4) and
owned by [GENERIC-COPY-BOUND-001](GENERIC-COPY-BOUND-001.md).

A move followed by a call that returns `Never` (not `panic` or `return`)
inside a loop is now an internal compiler error (MIR032, use of a retired
local) where it was a false SEM123 before; outside a loop it already was. The
cause is that MIR does not end a block at a `Never` call statement, which the
binder and HIR do. It is owned by [NEVER-STATEMENT-001](NEVER-STATEMENT-001.md).

## Acceptance

- `tests/corpus/fail/generics/`: `move-parameter-into-literal-then-use` (the
  repro, SEM117 at the later use), `move-into-literal-then-use`,
  `move-into-two-literals`, `move-into-two-fields`, `move-into-array-literal`,
  `move-take-argument-then-use`, `move-conditionally-then-use`,
  `move-into-tuple-then-use`, `move-only-tuple-twice` (SEM117 each),
  `move-in-loop-body`, `move-then-continue` and
  `move-then-continue-nested` (SEM123), `move-then-break` (SEM123, the
  conservative case: a move followed by `break` still counts for the loop
  rule, although it reaches only the code after the loop),
  `move-only-into-two-literals` (a concrete `@move_only` value) and
  `move-look-parameter-take-argument` (SEM207).
- `tests/corpus/run/generics/move-return-from-loop`: returning, wrapping and
  storing an outer owned value on a path that leaves a `while` or `loop`,
  with implicit and explicit `take`.
- `tests/corpus/run/generics/move-into-literal`: a generic stores its `take`
  parameter in a literal for two instantiations, and a concrete Copy value is
  reused after a literal copies it.
- `CapsuleDispatchTests.imported generics that move a parameter into a literal
  instantiate on both paths`: `bool`, `i32` and a `@move_only` type, native on
  the source and source-free paths.

## Flagship use

Compiler-only.
