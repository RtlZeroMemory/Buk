# INFER-ARRAY-DISCOVERY-001: discover inline array anchors with bounded child reuse

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C |
| Depends on | landed PR62; implemented within INFER-CALL-ANCHOR-001 |
| Unblocks | completion of LA1 for inline list/repeat arrays and their default provenance |
| Decisions | LA1, CORE-INFERENCE-001 delayed integer defaulting, W4; no new public semantics |
| Profile | stdlib-core |
| Status | landed within INFER-CALL-ANCHOR-001 as PR63 at `0cbfa430` on 7 October 2026, after direct owner authorization; no separate delivery |

## Goal and partition

Finish both inline literal forms under the existing whole-call inference rule.
`Pick([big, 2, 3], 40)` and `Pick([big; 3], 40)`, with `big: i64` and
`Pick[T](values: [T; 3], seed: T): T`, infer i64 before defaulting and execute
their intended native values in either argument order. Keep the canonical
simultaneous i32 default batch and exact fixed-type/range rules.

The [parent slice](INFER-CALL-ANCHOR-001.md) retains structural matching of
already typed arrays, selected unary/member results, indexed reads and receiver
evidence reuse. Its unfinished inline-list discovery branch and solely dependent
hooks were extracted as a whole under W4 on 6 October. On 7 October the owner
explicitly instructed: "Do the inline array discovery here (i grant permission)
and notice this in PR description." This supersedes the separate-delivery
boundary: this document preserves the array acceptance contract and historical
inputs, and the parent implements it in the same worktree and PR. LA1 is unchanged.

## Owners and invariants

- `ExpressionInference.discovery.expression` owns the type-only list/repeat
  summaries that feed the existing `inferEquations`/`call` region. Keep known
  child types as immutable evidence; contextualize only unresolved children.
  Neither a new anchor nor a default batch may rediscover solved child trees.
- Read normalized repeat extents through the existing
  `DeclarationCompletion.resolveConstantExtentWithBudget`,
  ConstantBinding/Meta and SemanticTypeCatalog owners. BodyBinding supplies
  declaration-only queries with synchronized canonical context. Do not create
  another constant evaluator, infer an unknown const family, or allocate a
  divergent identity.
- Ordinary BodyBinding remains the only value/ownership binder. Discovery never
  evaluates elements or repeat operands, builds captures, moves/retire values,
  grants authority or discharges resources. Preserve source order, Copy
  admission and existing backing/cleanup rules.
- Keep cumulative request work, cancellation and the original limits. No guard
  excluding legal nesting, raised budget, retry/widening search, primitive,
  spelling exception, Std wrapper or parallel binder is justified.
- Remaining default-related errors must name the defaulted literal and its
  provenance, as the parent acceptance requires. Do not reclassify the current
  wrong diagnostic as correct or undertake unrelated diagnostic redesign.

Canonical contracts: [inference](../../language/inference.md),
[arrays](../../language/arrays.md), LA1 in the
[decision log](../../development/decision-log.md), and the source/F# standards.

## Preserved findings and exact inputs

The [assessment and probe index](../assessments/infer-array-discovery-001/README.md)
preserves original bodies, manifests, intended oracles, hashes, checkpoint and
review identities. Checkpoint `92cc556c46c616a78e816488cb1c004a28177e1c` and
reviewed implementation `d17b5aa777a1cf7ba150a78336ebee438be4017e` remain history.
All six original reports and raw failures are retained in the parent worktree.

| Finding | Disposition and owning regression |
| --- | --- |
| S1 list-array and repeat-array evidence | transferred here; list/pinned, repeat/pinned, original mixed fixture and literal range/conflict bodies retain their intended outcomes |
| A2 / OBS-04 repeated known list-array children | one root cause, transferred here; original depth20 expression, hoisted and explicitly typed controls retain the default-work/native42 contract |
| S1 indexed reads, A1 member receiver repetition | repaired and retained in the parent; reuse its focused controls when this same discovery seam changes |
| OBS-01/02/03 nested/default test sensitivity and queue numbering | corrected in the parent; retain genuine nested equations and the unanchored initializer |

## Finite acceptance

| Case | Required outcome |
| --- | --- |
| Preserved list-array forward/named literal-first calls, typed element first/middle | i64 solution and native42; no relay local or explicit application |
| Preserved repeat-array call and pinned control; reversed named order | inferred and pinned forms agree on i64 and native42 |
| List/repeat u8 anchor plus sibling300 | SEM006 at300;255 accepted |
| Independently typed i32 seed beside i64 list/repeat evidence | exact conflict; no value-dependent retyping |
| Original nested singleton list depth20 and typed/hoisted controls | admitted within unchanged cumulative work limits and native42; reuse known child evidence rather than exponential rediscovery |
| Same leaf with unresolved sibling elements | only unresolved elements receive the common context; fixed contradictions remain errors |
| Element/repeat function with visible change effect | evaluated once by the ordinary binder in source order; repeat expression still evaluates once at extent0, per arrays.md |
| Named usize const, checked scalar extent expression, const-owner shadow/constraint controls | same normalized extent owner as annotations/repeats; no const inversion or new evaluator |
| Empty list and zero repeat boundaries | retain existing expected-type/Copy admission and exact extent diagnostics |
| No independent anchor and canonical independent default-class conflict | existing simultaneous i32 default law remains unchanged |
| Existing callback readiness, Take-before-borrow, retained request/work cancellation | existing readiness/ownership/cumulative request contracts remain |

Promote the preserved bodies to permanent run/fail corpus or existing meaningful
request-work helpers only after the owning repairs. Native assertions and exact
located diagnostics are required; compilation alone proves no runtime claim.
Session admission/capacity results and native results remain distinct.

## Publication and queue

The direct owner instruction above authorizes implementation here, superseding
the earlier separate-session requirement. Reuse the parent worktree and same
three independent reviewers; preserve every earlier report and failed execution
under its original identity. Follow the restored strict harness, tier-C reviews,
matching grants and authentic `validate -Profile stdlib-core` receipt. Keep
proven process-local Windows settings from the parent. No full-suite surrogate,
new broad performance campaign or borrow census. Land authority stays with the
orchestrator.

Delivery: parent including this inline-array contract ->
CALLABLE-THUNK-LINK-001 -> REVIEW-TIERS-001 -> reconciled MEMORY-SAFETY-003 and
the existing precision queue. Closure linkage, associated-family inversion,
literal widening, mutable-view writes and new failure/execution inference stay
outside this repair.
