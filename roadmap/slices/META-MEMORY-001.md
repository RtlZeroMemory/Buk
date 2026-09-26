# META-MEMORY-001: logical memory and portable constants

| Field | Value |
| --- | --- |
| Lane | C |
| Era / milestone | Era 2 / M1 |
| Minimum review tier | C |
| Depends on | META-EVAL-001; ALLOC-PROTOCOL-001; RAWSTORAGE-001; TEXT-CONST-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Interpret the admitted RawStorage/Allocator operations over logical allocations with
target layout, alignment, endianness, bounds, initialization and provenance. Ordinary
allocating helpers take an explicit allocator; Meta.Scratch supplies root-request
storage. Implement aggregate/array/text materialization and consuming Freeze for
String/List/OwnedArray, validating and promoting the entire reachable immutable graph.
Extend existing static-data emission and projection. Prove an acyclic
Meta/Kernel/Memory bootstrap before assigning source files; ordinary Allocator types
remain stage-neutral.

## Canonical owners

- [language/metaprogramming.md](../../language/metaprogramming.md)
- [language/memory-allocation.md](../../language/memory-allocation.md)
- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [compiler/mir.md](../../compiler/mir.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Run one ordinary list/text helper with runtime storage and Meta.Scratch. Freeze a list
of views into scratch text and prove shared/subspan offsets survive reclamation.
Reject hidden raw address/capability, move-only constant, mutable/dangling edge,
uninitialized read, out-of-bounds, use-after-free and unsupported raw operation. Test
zero-sized and empty data, target-width/layout differences, allocation failure cleanup
and root/nested budgets. Retained Code/handles cannot dangle after scratch
reclamation. Record target data size and peak memory under the frozen M1 budgets.

## Replacement and non-goals

Reuse existing constant/static-data owners; no parallel aggregate serializer or
special collection evaluator.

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
