# Generated-program performance plan

Accepted optimization delivery program, 16 September 2026. The [Fable assessment](history/fable-performance-reassessment-2026-09-16.md) records the source audit, corrections and proposal dispositions. [The live roadmap](roadmap.md) selects actual publications; this document owns their bounded optimization outcomes and prerequisites. It does not promote implementation state or start a second writer.

## Objective and execution boundary

Pursue leading runtime performance against competent maintained implementations, with exact Buk safety, arithmetic, failure, cleanup, backing, allocation and concurrency semantics. Optimize latency, throughput and memory deliberately; publish binary size, startup, compile/link time and uncertainty alongside wins. Universal superiority is an aspiration, not a claim that can be proven by a few kernels.

Published PERF-DEV-001 concerns compiler development throughput. This program concerns generated programs and keeps compiler cost as a guardrail. Preserve the eight-assembly ownership, opaque admission boundaries, single writer, existing harness and permanent strict source/numeric standards. No new backend, general optimizer framework, scheduler or benchmark framework is required.

S13 continues unchanged. S14 delivers early-exit patterns, followed by finite-enum/bits/flags and range/iteration. Then execute **OPT-GEN-001 only**, as a bounded ordinary optimized-build correctness and measurement slice. Return immediately to sealed/opaque and remaining generic/static-opaque capabilities, package contracts, staged const/Meta/derive and independently eligible product/Runtime work, preserving their actual dependencies. Range support is a useful scheduling/corpus milestone, not a technical requirement of LLVM passes.

**OPT-GEN-002 and deeper Buk-specific optimization are deferred to qualified language contracts and real consumers.** Do not start 002 automatically after 001, or make all Meta/tooling/Runtime completion an artificial universal prerequisite. The 002 dispatch gate below names the required evidence; each deeper campaign keeps its own proof/workload prerequisites. Correct backend facts needed to implement a feature are not deferred. Phase labels are not slice/session IDs.

## Baseline, ownership and evidence rules

The inspected backend currently has no ordinary LLVM IR optimization pipeline, uses a generic CPU/empty features with default machine-codegen level, and largely stack-lowers locals. It has real Codegen/LLVM verification and some layout/inbounds/linkage facts. LLVM packages are pinned at 20.1.2. This is a source audit, not a runtime benchmark or proof that every local spills. Preserve this correct baseline as an explicit profile when optimization is implemented; no duplicated compiler route.

Before the first transform, freeze workload sources/inputs, independent correctness oracles, toolchain/target, safety/allocator policy, warm/cold/repetition/noise method and reporting metrics. Capture baseline IR, object/assembly and actual execution for available cases. Use the initial six kernels in [benchmarking](../optimization/benchmarking.md); absent Unicode/float/other prerequisites are recorded as open prerequisites with canonical owner/state evidence, not replaced with fabricated passing results. Add representative current file/iterator/collection/package programs and expand to the assessment's 22 scenarios as their features become real.

Each optimization has a named measured hypothesis, existing owner, exact proof/identity inputs, fire/non-fire and missing/stale/contradictory evidence, independent semantic oracle, affected native targets and measured cost. Differential optimized/unoptimized runs supplement independent expectations. Freeze thresholds before examining a candidate; include failed and losing results. No fragile wall-clock assertion enters the ordinary unit suite.

## OPT-GEN-001 — ordinary LLVM optimization and reproducible profiles

**Deliverable:** actual profile-selected optimization of emitted programs with a preserved baseline and honest measurements. This is the first generated-code optimization publication; native unwind/Swift error ABI/ThinLTO are not prerequisites.

**Boundary and stopping rule:** establish the normal LLVM pipeline, exact profile/target identity, semantic equivalence and measured baseline; then publish and resume language work. No mandatory positive speedup, ABI redesign, new alias/proof campaign, handwritten pass tuning or open-ended benchmark expansion is required. Repair any real invalid lowering exposed by optimization in its owning mechanism. After publication, affected feature acceptance includes optimized and unoptimized execution for its relevant semantic/native matrix through the existing harness; reuse unchanged evidence and do not mechanically duplicate every full suite.

