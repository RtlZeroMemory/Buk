# INFER-MATCH-TUPLE-JOIN-001: retain fixed tuple components through nested joins

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (three independent reviews requested by the owner) |
| Depends on | CALLABLE-RESULT-BACKING-001 (landed at `3ea58608fae54343eb41f259939e59c63df6aa82`) |
| Unblocks | INFER-CALL-ANCHOR-001, resumed from preserved checkpoint `399688f2796e1f042dbbf43400b5e213800a162f` onto landed PR62 |
| Profile | stdlib-core |
| Status | landed as PR62 through `land -Rebase` at `50b4375647f18ff64430af253fa19b8e911b78fa` |

## Contract and owners

[Local inference](../../language/inference.md#expected-structure-and-anchored-matches)
already requires independently fixed evidence to reach structural components before
[integer defaults](../../language/inference.md#delayed-integer-defaulting--separate-semantic-amendment).
No public semantic decision changes. ExpressionInference owns immutable discovery
and structural joins; BodyBinding alone binds values and branch state;
PatternBinding owns immutable payload evidence, the shared Copy-view join adapter
and ordinary pattern binding;
NumericBinding owns target-width literal admission.

On exact base `3ea58608fae54343eb41f259939e59c63df6aa82`, a tuple
`(0, Count())` with `Count(): usize` loses its second component when its first
literal is unresolved. A nested literal-only match then supplies a complete
`(i32, i32)` result which overrides the fixed usize. The exact reproduction is
the corpus case `run/match-join/nested-tuple-declared-result.buk`.

Retain partial structural evidence without interning/publishing partial contracts.
Gather fixed components through nested matches before committing unresolved
integer defaults. Fixed mismatches remain located exact conflicts; range errors
stay at their literal. No wider-type search, retries, syntax-specific owner,
parallel binder, duplicated runtime evaluation or annotation workaround.
Preserve Never, branch state, cleanup, source evaluation order, cumulative request
work and cancellation. Existing default-class scheduling remains unchanged.
An undiscovered value is distinct from a defaultable integer position: ordinary
binding must still establish bind-only fixed evidence before a sibling defaults.
Mixed Copy-view/value components use the existing payload read; all-view components
stay views and non-Copy or MutView authority is not weakened.

## Finite acceptance matrix

| Requirement | Scenario and observable evidence |
| --- | --- |
| Declared result anchors a nested tuple | Exact reproduction observes count 5, count 3 and count 99 and native exit 42; demonstrate failed-before/passed-after |
| Component solution ignores arm order and nesting | Small permutations with typed local and pattern payload; existing simple usize tuple regression stays |
| Bind-only evidence precedes defaults | Indexed and callable u8 results, both arm orders and nested literal tuples execute their selected values; located fixed-conflict and range neighbors |
| Existing view adaptation is structural | Mixed Copy-view payload/literal components in both orders and nesting execute; an all-view consumer retains View; a non-Copy payload cannot manufacture ownership |
| Fixed values remain fixed | i32 in a usize component produces SEM019 at the conflicting value |
| Target-width range checking | 256 against a u8 component produces SEM006 at 256; boundary 255 succeeds |
| Unanchored components default | Literal-only tuple components stay i32; existing independent default-class and Never controls |
| Ordinary execution and cleanup | Unchanged NativeIoReadExactTests and NativeIoReadUpToTests check actual bytes, errors, counts and Panic cleanup; relevant ownership controls |
| Request lifetime | Existing cumulative inference/cancellation controls plus one nested tuple control if the discovery traversal changes |
| Publication | Focused tests, check, three independent Sol6.1 XHIGH reviews, final commit, actual build -Full, grants and one authentic stdlib-core validate |

No selected-result expansion from the held call-anchor candidate is copied here.
Its required INFER-ARRAY-DISCOVERY-001 remainder is owned by the unchanged spec in
the preserved parent branch at the held commit; it follows call-anchor before
CALLABLE-THUNK-LINK-001, REVIEW-TIERS-001, MEMORY-SAFETY-003 and the existing
borrow/language queue. That remainder is not completed by this prerequisite.

## Execution evidence

The permanent exact reproduction failed on the base compiler with SEM019 at
Count(), actual and the count return (2026-10-07, `before.log`, one failed
corpus row). The initial setup build was invalidated by an input edit during
execution and is retained separately as `invalidated-build.log`; it is not
semantic evidence.

The structural summary keeps independently fixed components while distinguishing
defaultable integers, bind-only unresolved values and terminal edges. The shared join gathers these facts before its
default pass and projects the component context through nested tuples/matches.
Only complete tuples are interned. BodyBinding selects this structural anchor
before a later complete arm can displace earlier component evidence; all
ordinary pattern, transfer, availability, cleanup and diagnostic owners remain.
KEEP: ExpressionInference, BodyBinding, PatternBinding and NumericBinding retain
their existing unique capabilities. COLLAPSED: all-or-nothing tuple discovery
is replaced by the shared component summary. No new primitive or production owner.

The first focused run passed 199 tests. A stronger negative with a later complete
fixed tuple then demonstrated the diagnostic at the earlier Count() instead of
the conflicting actual; `conflict-before.log` retains that failure. After the
anchor-order correction, `focused-final.log` records 252 passed, zero failed and
zero skipped. That run includes all four new corpus rows, the existing match-join
corpus, ExpressionInferenceTests, SemanticFoundationGenericTests (including the
independent default-class negative), unchanged ReadExact and ReadUpTo classes,
SemanticFoundationOwnershipTests, native call evaluation/selected-branch controls,
and the extended cumulative-work/cancellation controls. The latter retain their
original callback rows and add wide/nested tuple and cancelled/fresh tuple rows.
Grants preparation reported 37 Std sources, zero violations and compliance.
The pre-review check passed truth, format, build reuse, architecture with 33
passing gate tests, all ten tracked locks, scalars and diff-check.

Round-one review found two in-scope boundaries. Independent frozen-image session
probes retained SEM019 for a bind-only u8 indexed component (`probes/index/before.log`)
and a mixed Copy-view/literal component (`probes/view/before.log`). The architecture
finding duplicates the first semantic finding; the consolidation ledger preserves
all three original reports and both failures. The repair preserves the existing
ordinary binder fallback for unresolved positions and extracts the existing scalar
Copy-view adapter into PatternBinding for reuse at structural positions. It adds
no indexing/callable discovery expansion or second binding route.

The repaired focused matrix executed 257 tests: 255 passed and two new fixtures
stopped before their intended assertions because of missing Option admission and
unadmitted Box storage in a union. Corrected admitted fixtures use Std.Kernel for
GetChecked and a move-only Token for the non-Copy control. A subsequent setup-only
run also exposed prohibited local shadowing; that source was corrected. The final
two-case delta passed 2/2 with zero skips (`r1-fixture-final.log`). The 255 other
passing rows include the bind-only native/order/nesting case, located bind-only
range/conflict neighbors, existing contract controls and unchanged IO/ownership
tests. The failed setup runs are retained as `r1-repair-focused.log` and
`r1-fixture-corrected.log`; they are not treated as passing evidence.
The repair check passed truth, format, architecture and all 33 gate tests, ten
locks, scalars and diff-check (`r1-repair-check.log`).

Round two remained uncleared at the all-view/bind-only interaction: the adapter
collapsed Integer and Unresolved to the same optional fact and treated an unknown
producer as proof of a mixed value edge. The preserved indexed witness failed
SEM019 at its View consumer. The slice stopped at the normal two-round cap.
On 7 October, the orchestrator exercised the human's explicit delegated decision
authority and authorized one bounded correction and one targeted recheck by the
same three reviewers. That exception is retained verbatim beside all original
reports as `authorized-continuation-2026-10-07.md`; no review identity, slice,
branch or counter is reset, and the exception grants no publication clearance.

The adapter now consumes known-type, proven-value and undiscovered producer facts.
An undecided view/value component remains unresolved through completion and is
finished by ordinary binding. Case/product construction retains its proven value
disposition while its nominal type still needs context; it does not discover a
new type or change the default batch. A focused adjacent consumer probe retained
the earlier contextual-constructor failures in `probes/constructor-value/before.log`.
The final correction passed 257/257, zero skipped (`authorized-value-focused.log`),
including the extended real native fixture: indexed and local-callable views in
both arm orders and both selected branches, distinct referents 20 and 22, a
bind-only Copy value, and scalar/tuple contextual constructors. Existing mixed
literal/view, discoverable all-view, non-Copy, fixed/range, Count, IO, ownership,
default-class, Never and request-lifetime controls remain in that focused matrix.
Both preserved indexed-view and constructor-value witnesses subsequently passed
their session compilation checks (`probes/*/after.log`); these compile-only
checks make no runtime claim. `authorized-check.log` passes the checkpoint,
including 33 architecture tests, all ten locks, scalars and diff-check.

The authorized targeted recheck identified an affected contextual-closure sibling:
fresh closure construction was classified as an undiscovered producer, so a known
Copy View of a callable could not supply its payload contract. The frozen witness
failed SEM299 at 4:60 and SEM031 at 5:12 (`probes/callable-view/frozen.log`). All
three exact-tree reports withheld clearance; no S3 or PR was produced.
Decision D-2026-10-07-02 authorizes the finite classifier completion and one further
targeted recheck by the same reviewers. The exact decision is preserved in
`authorized-closure-completion-2026-10-07.md` beside the unchanged earlier reports;
this is a continuation with all round history retained, not a counter reset.

Closure construction now retains its proven value disposition in the existing
producer classifier without inventing a callable type. Scalar and structural
consumers reuse the same Copy-view adapter and ordinary contextual closure binder.
The native fixture calls scalar/tuple consumers in both arm orders, including
grouped fresh closures, and observes distinct invocation results 22 and 24 on both
selected branches. Existing unknown producer, all-view, fixed/range and authority
controls remain. `closure-focused.log` passed 312/312 with zero skips: the nine
new corpus cases and unchanged match controls, 53 ClosureContextTests (including
explicit parameter-authority negatives), the prior inference/generic/ownership,
IO and six query controls, and selected native call/branch controls. The preserved
callable-view witness subsequently passed its session compilation check
(`probes/callable-view/after.log`); only the real native fixture claims invocation
results. Grants preparation found 37 Std sources, zero numeric-policy violations
and compliance after one grant pass. Exact-tree recheck and terminal S3 evidence
for this completion are still required.
`closure-check.log` passes the complete pre-review checkpoint, including 33/33
architecture tests, all ten tracked locks, scalars and diff-check.

The three independent review reports, attestation and authentic final
stdlib-core receipt are required publication evidence under `.buk/` in the slice worktree. The final
full suite belongs only to validate. No base full suite, broad census, pending
candidate integration or array-discovery completion is claimed here.

## Strict publication outcome (7 October 2026)

The same three reviewers cleared the final exact tree after the authorized closure
classifier completion, preserving every earlier report and failed witness. The
single authentic final `validate -Profile stdlib-core` passed all ten profile
steps, including 7595/7595 tests with zero skips, native exit42, strict numeric
policy, architecture, locks, truth, format and diff checks. Its receipt is
`.buk/receipts/stdlib-core/3ea58608fae54343eb41f259939e59c63df6aa82-73d556231f7cc3033a4471473ec7d829899fa78c8e84b54179b85a6f8128d0fe.json`
in the prerequisite worktree, SHA256
`327c65ba0bdaee02b3612d04e11fa31b0e2d5a2e91d5c6e9f8ab9ffb19be8c91`.

PR62 landed through `land -Rebase` at
`50b4375647f18ff64430af253fa19b8e911b78fa`, retaining receipt tree
`c73c1bb565354fb811683a65549985a632278467` without another full suite. That
receipt proves the prerequisite tree; the retained call-anchor integration needs
its own combined focused checks, targeted reports and authentic receipt.
