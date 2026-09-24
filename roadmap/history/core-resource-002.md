# CORE-RESOURCE-002 acceptance inventory

Current publication and reconciliation status: [historical exception](../roadmap.md#historical-exception--2026-09-06).

## Accepted bounded construction slice — 2026-09-06

Published `652be5f9aa2dc1a03f74a143646eb7b5ac7d182a` after the exact reviewed
`semantic-panic-trap` receipt: 972 passing tests, zero skips, HIR/MIR/LLVM lanes
62/89/30, and native exit 42. The pre-publication record below preserves the
reproduction, focused evidence and scope of that acceptance.

Reentered after baseline and clean-sync publication at `38fba5ee`. Three fresh
independent read-only reviews inspected the inherited construction implementation
and reachable axes below. They found initializer-capture authentication omissions
and missing tuple-field storage reclamation. HIR/MIR now authenticate repeatable
Look/Change captures, positional indices, nested types and mutable Change places;
MIR uses ordinary argument verification and checks the initializer result type.
The existing LLVM aggregate traversal now includes tuples. No second construction
or destruction owner was added.

The old MIR admitted four malformed capture/result mutations. The ordinary tuple
scope-exit reproduction trapped instead of returning 42. Both defects are repaired.
Focused acceptance passed 51 tests, zero failures/skips, with a clean Release build
in `.buk/test-results/ce45954a4c834e9cb039a43fc73309bd/`. This includes independent
HIR type/place/index/immutable/Take mutations, MIR capture/result and prior plan
mutations, ordinary tuple reclamation, nominal/tuple storage payload success and
partial Panic, and existing resource/disposition neighbors.

The native construction matrix now includes observable byte-count rejection:
initializer marker I never appears, no element is committed, outer cleanup Z runs
once and handled failure returns 42. Nominal/tuple storage-only callbacks exercise
reclamation with no semantic Discharge policy; exact 42/101 exits also require the
startup allocation-balance check to pass. These five new cases join the existing
six construction/rejection consumers after producer and Std source deletion.

All confirmed findings received targeted rereview and are clear. Terminal
`semantic-panic-trap` S3 and publication subsequently passed as recorded above. This is same-process
Windows evidence, not fresh-process artifact/trust or Linux qualification.
The tuple construction fixture uses a transparent alias; inline tuple generic
argument spelling remains outside its evidence. Its zero-size replay changes the
outer Resource, not the storage-bearing payload. Original zero-sized element
prefix cases remain unchanged; byte-count overflow requires nonzero element size.
Raw aggregates still acquire no hidden recursive semantic destruction. Closure
inference, runtime, source-free distribution and explanation acceptance remain
separate obligations.

## Historical delivery and evidence

Maintainer publication exception (2026-09-06): correctness review was explicitly waived and commit/push authorized after reconciliation onto origin/main 30e60a8. This supersedes earlier publication holds below; it supplies no correctness clearance or S3 receipt. Implementation limits remain unchanged.

Delivered in `c16057a`; remaining acceptance is scheduled by the current roadmap.
Historical implementation base (not the current remote tip): `7ac28d44b8b9f1cd83e20e8b38b3eddcf05d16c5`.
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
this slice. [Buk source standards](../../development/buk-code-standards.md) apply.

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
| Query/explain | No new query or public source identity in this resource checkpoint; the existing pipeline owns rechecks. Explanation was subsequently delivered with this work; neither inventory gains full acceptance from publication. |

The focused construction/native filter executed 25 tests successfully on Windows,
including the nested zero-size layout boundary and SmallList resource rejection.
The native fact includes six source-free construction/rejection consumers after
source deletion, alongside its existing Set cases. The final focused run is in
`.buk/test-results/790dfd86a31641b2ad9fde85ff600c46`; its build had no warnings or errors.
Source-free fixtures are same-process Windows evidence;
they do not qualify fresh-process artifact trust or Linux support.

## Historical review hold and later delivery

The mandatory full correctness subagent review was stopped by a platform safety
flag for "possible cybersecurity risk". This is a platform review block, not a
compiler finding or shell permission denial. Earlier targeted investigations do
not replace the missing settled clearance. The separate architecture findings
were reproduced, fixed and cleared on targeted rereview; the Buk-source
ergonomics/product lens found no confirmed ceremony defect. Actual responses are
preserved under `.buk/reviews/core-resource-002/`.

At that checkpoint no product S3 or receipt existed and the work was unpublished.
The owner authorized further explanation/query work, preserving separate
inventories and patches. All three were subsequently delivered in `c16057a`
under the explicit exception in the delivery header. No successful product S3
or independent semantic clearance is inferred from that publication. New slices
use the normal review/receipt route; do not disguise scope or invent clearance.

Full-review follow-up: fresh-result ownership now classifies binary operands by
the same consuming/observing rules as transfer verification, retaining the result
disposition requirement. A canonical-kernel checked-access mutation is rejected.
The unfixed pipeline already rejected this case with MIR061 before the ownership
pass, so no end-to-end acceptance or leak was demonstrated. The classification
correction is supported by targeted inspection; the test proves rejection, not
execution of that later check. The 303-test resource/borrow/query/explanation and
semantic suite passed, zero skipped, clean Release in
`.buk/test-results/d7aff110d4f645dd991adfe61cfd69af`. Full semantic-consistency
clearance remains outstanding; exceptional publication does not supply it.