1. Trace `src/Buk.Backend.Llvm/LlvmModule.fs`, `LlvmLowering.fs`, `BackendApi.fs`, `src/Buk.Codegen/CodegenModel.fs`, `AbiPlan.fs`, `Codegen.fs`, and the existing Project/Compiler target/build/query identity owners. Carry profile, exact pass pipeline, target CPU/features, data layout, relocation, codegen policy and toolchain into admitted planning and CodegenIdentity. Check the actual LLVMSharp 20.1.2 binding. A native bridge is permitted only for a demonstrated mechanics gap under the existing firewall.
2. Create the target-machine/analysis context before optimization; use normal LLVM new-pass-manager O2/O3/size pipelines as candidates. Verify LLVM before and after passes, then emit objects through the same backend. Separate raw and optimized inspection outputs. Preserve handle/error lifetimes and infrastructure error categories. Do not hand-tune a pass list until a measured missed optimization justifies it.
3. Keep the admitted deployment baseline. Explicit native or stronger-ISA targeting resolves to recorded CPU/features and does not silently change portable builds. Reject unsupported features/target combinations. CPU feature permission never grants fast math. Size, debug fidelity and section/relocation policy remain explicit choices; no unimplemented full-debug-info claim.
4. Inspect actual assembly for promotion/SROA, dead transfers, direct calls, small loops and carrier/aggregate costs. Check that entry-block allocas and physical pointer/layout facts are truthful; audit any existing undefined/inactive payload use exposed by optimization. Keep general SSA/scalar optimization in LLVM.
5. Measure O2/O3/size candidates on the frozen corpus and select supported defaults from runtime/size/compile-time results. Do not adopt predicted multi-X speedups or mandatory LTO. Preserve exact receipts and remarks.

**Acceptance:** identical independent source behavior on ordinary success, typed failure, controlled Panic and fatal Trap; correct LIFO cleanup and source order; source-deleted/native parity on actually executed targets; hostile profile/target/identity rejection; deliberate stale build-policy changes cannot reuse codegen artifacts; no newly exposed UB hidden by verifier relaxation. A measurable baseline/candidate report is required even if some kernels tie or regress.

**Review surfaces:** backend pipeline/target/lifetimes; semantic preservation and negative tests; identities/profiles/benchmark fairness/architecture and compiler cost.

### S17 focused split — OPT-GEN-001 part A

The owner-authorized S17 slice implements one normal LLVM O2 profile beside the
preserved baseline. Part A owns exact profile/target/toolchain identity, the
existing LLVM new-pass-manager call and pre/post verification, the existing
build/package/measure selection path, raw/optimized inspection, and a bounded
native equivalence/negative matrix. It does not select a new default, add O3 or
size profiles, change ISA targeting, add LTO/PGO, or claim a speedup. Those are
separate follow-up decisions after the published evidence.

The S17 toolchain-admission closure binds each baseline/O2 plan to the selected
host linker observation and rejects malformed, missing, stale or mismatched
facts at the existing opaque admission boundary. Qualification observes two
distinct linker identities through the real host/loader/plan path; the second
identity is an isolated byte-difference fixture that is never launched. The
two identities produce different toolchain/codegen identities while preserving
the same public semantic projection, and source-backed plus source-deleted
baseline/O2 consumers execute with the real installed linker. The retained
predecessor measurement remains bounded evidence only: its single basic sample
has no warmups or repeated corpus, does not freeze the initial kernel set or
assembly comparison, and does not establish a default or speedup. Not
frozen/measured is not a semantic claim of unsupported behavior; the remaining
OPT-GEN-001 qualification stays open.

### S18 focused split — frozen baseline/O2 measurement qualification

S18 closes the retained C2 measurement work in
[the S18 inventory](history/s18-o2-measurement-inventory.md). It freezes the applicable
Windows x64 corpus, independent output/failure/cleanup oracles, five serial cold
repetitions per baseline/O2 row, median/p95 reporting, and raw/optimized
LLVM/object/disassembly hashes. It measures the existing span-sum, iterator
filter/map/fold, typed-failure cleanup, package consumers and a real file-read
consumer with finalization. Compiler aggregate cost is reported separately
from generated-child startup-plus-execution timing.
Mutable AddInto aliasing, Arena allocate/reset and Unicode scan remain open
prerequisites with exact design/ledger references; they are not semantic
"unsupported" claims.

S18 preserves baseline as the default and O2 as opt-in. It does not choose a
speedup threshold or a new default, and does not qualify O3, size, ISA, LTO,
PGO, Linux, source-deleted fresh-process behavior, OPT-GEN-002 or a new ABI.
The next optimization task is the separate O3/size/default qualification.

### S19 focused split — O3, size and default qualification

S19 extends the same production Codegen/LLVM/build/measure owners with four
opt-in candidates: `o3` binds `default<O3>`, `size` binds `default<Os>`, and
`size-aggressive` binds `default<Oz>` under the unchanged generic CPU, empty
features and default machine-codegen policy. `baseline` remains the omitted
profile and explicit default. The five-consumer S18 corpus is measured with
five serial cold repetitions and zero warmups, retaining raw/optimized LLVM,
object/executable/disassembly hashes, exact identities, independent exit-42
oracles and separate compiler/native costs.

