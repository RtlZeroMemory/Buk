# PERF-REDUNDANT-001 member MEAS: completion matrix

Member MEAS of the Sprint 1 integration wave (T1.1, T1.14, T1.15). Branch
`slice/perf-redundant-001-meas`, base `5ee3fece`. Spec:
[PERF-REDUNDANT-001](../../../slices/PERF-REDUNDANT-001.md); binding rulings:
[plan §10.2](../../../compiler-performance-plan.md#102-sprint-1-perf-redundant-001).
Time numbers are indicative: six writers share one 8-core machine (ruling R4).

Dispositions: `open`, `implemented-unverified`, `done`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `out-of-scope(<reason>, <spec>)`.

## T1.1 Repair the measurement path and make attribution permanent

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 1.1 | bsum private edit `BytesHeading` "bytes" → "octet"; bsum and Weave public edit append `PerfPublicProbe` to Kernel `format.buk`; Rift keeps the `ReadUpTo` rename; consumer check only for the rename | done | `scale -Workloads scale,bsum,rift,weave -Sizes 1000 -Repeat 1 -SkipRust -OrdinaryBuilds` at T1.1a content (uncommitted, `.buk/scale/t11a-check`): all 26 samples valid, every runtime oracle passed (bsum/Rift/Weave cold, dependency-warm, unchanged, missing-output, private-edit, public-dependent, inspection). The harness's final identity recheck failed only because this matrix file was created during the run | Weave's private recipe anchor (`output.Write(" ")`) was also stale at the base; it now edits the `WriteFormat($" ")` separator |
| 1.2 | Generator: `try` on `List[i64].Create`, list `Step*` calls in `Run$t`, every `Run$t` in `Total`; self-test that the 1k program builds and exits 42 | implemented-unverified | same run: `buk-1000` cold/warm/missing-output exit 42 with the model's stdout, edit exit 1 with the edited model's stdout | self-test `Test-ScaleWorkloads` (harness-test -WithCompiler) still to run | self-test `Test-ScaleWorkloads` under `harness-test -WithCompiler` |
| 1.3a | `std` workload: bsum build, private Kernel `PlanPadding` edit, PRJ032 regrant (setup, timed separately), timed rebuild | implemented-unverified | code in compile-scale.ps1 (std program bsum-std, PlanPadding mirror edit + fixed comment; Grant-Program re-issue as setup; cache split asserts the Kernel-dependent misses); no real run yet | R11: bare `bukc authority grant` re-issue, no probe loop; fixed (not per-round) comment because every round has a private cache |
| 1.3b | `pathology` workload: `[42; 4096]` program and one function of N `let` statements (N a parameter, default 8,000), wall and outcome each, never failing the run | implemented-unverified | repeat-4096 + statements fixtures, Measure-Pathology (timeout, outcomes ok/compile-error/crash/timeout/wrong-exit), -PathologyStatements; no real run yet | R15 (two shapes chained/independent + growth exponents) NOT yet applied |
| 1.3c | `std` and `pathology` in both `Workloads` ValidateSets | implemented-unverified | both ValidateSets updated; -PathologyStatements in buk.ps1 and compile-scale.ps1 |  |
| 1.4 | `--report` sample gains absolute `jitCompiledMethods`, `jitMilliseconds`, `gcGen0/1/2Collections`, `gcPauseMilliseconds`; schema `buk.measure.v2`; both producers; scale prints them in `summary.txt` | done | `CompilerCliTests.measurement reports carry absolute JIT and GC process counters` passed (TRX .buk/test-results/51d97698â€¦, 319/319 of the focused filter) | compile-scale samples/cells/summary carry them; not yet seen in a real scale run |
| 1.5 | Numeric-policy `packages` rows per (package, target): `ownMirWork`, `replayedMirWork`, `charges`; `distinctMirWork`; schema bump; `-Check` accepts the new schema only | done | np-t11-1 (uncommitted T1.1 content): mirWork 9,655,514 (unchanged), distinctMirWork 1,582,076, Kernel own 271,672 charges 15 replayed 3,803,408 per target (both targets); Î£ rows = mirWork | WorkAttribution in CompilationHost; memo frames per (package,target); validator enforces partition; schema v3; harness-state reads v3 |
| 1.6 | `tools/perf/trx-summary.ps1` behind `buk.ps1 trx-summary`; output checked against `trx_analyze.py`/`trx_corpus.py` on the ERA1 S3 TRX | done | tools/perf/trx-summary.ps1 vs trx_analyze.py/trx_corpus.py on ERA1 S3 TRX 1fdd3184: tests 9130=9130, wall diff 8e-7 s, testSeconds equal, 30 concurrency buckets max diff 2.5e-7, 142 classes equal counts/seconds, corpus modes check/fail/run equal n/sum/median/p90/max | self-test in harness-test (not yet run to PASS) |
| 1.I | Invariant: Σ rows (own + replayed) = `mirWork`; `distinctMirWork` = Σ own; no compiler output changes | done | np-t11-1 Î£ = mirWork; mirWork unchanged vs np-base |  |
| 1.T1 | `NumericPolicyTests` table-sum test | done | NumericPolicyTests `package table sums to mirWork with own work counted once`, `rejects a package table that does not partition mirWork` (4 cases), `rejects the superseded v2 schema`: passed |  |
| 1.T2 | `CompilerCliTests` report-schema test for the counters | done | see 1.4 |  |
| 1.T3 | `harness-test -WithCompiler` self-tests for the recipes and workloads | open | harness-test failed once (fixed: $pathologySamples in self-test); rerun stopped at rotation |  |
| 1.A1 | `scale -Workloads bsum,std,scale,pathology -Sizes 50000 -Repeat 1` completes | open | | |
| 1.A2 | Numeric policy shows Kernel own 271,672 / charges 15 per target (543,344 / 30 summed) | open | | |

## T1.15 Content-keyed authority facts and one load per corpus case

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 15.1 | Authority-fact cache keyed by manifest hash + ordered (relative path, content hash), LRU 64, in `FfiBindgen.fs` | implemented-unverified | FfiBindgen.AuthorityFactCache(64) keyed by Manifest.Hash + PackageSources.identity; NOT built or tested |  |
| 15.2 | Corpus build reuses the grant's facts through a cache hit | open | | |
| 15.I | Authority decisions identical; a changed source changes the key | open | | |
| 15.T1 | Editing one Std source invalidates only that package's facts | implemented-unverified | FfiTests `authority facts are keyed by package content and an edit invalidates only its package` written, not built |  |
| 15.T2 | Corpus | open | | |
| 15.A | Corpus test-seconds fall ≥ 150 (parent vs task commit, indicative) | open | | |

## T1.14 Harness: one rebuild in S3, one compile per matrix case, linear gate scan

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 14.a0 | HS3 check: grants issued before `validate`'s rebuild are accepted by `validate` | open | | |
| 14.a | Documented S3 order `grants`, then `validate` in every listed document | open | | durations kept; the integration writer replaces them |
| 14.b | `bukc build --explain-borrow <file>`; matrix engine and `BorrowMatrixToolTests` use it; one compile per accepted case | open | | KILL if any explanation differs from `explain borrow` |
| 14.bI | Sample plan, cases, classification and verdicts identical (`BUK_BORROW_MATRIX_BASE`) | open | | |
| 14.c | `FactProducerGateTests` indexes function boundaries once per file; findings equal | open | | |
| 14.T | Matrix determinism Fact, runner self-test, `FactProducerGateTests` | open | | |
| 14.A | Sample shards' summed wall falls ≥ 25% (indicative) | open | | |

## Measurements

| Label | Commit | Command | Result |
| --- | --- | --- | --- |
| np-base | `5ee3fece` | `numeric-policy -Strict -Output .buk/perf/np-base-5ee3fece.json` | mirWork 9,655,514 (equals the baseline) |

## Failed hypotheses and decisions

- R11 (std regrant): re-issue via Grant-Program (bare `bukc authority grant`), no probe loop.
- R14 (T1.14b): JSON invocation record `buk.explain-invocation.v1`; `explain borrow` returns SVC007 for every lib-dependent accepted case; unowned by a slice spec, recorded as OOS-05/OOS-10 in roadmap/assessments/borrow-backlog-2026-09.md. The in-process front-end rerun of the explanation remains (Sprint 4 makes explain a query over build products).
