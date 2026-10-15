# PERF-PARALLEL-001 GT5: exact S3 code candidate

Measured 14 October 2026, 18:41–19:45 +04:00, before the owner merges PR #78, under decision GT5
(style of GT4). The candidate is `62af509a00640c31ef886a1a89ac2faf4c47b512`, tree
`8172f3fe7a0220f167a1534c07ff3e044e1cd290`. Measurement worktree: `F:/Buk-worktrees/perf-s5-gate`,
detached at the candidate and clean. No tracked compiler, test, tool, golden or ledger was edited.

- Timing cells use N=5; M1 uses three deterministic runs.
- The 50-cycle retained-API probe supplies the separate heap criterion (R125). It is never a
  timing-gate substitute.
- Gate rows run at the default job count. CLI and host default to the logical CPU count, 16 here,
  with `BUK_JOBS` absent.
- The jobs = 8 rows are informative. They serve spec T5.2/T5.3/T5.5, where "8 cores" means
  jobs 8 (plan §10.6; kept by S5-R120).
- The jobs = 1 rows are informative and show the parallel share.
- Each informative row sets `BUK_JOBS` for its own step only.

## Evidence and environment

Raw directory: `F:/Buk/.buk/orchestration/2026-10-12/perf-s5/gate-s5/`.

- Scripts: `common.ps1`, `s5-gate.ps1`, `run-all.ps1`, `extract.py`, `summarize.py`,
  `s3-evidence.py`, `make-table.py`, `heap-prepare.ps1`, `heap-run.ps1` and `heap-probe/Probe.fs`.
- `candidate.json` names the candidate, receipt and TRX; it lists no approved resident processes.
- Logs: `M0.log`, `M1.log`, `M2.log`, `M2J8.log`, `M2J1.log`, `M3.log`, `M3J1.log`, `M4.log`,
  `M5.log`, `heap-prepare.log`, `heap.log`, `extract.log` and `run-all.log`.
- Every phase has `s5/run-<phase>.json`, holding before/after environment snapshots and step walls.
- Per-run summaries are `s5/summary-<run>.json`. They recompute every median and range from the
  valid samples and assert them against the harness cells.

S3 evidence:

- Receipt: `F:/Buk-worktrees/perf-parallel-001/.buk/receipts/stdlib-core/2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20-1f7501e462f7a6c106dc676193f48a02f390239403c68e4ab6758350214da03d.json`.
- Exact S3 TRX: `F:/Buk-worktrees/perf-parallel-001/.buk/test-results/891b8cacf15044f48400effc3f7479bd/k3nig_NULLPTRXDE_2026-10-14_18_18_54_net10.0.trx`.
- The receipt result is passed, its tree equals the candidate, and all 10 steps passed.
- The TRX counts 11,474/11,474 tests passed, with 0 failed and 0 skipped.
- `s5/s3-evidence.json` preserves the 639 selected comparator, parity, host, retention and
  partition outcomes, all passed. They include NativePartitionTests 37, LibraryCompilationMemoTests
  12, CompileHostTests 20, the IncrementalCorpusParity01–10 shards, BodyReuse*, MirRenumbering*
  and the PerfParity goldens.
- The full suite was not rerun for GT5.

Compiler image:

- The gate's M0 image is
  `.buk/compiler/bca52fedb20d3307e8ff6baa31db63b8dfb5aee54130258c7d3a2cda3baa02ef-004eac6daf034cccb19bac452a1ea851`.
- It is byte-identical to the S3 build's image `00da55b8…`, as S5-R135 requires: all 27 dll/exe
  files are equal, and 37 of 38 files overall. Only `ready-to-run.json` differs; it records
  worktree-local paths and policy facts. Evidence: `s5/image-hash-check.json`.

Machine and quiet-machine conditions:

- AMD Ryzen 7 9800X3D, 8 cores/16 threads; Windows 11 Pro build 26200; 61.7 GiB physical RAM;
  .NET SDK 10.0.303.