The executed 125-sample report qualifies all 25 rows for this bounded host and
toolchain. O3 does not meet the frozen runtime-default rule: its runtime
median improves by at least 5% on no consumer. The size candidates each shrink
executable size by at least 10% on four consumers, but `size` exceeds the
frozen runtime-median/p95 bounds and `size-aggressive` exceeds those bounds on
the fresh file-read/iterator observations. Baseline therefore remains the default; O2,
O3, `size` and `size-aggressive` remain supported opt-in profiles. This is a
Windows x64 cold startup-plus-execution qualification only. AddInto/Arena/
Unicode, Linux, source-deleted fresh-process behavior, stronger ISA, LTO/PGO
and OPT-GEN-002 remain outside the evidence.

## OPT-GEN-002 — verified facts, lifetimes and branch evidence

**Depends on:** OPT-GEN-001, published S13 callable/partition/backing contracts, and the qualified generic/opaque/import contracts actually consumed by the chosen optimization workload.

**Dispatch gate:** language completion has priority after 001. Before scheduling 002, record (a) the exact relevant language/representation/import acceptance, (b) a fixed representative production corpus beyond toy kernels, (c) a measured missed opportunity and its existing proof owner, and (d) the native correctness and negative-proof matrix. Include initial Meta/derive-generated or Runtime consumers before optimizing facts whose behavior depends on them. Missing language semantics are completed first; full Meta or unrelated Runtime breadth is not required for an independent workload. This is a separate substantial publication, not an automatic second half of 001. Apply the same consumer qualification principle to deeper campaigns in addition to their explicit dependencies.

**Deliverable:** a bounded first set of useful plan-owned LLVM facts with hostile proof tests, plus optimization explanations. It does not claim all possible attributes are implemented.

1. Map actual producer -> proof owner -> Codegen plan -> LLVM use. Start with high-confidence exact layout/alignment, valid scalar representation, physical machine exits, lifetime intervals, read/write and true noncapture facts. Implement only fully supported mappings; record absent producers explicitly. Reuse existing proof descriptors and Codegen admission, not a second semantic model in LLVM.
2. Distinguish semantic effects from lowered operations: noalloc can reclaim; Direct can synchronize/block/diverge; pure accessors can read backing; Never source success can return a failure carrier. Audit cleanup, captures, unknown imports and foreign boundaries transitively. Use [analyses and proofs](../optimization/analyses-proofs.md) as the required mapping contract.
3. Add parameter/scoped alias information for proved access footprints and authenticated partitions. Preserve reborrow, capture, external backing, same-allocation disjoint regions, ZST and cloned-loop scope. Use compiler-cohort stable inputs for persisted facts; local IDs never authenticate a cross-snapshot alias claim. Nominal TBAA is excluded without a separately justified memory model.
4. Add cold/hot layout evidence only at correct edges. Panic heuristics are identified as hints; failure frequency and ordinary cleanup are measured. Add lifetime start/end only where exact last use/backing permits it. Compare optimized assembly and missed-optimization remarks before adding more metadata.
5. Extend existing `explain optimization`/report products with transformation, consumed facts, eliminated/residual checks, scope/generation, blockers, target/profile and code-size decision. Names/CLI schema follow the existing service owner. Reports are implementation evidence, not new `.bki` source semantics.

**Acceptance:** every emitted family has present/absent/stale/contradictory/forged tests, including foreign/suspension/invalidation edges. Counterexamples cover noalloc reclaim, pure borrowed reads, synchronization through Look, retained results/captures, empty/ZST views, represented-enum holes, and no-success functions that machine-return a carrier. Verify metadata changes affect the intended kernel and do not replace independent correctness tests.

**Review surfaces:** proof/source contract adequacy; physical metadata/lifetime/alias soundness; import/invalidation/report identities and evidence quality.

After this gate, resume the live feature/product queue. Select the next deeper stage when its named workload and prerequisites exist; do not block unrelated Runtime correctness on every optimizer experiment.

## OPT-GEN-003 — bounded checks and canonical-loop optimization

**Depends on:** 001/002, admitted numeric/range contracts, one measured residual-check workload.

**Owners:** `Buk.Mir` specialization/transforms, relation/borrow/proof owners and admission; `Buk.Codegen` proof refresh; existing optimization explanation service.

