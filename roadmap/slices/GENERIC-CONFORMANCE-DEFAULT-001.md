# GENERIC-CONFORMANCE-DEFAULT-001: a generic conformance inherits an interface default

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | generic Std types that inherit interface defaults; end-to-end evidence for the `Concrete = false` inherited-default rows of CP6 |
| Decisions | P1 (correctness bugs first), CP6 |
| Profile | stdlib-core |
| Status | landed (bundled with GENERIC-CATCH-ARGUMENT-001) |

## Goal

A generic conformance (`conform[T] Crate[T] to Score`) that does not write a
member inherits the interface's default body. Calling that member on an
instantiation builds and runs, in one package and across packages, on the
source and source-free paths.

## Why now

CAPSULE-PRIVATE-DISPATCH-001's projection reviewer found this internal
compiler error. It predates that slice: the base checkout fails the same way.

```buk
module Main;
export interface Score { func Base(self): i32; func Total(self): i32 { return self.Base() + 15; } }
export struct Crate[T] { B: i32; V: T; }
conform[T] Crate[T] to Score { func Base(self): i32 { return self.B; } }
export func Main(): i32 { let b = Crate { B: 27, V: true }; return b.Total(); }
```

The program fails with `internal compiler error: MIR015 invalid Instantiated
terminator Some(MirInterfaceInvokePanic …)`. The same default inherited by a
non-generic conformance exits 42.

Because of this, CP6's reconstruction of inherited-default application rows
has no end-to-end evidence for generic conformances, whose rows have
`Concrete = false`.

## Scope

- Trace why the Instantiated phase keeps an interface invoke for the inherited
  default of a generic conformance. The likely owners are the
  default-application request for conformance parameters, and
  `MirMaterialization.resolveAppliedConformanceTarget`'s default branch with a
  non-concrete owner.
- Fix it at its owner, with no special case for defaults.

## Out of scope

This slice does not duplicate the other default-method specs of lane G. Each
has a different defect and a different owner:
- [DEFAULT-WITNESS-IDENTITY-001](DEFAULT-WITNESS-IDENTITY-001.md): the
  projected identity of a default witness (BKI217 between dependencies);
- [DEFAULT-SELF-REPR-001](DEFAULT-SELF-REPR-001.md): one representation of
  `Self` projections inside default bodies (SEM019);
- [IFACE-GENERIC-DEFAULT-001](IFACE-GENERIC-DEFAULT-001.md): defaults of
  method-generic slots, overrides and effect facts (SEM380, the HIR effect
  crash).

This slice covers only the instantiation of an inherited default for a generic
conformance (MIR015).

## Acceptance

- The program above exits 42.
- The same program exits 42 when the interface and the default live in a
  producer package and `Crate` with its conformance lives in an intermediate
  library, on both the source and source-free paths. This exercises CP6's
  reconstructed row with `Concrete = false`.
- A generic conformance whose parameter appears in an associated type inherits
  the default the same way.

## Documents and ledgers to update

- `status/language-capabilities.json` (`lang.generics-static-interfaces` blockers)

## Flagship use

Compiler-only.

## Landed

Four owners, none special to defaults:

- **Demand.** A generic conformance binds an inherited default to its
  non-concrete application `[Crate[T]]`; nothing requested the concrete
  `[Crate[bool]]` when the call was in a concrete body, so the Instantiated
  phase kept the interface invoke (MIR015). A call through a generic caller
  worked, because the application-dependency pass demanded the selected
  implementation for applications only.
  `DeclarationCompletion.completeInterfaceCallDependencies` is now that one
  demand, run for every applied template under its substitution and for every
  concrete body under the identity. It reaches interface calls through the
  one structural child view of a bound expression and selects the most
  specific matching conformance (`Specialization.selectMostSpecific`), as
  dispatch does.
- **Conformance matching.** A pattern matched against a type written in the
  pattern's own parameters (the conformance's own target, as in the
  non-concrete default application) bound none of them, and MIR and HIR
  selection require every parameter bound, so a default body using
  `Self.Item` with `type Item = T` failed MIR031. An identical pair now binds
  the parameters it contains to themselves, in
  `SemanticTypeGraph.tryMatchPairs` and in HIR's `selectExactConformanceIn`.
- **Projection.** A member capsule of a generic conformance reaches the
  inherited default through its conformance and copied the other package's
  default declaration as a private declaration, although the bundle publishes
  it: BKI217 when the bundle was loaded. One predicate,
  `isPublishedDeclaration`, now decides publication, and a capsule never
  repeats a published declaration.
- **Source-free closure.** A reached conformance's inherited-default binding
  now maps through its reconstructed row (CP6) to the default's declaration,
  whose capsule the owner publishes, instead of asking for the application
  key as a declaration.

Evidence: corpus `run/generics/default-generic-conformance` (the spec
program), `default-generic-conformance-instantiations` (two instantiations, a
default calling a default, a bound, the conformance's own generic target),
`default-generic-conformance-associated-item` (`Self.Item` with
`type Item = T`), `default-generic-conformance-constrained`,
`default-generic-conformance-nested-forms` (a callable call's argument, a
struct literal, a match arm), `default-generic-conformance-specialization` (a
generic and a concrete specialization child), and
`fail/generics/default-generic-conformance-unmet-constraint` (SEM105);
`CapsuleDispatchTests.generic conformances inherit producer defaults through
reconstructed rows` runs the producer, intermediate and consumer shape natively
on the source and the source-free path (the intermediate and the consumer
instantiating the same argument, the consumer alone another, a second
intermediate on the same interface) and checks that each generic
conformance's default binding names a reconstructed row over the
conformance's own generic target (`Concrete = false`). The focused test
`SemanticFoundationTests.identical match pairs bind the parameters they
contain` pins the matching rule.

Found during review and filed: [CATCH-STORAGE-CREATE-001](CATCH-STORAGE-CREATE-001.md)
(lane C) and [GENERIC-RECURSION-LIMIT-001](GENERIC-RECURSION-LIMIT-001.md)
(lane G).
