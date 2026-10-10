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
| 1.3a | `std` workload: bsum build, private Kernel `PlanPadding` edit, PRJ032 regrant (setup, timed separately), timed rebuild | open | | |
| 1.3b | `pathology` workload: `[42; 4096]` program and one function of N `let` statements (N a parameter, default 8,000), wall and outcome each, never failing the run | open | | |
| 1.3c | `std` and `pathology` in both `Workloads` ValidateSets | open | | |
| 1.4 | `--report` sample gains absolute `jitCompiledMethods`, `jitMilliseconds`, `gcGen0/1/2Collections`, `gcPauseMilliseconds`; schema `buk.measure.v2`; both producers; scale prints them in `summary.txt` | open | | ruling: absolute process values (supersedes "delta from process start") |
| 1.5 | Numeric-policy `packages` rows per (package, target): `ownMirWork`, `replayedMirWork`, `charges`; `distinctMirWork`; schema bump; `-Check` accepts the new schema only | open | | KILL if own/replayed is not exact from the memo's tagged capture |
| 1.6 | `tools/perf/trx-summary.ps1` behind `buk.ps1 trx-summary`; output checked against `trx_analyze.py`/`trx_corpus.py` on the ERA1 S3 TRX | open | | |
| 1.I | Invariant: Σ rows (own + replayed) = `mirWork`; `distinctMirWork` = Σ own; no compiler output changes | open | | |
| 1.T1 | `NumericPolicyTests` table-sum test | open | | |
| 1.T2 | `CompilerCliTests` report-schema test for the counters | open | | |
| 1.T3 | `harness-test -WithCompiler` self-tests for the recipes and workloads | open | | |
| 1.A1 | `scale -Workloads bsum,std,scale,pathology -Sizes 50000 -Repeat 1` completes | open | | |
| 1.A2 | Numeric policy shows Kernel own 271,672 / charges 15 per target (543,344 / 30 summed) | open | | |

## T1.15 Content-keyed authority facts and one load per corpus case

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 15.1 | Authority-fact cache keyed by manifest hash + ordered (relative path, content hash), LRU 64, in `FfiBindgen.fs` | open | | |
| 15.2 | Corpus build reuses the grant's facts through a cache hit | open | | |
| 15.I | Authority decisions identical; a changed source changes the key | open | | |
| 15.T1 | Editing one Std source invalidates only that package's facts | open | | |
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

(none yet)
