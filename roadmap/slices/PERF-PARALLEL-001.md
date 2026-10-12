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
| Status | queued (sprint of the accepted [compiler performance plan](../compiler-performance-plan.md); read its §10 rulings first) |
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

## Acceptance (sprint gate)

1. 50k cold with prepared Std ≤8 s (aspiration 5 s); 50k private edit (host) ≤1 s.
2. bsum private edit (host) ≤0.3 s; bsum unchanged (host) ≤30 ms.
3. S3 ≤16 min.
4. Parity matrix (jobs × fresh/incremental) green; corpus and native suites green.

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
