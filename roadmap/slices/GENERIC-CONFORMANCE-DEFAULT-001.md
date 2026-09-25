# GENERIC-CONFORMANCE-DEFAULT-001: a generic conformance inherits an interface default

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | B |
| Depends on | none |
| Unblocks | generic Std types that inherit interface defaults; end-to-end evidence for the `Concrete = false` inherited-default rows of CP6 |
| Decisions | P1 (correctness bugs first), CP6 |
| Profile | stdlib-core |
| Status | queued (correctness first, P1) |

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
