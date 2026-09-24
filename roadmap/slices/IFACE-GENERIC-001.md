# IFACE-GENERIC-001: generic interface methods and default-body sibling contracts

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (binder semantics, HIR/MIR verifiers, instantiation, projection) |
| Depends on | none |
| Unblocks | TEXT-001 (`DisplayFormat`/`Debug` in `std/foundation-api.md`), INTERP-001 |
| Decisions | IG1, IG2, IG3, IG4, IG5 |
| Profile | stdlib-core |
| Status | landed |

## Goal

An interface method may have its own generic parameters (the `DisplayFormat`
shape `func Display[W](self, change writer: W) fails W.Error requires W: TextWriter`).
Such a method can be conformed, called on a concrete receiver, called through a
generic bound with inferred or written method arguments, and consumed
source-free through `.bki`, including by built-in receivers such as
`conform i32 to DisplayFormat`. An interface default body can call a sibling
member whose contract names `Self.Error` or another whole `Self` projection.

## Why now

TEXT-001 (lane S) cannot write `DisplayFormat`. The two defects were reported
by its writer and reproduced here:

1. Every conformance of a generic interface method failed MIR verification with
   `MIR027 invalid interface or conformance identity`, even in a plain user
   package without Std. Beyond the verifier:
   - instantiation, exit facts and effect facts did not follow the slot
     application of a method call;
   - a call through a bound without written method arguments failed with SEM105;
   - a built-in owner could not be imported (BKI239).
2. A default body calling a sibling that `fails Self.Error` failed with SEM137.
   The same root cause made `return self.Get();` with a whole `Self.Item`
   result fail with SEM019.

## Scope

- **Conformance verification** (`MirContracts.conformanceMethodParameters`):
  - The member for a generic slot is a template whose parameters are the
    conformance parameters followed by the member's own method parameters.
  - The slot's method parameters map onto that suffix by position: same arity
    and kinds (IG5). A different prefix, arity or kind is invalid.
  - The implementation-prerequisite check reads the slot's method bounds through
    the same map.
- **Instantiation** (`MirMaterialization`): interface invokes substitute their
  slot application like every other call target.
- **Slot applications share the slot's contract.** One normalization per
  layer: `HirFacts.interfaceSlotMethod`, `MirFacts.interfaceSlotMethod`, and
  `FunctionSummaries` `InterfaceSlots`. It feeds:
  - exit facts, effect facts and blocking facts;
  - the lowering panic classification (`MirLowering`, `MirCallContracts.panicSlots`,
    which also covers a template member's specializations);
  - the Instantiated panic check of value-form interface calls
    (`MirFlowVerification`).
- **Selection, then application** (`MemberBinding`, `DeclarationCompletion.resolveInterfaceSlot`):
  - Candidates are selected by interface, arguments and slot name. A bound never
    changes the selection.
  - Written or solved method arguments are then admitted against the selected
    slot's template (`validateGenericArguments`, shared with ordinary function
    applications). This gives SEM076 for arity and SEM095 for bounds at the call.
- **Inference through a bound** (`BodyBinding.bindSelectedInterfaceCall`):
  - Omitted method arguments are solved by the ordinary local inference.
  - The unapplied slot template, with its bounds, is the inference template
    (IG1).
  - Receiver calls and receiverless `T.M(...)` calls both use it.
- **Concrete receivers** keep the static call to the selected member and its own
  contract (IG2).
- **Default-body sibling contracts** (IG3): a sibling call on the interface's own
  `Self` and parameters reads a whole `Self` projection as the default's own
  slot. This is done in the binder (`resolveInterfaceSlot`) and in the HIR and
  MIR contract checks (`ownDefaultContractType`).
- **Built-in owners across packages** (`ImportedDeclarations`): built-in types
  are admitted owners of imported generic member templates.
- **IG4 restriction:** a conformance member that overrides the default body of a
  method-generic slot is rejected (SEM380, `ConformanceBinding.selectMethod`).

## Out of scope

- **Duplicate conformance diagnostics:** the duplicate SEM100/SEM380 reports come
  from the pre-existing double `fulfillConformances` run and are owned by
  CONFORM-DIAG-001. The fail corpus pins the duplicates, and whichever of the two
  slices lands second reduces them to one.
- **Overriding generic defaults, and the HIR051 crash** on an unannotated user
  generic default called from a NonBlocking-inferred caller: owned by
  IFACE-GENERIC-DEFAULT-001.
- **Nested `Self` projections in default bodies:** owned by DEFAULT-SELF-REPR-001.
- **Generic interfaces (`Formatter[T]`)** remain outside the admitted subset
  (SEM108).
- **Generic methods on erased interfaces** are rejected (SEM193).

## Acceptance

- Generic interface methods can be:
  - declared and conformed;
  - called directly;
  - called through a bound with inferred and written method arguments;
  - called receiverless on a bound type parameter;
  - consumed source-free: a fresh consumer conformance, a consumer bound call, a
    fresh instantiation of a published generic caller, built-in (`i32`, `bool`)
    owners, and a producer default calling a generic sibling.
- A failing writer's `W.Error` propagates through a generic caller.
- Declared noalloc/no_panic ceilings hold through slot applications.
- Default bodies can call siblings that fail `Self.Error`, and can return or pass
  a whole `Self.Item`.
- The binder rejects these (SEM100):
  - a member with extra or missing method parameters;
  - a member with a stronger bound;
  - a member with a mismatched failure type or result.
- These are rejected at the call:
  - written or inferred method arguments that violate the slot's bound (SEM095);
  - a wrong written arity (SEM076);
  - an uninferable argument (SEM083);
  - two bounded candidates (SEM106, whatever the bounds).
- An override of a generic default is rejected (SEM380).

## Tests

- Corpus `tests/corpus/run/interfaces/*` (9) and `tests/corpus/fail/interfaces/*` (15).
- `NativeGenericTests`:
  - ``generic interface methods and default sibling failures survive source deletion``
  - ``built in owners and generic defaults of generic interface methods survive source deletion``
- `MirVerifierTests`: ``MIR conformance of a generic interface method maps the member's own parameters``.

## Documents and ledgers to update

- `language/generics-interfaces.md`: normative rules for method generics,
  bound and concrete calls, and default-body sibling contracts.
- `status/language-capabilities.json`: `lang.generics-static-interfaces`
  evidence and blockers.
- `development/decision-log.md`: IG1–IG5.
- `roadmap/roadmap.md`, `roadmap/slices/README.md`, `roadmap/slices/TEXT-001.md`,
  `roadmap/slices/ITER-ADAPT-001.md`.
- New specs DEFAULT-SELF-REPR-001 and IFACE-GENERIC-DEFAULT-001.

## Flagship use

Compiler-only prerequisite. The flagship use lands with TEXT-001's
`DisplayFormat` consumers.