- No processor-count cap and no heavy wrapper were used.
- The coordinator confirmed the window was quiet: no other session's dotnet, MSBuild, testhost,
  bukc or LLVM process, and the owner held heavy work.
- Before each step, a fresh CPU reading had to be below 10%. One retry happened, before the M0
  build (first reading 16%).
- Each step also required a free S3 slot and no Buk build, test or host process. No approved
  resident processes were needed.
- Free commit stayed between 37.43 and 38.12 GiB, at least 16 GiB throughout. Free physical memory
  stayed between 37.89 and 38.63 GiB. Defender real-time protection was off.
- No forbidden DOTNET, COMPlus, BUK_VERIFY, BUK_HOST or BUK_JOBS setting was inherited.
- M1 cache and key directories, and every scale and probe store, were private.
- `MSBUILDDISABLENODEREUSE=1` was set for builds.

**Environment deviations:**

1. **NuGet audit disabled for the build steps only (S5-R135).** The first M0 attempt failed at
   restore: NuGetAudit treated NU1902/NU1903 as errors on
   `Microsoft.NETCore.App.Runtime` 10.0.11 win-x64 and linux-x64. The advisories are
   GHSA-3rxq-g8rj-r2cf, GHSA-4mpw-cpwj-hxxj, GHSA-87vj-4hqv-22p9, GHSA-mc4q-93x5-f6hj and
   GHSA-wxxw-5cvc-53j7. The S3 receipt's restore ran before these advisories were published, or
   used cached audit data. Per S5-R135, `NuGetAudit=false` was set only for M0's
   `build`/`build -UserCompiler` and for the probe compile, never for a measured command. It is a
   restore-time package-advisory check. It changes no compiled output (image hashes equal S3) and
   no Buk verifier. The failed attempt is preserved as `M0-failed-1.log`,
   `s5/run-M0-failed-1.json` and `run-all-failed-1.log`.
2. **Probe compile fix.** The first heap-prepare attempt failed to compile the ignored probe
   (`Probe.fs(77,73)` FS0001). `PackageCompilation.sessionFromSnapshot` now returns a `Result`,
   because it resolves the request's jobs. The scratch probe was changed to bind that result
   exactly as production `sessionFromLoaded` does. The route stayed the same: the host's default
   jobs and `ParentHasConsole=false`. The failed attempt is preserved as `s5/heap-failed-1/`,
   `heap-prepare-failed-1.log`, `s5/run-heap-prepare-failed-1.json` and `run-all-failed-2.log`.
   M0–M3J1 were not rerun.

## Commands and completed steps

Every command runs in the gate worktree through its own `pwsh ./tools/buk.ps1`, launched by
`run-all.ps1`. All exits were 0.

| Step | Command | Jobs | Wall seconds | Raw data |
| --- | --- | --- | ---: | --- |
| M0 build | `build` | default | 95.604 | `s5/run-M0.json` |
| M0 build -UserCompiler | `build -UserCompiler` | default | 19.361 | `s5/run-M0.json` |
| M1 grants | `grants` | default | 88.187 | `s5/run-M1.json` |
| M1 numeric-policy 1/2/3 | `numeric-policy -Strict -Output s5/np-<n>.json` | default | 21.438 / 21.297 / 21.927 | `s5/np-1..3.json` |
| M2 CLI one-shot | `scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust` | 16 | 618.265 | `s5/scale-cli/` |
| M2 CLI 50k jobs 8 | `scale -Workloads scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust` | 8 | 255.728 | `s5/scale-cli-j8/` |
| M2 CLI 50k jobs 1 | same | 1 | 337.742 | `s5/scale-cli-j1/` |
| M3 ViaHost | `scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust -ViaHost` | 16 | 188.516 | `s5/scale-host/` |
| M3 ViaHost 50k jobs 1 | `scale -Workloads scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust -ViaHost` | 1 | 143.394 | `s5/scale-host-j1/` |
| Heap grant / probe compile | `<image>/bukc.exe authority grant …` (BUK_HOST=0); `dotnet build heap-probe/Heap.fsproj` | — | 0.567 / 2.183 | `s5/run-heap-prepare.json` |
| Heap 50 cycles | `dotnet exec --depsfile <image>/bukc-host.deps.json --runtimeconfig <probe>/Buk.Tests.runtimeconfig.json <probe>/Buk.Tests.dll <heap root>` | 16 | 509.570 | `s5/heap/`, `s5/run-heap.json` |
| M5 pathology | `scale -Workloads pathology -Repeat 5` | 16 | 182.037 | `s5/pathology/` |
| M4 S3 TRX summary | `trx-summary -Trx <exact S3 TRX>` | — | 1.323 | `s5/trx-summary-s3.json` |

