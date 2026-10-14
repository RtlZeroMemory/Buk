# ARENA-001: `Arena` allocator in Buk

| Field | Value |
| --- | --- |
| Lane | S |
| Minimum review tier | C (allocator protocol and relation generations) |
| Depends on | RAWSTORAGE-001; ALLOC-PROTOCOL-001 (Arena is an ordinary conformance of the Kernel `Allocator` protocol; cross-lane, see the roadmap table) |
| Unblocks | idiomatic `in: arena` programs, parser/compiler-style workloads |
| Decisions | P5, SB11, SB12 |
| Profile | stdlib-core |
| Status | queued |

> **Final Borrow Checker plan (accepted 13 October 2026):** design-input note. This spec presupposes generation relation atoms. Decision FN4 (ratified) deletes only the production-dead solver encoding of backings, regions and marks, in [BORROW-CORE-001](BORROW-CORE-001.md) T2.5. The `GenerationBound` and `InvalidatedBy` atoms stay. This slice designs and evidences its own generation mechanism; it inherits none.

## Goal

The headline storage family of `std/memory-storage.md` exists. Arena is not
implemented today; `src/` mentions it only in the relation model
(`src/Buk.Mir/Relations.fs`).

## Scope

- `Arena` implementing the Kernel `Allocator` protocol (ALLOC-PROTOCOL-001), in
  `Std.Memory.Allocators`: chunked bump allocation from a
  parent allocator, `Reset(change self)` that invalidates every view derived from
  arena allocations (generation relation atoms), and child regions if the gate
  admits them.
- Reclaim of the grouped backing: individual owners allocated in an arena
  specialize `StorageReclaim` to a no-op (existing doctrine).
- Capacity limits and failure (`AllocError`).

## Acceptance

- Many allocations, then `Reset`; a use of a view after `Reset` is rejected at
  compile time (generation-bound).
- Owners (`List`, `String`) created `in: arena` work and are freed with the arena.
- Allocation failure is propagated.
- Performance is measured against System for small objects.

## Tests

Native tests and corpus run/fail cases (the use-after-reset negative).

## Documents and ledgers to update

`std/memory-storage.md`, `language/memory-allocation.md` (implemented note),
`status/stdlib-capabilities.json`.

## Flagship use

A per-file arena in the flagship.
