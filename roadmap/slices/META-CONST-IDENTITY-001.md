# META-CONST-IDENTITY-001: structural const arguments and computed generic types

| Field | Value |
| --- | --- |
| Lane | G |
| Era / milestone | Era 2 / M2 |
| Minimum review tier | C |
| Depends on | META-STATIC-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Extend const parameters from usize to the precise structural domain. Own canonical
typed keys for nominal/case/field order and sequence contents, independently of user
Eq/Hash, padding, address and origin. Support computed Type results and data-driven
member lists under ordinary generic identity. Extend the finite specialization guard
and retain symbolic terms until their inputs are known.

## Canonical owners

- [language/generics-interfaces.md](../../language/generics-interfaces.md)
- [language/metaprogramming.md](../../language/metaprogramming.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Two separately allocated equal schemas and equal subspans produce the same Record type
in source-present and source-free builds. Reordered fields, changed values/case/type
and target-sized values produce appropriate distinct keys. Custom Eq cannot collapse
identity. Reject opaque/runtime-identity/float/cyclic keys and hidden capabilities.
Test bounded symbolic normal forms, growing recursive schema families, repeated
same-key reuse and budget diagnostics. Native Quantity/StorageFor/Record examples must
match handwritten layout and behavior.

## Replacement and non-goals

One const/generic key encoder shared with projection; no bytewise host-memory hashing.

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
