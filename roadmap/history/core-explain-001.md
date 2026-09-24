# CORE-EXPLAIN-001 implementation checkpoint

## Accepted bounded explanation slice — 2026-09-06

Published `cb523f8d3aad14ce8924045c3ee4565ab1445540` through the exact reviewed
`semantic-panic-trap` receipt: 977 passing tests, zero skips, HIR/MIR/LLVM lanes
62/89/30 and native exit 42. The pre-publication record below preserves its scope.

Reentered after resource acceptance publication `652be5f9`. The existing single
explanation owner now appends bounded source-operation records after verified
library projection: Take call-entry retirement/cleanup transfer, typed-failure
capture/propagation and selected conversion, storage destination, and explicit
Panic. Source identities include the snapshot, enclosing source origin, operation
range and argument index. No semantic IDs, guessed Copy, eager initializer
invocation or path-sensitive execution claim is introduced.

Public/source-free rows still share projection facts; private operation witnesses
are source-only. Explicit and omitted enclosing storage forwarding normalize
together, while an explicit auxiliary allocator remains a distinct selection.
Human and JSON adapters consume the same records. The existing public API diff
still uses canonical projection changes, and authenticated single-file repair
retains exact candidate membership and HIR/MIR/public-hash revalidation.

Source requests expose the existing cancellation/limit policy. Each visited
statement/expression charges `explanation-work` against `MaxEvaluations` separately
from query evaluation counts. Repair preflight inherits cancellation/limits and
propagates cancellation/capacity instead of silently omitting a repair. Ordinary
non-equivalence still offers no repair. This adds no persistent cache or solver.

Three independent read-only reviews inspected inherited and changed explanation,
projection and repair behavior. Confirmed auxiliary-forwarding wording and swallowed
preflight cancellation findings were fixed and received targeted rereview.
Focused explanation evidence: 17 tests passed, zero skipped, clean Release build
in `.buk/test-results/f17bc693ed5744219f7a4e70233acd29`. Cases cover armed-resource
Take with earlier failure, captured/identity/direct-From continuation witnesses,
nested match/catch identities, explicit/inferred/auxiliary storage, OwnedArray
initializer-body records, Panic, public/source-free parity, API differences,
authenticated/stale/range/overlap repairs, traversal exhaustion and recovery,
pre-cancellation and repair-preflight capacity. Mid-preflight cancellation is
checked by the explicit propagation branch and shared token, not controlled
scheduling. Terminal S3 and publication subsequently passed as recorded above.

Source dependencies, erased runtime-dispatch projection, full private execution
history, filesystem/LSP save, fresh-process distribution and Linux qualification
remain open. These limitations are reported rather than inferred away. The
historical chronology below does not provide new review or test exceptions.

## Historical delivery

