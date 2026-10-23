# C6 C: one reading of a generic MustDrop-scope List for visible transfer and `use`

BORROW-CLOSEOUT-002 member C6, item C (BP-R261a, BP-R261b; coordinator ruling Q2 of 23 October 2026, decided
by the coordinator under the owner's delegation). Decision-log row CLOSEOUT-C6-LIST1.

## Problem

BF-G3 ruling A reads a generic `List[T]` whose payload `T` is in MustDrop scope (`requires T: MustDrop`) as
*policy-discharged*: the list carries a discharge policy fixed at instantiation, so the compiler's own reclaim
of a body-local list root needs no further disposition. The binder applied that one reading everywhere it asked
"is this value MustDrop?", which produced two inconsistencies with the concrete twin `List[Resource]`:

- `use x = take a;` of a generic Take `List[T]` was SEM164 ("use requires a MustDrop initializer"), while the
  concrete form runs 42. Since BP-R257g such a parameter needs a disposition on every exit, so the only
  admitted dispositions were transfers; SEM170's suspension advice even suggested the refused `use`.
- `return a;` of a generic Take `List[T]` was accepted without the visible `take`, while the concrete form is
  SEM120. The ownership moved correctly (it ran 42); what was missing is the language rule that a MustDrop
  transfer is visible in source.

## Rule (invariant)

A `List[T]` whose payload is in MustDrop scope is the same owned MustDrop value as its concrete twin wherever
source moves or registers it: a store, a return or a transfer needs the visible `take`, and `use` judges it as
a MustDrop value. The policy-discharged reading covers only the compiler's own registered reclaim of a
body-local root (the BF-G3 permission that ruling A states, MIR's registered storage-owner root).

What `use` then finds is the general rule for open values: the list's cleanup depends on the instantiation
(a `DischargeRemaining` routine exists only for a MustDrop payload), so, exactly like `use` of a bare open `T`,
there is no exact @cleanup to register (SEM165). Registering an instantiation-dependent cleanup for open values
is a separate NEW mechanism (verdict NEW, carried with the census row); until then such a list is disposed of
by a transfer, and SEM170's advice no longer suggests the `use` it would refuse.

## Why this rule

- **Visible authority** (constitution): a MustDrop transfer is spelled `take` in source. Whether `T` is open or
  concrete does not change what the source does with the list, so it must not change what the source says.
- **One classification, not a shape list** (BP-R236): the binder asks one question, "does this value carry a
  disposition obligation by its own reading?", at every source transfer and `use`; the policy-discharged
  reading stays a property of compiler reclaim only.
- **Soundness unchanged**: the change only rejects one accepted spelling (it adds the marker) and moves one
  rejection from SEM164 to the SEM165 that `use` of any open value gets.

## Consequences

- Public semantics: generic code that returned or stored a MustDrop-scope `List[T]` without `take` now gets
  SEM120 with the same fix as concrete code. Std, dogfood and tests are migrated in the same branch (SB7).
- SEM170's panic and suspension advice offers `use retained = take a;` only for a type with an exact @cleanup
  (or a Take callable); for such a list it asks for a transfer.
- `language/ownership.md` states the rule beside the visible-`take` rule.

## Evidence

`tests/corpus/run/generic-policy-list/return-take-generic-list` (42 native and in an oracle build),
`tests/corpus/fail/generic-policy-list/*` (the generic and concrete SEM120 + SEM170 twins, `use` of the list and of
a bare `T` both SEM165, the unconsumed SEM170 pin) and the advice test in `OwnershipPrecisionTests`; C6 matrix
rows C1-C3.
