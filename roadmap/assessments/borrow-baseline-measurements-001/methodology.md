# Measurement methodology

This is the provisional contract for parent T1.2/T1.6. The
[gate table](gate-table.md) has no frozen numbers. FN1 freezes gate shapes now;
reviewed final data sets numbers later. Any subsequent number change needs a
decision-log entry. PERF-PARALLEL-001 and combined INT must settle first.

## Workload bytes and real dimensions

`scale -Workloads borrow` extends the existing `compile-scale.ps1` generator and
cold pathology build/run loop. It uses private per-fixture/per-round caches,
the existing candidate/image drift checks, and hashes every fixture manifest
and source before and after. It writes its rows in the existing
`pathologySamples` / `pathologyCells` result containers. The `dimensions` field
names requested source counts; `shape` / `statements` remain null so no
statement-growth fit mislabels loans or SCC membership.

| Shape | Source dimension and invariant | Actual observer / control |
| --- | --- | --- |
| loans-live | N result views of one shared backing; all later reads keep every view live together | Sole production `BorrowSolve.relationInput`: P, actual loan issues L, accesses A, CFG edges E, uses/kills/carriers and source-root distribution; solved maximum point live width |
| loans-sequential | Same N result views; each is read before the next issue | Same observer, expected width one; separates total loan population from simultaneous liveness |
| loans-disjoint | N result views with distinct ordinary backing roots | Same observer, expected N roots and width N; no invented Disjoint contract |
| summary-ring | N ordinary body-bearing declarations, last calls first; two fixed parameter paths; alternating terminating sources | Scheduler's actual GraphComponents histogram, recursive histogram, inference passes/evaluations/work, final Verified relations; one node is a self cycle |
| summary-chain | Same declarations and public paths; last has no call back | Actual singleton SCCs; never describe the N-node DAG as one SCC |

All successful native fixtures must exit 42. The scale runner times compilation
separately from that native oracle. Production fact observations use the frozen
SOLVER test support without copying its producer or reimplementing its solver.
L10 qualified actual L/width assertions for the 15 pinned zero/one/8/32/64
cases; see the [assessment](README.md) and retained producer facts. These are
provisional cardinalities, not performance measurements. Source-only counts
are never accepted as measured L. Each loan execution writes JSON counts and the
existing complete input/solution rendering under
`.buk/borrow-baseline-measurements/workload-facts/`. Preserve these artifacts
and source/assembly/compiler identities before claiming cardinalities.
The eight summary pins separately passed actual GraphComponents histogram,
Verified member-state and ordinary instantiation checks. Exact inference prices,
native exit 42 and final combined-candidate dimensions remain pending.

The generator defaults to loan source counts 8/32/64 and SCC declarations
2/8/32. Pins additionally cover loan zero/one and SCC one. Source parameters
admit loans 0..1024 and summaries 1..128; these are bounded fixture-construction
limits, not solver admission or performance gates. The reviewed final table may
select only evidenced sizes. There are no branch, loop or suspension demands in
these deterministic source shapes. Existing raw tests for same-authority,
disjoint loans and budget ceilings remain separately labeled raw evidence;
their counts are never claimed as these source inputs.

SCC counters are immutable generic-product construction facts, not new work
charges or general current-request inference counters. The scheduler produces
unprefixed `summary-component-size-N`, `summary-recursive-component-size-N`,
`summary-inference-passes`, `-evaluations`, `-work` and `-reused-components`.
They describe its constructing invocation: all scheduled owned bodies/templates,
including reused components; actual component passes/member evaluations/existing
work checks in that invocation; and its Contracts(scc) hits. Imported/support
templates belong to that actual owner population. Node/Main alone need not be
the complete package-report histogram. Source tests separately check the named
Node members and ring/self-cycle versus DAG contract states.

