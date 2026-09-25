# RELATION-SOURCE-001: builtin relation facts are expressible in source

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow relations, projection) |
| Depends on | VIEW-SELF-COPY-001 (landed; receiver relations are sound first); MEMORY-SAFETY-001 (lane order) |
| Unblocks | MIGRATE-HEAP-001, MIGRATE-HEAP-002 (Std containers state the same facts as today's builtins) |
| Decisions | SB11, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Every relation fact that the compiler hard-codes for builtin containers and
views today can be written on an ordinary Buk declaration, so a Std container
implemented in Buk has the same borrow ergonomics as the builtin it replaces.
This includes `ExclusivePartition` ([iteration](../../language/iteration.md)),
which is designed but not yet admitted, and `GetDisjointMut`'s disjointness.

## Why now

SB11 phase 2: MIGRATE-HEAP-001 must re-express List's contract exactly
(`AsSpan` backing, `Mut` lending, growth invalidation). If a fact exists only as
a builtin special case, the Std List would be weaker than the builtin.

## Scope

- Inventory the hard-coded builtin relation facts (backing, invalidators,
  lending kinds, disjointness) in the relation owners (`src/Buk.Mir/Relations.fs`
  and the binder's builtin cases) and map each to a source presentation.
- Admit the missing presentations, including `ExclusivePartition`, through the
  existing relation algebra and projection; no new relation atoms beyond the
  accepted design.
- A user package reproduces List's relation contract on a RawStorage-backed
  type (test).

## Out of scope

Migrating any container (MIGRATE-HEAP-001/002).

## Acceptance

- The inventory table: each builtin fact with its source presentation and test.
- A user-defined List-equivalent gets the same borrow diagnostics as `List`
  on the negative corpus (mutation while a view is live, growth invalidation).
- `ExclusivePartition` round-trips through projection with hostile rejection.

## Tests

Corpus fail cases, projection hostile cases, native cases for the user List.

## Std use

None until the migrations.

## Adoption list

None.

## Documents and ledgers to update

`language/borrowing.md`, `language/iteration.md`, `compiler/borrow-solver.md`,
`status/language-capabilities.json`.

## Flagship use

None.
