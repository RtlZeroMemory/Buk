# CELL-001: `MutCell` and `CacheCell`

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | C (interior mutability, crossing facts) |
| Depends on | none across lanes; follows QUEUE-001 in lane S; the design gate below may add a compiler prerequisite |
| Unblocks | counters and caches behind shared views without `Change` authority |
| Decisions | P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

The single-thread interior-mutability cells of
[memory and storage](../../std/memory-storage.md) and
[synchronization](../../std/synchronization.md) exist: `MutCell[T]` for Copy
values and the unsynchronized `CacheCell[T]`, both NoSend and never Share or
Sync.

## Why now

No slice owns them, and without them code that needs a counter behind a Look
view has to thread `Change` authority through every caller.

## Scope

- `MutCell[T]` for Copy `T`: noalloc `Get(self): T` and `Set(self, value: T)`.
- `CacheCell[T]` as the doc specifies.
- Crossing facts: neither type may cross a thread or an await in a way the
  doc forbids (negative cases).

## Design gate

How `MutCell.Set(self, value)` mutates through a Look receiver is not settled
by ordinary Buk today. Options: (a) a new interior-mutability primitive, with
an irreducibility argument and an entry in `status/compiler-primitives.json`;
(b) a Std implementation over `RawStorage` and raw pointers inside a reasoned
`unsafe` block, if the relation model and the backend's Look-parameter
assumptions keep it sound. How a Std type declares NoSend is part of the same
gate. Record the choice in the decision log before implementation.

## Out of scope

Synchronized cells (Std.Sync).

## Acceptance

- Get/Set through a Look view work; a non-Copy `T` is rejected.
- Two Look aliases of one cell observe each other's `Set` (no stale copy).
- Sending a cell to another thread is rejected at compile time.

## Tests

Corpus run and fail cases.

## Std use

Replace any Std workaround that threads `Change` only to update a counter.

## Adoption list

None yet.

## Documents and ledgers to update

`std/memory-storage.md`, `std/synchronization.md`, `status/stdlib-capabilities.json`.

## Flagship use

None required.
