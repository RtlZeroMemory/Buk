# BUDGET: T5.1 completion matrix

Writer BUDGET-g1; branch `slice/perf-parallel-001-budget`; base
`2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20`. Phase A, 12 October 2026.
Authority: [T5.1](../../../slices/PERF-PARALLEL-001.md#t51-one-process-wide-worker-budget),
[plan §10.6](../../../compiler-performance-plan.md#106-sprint-5-perf-parallel-001),
the assigned BUDGET packet and S5-R1. Review tier C; worker budget and LLVM concurrency.

The [design note](budget-design.md) proposes the shared API for the coordinator's GO.
Every disposition below is open. No build, test or measurement has run in Phase A.
Executed evidence, TRX counts, failures and measured deltas will replace open cells.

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

Shared contract questions: request jobs versus process-wide capacity, and explicit test-host
injection are proposed in the design note; implementation waits for GO. BUDGET owns no T5.8
carry under S5-R1. Full pre-check, S3, integration parity matrix and publication belong to INT
and the coordinator. Native concurrency corruption is the packet's KILL condition: report
the exact failing input/bytes and retain one emission slot only under that disposition.

Pricing plan: after GO, record serial/concurrent emission wall and peak workers as indicative;
any timing gain claim uses interleaved parent/candidate N ≥ 5 and private stores. The sprint
gate and native partition prices remain with PARTS/INT. No timing saving is claimed here.
