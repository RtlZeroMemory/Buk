# Generated-program performance: assessment of the Fable proposal

Author assessment, 16 September 2026. This document records decisions and corrections, not independent review clearance, executed optimization evidence or comparative speed measurements. The submitted *Buk Maximal Performance Program* has SHA256 `cb936027ad89e2e0d2de9ef362b7a707c70889d2697b00465071a8bcdbd7fedd`. Its examples are proposals, often using pre-S12 syntax or unimplemented widths/APIs, not executable acceptance fixtures.

The owner wants Buk to pursue leading performance against the strongest practical language implementations. Adopt that ambition. No language can guarantee a strict win on every possible workload, machine, algorithm and metric; ties, bandwidth limits and size/latency/throughput tradeoffs are unavoidable. Turn the ambition into a broad competitive benchmark program with equal semantics and competent alternatives, not a promise that competitors cannot match Buk. All claimed percentages, multipliers and rankings in the submission remain unmeasured hypotheses.

The accepted execution program is [generated-program performance](../generated-program-performance-plan.md). [The live roadmap](../roadmap.md) remains the schedule. This is distinct from published [PERF-DEV-001](perf-dev-001-acceptance.md), which improved compiler development throughput. No optimizer implementation is added to S13 by this assessment.

## 0. Actual baseline versus the submission's consequences

Inspection used the live S13 tree based on published S12 `f5330a92782c546eb028dcbd69e5c21f0c9dd975`; implementation files were read, not built or benchmarked. LLVMSharp/Interop/libLLVM are pinned to **20.1.2** in `Directory.Packages.props`. LLVM 20.1 reference documentation is the external semantic reference for this assessment. Recheck exact binding availability and patch-level behavior before implementation.

| Submitted observation | Assessment and evidence |
| --- | --- |
| No LLVM IR pass pipeline | Confirmed in `src/Buk.Backend.Llvm/LlvmModule.fs`: verified lowered module goes to the action and object emission; no RunPasses/PassBuilder route was found in the backend. This is the first delivery priority. The current target machine uses `LLVMCodeGenLevelDefault`, so calling the whole compiler literally O0 is imprecise: machine lowering/optimization still runs. |
| Generic CPU and empty features | Confirmed in `emitObjectWith`. Explicit target feature policy is missing from this route. Generic targeting is also an intentional compatibility baseline, not evidence that every user's machine should execute AVX2. The host target is not permission to raise deployment ISA requirements. |
| All locals are stack traffic and never registers | Overstated. Ordinary locals/parameters largely use alloca/load/store, but Change parameters reuse addresses, async retained locals use frame fields, and temporary values are already LLVM SSA values. Without the IR pipeline, promotion opportunities are missed; machine register allocation still exists. Measure final assembly/spills rather than equating LLVM alloca count with all values living in memory. |
| No backend facts reach LLVM | The specific broad function/pointer metadata gap is real. Current attribute construction is concentrated in foreign ABI byval/alignment. But the backend already emits some authenticated inbounds GEPs, exact layouts/types, direct calls and private linkage. The facts are not literally zero, and not every desired attribute has an implemented sufficient proof. |
| Exit carrier has side-by-side payloads | Confirmed by `LlvmTypes.declareExitTypes`: tag, success, optional failure. Padding/alignment matter. Register versus memory return and surviving copies depend on target convention and optimized code; the claim that every size above two registers universally becomes sret is not an established InternalAbi fact. |
| Look values are passed as LLVM values | Confirmed for ordinary internal declarations in `LlvmDeclarations.declareFunctions`; Change gets a pointer. This warrants target-aware aggregate passing. A 512-byte IR argument is not by itself evidence of a 512-byte machine copy on every call. The example's f64 array is also not an admitted current ordinary numeric-width fixture. |
| Checked arithmetic expands control flow | Confirmed as explicit `MirCheckedBinary`/Panic continuations and downstream overflow checks. Not every source operation necessarily survives binding/specialization as one branch. CFG fragmentation is a measurement question; preserving the exact failure/cleanup edge is the current correctness baseline. |
| Most advanced optimizations are only designed | Correct. The architecture documents describe a target, not implementation completion. Generic MIR capsules, current native storage helpers and Direct erasure are real groundwork; a mature range prover, ABI redesign, SIMD and LTO/PGO are not established by those documents. |

