# ITER-DESIGN-001: record the ratified iterator and failure-set design

| Field | Value |
| --- | --- |
| Lane | G (coordinator documentation slice) |
| Minimum review tier | A |
| Depends on | none |
| Unblocks | ERROR-COMPOSE-001, ITER-TERMINAL-001, ITER-ADAPT-001, OPAQUE-RESULT-001, CORE-GENERATOR-001 (their specs carry the ratified design) |
| Decisions | IT1–IT10, D6 |
| Profile | foundation |
| Status | landed |

## Goal

Record the owner-ratified iterator, failure-set and generator design (IT1–IT10)
and the slice plan that implements it. Documentation only: no compiler, Std or
test changes.

## Why now

The owner ratified IT1–IT10 on 24 September 2026. ERROR-COMPOSE-001's design
gate is settled by them, and the lanes that implement them (L2, S, G) need
specs and a consistent cross-lane order before they start.

## Scope

- `development/decision-log.md`: IT1–IT10 with rationale and implementing
  slices; D6 marked as settled by IT1–IT5; the delegation rule confirmed by the
  owner.
- Specs: ERROR-COMPOSE-001 rewritten (design settled), ITER-ADAPT-001 updated
  (adapters only, opaque results, fused contract, callback modes), new
  ITER-TERMINAL-001, OPAQUE-RESULT-001 and CORE-GENERATOR-001.
- Coordinator-requested specs for gaps found by other lanes' reviews:
  DEFAULT-WITNESS-IDENTITY-001 and IMPORTED-STATIC-MEMBER-001 (lane G, found by
  the IFACE-GENERIC-001 reviewers) and ATOMIC-SUB-001 (Era 3, found by the
  SCALAR-001 review).
- `roadmap/roadmap.md`, `roadmap/slices/README.md`, `CONTEXT.md`: new lane G,
  reordered L2, S and C, cross-lane prerequisites, Era 2 and Era 3 lists.
- `roadmap/generator-iterators-plan.md`: a note pointing to IT6 and IT8–IT10.

## Out of scope

The normative language documents (`language/failure.md`,
`language/iteration.md`, `language/generators.md`, `language/grammar.md`) and
the Std standard; the implementing slices named in each spec update them.

## Design notes and known code sites

Specs that exist only on unlanded slice branches (IFACE-GENERIC-001,
DEFAULT-SELF-REPR-001, IFACE-GENERIC-DEFAULT-001, CONFORM-DIAG-001, DIAG-003)
are named as plain text in lane rows until they land; the later lander turns
them into links.

## Acceptance

Every spec's "Depends on" field agrees with the roadmap's cross-lane table; the
decision log, specs and roadmap state the same design; every superseded
normative passage has an implementing spec that names it; links resolve.

## Tests

`check` (truth and link checks, diff check). No code or test changes.

## Documents and ledgers to update

The files listed in Scope.

## Flagship use

None (documentation).
