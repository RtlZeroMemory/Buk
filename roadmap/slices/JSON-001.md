# JSON-001: streaming JSON and handwritten serialization protocols

| Field | Value |
| --- | --- |
| Lane | S |
| Era / milestone | Era 2 / M3 consumer |
| Minimum review tier | C |
| Depends on | STRING-001; PARSE-001; FLOAT-001; GENERIC-IFACE-001; GENERIC-EFFECT-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Deliver the existing designed Serializer/Deserializer data model and
Json.Write/Serialize/Deserialize family with complete exact generic, source/sink error
and storage contracts. Implement a borrowed validating cursor and streaming writer,
explicit JsonLimits and optional owned output. No mandatory DOM or runtime reflection.
Keep handwritten conformances as the independent oracle for later derived
implementations. An optional owned DOM is not needed to close this slice.

## Canonical owners

- [std/serialization-json.md](../../std/serialization-json.md)
- [std/platform-io.md](../../std/platform-io.md)
- [language/failure.md](../../language/failure.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Round-trip bool, integer/float boundary values, Unicode/escapes, Option,
sequences/maps, structures and unions. Negative cases cover malformed UTF-8, invalid
numbers, truncation, depth/size/member limits, unknown/duplicate/missing fields and
explicit tag/default policy. Test short writes and sink/source failure; partial output
is documented and not called atomic. Allocation failure destroys only newly
constructed state. Exact errors preserve source/sink failures. Verify borrowed token
lifetimes and no hidden owned intermediate. Use native corpus plus independent
expected-byte and malformed-input fixtures.

## Replacement and non-goals

No alternate Json naming family or reflection-based runtime serialization.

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
