# IFACE-GENERIC-DEFAULT-001: default bodies of method-generic interface methods

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (binder dispatch routes, effect facts, HIR/MIR) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; IFACE-GENERIC-001, DEFAULT-SELF-REPR-001 |
| Unblocks | STD-CORE-001 M4 (method-generic TextWriter and forwarding defaults) and M5 (overridable Iterator defaults; ITER-ADAPT-001 is absorbed there); INTERP-002 (`Print`/`PrintLine` defaults); user interfaces with overridable generic defaults |
| Decisions | IG4 |
| Profile | stdlib-core |
| Status | queued |

## Goal

A method-generic interface method with a default body behaves like any other
default: a conformance may override it, a call through a bound dispatches to
the selected conformance's member (override or default), and a caller's effect
facts agree between the binder and the verifiers.

## Why now

IFACE-GENERIC-001 left two problems, and IG4 restricts the language until they
are fixed:

1. **Two call routes.** A call through a bound to a method-generic slot that has
   a default binds directly to the default template
   (`BodyBinding.bindGenericAdapterCall` → `DeclarationCompletion.findInterfaceDefaultHeader`).
   It never becomes an interface dispatch, so an override would be bypassed.
   IG4 therefore rejects overrides (SEM380). Calls to generic slots without a
   default go through `bindSelectedInterfaceCall`.
2. **Effect facts.** A user-declared method-generic default without declared
   effects, called from a caller that the binder infers as NonBlocking, crashes
   in the HIR verifier. The binder summary reads the template body, but HIR
   reads the default template's declared ceiling (`BlockingUnknown`) for its
   applications (`HirLowering.applicationEffects`). This is pre-existing on
   main. Declaring `[nonblocking]` on the slot avoids it, and imported defaults
   such as Std's `Iterator` adapters are unaffected.

## Scope

- One binder route for calls to method-generic slots, with or without a
  default. A bound call becomes an interface dispatch of the slot application,
  and the selected conformance member (override or default application) is its
  executable witness, as for non-generic slots.
- Remove the IG4 restriction: delete SEM380 and turn the
  `generic-default-*-override` fail cases into run cases showing the override
  dispatched through a bound and on a concrete receiver.
- Consistent effect facts for default-template applications between
  `FunctionSummaries`, `HirLowering`/`HirCallContracts` and MIR.

## Acceptance

- **First regression (the HIR051 repro, currently an infrastructure failure):**
  ```buk
  module Main;
  interface Show { func Pick[W](self, take value: W): W { return take value; } }
  struct Pair { Left: i32; }
  conform Pair to Show { }
  export func Main(): i32 { return Pair { Left: 1 }.Pick(42); }
  ```
  builds and exits 42. The same program called through `func Use[T](value: T): i32 requires T: Show`
  also exits 42.
- An overriding member of a generic default is selected through a bound and on
  a concrete receiver (inferred and written arguments), including source-free.
- `Iterator.Map`/`Filter`/`MapError`/`Collect` unchanged; ITER-ADAPT-001 may
  add specialized overrides.

## Tests

Corpus run and fail cases; a source-free native case with a producer default
overridden in the consumer.

## Documents and ledgers to update

Decision IG4 (lifted), `status/language-capabilities.json`
(`lang.generics-static-interfaces` blocker), `roadmap/roadmap.md` (the
ITER-ADAPT-001 cross-lane row).

## Flagship use

Compiler-only.
