# BORROW-BASELINE-001 gate table (T1.2, FN1)

This is the reviewed gate table that later sprints are judged against. Every number comes from the D window of
15 October 2026. Changing a number needs a decision-log row ([GATE-CEIL1](../../../development/decision-log.md)
names the rule; FN1 requires the row).

- **Candidate.** Commit `a38f31445`, tree `1aae454d`, base `92b77b247` (STD-REWRITE-PLAN-001), with
  BUILD-RUNTIME-PATCH-001 merged (BP-R11). User compiler `bukc` SHA-256 `9a6395c3…`, Production
  verification, default GC, BUK_JOBS default, no processor cap. Later commits on this branch change no compiler
  input; they add documents and census evidence only.
- **Method.** Every timed command ran once through
  `F:/Buk/.buk/orchestration/borrow-programme/tools/heavy-exclusive.ps1` (both machine-wide heavy slots, BP-R31)
  inside the coordinator's quiet window, with the other writers and reviewers paused. Each row reports N=5
  repetitions, all outcomes, median and min-max. Runner, scripts, derived numbers and quiet snapshots are in
  [evidence/int-b4-d](../borrow-baseline-integration-001/evidence/int-b4-d/). Raw artifacts are kept in the writer
  worktree and pinned by hash in `raw-manifest.json` (BP-R34).
- **Quiet premise.** Snapshots taken before, after each group and at the end show mean CPU noise of 5.6, 8.2, 2.1, 8.2, 7.9,
  3.7 and 10.6 % (10 s samples), and free commit of 35.6 GB at the start and 33.0 GB at the end. No dotnet, test-host,
  bukc-host, linker or MSBuild process was running at either end. The busy processes were the owner's desktop
  applications (Discord, the Brave browser) and the snapshot's own pwsh. The final snapshot's 10.6 % exceeds the
  inherited 10 % premise by 0.6 points, from browser activity after the last timed run; this is recorded, not waived.
  Machine: AMD Ryzen 7 9800X3D (16 logical), 62 GiB, Windows 11 Pro 10.0.26200.
- **Ceiling rule (BP-R10, GATE-CEIL1).** Time ceiling = max(N=5) x 1.5, rounded up to 100 ms. Memory ceiling = max
  compiler peak working set x 1.25, rounded up to 1 MiB. Exceptions (a) the C11 failure, (b) fuzz policy, (c) oracle pair.
  The rule column names the rule each row uses. A missing measurement is never zero; such a cell carries its
  reason instead.

## Gate rows

