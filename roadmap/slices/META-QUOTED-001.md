# META-QUOTED-001: per-site quoted closures and exact provider semantics

| Field | Value |
| --- | --- |
| Lane | G |
| Era / milestone | Era 3 / M4 |
| Minimum review tier | C |
| Depends on | META-CODE-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 3; prerequisite-gated |

## Goal and scope

Preserve a per-site closure type for quotation, verified compiler-sealed Quoted[Sig]
invocation and associated Code/capture slots. Unique resolved signature bounds provide
expected context without search. Implement an ordinary query-provider fixture that
translates once per site/substitution and binds runtime captures per invocation.
Preserve ordinary environment moves, storage and escaping backing.

## Canonical owners

- [language/callables.md](../../language/callables.md)
- [language/metaprogramming.md](../../language/metaprogramming.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Opposite same-signature predicates never share translations; repeated instances of one
site do share code while observing their own captures. Look sees later mutation and
explicit Copy snapshots it. Reject escaping short-lived loans, unauthorized Change
through Look and forged source/projected Quoted evidence. Test generic site
substitutions and ambiguous expected contexts. Compare native evaluation with an
independent provider oracle for nulls, overflow, widths, text, short-circuit and
failures; unsupported semantics must reject, not approximate. Capture values never
enter compile-time cache identity.

## Replacement and non-goals

Ordinary closures keep their existing representation; no universal closure retyping or
second provider expression language.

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
