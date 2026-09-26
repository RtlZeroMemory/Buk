# META-COMPANION-001: source-free compile-time execution and exact inputs

| Field | Value |
| --- | --- |
| Lane | C |
| Era / milestone | Era 2 / M1 |
| Minimum review tier | C |
| Depends on | META-MEMORY-001; BKI-ENCODING-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Export lazy content-addressed verified bodies using the generic-capsule format and
deduplicated private execution closure. Add declared Meta.Text/Bytes reads,
target/profile/features and logical caller input identity. Authenticate schemas,
signatures, origins, target overlay, authority and closed dependencies before
execution. Record exact dynamic reads and failures for cache reuse; expose request
explanation. Distribution product DIST-001 remains separate and is not a prerequisite
for these tests.

## Canonical owners

- [compiler/projection-interface.md](../../compiler/projection-interface.md)
- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [compiler/incremental-compilation.md](../../compiler/incremental-compilation.md)
- [language/modules-packages.md](../../language/modules-packages.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Delete dependency source and compare results, errors and origins against
source-present cold/warm builds. Reject missing/corrupt/oversized companion, forged
handle/authority and dependency-file reads during consumer compilation. Private
helpers execute but are not publicly inspectable. Test changed body with unchanged
signature, negative fact, missing file, directory membership, symlink escape,
feature/target and caller-site edits. Reuse under a stricter budget rejects if
counters exceed it. Ordinary import/hover loads no companion. Close the full M1
feasibility matrix before M2 breadth and publish companion-size/cost evidence.

## Replacement and non-goals

One verified-body encoding; no source/native fallback or second evaluator.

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
