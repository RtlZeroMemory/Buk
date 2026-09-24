# S14 — early-exit patterns and surviving bindings

Prepared successor to the verified S13 publication. The owner prioritizes this complete source feature before numeric/flags, ranges and generated-program optimization. `lang.surviving-pattern-bindings` depends on ordinary control flow and borrowing; the later numeric/LLVM lanes are not prerequisites. This plan records the implementation boundary; admission and executed evidence are reconciled by the final S3 receipt.

## Outcome and semantic authority

Implement CORE-PATTERN-EXIT-001 exactly as [control patterns](../../language/control-patterns.md#negated-pattern-and-surviving-bindings), [grammar](../../language/grammar.md) and [source ergonomics](../../language/source-ergonomics.md) specify. A standalone `if value is not pattern` without else makes the positive pattern bindings available afterwards only when every path through the body has no normal successor. Use existing Return/fail/Panic/Trap, correctly targeted break/continue and Never-call control-flow rules. Evaluate the scrutinee once. Preserve ordinary Look/Copy/explicit Take, actual backing, unmatched residual resources and explicit cleanup.

No new let-else, guard, Option-to-failure conversion or cleanup mechanism; binding forms with else/compound Boolean conditions are outside initial admission. Nonbinding negation follows ordinary Boolean rules. An incomplete exit establishes no post-if binding. The separate restricted-if human readability gate is unchanged and does not block this accepted feature.

## Complete implementation boundary

Trace existing is-pattern parsing, pattern binding/refinement, CFG exits, HIR/MIR dominance and ownership, specialization/import and formatting before editing. Extend these shared owners; do not lower this to a bypass that invents binding scope, loses unmatched resource state or weakens verification. Preserve S13 callable/partition/backing invariants. Make source behavior, independently verified internal state and a real parser or argument-processing consumer agree before broadening fixtures.

Deliver one representative production consumer using existing APIs. Do not require the later enums, ranges or Std rewrite merely to demonstrate this feature. Tests may use small independent fixtures for the remaining matrix. A benchmark claim is not required; preserve existing compiler throughput checks.

## Required finite test matrix

- Both pattern outcomes; evaluate side-effecting scrutinees once; Copy, borrowed and explicit Take bindings; Option and an existing payload union; shadowing and inaccessible names.
- Every admitted exit family and nested all-exiting bodies; nearest invalid body with one continuing path; correctly versus incorrectly targeted loop exits; explicit restrictions for else/compound binding conditions.
- Matched and unmatched resource payloads, partial moves, overlapping Take, temporary-backed escape, retained loans and source invalidation. Independent expected cleanup counts/order on success, typed failure and controlled Panic; preserve Trap's distinct behavior.
- Direct, generic and source-deleted imported consumers; source-present/native behavior on actually executed targets. Independently malformed HIR/MIR dominance, binding availability and ownership facts must reject. Do not infer fresh-process or cross-platform evidence from weaker runs.
- Formatter/parser fidelity and diagnostics, plus an actual parser/argument consumer with successful, rejected and early-exit input. Compilation-only assertions do not establish value, evaluation-order or cleanup claims.

## Review, publication and recovery

One fresh Luna XHigh executor owns all tracked edits/harness commands. It uses its own bounded Luna research helpers. After two similar or migrating failures, trace producer/consumer facts and choose a discriminating experiment before another edit; fix the smallest complete owner and affected siblings. Do not add shims, new intrinsics, verifier exceptions or implementation-shaped expectations.

Three independent final reviewers attack: (1) source semantics, scope, diagnostics and Buk ergonomics; (2) CFG/dominance, ownership, backing, residual resources and cleanup; (3) generic/import transport, malformed-state rejection, architecture, consumer evidence and test completeness. Each applies specification alignment, strategic maintainability and test adequacy, including negative/boundary interactions. Consolidate and verify findings, repair with regressions, obtain final-candidate rechecks and exact acknowledgments.

Reconcile actual capability/acceptance evidence without broad completion claims. Follow the current strict review/attestation and one settled matching `stdlib-core` S3 through `pwsh ./tools/buk.ps1 ...`; publish, verify fresh origin/main and clean state, write `.buk/product-workers/S14/handoff.md`, send the required completion callback and stop. Numeric/flags becomes the next separately assigned publication. No source semantics are changed by this scheduling decision.
