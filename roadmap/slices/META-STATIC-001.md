# META-STATIC-001: static control, checked places and staged generic bodies

| Field | Value |
| --- | --- |
| Lane | L1 |
| Era / milestone | Era 2 / M2 |
| Minimum review tier | C |
| Depends on | META-REFLECTION-001; GENERIC-EFFECT-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Admit const if/match/for in every specified statement/list category and
Type/member/case insertion. Expand only the selected region while preserving parser
checks. Bind the smallest dependent construct late, retain ordinary definition
checking elsewhere, and verify flow/ownership per instance. Fix public contracts
before instantiation using conservative callee/bound ceilings. Reflected places reuse
existing projection/move/loan owners; union payload handles require active case
refinement. Closed-interface behavior selection requires proven package-local closure.

## Canonical owners

- [language/grammar.md](../../language/grammar.md)
- [language/metaprogramming.md](../../language/metaprogramming.md)
- [language/generics-interfaces.md](../../language/generics-interfaces.md)
- [language/borrowing.md](../../language/borrowing.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Compare WriteFields/ReadFields and union serialization to handwritten native programs
with cleanup counters and side effects. Cover empty/single/large lists, every list
position, parameter/label duplicates, match exhaustiveness, constructor completeness,
runtime break/continue and cleanup. Check single base evaluation, Look/Change/Take,
partial moves, zero-sized fields and tag mutation under payload loan. Effects solely
in delayed loops must not disappear for empty instances. Reject incompatible instance
ceilings, unresolved universal conformance, open-interface specialization, mixed
runtime/static inputs and own-shape cycles. Verify source-free fixed contracts.

## Replacement and non-goals

Use the ordinary binder and MIR flow verifier; no second staged type checker or
reflection runtime.

## Validation and completion

Before coding, map the acceptance above to behavioral, negative, boundary,
ownership/cleanup and source-free cases using the canonical owners. Freeze performance
workloads/budgets before collecting candidate samples; retain raw input/configuration
hashes and output measurements. Compile-only results never prove runtime, cleanup or
zero-cost claims. A blocked prerequisite is repaired at its owner or recorded
explicitly; do not add a shim or reduce a contract.

Use one slice worktree and the harness. Focused checks precede three independent
tier-C reviews on language/behavior, compiler/trust and consumers/evidence. Fix and
recheck confirmed findings, validate `stdlib-core`, then land with the matching
receipt. Update only evidenced capability states and architecture ownership; remaining
milestone scope stays designed. No path remains permanently duplicated after its
replacement is admitted. This spec authorizes no interruption of an active slice; the
roadmap owns dispatch.
