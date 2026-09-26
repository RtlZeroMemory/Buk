# META-MACRO-001: ordinary macro calls and control-preserving helpers

| Field | Value |
| --- | --- |
| Lane | L1 |
| Era / milestone | Era 2 / M3 |
| Minimum review tier | C |
| Depends on | META-QUOTE-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Implement $F argument admission: resolve normalized parameter kinds first, capture
parsed caller Code for exact Code parameters and evaluate other arguments as
compile-time values. Reject unknown Code/value kind without trying interpretations.
Require explicit $(try F(...)) for fallible generators. Deliver simple Assert and
Timed with user-level ordinary functions, category-aware Code and source rendering; no
M4 pattern dependency.

## Canonical owners

- [language/metaprogramming.md](../../language/metaprogramming.md)
- [language/grammar.md](../../language/grammar.md)
- [language/control-patterns.md](../../language/control-patterns.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Assert evaluates original move-only equality and short-circuit operands once, in the
original order. Timed closes its inserted resource on caller return, break, continue
and typed failure. Added macro handlers/loops cannot capture an already bound exit.
Test caller name collisions, deliberate Code duplication with side effects or
ownership error, malformed fragments, runtime value in a value parameter and explicit
fallible generation. Match native traces and cleanup against handwritten code;
source-free generator use has the same diagnostic origins.

## Replacement and non-goals

No macro-only execution engine, operand-let rewrite or implicit try/await/take.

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
