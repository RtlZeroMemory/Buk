# PERF-PARALLEL-001: Sprint 5, parallel pipeline and native partitions

| Field | Value |
| --- | --- |
| Lane | C |
| Sprint | 5 of 5 in the [compiler performance plan](../compiler-performance-plan.md) |
| Minimum review tier | C (LLVM, ABI, determinism, work accounting) |
| Pre-review | required after M2 |
| Depends on | PERF-IDENTITY-001 landed and measured |
| Unblocks | the Std rewrite's compile-time budget; LSP work |
| Decisions | CS-NATIVE1 (ratified), CS-NATIVE2 (partition half), DS1 (decided; plan §7 and §10.6) |
| Profile | stdlib-core |
| Status | lands through owner merge of [PR #78](https://github.com/RtlZeroMemory/Buk/pull/78); [sprint record](../assessments/perf-parallel-001/README.md) (last sprint of the accepted [compiler performance plan](../compiler-performance-plan.md)) |
| Supersedes | [COMPILE-SCALE-003](COMPILE-SCALE-003.md) items 5 and 6 (the ReadyToRun self-test stays with lane H) |

Line numbers are those of `8c1767cb`; re-anchor by function name.

## Goal

Use every core with byte-identical results: bodies bind in parallel against the
frozen declaration layer, functions run their MIR phases in parallel by
contract SCC wave, and native code is emitted per stable partition, in parallel,
with a per-partition object cache, so an edit re-emits only its partitions.

## Milestones

- **M1 (worker budget):** T5.1.
- **M2 (parallel front end and MIR):** T5.2–T5.3. Pre-review after M2.
- **M3 (partitions):** T5.4–T5.5.
- **M4 (gates):** T5.6.

## Tasks

### T5.1 One process-wide worker budget

- **WHERE.** `LlvmModule.fs` `nativeEmissionGate` (~29-30, lock ~238);
  `tools/borrow-matrix.ps1` worker count; xUnit `maxParallelThreads` (12).
- **WHAT.** `WorkerBudget` (one owner in `Buk.Base`): a process-wide counting
  budget sized `min(configured, logical CPUs)`; every compile-internal parallel
  task (Sprint 5) and every LLVM emission takes a slot; the test host passes its
  own budget so 12 xUnit threads plus internal parallelism never exceed it. The
  emission lock is deleted. LLVMSharp state per emission is already local (one
  context, module, target machine per emission; target initialization is a
  thread-safe lazy).
- **WHY.** Prerequisite for parallel emission; removes the last process-wide
  serialization (stalls like the 4,096-array row).
- **INVARIANTS.** Output bytes identical; the budget never changes results.
- **TESTS.** Concurrent emissions of 16 programs in one process equal serial
  emissions byte for byte; budget never exceeded (counter).
- **ACCEPTANCE.** No process-wide lock remains in the backend.
- **KILL.** If concurrent LLVM emission corrupts output in any run (LLVMSharp
  global state), keep one slot for emission and report.
- **DEPENDS / TIER / SURFACES.** Sprint 4 / C / LLVM, harness.

### T5.2 Parallel body binding

- **WHAT.** Sprint 4's `Body` queries of one `DeclarationLayer` run in parallel
  under the budget, each with its own overlay interner and its own work capture
  outside `QueryExecutor` (which stays single-threaded and is mutated only at
  the merge); results are merged in canonical body order; capacity is decided
  at the merge by replaying the captured work in canonical order, so the first
  crossing equals the serial one; diagnostics merge in canonical order (DS1).
  A body that demands another body (re-entrancy) awaits that query's
  single-flight result; tasks never block a fixed pool (the scheduler runs the
  demanded query on the waiting worker).
- **WHY.** bind 4.6 s and HIR 1.7 s at 50k are serial today.
- **INVARIANTS.** Output and diagnostics identical for any job count; capacity
  outcomes identical (a test with a work limit crossed in the middle of parallel
  bodies).
- **TESTS.** jobs = 1, 2, 8: identical results over bsum, the 50k program and the
  corpus; capacity test; a re-entrant demand test.
- **CARRIED (PERF-VERIFY-001, HIR review r1 F4).** HIR call contracts are checked
  through `HirCallSummaryOracle`, which is request-scoped and single-threaded
  (unsynchronized memos): parallel HIR verification of bodies gives each worker
  its own oracle or makes the memos safe, never shares one instance across
  threads.
- **ACCEPTANCE.** 50k cold front end (parse through HIR verify) ≤1.5 s on 8 cores.
- **KILL.** Any job-count-dependent result.
- **DEPENDS / TIER / SURFACES.** T5.1 / C / binder, query engine.

### T5.3 Parallel MIR by contract SCC waves

- **WHAT.** Contract inference runs per SCC in topological waves (SCCs of one wave
  in parallel); Production verification, specialize, primitive and codegen-ready
  run per function in parallel; instantiation runs as a worklist over stable
  application keys whose new requests are merged and sorted per round, with the
  GR1/SEM080 growth chain decided in canonical order. Work capture per task;
  capacity at the merge as in T5.2.
- **WHY.** MIR is the largest cost at 50k (after Sprint 3, still the largest
  share).
- **INVARIANTS.** As T5.2; contracts and divergence outcomes identical.
- **TESTS.** As T5.2, plus a growth-limit (SEM080) program whose limit is crossed
  in a wave.
- **ACCEPTANCE.** 50k cold MIR ≤3 s on 8 cores.
- **KILL.** As T5.2.
- **DEPENDS / TIER / SURFACES.** T5.1 / C / MIR.

### T5.4 The emission plan and stable partitions

- **WHERE.** `src/Buk.Codegen` (new `EmissionPlan.fs`, fsproj and architecture
  ledger); `LlvmLowering.emit`; `LinkPlan.fs` ~161-220 (ordered multi-object
  plan); library pairing of one `.bki` with one object (`NativeBuild.fs` ~270-274);
  the cleanup emission budget (`LlvmCleanup.fs` ~207-209, module-wide counter).
- **WHAT.** A sealed `EmissionPlan`, derived once from the verified codegen unit:
  stable symbols (Sprint 4), partitions that are hash buckets of function stable
  keys (bucket count from the package's function count by a fixed table, never
  from job count, so inserting a declaration moves only its own body), one
  support partition owning startup, ABI anchors, `llvm.used`, runtime programs,
  allocator providers, process globals and the trap; literals and duplicable
  helpers content-named `linkonce_odr` (Sprint 4); the original total cleanup
  work, checked once in the plan. Lowering takes (plan, partition) and declares
  other partitions' callees external. Libraries record an ordered object set in
  their receipt.
- **WHY.** One whole-root module costs 12 s at 50k and is re-emitted for any edit.
- **INVARIANTS.** CS-NATIVE1/CS-NATIVE2: same-policy byte parity (fresh =
  incremental = serial = parallel); public ABI and `.bki` unchanged; runtime and
  cleanup behavior unchanged (native suites, corpus).
- **TESTS.** Parity matrix; inserting a declaration changes at most two
  partitions' objects; cleanup-budget boundary program behaves as today.
- **ACCEPTANCE.** Parity matrix green.
- **KILL.** If cross-partition calls change behavior (inlining-dependent tests),
  report; the policy stays as decided.
- **DEPENDS / TIER / SURFACES.** CS-NATIVE2, T5.1 / C / LLVM, ABI.

### T5.5 Parallel emission and the per-partition object cache

- **WHAT.** Partitions emit in parallel under the budget (one LLVM context and
  module per partition, one target machine per worker, pooled); results land in
  an array indexed by partition order; the first error is reported in plan order
  and other workers are cancelled. Each partition object is cached in the store
  under its partition codegen identity (concrete MIR of its functions, layouts,
  ABI, target, profile, toolchain lease identities, plan policy). The link uses
  the ordered object list and Sprint 2's completed-link receipt.
- **WHY.** 50k LLVM 12 s → about 1.5 s on 8 cores clean, one partition on edit.
- **INVARIANTS.** As T5.4.
- **TESTS.** jobs = 1, 2, 8 object parity; a one-body edit re-emits one partition
  (counter).
- **ACCEPTANCE.** 50k cold LLVM ≤2 s; edit re-emits ≤2 partitions.
- **KILL.** As T5.1.
- **DEPENDS / TIER / SURFACES.** T5.4 / C / LLVM.

### T5.7 Development-build codegen cost (priced; ruling R73 of PERF-IDENTITY-001)

- **WHAT.** Price `llvm-emit` at both codegen levels before choosing a default. The default
  `baseline` profile runs no IR pass pipeline but LLVM codegen at `CodegenOptLevel=default`;
  the `development` profile uses `none`. Measure `llvm-emit` (and object size, link time) at
  both levels on bsum and the 50k private edit, A/B interleaved, N ≥ 5, labelled indicative.
  Known input: at `2f25b663` the host 50k private edit spends 8.32 s of 18.97 s in `llvm-emit`
  (PERF-IDENTITY-001 ruling R9).
- **WHY.** Build speed has priority (owner direction 2026-10-11, R73); codegen level is the
  largest single lever on `llvm-emit` beside partitioning (T5.4, T5.5).
- **INVARIANTS.** Any change of the default profile changes generated code: it is a decision
  row for the owner, never a benchmark-only switch; `baseline` and `development` keep their
  meaning and their codegen identity inputs.
- **TESTS.** None beyond the pricing record unless the owner changes a default (then the
  profile's object parity goldens are re-captured under that decision).
- **ACCEPTANCE.** A priced table in the sprint record and, if a default change is proposed, an
  owner decision row.
- **DEPENDS / TIER / SURFACES.** none / A (measurement) / LLVM.

### T5.6 Gates and documentation

- **WHAT.** Run the protocol; update `compiler/incremental-compilation.md`,
  `compiler/llvm-backend.md`, `compiler/query-engine.md`,
  `compiler/architecture.md` and `status/compiler-architecture.json` to the end
  state; record the final numbers in the plan's verification log.
- **DEPENDS / TIER / SURFACES.** all / C / docs.

### T5.8 Priced Sprint 4 carries

These are actual remainders under PERF-IDENTITY-001 R93/R94/R95/R101/R104/R114,
not permission to defer wrong-code. The [member matrices](../assessments/perf-identity-001/README.md#member-results)
retain failed hypotheses, exact scope and historical prices. INT's final N=5
ordinary-host indication at `3911f37b` is indicative on a shared machine;
phase-name groups can overlap. Reprice each owning task before implementation.
The numbers below describe observed cost or an upper bound, not promised savings.

| Carry and owner | REPAIR versus NEW | Observed price and complete owning change |
| --- | --- | --- |
| Per-body HIR (FRONT2 D3; front-end/HIR query owner) | REPAIR of existing query granularity | Final 50k HIR lower median 331.9244 ms [241.8235–386.3248], verify 637.0297 [594.0954–742.8908], N=5. Body query must carry admitted lowering/verification with exact dependency/range translation; keep program checks once. Whole-package HIR remains today. |
| Fine lookup answers and signature fan-out (FRONT2 C1/C3; Body validity owner) | REPAIR of conservative complete-layer validity | Header edit rebinds all 4 fixture bodies; private edit binds 1. Combined bsum private edit binds all 45, lowers 82, verifies 125 (72 transient), N=5; dense/range/environment misses are not isolated dependency cost. Record positive/negative lookup answers, candidate buckets, constants and selected bodies by stable identity/kind; preserve the fresh oracle and fail-closed replay. |
| Lazy touch/claim recording (FRONT2 K2; body/shape scheduling owner) | REPAIR of recording cost within the existing replay approach | Final member corpus N=1: replay 0.03741988112 ms/body (6,393), bind 0.22622671116 (14,683), keep 0.05550726109 (10,935). Combined 50k bind/replay span median 1,364 ms at 1 bind/4,215 replays. Reprice and remove unnecessary record/copy/claim work while retaining totality, R115 atomic plan publication and unsupported-shape refusal. |
| Generic Handle sharing refusal (FRONT2 D4; sharing/translation owner) | REPAIR of conservative unsupported sharing translation | Instance-argument fact edit has 3 demands, 2 binds, 1 replay instead of ideal 1/2; one extra unchanged body recompiles with full exact parity. Extend the existing total rewriter only after a shifted re-commit oracle; ordinary binder misses stay exact. |
| Frozen whole-closure import bottom layer (DRIVER C4/FRONT2 I1; driver/layer owner) | NEW mechanism | Current active Imports is retained; unused ImportLayer API was deleted. Final sf-import-prepare median 36.3800 ms [22.3629–75.8527] at 50k and 37.0536 [29.6076–37.3766] at bsum, N=5. Entire preparation is an upper bound; historical R64 warm preparation was about 51 ms/12 ms in a different API window. Key by complete ordered admitted closure/cohort/target/compiler/root authority and wire the actual LayerTable bottom layer; no dormant API. Predecessor's REPAIR boundary wording is superseded by this distinction. |
| Total stable MIR translation and sliced environments (MIRQ stage 2/B.1; MIR identity owner) | NEW total identity rewriter | Historical bsum 36/125 verification rows shift imported IDs, whole environment 0/125; 19/82 HIR bodies shift absolute ranges. 50k verification inputs 5,398/5,399 stable. Extend MirIdentityRename with complete maps; unmapped identity refuses reuse. Reuse BodyReuse.encode/decode for declaration-relative positions (R94-a); shifted re-commit oracle must equal fresh MIR/work/admission. |
| Content-keyed substitution interning (MIRQ R95e; substitution/catalog owner) | NEW query family | Historical priced edit: root 352/5,362 candidates, 2,826 substitution requests/6,708 callback charges; all packages 517/5,921, 5,532/14,958. Final ordinary-host 50k edits verify 389, including 388 transient, in every sample. Remove shared invocation-catalog effects only after total content-keyed products replay exactly; keep R95 transience until then. No isolated wall-time saving is claimed. |
| Per-instance/finer transform products (MIRQ F.4/MIRID W-tr; MIR phase owner with T5.3) | NEW product granularity over existing typed transitions | Instances keeps one canonical FIFO package worklist; ready-chain registry is implemented, built-in codegen-ready uncached, specialize/primitive typed transitions. Historical one-shot 50k costs: instantiate about 1.1 s, primitive 1.12 s, specialize 0.55 s, ready 0.38 s. Stable application/translation prerequisite; no second scheduler or phase ladder. |
| Shape pre-pass before P6 (MIRQ E.1; MirVerification) | REPAIR of verifier scheduling | No measured ordinary-source timing win; remaining observable cost is forged-input precedence. Move the existing shape check ahead of refinement with every shape/refinement pair, preserving source-error precedence and admission strength. This is not an unverified acceptance carry. |
| Keyed work-receipt dedup (MIRQ R101; DRIVER/receipt owner) | NEW receipt representation | IO repeats 4 MirLowered + 6 Verified and Testing 2+2 across Windows/Linux. Premature key sharing made IO Linux recipe 2,898 versus 2,889 (Exact=false). Current target-qualified products keep Production 5,344,379; deduplicate keyed product entries during replay before removing target separation. Host is single-target. |
| Explain workspace/witness lifecycle (FRONT2 Q3, MIRQ X.1/X.2) | REPAIR, owned by EXPLAIN-BORROW-QUERY-001 | Second carry; separate boundary traversal after build, no isolated timing/golden. Build selects reachable applications; explain scans all materialized applications. [The dedicated slice](EXPLAIN-BORROW-QUERY-001.md) captures today's complete output first and proves the set contract before witness reuse; one renderer, no duplicate implementation here. |
| Earlier PATH measured-short remainders (T4.11c/d; HIR/binder/flow/reclaim owners with T5.2/T5.3) | REPAIR of remaining work in existing owners, not a new borrow solver | Historical phase1: HIR verify allocation943→813MB, 4.4MB short of its40% target; chained8,0008.95→8.43s, binding14%/flow verification21%/addReclaims14% and LLVM1.25s. Chained-generic exponent0.88 meets its target. These are preserved historical prices, not a final post-query remeasurement; reprice the remaining owner before optimization and retain work/diagnostic/runtime equivalence. |
| Retained-heap growth of the compile host (PERF-IDENTITY-001 [R125](PERF-IDENTITY-001.md#r125-priced-retention-repair-assignment), GT4; LibraryCompilationMemo physical-product retention, T4.9 follow-up) | REPAIR of existing retention ownership/representation | GT4 50k/50 edit/revert cycles, forced compaction: after cycle 10, +110,986,208 retained bytes (+32.04%), 346,345,760 → maximum of cycles 11–50 457,331,968; query entries fixed at 14,481/14,482. Attribute the retained bytes and repair their ownership/representation, keeping default product capacity 64, workspace capacity 4, authority, admission, outputs, work/capacity, parent backing, cleanup and physical-hit policy. Repeat the original ≤5% post-cycle-10 gate (Acceptance 5) and cover eviction beyond capacity and cancellation/failure cleanup. No smaller cap, cache disabling, GC tuning or weaker oracle. |
| Remaining one-shot per-process overhead (PR 77 review perf F2; front-end, binder and MIR transition owners) | REPAIR; investigation first | Indicative interleaved A/B, 50k edit, base `68061041` → code candidate `a0be1b5c` (before the PR 77 fix of the MIR families in request executors): `sf-parse` 130 → 261 ms inclusive (201 per-file `ParseFile` queries plus rebase), `sf-hir-lower` +144 ms, `sf-bind` +145 ms (touch recording in every body frame; `LayerTable` BeginBody/EndBody and claim walks run unconditionally), `sf-mir-specialize` exclusive +315 ms, `sf-mir-codegen-ready` exclusive +228 ms; 50k store hit and missing-output +0.1 s and +70 MB allocation with nothing compiled. Re-measure after the fix, attribute each remainder, then gate retention-only recording on `QueryExecutor.Retained` as the binder's body reuse and the MIR families are. One-shot outputs, diagnostics and work stay identical. |
| S3 wall tail (PR 77 review perf F3; test and harness owners) | REPAIR of test partitioning | Sprint 4 S3 tests step 1,146 s wall against Sprint 3's 593 s; the tail is three serial facts: `IncrementalParityScaleTests` 470 s, `BodyReuseScaleTests` 458 s, `MirRenumberingParityTests` sealed MIR parity rows 363 s. Split them into theory rows (per edit script, row or package) so xUnit spreads them, or move the 50k facts to a decided gate category that the gate runs and cites; no row is dropped. Acceptance 3 (S3 ≤16 min) is the gate. |
| `CreateNoWindow` for console-attached one-shot children (PR 77 review perf F4; `ChildProcess.fs` `prepare`) | REPAIR | `info.CreateNoWindow <- true` on every child costs the console-attached CLI: link-execute 47 → 56 ms in the review A/B, 46 → 79 ms in the gates, pathology repeat-4096 64 ms from the mid-40s. Set it only when the parent has no console (the host); a one-shot child inherits the parent's console. The child environment and results stay identical. |

R97 production candidate wiring is complete and is not a carry. Every carry
keeps exact outputs, authentication/authority, work/capacity and parent lifetime.
For each new product mechanism, prove behavioral/negative/boundary cases,
shifted identity and imported/generic neighbors, cancellation and failed
publication. Wrong-code findings go to an owning repair before publication.
Optimization slots use MirPhaseChain registration and kinded reads; no new
scheduler. Prices and acceptance evidence go in the Sprint 5 matrix, and the
retained current route is removed only when its replacement is exact.

## Acceptance (sprint gate)

1. 50k cold with prepared Std ≤8 s (aspiration 5 s); 50k private edit (host) ≤1 s.
2. bsum private edit (host) ≤0.3 s; bsum unchanged (host) ≤30 ms.
3. S3 ≤16 min.
4. Parity matrix (jobs × fresh/incremental) green; corpus and native suites green.
5. Compile host retained heap over 50k/50 edit/revert cycles (forced compaction)
   grows ≤5% after cycle 10 (the PERF-IDENTITY-001 R125 gate, T5.8).

## Review surfaces

1. Determinism and work/capacity accounting under parallelism.
2. LLVM partitions, symbols, ABI and cleanup budget.
3. Scheduler re-entrancy and the worker budget.

## Greenfield

Deleted: `nativeEmissionGate`, the single-module emission route, the
`.bki`-per-object pairing, serial-only scheduling code paths (one scheduler,
any job count).

## Exit and stop conditions

M1–M2 are landable without M3. A job-count-dependent result anywhere stops the
milestone that introduced it.
