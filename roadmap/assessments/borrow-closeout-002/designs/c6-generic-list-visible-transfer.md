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
source moves or registers it: a store, a return or a transfer needs the visible `take`, and `use` admits it
and registers the list's own cleanup. The policy-discharged reading covers only the compiler's own registered
reclaim of a body-local root (the BF-G3 permission that ruling A states, MIR's registered storage-owner root).

## Why this rule

- **Visible authority** (constitution): a MustDrop transfer is spelled `take` in source. Whether `T` is open or
  concrete does not change what the source does with the list, so it must not change what the source says.
- **One classification, not a shape list** (BP-R236): the binder asks one question, "does this value carry a
  disposition obligation by its own reading?", at every source transfer and `use`; the policy-discharged
  reading stays a property of compiler reclaim only.
- **Soundness unchanged**: the change rejects one accepted spelling (adds the marker) and admits one
  registration whose cleanup is the list's own static cleanup, already used by the concrete form and by
  generic lists of MustDrop payloads (`run/borrow-fix-g1c/generic-use-list-exit-paths`).

## Consequences

- Public semantics: generic code that returned or stored a MustDrop-scope `List[T]` without `take` now gets
  SEM120 with the same fix as concrete code. Std, dogfood and tests are migrated in the same branch (SB7).
- SEM170's suspension advice (`use retained = take a;`) now names a form that compiles for such lists.
- `language/ownership.md` states the rule beside the visible-`take` rule.

## Evidence

`tests/corpus/run/generic-policy-list/*` (42 native and in oracle builds) and
`tests/corpus/fail/generic-policy-list/*` (the generic and concrete SEM120 twins, the unconsumed SEM170 pin);
C6 matrix rows C1-C3.