M1:

- All three runs give mirWork 5,344,379 and distinctMirWork 1,019,595.
- All three are compliant, with 0 violations.
- The wall median is 21.438 s [21.297–21.927].

## Gate table (plan §3 rows, spec acceptance, informative jobs rows)

Historical columns are copied from the tracked GT1–GT4 records. No historical image was rebuilt.
"Unavailable" means there is no like-for-like row, not zero. The table is generated by
`make-table.py` (`s5/gate-table.md`).

| Scenario | Baseline 8c1767cb | GT1 | GT2 | GT3 | GT4 | Sprint 5 target | Sprint 5 measured, jobs 16 (default) unless named (N=5, median [min–max]) | Verdict |
| --- | ---: | ---: | ---: | ---: | ---: | --- | --- | --- |
| CLI bsum unchanged | 0.85 | 0.702 | 0.707 | 0.599 | 0.677845 | none | 0.891031 s [0.861936–0.904234] | informative |
| Host bsum unchanged | unavailable | unavailable | 0.0587 | 0.058 | 0.125417 | ≤ 30 ms | 177.690 ms [175.336–195.273] | missed |
| CLI bsum private edit | 3.78 | 3.153 | 3.14 | 2.623 | 2.983654 | none | 3.104319 s [2.843752–3.136839] | informative |
| Host bsum private edit | unavailable | unavailable | 0.999 | 0.789 | 0.652246 | ≤ 0.3 s | 0.493775 s [0.481259–0.509159] | missed |
| CLI bsum first build prepared Std | unavailable | unavailable | 2.962 | 2.614 | 2.959479 | none | 2.851734 s [2.809850–2.982419] | informative |
| Host bsum first build memory | unavailable | unavailable | unavailable | 0.42 | 0.159480 | none (end state ≤ 1.0 s host) | 0.212977 s [0.208509–0.234728] (memory) | informative |
| CLI Kernel edit to bsum | 9.94 | 7.89 | 3.391 | 2.709 | 3.219595 | none | 2.766161 s [2.714021–2.863035] | informative |
| Host Kernel edit to bsum | unavailable | unavailable | 1.541 | 1.152 | 1.134317 | none (end state ≤ 1.5 s host) | 0.824326 s [0.815650–0.829874] | informative |
| CLI 50k private edit | 67.4 | 46.59 | 36.35 | 26.22 | 32.779582 | none | 19.586668 s [18.645348–19.826587] | informative |
| Host 50k private edit | unavailable | unavailable | 33.27 | 18.97 | 18.145204 | ≤ 1 s | 10.656619 s [10.459389–11.841491] | missed |
| CLI 50k cold (Std prepared) | 56.2 | 51.76 | 39.39 | 29.36 | 35.949802 | ≤ 8 s (aspiration 5 s) | 23.551074 s [22.797574–24.634448] | missed |
| Host 50k cold (may reuse warmed memory) | unavailable | unavailable | unavailable | unavailable | 0.755851 | none | 1.632736 s [1.494093–1.692930] | informative |
| CLI 50k edit allocation GB | 47 | 41.6 | 41.6 | 19 | 21.888740 | none (end state ≤ 10 GB) | 22.546495 GB [22.539837–22.633472] | informative |
| Host 50k edit allocation GB | unavailable | unavailable | unavailable | 18.3 | 12.755008 | none | 25.487580 GB [25.487556–25.487590] | informative |
| mirWork (Production, strict numeric policy) | 9,655,514 | 6,983,797 | 6,983,797 | 5,925,947 | 5,344,379 | exact 5,344,379 unless a ruling removes work (≤ 5.5M) | 5,344,379 ×3 | met (exact work) |
| S3 minutes (receipt interval) | 31.5 | unavailable | 11.1 | 12 | 21.428986 | ≤ 16 | 23.977762 min | missed |
| 50k 50-cycle compacted heap after cycle 10 | unavailable | unavailable | unavailable | unavailable | +32.044916% | ≤ 5% (R125) | +27.106105%; 653,411,504 → 830,525,912 bytes | missed |
| T5.2: 50k cold front end (parse..HIR verify), jobs 8 | unavailable | unavailable | unavailable | unavailable | unavailable | ≤ 1.5 s | 3.294950 s [3.270509–3.351007] (exclusive phase sum, indicative); jobs 16 (default) 3.108069 s [2.998533–3.467144] | missed |
| T5.3: 50k cold MIR, jobs 8 | unavailable | unavailable | unavailable | unavailable | unavailable | ≤ 3.0 s | 9.628779 s [9.348814–9.696055] (exclusive phase sum, indicative); jobs 16 (default) 9.495212 s [8.887835–9.953330] | missed |
| T5.5: 50k cold LLVM, jobs 8 | unavailable | unavailable | unavailable | unavailable | unavailable | ≤ 2.0 s | 5.125819 s [4.747113–5.180980] (exclusive phase sum, indicative); jobs 16 (default) 4.648601 s [4.165762–4.737630] | missed |
| T5.5: host 50k one-body edit re-emits partitions | unavailable | unavailable | unavailable | unavailable | whole module | ≤ 2 | partition-store-published 1 in every sample; partition-store-current 128 | met |