The ordinary pass pipeline can expose incorrect existing IR assumptions as well as improve speed. It must verify both pre/post-pass IR and test source behavior against independent expectations, not just compare two executions sharing the same bug. LLVM itself recommends promotable entry-block allocas, truthful target layout and restricted linkage as useful frontend practices; none guarantees a particular speedup. [LLVM frontend guidance](https://releases.llvm.org/20.1.0/docs/Frontend/PerformanceTips.html).

## 1. Competitive thesis: useful direction, inaccurate exclusivity

Buk's explicit effects, backing, storage and partition contracts can make optimization opportunities more predictable and diagnosable. They do not establish that Buk owns more usable information than all Rust/C++/Zig implementations, or that those implementations cannot infer, express or specialize the same operations.

Corrections to the comparison table and scenario narrative:

- Zig has a `noalias` facility; absence of a Rust-style borrow checker does not mean absence of alias contracts. Its documentation and standard source use it. [Zig language reference](https://ziglang.org/documentation/master/#Keyword-Reference).
- Rust emits LLVM attributes, and LLVM can infer interprocedural facts without a source effect system. A blanket claim that non-inlined Rust functions cannot have useful memory effects is false. [rustc ABI attribute implementation](https://github.com/rust-lang/rust/blob/main/compiler/rustc_codegen_llvm/src/abi.rs).
- Rust overflow checks and Panic strategy are configurable. Compare Buk's checked semantics to an equivalently checked Rust configuration as the primary safety-equivalent lane; default release and abort configurations are separate labeled comparisons. [rustc options](https://doc.rust-lang.org/rustc/codegen-options/index.html#overflow-checks).
- C++ templates/static calls are not virtual by default. C unsigned arithmetic wraps; signed overflow and invalid indexing have different laws. Zig ReleaseFast removes safety checks, not every domain validation a program contains. Do not collapse these distinctions into a single 'checks none' row.
- Rust and C++ support custom/region allocation; Zig allocator dispatch can specialize. Compare arena algorithms to arena algorithms, Rc-like confinement to Rc, and retained shared concurrency to Arc/shared ownership. Comparing Buk's arena to a competitor's per-node heap measures a storage-policy change as well as compiler quality.
- Rust Result is an alternative payload layout, not a guaranteed `sizeof(T)+sizeof(E)` structure. Return forwarding, scalar replacement and copy elimination can remove propagation copies. Large success values still need a target-specific placement strategy under an error-register ABI.
- Allocator, formatting, async and dispatch performance varies by implementation. C++ coroutine allocation can be elided; Rust async needs no universal one-heap-allocation-per-root law. 'Zig has no async', 'Rust always interprets formatting', 'only C++ has speculative devirtualization', and precise fusion success rates are not durable comparative facts.
- Machine optimizers already reason about disjoint field offsets and allocations. Lack of TBAA does not force a reload after every struct field store. The submission's struct examples are workload hypotheses, not proven compiler defeats.

No claim that Buk is intrinsically faster, or that rivals structurally cannot follow, is adopted. The acceptance criterion is demonstrated useful wins without hiding losses or relaxing Buk semantics.

## 2. Internal ABI proposals

### 2.1 Native Panic unwinding: accept a measured candidate

The existing [ABI owner](../../compiler/abi-layout.md) already permits hidden control returns or target-native unwind with identical cleanup/containment semantics. Native unwind is worth investigating after the baseline pipeline and ABI cost measurements. It is not a prerequisite to first optimize generated code.

Removing the Panic tag path can reduce hot-path work and carrier size, but 'zero cost' means a style of table-based exception handling, not zero effects on register allocation, code size, instruction-cache behavior, optimizer freedom or failure latency. The claimed 3–10% speedup, table percentages and 200-line personality are unsupported estimates.

Windows MSVC-target exception handling uses funclets and target-specific personality/table rules; a DWARF landingpad sketch or MinGW personality is not a drop-in Windows MSVC implementation. Qualify Windows and Linux separately, including nested containment, mixed typed failure/Panic, LIFO cleanup, double-fault policy, callbacks/exports, foreign boundaries, stack walking and source-free cohort compatibility. [LLVM exception handling](https://releases.llvm.org/20.1.0/docs/ExceptionHandling.html).

Buk Panic must not cross an unapproved C boundary. LLVM `nounwind` must describe the actual machine boundary, including audited foreign behavior; it cannot be guessed solely from a source spelling. Conversely, an internal Panic encoded as a normal control return is not LLVM unwinding. Keep that distinction in attribute planning.

### 2.2 Typed failure: accept ABI experiments, do not mandate Swift convention

Separate success placement from an error payload destination is a credible candidate. Compare small direct carriers, overlapped alternatives, explicit caller-owned result/error destinations, and supported Swift error-channel lowering. Use one target-aware InternalAbi classifier, not ad-hoc per-call branches.

The submitted LLVM sketch omits the actual argument supplying `%err.slot` to the callee. The dedicated pointer-sized error channel does not itself pass arbitrary typed E storage. Its restricted uses and ABI identity must be respected; register selection is target-dependent. [LLVM swifterror contract](https://releases.llvm.org/20.1.0/docs/LangRef.html#parameter-attributes).

An implementation needs separately planned E storage, alignment/lifetime, success storage, initialization/discriminant rules, direct propagation, conversion, nested catch/reentrant calls, and per-edge Take disposition. Slots can be shared only with nonoverlapping lifetimes and correct type/layout; owned errors and borrowed payloads must not be overwritten or outlive backing. Never return undefined success bits through a promised-defined result ABI. A large T is not made register-sized by moving E elsewhere. Error slots also have frame-size/register-pressure costs even when failure is rare.

Erased calls need one exact signature ABI, not necessarily a side-by-side carrier. Direct and erased routes may share the same planned convention where supported; any bridge belongs in the canonical ABI plan. Niche/overlap choices require actual valid-value sets and payload alignment, not type-name heuristics.

### 2.3 Look/Take passing and destination construction: accept early planning

Use target/layout-aware direct, scalarized or indirect passing and direct destination construction when legal. 'At most two registers' is an experimental heuristic, not a cross-target law. Preserve argument evaluation snapshots, retention and returned-view backing: changing a copied argument snapshot into an alias, or materializing a small borrowed input whose address escapes through a result, can change behavior even when scalar values look identical.

Look describes source authority, not unconditional deep immutability of every reachable synchronized capability. Change does not automatically establish all LLVM noalias conditions for every pointee reachable through it. Take of an outer owner does not eliminate external backing shared by its fields. Derive attributes from exact physical access/lifetime facts after ABI classification.

Constructing large results directly in the caller's destination is accepted as an optimization goal. Preserve source-order construction, partial initialization, failure cleanup, overlap/self-reference and observable identity. Do not freeze a new universal source-level guaranteed-copy-elision promise merely to choose a better internal ABI. `into:` already serves explicit existing destinations; it is not a new passing mode.

## 3. Attribute and metadata mappings: correct the proof requirements

The proposal's statement that all mappings are cheap and need no new analysis is rejected. Existing semantic summaries are inputs; some are incomplete, and source facts and LLVM promises have different meanings. The normative mapping constraints are in [analyses and proofs](../../optimization/analyses-proofs.md).

| Proposed shortcut | Correct requirement / counterexample |
| --- | --- |
| noalloc -> nofree | Invalid. Buk explicitly permits ordinary reclaim under noalloc. Inspect transitive deallocation, including cleanup, separately. |
| Direct -> nosync or termination | Invalid. Direct can lock, perform foreign work, block or loop forever. Audit transitive synchronization/volatile/unknown calls and termination separately. |
| pure -> memory(none) | Invalid for a pure accessor reading input backing. Classify actual reads/writes and reachable memory, including captures and runtime bookkeeping. |
| no_panic/no_trap -> willreturn/speculatable | Invalid. An infinite loop or blocking call need not Panic. Speculation also must not make a guarded precondition, cleanup, FP observation or memory access unsafe. |
| Never result -> LLVM noreturn | Invalid for the current internal ABI if a no-success function returns a failure/Panic carrier normally at the machine level. Classify lowered exits. |
| Look -> readonly/noalias/nocapture | Each is a separate proof. Returned views/retained aliases defeat no-capture; synchronized interior state defeats blanket deep readonly; nonconflicting shared reads alone do not establish the whole alias contract. |
| Change/Take -> noalias | Require exact exclusive accesses and backing for the physical parameter and its use scope, with reborrow/foreign/capture exceptions handled. |
| Every safe view/span -> dereferenceable bytes | Empty/ZST spans may have canonical non-dereferenceable addresses. Non-null, alignment, initialization and dereferenceable extent are different facts. Don't read inactive sum payloads to attach metadata. |
| count <= signed pointer max -> safe count*stride | Insufficient without stride/product/object bounds. A count bound does not prove multiplication or offset addition safe. ZST logical counts need separate treatment. |
| N enum cases -> raw tag in [0,N) | Only for that actual dense internal encoding. Represented enums can have holes/negative discriminants; flags combinations are not Cases enumeration. |
| successful branch -> assumption at a join | Valid only on paths still dominated by the proof, with the same unmutated subject/generation. The failure/other predecessor may invalidate it. |
| cold means failure or cleanup | Panic slow paths may be suitable heuristics. Typed failure can be the common result; normal-success cleanup is often hot. Use measured profiles or explicitly identified, revisable hints, not fabricated frequencies. |

A small definition summary from the pinned LLVM contract is sufficient to expose the mismatch: nofree concerns deallocation of pre-existing storage; noreturn concerns machine normal return; swifterror is a restricted pointer-sized channel; speculatable forbids side effects and undefined behavior. The other rows above follow from Buk's own source/cleanup/backing rules and counterexamples. [LLVM attributes](https://releases.llvm.org/20.1.0/docs/LangRef.html#function-attributes).

### 3.4 TBAA and scoped alias information

Reject 'no reinterpretation in this function => distinct nominal types cannot alias'. A safe function can receive overlapping subobjects or pointers created elsewhere, including through audited foreign adapters. The absence of a local unsafe instruction does not establish a global effective-type/alias law. TBAA must follow a justified whole-language memory model and valid caller/callee boundary; nominal TypeId inequality is insufficient and local IDs are not stable artifact identities.

Prefer exact allocation/place/partition facts and scoped alias metadata where proved. Preserve scope declaration, loop iteration, clone/inlining and lifetime meaning; never let a per-iteration fact leak across all iterations. LLVM's basic alias analysis already uses offsets, object identity and access sizes. `!tbaa.struct` describes aggregate-memory-copy regions; it is not the generic load/store struct-path tag described by the submission. [LLVM alias analysis](https://releases.llvm.org/20.1.0/docs/AliasAnalysis.html), [memory-model annotations](https://releases.llvm.org/20.1.0/docs/MemoryModelRelaxationAnnotations.html).

Retain TBAA as a later soundness-audited candidate only if it adds a measured benefit beyond the simpler facts. Do not change unsafe/FFI language semantics silently to enable it.

## 4. Ordinary LLVM pipeline and target policy

Accept first: pinned profile-selected new-pass-manager pipelines, truthful target data layout, pre/post-pass verification, optimized IR/remarks/assembly inspection, and runtime equivalence. Start from LLVM's normal O2/O3/size pipelines and compare them; a hand-built pass zoo is not the first implementation. Check LLVMSharp 20.1.2's actual API. A tiny mechanics bridge is allowed only for a demonstrated missing binding under the existing firewall. [LLVM new pass manager](https://releases.llvm.org/20.1.0/docs/NewPassManager.html).

Keep a preserved unoptimized baseline and an optimized profile. Debug fidelity, size tuning, codegen level, relocation and sections are explicit target/profile choices, not free performance switches. Normal linking exists today; ThinLTO does not become active because an ordinary object came from LLVM.

Do not redefine portable x86-64 as x86-64-v3. AVX2/BMI/FMA require explicit deployment policy or authenticated CPU **and OS state** guards, and target features do not authorize FP contraction/reassociation. Native CPU selection must resolve to recorded explicit build inputs; no ambient host-feature cache dependence or AArch64 claim from an x86-only emitter. Choose default optimized level and later ThinLTO policy from measured latency/size/build-cost tradeoffs. No predicted 3–20x is an acceptance threshold.

fastcc/swiftcc are target-specific ABI candidates applied consistently to declarations, call sites, pointers and imports, not automatic flags on all private functions. Cross-package/exported symbols and address-taken entries are not all private in the current backend. Use exact linkage/reachability instead of the premise that nothing can be externally referenced.

## 5. Checks, ranges, loop versioning and optimization requirements

Accept a bounded MIR range/symbolic-bound/no-overflow analysis that uses semantic facts unavailable to LLVM. Reuse the existing proof owner and pass order. Let LLVM retain responsibility for ordinary scalar optimization; don't reproduce ScalarEvolution wholesale.

Facts may come from exact conversions, actual object extents, loop guards, invariant equal lengths, canonical ranges and reservation semantics. Widening/narrowing and work budgets keep analysis finite. Missing proof leaves checks and reports a blocker. A proved non-overflow add may lower to an ordinary integer add with the applicable fact; source checked arithmetic does not become an unchecked language mode.

Reject fixed architectural address-space assumptions such as 'x86-64 always has 47 user bits' or 'AArch64 always has 48'. Admitted triples do not prove a maximum live logical span, and ZST counts are not byte extents. The general ByteSum proof must establish `count * maximum_element <= result_max` without overflowing the proof arithmetic. A size/guard bound can prove this; a guessed address-space ceiling cannot.

Bounds proof and LLVM inbounds GEP proof are related but different: the latter also constrains actual allocation provenance/address arithmetic. [LLVM GEP rules](https://releases.llvm.org/20.1.0/docs/GetElementPtr.html).

Loop versioning is accepted with a non-observing, itself-safe preheader guard, a proven fast loop and the original checked fallback. Hoisting a Panic to function entry is not equivalent when the original loop executes zero times, exits early, or performs visible writes/callbacks before the failing iteration. Shared cold blocks may merge only equivalent cleanup/disposition/diagnostic states, and high-fan-in merging is a cost decision.

The Blend example actually has a tighter bound: for a,b,alpha in [0,255], `a*alpha + b*(255-alpha) <= 255*255 = 65025`, which fits u16. The 130050 interval loses correlation; it is a conservative analysis limitation, not a real counterexample. Widening to u32 can make a simple proof easier, but the later u8 conversion must use a valid existing conversion contract rather than invent an infallible From for all u32 values.

Strict sequential floating semantics forbid reassociation/FMA contraction that changes the result without permission. They do not prove that every form of vectorization is impossible: independent work or an order-preserving strategy may still vectorize. Relaxed reduction names are accepted existing SIMD design; they must state the allowed differences. [LLVM vectorization](https://releases.llvm.org/20.1.0/docs/Vectorizers.html).

### Proposed checkfree annotation

Accept the problem: a developer needs stable, machine-readable residual-check and optimization-regression evidence. **Do not ratify `[checkfree]` syntax or a `.bki` semantic contract yet.** The submission's own example contains an explicit length-check Panic, so 'zero checks in the function' is ambiguous.

First deliver an optimization report/assertion gate through existing tools, scoped to a selected region/function, target, profile, body and check category. Distinguish user validation, required fallback guards and residual per-iteration compiler checks; unknown proof is not proven failure. A later language proposal must define transitive calls, generics, debug profiles, inline changes, source-free behavior, API compatibility and solver evolution. No 'Ada/SPARK is the only precedent' claim is needed.

## 6. Storage, materialization, reference counts and layout

| Proposal | Decision and necessary correction |
| --- | --- |
| Static allocator-family specialization | Accept. Key on authenticated static policy/body identity, not runtime address or arena instance. Preserve operations/failure/backing and use measured code-size/compile-work budgets. Existing native Scratch bump/reclaim helpers already provide related groundwork. The sample bump add cannot be `nuw` before overflow is ruled out; alignment and capacity arithmetic need checks/proofs. |
| Arena reclaim elimination | Accept only for proved no-op reclaim under the exact provider. Nested members can capture other providers; arena backing of the outer owner does not erase their frees or MustDrop discharge. Claims, generation/accounting and reset obligations remain. No universal O(1) resource teardown claim. |
| Stack promotion | Candidate, not a consequence of escape alone. Prove size/stack budget, alignment, identity/backing and full lifetime, but also preserve allocation failure, provider-visible callbacks/accounting and cleanup order. Removing a possibly failing allocation changes behavior. A large Box is not automatically safe for the stack. |
| Exact-capacity Collect | Accept a semantic optimization opportunity. Authenticate exact cardinality through adapters and preserve callback/Next/construction/allocation timing, failure precedence, capacity observations and residual resources. An eager large allocation can fail before callbacks that used to run; exact count alone cannot authorize that reorder. User-defined Iterator/Map spelling is not cardinality proof. |
| Non-atomic Shared/Weak | Candidate requiring control-block-instance confinement across all strong/weak claims, Upgrade, foreign escape, suspension/resume and thread boundaries. NoSend on T or absence of one observed Send use is insufficient. Preserve overflow, final cleanup and synchronization/observation semantics. Never mix atomic and plain accesses to a concurrently reachable counter. |
| Retain/release pair elimination | Accept existing SharedClaimElisionProof, preserving weak observations, count overflow, final-release and synchronization conditions. Do this bounded work before broad atomicity specialization. |
| Direct construction / return forwarding | Accept through the canonical ABI/init owner, with partial failure and backing evidence; don't assert universal guaranteed RVO source semantics. |
| Grow last arena allocation in place | Accept provider-specific optimization when proven last live allocation, alignment/capacity/failure semantics, growth invalidators and preserved data permit it. It is not a language differentiator by itself. |
| Hot/cold fields | Later candidate. Reordering/tail placement is not automatically separate-storage splitting. Preserve addressable fields, inline array stride, nested layouts, explicit representation, callbacks/imports, stable identity and overall memory/cache cost. Profile-derived layout belongs to codegen cohort identity, not silently to public semantic identity. |

Compare the same storage policies and allocation counts across languages. The 2–5x/10–100x predictions mix algorithm and allocator choices with compiler effects. Rc and Arc already express different costs deliberately; the opportunity is to infer a safe optimization where Buk has proof, not to compare against an unnecessarily atomic baseline. [Rust Arc](https://doc.rust-lang.org/std/sync/struct.Arc.html).

## 7–10. Tail calls, async, fusion, vectors and whole-program work

**Guaranteed tail calls:** keep as a researched feature candidate for a real interpreter/state-machine consumer. Identical source return/failure and an empty cleanup stack are necessary but not sufficient. Physical signatures, calling convention, result/error destinations, varargs, address-taken locals and frame-backed captures must meet target tail-call rules. The suggested recursive switch does not guarantee one indirect threaded jump per opcode. No new `tail` keyword is accepted by this assessment. [Clang musttail requirements](https://clang.llvm.org/docs/AttributeReference.html#musttail).

**Cold cleanup outlining:** accept measured layout/outlining using actual cold edges. Normal cleanup is not inherently cold, and merging/outlining must preserve each edge's cleanup state, primary failure, source diagnostics and unwind legality.

**Async frame coalescing:** accept a bounded planned optimization at the Runtime consumer. Direct erasure remains first. For real Suspending calls, parent/child frame composition needs exact liveness, alignment, recursive/dynamic fallback, cancellation/Panic cleanup, reentrancy, wake identities, retained backing and pool-exhaustion semantics. 'One in-flight child' does not prove storage can always overlap when a child/result/reference remains live. Nested embedding can increase worst-case frame size. Existing coroutine systems already support allocation-elision strategies; wins must be measured. [LLVM coroutines](https://releases.llvm.org/20.1.0/docs/Coroutines.html).

**Iterator fusion:** make a representative fusion campaign scheduled work, not an indefinite wish. Reject a 100% promise over arbitrary adapters/effects/captures/suspension. Prove admitted chains, retain correct non-fire paths with reasons, preserve public algorithms and compare explicit loops. LLVM inlining is the first baseline; semantic fusion is justified by missed opportunities or an explicit reproducible guarantee.

**Copy/fill/equality/search idioms:** accept exact typed operation/plan lowering. memcpy requires non-overlap, memmove handles allowed overlap, memset needs a byte-replicable representation, and raw byte equality is invalid for generic Eq with padding, custom semantics, floats or inactive fields. No package/member-name recognition, accidental constant-time claim, speculative overread or hidden allocation. Reuse the existing vector/primitive boundary and keep scalar references.

**Multiversioning:** accept early bounded experiments for measured byte/text kernels after baseline/proof support, without waiting for every portable SIMD API. No new user syntax is needed. Keep compatible baseline, exact CPU+OS guard, fallback, code-size and dispatch overhead evidence. AVX-512 can lose due to size/frequency/workload; a wider variant is not automatically faster. Guards must survive inlining, cloning, LTO and scheduling.

**ThinLTO and bitcode:** accept after source-free companion/trust and link identity support. An optimized bitcode blob in `.bki` alone does not enable cross-package inlining; a consuming import/link optimization pipeline is required. Prefer an authenticated, lazy codegen companion with toolchain/target/profile/body/dependency identity, separate from PublicContractHash. Do not duplicate semantic body import or require all clients to download optimizer bodies. ThinLTO caching already has machinery; integrate it through bounded declared inputs instead of inventing a second summary cache. [Clang ThinLTO](https://clang.llvm.org/docs/ThinLTO.html).

**PGO, speculative devirtualization and BOLT-class layout:** accepted later measured candidates. Profiles must bind training corpus, exact build and target, not just be present on disk. Preserve generic fallback, cold/unseen behavior and stale-profile refusal. Do not mandate ThinLTO/PGO for every release before build-time, memory and deployment costs are known.

**Static formatting and data structures:** retain their existing typed/Std plans and consumer-led delivery. Hash maps/Pool/Windows/Chunks/Zip/Enumerate require their actual APIs, ownership and correctness evidence; the report does not implement them or bring the whole future Std rewrite into this work. User-directed staged Std modernization remains separately planned.

## 11–12. Scenario inventory and corrected benchmark questions

Keep all 22 scenarios as a workload backlog; replace predictions with questions. Implement fixtures only when the language/Std prerequisite exists, recording unsupported cells rather than guessing performance.

| # | Scenario | Required discriminating comparison |
| --- | --- | --- |
| 1 | Integer reductions/histograms | Checked baseline, proven bounds, vector result and overflow inputs; independent arithmetic oracle. |
| 2 | Strict float dot/axpy | Same order/NaN/zero/contraction law; independent elementwise work versus reduction. |
| 3 | Relaxed reductions | Same permitted reassociation and numeric accuracy contract in every implementation. |
| 4 | Indexed matrix/DP loops | Residual checks, safe guard/fallback, zero trips, early exit and failure position. |
| 5 | Byte scanning/lexing/JSON | Short/tail/malformed input, realistic distributions, equal parser/output requirements. |
| 6 | Tree/AST construction | Same node/string representation, allocator family, failure policy and allocation counts. |
| 7 | Teardown | Same storage family and resource obligations; separate freeing from semantic cleanup. |
| 8 | Refcounted graphs | Confined versus crossing cases; fair Rc/Arc-equivalent baselines, Weak/Upgrade included. |
| 9 | Small typed errors | Success/error distributions, error identity, branch prediction, code/frame size. |
| 10 | Large errors/results | Actual ABI assembly, caller-slot lifetimes, remaining copies and owned-error cleanup. |
| 11 | Panic-capable call chains | Real no-Panic/hot cases plus cleanup/containment failure runs and unwind table size. |
| 12 | Generic static dispatch | Monomorphic equivalent and instance/code-size/compile-time cost. |
| 13 | Erased dispatch | Mixed target distributions and PGO unseen-target fallback, not a single easy target. |
| 14 | Closures/callbacks | Capture sizes/modes, scoped and retained backing, inline and no-inline cases. |
| 15 | Async pipelines | Actual supported Runtime behavior, pool/frame bytes, cancellation and pending wake cost. |
| 16 | Formatting/logging | Same formatting/sink/IO buffering and allocation policy; separate formatting from IO. |
| 17 | Hash maps | Comparable algorithm/hash security/load factor/keys/distribution; include hostile inputs. |
| 18 | Aggregate passing/return | Small/large/ZST/aligned/mixed-class values, aliases and returned backing on each target. |
| 19 | Interpreter dispatch | Comparable opcode/control strategy, stack growth and trace semantics; no assumed threaded code. |
| 20 | Cross-package hot paths | Source-present/source-free parity and actual imported-code/LTO mechanism with build cost. |
| 21 | FFI-heavy work | Same ABI/treaty/containment; realistic callback and error capture, not boundary omission. |
| 22 | Startup/size | Runtime/helper closure, unwind/debug data, cold start and deployment ISA; 'no runtime' is false for Buk's real native support. |

The deep-dive snippets illustrate these hypotheses but are not correctness evidence. The byte blend, failure propagation, struct aliasing and address-space arguments need the specific corrections above; placeholder APIs and old syntax must be rewritten using the actual admitted language when fixtures are implemented.

## 13. Proposed source changes: disposition

| Proposal | Status |
| --- | --- |
| L1 tail terminator | Research candidate at a measured interpreter/ABI consumer; no ratified spelling. |
| L2 checkfree contract | Accept report/assertion tooling first; source/public contract deferred for a separate semantic decision. |
| L3 bits and named integer operations | Already accepted CORE-BITS-001 and next numeric/enum lane; not a new optimization dependency for basic LLVM passes. |
| L4 ranges | Already accepted CORE-RANGE-001; valuable proof input, not required for baseline LLVM optimization. |
| L5 relaxed reductions | Existing SIMD design; exact names/semantics follow its owner, not illustrative snippets. |
| L6 align/hot/cold annotations | Do not add new source annotations now. Reuse actual representation/verified alignment and measured profile hints; new spelling needs a concrete consumer and design decision. |
| L7 collections/iteration shapes | Existing consumer-led Std roadmap, with authenticated contracts. No whole-Std rewrite or SwissTable/Pool completion claim here. |

## 14–15. Corrected delivery and residual limits

The submission contradicts itself by demanding three ABI changes before anything while later putting the pass pipeline first. Choose the latter. First establish the ordinary optimized baseline and semantic correctness, then expose independently justified facts. Measure ABI costs under that baseline before selecting more invasive representations. Range/check and fusion work can proceed from actual corpus pressure; allocation and async transformations wait for their observability proofs and real consumers. Whole-program/profile work follows artifact/link/trust readiness.

Every stage has correctness, hostile/missing/stale-proof, performance/size/compile-cost and three-review gates. Negative results are retained; losing permanent variants are deleted. It is valid for a technique to be rejected after measurement. Residual check costs, broad language rankings, no-allocation claims and compiler-build tradeoffs have no defensible universal percentages today. The target is leading measured performance while keeping the exact checked, ownership, cleanup and authority model.
