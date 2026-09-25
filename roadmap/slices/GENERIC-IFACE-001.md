# GENERIC-IFACE-001: generic interfaces with ordinary methods

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (binding, HIR identity, MIR dispatch, projection) |
| Depends on | CAPSULE-PRIVATE-DISPATCH-001 (landed; capsules reference conformances by owner); the correctness items before it in lane G (GENERIC-CATCH-ARGUMENT-001, GENERIC-CONFORMANCE-DEFAULT-001, UNSAFE-CAPSULE-CALL-001) and BKI-ENCODING-001 (lane order) |
| Unblocks | STD-COLLECT-001 (`FromIterator[T]`, SB2), and through it DECL-CONTAINERS-001; any Std protocol parameterized by a type (`Formatter[T]`, `Hasher[T]`) |
| Decisions | OD5 (owner ruling, 2026-09-25: coherence across interface arguments), OG1, SB2, SK1, IG1–IG6, CP1, CP2, P5 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A Buk interface may take type parameters and declare ordinary methods:

```buk
export interface FromIterator[T]
{
    func StartCollect[D](using discharge: D, in storage: Allocator): Self fails AllocError
        requires D: Discharge[T];
    func ReserveNext(change self) fails AllocError;
    func AddNext(change self, take item: T);
}
```

A bound `C: FromIterator[Self.Item]` then dispatches statically through that
interface application, exactly as `Error: From[Self.Error]` does today.

## Why now

STD-KERNEL-001 found (decision SK1) that SB2's `FromIterator[T]` cannot be
declared: the binder admits a generic interface only in three authenticated or
degenerate shapes, and rejects every other one with `SEM108 generic interface
is outside the admitted named-static capability subset`
(`InterfaceBinding.completeDeclaration`):

- the authenticated `From[S]` and `TryFrom[S]` of Std.Kernel;
- a single-parameter interface in which exactly one method is receiverless,
  non-generic, Take-one-argument, Unit and infallible (the `Discharge[T]`
  shape; HIR then admits only interfaces whose single method has that shape);
- scalar-only associated-constant contracts without methods.

With the gate removed, `FromIterator[T]` binds and List's conformance in
Std.Memory binds, but HIR lowering stops with `HIR022 invalid interface or
conformance identity: interface#N parameterized shape` (`HirCallContracts`), and
MIR has a matching gate (`MirContracts`). The ledger lists
"generic interfaces (SEM108) remain outside the admitted subset" as a blocker
of `lang.generics-static-interfaces`, and no slice owned it. Generic interfaces
are foundational for Std protocols parameterized by a type, so this slice runs
early in lane G, directly after the correctness items and the `.bki` encoding
work.

## Scope

- **Admission.** A generic interface with type parameters (at least one; any
  arity if it costs nothing extra) and any mix of ordinary members the
  non-generic subset already admits: receiver and receiverless methods, generic
  methods (IFACE-GENERIC-001), `using` and `in` parameters, typed failure,
  execution, effects, associated types and relations. Remove the SEM108 gate for
  these shapes; the authenticated `From`/`TryFrom`/`Discharge` contracts keep
  their exact-shape checks.
- **The whole tower.** Interface-application identity through binding, HIR
  (`HIR022` parameterized shape), MIR dispatch and witness selection, `.bki`
  projection and capsules (CP1, CP2: capsules reference the conformance by its
  owner, arguments included), and source-free consumers. A bound
  `C: I[A]` inside a generic body, a concrete receiver, and an interface default
  body that calls a sibling through `Self: I[T]` all resolve through the one
  existing selection owner; no second dispatch path.
- **Coherence (decided by OD5, below).** Conformances of one type to one
  generic interface at different arguments.
- **Diagnostics.** A missing conformance names the interface application
  (`List[i32]` does not conform to `FromIterator[bool]`); an ambiguous argument
  inference is a user diagnostic (DG1), never an internal error.

## Decided: coherence across interface arguments (OD5)