| Informative jobs row | jobs 16 (default) | jobs = 1 | Parallel share (1 − default/jobs1) |
| --- | --- | --- | ---: |
| CLI 50k cold | 23.551074 s [22.797574–24.634448] | 37.595470 s [37.005825–37.730294] | 37.4% |
| CLI 50k private edit | 19.586668 s [18.645348–19.826587] | 22.174367 s [22.031572–22.527177] | 11.7% |
| Host 50k cold | 1.632736 s [1.494093–1.692930] | 1.566406 s [1.562202–1.627021] | −4.2% |
| Host 50k private edit | 10.656619 s [10.459389–11.841491] | 10.217609 s [10.194354–10.456984] | −4.3% |

Route oracles:

- Sample counts, all valid and none invalid: M2 105, M2J8 20, M2J1 20, M3 70, M3J1 20.
- Discarded warm-ups: 14 for M3 and 4 for M3J1.
- Serving host PID: one per host run (31064 for M3, 33864 for M3J1). Each run stopped its own host.
- Bind/replay counts: host 50k edits bind 1 and replay 4,215 in every sample at both jobs 16 and
  jobs 1 (INT-3 holds). CLI 50k edits bind 0 bodies, because they reuse nothing across processes.
  Host bsum edits bind 45.
- Dispatch-decision counters: `functions-verified-speculative`,
  `functions-materialized-speculative` and `contracts-precomputed` are 0 in every jobs = 1 sample
  and non-zero at jobs 16 and 8. This proves the jobs setting reached the compiler.
- Partitions: the host and CLI 50k edits publish exactly 1 partition object
  (`partition-store-published` = 1) against 128 current ones. Cold builds publish 151.
- Phase-group rows are sums of exclusive spans. They are indicative (`phaseSplitExact=false`),
  not an exact partition of the wall time.

## Attribution of missed rows (§5.9)

Each miss below is attributed from `phaseMediansExclusiveMs` in `s5/summary-*.json`. No budget was
raised and no target changed.