MirAdmission retains this list as ReuseCounts through instantiation. The existing
CompilationDriver observer adds it after a successful InstantiateMir computation,
so report keys are `instantiated-summary-component-size-N`,
`instantiated-summary-recursive-component-size-N`, and
`instantiated-summary-inference-passes`, `-evaluations`, `-work`,
`-reused-components`. The prefix names the observer placement. It does not mean
instantiation performed the saved inference or that this request recomputed it.

A Generic hit followed by an Instantiate compute can publish positive saved
construction counts without a new `contracts-inferred` compute. An Instantiate
hit does not run that observer: after ResetStatistics its keys can be absent;
session-operation counter differences can instead show zero increments. BeginRequest
retains counters, whereas ResetStatistics clears them. A refusal before the
successful observer can omit fields even after generic construction. Keep absence
distinct from measured zero and retain the real failure; neither proves no inference.
The existing query owner replays charged `mir-work` independently of Count
observations. Attribute current cost from authentic query dispositions, physical
`contracts-inferred` computes, phase/wall/CPU and request-work facts with their
declared bases. Fresh pass/work attribution needs a genuinely computing producer
and an authenticated construction/request match; a transported snapshot alone
does not establish it. Re-anchor this overlapping report route after PERF landing.

## Reproducible commands

Use arrays inside a PowerShell session to preserve argument boundaries. All
commands below require root GO. Do not pass a processor-count cap. Record the
exact invocation and output directory for each run.

```powershell
& ./tools/buk.ps1 scale -Workloads borrow -LoanCounts @(8,32,64) -SummaryMembers @(2,8,32) -Repeat 5 -Seed 1 -SkipRust -Output .buk/borrow-baseline/borrow-cold
& ./tools/buk.ps1 scale -Workloads pathology -PathologyGrowth -Repeat 5 -Seed 1 -SkipRust -Output .buk/borrow-baseline/pathology-growth
& ./tools/buk.ps1 scale -Workloads @('bsum','rift') -Repeat 5 -Seed 1 -OrdinaryBuilds -SkipRust -Output .buk/borrow-baseline/dogfood-cli
& ./tools/buk.ps1 scale -Workloads @('bsum','rift') -Repeat 5 -Seed 1 -OrdinaryBuilds -SkipRust -ViaHost -Output .buk/borrow-baseline/dogfood-host
& ./tools/buk.ps1 test -Filter 'Category=BorrowBaselineMeasurement'
```

Borrow/pathology scale refuses `-ViaHost` and `-Trace`: that existing runner is
cold one-shot. A traced refusal uses the separate supported measure command
after generation:

```powershell
& ./tools/buk.ps1 measure -Mode native -Manifest .buk/borrow-baseline/pathology-growth/programs/pathology/chained-generic-4000/buk.toml -Trace -Output .buk/borrow-baseline/chained-generic-4000-trace.json
```

Traced runs are attribution only. The wrapper now requires complete nettrace
and Speedscope evidence even when the compiler fails; the envelope preserves
the actual compiler exit, fresh raw sample and trace-validation failure.

## Time, memory and identities

Pin executable source commit, actual Git tree object, patch identity,
compiler/assembly/driver bytes and fixture/dependency/authority hashes before
each qualifying observation; confirm all after it. Preserve failed outcomes
with their original identities. Public records use portable relative artifact
paths and hashes. Historical timings never migrate to a later candidate.

Use N>=5 untraced interleaved repetitions, all outcomes, median and min/max.
Do not discard failed/timeout samples or form successful growth fits from
mixed outcomes. The termination timeout is a guard, not a time ceiling. The
existing statement-count growth fit applies only where every outcome is `ok`.

