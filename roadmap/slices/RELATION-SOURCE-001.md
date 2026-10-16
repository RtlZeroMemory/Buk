# RELATION-SOURCE-001: builtin relation facts are expressible in source

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow relations, projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; VIEW-SELF-COPY-001 (landed; receiver relations are sound first). Borrow outcomes: DisjointLoans facts (FN7; BORROW-BASELINE-001 and BORROW-CORE-001) for `GetDisjointMut`. It takes from BORROW-QUALIFY-001's assessment whether relation facts in source is qualified; if it is not, this slice builds it under its own Tier-C gate (plan §4). |
| Unblocks | STD-CORE-001 M4 (Kernel view iterators and forwarding defaults state their facts in source); STD-MEMORY-001 M3–M7 (Std containers state the same facts as today's builtins); PLACE-LOAN-001 (`borrows(result, param)` at boundaries) |
| Decisions | SB11, P5; the plan §4 row of the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3), stdlib-core before |
| Status | queued (readiness slice of the Std rewrite plan) |

## Goal

Every relation fact that the compiler hard-codes for builtin containers and
views today can be written on an ordinary Buk declaration, so a Std container
implemented in Buk has the same borrow ergonomics as the builtin it replaces.
This includes `ExclusivePartition` ([iteration](../../language/iteration.md)),
which is designed but not yet admitted, and `GetDisjointMut`'s disjointness.

## Why now

SB11 phase 2: STD-MEMORY-001 must re-express List's contract exactly
(`AsSpan` backing, `Mut` lending, growth invalidation), and STD-CORE-001 M4
moves the view iterators, whose facts are loan-table rows today
(`MirModel.fs`), into Kernel source. If a fact exists only as a builtin special
case, the Std types would be weaker than the builtins they replace.

## Scope

- Inventory the hard-coded builtin relation facts (backing, invalidators,
  lending kinds, disjointness) in the relation owners (`src/Buk.Mir/Relations.fs`
  and the binder's builtin cases) and map each to a source presentation.
- Admit the missing presentations, including `ExclusivePartition`, through the
  existing relation algebra and projection; no new relation atoms beyond the
  accepted design.
- A user package reproduces List's relation contract on a raw-pointer-backed
  type (test). RawStorage arrives only in STD-MEMORY-001 M2, so the acceptance
  type is built over the raw-pointer family and an allocator capability.

## Out of scope

Migrating any container (STD-MEMORY-001), and Arena region invalidation, whose
model has no production producer today (`BorrowSolve.fs` passes empty marks and
rewinds; STD-MEMORY-001 M3 decides its form).

## Acceptance

- The inventory table: each builtin fact with its source presentation and test.
- A user-defined List-equivalent gets the same borrow diagnostics as `List`
  on the negative corpus (mutation while a view is live, growth invalidation).
- `ExclusivePartition` round-trips through projection with hostile rejection.
- `GetDisjointMut`'s disjointness written in source: two results for distinct
  indices are written in either order and both writes are observed (a positive
  case consistent with FN7's authenticated DisjointLoans facts), and a call
  whose results may overlap (equal indices, or ranges that intersect) is
  rejected at the call or panics with its reason before minting two tokens, as
  the source fact states (a negative case).

## Tests

Corpus fail cases, projection hostile cases, native cases for the user List,
and the `GetDisjointMut` positive and overlapping-result negative cases.

## Std use

None until the migrations.

## Adoption list

None.

## Documents and ledgers to update

`language/borrowing.md`, `language/iteration.md`, `compiler/borrow-solver.md`,
`status/language-capabilities.json`.

## Flagship use

None.
