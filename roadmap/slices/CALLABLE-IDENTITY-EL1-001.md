# CALLABLE-IDENTITY-EL1-001: callable-type identity carries the EL1 reading

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (callable identity, projection) |
| Depends on | RELATION-ANY-SOURCE-001 (EL1 and its one reading owner) |
| Unblocks | migrating redundant relation annotations away from callable types in published signatures |
| Decisions | RE3 (amended), RE6, EL1, OG1 |
| Profile | stdlib-core |
| Status | landed |

## Goal

An unannotated callable type and the equivalent explicitly annotated one are
one type, in the compiler and in `.bki`. Today (RE3, amended) the EL1 reading of
a callable type is computed at its use, and callable-type identity stays
spelling-based. The two spellings coerce to each other, but they are distinct
types, so they don't match in invariant positions such as
`List[func(A): Span[u8]]`, and dropping a redundant annotation from a published
signature changes its public identity.

## Why the reading was not stored at construction

Callable types are interned while declarations are still being completed. To
read a contract, the compiler must know whether a parameter can lend and which
result paths are borrowed, so it needs the parameter and result definitions.
- Forcing those definitions at interning raises spurious cycle errors (SEM325),
  for example for `struct S { cb: func(S): Span[u8] }`.
- Skipping definitions that are not complete yet makes the reading depend on
  completion order, so one spelling could get two identities.
- A contract over a generic parameter,
  `func(x: T, s: Span[u8]): Span[u8]`, has no reading until substitution, and
  its substituted form must equal the concrete spelling.

## Scope

- One order-independent completion point for callable identity. Candidates
  include a canonicalization pass after declaration completion that re-keys the
  callable types, and a reading key that ignores definition completeness.
- Every interning funnel (binder, TypeNormalization, MIR materialization,
  imports) produces the same identity for equal readings.
- `.bki` projection keys callable types by the completed reading.
- Mutable callable locals (decision RE6): once the reading is part of callable
  identity, a `var` callable local initialized from a known body adopts that
  body's contract as its type, and reassigning it to a value with another
  contract is a type mismatch. This lets a Change-invocation closure literal be
  adopted.
- Migration (SB7): remove the relation annotations on callable types that EL1
  makes redundant in `lib/`, `dogfood/` and `tests/`, and drop the limitation
  paragraph from `language/callables.md`.

## Acceptance

- An unannotated callable type and its equivalent annotated spelling have one
  TypeId and one `.bki` identity, from source and source-free.
- `List[func(A): Span[u8]]` and `List[func(a: A): Span[u8] [relation result = .SharedFrom(self, a)]]`
  are the same type. The pinning test added by RELATION-ANY-SOURCE-001 changes
  deliberately. `List[func(a: A): Span[u8] [relation result = .SharedFrom(a)]]`
  stays a distinct, narrower type in that invariant position, while the ordinary
  coercion between the two spellings outside invariant positions works as RE3
  states.
  - Erratum (8 October 2026, coordinator ruling in PR69): this example first read
    `.SharedFrom(a)`. EL1 counts a Look callable's environment as a source, so the
    implied reading is `.SharedFrom(self, a)`.
- `struct S { cb: func(S): Span[u8] }` binds without a cycle diagnostic, and its
  field's callable type carries the reading.
- `func(x: T, s: Span[u8]): Span[u8]` substituted with `T = Span[u8]` is the same
  type as the concrete spelling, through a generic caller, from source and
  source-free.
- A `var` callable local initialized from a named function or a closure literal
  is adopted; reassigning it to a value with a different contract is rejected;
  `fail/relations/el1-callable-mutable-local-not-adopted` changes deliberately.
- A contract whose reading is missing (EL1 rule 3) keeps its spelling-based
  identity, and SEM357 still applies at its use.

## After the borrow story (BORROW-CLOSEOUT-001)

Still open on `3ebacc43` and on `f6db3b2d` (after story 2): `fail/relations/el1-callable-identity-invariant-position` and `el1-callable-mutable-local-not-adopted` still pin spelling-based identity. BORROW-OWNERS-001 (S1a) moved relation production to MIR but did not change callable identity. See the [borrow backlog](../assessments/borrow-backlog-2026-09.md).

## Delivered with BORROW-PRECISION-CLOSEOUT-001 (PR69, 8 October 2026)

Every interning funnel keys a callable type by its completed reading; a
not-yet-viewed nominal interns provisionally and is reconciled after its SCC, and a
provisional identity that survives reconciliation or the binding seal is a compiler
invariant failure (coordinator ruling K4). Each acceptance item above maps to its
corpus case and F# test in the
[completion matrix](../assessments/borrow-precision-closeout-001/completion-matrix.md#el1-callable-identity-el1-001),
which also lists the entry points that PR70 adopts. Evidence includes
`Category=CallableIdentity` (both declaration orders, one and two modules, by
value, alias pair and Box cycle, from source and source-free) and the el1-* corpus.
The two pinning cases named above moved to `run/relations` as planned.