Question: may one type conform to one generic interface at several arguments
(`conform X to I[A]` together with `conform X to I[B]`)? The owner answered
yes on 25 September 2026 (option (a)):

- A conformance's identity is (type, interface, interface arguments).
  `From[S]` already works this way (`i64` conforms to `From[i8]`,
  `From[i16]`, …), so this generalizes an existing rule instead of adding one.
- Selection is by the exact normalized argument. When a call's argument is not
  determined by the bound or the expected types, the call is ambiguous and
  diagnosed; there is no default choice and no search.
- Overlap is rejected: a generic conformance `conform[T] X to I[T]` together
  with `conform X to I[i32]` is an overlap diagnostic naming both, as are two
  generic conformances whose heads and arguments unify. Overlap across
  interface arguments is never resolved by specialization (P4); the sealed
  specialization hierarchy does not apply to it.
- The alternative (at most one conformance per type and interface) was
  rejected because it would make `From` a special case.

The decision is recorded as OD5; no separate `GI` entry is needed.

## Out of scope

Higher-kinded interface parameters; associated-item equality constraints such
as `I: Iterator[Item = T]` (OPAQUE-RESULT-001); variance; specialization
(frozen by P4); dynamic dispatch.

## Acceptance

- `FromIterator[T]` as above declares, a user type conforms to it, and a generic
  function `Fill[C](…) requires C: FromIterator[i32]` builds, runs and produces
  the expected values, from source and from a source-free consumer.
- One type conforming at two arguments (`Sink to Accept[i32]` and
  `Sink to Accept[bool]`) selects by argument; a call whose argument cannot be
  determined is rejected with a user diagnostic.
- Overlapping conformances (generic plus concrete at the same head, and two
  generic conformances whose heads and arguments unify) are rejected with a
  user diagnostic naming both, in one package and across packages (the second
  declared in a dependent package that owns the head).
- Exact normalized arguments (corpus): `conform Sink to Accept[Count]` with
  `type Count = i32` next to `conform Sink to Accept[i32]` is rejected as
  overlap; `conform[T] Box[T] to I[T]` next to `conform Box[i32] to I[bool]`
  does not overlap and builds, selecting each by argument.
- Two conformances at distinct arguments in different packages (the interface
  owner declares one, the head owner the other) both select correctly from a
  source-free consumer.
- A consumer that bounds `C: I[A]` and `C: I[B]` on one parameter selects each
  by argument; an expected-type-free call whose argument is ambiguous between
  them is rejected with a user diagnostic.
- A default body in a generic interface calls a sibling member; a conformance
  in another package instantiates it (capsule path).
- Every existing From/TryFrom/Discharge test passes unchanged; the SEM108
  diagnostic remains only for shapes still outside the admitted subset (if any),
  with a corpus case.

## Tests

- Corpus: `run/generics/generic-interface-*.buk` (declaration, bound dispatch,
  two arguments, default body, cross-package), `fail/generics/generic-interface-*.buk`
  (ambiguous argument, overlap, missing conformance naming the application).
- Hostile: forged interface-argument identities in HIR (a conformance whose
  recorded arguments disagree with its declaration) and in projection (a `.bki`
  conformance row whose interface arguments were rewritten) are rejected by the
  verifiers, in the style of `PROTOCOL-PHASE-FORGERY` and
  `PROJ-PROTOCOL-FORGERY`.
- Source-free: the cross-package cases with the producer's source deleted.

## Std use

None directly; STD-COLLECT-001 declares `FromIterator[T]` on top of it.

## Adoption list

None.

## Documents and ledgers to update

`language/generics-interfaces.md` (generic interfaces; the coherence rule is
stated as accepted design by OWNER-RULINGS-001, confirm it matches what landed),
`status/language-capabilities.json` (`lang.generics-static-interfaces`: drop the
SEM108 blocker), with executed evidence only.

## Flagship use

None required; bsum needs no generic interface of its own.
