# META-JSON-001: JSON derives and schema generation product gate

| Field | Value |
| --- | --- |
| Lane | S |
| Era / milestone | Era 2 / M3 |
| Minimum review tier | C |
| Depends on | META-DERIVE-001; META-MACRO-001; JSON-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Implement Serialize/Deserialize default generators as ordinary Buk using typed
Json.Field/Variant metadata. Generate schema-driven declarations and a consuming
registry through the same Code graph. Migrate a real flagship configuration/message
format and retain independent handwritten behavior oracles. Deliver public
introductory guidance covering const tables, quote-free field traversal, a small
derive and Assert/Timed.

## Canonical owners

- [std/serialization-json.md](../../std/serialization-json.md)
- [language/derivation.md](../../language/derivation.md)
- [language/meta-examples.md](../../language/meta-examples.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Compare derived and handwritten output, errors, constructed ownership and cleanup
across every JSON-001 shape, generic bound and failure class. Test rename collisions,
defaults, ignored fields with no construction value, duplicate metadata, opaque
representation, union tagging and source-free user-defined generators. M3 exit
requires the simple learning exercises without compiler IR knowledge, native
residual-code cost measurements and exact cold/warm/source-free equality. No-meta and
unrelated-edit paths remain bounded; provide actual portfolio
timing/memory/expanded-size/companion evidence.

## Replacement and non-goals

Remove production handwritten boilerplate replaced in the flagship; preserve
independent test oracles.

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
