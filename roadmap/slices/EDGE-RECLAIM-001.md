# EDGE-RECLAIM-001: storage owners are reclaimed at nested scope exit

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (MIR phase contract, ownership, async) |
| Depends on | MEMORY-SAFETY-001 (shares MirLowering, MirFlowVerification and MirTransforms) |
| Unblocks | storage `let`s in nested scopes; unmoved storage payload bindings in match, catch and `is` |
| Decisions | MJ6 (the restriction this relaxes) |
| Profile | stdlib-core |
| Status | landed (part 1 as R6 of BORROW-STORY-001; the SEM151 feature with BORROW-PRECISION-CLOSEOUT-001, PR69) |

## Goal

A storage owner (`Box`, `List`, owned array, and the types built on them) that a
nested scope or a pattern arm leaves unmoved is reclaimed at that scope's exit,
as [ownership](../../language/ownership.md) specifies for `StorageReclaim`.

## Why now

Today MIR admits `StorageReclaim` only from the Primitive phase, where the
primitive transform reclaims an owner on the `goto` or branch edge into a join
that drops it; MIR043 checks the result from the Primitive phase on (part 1
moved it there; it used to reject every pre-primitive mismatch). The binder therefore
refuses a storage `let` in a nested control scope (SEM151) and, since
BOX-PAYLOAD-BINDING-001, an unmoved storage payload binding at its scope end:
those scope exits need the explicit scope-end reclaim below, not a join
intersection.

## Part 1 (done)

Part 1 fixed the two bugs below; the remaining scope is the SEM151 feature.

- **Aggregate storage owners (WC-05).** The `Box2` repro was a double reclaim,
  not a leak: defer expansion in the primitive transform dropped the transfer
  of a moved local inside an aggregate built in a call argument, so the caller
  reclaimed the moved `List` again after the callee had reclaimed the
  aggregate. Aggregate elements now keep their transfers, and the one reclaim
  insertion retires the moved owner exactly once; the aggregate itself is
  reclaimed field by field (a union through its tag) wherever it is dropped.
  A discarded aggregate that holds storage has no reclaim point and is
  rejected like a discarded `Box` (SEM149).
- **The `catch` failure edge (IE-15).** The failure edge reclaims the owner:
  the primitive transform's reclaim insertion reclaims an owner on the `goto`
  edge, or on a new edge block of a branch edge (`and`, `or`), where a join
  drops it. MIR043 now applies from the Primitive phase on, as that
  insertion's tripwire, and covers every storage owner (a `Box`, `List`,
  owned array or an aggregate holding one), not only `Box` and `List`. The
  repro runs on both paths, for a parameter, a `let`, a pattern binding, a
  `Box` and an aggregate; an owner moved only on the right of `and`/`or`
  (an internal error for a `List`, a silent leak for an aggregate) is
  reclaimed on the short-circuit edge.
- Corpus: `tests/corpus/run/edge-reclaim/` and
  `tests/corpus/fail/edge-reclaim/`.

## Scope

- A pre-primitive scope-exit reclaim form, admitted by flow verification and
  consumed (or lowered) by the primitive transform. The scope-end form is
  `MirStorageDead` (MEMORY-SAFETY-002, decision SE1), which MIR lowering already
  emits at every nested scope end, `break` and `continue`; this slice attaches
  the reclaim to it and adds no second scope-exit instruction. Pattern-arm
  scopes are not marked yet and get the same instruction here.
- Borrow and async handling of the new form (suspension, cancellation plans).
- Lift SEM151 for nested `let`s and for match, catch and `is` pattern bindings.
- Done in part 1: the `catch` failure edge and storage owners nested in
  aggregate fields (see Part 1).
- Migrate any first-party workarounds (SB7).

## Acceptance

- The `tests/corpus/fail/payload-storage/` cases become `run` cases, and a nested
  storage `let` runs, with native execution showing no leak (a counting allocator
  or equivalent).
- Done in part 1: the `Box2` repro exits 42 with no leak, and so do the same
  drop through a local, a temporary, a tuple field and a union payload; the
  `catch` subject repro runs on both paths for a parameter, a `let` and a
  pattern binding.

## After the borrow story (BORROW-CLOSEOUT-001)

Part 1 (R6, `0928f2f7`) fixed the `Box2` repro (WC-05) and the `catch` subject repro (IE-15). Still open: a nested storage `let` is SEM151 (er01). See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

## Delivered with BORROW-PRECISION-CLOSEOUT-001 (PR69, 8 October 2026)

The SEM151 producers (the nested storage `let` and the pattern-arm restriction) and
the SEM150 Box-as-type-argument rule were removed; nested scopes reclaim storage at
their `MirStorageDead` end. Evidence:
- RuntimeCancellationTests `Box payload storage owners reclaim payload and Box
  exactly once` (shape `nested-if-let`, counting allocator: one free per tag, no
  duplicate free);
- run/borrow-precision/nested-let-box-in-loop and generic-holder-of-box;
- census er01 (nested storage let) accepts 42.

A type that recursively owns its own storage (through Box, List or a fixed array)
has no finite cleanup plan and is a located SEM150 at binding (TypeDefinitions
storage cycles; fail/borrow-precision/recursive-*-storage). Native counters for
storage bound in match, catch and `is` arms remain an evidence gap, recorded in the
PR69 completion matrix.
