# MIGRATE-HEAP-001: move `Box`, `OwnedArray` and `List` out of the compiler

| Field | Value |
| --- | --- |
| Lane | S + C (paired review) |
| Minimum review tier | C |
| Depends on | RAWSTORAGE-001 proven by HASHMAP-001 and ARENA-001; DECL-CONTAINERS-001 (declare first); RELATION-SOURCE-001 (the builtin relation facts in source); NIGHTLY-001 (performance infrastructure for the parity gates). The cross-lane items are in the roadmap table. |
| Unblocks | a smaller compiler, fewer MIR intrinsics, later SmallList/Shared/Weak migration (MIGRATE-HEAP-002) |
| Decisions | P5, SB11, SB13 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`Box[T]`, `OwnedArray[T]` and `List[T]` become ordinary Std types written in Buk
on `RawStorage`. Their compiler builtins, MIR intrinsics and special cases are
deleted.

## Scope and order (one publication per type if needed)

1. `Box[T]`: RawStorage of capacity 1.
2. `OwnedArray[T]`: exact runtime length and the partial-initialization law in
   Buk.
3. `List[T]`: growth, `Reserve`/`AddReserved`, `AsSpan` relations,
   `Discharge` capture.

For each type:
- Re-express the public contract exactly: API, relations, execution facts,
  noalloc/no_panic facts.
- Use a parity harness: run the full suite on the old builtin and on the new Std
  type (differential), and compare LLVM IR/performance at baseline and O2 for the
  collection benchmarks in the S18/S19 corpus.
- Express the relation contract through RELATION-SOURCE-001's source
  presentations, including `GetDisjointMut` as a source relation.
- Delete the builtin identity, its MIR operators, HIR and verifier cases and
  backend lowering. Update `status/compiler-primitives.json`: reclassify, then
  remove, the migrated identities (SB13).

## Acceptance

- Every existing test passes unchanged.
- The performance regression is at most 5% on the S18/S19 collection corpus at
  O2, or measured and explicitly accepted.
- `MirUnaryOperator` loses the deleted intrinsics, and the line count delta is
  reported.

## Documents and ledgers to update

`std/collections.md`, `std/memory-storage.md`, `status/compiler-primitives.json`,
`status/compiler-architecture.json`, `compiler/mir.md`.
