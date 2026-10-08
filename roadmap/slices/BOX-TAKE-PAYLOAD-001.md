# BOX-TAKE-PAYLOAD-001: `Box.IntoInner(take self): T` moves the payload out and frees the box

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (ownership, MIR, LLVM) |
| Depends on | OWNERSHIP-ICE-001 (R5 of BORROW-STORY-001: `Box[T]` is MustDrop when `T` is) |
| Unblocks | disposing of a `Box[MustDrop]`; the generic Box/Shared obligation item of [BORROW-FIX-ROUND-001](BORROW-FIX-ROUND-001.md) |
| Decisions | WC-04 ruling (status log, R5 ruling 1 and follow-up 1), BA9 |
| Profile | stdlib-core |
| Status | landed (BORROW-FIX-ROUND-001, after wave 5). Follow-ups closed by [BORROW-PRECISION-CLOSEOUT-001](BORROW-PRECISION-CLOSEOUT-001.md) (PR69, decision BP-NESTED-STORAGE): IntoInner on a temporary Box is a computed owner consumed in place (a Box-valued match receiver stays SEM152), and Box payloads that own storage (Box[List], Box[Box], Box storage in user structs and unions) are admitted. Still open: owners holding views as result types (MIR061, pre-existing) |

## Goal

A `Box[T]` can give its payload back: `Box.IntoInner(take self): T` reclaims
the box's backing storage and moves the payload to the caller, as
[memory and storage](../../std/memory-storage.md) ("`IntoInner` reclaims the
box backing and transfers T") already describes. The name is settled by that
document; no other spelling is added.

## Why now

Since R5 (`e12d1d92`) a `Box` whose payload is MustDrop is itself MustDrop
(an implicit drop is SEM166). That closed a wrong-code hole (the payload's
`@cleanup` never ran), but such a box can now be created and returned and
never discharged: `use` of it is SEM165 (no exact `@cleanup`), a `let` is
SEM166, a discard SEM167, and `b.IntoInner()` is SEM105 because the method
does not exist. The restriction is sound but leaves `Box[MustDrop]` unusable
(backlog FR-26).

## Scope

`Box` is compiler-known (only `Create`, `Get` and `GetMut` today), so the
method is a compiler intrinsic through every phase, beside `GetMut`:
- **Binder** (`StorageBinding`): `IntoInner` on a `Box[T]` receiver passed by
  `take`; the result type is `T`; the receiver binding is retired (a later
  use is SEM117). A non-`take` receiver is a located diagnostic.
- **HIR** (`HirModel`/`HirTypes`): a `HirBoxIntoInner` form with its
  ownership verification (the box is consumed, the payload is a fresh owned
  value carrying the box's dependencies, BA1).
- **MIR** (`MirModel`, `MirLowering`, value and flow verification,
  `BorrowCalls`/`BorrowAccesses`): a `MirBoxIntoInner` that moves the payload
  and ends the box's `StorageReclaim` obligation exactly once; the payload's
  own obligation (MustDrop, storage) moves with it. Every fact producer gets
  an explicit arm (BA3).
- **LLVM** (`LlvmPrimitives`): load or copy the payload out, then free the
  backing through the box's allocator.
- `std/memory-storage.md`: drop the words that still describe the
  `Discharge[T]` fallback as the way out, if the intrinsic replaces it.

## Acceptance

- `run`: `let h = b.IntoInner(); use h;` with `@must_drop struct Handle`
  runs `Close` exactly once (observable on stdout) and leaks nothing (the
  storage balance counter); the same for a Copy payload, a `List` payload,
  a generic `Unwrap[T](take b: Box[T]): T`, and a box returned from a
  function then opened by the caller.
- `fail`: a use of `b` after `IntoInner` (SEM117); `IntoInner` on a Look or
  Change receiver; a discarded `IntoInner` result of a MustDrop payload
  (SEM167 or SEM166, as for any MustDrop value).
- A borrow-carrying payload (`Box[Span[u8]]`) keeps its source's loans
  through `IntoInner` (a write to the source while the result is live is
  SEM202).
- The `known-failure` or `fail` cases that pin "Box[MustDrop] cannot be
  disposed of" become `run` cases.
