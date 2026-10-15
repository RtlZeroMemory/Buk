# RELATION-ANY-SOURCE-002: located relation diagnostics and one source-lending owner

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow relations, closure capture) |
| Depends on | RELATION-ANY-SOURCE-001 |
| Unblocks | user diagnostics instead of verifier failures for pinned relation mismatches |
| Decisions | RE1, RE2, RE4, RE5, OD3, OG1 |
| Profile | stdlib-core |
| Status | queued (partly fixed; remainder in its last section) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member RELATIONS of [BORROW-PRECISION-001](BORROW-PRECISION-001.md) (Sprint 4), with its whole remainder including the MIR006 internal error. BA11's Take-transfer reading (C17) is that sprint's task T4.1; it was never a body item here. Every body item below stays with this member, including the EL1 reading of opaque results (the FR-15 opaque-representation cells).

## Goal

RELATION-ANY-SOURCE-001 located a return outside a pinned relation (SEM358) and
a function coerced to a callable type it does not refine (SEM359). Its tier-C
review (round 1, `.buk/reviews/relation-any-source-001/`) found neighbouring
rejections that still end as verifier failures, and two parallel predicates.
Every item below is either pre-existing or fails closed today; none admits an
unsound program.

## Scope

- **EL1 reading of opaque results** (review c r1 F2; split from
  RELATION-ANY-SOURCE-001 under W4 after round 2). The classifier reads an
  opaque type through its fields, so a represented opaque view wrapper
  (`opaque W: Span[u8]`, Std `PathView`) in a bodyless slot or callable result
  reads as independent: a borrowing value is rejected at the coercion (SEM359)
  or conformance (SEM356), which fails closed but rejects programs the base
  accepted, and the slot projects no relation facts. The round-2 attempt
  (`BorrowRepresented`, classify by representation) was withdrawn: it put the
  representation's field paths under the opaque root, which inference and MIR
  do not use (review b r2 F1: SEM359, MIR061 ICE for an opaque over a struct),
  and it read an inline opaque (`OpaqueType Unit`, data in `Fields`) as
  independent, admitting a conflicting write (review c r2 F1). Expected: a
  represented opaque is one borrowed path at its root, writable when any
  representation path can write (as the fixed-array branch does); an inline
  opaque keeps its fields. Cells: opaque over `Span`, over a struct, over a
  view struct, nested (the Std chain), inline; slot and callable; run and
  conflict; source-free.
- **RE5 routes without a located diagnostic** (review a r2 F1, F2). A closure
  literal coerced into a callable type stating a shared borrow of a writable
  path fails with `HIR079`; the same coercion inside a generic body, whose
  result shape is unknown to the binder, reaches MIR and fails with `MIR006`
  (an ICE). Both were admitted (unsound) before RE5. Expected: SEM359 on both
  routes; decide how `CallableContract.admits` treats an unknown shape. One
  validator for the RE5 rule instead of the slot's `statedFactValid` and
  `BodylessReading.sharedOnWritable`, and a SEM359 message that names the
  uninhabitable callable type.
- **Multi-field union payloads through callable types** (review b r2 F2).
  `union Found { Miss, Hit(Span[u8], i32) }` returned by a function coerced to
  `func(Buffer, Buffer): Found` gives SEM359 (the slot form works); inference
  yields `Hit.Item1` and the coercion check does not meet it.
- **The forged any-source set test** accepts any `Error`; assert the refusing
  check for each forgery (review c r1 F3, r2 F2).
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

## After the borrow story (BORROW-CLOSEOUT-001)

Re-checked on `3ebacc43` and again on `f6db3b2d` (unchanged; IE-20 is SEM019 on the unlanded R3 branch); probes in `roadmap/assessments/borrow-backlog-2026-09-probes/`, items in the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

| Item | Now | Verdict |
| --- | --- | --- |
| EL1 reading of opaque results | a represented opaque view wrapper in a slot result is SEM356 (ra01) | open (FR-15) |
| RE5: closure literal into a shared-on-writable callable type | located SEM359 (ra02) | fixed |
| RE5: the same coercion in a generic body | MIR006 (ra02b) | open (IE-20) |
| multi-field union payload through a callable type | SEM359 (ra03) | open (FR-16) |
| forged any-source set test | not re-checked (test) | open |
| closure capture of a Look write token returning a `SplitAtMut` half | SEM015 and two SEM357, located; no HIR079 (ra04) | fail-closed and located; the expected SEM202/SEM359 wording is DQ-11 |
| authority mismatch against a pinned relation | SEM358 at the return (ra05) | fixed (S1a deleted HIR053) |
| one return walker; one mismatch channel | SEM358 and SEM359 come from MIR's P6 since S1a | superseded by S1a; confirm no HIR copy remains (CS-13) |
| one source-lending predicate | `sourceLends` has 8 uses in 3 binder files | open (CS-12) |
| overlapping sources (`.SharedFrom(other, other.Bytes)`) | admitted, runs (ra06) | open (identity not normalized or rejected) |
| panic edge and source-free negatives | not re-checked (tests) | open |

## After BORROW-PRECISION-CLOSEOUT-001 (PR69)

PR69 took this slice's surviving propagation scope into its group 1 (view, field,
container and callback propagation) and group 2 (retention targets). Its manifest
(`requirementDispositions`, RELATION-ANY-SOURCE-002) records those census rows as done,
with the field stores of places moved to [FIELD-STORE-LOAN-001](FIELD-STORE-LOAN-001.md)
and the Replace result relation to
[REPLACE-RESULT-BACKING-001](REPLACE-RESULT-BACKING-001.md). The items in the table above
were not part of that scope and keep their verdicts (for example, `sourceLends` still has
8 uses in 3 binder files).
