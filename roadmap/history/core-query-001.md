# CORE-QUERY-001 request accounting checkpoint

Current publication and reconciliation status: [historical exception](../roadmap.md#historical-exception--2026-09-06). This inventory does not certify full acceptance.

Maintainer publication exception (2026-09-06): correctness review was explicitly waived and commit/push authorized after reconciliation onto origin/main 30e60a8. This supersedes earlier publication holds below; it supplies no correctness clearance or S3 receipt. Implementation limits remain unchanged.

Delivered with resource/explanation work in `c16057a`. Implementation originally
proceeded under the owner's review-hold override, with separate boundary patches
under `.buk/reviews/`. The chronology below records that development evidence;
publication does not establish full goal acceptance or a successful S3 receipt.
Remaining request coverage is scheduled by the current roadmap, including
boundary-specific prerequisites before dependent product slices.

## Mission and current owners

Measure and bound the existing serial query/compiler service. QueryExecutor,
CompilerSession, Loader and the existing lexer/parser remain the production
owners. There is no second cache, daemon, parser or semantic pipeline.

QueryExecutor records cumulative attempts, executed callbacks, hits and cutoffs;
per-request attempts; and cache/stale/dirty/observation/dependency-edge gauges.
BeginRequest resets request accounting and sticky capacity failure. Release drops
query backing and resets the request. Both reject calls during active evaluation;
invalidation also rejects before mutation during evaluation.

QueryLimits currently defaults to 1,000,000 evaluation attempts, nesting depth
256, 4,096 retained typed query identities, 4,194,304 syntax UTF-16 code units
per entry source and 16,777,216 bytes per entry source. Loader defaults also bound
each manifest to 1,048,576 bytes, total loaded source bytes to 134,217,728,
unique packages to 256 and active recursive loading depth to 128.
Lazy source-free explanation relation queries additionally use MaxImportedBytes
(134,217,728 by default). The existing QueryExecutor accumulates named stage work
with saturating arithmetic, checks the shared sticky capacity state, and exposes
RequestWork. It charges validated encoded relation-section lengths before allocation
or decoding; hits do not charge. The count includes refused work and is not a
measurement of successful decoding or all imported artifacts. Initial authentication,
other imported sections and cancellation within decoding remain outside this route.
Attempts include hits and
refused attempts. Failed callbacks consume bounded record capacity; unexpected
exceptions remove transient observations and preserve the original exception.
Unknown invalidations retain no dirty state. Stage capacity uses the same sticky
failure state; ignoring a child/stage failure cannot publish parent success.

Retained dependency walks are iterative. A 3,001-node cached chain under depth=2
checks propagation independently of evaluation depth. Cutoff clears only parents
with reusable cached values, preserving separate explicit invalidations. The
three-node stale-output regression reproduced 41 instead of 42 in
`.buk/test-results/46689a8344af41f89df6f783643fd333`, then passed after the fix.

## Compiler and source-free requests

Service.entryTypecheckRequest accepts policy and cancellation. It checks entry
typechecking only; empty diagnostics do not prove MIR borrow validity or full
compilation. Query cancellation and capacity are distinct CompilerFailure cases.
The shared QueryCapacity and QueryLimits data live in Buk.Base so Project and
Semantics share policy without a reverse dependency or duplicate capacity model.

Loader.loadWithPolicy checks each recursively loaded entry file's length before
allocating its byte buffer. It reads at most 64 KiB per iteration with cancellation
checks and rejects truncation/length changes. It checks cancellation before
returning the snapshot. Loader cancellation/capacity remain distinct typed
ProjectErrorKind cases and map to CompilerFailure at the service boundary.
Loader.load delegates with no cancellation and the same QueryLimits defaults.
Manifest reads use the same bounded read loop. Package and active-depth limits
are checked before loading a new manifest; source bytes are charged before buffer
allocation. Cached dependency snapshots do not charge twice. Final duplicate-name
checking uses sorted entries from the existing unique snapshot table, avoiding
repeated DAG expansion. Cancellation has distinct ID PRJ031; PRJ018 retains its
dependency-not-library meaning. Both compiler loader callers use one typed failure
mapping, including the precondition to authority granting.

CompilerSession.Parse checks UTF-16 size before token/tree construction and passes
the token into the existing syntax owner. Lexical scans, integer validation, token
filtering, parser token access and bracket lookahead observe cancellation. Existing
lex/parse entry points delegate with CancellationToken.None. Grammar nesting stays
128; source-size policy is not a language grammar change. Exact size limits admit.

Service.explainSourceFreeRequest takes an authenticated dependency, existing
executor and token. The explanation root observes PublicContract and referenced
RelationSummary queries keyed by cohort/public/content hashes. Both source and
source-free paths share CompilerFailure.ofQueryResult and the semantic renderer.
Callers own BeginRequest between retained calls and Release afterward; the
verified dependency remains separately caller-owned. The convenience entry point
uses a fresh executor. Authentication/initial rehydration precede these queries.

## Measurements and verification

The original compiler baseline is frozen in
`.buk/measurements/core-query-001/before-accounting.json` (test evidence
`.buk/test-results/5750acfab2dc4f628e4ab0273b78a8f8`). Initial, unchanged fresh,
private-body, public-Panic and relation-bearing edits each record cold/retained
check and explanation. Seven last records/six edges become nine/eight after
explanation. Fresh snapshots are cold; this is not cross-snapshot semantic reuse.
Current cumulative counters are emitted in `baseline.json` beside that baseline.
Single-run timings include JIT/noise and are not thresholds or speedup claims.

The original source-deleted baseline remains in
`.buk/measurements/core-query-001/source-free-before-accounting.json` and is frozen
again beside the review checkpoint. It explicitly recorded unavailable query and
generation accounting before integration. Current `source-free-accounted.json`
records three computations/two edges and a retained repeat with one hit and zero
new computations. Ten public explanations match source facts. First explanation
loads one referenced relation section; repetition adds no loaded sections.
The original baseline had no backing-generation accounting. Current measurements
also reach CodegenUnit, repeat it, and release the executor. Each cached result
publication has an opaque generation ID retained across hits and invalidation.
Failed attempts can report the still-retained stale generation; successful
recomputation replaces it even when its fingerprint cuts off invalidation.
Statistics count these cache-entry backing roots, including stale roots. They do
not count distinct heap objects, graph bytes, external references or GC completion;
two entries may share data. IDs are telemetry only and never enter fingerprints.

Eighteen query tests passed, zero skipped, clean Release in
`.buk/test-results/d9975573fc7a4db3bdd42045e8d13a8c`. The initial workload retains
7 generations after checking, 9 after explanation and 17 after codegen
preparation; release retains zero. Tests verify IDs across a real compiler
repeat, invalidation, cancellation, callback/fingerprint exceptions, successful
replacement with an equal fingerprint, and release. Measurements are in the
current `baseline.json`; the original before-accounting baseline stays frozen.
Targeted architecture review found no defect in this cache-entry-root scope.

The combined syntax/package/query/explanation filter passed 59 tests, zero skipped,
clean Release in `.buk/test-results/36d840a7fbb3411b81b624077fd90a20`. After the final
loader publication cancellation check, 39 package/query tests passed, zero skipped,
clean Release in `.buk/test-results/8f3320b872b84d50bc8d0e42afb599c9`.
Evidence covers Unicode byte boundaries, oversized invalid UTF-8 precedence,
syntax character boundaries, source diagnostics versus capacity, cancellation,
failed-cache behavior, retention/release, cutoff and source-free parity/reuse.
Tests do not claim measured mid-scanner or I/O cancellation latency bounds.

Targeted architecture/product reviews found and cleared retention leaks, cutoff
invalidation, ambiguous metric/check scope and the missed bracket cancellation
probe. Loader/source-size/source-free integration reviews found no confirmed
additional defects. Actual dispositions are under `.buk/reviews/core-query-001/`;
these are checkpoint reviews, not full-slice or resource correctness clearance.

## Remaining acceptance

Bound native inputs and remaining aggregate work; connect
binding, later compiler passes and bulk operations to request policy/cancellation;
provide later-stage in-progress workload and caller-rendering evidence; connect
the service outcomes to caller-facing evidence. Full editor/overlay integration
is follow-on work. Complete the remaining
[explanation acceptance](core-explain-001.md), then obtain the required full reviews
and terminal validation on each settled publication candidate. No publication
safeguard or missing review has been bypassed.

Latest aggregate-loader evidence: 59 combined tests passed in
`.buk/test-results/d966b583186841ec8fc38da3f955339d`; after cancellation-ID,
deterministic ordering and shared failure-mapping fixes, 40 package/query tests
passed in `.buk/test-results/6e28cab29fe54b03bd39d531e9a2bd86`, zero skipped and clean
Release. Tests cover each exceeded aggregate limit, exact boundaries, repeated
references to one dependency without double charging, and typed capacity before
an authority grant. Review found the cancellation-ID collision and cleared its
fix; the aggregate counter and shared failure mapping reviews found no other
confirmed defects. This remains checkpoint evidence, not full-slice clearance.

## Latest-request publication

QueryRequests lives beside QueryExecutor and owns request lifetime/publication,
not semantic caching. Service.entryTypecheckLatest wraps the existing entry check
using the coordinator's policy. Admission/publication are locked; old work is
cancelled and cannot replace Latest. Active generations are bounded by
MaxRequestGenerations (default 2). A refused replacement still supersedes the old
request. Release/disposal clear publication, attempt every active cancellation,
and retain active counts until actual completion; disposal refuses further work.
Callback exceptions are aggregated after cancellation attempts.

Seventeen query tests passed, zero skipped, clean Release in
`.buk/test-results/4085086c0e5d4fa1a145de6abb16dc50`. The deterministic fixture holds
an old actual compiler result across a source edit/new check, then releases it and
verifies cancellation instead of stale publication. At limit 2, measured retained
request generations fall 2 -> 1 -> 0 as old work drains and publication releases.
At limit 1, the replacement is refused, old work is superseded and counts fall
1 -> 0. Measurements are `.buk/measurements/core-query-001/request-generations-1.json`
and `request-generations-2.json`. Active Release with a throwing cancellation
callback and disposal admission refusal are also checked.

Architecture/product checkpoint reviews found no confirmed publication defect.
An initially suggested two-held-generation callback counterexample was withdrawn
as invalid; it is not a confirmed finding or claimed reproduction. Cleanup now
attempts all captured cancellations and has direct callback-error evidence.
These counters cover coordinator-owned request/result generations, not all backing
allocations or external references. Full LSP/overlay integration remains open.

Imported relation accounting evidence: 30 query/explanation tests passed, zero
skipped, clean Release in `.buk/test-results/c236f437867c4116b4e96a989fcbd127`.
Tests cover exact byte admission, typed excess before section loading, no successful
explanation publication on excess, zero charge on retained hits, accumulated stage
work across queries, saturation and request/release resets. Architecture/product
bounded reviews found no confirmed defect. The integration fixture has one relation
section; combined multiple-section excess is covered only by generic accumulator
tests, not a multi-section artifact fixture. No full review or S3 clearance follows.

Native byte admission uses the same chunked file reader as source/manifest loading.
MaxNativeBytes defaults to 268,435,456 per file and MaxTotalNativeBytes to
1,073,741,824 across reads in one package-graph load. Repeated reads are charged
again. Inputs, runtime payloads, headers, treaties and files reached through include
roots use this reader. Both limits are checked before buffer allocation, with
cancellation probes between reads of at most 65,536 bytes. This does not bound
blocking I/O or hashing latency. Standalone resource verification uses default
limits and returns typed capacity/I/O errors; the two compiler service callers
preserve them through projectFailure. Optional authority authentication still
returns no authority on verification failure.

The query/package suite passed 46 tests, zero skipped, clean Release in
`.buk/test-results/f5a16637e30641f28e34cfa70d985b43`. The new fixture checks exact
file/aggregate limits and both excess cases using an input and a header; it does
not establish valid native object contents or linking. Architecture review found
and cleared the service error-classification gap. Other native resource kinds,
multi-package native totals and changed-resource verification need direct evidence.
Include-directory traversal now uses MaxNativeEntries (65,536) shared across roots
and loaded packages, and MaxNativeDepth (128). Roots count once at depth zero;
children, including files, count at their path depth. Charging precedes sorting,
so zero-byte files and empty directories still consume traversal capacity. These
counters cover include roots, not all declared native inputs. Existing ordering,
hash identities and link rejection remain unchanged.

verifyNativeResourcesWithPolicy accepts request limits and cancellation through
the same reader/traversal; the original verifier delegates with defaults. It checks
cancellation before work and before successful return. The final query/package
suite passed 47 tests, zero skipped, clean Release in
`.buk/test-results/3d9f5e3d86ac4c8a87f0797c8e2c0d4d`. The fixture covers two include
roots, a nested zero-byte file, exact/exceeded entry and depth bounds, verification
capacity, pre-cancellation and retained PRJ030 identity mismatch. Architecture and
product reviews found no confirmed defects. Cancellation during traversal and
cross-package native aggregation still require direct evidence; no measured
cancellation latency or full native-work completion is claimed.

The first MIR integration passes an explicit work callback through the existing
instantiation owner's initial/final verification, type/function materialization,
and materialized relation inference. Delegating facades preserve the original
implementation for callers not yet connected. QueryExecutor.CheckWork charges its
existing sticky counter and raises a private typed abort; Evaluate converts that
abort to Capacity and retains cancellation precedence, cleanup and no-publication
behavior. CompilerSession.InstantiatedMir supplies the request callback, with
MaxMirWork defaulting to 1,000,000. Service.codegenUnitRequest exposes this existing
entry pipeline with caller policy and cancellation.

The `mir-work` metric currently counts visited materialization checkpoints:
applications, fields, cases, cloned blocks/instructions/terminators, recursive
values, selected metadata/capture/path maps and relation graph/dequeue visits.
It is not total MIR work or an allocation/latency bound. Remaining metadata
substitution and inferOne interiors need proportional checkpoints.
Query-owned borrow/execution explanation and diagnostic fallback now pass the same
callback through their materializers. Earlier lowering, specialization preparation,
other default callers and LLVM emission still need policy propagation. A limit at
the outer query alone is insufficient.

Query/explanation validation passed 34 tests, zero skipped, clean Release in
`.buk/test-results/8d615dd892e94325902ef69074f7b840`. A real generic codegen request
returns typed capacity at zero quota. A separate actual instantiation cancels at its
second callback and publishes no result; the abort test also proves following code
does not run and the query records CapacityRun with no successful cache entry.
Further validation passed 34 query/explanation tests, zero skipped, clean Release in
`.buk/test-results/3e6dd7044d9a48e48b25d8cf14c8f263`. The same actual generic workload
is measured, admitted at its exact count with identical output fingerprint, and
refused at one less without cache publication. Borrow and execution inspection
facades also reject at zero quota. Review caught the direct callback boundary while
propagation was being added; keeping its explicit uncharged callback resolved the
outside-evaluation exception risk. Architecture/product rereviews found no remaining
confirmed defect in the integrated routes. This remains partial stage accounting,
not complete CORE-QUERY-001 acceptance.

The direct BorrowDiagnostics callback now owns a typed query keyed by the existing
MIR body/authority fingerprint and uses the shared work callback. explainBorrowRequest
accepts policy/cancellation; explainBorrow delegates with defaults. The dependency
build adapter accepts the Result and preserves capacity/cancellation through the
existing source-free failure boundary's ConsumerCapacity/ConsumerCancelled cases.
Its conversion back to compiler failures preserves their categories.

Validation passed 35 tests, zero skipped, clean Release in
`.buk/test-results/cb89ed1ffd8f4e9a9f35d544a6ae9893`: query/explanation tests plus the
existing borrow-presentation case. The actual generic caller succeeds normally and
returns capacity at zero quota from BorrowDiagnostics. Architecture/product reviews
found no confirmed outcome-rewriting defect. Body fingerprinting before admission,
relation rendering and surrounding source-free compilation remain outside this
accounting. Direct source-free callback capacity/cancellation integration evidence
is still missing; no complete stage bound or publication clearance is claimed.

Initial type/function materialization indices now charge entries while building
maps from sequences. Callable/tuple candidate scans charge each inspected type;
field-owner indexing streams definitions, cases and fields rather than building a
full flattened list first. Structural substitution uses the same callback in both
materializers and the verifier, charging resolved lookups, stack visits and reversed
dependency-list construction while preserving traversal order.

Focused query/explanation validation passed 34 tests, zero skipped, clean Release in
`.buk/test-results/153aa82ae21146cd935792b9ee859b0d`; broader binding/HIR and semantic
foundation validation passed 186 tests, zero skipped in
`.buk/test-results/3caae44827ca4dc38b25ffaf9113c4cd`. Existing measured exact-limit,
one-less and interruption tests remain green. Architecture review found no output
ordering or semantic change. Map.toList intermediates, constructor-argument filtering
and unfilled-hole processing, and eager validation sets remain accounting gaps.
These results do not establish a complete MIR work or cancellation-latency bound.

The next accounting increment replaces materializer map inversions with sequences,
charges constructor-hole counting and substitution, and builds substitution/local
and validation maps from charged entries. Field validation charges cases before
flattening, including empty cases. Concrete function candidate scans use charged
sequence operations. Architecture review caught an intermediate sequence/list type
mismatch; it was corrected before the successful validation run.

Combined query, explanation, binding/HIR and semantic foundation validation passed
220 tests, zero skipped, with a clean Release build in
`.buk/test-results/2ec42c40d6ad44f6a397dc37d17f54ae`. The measured exact-limit,
one-less and cancellation checks remain green. Snapshot alias flattening and the
interior of relation inference remain uncharged, along with the previously recorded
stage gaps. This is partial accounting evidence, not full acceptance or publication.

Relation inference now shares `inferWithWork`: the existing `infer` delegates with
an uncharged callback, while both materialization callers forward their request
callback. Entry, recursive helper visits and explicit loop iterations charge work.
No inference branch, traversal order or fixpoint stopping rule changed.

Validation passed 220 affected tests, zero skipped, clean Release in
`.buk/test-results/05eb17f9afa94529b1686a1959eae9f9`. The actual scalar fixture also
runs inference directly: default-result parity, measured exact-limit success,
one-less capacity without cache publication, and cancellation midway through its
checkpoint count. This fixture returns no relation facts and therefore does not
establish all relation-family behavior. Architecture review found no propagation
or ordering defect. Initial maps, view-reachability setup, snapshot helpers and
uncharged list operations still prevent a complete stage-work/latency bound.

Snapshot indexing now streams blocks and instructions through work checks before
filtering, and snapshot resolution checks recursive steps while retaining cycle
guards. Boundary verification explicitly keeps its default callback. Inference
block, field and case indices reuse the charged-map owner; field enumeration also
charges empty definitions/cases. Materialization snapshot aliases stream the same
instruction traversal and charge alias recursion.

Validation passed 220 affected tests, zero skipped, clean Release in
`.buk/test-results/99918c8c0c394d228381b117f21e190a`. The inference fixture now returns
a borrowed StringView through a copied local and requires nonempty inferred facts;
it retains default parity, exact/one-less budget and midpoint cancellation checks.
Architecture review found no caller or enumeration-order regression. Type
reachability, parameter indexing and other uncharged list operations still require
work-policy integration; this does not establish complete inference bounds.

Type reachability now exposes a callback on its existing graph owner. It charges
root enumeration before set insertion, child inspection, reverse-edge insertion,
seed filtering, queue/parent visits and final set construction. The original
entry point and containment retain default callbacks. MIR inference forwards its
request callback through view reachability; child enumeration streams checked
fields/cases while preserving zero-length-array semantics.

Validation passed 221 affected tests, zero skipped, clean Release in
`.buk/test-results/8e86b006d81c4f76bca225b91e19a2ae`. A new root-admission case exhausts
quota three at the fourth root before child discovery and publishes no cache.
Finite duplicate/cycle/outside-seed results match the default owner. Existing
nonempty inference exact/one-less and cancellation checks also pass. An initial
test assertion overload build failure was corrected with explicit Set<int> types.
Architecture review found no reachability/caller regression. Static BND001 graph
node/edge exceptions remain distinct from request capacity; this is not a claim
that every graph refusal is typed capacity or that all compiler work is bounded.

Inference parameter origins now use checked indexed enumeration. Both
materialization mutable-local scans use the shared checked instruction sequence;
remaining materialized function/block/fixed-array lookup maps also charge entries.
The unused terminator collection and duplicate store-count computation were removed;
one map over the immutable instruction list serves both existing uses.
Validation passed 221 affected tests, zero skipped, clean Release in
`.buk/test-results/2a5cfa7b04804d46aab2c8d2ef5c5d85`. Architecture review found no
parameter-offset, local-membership or map-order regression. This remains partial
setup coverage; later specialization/primitive/codegen-ready service stages and
other previously recorded work-policy gaps still need integration.

Specialization preparation, specialization, primitive lowering and codegen-ready
verification now expose work callbacks on their existing implementations, with
thin default entry points. CompilerSession forwards the request callback through
all three later MIR queries, and suspension inspection forwards it to preparation.
Verification and reachability use their checked owners; primitive recursive and
explicit loop visits also charge work. Existing authority checks and suspension
rejection remain before verified-state construction.

Validation passed 221 affected tests, zero skipped, clean Release in
`.buk/test-results/4046f7b6baec459698a490aa743d0301`. Real stage inputs reject zero
quota with typed capacity and no cache publication. This proves entry wiring,
not interruption inside each stage. Scoped architecture/product reviews found no
propagation defect. Interface resolution, MirAsync preparation, metadata/lookup
construction, codegen-ready rewrite maps and LLVM retain uncharged work.

Codegen-ready rewriting now charges function/block/instruction visits. Interface
resolution forwards the existing request callback from both instantiation and
specialization, checking functions, blocks and recursive values. Primitive
specialization rewriting also checks function/block visits.

Later-stage tests now measure output fingerprints, default/exact-budget parity,
one-less refusal and midpoint cancellation without cache publication. The first
run exposed too few checkpoints (220 passed, one failed); added traversal checks
resolved it without weakening the assertion. Review also caught a missed
interface-resolution caller that caused a build failure; it was corrected and
rereviewed. Final validation passed 221 tests, zero skipped, clean Release in
`.buk/test-results/dfe47f4433834b638f30193ec967bae9`. This demonstrates interruption
beyond entry on the finite fixture, without identifying its exact subpass.
Interface metadata, MirAsync and other recorded paths remain outside full bounds.

Interface resolver setup maps now reuse the existing charged-map helper with
assembly-internal visibility. Erased-type set admission, result-list traversal,
instructions and terminators also check work, including nodes without values.
The resolver's list traversal uses a tail-recursive accumulator, preserving
left-to-right transformation, first-error stopping, result order and checkpoint
count. This removes list-length call-stack growth; recursive value trees remain
separate, and final list reversal has no internal checkpoint.

Initial setup validation passed 221 tests in
`.buk/test-results/f176f78a868a4a9d919b2d233ea39fbf`; after the traversal correction,
221 tests passed, zero skipped, clean Release in
`.buk/test-results/cdda022db070459c9944bd14189ac79d`. Scoped reviews found no map,
matching or ordering regression. Panic normalization, parameter rewriting and
other recorded resolver/async/metadata gaps remain; no full compiler bound is claimed.

Resolver Panic analysis now checks function admission, fixed-point iterations,
reachability queue visits and block indexing. Imported-function inspection,
parameter rewriting, normalization and retained-block filtering also charge work.
The existing propagation, initialization Panic-edge rules and traversal order are
unchanged. Validation passed 221 tests, zero skipped, clean Release in
`.buk/test-results/0078440947f048a0a398b9008ac10181`. Scoped review found no callback
or ordering regression. Checked-index interiors and final selection distinct/sort
remain uncharged; the finite stage tests do not isolate each Panic subpass.

## Binary binding frame repair — published `c5b08419`

Closure explanation validation exposed a test-host Stack overflow in
`Binding.bindExpressionCore`: a closure sums 80 distinct i32 locals in a left-deep
addition expression. The aborted run recorded zero executed tests in
`.buk/test-results/8249ddc220e74c599c826c6780da4285`; the reproducer is retained
locally at `.buk/repros/closure-deep-expression.buk`. The finite repair is below.
`QueryExecutor.MaxDepth` bounds nested queries, not recursive binding inside one
BindModule query; parser nesting limits do not guarantee binder stack safety.
The repair belongs in the semantic binder with the existing typed capacity/session
boundary. Raising explanation-work limits or replacing the input is not a repair.
The source explanation slice separately validates its traversal budget using
80 shallow closures. Prioritize this reachable request failure before broader
closure explanation acceptance; retain all other unbounded-stage obligations.
The existing binary handler now belongs to the mutual binding group and is selected
by the ordinary expression dispatcher before entering the large general-expression
frame. Its contextual integer typing, literal discovery, Copy-view reads, divergent
operands, canonical Eq/Ord, diagnostics and bound operand order are unchanged.
The wrapper still records captured failure state; And/Or retain their existing
condition/narrowing owner. No alternate binder, semantic limit or policy exception
was introduced.

The original 80-local closure now binds, produces 80 source authority facts and
executes natively. Review strengthened its initial all-zero result fixture: values
1..80 must sum to 3240 before Main returns 42. A neighboring existing source-order
fixture verifies `(Mark(change x) - Mark(change x)) - 1` produces -2 and leaves
x at 43, distinguishing operand order and subtraction association.
Focused validation passed 126 tests, zero skips, clean Release, in
`.buk/test-results/fc7905a34a6746d48d7750fe0b0cbb2f`, including arithmetic widths,
comparisons, Boolean narrowing, nested captured ownership edges and the deep closure.

This repairs the observed binary frame growth at the tested depth. General recursive
binding capacity/cancellation and other expression forms remain unbounded; no
arbitrary-depth or whole-compiler stack-safety claim follows. Three independent
reviews cleared the candidate. Terminal S3 passed 1067 tests, zero skips,
67 HIR / 93 MIR / 30 LLVM checks and native exit 42; its matching receipt
published `c5b08419c8628fa2e27cafcbc25c3d6c5abb4587`. Work returns to the
remaining closure freeze matrix; broader CORE-QUERY-001 stays scheduled.

## Closure-list recovery progress

Malformed capture/parameter names previously allowed expect to append diagnostics
without advancing either closure-list loop. Both loops now use the existing
position-progress guard, consuming one token only when that iteration made no
progress. Closing delimiter/EOF checks and cancellation polling remain unchanged.
Finite malformed-list recovery is tested separately from valid capture semantics;
this is not complete parser capacity or interruption-latency acceptance.
