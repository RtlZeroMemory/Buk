# META-QUOTE-001: Code, quotations and ordinary insertion

| Field | Value |
| --- | --- |
| Lane | L1 |
| Era / milestone | Era 2 / M3 |
| Minimum review tier | C |
| Depends on | META-DISCOVERY-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Add one public Code type with internal category, lexical identity, origin and
control-target bindings. Implement quotation of the approved expression/type/item
categories, Name/Fresh and insertion into all approved positions. Preserve lexical
quote stages and explicit lifting. Demand destination-sensitive facts only under a
unique owned insertion context. Feed output through existing declaration/body binding
and verification; establish one immutable output per request and the bounded
generation DAG. Provide lossless rendering via bukc expand, never reparse rendered
source.

## Canonical owners

- [language/grammar.md](../../language/grammar.md)
- [language/metaprogramming.md](../../language/metaprogramming.md)
- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Generate a schema module's declarations in an authored module and consume the same
Code in a registry without recreating nominal identities. Reject generated
modules/imports, wrong categories, duplicate names and string-to-code/name-path
injection. Test definition-site helpers, caller shadowing, fresh binders, nested quote
stages, mixed-stage refusal and explicit lift. Caller return/break/continue/failure
bindings survive inserted scopes; moving them across a new closure rejects. Source
type depending on an independent producer works; own-complete-set and own-shape cycles
diagnose deterministically. Projection rejects stale/forged Code.

## Replacement and non-goals

No privileged generated AST route, text reparsing or immutable-round scheduler.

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