**Host 50k private edit: 10.657 s against ≤ 1 s.** GT4 was 18.145 s.
- `llvm-emit` fell from 9,313 to 833 ms, because a one-partition re-emit replaced the whole module.
- The remainder is front end plus MIR:
  - MIR group 5.60 s, including `sf-mir-instantiate` 2,985 ms and `sf-mir-lower` 2,062 ms
    (GT4 1,413 ms);
  - front group 2.35 s, including `sf-bind` 1,261 ms, `sf-hir-lower` 603 ms (GT4 184 ms) and
    `sf-hir-verify` 436 ms.
- Jobs 1 gives 10.218 s. Parallel dispatch buys nothing on the retained edit: one body binds, and
  the remaining whole-program MIR/HIR work is serial or conservative.
- Owners are the T5.8 carries: per-body HIR (REPAIR), fine lookup validity (REPAIR), content-keyed
  substitution and per-instance transform products (NEW), and stable MIR translation (NEW).

**Host bsum private edit: 0.494 s against ≤ 0.3 s.** It improved from 0.652 s.
- Front end 54 ms, MIR 99 ms, LLVM 76 ms and link 61 ms.
- All 45 bodies bind. Same owners: fine lookup answers / signature fan-out (REPAIR).

**Host bsum unchanged: 177.7 ms against ≤ 30 ms.** GT4 was 125.4 ms.
- This is a measured regression of +52 ms.
- `library-cache-hit` rose from 2 to 33 ms and `library-cache-key` from 0 to 11 ms.
- Per-request allocation rose from 44 to 171 MB on a no-op.
- This matches the pre-gate S5-R130 indication: the R79/R80 native-image gates run per library
  hit and per partition leaf. The owner is the PARTS store/memo and native-image observation
  owners (REPAIR plus an owner decision on gate granularity; [PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md)).

**CLI 50k cold: 23.551 s against ≤ 8 s.** GT4 was 35.950 s.
- MIR group 9.50 s, LLVM 4.65 s, front 3.11 s.
- Jobs 1 gives 37.595 s, so the parallel share is 37.4%.
- Owners are T5.3's remaining waves plus FINE.1 (NEW; [PERF-MIR-COLD-001](../../slices/PERF-MIR-COLD-001.md)), and parallel emission scaling (LLVM-F5, whole-program tables re-derived per partition).

**Spec T5.2/T5.3/T5.5 at jobs 8:** front 3.29 s against ≤ 1.5 s, MIR 9.63 s against ≤ 3 s, LLVM
5.13 s against ≤ 2 s. All three missed. Jobs 8 and jobs 16 differ little, so dispatch width is not
the bottleneck.
- Front end: `sf-bind` 2,186 ms, `sf-hir-verify` 710 ms, `sf-hir-lower` 324 ms
  ([PERF-FRONT-COLD-001](../../slices/PERF-FRONT-COLD-001.md)).
- MIR: [PERF-MIR-COLD-001](../../slices/PERF-MIR-COLD-001.md).
- LLVM: `llvm-emit` 5,126 ms over 151 partitions; LLVM-F5 re-derives whole-program tables per
  partition ([PERF-LLVM-COLD-001](../../slices/PERF-LLVM-COLD-001.md)).

**S3: 23.98 min against ≤ 16 min.** GT4 was 21.43 min.
- The tests step had 1,304.99 s wall and 14,932.40 test-seconds, an average concurrency of 11.44.
- The last four one-minute concurrency bins were 11.96, 11.98, 7.86 and 1.18, so the serial tail
  is gone. The cost is suite volume (11,474 tests).
- Owner: the S3 composition and test cost owners (REPAIR; [PERF-S3-WALL-001](../../slices/PERF-S3-WALL-001.md)).

**R125 heap: +27.11% against ≤ 5%.** Details are below; the owner is the LibraryCompilationMemo
physical-product retention REPAIR ([PERF-HOST-HEAP-001](../../slices/PERF-HOST-HEAP-001.md)).

**Informative regressions against GT4, recorded with no target:**

