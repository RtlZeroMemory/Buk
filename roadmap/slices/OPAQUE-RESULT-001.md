# OPAQUE-RESULT-001: complete ordinary static opaque results

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; none across lanes; follows DEFAULT-SELF-REPR-001 in lane G |
| Unblocks | STD-CORE-001 M2 (opaque view iteration members of generic types) and M5 (opaque adapter results; ITER-ADAPT-001 is absorbed there); DECL-VIEWS-001; CORE-GENERATOR-001, CORE-NAMED-OPAQUE-001 |
| Decisions | IT6, IT8 |
| Profile | stdlib-core |
| Status | queued |

## Goal

`func F(...): opaque Interface[...]` works for every ordinary static shape a
Std adapter needs: generic functions and methods, associated-item constraints
such as `opaque Iterator[Item = X, Error = Y]`, projected relations and
execution, producer-owned body capsules, and source-free consumers with stable
`.bki` identity. The semantics are already accepted in
[generics and interfaces](../../language/generics-interfaces.md) (the opaque
result rule and "Future generator opaque results"); this slice implements them
completely.

## Why now

IT6 makes every Std adapter return an opaque Iterator so its implementer can
later become a generator body without an API change. Both ITER-ADAPT-001 and
CORE-GENERATOR-001 are blocked on this: the ledger rows
`lang.generator-iterators` ("complete ordinary static opaque
associated/generic/default/cleanup capsules first") and
`lang.named-opaque-static-representations` ("complete ordinary static
opaque-result/capsule support first") in `status/language-capabilities.json`
name it as their first blocker.

## Scope

- **Generic applications.** Opaque results of generic functions and methods,
  including interface default methods; the hidden implementer's identity is
  stable per declaration and generic application.
- **Associated-item constraints.** `opaque Iterator[Item = X, Error = Y]`, where
  `X` and `Y` may mention the declaration's type parameters and `Self`
  projections; consumers see exactly the constrained associated items.
- **Relations and execution.** The normalized `ItemRelation`, callable result
  relations and Direct/Suspending execution of the hidden implementer are
  projected, so a consumer of a Direct opaque iterator stays Direct.
- **Cleanup and backing.** MustDrop and backing facts of the hidden
  implementer are carried, so consumers discharge it under the ordinary rules.
- **Capsules and source-free consumers.** Generic opaque bodies ship as
  producer-owned capsules in `.bki`; a source-free consumer instantiates them
  with the same identity as a source consumer. The API diff treats a change of
  the constrained items as breaking and a change of the hidden implementer as
  non-breaking.
- Repair the owning refusals (SEM179, SEM182, SEM188 (the opaque-associated
  refusal, not the unrelated import-conflict use of the same code), SEM189 in
  `FunctionSignatures.prepareResultType`, `DeclarationContracts.admitOpaque`,
  `MemberBinding.completeOpaqueReturn` and `TypeSyntaxBinding`; recheck at
  dispatch) through their actual contracts, not generator-specific or
  Std-specific exemptions.

## Out of scope

- Migrating Std adapters to opaque results (ITER-ADAPT-001).
- Generator syntax and state machines (CORE-GENERATOR-001).
- Named opaque representations `opaque Name: opaque Interface[...]`
  (CORE-NAMED-OPAQUE-001).
- Erased or boxed dispatch.
- BKI-INFERENCE-001's lending and opaque-consumer precision stays frozen (P4);
  this slice carries existing relation facts, it does not widen inference.

## Design notes and known code sites

- Refusal sites: `FunctionSignatures.prepareResultType`,
  `DeclarationContracts.admitOpaque`, `MemberBinding.completeOpaqueReturn` and
  `TypeSyntaxBinding` in `src/Buk.Semantics/Binding/`.
- Accepted semantics: `language/generics-interfaces.md` (opaque results,
  "Future generator opaque results").

## Acceptance

- A generic function returning `opaque Iterator[Item = T, Error = E]` compiles,
  runs natively and is consumed by `for` with the constrained item and error.
- An interface default method returning an opaque result is overridable only
  with a matching constraint (overrides of generic defaults stay
  IFACE-GENERIC-DEFAULT-001 work).
- Relation, execution and cleanup facts round-trip: a lending opaque iterator
  keeps its relation; a Direct one needs no `await`; a MustDrop implementer is
  discharged exactly once.
- Source-free: a consumer compiled against `.bki` only gets identical types,
  relations, execution and native outcome; hostile or mismatched capsules are
  rejected.
- Negative: using a hidden associated item that is not constrained, naming the
  hidden implementer, and an opaque result whose body does not satisfy the
  constraint are diagnostics.

## Tests

Corpus run, compile-fail and check cases; projection and source-free tests;
native execution.

## Documents and ledgers to update

`language/generics-interfaces.md` if wording changes (semantics only, D8),
`status/language-capabilities.json` (update the blockers of
`lang.generator-iterators` and `lang.named-opaque-static-representations` with
passing evidence), `status/compiler-architecture.json` for new files.

## Flagship use

A flagship helper returns an opaque Iterator over parsed records.
