# META-BUILD-001: declared build actions and hermetic artifact flow

| Field | Value |
| --- | --- |
| Lane | C |
| Era / milestone | Era 4 / M5 |
| Minimum review tier | C |
| Depends on | META-TRANSFORM-001; META-QUOTED-001; DIST-001 (distribution integration) |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 4; prerequisite-gated |

## Goal and scope

Run build.buk as ordinary code declaring finite
Build.Run/Provide/generator/transform/check actions over named units. Tool actions
return handles, not immediate output bytes; later actions consume declared roots. Bind
exact tool/input/environment/network/target identities and atomic logical output
mapping. Enforce real host confinement for hermetic/shared reuse; permit only explicit
nonhermetic opt-out with no shared-cache claim. Package artifacts through existing
distribution ownership.

## Canonical owners

- [language/metaprogramming.md](../../language/metaprogramming.md)
- [language/modules-packages.md](../../language/modules-packages.md)
- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Build a two-step native tool/generated-schema pipeline with source-free consumer
packaging. Verify DAG order and self/downstream-cycle rejection, missing/duplicate
output refusal, tool nonzero exit and cancellation without partial publication. Test
child processes, symlink/root escape, undeclared environment/network/files, changed
tool/target/input membership and destination-only edits. Demonstrate actual isolation
on each claimed host, or label it nonhermetic. No direct imperative compiler
recheck/emit recursion is admitted.

## Replacement and non-goals

No manifest generation passes, private scheduler or ambient evaluator subprocess
access.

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
