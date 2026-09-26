# META-TRANSFORM-001: owned body transforms, providers and final checks

| Field | Value |
| --- | --- |
| Lane | L2 |
| Era / milestone | Era 3 / M4 |
| Minimum review tier | C |
| Depends on | META-CODE-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 3; prerequisite-gated |

## Goal and scope

Attach ordinary Func-to-body-Code generators to functions and finite module snapshots.
Support explicitly bodyless generated definitions with complete headers; providers
precede wrappers. Keep exact header/binder/slot identity and rebind/recompute
ownership, cleanup, failure, effects, relations and execution. Final const checks read
completed bodies. Deliver tracing, an RPC-body fixture and a no-heap rule as ordinary
libraries.

## Canonical owners

- [language/metaprogramming.md](../../language/metaprogramming.md)
- [language/callables.md](../../language/callables.md)
- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Trace success/return/failure/Panic cleanup; a body-provider return binds its
destination, not its generator. Reject altered modes/types/contracts, two providers,
external-symbol body replacement and interface-requirement misuse. Confirm
callers/projection see added transitive allocation and changed relation facts;
explicit ceilings reject violations. Module attachments include eligible generated
methods once, exclude CT-only tools and do not target nested closures. Test
local-before-module written order, source enumeration vs final-body checks and
own-final/self-transform cycles. Source-free admission reproduces all outcomes.

## Replacement and non-goals

No whole-declaration replacement or trusted copied proof facts.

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