| Row | GT4 | GT5 | Main change |
| --- | ---: | ---: | --- |
| Host 50k cold | 0.756 s | 1.633 s | `executable-store-publish` 7 → 540 ms |
| Host bsum first build memory (Std prepared) | 0.159 s | 0.213 s (+34%; whole range above GT4) | `library-cache-hit` 1.9 → 33.0 ms, `library-cache-key` 0.2 → 10.9 ms, `executable-store-publish` 3.4 → 15.7 ms; allocation 16 → 145 MB |
| CLI bsum unchanged | 0.678 s | 0.891 s | `library-store-hit` 2 → 43 ms, `library-store-admit` 64 → 103 ms; allocation 170 → 336 MB |

Host 50k edit allocation rose from 12.76 to 25.49 GB. It is **unattributed** and is carried as investigation row
ALLOC.1 in [PERF-HOST-HEAP-001](../../slices/PERF-HOST-HEAP-001.md), not under the reuse gates.

Informative, small: CLI bsum private edit 2.984 → 3.104 s (+4%) and CLI 50k edit allocation
21.89 → 22.55 GB (+3%).

Owners of the three table rows are PARTS and the library store/receipt owners (REPAIR; [PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md), which
prices the per-leaf gates and the publication of all 151 leaves). The host 50k edit
`sf-hir-lower` excess (603 ms against GT4's 184 ms) belongs to [PERF-HIR-SPAN-OWNER-001](../../slices/PERF-HIR-SPAN-OWNER-001.md) (retained
HIR lowering refusals).

## M4: S3

- Receipt interval: `2026-10-14T14:16:56.6857397+00:00` → `2026-10-14T14:40:55.3514714+00:00`,
  1,438.665732 s (23.977762 min).
- Tests step: 1,304.988 s wall, 14,932.395 test-seconds.
- `s5/trx-summary-s3.json` keeps the concurrency series and the class distributions.

| Corpus mode | Count | Total seconds | Median seconds | P90 seconds |
| --- | ---: | ---: | ---: | ---: |
| check | 15 | 16.277 | 0.729961 | 1.980918 |
| fail | 2562 | 1088.200 | 0.388888 | 0.709038 |
| run | 2214 | 1927.061 | 0.716988 | 1.541153 |

## M5: pathology no-regression check

| Fixture | GT3 | GT4 | GT5 median [min–max] | Outcomes | Verdict vs GT4 |
| --- | ---: | --- | --- | --- | --- |
| repeat-4096 | 0.90 | 1.108625 | 1.108586 s [1.082189–1.128954] | ok ×5 | no regression |
| chained-8000 | 6.66 | 7.449487 | 7.225148 s [6.945051–7.261172] | ok ×5 | no regression |
| independent-8000 | 2.58 | 3.007407 | 3.042173 s [3.026407–3.079285] | ok ×5 | observed regression (+1.2%) |
| chained-generic-8000 | 46.09 (crash ×5) | 11.539247 | 22.849704 s [21.137397–23.166734] | crash ×5 | no successful runtime claim |

- repeat-4096 equals GT4, and chained-8000 is faster than GT4.
- independent-8000 is slower than GT4 by 35 ms (+1.2%), so the strict no-regression check is
  missed for that fixture. It is carried to [PERF-PATH-001](../../slices/PERF-PATH-001.md) (row M5.1).
- chained-generic-8000 fails, as it did in GT3 and GT4: the result is `CMP001` with
  `BND001 relation solving exceeds the admitted input/fact budget`, in all five runs. It now takes
  22.85 s to fail, against 11.54 s in GT4.
- That failure is not a runtime pass. Its owner is RELATION-BUDGET-CAPACITY-001. The slower failure
  is recorded and not attributed.

## R125: 50k, 50 edit/revert cycles, compacted managed heap

**Route.** The ignored friend executable is `Buk.Tests`, using the internal-access boundary only.
- It references the exact M0 image assemblies. Copied dll and libLLVM hashes are checked against
  the image.
- It calls `NativeBuild.buildWithSessionMeasured` with `Inspect=false` and `WorkMeasure.Measured`.
- It uses one new `LibraryMemo` (capacity 64) with `retainWorkspaces=4`, and one
  `build|<manifest>|baseline` workspace.
