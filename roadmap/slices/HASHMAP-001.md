# HASHMAP-001: `HashMap` and `HashSet` in Buk

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | B |
| Depends on | RAWSTORAGE-001, HASH-001, DERIVE-001; CAPSULE-PRIVATE-DISPATCH-001 and the import-once part of COMPILER-CACHE-001 (capacity rule, SB15; cross-lane, see the roadmap table) |
| Unblocks | FLAGSHIP-001 aggregation, JSON objects, symbol tables |
| Decisions | P2, P5, SB11, SB15 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A real hash map written entirely in Buk on `RawStorage`. It replaces
`StringMap` in `lib/Std.Memory/src/memory.buk`, which is a linear scan.

## Scope

- `HashMap[K, V]` (open addressing, Swiss-table or Robin Hood; decide by
  measurement) with `Create(capacity, in:)`, captured allocator and a captured
  `Discharge` policy for MustDrop keys or values.
- Operations, with the shared map meanings of
  [collections](../../std/collections.md) (Get/GetMut/Add/Set/GetOrInsertWith/Remove):
  - `Add(take key, take value)` inserts a new entry and fails when the key is
    already present or on allocation failure; the failure hands both owners
    back (`Rejected`), and the map is unchanged;
  - `Set(take key, take value)` inserts or replaces; when the key was present
    it returns the displaced old value and hands back the redundant incoming
    key, and `Count` does not grow;
  - `Get`/`GetMut` (lending relations), `GetOrInsertWith` if the relation
    model admits it (otherwise a follow-up);
  - `Remove` (transfers ownership), `Contains`, `Count`;
  - `Iter`/`Mut`/`IntoIter`.
- `HashSet[T]` as a thin wrapper.
- Delete `StringMap` and migrate its users (greenfield).

## Acceptance

- Insert, lookup and remove at scale (100k entries).
- Duplicate key: `Add` of a present key fails with the duplicate error, hands
  both incoming owners back and leaves the map unchanged; `Set` of a present key
  replaces the value, returns the old value and the redundant key, `Count` does
  not grow and a later `Get` sees the new value. In both cases no MustDrop key
  or value is dropped silently or discharged twice.
- Colliding hashes: with a test key type whose `Hash` sends every key to the
  same value but whose `Eq` keeps them distinct, insert, get and remove each
  work; removing one colliding key leaves the others reachable; growth with
  every key colliding preserves all entries; and looking up an absent key in a
  fully colliding table terminates and reports absence.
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

## Std use

`StringMap`'s users in Std move to `HashMap[String, V]` in this slice.

## Adoption list

- `StringMap` in `lib/Std.Memory/src/memory.buk` (linear scan): deleted here.

## Documents and ledgers to update

`std/collections.md`, `std/foundation-api.md`, `status/stdlib-capabilities.json`.

## Flagship use

Counting and grouping in the flagship.