1. Add bounded interval/symbolic extent analysis at the existing specialized-MIR point, with exact width/signedness, guard/loop dependencies, widening and work limits. Consume actual conversions, invariant count equality, initialized storage extents, reservations and loop domains. Do not reproduce a general LLVM scalar optimizer.
2. Remove a checked operation only with an authenticated no-failure proof; preserve diagnostic/cleanup behavior elsewhere. Raw add flags and inbounds addressing have their own exact physical proof. No guessed address-space limit or generic usize-to-signed-max assumption.
3. Implement guarded loop versioning for useful count/extent relations. The guard is itself non-observing and overflow-safe; the fallback remains the original checked loop. Never hoist an observable Panic ahead of work, introduce it on a zero-trip/early-exit path, or merge different cleanup states.
4. Report residual-check witnesses and introduce an optional target/profile/body-bound optimization regression gate in existing tooling. Define check categories, allowed input-validation/fast-path guards, relevant call closure and unsupported/unknown status. Do not add `[checkfree]` or public solver-dependent compatibility requirements in this slice.

**Demo/tests:** guarded indexed add/copy, exact conversion arithmetic, range induction and reduction bounds; zero/one/large extents, signed/unsigned extrema, correlated versus independent ranges, invalidated backing/count, early exit, callback side effects and failure on first/middle/last iteration. Include the blend correlation example and a true neighboring overflow. Require before/after MIR and native results, and bounded compiler analysis work.

## OPT-GEN-004 — measured InternalAbi improvements

**Depends on:** 001/002 measurements identifying real call/carrier/aggregate costs; concrete target ABI/runtime qualification.

This is a theme with separate substantial publications when necessary, not a command to combine every ABI experiment in one worker. Prefer aggregate/destination and compact-carrier wins with lower risk before native unwind if measurements support that choice.

1. **Passing/destinations:** one target-aware InternalAbi classifier for direct/scalarized/indirect Look/Take and result placement. Preserve argument snapshots, escape/retention, external and owner-relative backing, observable address identity, partial initialization and cleanup. No universal two-register rule or public RVO promise.
2. **Typed failure representation:** compare existing, overlapped/niche and caller-owned destinations, with optional supported error-register convention. Plan every declaration/call/import/callable/erased thunk consistently. Prove error-slot lifetime and forwarding, conversions, reentrancy, defined active payloads, large/aligned/ZST results and failure/Panic composition. Never mandate swiftcc from an illustrative sketch.
3. **Panic strategy:** compare improved control-result baseline with target-native unwinding. Qualify Windows MSVC funclets and Linux unwind separately, including runtime/personality dependencies, foreign containment, nested cleanup, double faults and actual failure latency. Adopt only a justified strategy; maintaining target-specific supported strategies under one plan is different from keeping duplicate semantic pipelines.

**Acceptance:** fresh-process/source-free cohort and ABI mismatch refusal, no foreign-unwind leak, exact ownership on every exit, actual assembly/frame/copy/code/table-size evidence and fair call-dense benchmarks. A losing ABI design can be rejected without holding up other stages. Delete superseded mechanics after a selected replacement is qualified.

## OPT-GEN-005 — fusion, storage specialization and allocation equivalence

**Depends on:** 001–003 as needed, real iterator/storage consumers and published exact contracts. ABI-004 is not a blanket prerequisite.

Use `optimization/specialization.md` and the current MIR/Std owners. First measure what LLVM already inlines. Target named missed Span/List/Range chains, concrete allocator operation-table dispatch, no-op reclaim and proved redundant claim operations. Keep public algorithms in Std; authenticate semantic operations, not names.

- Fusion preserves Item/Error/execution, callback/Next order, capture/backing, early exit, cancellation, rejected inputs and cleanup. Every supported chain has fire and nearest non-fire tests. No 100% promise over arbitrary user iterators.
- Storage specialization keys static policy plus relevant body/target facts, never runtime provider address. Bounds/alignment/overflow and allocation failure remain real. Budgets constrain code-size and compiler work; variant count is measured, not a hard-coded 'two or three' doctrine.
- Reclaim removal proves the selected action is unobservable/no-op and retains nested providers, payload obligations and generation/claim accounting. Stack promotion additionally proves allocation failure/provider-observation equivalence, size/stack budget and no identity escape. Confinement alone is insufficient.
- Exact-capacity Collect and provider-specific grow-last-allocation are candidates only when effects, allocation/capacity observations and error timing match. Do not reorder S13's Reserve/Next/callback failure behavior solely because size is known.
- SharedClaimElisionProof precedes broader non-atomic-counter experiments. Atomicity specialization proves full control-block confinement, all strong/weak operations, synchronization/overflow/final cleanup and sound source-free/foreign boundaries. No mixed atomic/plain concurrent counter.

