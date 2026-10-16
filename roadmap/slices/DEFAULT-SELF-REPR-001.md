# DEFAULT-SELF-REPR-001: one representation of `Self` projections in interface default bodies

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (binder type identity, HIR/MIR contract checks) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; IFACE-GENERIC-001 (landed). It is the first member of readiness bundle (a), after the entry items E4 and E5, in the roadmap's lane G order |
| Unblocks | Std default bodies that build nested `Self` projections (for example `Option[Self.Item]` values handed to siblings) |
| Decisions | IG3 |
| Profile | stdlib-core |
| Status | queued |

## Goal

Inside an interface default body, every spelling of a `Self` projection denotes
one type identity, whole or nested, whether it is written in the body, appears
in the default's own signature, or comes from a sibling member's contract.

## Why now

This is a correctness gap, not polish. An interface default body is a template
that binds each associated item as its own slot parameter
(`InterfaceBinding.registerDefaultBodies`). `completeInterface` rewrites only a
*whole* parameter, result or failure type that is the `Self` projection to that
slot. As a result the same type has two representations:

- the slot parameter (`Self.Item` written in the body, or a whole projection in
  the default's signature);
- the associated-template application `Item[Self, …]` (nested projections in
  signatures, and every projection in a sibling member's contract).

IFACE-GENERIC-001 unified the whole-projection case at the three contract checks
(binder `resolveInterfaceSlot`, `HirExpressionVerification.ownDefaultContractType`,
`MirFacts.ownDefaultContractType`), which is IG3. Nested projections still differ:
`let w = Wrap[Self.Item] { V: self.Get() }; return self.Put(take w);` is rejected
with SEM019 "expected 'Wrap[Item[Self]]', found 'Wrap[Item]'", and a value
obtained from a non-sibling generic producer (`func Fetch[S](value: S): S.Item`)
does not flow into a sibling that takes `Self.Item`.

## Scope

- Choose one representation of `Self` projections for default templates at
  the owner (the default header plus type-syntax resolution of `Self.X` in
  default bodies) so that written, signature and sibling-contract spellings
  intern to the same TypeId, whole or nested.
- Delete the per-call-site whole-type rewrite that IFACE-GENERIC-001 added
  (`ownSlot` in `DeclarationCompletion.resolveInterfaceSlot`,
  `ownDefaultContractType` in HIR and MIR), together with the
  `completeInterface` whole-type header rewrite, if the single representation
  makes them redundant (greenfield: one owner).
- Specialization of default templates keeps substituting to the conformance's
  concrete associated types without a second lookup.

## Acceptance

- `tests/corpus/fail/interfaces/default-body-nested-projection.buk` becomes a
  run case: a nested `Wrap[Self.Item]` built in a default body passes to a
  sibling.
- A value of `S.Item` from a generic producer called with `Self` flows into a
  sibling taking `Self.Item`.
- The IFACE-GENERIC-001 default-body run cases and the Std `Iterator` defaults
  stay green, including source-free consumers.

## Tests

Corpus run cases for nested and producer-obtained projections, and a
source-free native case with a producer default body using a nested projection.

## Documents and ledgers to update

`language/generics-interfaces.md` (drop "whole" from the default-body sentence),
decision IG3, `status/language-capabilities.json`.

## Flagship use

Compiler-only; Std default bodies are the consumers.
