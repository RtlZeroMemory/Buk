# Development throughput before further features

**Owner direction, 14 September 2026:** finish S11, integrate the completed
test-suite worktree, then improve compiler development throughput before
resuming language/Std feature additions. [The roadmap](roadmap.md) owns this
priority. S12 remains the name-first migration and S13 remains callable/
borrowing/resource completion; their numbers are retained behind this work.
No merge, performance implementation or automatic worker dispatch is claimed.
Reviews/GPT Pro/review subagents remain deferred; author checks and gates remain.

## Evidence and its limits

Grok's submitted report has SHA256
`a98831847caffb6f1de8cf4c8b5db7a8780eddd2f76b3bf8edbd9db69416ca0f`.
Read-only harness identity confirms a clean worktree at
`C:\Users\k3nig\.cursor\worktrees\Buk\test-suite-modular`, commit
`8444cd24ad36d1da7d3ea447033595af5ee3eaf9`, tree
`83c4f801c11ca0f0f107e7db28ce1e3ac0e422ce`. Reported branch is
`test-suite-modular-parallel`, based on S10
`bae6f173bc65a625cfc512e8668d9f09a6cba847`. It is not integrated into main.

The inspected branch retains one test assembly, explicit F# order, domain class
splits, Slice traits, an eight-thread xUnit cap, immutable source snapshots and
full-suite TRX category reuse. These changes require integration acceptance;
branch S1 is not a publication receipt for the combined tree.

| Measurement | Grok's reported result |
| --- | --- |
| Warm baseline | 2,488 passed; xUnit 13m33s; wall 870,875ms |
| Warm refactor | 2,489 passed, zero failed/skipped; xUnit 10m02s; wall about 10.2m |
| Subsequent S1 suite | 2,489 passed; xUnit 9m57s |
| F# Release rebuild | About 45–47s, largely unchanged |
| Largest residual-discharge test | 195s baseline; 259–306s under contention after splitting |

These are submitted measurements, not coordinator-rerun benchmarks. S11 was
running on the same machine. Roughly 30% wall improvement supports integration,
but does not establish causal speedup per compiler phase. Test durations cover
setup, compilation, projection, native emission, linking and process execution.
They do not prove that semantic analysis rather than linking dominates.

The largest Fact contains a serial multi-program matrix. Its duration is not
the amount that can be subtracted from suite wall: other collections overlap,
and the actual critical path needs measurement. Grok's 3–5 minute suite, four
minutes saved by splitting, approximately 2x, and sub-minute/cache claims are
hypotheses, not acceptance targets. The current unmerged counts exclude S11's
new/changed coverage. Slice traits currently identify domains, not necessarily
individual S01/S11 release membership.

## 1. Integrate after S11 publication

Wait for the S11 writer to finish, pass its required publication gate, verify
origin/main and stop. Record that published identity before changing main.
The integration writer then merges the existing test branch, preserving both
S11 changes and the accepted design/status amendments. Do not restart from S10,
discard S11 tests, overwrite current standards or import an old status snapshot.

Resolve the expected modify/delete conflict in ProjectionTests.fs by placing
each S11 addition into its proper new domain owner. Use the branch's
development/test-suite-mapping.md, preserve hostile/primitive IDs and Category
traits, and update live FQNs without rewriting historical reports. Reconcile
every S11 test and the extra runner-config fact with the discovered inventory;
do not freeze an obsolete 2,489 total as proof of completeness.

Before settlement, check the changes to tools/buk.ps1 and harness-state.ps1:

- Full-suite category reuse must bind current discovery and every selected test
  case to actual passing TRX outcomes, candidate/build/toolchain/target identity
  and report hashes. A provided subset list is not proof of complete discovery.
- Missing, duplicate, omitted, failed, skipped or stale category/case evidence
  must reject. Preserve theory-case identity and standalone filtered execution.
  Reuse records describe covered execution, not extra executions that never ran.
- Immutable Std source snapshots must preserve source-deleted/import oracles,
  authority-sensitive cases and snapshot invalidation. Tests that mutate source
  need their own exact input, not process-global stale text.
- Check actual artifact paths and shared state, including remaining direct temp
  paths, native helpers, Docker/build outputs and authority grants. A GUID root
  is useful isolation but does not establish all concurrency safety.

Run focused conflict/harness negative checks, then one matching settled full
publication profile through `pwsh ./tools/buk.ps1 ...`. Repair actual failures,
publish through the harness and verify origin/main. Do not use an S1 result or
the old branch report as combined-tree S3 clearance. Record integration evidence
and stop that worker before the performance lane begins.

## 2. PERF-DEV-001 — measure and improve the compiler pipeline