Current publication and reconciliation status: [historical exception](../roadmap.md#historical-exception--2026-09-06). This inventory does not certify full acceptance.

Maintainer publication exception (2026-09-06): correctness review was explicitly waived and commit/push authorized after reconciliation onto origin/main 30e60a8. This supersedes earlier publication holds below; it supplies no correctness clearance or S3 receipt. Implementation limits remain unchanged.

Delivered with resource/query work in `c16057a`; acceptance remains incomplete.
The earlier resource review hold allowed implementation to continue and preserved
prospective tree `8b35d5a293069c8c7d6fad240eaf908a0d8fd8e7` under
`.buk/reviews/core-resource-002/checkpoint.patch`. That historical checkpoint and
base `7ac28d44b8b9f1cd83e20e8b38b3eddcf05d16c5` are not current checkout targets.

Mission: one snapshot-bound explanation result for ownership, failure, storage,
borrow, execution and API, using existing semantic, MIR and projection facts;
one authenticated single-file repair path. No language admission, new semantic
analysis, persistent cache, general editor transaction system or runtime breadth.
The recovery profile remains `semantic-panic-trap`; select additional lanes
when actual follow-up changes require them. The earlier combined candidate
received no successful product S3 receipt.

Production owners are `CompilerSession` and `SemanticExplanations` in the existing
compiler service, `Projection` for public identity/hash and API comparison, and
the existing canonical-fix producers and MIR borrow-conflict origin records.
Human and JSON adapters consume the same explanation record. Public projections
use the existing library verifier before entry policy, not another HIR pipeline.

## Implemented checkpoint

- Six CLI subjects and human/JSON renderings expose snapshot identity and stable
  public declaration keys. `explainSourceFree` uses the same contract view over
  authenticated dependency declarations and lazily loaded relation summaries.
  API views reuse the existing synthesized declaration renderer for type,
  interface and signature detail; nominal conformance views retain exact selected
  members and associated facts. Parity is exercised after producer source deletion.
- `Projection.inputPublicContract` extracts the existing emitter hash calculation;
  the emitter and service use that single function. API comparison consumes the
  existing package-diff owner.
- Executable borrow explanations group canonical conflicts and carry source
  witness ranges without exposing private solver IDs.
- Executable execution explanations retain NoSuspend and retained-backing
  suspension conflicts through the existing specialization/frame and relation
  owners. The compiler still rejects invalid crossings; explanation inspection
  does not manufacture a verified MIR state. Source witnesses cover the live
  value and suspension statement, including original generic source mappings.
  Different requirements have distinct identities. No speculative repair is
  offered. Erased-interface public projection currently fails with BKI101 before
  explanation; callable-based cases do not close that gap.
- A report can offer one compiler-produced canonical candidate after an actual
  preflight. Repair requests bind snapshot, file, source fingerprint and expected
  unchanged public hash. Application requires exact membership in the snapshot's
  binder-produced canonical candidates, checks ranges/overlaps, stages immutable
  source bytes, then rechecks HIR, public projection and CodegenReady MIR.
  HIR dump equality alone is not treated as authorization: it omits template bodies.
- Invalid repairs return no candidate bytes and change no file. The versioned
  `SemanticDocument` boundary applies the same proof to one in-memory document,
  then atomically compares its captured version before updating. Stale or
  overlapping repairs preserve the current document. All accepted edits advance
  its version, including restoration of identical bytes; reads copy source bytes.
  A filesystem save/LSP adapter is not implemented. No Clone, Shared, allocator
  insertion or guessed relation repair is introduced.

Focused evidence: nine tests executed and passed, zero skipped, with a clean
Release build, in `.buk/test-results/a941b55384b74b9b8600daf835dcb3c1`.
The filter covers `SemanticExplanationTests`, the existing versioned semantic
report test, and reset/rewind borrow diagnostics. It verifies source/source-free
public parity for ownership/failure/storage/borrow/execution/API, private edit
hash stability, changed Panic contract/API consequence, source rejection,
canonical generic-argument repair, stale/file/overlap/range/intent rejection,
and source-linked borrow conflicts. Additional cases retain compiler-owned
rejection causes/ranges for ownership, fallible resource Take and missing storage.
Targeted architecture/product reviews found
and cleared missing result-type facts and missing witness/location context; tests
now assert prior/current result types, witness roles, file/offset/diagnostic
context, and exact repair replacements. These are checkpoint findings, not full
slice or resource correctness clearances. Actual reports are retained under
`.buk/reviews/core-explain-001/`. This is Windows, same-process evidence.

The document transaction and shared-session refactor passed 24 focused explanation
and query tests, zero skipped, with a clean Release build in
`.buk/test-results/f2ecc99ac3ee43a2899009eb5e62c665`. The document case checks
canonical repair, overlap rejection, stale and same-bytes replay, byte isolation,
public-hash preservation, and two competing updates admitting exactly one winner.
Targeted architecture/product reviews found no confirmed defects. The precise
interleaving of an edit during compiler proof is checked by inspection of the
shared final version comparison, not by a controlled scheduling test.

Execution explanation and async validation: 42 tests passed, zero skipped, clean
Release, `.buk/test-results/cc92b75c69534a8fa798f81cd4a63411`. Coverage includes
NoSuspend, missing retained backing, retained Shared backing acceptance, generic
mapping at two distinct await statements, and a value dead before suspension.
Specialization retains typed crossing evidence before rejection; the ordinary
compiler still rejects invalid crossings before constructing a verified body.
Architecture review's generic-origin finding and product review's requirement
identity finding were corrected and rereviewed. A generated pending value can
lack a local source origin; its report explicitly says so and retains the known
suspension location. The erased-interface projection obstruction was reproduced
in `.buk/test-results/b2428297ffb04200b8f3b8fef8eb710f`; it is not resolved by the
callable-based evidence. Explanation now detects bound erased-interface instances
and returns a snapshot/file-bound unsupported report. It explicitly identifies
missing runtime-dispatch contract representation, supplies no facts/hash/repairs,
and makes no source-validity claim. Binding failures still propagate first. Artifact
projection, repair proof and API comparison retain their existing projection checks;
erased projection itself remains unimplemented. All six subjects are covered by the
12 explanation tests in `.buk/test-results/99f67ca046634f56a63c6c56795d3e34`
(zero skipped, clean Release); 19 query tests also passed in
`.buk/test-results/e77a2edbac17492aa45817b8de55be34`. Targeted architecture/product
reviews found no confirmed defect. These are checkpoint reviews, not full acceptance.

## Remaining acceptance

This checkpoint is not full CORE-EXPLAIN-001 acceptance. Finish operation-specific
causes beyond existing borrow/execution witnesses. Preserve exact unsupported
reasons wherever the active fact owner cannot supply an answer. Review the settled
slice independently and run its required terminal validation before publication.

The original minimum requires source-free dependency explanation, which is
implemented. General source-dependency orchestration, filesystem saving, full LSP
integration and exhaustive generic/conformance comparisons remain follow-on work;
they are not additional minimum acceptance invented by this checkpoint.
Storage forwarding passed the 11 explanation tests in
`.buk/test-results/ee73fc56d8d5452099b94951e42980b4`: explicit and inferred forwarding
retain identical public hashes and typed StorageDestination facts.
Valid fallible-Take Returned/Discharged facts now retain source/source-free parity,
with exact human and JSON assertions. The API comparison is repeated after
producer source deletion. The fixture exposed
a projection closure defect: a private cleanup function referenced by a public
disposition was collected but then filtered out. The final declaration filter now
retains function contracts reached by that existing closure. This does not establish
private function-level generic capsule closure. The combined projection/explanation
suite passed 56 tests, zero skipped, clean Release, in
`.buk/test-results/9c74175d44e34e548553b7b29f172c1f`. The existing hostile zero-sized
array fixture now expects the canonical `ABI011` logical-place rejection; its prior
unbounded-success expectation failed in
`.buk/test-results/e81d5266677a470db74d284b132b0df4` (44 passed, one failed).
The cheap effects consequence is already included in `execution` facts (domains
and blocking). `api` and `borrow` retain supplied Iterator conformance associated
items/relations through their general conformance view; no separate Iterator or
effects analysis is introduced. Source dependency requests remain explicitly
unsupported and their private Iterator behavior is not claimed by public facts.

CORE-QUERY-001 [baseline measurement](core-query-001.md) proceeded under the
execution override. Both checkpoints were later delivered in `c16057a`; remaining
acceptance and the absence of a successful product S3 receipt stay recorded.

Full-review follow-up: removed API declarations now expose only previous.* facts;
unchanged current facts are no longer copied from the removed declaration. The
removal regression reproduced the incorrect current signature/facts before the
fix and now passes alongside changed-signature and human/JSON coverage. Unsupported
wording includes execution witnesses and distinguishes erased source explanations
from the remaining artifact/repair/API projection limitation. Targeted product
re-review found no remaining defect. The combined 303-test run passed, zero skipped,
clean Release in `.buk/test-results/d7aff110d4f645dd991adfe61cfd69af`.
