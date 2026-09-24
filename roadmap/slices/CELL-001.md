# CELL-001: `MutCell` and `CacheCell`

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | C (interior mutability, crossing facts) |
| Depends on | none across lanes |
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

## Out of scope

Synchronized cells (Std.Sync).

## Acceptance

- Get/Set through a Look view work; a non-Copy `T` is rejected.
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