- The request takes the compile host's default jobs, 16 (`WorkerBudget.shared.Capacity`), and
  `ParentHasConsole=false`. It runs under server GC.
- Probe source SHA-256 `dd7dae11…`, binary `7f271293…`; metadata in `s5/heap/metadata.json`.
- The relocated graph has its own authority grant (`86542a6b…`).

**Fixture.** The standard generator ran with 50k lines, seed 1 and 50 private edit variants. Every
base source hash equals M3's base.

**Collection.** At the end of every cycle: LOH `CompactOnce`; `Collect(2, Forced, true, true)`;
`WaitForPendingFinalizers`; `Collect(2, Forced, true, true)`; `GetTotalMemory(false)`.

**Oracles.** All 50 rows are in `s5/heap/cycles.jsonl`.
- 50 distinct edit identities; one revert identity.
- Every edit compiles physically, binding 1 body and replaying 4,215.
- Every revert is a physical hit.
- Query entries are 19,060 for edits and 19,061 for reverts, with 0 stale, 0 dirty and 0 active
  observations.
- Each edit and revert executable runs, with the model-derived stdout and exit code checked.
- The median edit build takes 8,964 ms.

**Heap verdict: missed.** Cycle 10 holds 653,411,504 bytes and the maximum over cycles 11–50 is
830,525,912 bytes. Growth is +27.106105% against the ≤ 5% target (GT4: +32.044916%).
- Growth is steady, about 4.43 MB per cycle after cycle 10.
- The probe exits 1 because the criterion failed after all 50 cycles. That is a measured miss, not
  an aborted run; wall 509.57 s.
- Fixed query entries do not waive it.
- The owner stays the R125 REPAIR of LibraryCompilationMemo physical-product retention: FRONT5
  attributed 99.63% of the growth to physical object bytes, and the repair is open. No capacity,
  eviction, GC setting or workload was tuned.

## Spec acceptance

| # | Acceptance | Evidence | Verdict |
| --- | --- | --- | --- |
| 1 | 50k cold with prepared Std ≤ 8 s; 50k private edit (host) ≤ 1 s | 23.551 s; 10.657 s | missed |
| 2 | bsum private edit (host) ≤ 0.3 s; bsum unchanged (host) ≤ 30 ms | 0.494 s; 177.7 ms | missed |
| 3 | S3 ≤ 16 min | 23.978 min | missed |
| 4 | Parity matrix (jobs × fresh/incremental) green; corpus and native suites green | S3 11,474/11,474 including the parity, partition and incremental corpus classes; INT jobs 1/2/8 matrix (integration record) | met (S3 evidence) |
| 5 | Compile host retained heap ≤ 5% after cycle 10 | +27.106% | missed |

## Disposition

**Met:**
- mirWork is exact at 5,344,379 ×3.
- A one-body edit re-emits 1 partition (T5.5 ≤ 2).
- Parity and suites are green in the authentic S3.
- The image is byte-identical to the S3 build.

**Missed**, each carried under plan §5.9 to the owners named above:
- every Sprint 5 timing target: host 50k edit, host bsum edit and unchanged, CLI 50k cold, the spec
  phase rows and S3;
- the heap criterion;
- M5 independent-8000, by +1.2% (PERF-PATH-001).

**Improved against GT4 but still missing their targets:** host 50k edit (−41%), CLI 50k cold
(−34%), host bsum edit (−24%), CLI 50k edit (−40%), Kernel edit host (−27%).

**Measured regressions against GT4:** host bsum unchanged, host bsum first build memory, host 50k
cold, CLI bsum unchanged (all PERF-REUSE-GATES-001); host 50k edit allocation (unattributed,
PERF-HOST-HEAP-001 ALLOC.1); S3 wall (PERF-S3-WALL-001). Small and informative: CLI bsum private
edit +4%, CLI 50k edit allocation +3%.

No target or budget was raised, and no wrong-code acceptance is deferred. Every actual result and
failed attempt remains in the raw directory.