**Demo/tests:** equal-policy arena/system/scratch workloads; actual allocation/resize/reclaim and resource event traces; exact/nonexact/adversarial iterator cardinality; failing allocator before/after callback progress; escaped pointers/closures; Weak Upgrade and cross-context refusal. Report runtime, memory, size and build-cost tradeoffs.

## OPT-GEN-006 — byte/text idioms, vector plans and bounded variants

**Depends on:** truthful baseline/proofs, actual byte/text APIs, scalar references and exercised target hardware. Full portable SIMD syntax is not a prerequisite for a bounded compiler-owned kernel plan; logical SIMD breadth still follows its semantic owner.

Implement measured copy/fill/equality/search/UTF-8/control-byte kernels through existing plans. Byte operations must prove overlap, representation, validity, tails and exact semantics. Arbitrary Eq/Fill is not memcmp/memset. No package-name intrinsic, silent constant-time guarantee, out-of-view overread or changed failure order. Vector checked arithmetic needs no-failure proof or a separately equivalent ordered plan. Strict floats keep their semantics; named relaxed operations state permitted changes.

Add a small baseline/feature-guarded variant graph for justified kernels. Prove CPU plus OS state, guard dominance, safe tails, feature containment under inlining/LTO, and stable target/profile identities. Measure short-input and dispatch overhead, code size and wider-ISA losses. Keep a baseline fallback; unsupported hardware is not benchmark evidence. General automatic multiversion syntax remains deferred.

## OPT-GEN-007 — whole-program artifacts, ThinLTO and PGO

**Depends on:** source-free executable-companion trust/fresh-process qualification, link-plan identity and baseline optimization evidence. No general Meta dependency is added.

Add bounded authenticated lazy codegen-body/bitcode companions separate from public semantic hashes, exact LLVM/toolchain/target/ABI/profile/body/private-dependency identities, and explicit import/link consumption. Normal source-free binding must not load optimizer bodies unnecessarily. Reject corrupt, stale, missing and incompatible inputs; respect package visibility, callbacks and exported/address-taken linkage.

Integrate ThinLTO through the existing verified LinkPlan and actual platform linker support; measure full/incremental compile/link time, peak memory, cache footprint and runtime/size before choosing defaults. Use native ThinLTO cache support under declared identity/lifetime rules rather than adding a second general cache.

Then add workload-bound instrument/train/use PGO and report stale/mismatched/unrepresentative profiles. Qualify speculative devirtualization with fallback and unseen targets. Post-link layout and profile-guided private field layout remain later measured subprojects with exact tool/debug/unwind/ABI identity. They are not required for first optimized releases.

## OPT-GEN-008 — Runtime frames and interpreter-tail consumers

**Depends on:** actual production Runtime/cancellation/containment and a measured async/interpreter workload. Scope as separate fresh worker publications where mechanisms differ.

Direct erasure comes first. Coalesce known child frames only with complete parent/child lifetimes, returned/captured backing, wake identity, cancellation/Panic cleanup, recursion/dynamic fallback, alignment/size and pool-exhaustion equivalence. Compare memory and worst-case frame size as well as allocation count.

For guaranteed tail calls, research a concrete source/ABI design only when an interpreter needs it. Verify physical signature/convention, cleanup, caller/error destinations and absence of frame-dependent loans/captures. A source keyword is a separate ratification, not implied by this roadmap. Prove bounded stack growth and real dispatch assembly; a recursive match is not automatically threaded dispatch.

## Publication, reviews and ongoing competition

Every dispatched publication has one fresh Luna XHigh writer, three independent end-of-slice reviewers, strict attestation, one settled matching S3, actual origin/main verification and callback/stop under the existing [execution contract](autonomous-product-execution-goal.md). The three lenses `spec-alignment`, `strategic-maintainability`, `test-adequacy` apply individually. Tailor the surfaces to semantic equivalence/proofs; ABI/backend/target; and artifacts/performance/test evidence, rather than recycling irrelevant S13 questions.

Tests cover contract-derived positive, negative, boundary, malformed, stale and interacting cases with observable values/errors/order/cleanup. Inject representative proof removal/contradiction to show the gate detects unsound emission. Compiler verification alone does not prove semantic equivalence. Do not downgrade checks or silently change the language to make a benchmark win.

Maintain the 22-scenario benchmark backlog in the assessment through the existing evidence/report owners. Compare maintained references under the same algorithms, storage strategy, ISA, checked/float/error/cleanup semantics and workload. Separately label different-policy comparisons. Report per-scenario distributions and losses; use aggregate metrics only with frozen weights and applicability. New optimizer work is justified by named measurements or a bounded experiment, with acceptance decided from retained evidence. This keeps the ambition active without an endless collection of speculative optimizer machinery.
