# META-DISCOVERY-001: package reflection and ordinary test discovery

| Field | Value |
| --- | --- |
| Lane | S |
| Era / milestone | Era 2 / M2 |
| Minimum review tier | C |
| Depends on | META-CONST-IDENTITY-001; TEST-001 |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Expose explicit Module/Package handles, complete declaration/type/function indexes,
source-header enumeration and typed metadata filters. Add source-defined
caller-location defaults and wrapper forwarding. Replace TEST-001 discovery with a Buk
reflective runner using its existing failure/Panic/filter/output contract; migrate its
marker to typed Testing.Test metadata and all first-party tests atomically. Test
functions become internal in test-only modules; their bodies retain ordinary access to
local private helpers. The CLI supplies a fixed ordinary runner entry in the tested
package, not a synthesized list. Authenticated internal Func handles are direct
identity references without new lexical imports. The CLI's ordinary per-module
diagnostic pass rejects private marked tests and invalid signatures before execution.
Implement fact-specific barriers so a registry does not wait on its own body.

## Canonical owners

- [language/metaprogramming.md](../../language/metaprogramming.md)
- [std/testing.md](../../std/testing.md)
- [compiler/query-engine.md](../../compiler/query-engine.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Run a multi-module test package with successful, failed and panicking tests, invalid
signatures, filtering and JSON output. Compare names/order/results/locations to
TEST-001. Test no tests, internal tests across modules without textual imports in the
fixed runner, private helpers called inside their owning test, private marked-test
diagnostics (never silent omission), private Func-handle refusal, dependency
public-only indexes, added/removed metadata and logical caller forwarding. A
declaration query in Main does not wait for Main's body; incomplete shape waits and a
real cycle diagnoses. Repeat after source deletion and under different query
scheduling. M3 extends the same graph to generated tests; no synthetic alternate
engine remains.

## Replacement and non-goals

Delete compiler-specific test discovery and structural test marker after consumer
migration; keep runner containment/CLI machinery.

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
