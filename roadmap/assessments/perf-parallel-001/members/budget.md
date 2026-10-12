# BUDGET: T5.1 completion matrix

Writer BUDGET-g1; branch `slice/perf-parallel-001-budget`; base
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20`. GO received, 12 October 2026.
Authority: [T5.1](../../../slices/PERF-PARALLEL-001.md#t51-one-process-wide-worker-budget),
[plan §10.6](../../../compiler-performance-plan.md#106-sprint-5-perf-parallel-001),
the assigned BUDGET packet and S5-R1. Review tier C; worker budget and LLVM concurrency.

The [design note](budget-design.md) records the API accepted by S5-R6 and expanded by S5-R7.
Phase A ran no build/test/measurement. Implementation and focused evidence now exist;
remaining packet checks keep the task dispositions open until their actual results are recorded.

| Item | Contract / scenario | Exact expected result / acceptance | Planned evidence | Disposition |
| --- | --- | --- | --- | --- |
| T5.1-01 | One `Buk.Base.WorkerBudget` owner; multiple simultaneous compilations and emissions | Active compiler workers never exceed the shared capacity, including nested phases; no independent backend pool | Controlled concurrent workers with active/peak counters and multiple requests | open |
| T5.1-02 | Capacity zero/negative, one, CPU count, above CPU count | Reject non-positive configuration; effective jobs = min(configured, logical CPUs); one and maximum both make progress | Pure resolution and bounded concurrency boundary rows | open |
| T5.1-03 | Scoped acquisition on success, first/intermediate/final failure, repeated disposal | Every acquired permit released exactly once; subsequent work can acquire all permits; primary exception preserved | Permit release/failure/idempotence tests | open |
| T5.1-04 | Cancellation before acquisition, while queued, and during owned work | Cancellation propagates as cancellation, acquires no leaked permit and publishes no successful partial result | Controlled cancellation and retry tests | open |
| T5.1-05 | Re-entrant demanded query at jobs 1 and with all workers occupied | Pending demand runs on waiting worker; running demand wait releases its permit; canonical query owner retains cycle detection | Nested inline demand and saturated single-flight progress tests | open |
| T5.1-06 | Ordered scheduling: empty/one/many tasks, nested batches, failure/cancellation | Results remain indexed by canonical input order; same scheduler at jobs 1/2/8; no executor mutation from workers | Ordered map and nested/failure progress tests | open |
| T5.1-07 | Absent setting; `BUK_JOBS`; `bukc build --jobs`; conflicting values; invalid values | CLI/host default logical CPUs; test-host default 1; explicit option wins; invalid selected setting refuses work | Compiler CLI and request jobs resolution tests | open |
| T5.1-08 | Concurrent xUnit callers with explicit parity jobs | Test host injects the same process budget; per-request jobs cannot multiply its ceiling | Shared-owner concurrent request test and jobs 1/2/8 rows | open |
| T5.1-09 | LLVM target initialization and native handle lifetime | One thread-safe lazy initialization; each emission owns context/module/machine/options/buffer/builders and releases them | Named-owner inspection plus concurrent object emission tests | open |
| T5.1-10 | Sixteen programs emitted serially and concurrently in one process | Every program's concurrent object bytes equal its serial bytes for jobs 1/2/8; no corruption in repeated runs | Native object parity regression with real job counts | open |
| T5.1-11 | Retire `nativeEmissionGate` | No process-wide backend lock remains; every emission acquires the shared worker permit | Architecture regression and zero-stale-owner search | open |
| T5.1-12 | Jobs versus product identities, diagnostics, work and output | No jobs in a product key/output; fresh/incremental and policy behavior unchanged | PerfParity, IncrementalParity, native suites, corpus, numeric policy = 5,344,379 | open |
| T5.1-13 | Production owner registration and focused test registration | F# headers/dependency order/FS1182; architecture owner/files and narrowing test-affinity rule present | Format and `check`; Slice=architecture; FactProducerGate | open |
| T5.1-14 | READY evidence and kill criterion | All packet selections executed; byte mismatch stops concurrent LLVM and triggers coordinator ruling; no invented clearance | TRX class/count audit, matrix update, identity, branch push | open |
| S5-R7-01 | Extract the WorkCharge run collector once, retaining executor capture/replay | Existing charges, distinct observations, work totals and first crossings unchanged; Take flushes/drains | QueryWorkRecorderTests and all existing Slice=query tests | open |
| S5-R7-02 | Request-local single-flight under saturation, inline/child/cross-worker cycles, failure and cancellation | One compute per successful key; actual directed cycle canonically rotated; failed keys retry; canceled waiter preserves owner | WorkerBudgetTests, jobs 1/2/8 and controlled saturation | open |

Shared contracts are settled by S5-R6/S5-R7: one shared ceiling with request width, explicit
test-host injection and one shared recorder/single-flight implementation. BUDGET owns no T5.8
carry under S5-R1. Full pre-check, S3, integration parity matrix and publication belong to INT
and the coordinator. Native concurrency corruption is the packet's KILL condition: report
the exact failing input/bytes and retain one emission slot only under that disposition.

Pricing plan: after GO, record serial/concurrent emission wall and peak workers as indicative;
any timing gain claim uses interleaved parent/candidate N ≥ 5 and private stores. The sprint
gate and native partition prices remain with PARTS/INT. No timing saving is claimed here.

## Executed evidence (implementation checkpoint)

- Initial shared primitive/collector build: zero warnings/errors. Full wired candidate build:
  zero warnings/errors (95.1 s); grant rebuild also zero warnings/errors (103 s). Build failures
  before these clear runs were F# annotations/application/import repairs, not passing evidence.
- Grants passed: 39 sources, zero violations; 20 Std library packages prepared in a private
  store. The initial compliant=False grant scan was resolved by the one ordinary grant pass.
- First explicit jobs selection: 43/44 passed, zero skips. The collector oracle fixture charged
  stage work outside query evaluation and was correctly rejected by the unchanged guard.
  Corrected the fixture to use the existing evaluation owner; no production change for that failure.
- Corrected `Slice=workers|Category=QueryWorkRecorder|Slice=query`: **136/136**, zero skips,
  through heavy.ps1 -Slots 1 with DOTNET_PROCESSOR_COUNT removed. TRX:
  `.buk/test-results/ce9b65e194064fb8a2a7dabff00102f4/k3nig_NULLPTRXDE_2026-10-12_22_52_12_net10.0.trx`;
  harness class/count summary `.buk/budget-evidence/focused-query-summary.json`.
- This executed jobs 1/2/8, five concurrent repetitions of sixteen native programs per job
  count (288 total LLVM object emissions across the three parity rows), exact byte comparisons,
  peak widths 1/2/8, cancellation, saturated waits, retry, same/child/cross-worker cycles and
  12,000 request-local flight entries. Concurrent LLVM corruption KILL did not trigger.
- Root driver query-envelope accounting preserves the existing evaluator's cancellation and
  capacity handling; the root import permit/failure regression passed in the current selection.
- Current API proof `Slice=workers|Slice=query|Slice=architecture|FullyQualifiedName~FactProducerGate|Slice=cli`:
  **517/517**, zero skips, heavy.ps1 -Slots 1 and uncapped processors. TRX:
  `.buk/test-results/b5a85828314a48f4ac68081521856384/k3nig_NULLPTRXDE_2026-10-12_23_12_24_net10.0.trx`.
  Its prior 516/517 failed only the old CLI Flag-count pin (20 versus the added --jobs count21);
  updated that enumerated boundary without removing spelling/arity assertions, then reran exactly.

API seams for dependent writers: CompilationWork.Workers/Jobs and DriverInputs.Workers/Jobs;
BuildRequest.Workers/JobsOverride/DefaultJobs; backend methods take Workers and CancellationToken
before their former arguments. PackageCompilation.sessionFromSnapshot now returns a Result,
validating selected jobs before constructing a CompilerSession; every existing caller migrated.

No numerical mirWork, native-suite, corpus, broad parity or check clearance is claimed yet.

## Rotation checkpoint

Implementation is committed/pushed at `c694d1402b5e6524db638f4e2fb560fb19a71a97`, code tree
`74ec9ae459abb22da36e0e3eb6c4a00d85fdce12`, tracked content digest
`c17893247b7f2254758832cd21133241efddca965d30587576676fe07803af36`.
The coordinator ordered rotation after the clear 517 selection, before remaining packet proof.
Native context sample `2026-10-12T19:15:24.036Z`: 277,513/354,350 (cached input included).
No independent review, `check`, READY or integration clearance is implied by this checkpoint.

Executed class audit of the 517 TRX includes QueryTests92, QueryWorkRecorderTests2,
WorkerBudgetTests31, WorkerConfigurationTests6, WorkerEmissionTests4,
WorkerBudgetArchitectureTests1, FactProducerGateTests28, CompilerCliTests129,
RequestInputTests16 and CompileHostTests18. NumericPolicyTests143 are unit tests;
they do not establish the separate Production mirWork command's 5,344,379 requirement.

Successor: inspect the ignored `.buk/rotation/handoff-g2.md`, finish native suites, whole
corpus, PerfParity/IncrementalParity, exact numeric policy, `check`, update every disposition,
commit/push and report READY with harness identity. Follow S5-R5 for selections containing
explicit jobs (heavy.ps1 -Slots 1, no DOTNET_PROCESSOR_COUNT), and ordinary two-slot wrapping
for other heavy runs. The full pre-check, S3, review assignment and integration remain with
the coordinator/INT. No owned host or test/build process remained at rotation inspection.
