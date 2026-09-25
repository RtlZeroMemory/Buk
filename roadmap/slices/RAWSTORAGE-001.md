# RAWSTORAGE-001: the one storage primitive for Std containers

| Field | Value |
| --- | --- |
| Lane | S (compiler part reviewed as Lane C) |
| Minimum review tier | C |
| Depends on | SCALAR-001 (landed; capacities and sizes), existing `Uninit[T]`/`MutPtr[T]` FFI identities |
| Unblocks | HASHMAP-001, ARENA-001, QUEUE-001 (Deque), MIGRATE-HEAP-001, MIGRATE-HEAP-002 |
| Decisions | P5 |
| Profile | stdlib-core |
| Status | queued (design gate on the exact API) |

## Goal

Introduce exactly one compiler-owned storage primitive so every other container
can be ordinary Buk code, as Rust's `RawVec` makes `Vec` library code.

## Why now

`List`, `SmallList`, `OwnedArray`, `Box`, `Shared` and `Weak` are compiler
builtins (`status/compiler-primitives.json`, `storage-types` family).
- `MirUnaryOperator` has 64 library intrinsics triplicated across Bound, HIR and
  MIR, and each intrinsic touches 11–19 files.
- Every new container either grows the compiler or becomes an O(n) workaround
  (`StringMap` is a linear scan over a List).

The inventory classifies these types as "irreducible", yet its own rationale says
ordinary Buk "cannot *yet*" define them, which is the definition of
bootstrap-temporary.

## Design (to settle in the gate; this is the recommended shape)

`RawStorage[T]` (name open):
- An owner of one allocation of `capacity` uninitialized `T` slots, created from
  an allocator (`RawStorage[T].Create(capacity, in: storage) fails AllocError`).
  It **captures its allocator**.
- Compiler-owned `StorageReclaim` frees only the backing and never touches
  elements. That is exactly the existing law (`language/ownership.md`: reclaim
  "never recursively discharges semantic obligations in elements"). The type is
  not MustDrop.
- Unsafe element operations, each requiring `unsafe "reason"`, with relation
  facts:
  - `WriteAt(index, take value)`, `ReadAt(index): T` (Copy), `TakeAt(index): T`,
    `ViewAt(index)` / `MutViewAt(index)`;
  - `AsSpan(count)` / `AsMutableSpan(count)` `[relation result = .SharedUntilChange(self)]`;
  - `Resize(newCapacity) fails AllocError` (preserves contents; the old
    allocation stays valid on failure).
- Safe queries: `Capacity()`.
- Initialization state is the container author's responsibility, inside
  `unsafe`. The `Uninit[T]` vocabulary expresses it where the verifier needs it.

A container is then an ordinary struct:

```buk
export struct Vector[T]
{
    Storage: RawStorage[T];
    Count: usize;
    ...
}
```

A container that holds MustDrop elements is an obligation carrier and captures
`Discharge[T]` exactly as `List` does today.

## Scope

- The primitive through binding, HIR, MIR, ABI and LLVM, plus projection.
- The inventory entry in `status/compiler-primitives.json`. Add a classification
  for container builtins pending migration, with a removal trigger pointing to
  MIGRATE-HEAP-001, and adjust `CompilerPrimitiveInventoryTests` evidence
  dimensions for it.
- Prove it on one new container in the same slice: `Deque[T]` or a small
  `Vector[T]` test container, not a replacement of `List` yet.

## Acceptance

- Allocate, write, read and resize; the old allocation survives a failed resize.
- A view is invalidated by `Resize` and by any Change (the borrow checker rejects
  use after).
- Reclaim frees exactly once on normal exit, typed failure and Panic.
- Unsafe operations are rejected outside `unsafe` and require a reason.
- Source-free generic container use through `.bki`.
- Performance: a `Vector[i32]` push/index loop is within 10% of `List[i32]` at O2
  (measured, not assumed).

## Tests

Native tests, including a hostile/forgery test that ordinary code cannot mint the
primitive identity, and corpus run and fail cases.

## Documents and ledgers to update

`std/memory-storage.md`, `std/collections.md`, `language/unsafe-ffi.md`
(element operations), `status/compiler-primitives.json`,
`status/stdlib-capabilities.json`.
