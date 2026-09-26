# META-EVAL-001: ordinary functions in the MIR evaluator

| Field | Value |
| --- | --- |
| Lane | C |
| Era / milestone | Era 2 / M1 |
| Minimum review tier | C |
| Depends on | QUERY-DRIVER-001; HIR-COLLAPSE-001 (portable verified-body owner decision) |
| Decisions | MV2 (accepted Meta architecture) |
| Profile | stdlib-core |
| Status | queued for Era 2; prerequisite-gated |

## Goal and scope

Use the existing per-function query driver to obtain verified, dependency-closed early
MIR while other declarations are binding. Put the request contract in a
dependency-neutral owner, not a project cycle. Implement ordinary scalar functions,
calls, branches, loops, mutation, typed failure, cleanup and target-width arithmetic
in the one evaluator. Infer compile-time-only calls through recursive helper chains
while preserving runtime/static boundaries. Add `const e;` (Unit/Never) and exact
read/counter recording. Keep the finite symbolic term normalizer; migrate concrete
scalar folding and remove its old implementation after parity. Do not build a JIT,
reflection breadth or a second lowering.

## Canonical owners

- [compiler/meta-evaluation.md](../../compiler/meta-evaluation.md)
- [compiler/query-engine.md](../../compiler/query-engine.md)
- [compiler/mir.md](../../compiler/mir.md)
- [Meta delivery and shared acceptance](../meta-architecture-freeze.md)

## Acceptance

Run the same helper natively and at compile time, including overflow, short-circuit,
failure/catch and cleanup. Test runtime input in a static position, executed forbidden
IO/FFI, and an untaken runtime operation. Prove one reentrant const/signature cycle
diagnoses with its chain; cancellation and limits publish no success. Prove recursive
stage inference is independent of request order. Measure cold/warm time, peak memory,
request counts and no-Meta overhead before breadth; freeze numeric workload budgets in
this slice before implementation. The full M1 exit additionally waits for MEMORY and
COMPANION evidence.

## Replacement and non-goals

Delete concrete scalar evaluation after equivalent results/diagnostics; retain only
symbolic normalization.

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
