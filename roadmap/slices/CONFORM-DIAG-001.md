# CONFORM-DIAG-001: report each conformance diagnostic once

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | B (binder diagnostics; no semantic change) |
| Depends on | none |
| Unblocks | IFACE-GENERIC-001 corpus headers (single SEM100) |
| Decisions | none |
| Profile | stdlib-core |
| Status | active |

## Goal

A declared conformance produces each of its diagnostics exactly once.

## Why now

Every conformance member that does not satisfy its interface slot reports
`SEM100 accessible member contract does not satisfy '<Method>'` twice at the
same position. The IFACE-GENERIC-001 fail corpus pins the duplicate, and an
agent reading the output cannot tell one error from two.

## Scope

1. Binding runs `DeclarationCompletion.fulfillConformances` twice: before body
   binding, so failure conversion can read nominal choices, and after body
   binding has registered default witnesses. Both passes completed every
   eligible declared conformance and wrote their diagnostics into the shared
   sink. That duplicated SEM100/SEM101 (member selection), SEM102 (unknown
   conformance function), the supplied-member and relation checks, SEM296
   (specialization contract) and SEM187 (interface prerequisite).
2. Fulfillment now completes each declared conformance once.
   `ConformanceDeclarations` records fulfilled conformances
   (`publishFulfilled`/`isFulfilled`), and fulfilling the same one twice
   throws. The second pass therefore completes only the conformances that were
   waiting for a default witness. This matches constant completion, which is
   already memoized per conformance. "Fulfilled" is deliberately separate from
   "published": synthesized finite-scalar conformances (Eq, Hash, From,
   TryFrom) publish a provisional record at declaration, and fulfillment still
   replaces it (among other things it sets their `ExplicitFulfillment` kind,
   which BKI202 projection verification requires).
3. The whole-set checks (SEM296, SEM187) move to
   `DeclarationCompletion.checkConformanceContracts`, which runs once after the
   final pass over the imported and completed conformances in declaration
   order. The first pass therefore no longer checks prerequisites against a set
   that still lacks the conformances waiting for default witnesses.

## Out of scope

Other duplicate diagnostics outside conformance completion; wording changes.

## Acceptance

- The non-generic repro (a member whose result type differs from the slot)
  reports one SEM100 at the conformance.
- An unknown conformance function reports one SEM102.
- A contract-changing specialization reports one SEM296.
- A missing interface prerequisite reports one SEM187.
- Supplied-member errors (SEM098, SEM107) and a missing member (SEM100) report
  once, including beside a default-witness conformance fulfilled in the second
  pass.
- Existing conformance, default-witness and specialization tests still pass.

## Tests

Corpus `fail/interfaces/conform-*-reported-once.buk` with `@ line:col`; each
reports two diagnostics on the previous compiler:

- member mismatch (SEM100);
- missing member (SEM100);
- unknown member (SEM102);
- unknown associated type (SEM098);
- unknown associated constant (SEM107);
- contract-changing specialization (SEM296);
- missing prerequisite (SEM187);
- a member error beside a `@default_noop` witness that only the second pass
  fulfills (SEM100).

The existing default-witness, finite-scalar and specialization run tests cover
second-pass fulfillment itself. Whichever of this slice and IFACE-GENERIC-001
lands second reduces that slice's `generic-method-conform-*` fail cases to a
single SEM100.

## Documents and ledgers to update

None; the diagnostic contract (one diagnostic per problem) is unchanged.