This brings forward the bounded useful part of D09/Sprint 5, reusing
[QueryRecord](../compiler/query-engine.md) and the existing compiler service,
projection, native/backend and harness owners. It does not require full editor,
general Meta, distributed builds or all artifact-product work first. Nor does
it authorize a second compiler, daemon or speculative cache framework.

First freeze a reproducible baseline on the merged revision with a quiet host,
the same Release/target/toolchain and a recorded concurrency cap. Use a small
representative corpus: tiny native compile, Kernel/Memory consumer, residual-
discharge matrix, source-free generic consumer, and Rift/Weave builds. Measure
isolated compile latency as well as full-suite throughput so more concurrency
cannot masquerade as a faster compiler.

Separate cold/no-cache, warm same-process and fresh-process runs. Record source
loading, parse/bind/typecheck, HIR/MIR verification/specialization, projection,
LLVM emission/optimization, linker and native-process time; counts of repeated
package work; allocation/peak memory and retained state. Reuse existing query
records and add only missing phase counters needed to locate the bottleneck.
For an unmodified warm build and small private-body/public-signature edits,
record recomputation, cutoff and invalidation. Use a few comparable repetitions
and report medians/spread, not timing assertions in ordinary unit tests.

Choose and implement the smallest measured improvements. Candidates include
redundant Std parse/bind/projection/emission work, overbroad invalidation, type/
conformance lookup or key churn, unnecessary native emission/linking, and safe
test-matrix decomposition. Split independent residual scenarios only when their
oracles/setup are preserved and measurement predicts useful critical-path gain.
That is test throughput work and must be reported separately from bukc speed.
Tune parallelism only from CPU/memory/contention evidence; eight is a starting
configuration, not a universal optimum.

Include harness input discovery and build-stamp work in that breakdown. During
this assessment, `buk.ps1 truth` encountered a Release dependency file removed
while traversing concurrent build output. This is an observed tooling race,
not evidence of a semantic compiler defect. Profile enumeration as well as
compilation; separate declared source inputs from verified output inventories
without dropping required artifact/toolchain integrity checks.

### Reuse and caching gate

Investigate whether authenticated immutable package/object reuse is the main
opportunity. Ship it only if profiling justifies it and its minimum complete
correctness prerequisites can be delivered. First reuse existing query/capsule/
object owners. Safe local in-memory reuse is a valid first result; a persistent
cache is not mandated merely by Grok's estimate.

Any persistent or cross-snapshot reuse must first implement the existing stable
serialization/rehydration and hostile-input gate. Never reuse SemanticContext
or HIR/MIR/LLVM objects containing foreign snapshot-local IDs or mutable state.
Keys include actual source/dependency graph, generic/conformance/public and
implementation identities, target/ABI/options, compiler cohort/toolchain/native
closure and authorization policy. Recheck current grants; cached code cannot
restore revoked trust. Invalid/corrupt/missing/incompatible input safely misses
or rejects; cancellation/failure publishes no successful entry. Writes are
atomic under concurrent worktrees and retention/disk use is bounded.

Preserve cold/warm/cached/uncached diagnostics, behavior, ownership/provenance,
native ABI and source-free proof. Source deletion still tests artifact closure;
a warm producer-memory hit is not source-free distribution evidence. Borrow
only the necessary complete artifact prerequisite, not the entire later product
lane. Keep the uncached path as the same pipeline with reuse disabled, not a
second compiler implementation.

### Completion gate and resumption

After the baseline is recorded and before optimizing, set explicit corpus and
edit-loop budgets from measured cost and the chosen bottleneck. Preserve that
baseline and record thresholds/noise policy; do not move targets to fit results.
Complete the selected real performance changes and show repeatable end-to-end
improvement with unchanged correctness, reasonable memory and honest cold/warm
results. An instrumentation-only patch or a cache sketch does not finish this
lane. A claimed improvement hidden inside noise is not a result.

Use focused correctness/cache-invalidation/cancellation regressions for changed
invariants and one matching terminal publication gate after settlement. Retain
native execution, mandatory verifiers, trust checks, source-free cases, coverage
and failure reporting. Never reduce evidence, hide misses or widen resource
limits to obtain speed. Publish the before/after artifact and final commit;
record remaining costs and bounded nonclaims, then stop. Additional substantial
performance work gets a fresh bounded worker rather than an endless tuning goal.

Only then resume S12, followed by S13 and the remaining
[N1–N12/P1–P16 feature order](roadmap.md). New feature slices retain these
benchmarks as regression evidence. Runtime speed of generated applications,
SIMD/LTO/PGO breadth and full industrial incremental/persistent-cache completion
remain distinct later claims unless actually delivered here.
