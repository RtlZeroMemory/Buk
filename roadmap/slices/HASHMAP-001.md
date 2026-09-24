# HASHMAP-001: `HashMap` and `HashSet` in Buk

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | RAWSTORAGE-001, HASH-001, DERIVE-001 |
| Unblocks | FLAGSHIP-001 aggregation, JSON objects, symbol tables |
| Decisions | P2, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A real hash map written entirely in Buk on `RawStorage`. It replaces
`StringMap`, which is a linear scan (`lib/Std.Memory/src/memory.buk:206-226`).

## Scope

- `HashMap[K, V]` (open addressing, Swiss-table or Robin Hood; decide by
  measurement) with `Create(capacity, in:)`, captured allocator and a captured
  `Discharge` policy for MustDrop keys or values.
- Operations:
  - `Insert(take key, take value) fails Rejected[(K,V), AllocError]`;
  - `Get`/`GetMut` (lending relations);
  - `Remove` (transfers ownership), `Contains`, `Count`;
  - `Iter`/`Mut`/`IntoIter`, `Entry`-style upsert if the relation model admits
    it (otherwise a follow-up).
- `HashSet[T]` as a thin wrapper.
- Delete `StringMap` and migrate its users (greenfield).

## Acceptance

- Insert, lookup and remove at scale (100k entries).
- Growth preserves entries.
- Allocation failure returns ownership (`Rejected`).
- A view from `Get` blocks a conflicting mutation (borrow-negative case).
- MustDrop values are discharged exactly once on map abandonment through the
  captured policy.
- Iteration order is unspecified; tests do not depend on it.
- Performance is measured against `StringMap` and against a C++
  `unordered_map`/Rust `HashMap` baseline for context.

## Tests

Native tests and corpus run cases.

## Documents and ledgers to update

`std/collections.md`, `std/foundation-api.md`, `status/stdlib-capabilities.json`.

## Flagship use

Counting and grouping in the flagship.
