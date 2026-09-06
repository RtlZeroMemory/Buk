# CORE-RESOURCE-002 acceptance inventory

Current publication and reconciliation status: [delivery status](roadmap.md#delivery-status--2026-09-06). This inventory does not certify full acceptance.

Maintainer publication exception (2026-09-06): correctness review was explicitly waived and commit/push authorized after reconciliation onto origin/main 30e60a8. This supersedes earlier publication holds below; it supplies no correctness clearance or S3 receipt. Implementation limits remain unchanged.

Implementation base (not the current remote tip): `7ac28d44b8b9f1cd83e20e8b38b3eddcf05d16c5`.
Mission: close construction exit ownership and bounded inline layout through
the existing Binding/HIR, MIR and ABI/LLVM owners. Publication profile:
`semantic-panic-trap`. Three independent read-only reviews cover correctness,
architecture/source-free boundaries, and Buk-source ergonomics.

The candidate adds a typed initialization plan to the existing construction
operation and deletes LLVM's initializer search and direct Panic return. It
shares the directional operand check between Binding, HIR and MIR. It admits
SmallList capacity zero and bounds logical layout even for zero-sized fields.
No additional parser, analysis, container, runtime or destruction protocol is
introduced. Named/computed extents, restricted-if and runtime breadth are outside
this slice. [Buk source standards](../development/buk-code-standards.md) apply.

Binary acceptance: every admitted initialized place has one disposition; callback
Panic cleans exactly its committed prefix and then enclosing cleanup; malformed
plans reject; large logical extents reject before proportional emission; source
and source-free consumers agree. Raw resource aggregates lacking a disposition
for a later exiting operand must continue to reject rather than acquire hidden
recursive destruction.

## Reachable semantic axes

| Axis | Bounded pressure test or structural boundary |
| --- | --- |
| Look/Take and Copy | Earlier typed failure followed by Take retains the original use owner; Copy layout and SmallList zero-capacity rejection. |
| MustDrop, success and Panic | OwnedArray zero/one/multiple committed prefixes, reverse cleanup then outer use; native marker traces. |
| Zero-sized logical owners | Same prefix cases with `[i32; 0]` payload fields; every cleanup still occurs. Nested zero-size products cannot evade ABI work limits. |
| Typed construction failure | Allocation rejection commits no elements; operand typed failure before Take uses existing failure cleanup. OwnedArray callback typed failure is structurally excluded by its infallible callback contract. |
| Rejection/returned ownership | Zero-capacity SmallList returns its rejected value; existing Set/Add resource matrix covers fresh, armed and nested payload ownership on normal/failure/Panic exits. |
| Discharge versus StorageReclaim | Explicit resource policy remains required; prefix rollback uses that policy and separately reclaims backing. Copy owners require no synthetic resource policy. |
| StorageDestination | Existing storage construction arguments and allocation failure continuations remain authenticated; native and source-free consumers forward the existing allocator. |
| Borrow/backing/Change | The initialized prefix is unpublished until success; no view of uninitialized backing is produced. Existing collection mutation/view and capture admission remain the owners. |
| Direct/specialization | Callback is Direct and infallible; specialized NoPanic target removes its plan edge. CFG and async liveness carry the explicit edge for enclosing execution. |
| Cancellation/crossing | No suspension or cancellation point exists inside the Direct initialization operation. Existing caller suspension/cancellation rules apply before/after it. |
| Iterator residuals | No new Iterator producer; existing collection consuming-iteration tests exercise residual ownership after construction. |
| Unsafe/effects | Marker output uses the existing audited test-only C boundary. Initializer Panic effects remain derived by the same call-effect owner. |
| Projection/source-free | Published Resource/Discharge facts are consumed after producer and Std source deletion, including construction prefix cases. No new serialized MIR format or public protocol. |
| Malformed IR/layout | Missing/mismatched/aliased construction plans reject; fresh invoke owners cannot cross a branch, disappear, duplicate, be silently discarded, or be counted as disposed by observation/IntoIter; hostile maximum/nested extents reject; admitted boundary layouts reverify. |
| Query/explain | No new query or public source identity in this resource checkpoint; the existing pipeline owns rechecks. The later execution override permits explanation implementation while publication is held. |

The focused construction/native filter executed 25 tests successfully on Windows,
including the nested zero-size layout boundary and SmallList resource rejection.
The native fact includes six source-free construction/rejection consumers after
source deletion, alongside its existing Set cases. The final focused run is in
`.buk/test-results/790dfd86a31641b2ad9fde85ff600c46`; its build had no warnings or errors.
Source-free fixtures are same-process Windows evidence;
they do not qualify fresh-process artifact trust or Linux support.

## Publication hold

The mandatory full correctness subagent review was stopped by a platform safety
flag for "possible cybersecurity risk". This is a platform review block, not a
compiler finding or shell permission denial. Earlier targeted investigations do
not replace the missing settled clearance. The separate architecture findings
were reproduced, fixed and cleared on targeted rereview; the Buk-source
ergonomics/product lens found no confirmed ceremony defect. Actual responses are
preserved under `.buk/reviews/core-resource-002/`.

No product-slice S3 has run, no receipt has been issued, and this candidate remains
uncommitted/unpublished. The execution owner subsequently authorized functionality
work to continue despite the review hold. CORE-EXPLAIN-001 now has a separate
[implementation checkpoint](core-explain-001.md); CORE-QUERY-001 also has an
unpublished [request accounting checkpoint](core-query-001.md).
The resource checkpoint's exact diff is preserved in the ignored review directory.
The only published work in this execution is
the separately reviewed live-main synchronization harness prerequisite at the
base commit above. Resource publication requires the missing independent correctness review;
do not retry by disguising its scope or invent clearance.

Full-review follow-up: fresh-result ownership now classifies binary operands by
the same consuming/observing rules as transfer verification, retaining the result
disposition requirement. A canonical-kernel checked-access mutation is rejected.
The unfixed pipeline already rejected this case with MIR061 before the ownership
pass, so no end-to-end acceptance or leak was demonstrated. The classification
correction is supported by targeted inspection; the test proves rejection, not
execution of that later check. The 303-test resource/borrow/query/explanation and
semantic suite passed, zero skipped, clean Release in
`.buk/test-results/d7aff110d4f645dd991adfe61cfd69af`. Full correctness clearance and
publication remain unavailable.
