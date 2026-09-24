# MIGRATE-HEAP-002: move `SmallList`, `Shared` and `Weak` out of the compiler

| Field | Value |
| --- | --- |
| Lane | S + C (paired review) |
| Minimum review tier | C |
| Depends on | MIGRATE-HEAP-001 (the parity harness and the Box/OwnedArray/List migration); DECL-CONTAINERS-001; RELATION-SOURCE-001 (cross-lane, see the roadmap table) |
| Unblocks | a compiler without container families; the SB13 substrate budget reaching its floor |
| Decisions | P5, SB11, SB13 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`SmallList[T, N]`, `Shared[T]` and `Weak[T]` become ordinary Std types written
in Buk. SmallList stores its elements inline in `[Uninit[T]; N]`; Shared and
Weak use `RawStorage` plus `Atomic` counts. Their compiler builtins, MIR
intrinsics and special cases are deleted, and the ledger identities
(including `SmallListIterator`) are removed or reclassified (SB13).

## Why now

This finishes SB11 phase 3 for containers after MIGRATE-HEAP-001 proves the
parity harness on Box, OwnedArray and List.

## Scope

- SmallList: inline `[Uninit[T]; N]` storage, never spills (the collections
  doctrine), partial-initialization law in Buk, owner-relocation backing checks
  preserved.
- Shared/Weak: `RawStorage` control block with atomic strong and weak counts,
  `Retain`, `Downgrade`, `Upgrade`, `Release`; crossing facts unchanged.
- `GetDisjointMut` for these types as a source relation (RELATION-SOURCE-001),
  replacing any hard-coded fact.
- Parity harness from MIGRATE-HEAP-001: differential suite, LLVM IR and
  performance comparison at O2.
- Delete the builtin identities, MIR operators, HIR and verifier cases and
  backend lowering; update `status/compiler-primitives.json`.

## Acceptance

- Every existing test passes unchanged.
- Performance regression at most 5% on the collection corpus at O2, or measured
  and explicitly accepted.
- Weak upgrade after the last strong release returns `None`; counts never
  underflow under concurrent retain and release (native test).

## Tests

Native tests, corpus run cases, the parity harness.

## Std use

This slice is Std use.

## Adoption list

None yet.

## Documents and ledgers to update

`std/collections.md`, `std/memory-storage.md`, `status/compiler-primitives.json`,
`status/compiler-architecture.json`, `compiler/mir.md`.

## Flagship use

None directly.