The authentic compiler report already supplies process CPU delta, peak working
set, managed total allocation, estimated live managed bytes, end working/private
bytes, JIT/GC and phase statistics. The pathology projection now retains these
fields plus counters, full stdout/stderr files and separate runtime wall time.
Client process CPU/peak cannot substitute for a compiler child/serving host.
Dogfood/generated and borrow/pathology projections share the same complete-or-
missing telemetry owner. Dogfood cells retain sample/observed/complete and
median/minimum/maximum for CPU, serving-host CPU, peak, managed allocation and
end footprints. Existing scalar median columns derive from those same summaries.
Any missing value makes its exact population incomplete with null aggregates;
no median of surviving values, null allocation to zero, or client-peak substitution
qualifies a required cell. A measured zero remains zero. The readable allocation /
peak columns show a dash for missing aggregates.

The recommended transient footprint gate uses compiler peak working-set bytes;
managed allocated bytes measure churn separately. Native LLVM/linker memory
is excluded from managed allocation. A retained host peak is its lifetime high
water, not request peak. Pair host routes only with like GC/cache premises and
keep the settled performance retention experiment separate. Phase spans and
current-thread allocations overlap/omit workers; no exact wall partition or
fabricated residual solver time is derived from their sum.

Root books one serialized quiet-host window and checks the S3 slot/process
population. Record OS/CPU/RAM/SDK/linker/jobs/GC, CPU noise and free commit before
and after. The inherited quiet premise is CPU<10% and free commit>=16 GB;
deviations remain explicit and cannot silently qualify the run. Only the run's
own compiler host is started/stopped. Native oracle time is separate; grant and
prepared-Std setup remains visible in workflow totals.

## C11 and future budgets

C11 stays unresolved. Retain equivalent 4k/8k chained-generic sources and the
1k/2k controls, current BND001/CMP001/stage and all N5 outcomes. Historical
PERF-VERIFY 4k 90.6s was one shared-machine indicative sample; GT4's different
8k failure median cannot refute it. Trace the actual final 4k refusal's managed
stacks and call counts, or refute the approximate 92s claim with repeated
equivalent final-tree observations. Neither faster refusal nor a K5 raw solve
establishes source success. If attribution/refutation fails, T1.6 remains
incomplete and T2.6's time-to-refusal half waits.

Future T2.14 target names are `relation`, `borrow-program`, `bki-relation`.
There is no borrow fuzz CLI today. Sprint 1 sets numeric resource/effort budgets
from post-performance fixed-seed/control prices and explicit reviewer policy;
it does not wait for the future generator or qualify its throughput/detection.
The [calibration contract](calibration.md) names supported current selections
and precisely limits what they prove. This corrects the earlier draft's extra
requirement to measure future-mutant first detection before setting a budget.
FN1/T1.2 require numbers before T2.14; T2.14 later proves its command, independent
reference and applicable controls within those numbers. A miss fails that
qualification; changing the frozen number needs the existing FN1 decision row.

Future execution counts unique attempted inputs, classifies
admission/rejection/crash/hang/disagreement, pins seed/version/minimized findings
and records first detecting case/time for each settled test-only mutant. The
reviewed table must state an exact soak case/time termination rule before freeze.
Current fixed prices are calibration proxies, never a passed generated soak.

Relation controls are exclusive-write removal and, after T2.2, authority-liveness
conjunct removal against an independent bounded reference. Borrow-program
controls need production reachability and native oracle observability; C05 is
applicable only when its separate experiment establishes reachability. BKI
mutations start from an admitted descriptor and test a named structural gate
with source-deleted consumer and valid twin. FN7 producer-trusted conclusion
truth is outside the fact-free admission mutation guarantee. Any inapplicable
control requires reviewed evidence, never mere non-detection.

Oracle overhead pairs the same counted corpus/matrix population, verification,
GC/jobs/image/host policy and outcomes before/with oracle. Report aggregate
suite wall separately from summed test seconds and retain raw TRX identities.
The ORACLE owner supplies the three required detected controls, scratch/arena
region-end and moving-resize coverage, and actual overhead. Clean runs cannot
refute suspected soundness. All numerical ceilings are pending actual data and
review; proposed inapplicability below is not already reviewed.