| Workload / target | Inputs and command | N and spread | Time ceiling | Memory ceiling | Soak cases | Soak time | Negative-control detection budget |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Loan count | `scale -Workloads borrow -LoanCounts @(8,32,64) -SummaryMembers @(2,8,32) -Repeat 5 -Seed 1 -SkipRust`; loans-live/-sequential/-disjoint at 8/32/64 | N5 each; medians 1214-1365 ms, all ok | per fixture, 1900-2700 ms (BP-R10; table below) | per fixture, 213-232 MiB (BP-R10) | n/a: R-FINITE | n/a: R-FINITE | the live-write SEM202 twin and the zero/sequential/disjoint cardinality controls in `Category=BorrowBaselineMeasurement` each fail on their single execution (1 run each) |
| Summary SCCs | same command; summary-ring/-chain at 2/8/32 | N5 each; medians 1228-1381 ms, all ok | per fixture, 1900-2400 ms (BP-R10) | per fixture, 214-238 MiB (BP-R10) | n/a: R-FINITE | n/a: R-FINITE | the self-cycle/DAG histogram and Verified-state pins in the same category fail on their single execution |
| Chained generics | `scale -Workloads pathology -PathologyGrowth -Repeat 5 -Seed 1 -SkipRust`; chained-generic 1k/2k/4k/8k | N5 each; 1k 2540 ms, 2k 4388 ms ok; 4k 6760 ms (6333-7179) and 8k 22843 ms (21996-22910) end in the C11 failure x5 | 1k 3900, 2k 6800 ms (BP-R10); 4k 10800, 8k 34400 ms time-to-failure (BP-R10(a)) | 1k 345, 2k 449 MiB (BP-R10); 4k 681, 8k 1594 MiB at failure (BP-R10(a)) | n/a: R-FINITE | n/a: R-FINITE | the same-count independent and chained controls (rows below) keep `ok`; the failure stays CMP001/BND001, thrown at the `Relations.solve` budget check (5/5 runs) |
| Large functions | same command; chained/independent at 1k/2k/4k/8k plus repeat-4096 | N5 each, all ok; chained-8000 7254 ms, independent-8000 3229 ms, repeat-4096 1256 ms | per fixture, 2000-11000 ms (BP-R10) | per fixture, 212-666 MiB (BP-R10) | n/a: R-FINITE | n/a: R-FINITE | each run's native exit 42 check (the scale runner's oracle) fails the sample on any other exit |
| bsum | `scale -Workloads @('bsum','rift') -Repeat 5 -Seed 1 -OrdinaryBuilds -SkipRust [-ViaHost]`; client one-shot, candidate-direct and warmed-host routes, every existing scenario | N5 per scenario and route, all ok | per scenario and route (BP-R10); client workflow 33200 ms, host workflow 8700 ms | per scenario and route (BP-R10); inspection: n/a R-INSPECT; host rows: host lifetime high water | n/a: R-WORKFLOW | n/a: R-WORKFLOW | the runner's existing cache/work/identity/runtime oracles (Assert-ScenarioWork, edit-repeat refusal, native output check) fail the run on their first violation |
| Rift | same command and routes | N5 per scenario and route, all ok | per scenario and route (BP-R10); client workflow 36300 ms, host workflow 8500 ms | per scenario and route (BP-R10); inspection: n/a R-INSPECT | n/a: R-WORKFLOW | n/a: R-WORKFLOW | same oracles as bsum |
| relation fuzz (T2.14) | calibration R1 (2,000 input identities, 4,000 solves; median 23.63 s, max 24.11 s) and R2 (C05 rows, max 0.08 s) | N5, all passed | 100 ms per unique input (BP-R10(b): 12.1 ms max calibrated price x 1.5, rounded up) | 1024 MiB per fuzz process (BP-R10(b) policy; R-NOPEAK) | 100,000 unique inputs (policy) | 30 min (policy: about 20 min at the calibrated price x 1.5) | exclusive-write mutant, and the authority-liveness mutant after T2.2: first detection within 10,000 inputs and 5 min (policy) |
| borrow-program fuzz (T2.14) | calibration P1 (200 frozen cases; median 22.34 s, max 23.02 s) and P2 (paired ordinary/oracle native controls; max 4.73 s and 7.14 s for two modes) | N5, all passed | 10800 ms per generated program, compile plus both native modes (BP-R10(b), BP-R78: P2's observed maximum for one program across both modes, 7.14 s, x 1.5) | 1024 MiB compiler peak per program (BP-R10(b) policy; observed small-program peaks 170-190 MiB, chained-8000 533 MiB) | 500 unique programs (policy, BP-R78: the 90-minute wall budget at the 10.8 s per-program ceiling, 500 x 10.8 s = 90 min) | 90 min (policy) | required exclusive-write mutant: first detection within 200 programs and at most 36 min (200 x 10.8 s); the C05 mutant on the same cap only if T1.8 reachability holds (policy, BP-R78) |
| bki-relation fuzz (T2.14) | calibration B1 (6 descriptor sets; max 0.05 s) and B2 (source-deleted consumer; median 4.07 s, max 5.01 s) | N5, all passed | 100 ms per mutated descriptor; 7600 ms per source-deleted consumer case (BP-R10(b)) | 1024 MiB per fuzz process (BP-R10(b) policy; R-NOPEAK) | 20,000 mutated descriptors plus 100 source-deleted consumer runs (policy) | 30 min (policy) | named structural mutant (BKI117/BKI201 class): first detection within 2,000 descriptors and 5 min (policy); FN7 producer-trusted truth is outside the guarantee |
| Memory-error oracle suite (T1.4) | `Category=Corpus`, 4,831 tests, oracle (harness route, `poison-quarantine-v1`) vs normal (private image, `none`), 5 ABBA pairs | overhead median +4.6 s (min -58.3, max +58.8); normal median 597.9 s, oracle median 601.3 s; 4831/4831 both sides in every pair | added suite wall 88200 ms (BP-R10(c): max pair overhead 58.8 s x 1.5) | n/a: R-ORACLE-MEM | n/a: R-ORACLE-SOAK | n/a: R-ORACLE-SOAK | the three T1.4 controls, each caught on its single execution: (i) H08 control image ordinary 42 / oracle 221; (ii) raw free-then-read; (iii) c1 scratch-escape read (the P2 rows above, passed 5/5) |

### Reasons for non-numeric cells

- **R-FINITE.** The borrow and pathology fixtures are deterministic finite compile fixtures, so there is no input space
  to soak. Determinism is shown by five identical outcomes per fixture.
- **R-WORKFLOW.** bsum and Rift are fixed workflows whose scenarios are enumerated, not sampled, so a soak has nothing
  to draw.
- **R-INSPECT.** The inspection scenario's compiler report carries no peak working set, so the memory cell is missing,
  not zero. The time ceiling still applies.
- **R-NOPEAK.** The calibration selections run inside the xUnit host, whose TRX records no compiler footprint. A
  fuzz memory ceiling therefore cannot come from a measured peak. It is policy under BP-R10(b), sized at about 5x the
  largest small-program compiler peak measured above. T2.14 qualifies it with its own observed peaks.
- **R-ORACLE-MEM.** The paired suite route records TRX intervals only. The oracle's quarantine never reuses memory by
  design, so its footprint is bounded by the total bytes allocated, not by the request. No per-run peak is observed,
  so this cell stays missing until a route records one.
- **R-ORACLE-SOAK.** The oracle is not a fuzz target. Its population is the counted corpus (4,831 tests, all passed on
  both sides in every pair). The borrow-matrix sample has no oracle-free route today: its artifact engines require a
  captured oracle completion, and the normal image fails 3 of 22 tests with tool-error. So the matrix sample has no
  separable overhead.
- **Pair noise.** The oracle overhead is smaller than the pair-to-pair noise. Normal-side intervals range from 557.0
  to 623.9 s, oracle-side intervals from 565.6 to 628.8 s, and two of five pairs have the oracle faster. The ceiling uses
  the largest observed overhead x 1.5 as BP-R10(c) prescribes; the median overhead (+4.6 s, 0.8 %) is the central
  estimate.
- **Fuzz policy (BP-R10(b)).** Case and time budgets come from the calibrated per-case prices x 1.5 headroom,
  rounded to round numbers. Each per-case ceiling prices one whole case as the target runs it: a borrow-program case
  is one program compiled and executed in both native modes, so its ceiling comes from P2's per-program maximum
  (BP-R78). The borrow-program soak keeps a 90-minute wall budget and takes its case count from that ceiling,
  because one program costs far more than one relation input or descriptor. Detection caps are about 10-20 % of the soak, except for the borrow-program target, whose cap is 200 of 500
  programs (40 %, BP-R78 above). Termination rule: the case budget is the
  number of completed, uniquely identified attempts the run must reach. The time budget is the wall-clock upper bound
  for reaching it. A crash, an unresolved disagreement with the reference, or reaching the time bound before the case
  count fails the soak. A detection budget caps both the first-detecting case's ordinal and its wall time. T2.14
  proves its command, its independent reference and each applicable mutant within these numbers.

## Fuzz target rows (BORROW-CORE-001 T2.14, BP-R72)

Sprint 2's FUZZ member wrote these rows (`roadmap/assessments/borrow-core-001/members/fuzz.md`);
the Sprint 2 integration applied them here and measured the detections on the integrated tree.
The budgets are the T2.14 rows above (BP-R10(b), BP-R78). Every command runs from the
candidate's worktree; a control builds a private image of the committed candidate plus its
tracked patch (`tests/fuzz/controls/`).

| Target | Soak command | Required controls (detection kind) | Oracles | Soak record | Detection on the integrated tree |
| --- | --- | --- | --- | --- | --- |
| relation fuzz | `pwsh ./tools/buk.ps1 fuzz -Target relation -Cases 100000 -Seconds 1800 -Seed 1` | `fuzz -Control relation-exclusive-write` (removes the `ExclusiveLoan` disjunct of the WriteAccess arm of `Relations.solve`; verdict); `fuzz -Control relation-authority-liveness` (removes the T2.2 authority-liveness conjunct; verdict) | verdicts against the independent `FuzzReference` on the modeled fragment (fuzz.md lists it); unmodeled fields get the weaker oracles: no exception or budget refusal, located point errors, two identical solves | `integration-evidence/fuzz/final/relation-20261017-152324.json`: 100,000 of 100,000 in 10.6 s, clean | exclusive-write case 456 (0.33 s), authority-liveness case 744 (0.45 s), each of 10,000 within 5 min, seed 1; each production replay clean |
| borrow-program fuzz | `pwsh ./tools/buk.ps1 fuzz -Target borrow-program -Cases 500 -Seconds 5400 -Seed 1` (`fuzz:<n>`: model rows with twins and notCovered family cases; 4 workers and 1, under `poison-quarantine-v1`) | `fuzz -Control borrow-program-exclusive-write` (the relation-exclusive-write patch; wrong-code). C05 mutant: inapplicable pending T1.8's C05 production-reachability verdict (census rows `claim/C05/pipeline-kill-at-write`, `claim/C05/pipeline-divergent-kill`) | model rows give the model verdict; family cases: no internal or unlocated error, a located diagnostic per rejection, an oracle-clean native 42 per acceptance; the two runs agree case by case | `integration-evidence/fuzz/final/borrow-program-20261017-152042.json`: 500 of 500 programs (1,257 records), clean; matrix exits 0 at 4 workers (396.6 s) and 1 (936.2 s) | program 112 of 200 (`m-fnexcl-generic-callable-match-after-library` accepted, exit 7), wrong-code; the run took 188.6 s (4 workers) and 432.0 s (1), within the 36 min cap; the production replay of all 200 programs is clean |
| bki-relation fuzz | `pwsh ./tools/buk.ps1 fuzz -Target bki-relation -Cases 20000 -Seconds 1800 -Seed 1` (with the genuine twin and the source-deleted consumer runs) | `fuzz -Control bki-relation-boundary-admission` (removes the `RelationDescriptor.create` admission behind BKI201; admitted-invalid). BKI117 is inapplicable to a fail-closed oracle | `decodeRelation` never throws; an admitted descriptor meets the independent invariants and round-trips; the genuine twin runs 42 and its violation is SEM202; a damaged `.bki` fails closed or admits an identical CodegenIdentity; FN7 producer-trusted truth is outside the guarantee | `integration-evidence/fuzz/final/bki-relation-20261017-152405.json`: 20,000 of 20,000 descriptors; genuine twin with 131 re-sealed variants admitted, 131 native and 131 oracle runs, 0 problems; clean | case 0 of 2,000 (admitted-invalid); the production replay is clean |
| runtime-oracle control (i) | none | `fuzz -Control h08-call-access -Cases 1` (removes the callable call's summary and mode application) | `RuntimeOracleTests` H08: the image exits 42 without the oracle and is caught with it; the production sibling rejects | none | detected |

The landing soak and control records are in `roadmap/assessments/borrow-core-001/integration-evidence/fuzz/final/`
(head `77cfc6e42`, tree `dff48441`, the Sprint 2 soak candidate; borrow-program in program units, FUZZ `db81e19b7`).
Sprint 2 landed at `6560eba58` after BP-R201, BP-R199/BP-R203 and documents; these records carry over (the reasons are in
`roadmap/assessments/borrow-core-001/integration-record.md`, "Final candidate evidence").
The earlier control records in `integration-evidence/fuzz/` are from head `cd0eea0a5`, tree `4601ba20`. FUZZ's L1-L3 coverage rows (`PriorBackedBy`,
`Reclaimed of TypeId`, the CRS1 Change-source `backed_by`) move to the Sprint 3/4 integration
(BP-R136). F7d stays "inapplicable pending T1.8's C05 production-reachability verdict" (BP-R72).

## C11: the ~92 s chained-generic claim (T1.6, M-F3)

**Refuted on this tree, and attributed.**
- **The outcome.** chained-generic-4000 and -8000 end in an internal BND001 failure (exit 2, CMP001), owned by T2.6:
  "relation solving exceeds the admitted input/fact budget", thrown at `Relations.solve`. The rest of this section
  calls it the C11 failure.
- **Untraced timing.** chained-generic-4000 reaches it in 6.76 s median (6.33-7.18 s, N=5, all five the same
  failure). chained-generic-8000 takes 22.84 s (22.00-22.91 s).
- **The historical figure.** PERF-VERIFY's 90.6 s was one indicative sample on a shared machine before the
  PERF-IDENTITY and PERF-PARALLEL sprints. No phase of today's failure path approaches it.
- **Attribution.** Three traced runs used `measure -Mode native -Trace` on the same source, with complete nettrace
  and Speedscope each time. The compiler wall was 6.64, 6.52 and 6.52 s.
  [attribute-trace.py](../borrow-baseline-integration-001/evidence/int-b4-d/attribute-trace.py) then measured on-CPU
  thread time:
  - 9.3-10.7 s of on-CPU time per run in total;
  - 66-74 % inclusive in MirBorrow boundary verification (`verifyBoundaryLoansObserved`, then
    `deriveBoundaryLoans`);
  - 27-32 % inclusive in BorrowSolve's relation-input and access collection;
  - 0 % in `Relations.solve`, which throws at its entry budget check;
  - 14-16 % in parallel codegen of the other partitions.

  The time to failure is the boundary-loan access collection for the 4,000-statement body. The failure itself
  (failing instead of compiling) remains T2.6's exceedance under BP-R10(a). Its time-to-failure ceiling is 10800 ms
  for 4k and 34400 ms for 8k.

T1.6 is complete. T2.6's time-to-failure half may start from these numbers.

## Detail tables

### Loan count and summary SCC fixtures

| Fixture | Outcomes (N=5) | Median ms | Min-max ms | Peak MiB median / max | Time ceiling ms | Memory ceiling MiB | Rule |
| --- | --- | --- | --- | --- | --- | --- | --- |
| loans-live-8 | ok x5 | 1228 | 1192-1745 | 170.9 / 171.4 | 2700 | 215 | BP-R10 |
| loans-live-32 | ok x5 | 1245 | 1212-1254 | 181.4 / 182.0 | 1900 | 228 | BP-R10 |
| loans-live-64 | ok x5 | 1352 | 1328-1424 | 183.8 / 184.2 | 2200 | 231 | BP-R10 |
| loans-sequential-8 | ok x5 | 1215 | 1189-1246 | 170.2 / 170.3 | 1900 | 213 | BP-R10 |
| loans-sequential-32 | ok x5 | 1236 | 1215-1280 | 175.9 / 177.2 | 2000 | 222 | BP-R10 |
| loans-sequential-64 | ok x5 | 1274 | 1265-1294 | 183.0 / 183.3 | 2000 | 230 | BP-R10 |
| loans-disjoint-8 | ok x5 | 1214 | 1202-1224 | 170.5 / 170.6 | 1900 | 214 | BP-R10 |
| loans-disjoint-32 | ok x5 | 1253 | 1240-1272 | 182.8 / 183.8 | 2000 | 230 | BP-R10 |
| loans-disjoint-64 | ok x5 | 1365 | 1326-1622 | 183.9 / 185.1 | 2500 | 232 | BP-R10 |
| summary-ring-2 | ok x5 | 1228 | 1216-1265 | 170.8 / 171.2 | 1900 | 214 | BP-R10 |
| summary-ring-8 | ok x5 | 1282 | 1262-1293 | 177.8 / 179.8 | 2000 | 225 | BP-R10 |
| summary-ring-32 | ok x5 | 1381 | 1361-1417 | 189.2 / 189.2 | 2200 | 237 | BP-R10 |
| summary-chain-2 | ok x5 | 1253 | 1215-1268 | 170.4 / 170.8 | 2000 | 214 | BP-R10 |
| summary-chain-8 | ok x5 | 1242 | 1228-1287 | 174.3 / 174.7 | 2000 | 219 | BP-R10 |
| summary-chain-32 | ok x5 | 1364 | 1335-1539 | 189.5 / 189.7 | 2400 | 238 | BP-R10 |

### Chained generics and large functions

| Fixture | Outcomes (N=5) | Median ms | Min-max ms | Peak MiB median / max | Time ceiling ms | Memory ceiling MiB | Rule |
| --- | --- | --- | --- | --- | --- | --- | --- |
| repeat-4096 | ok x5 | 1256 | 1231-1327 | 168.5 / 168.8 | 2000 | 212 | BP-R10 |
| chained-1000 | ok x5 | 1754 | 1732-1797 | 209.0 / 209.1 | 2700 | 262 | BP-R10 |
| chained-2000 | ok x5 | 2456 | 2434-2493 | 247.4 / 247.9 | 3800 | 310 | BP-R10 |
| chained-4000 | ok x5 | 3751 | 3694-3764 | 332.4 / 332.9 | 5700 | 417 | BP-R10 |
| chained-8000 | ok x5 | 7254 | 7181-7272 | 532.1 / 532.5 | 11000 | 666 | BP-R10 |
| independent-1000 | ok x5 | 1315 | 1298-1333 | 183.5 / 183.8 | 2000 | 230 | BP-R10 |
| independent-2000 | ok x5 | 1502 | 1498-1580 | 196.7 / 196.8 | 2400 | 246 | BP-R10 |
| independent-4000 | ok x5 | 1979 | 1946-2030 | 214.7 / 215.0 | 3100 | 269 | BP-R10 |
| independent-8000 | ok x5 | 3229 | 2989-3277 | 269.9 / 276.2 | 5000 | 346 | BP-R10 |
| chained-generic-1000 | ok x5 | 2540 | 2484-2557 | 273.9 / 275.4 | 3900 | 345 | BP-R10 |
| chained-generic-2000 | ok x5 | 4388 | 4196-4525 | 351.8 / 358.8 | 6800 | 449 | BP-R10 |
| chained-generic-4000 | crash x5 | 6760 | 6333-7179 | 540.6 / 544.3 | 10800 | 681 | BP-R10(a): time-to-failure ceiling; the C11 failure is a T2.6 exceedance |
| chained-generic-8000 | crash x5 | 22843 | 21996-22910 | 1258.1 / 1274.7 | 34400 | 1594 | BP-R10(a): time-to-failure ceiling; the C11 failure is a T2.6 exceedance |

Follow-up 2026-10-17 (BP-R204, BORROW-CORE-001 T2.6d and T2.7e): the same command on the landed `6560eba58`
(tree `2a4e09d1`), quiet window, N 5, no processor cap, against the ceilings above. All 13 fixtures are within their time
and memory ceilings on every run (T2.7e met). chained-generic-4000 and -8000 now end in the located `relation-points`
capacity refusal (exit 4, T2.6b) in 6904 ms (6690-6983, peak 550.1 MiB) and 22807 ms (22754-23324, peak 1304.4 MiB),
within 10800 and 34400 ms (T2.6d met). The ok fixtures stay within about 4% of the medians above. Results:
`roadmap/assessments/borrow-core-001/integration-evidence/pathology/results-6560eba58.json`, with its per-fixture table in
`pathology-timing.md` beside it.

### bsum and Rift, client one-shot route (and bsum candidate-direct)

| Fixture | Outcomes (N=5) | Median ms | Min-max ms | Peak MiB median / max | Time ceiling ms | Memory ceiling MiB | Rule |
| --- | --- | --- | --- | --- | --- | --- | --- |
| bsum/cold (bukc-candidate) | ok x5 | 6522 | 6279-6563 | 309.6 / 317.2 | 9900 | 397 | BP-R10 |
| bsum/dependency-warm (bukc-candidate) | ok x5 | 3143 | 3082-3163 | 263.6 / 263.9 | 4800 | 330 | BP-R10 |
| bsum/unchanged (bukc-candidate) | ok x5 | 1010 | 1007-1042 | 155.5 / 157.1 | 1600 | 197 | BP-R10 |
| bsum/missing-output (bukc-candidate) | ok x5 | 1110 | 1092-1148 | 156.5 / 156.6 | 1800 | 196 | BP-R10 |
| bsum/private-edit (bukc-candidate) | ok x5 | 3137 | 3101-3242 | 260.2 / 261.0 | 4900 | 327 | BP-R10 |
| bsum/public-dependent (bukc-candidate) | ok x5 | 6413 | 6337-6533 | 302.4 / 306.7 | 9900 | 384 | BP-R10 |
| bsum/inspection (bukc-candidate) | ok x5 | 2658 | 2619-2844 | missing / missing | 4300 | n/a (R-INSPECT) | BP-R10 |
| bsum/cold (bukc-candidate-direct) | ok x5 | 6487 | 6308-6587 | 317.2 / 320.2 | 9900 | 401 | BP-R10 |
| bsum/dependency-warm (bukc-candidate-direct) | ok x5 | 3133 | 3065-3244 | 263.0 / 263.7 | 4900 | 330 | BP-R10 |
| bsum/unchanged (bukc-candidate-direct) | ok x5 | 950 | 942-972 | 155.4 / 156.8 | 1500 | 197 | BP-R10 |
| bsum/missing-output (bukc-candidate-direct) | ok x5 | 1048 | 1038-1069 | 156.3 / 158.2 | 1700 | 198 | BP-R10 |
| bsum/private-edit (bukc-candidate-direct) | ok x5 | 3044 | 3027-3098 | 257.0 / 260.6 | 4700 | 326 | BP-R10 |
| bsum/public-dependent (bukc-candidate-direct) | ok x5 | 6318 | 6059-6453 | 303.0 / 318.0 | 9700 | 398 | BP-R10 |
| bsum/inspection (bukc-candidate-direct) | ok x5 | 2566 | 2536-2680 | missing / missing | 4100 | n/a (R-INSPECT) | BP-R10 |
| rift/cold (bukc-candidate) | ok x5 | 7970 | 7879-8238 | 334.3 / 336.2 | 12400 | 421 | BP-R10 |
| rift/dependency-warm (bukc-candidate) | ok x5 | 4467 | 4392-4659 | 272.4 / 276.8 | 7000 | 346 | BP-R10 |
| rift/unchanged (bukc-candidate) | ok x5 | 1011 | 1004-1024 | 155.8 / 156.0 | 1600 | 196 | BP-R10 |
| rift/missing-output (bukc-candidate) | ok x5 | 1110 | 1074-1124 | 156.9 / 157.1 | 1700 | 197 | BP-R10 |
| rift/private-edit (bukc-candidate) | ok x5 | 4436 | 4363-4541 | 274.9 / 276.1 | 6900 | 346 | BP-R10 |
| rift/public-dependent (bukc-candidate) | ok x5 | 5255 | 5113-5516 | 287.2 / 288.1 | 8300 | 361 | BP-R10 |
| rift/inspection (bukc-candidate) | ok x5 | 2538 | 2499-2579 | missing / missing | 3900 | n/a (R-INSPECT) | BP-R10 |

### bsum and Rift, warmed compile-host route

| Fixture | Outcomes (N=5) | Median ms | Min-max ms | Peak MiB median / max | Time ceiling ms | Memory ceiling MiB | Rule |
| --- | --- | --- | --- | --- | --- | --- | --- |
| bsum/cold (bukc-candidate) | ok x5 | 544 | 531-561 | 678.4 / 737.3 | 900 | 922 | BP-R10 |
| bsum/dependency-warm (bukc-candidate) | ok x5 | 371 | 351-414 | 678.4 / 737.3 | 700 | 922 | BP-R10 |
| bsum/unchanged (bukc-candidate) | ok x5 | 264 | 261-267 | 678.4 / 737.3 | 500 | 922 | BP-R10 |
| bsum/missing-output (bukc-candidate) | ok x5 | 354 | 349-404 | 678.4 / 737.3 | 700 | 922 | BP-R10 |
| bsum/private-edit (bukc-candidate) | ok x5 | 615 | 598-627 | 678.4 / 737.3 | 1000 | 922 | BP-R10 |
| bsum/public-dependent (bukc-candidate) | ok x5 | 3695 | 3634-3717 | 718.9 / 758.2 | 5600 | 948 | BP-R10 |
| bsum/inspection (bukc-candidate) | ok x5 | 376 | 360-395 | missing / missing | 600 | n/a (R-INSPECT) | BP-R10 |
| rift/cold (bukc-candidate) | ok x5 | 506 | 490-514 | 718.9 / 758.2 | 800 | 948 | BP-R10 |
| rift/dependency-warm (bukc-candidate) | ok x5 | 322 | 312-332 | 718.9 / 758.2 | 500 | 948 | BP-R10 |
| rift/unchanged (bukc-candidate) | ok x5 | 224 | 221-231 | 718.9 / 758.2 | 400 | 948 | BP-R10 |
| rift/missing-output (bukc-candidate) | ok x5 | 311 | 298-323 | 718.9 / 758.2 | 500 | 948 | BP-R10 |
| rift/private-edit (bukc-candidate) | ok x5 | 1903 | 1883-2104 | 718.9 / 758.2 | 3200 | 948 | BP-R10 |
| rift/public-dependent (bukc-candidate) | ok x5 | 2337 | 2262-2358 | 718.9 / 758.2 | 3600 | 948 | BP-R10 |
| rift/inspection (bukc-candidate) | ok x5 | 305 | 304-320 | missing / missing | 500 | n/a (R-INSPECT) | BP-R10 |

### Workflow totals (compiler wall plus visible setup, one interleaved round)

| Route | Program/compiler | N | Median ms | Min-max ms | Time ceiling ms | Rule |
| --- | --- | --- | --- | --- | --- | --- |
| client | bsum/candidate | 5 | 20896 | 20627-22075 | 33200 | BP-R10 |
| client | bsum/candidate-direct | 5 | 20610 | 20378-21574 | 32400 | BP-R10 |
| client | rift/candidate | 5 | 22500 | 21923-24137 | 36300 | BP-R10 |
| host | bsum/candidate | 5 | 5734 | 5641-5773 | 8700 | BP-R10 |
| host | rift/candidate | 5 | 5556 | 5488-5624 | 8500 | BP-R10 |

### Calibration selections (per-test TRX duration, N=5)

| Test | Outcomes | Median s | Min-max s | Time ceiling ms |
| --- | --- | --- | --- | --- |
| BorrowRelationNativeTests.source-free consumers loan every source of an any-source result | Passed x5 | 4.07 | 3.65-5.01 | 7600 |
| DenseParityTests.baseline seeded inputs cover every live field with semantic sensitivity | Passed x5 | 23.63 | 22.88-24.11 | 36200 |
| BorrowRelationTests.C05 raw dead alias authorizes write through today's contract gap(killAtWrite: False) | Passed x5 | 0.0 | 0.0-0.0 | 100 |
| RuntimeOracleTests.C33 read through escaped scratch claim authentic paired control | Passed x5 | 6.51 | 6.0-7.14 | 10800 |
| BorrowRelationTests.C05 raw dead alias authorizes write through today's contract gap(killAtWrite: True) | Passed x5 | 0.06 | 0.06-0.08 | 200 |
| ProjectionHostileTests.noncanonical any-source relation rows are refused at decode | Passed x5 | 0.03 | 0.03-0.05 | 100 |
| DenseParityTests.pinned borrow cases decide and charge as at the parent commit | Passed x5 | 22.34 | 22.06-23.02 | 34600 |
| RuntimeOracleTests.raw free then read authentic paired control | Passed x5 | 4.0 | 3.41-4.73 | 7100 |

### Oracle suite pairs (Category=Corpus, ABBA order, TRX host interval)

| Pair | Normal s | Oracle s | Overhead s | Normal / oracle summed test s | Counts normal / oracle |
| --- | --- | --- | --- | --- | --- |
| 1 | 598.2 | 628.8 | 30.6 | 5211.6 / 5432.7 | 4831/4831 / 4831/4831 |
| 2 | 623.9 | 565.6 | -58.3 | 5460.3 / 5092.6 | 4831/4831 / 4831/4831 |
| 3 | 596.7 | 601.3 | 4.6 | 5126.7 / 5236.1 | 4831/4831 / 4831/4831 |
| 4 | 597.9 | 592.8 | -5.1 | 5184.4 / 5107.1 | 4831/4831 / 4831/4831 |
| 5 | 557.0 | 615.8 | 58.8 | 4767.5 / 5365.7 | 4831/4831 / 4831/4831 |
