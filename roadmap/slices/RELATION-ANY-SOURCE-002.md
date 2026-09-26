# RELATION-ANY-SOURCE-002: located relation diagnostics and one source-lending owner

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow relations, closure capture) |
| Depends on | RELATION-ANY-SOURCE-001 |
| Unblocks | user diagnostics instead of verifier failures for pinned relation mismatches |
| Decisions | RE1, RE2, RE4, RE5, OD3, OG1 |
| Profile | stdlib-core |
| Status | queued |

## Goal

RELATION-ANY-SOURCE-001 located a return outside a pinned relation (SEM358) and
a function coerced to a callable type it does not refine (SEM359). Its tier-C
review (round 1, `.buk/reviews/relation-any-source-001/`) found neighbouring
rejections that still end as verifier failures, and two parallel predicates.
Every item below is either pre-existing or fails closed today; none admits an
unsound program.

## Scope

- **Closure capture of a Look write token** (review b, F2). A closure literal
  that captures a write token by Look and returns a `SplitAtMut` half of it,
  coerced to a Look-invocation callable type, fails with `HIR079 invalid
  callable closure` (exit 2). The base before RELATION-ANY-SOURCE-001 admitted
  it and aliased two live `MutableSpan`s. Expected: SEM202 at the split in the
  closure body (a Look-captured token is a shared downgrade, callables.md), or
  SEM359 at the coercion. Owner: the binder's closure capture authority.
- **Authority mismatches against a pinned relation** (review a, F5; review c,
  F5). `[relation result = .SharedFrom(left)]` on a function whose body returns
  a writable view from `left` fails with `HIR053` (exit 2). Classify it as a
  located diagnostic at the return, as SEM358 does for sources, with the fixing
  annotation as a hint. The composite whose two exclusive fields swap sources
  across paths (`overlapping exclusive results lack Disjoint`) gets a located
  diagnostic as well.
- **One return walker** in `HirRelations.fs`. The SEM358 locator is a third copy
  of the return traversal and skips `HirAwaitFor`; one walker returns each value
  with its range.
- **One mismatch channel** (review c, F4). SEM359 is classified from a shared
  `ResizeArray` after every body is verified; carry the mismatch in the failing
  body's own typed error so an unrelated HIR invariant is never relabelled.
- **One source-lending predicate** (review a, F3). `sourceLends` is repeated in
  `DeclarationCompletion.fs` (twice) and `TypeSyntaxBinding.fs`, and uses
  `BuiltinTypes.isCopyScalar` while EL1 uses `BorrowClassifier.Lends`; they
  disagree on field-less structs and plain enums. One predicate derived from the
  classifier, with a message that fits `change` sources ("a Copy scalar passed
  by value" is wrong for `change count: i32`).
- **Overlapping sources** (review a, F4). `.SharedFrom(other, other.Bytes)` is
  admitted with a different identity from `.SharedFrom(other)`. Fold subsumed
  places in `RelationDescriptor.create`, or reject overlapping entries.
- **Panic edge** of an any-source result (review b, F5): a run and a fail cell.
  Source-free negatives for the callable-type, generic-bound and shared-list
  routes of the any-source consumer test.

## Acceptance

- Each shape above gives its located user diagnostic (no infrastructure
  failure, exit 1 with the diagnostic), from source; the closure case is a
  fail cell.
- One `sourceLends` owner; the three binding sites call it.
- The overlapping-source spelling normalizes to one identity or is rejected,
  with a corpus cell and a projection identity test.
- Corpus and F# regressions for every item; `ProjectionHostileTests` unchanged.
