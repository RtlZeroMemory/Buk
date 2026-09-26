# META-REFLECTION-001: Type handles, semantic reflection and typed metadata

| Field | Value |
| --- | --- |
| Lane | L2 |
| Era / milestone | Era 2 / M2 |
| Minimum review tier | C |
| Depends on | META-COMPANION-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Add foundational Type/Decl/Field/Case/Func/Param handles and free Meta queries. Types
used as values retain ordinary identity; access is a separate capability. Add typed
metadata payload parsing/evaluation and exact presence/property read dependencies.
Complete facts on demand; no partial lists or provisional false. Expose stable
ownership/resource, failure/execution, public relations/crossing, HKT and
authenticated FFI facts only when their existing owners can prove them.

## Canonical owners

- [language/metaprogramming.md](../../language/metaprogramming.md)
- [language/derivation.md](../../language/derivation.md)
- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Reflect public, sealed Look-only and opaque types in local and dependency packages.
Reject hidden fields outside authority and forged/projected grants. Same type at two
access levels cannot share an overprivileged cache result. Test metadata defaults,
empty target set, generic payload refusal, unknown/duplicate/missing/wrong-type
arguments and duplicate exact metadata type. Presence and absence edits invalidate
only their consumers. Project metadata containing authenticated
type/constructor/function identities, distinguish it from runtime materialization and
reject forged/stale authority or scratch-backed payload graphs. Rigid Box[T] shape is
observable without inventing layout or executing unknown T values.

## Replacement and non-goals

Reuse existing semantic indexes and metadata owners; no public mirrored AST/solver
schema.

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
