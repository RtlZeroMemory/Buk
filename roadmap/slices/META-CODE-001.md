# META-CODE-001: Code inspection, quote patterns and bounded rewriting

| Field | Value |
| --- | --- |
| Lane | L2 |
| Era / milestone | Era 3 / M4 |
| Minimum review tier | C |
| Depends on | META-JSON-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 3; prerequisite-gated |

## Goal and scope

Admit authorized body inspection, quote patterns and the small
Walk/Rewrite/Type/Target/Origin surface. Syntax matching works on parsed Code;
semantic queries demand its recorded caller/expected/destination context. Define
normalization, alpha-binding and semantic identity independent of optimization. Walk
visits original lexical preorder; Rewrite is single bottom-up over the original tree
with no visit of replacements. Recheck transformed Code through ordinary admission.

## Canonical owners

- [language/metaprogramming.md](../../language/metaprogramming.md)
- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Test caller locals, generic fragments, context-dependent literals with and without
expected type, and unknown future names. Ignore trivia/redundant parentheses but
retain casts, try, await, take, short-circuit and ordering. Same-spelled different
functions do not have the same Target. Duplicate pattern holes and category errors
reject. Assert exact walk/rewrite visit counts and no recursive replacement loop.
Private imported executable bodies remain uninspectable; inspect-then-insert retains
identities and stale semantic facts invalidate.

## Replacement and non-goals

No public per-construct AST union, optimizer-sensitive matching or generic
compiler-pass interface.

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
