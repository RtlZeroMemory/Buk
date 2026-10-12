# PERF-IDENTITY-001 GT4: exact S3 code candidate

Measured 12 October 2026 before owner merge, under R108 and decision GT4. The candidate is `a0be1b5c01eb86037b26433b912cb4c9291f2c4c`, tree `98149b27125db985f8eab261abde1830f2fa5d46`, source checkpoint `22e0f2ce`. Measurement worktree: `F:/Buk-worktrees/perf-s4-gate`. No tracked compiler, test, tool, golden or ledger was edited. All timing cells use N=5; M1 uses three deterministic runs. The 50-cycle retained-API probe supplies the separate heap criterion, never a timing-gate substitute.

## Evidence and environment

The corrected authorized full pre-check passed 11,067/11,067; three independent final-r2 Tier C surfaces cleared. Receipt SHA-256 `d2cdc5cf2559c629208bb014ac86cea49172b8907d2206d199e838c626a50734`; final Tier C report SHA-256 `69b10587523320912569e4532013cd47497f7205dd2a21f28f1958074cc50765`. The separate Tier A review of these four records passed (`gate-records-r2.md`, clear, SHA-256 `5d617c2c1d51473cb63a23eb9d0a4134fe779984afdc04c400da346ac7698525`).

Raw directory: `F:/Buk/.buk/orchestration/2026-10-11/perf-s4/gate-s4/`. Scripts: `common.ps1`, `s4-gate.ps1`, `extract.py`, `summarize.py`, `s3-evidence.py`, `heap-prepare.ps1`, `heap-run.ps1`, `heap-probe/Probe.fs`, `make-gate.py`. Logs: `M0.log`–`M5.log`, `heap.log`; every completed phase has `s4/run-<phase>.json` with before/after snapshots.

S3 receipt: `F:/Buk-worktrees/perf-identity-001/.buk/receipts/stdlib-core/68061041ab6e18727e126da017aa6931d6c11c4a-aa4b0f30f52cd94d25cb9e7905b80438c3858ad791bfd0caf4eab2c88b63028b.json`. Exact S3 TRX: `F:/Buk-worktrees/perf-identity-001/.buk/test-results/381b320696a94bd4b1b5c71ae94b4b0c/k3nig_NULLPTRXDE_2026-10-12_17_04_54_net10.0.trx`. Receipt result is passed, all ten steps passed, and 11,067/11,067 tests passed with zero skips. `s4/s3-evidence.json` preserves the actual 74 selected comparator/parity/host/retention outcomes, all passed. The full suite was not rerun for GT4.

Machine: AMD Ryzen 7 9800X3D, 8 cores/16 threads, Windows 11 Pro build 26200, about 61.7 GiB physical RAM, SDK 10.0.303; current S3 linker LLD 21.1.8. No processor-count cap or heavy wrapper was used. All Buk writers/reviewers and S3 were retired; each measured step required a fresh CPU reading below 10%, free S3 slot, and no active Buk build/test/host. Forbidden inherited DOTNET/COMPlus/BUK_VERIFY/BUK_HOST settings were absent. M1 cache/key directories and all scale/probe stores were private. `MSBUILDDISABLENODEREUSE=1` was used for builds.

**Environment deviations:** free commit did not reach the requested 16 GiB. The unrelated resident dotnet/MSBuild PID 34000 (`Gakuten.proj`, started about 08:21 UTC) remained present. COORD-2 independently observed zero CPU delta over four seconds; each step repeated that idle check, preserving its delta. It was left untouched. This is measured evidence with disclosed resource/process deviations, not a fully strict environment. No desktop app, user real store or another project’s process was changed. Antivirus details, actual memory/CPU ranges and all process checks are preserved in the run JSONs; no causal timing inference is made from historical windows.

## Commands and completed steps

Every command runs in the named detached checkout through its own `pwsh ./tools/buk.ps1`. The ignored scripts use absolute paths and set the .NET working directory explicitly.

| Step | Command | Wall seconds | Result / raw data |
| --- | --- | ---: | --- |
| M0 build | `build` | 87.908488 | exit 0; `s4/run-M0.json`, `M0.log` |
| M0 build -UserCompiler | `build -UserCompiler` | 20.908027 | exit 0; `s4/run-M0.json`, `M0.log` |
| M1 grants | `grants` | 92.510439 | exit 0; `s4/run-M1.json`, `M1.log` |
| M1 numeric-policy 1 | `numeric-policy -Strict -Output s4/np-<n>.json` | 22.095315 | exit 0; `s4/run-M1.json`, `M1.log` |
| M1 numeric-policy 2 | `numeric-policy -Strict -Output s4/np-<n>.json` | 22.894925 | exit 0; `s4/run-M1.json`, `M1.log` |
| M1 numeric-policy 3 | `numeric-policy -Strict -Output s4/np-<n>.json` | 22.628203 | exit 0; `s4/run-M1.json`, `M1.log` |
| M2 CLI one-shot | `scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust` | 780.966296 | exit 0; `s4/run-M2.json`, `M2.log` |
| M3 ViaHost | `scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust -ViaHost` | 242.662201 | exit 0; `s4/run-M3.json`, `M3.log` |
| M4 S3 TRX summary | `trx-summary -Trx <exact S3 TRX>` | 1.099548 | exit 0; `s4/run-M4.json`, `M4.log` |
| M5 pathology | `scale -Workloads pathology -Repeat 5` | 128.462727 | exit 0; `s4/run-M5.json`, `M5.log` |

M0–M5 snapshots: CPU 1.0–9.0%; free commit 9.5960–11.3610 GiB, free physical memory 16.6371–18.3978 GiB. After-step CPU readings are not pre-step quiet claims. M1 walls have median 22.628203 s [22.095315–22.894925]. All three numeric-policy reports are compliant with zero violations and distinctMirWork 1,019,595. `s4/np-1.json`–`np-3.json` preserve every per-package own/replayed/charge row.

## Full scenario comparison

Historical columns come from the tracked GT1/GT2/GT3 assessments and Sprint 3’s preserved gate record; `sol/historical-gate-rows.json` is only a cross-check. No historical image was rebuilt. Timing units are seconds, allocation is decimal GB, S3 is minutes. “Unavailable” in the historical columns means no like-for-like row, not zero. Current timings are N=5 medians with min–max ranges. Displayed allocation medians/ranges retain all-sample arithmetic telemetry; the host allocation anomaly and qualification limit are disclosed below.

| Scenario | Baseline 8c1767cb | GT1 | GT2 | GT3 | Sprint 4 target | Sprint 4 measured | Verdict |
| --- | ---: | ---: | ---: | ---: | --- | --- | --- |
| CLI bsum unchanged | 0.85 | 0.702 | 0.707 | 0.599 | none | 0.677845 s [0.658120–0.707569] | informative |
| CLI bsum private edit | 3.78 | 3.153 | 3.14 | 2.623 | none | 2.983654 s [2.925749–3.066308] | informative |
| CLI bsum first build prepared Std | unavailable | unavailable | 2.962 | 2.614 | none | 2.959479 s [2.944952–3.085906] | informative |
| CLI Kernel edit to bsum | 9.94 | 7.89 | 3.391 | 2.709 | none | 3.219595 s [3.182225–3.306389] | informative |
| CLI 50k private edit | 67.4 | 46.59 | 36.35 | 26.22 | none | 32.779582 s [31.875746–32.847685] | informative |
| CLI 50k cold | 56.2 | 51.76 | 39.39 | 29.36 | none | 35.949802 s [34.177899–37.670960] | informative |
| Host bsum unchanged | unavailable | unavailable | 0.0587 | 0.058 | none | 0.125417 s [0.114136–0.132276] | informative |
| Host bsum private edit | unavailable | unavailable | 0.999 | 0.789 | ≤ 0.5 s | 0.652246 s [0.607380–0.696772] | missed |
| Host bsum first build memory | unavailable | unavailable | unavailable | 0.42 | none | 0.159480 s [0.153148–0.184677] (memory) | informative |
| Host Kernel edit to bsum | unavailable | unavailable | 1.541 | 1.152 | none | 1.134317 s [1.091712–1.174578] | informative |
| Host 50k private edit | unavailable | unavailable | 33.27 | 18.97 | ≤ 4 s (R9) | 18.145204 s [17.944817–18.518374] | missed |
| CLI 50k edit allocation GB | 47 | 41.6 | 41.6 | 19 | none | 21.888740 GB [21.887400–21.890370] | informative |
| Host 50k edit allocation GB | unavailable | unavailable | unavailable | 18.3 | none | 12.755008 GB [12.755001–40.801700] | informative |
| mirWork | 9,655,514 | 6,983,797 | 6,983,797 | 5,925,947 | ≤ 5,500,000 (GT3 carry) | 5,344,379 ×3 | met (exact work) |
| S3 minutes | 31.5 | unavailable | 11.1 | 12 | none | 21.428986 min | informative |
| 50k 50cycle compacted heap | unavailable | unavailable | unavailable | unavailable | ≤ 5% after cycle 10 | +32.044916% after cycle 10; 346,345,760 → 457,331,968 bytes | missed |
| Comparator | unavailable | unavailable | unavailable | unavailable | all pinned programs/scripts pass | passes: exact S3 comparator/ordinary+aggregate/50k pins and negative oracle tests | met (S3 evidence) |
| Decided outputs | unavailable | unavailable | unavailable | unavailable | approved one-time changes only | only the approved set; 45 corpus +48 matrix DS1 differences, no phase-2/package differences | met (reviewed output evidence) |

Prepared-Std first build differs from the historical bsum cold builds with Std from source (baseline 10.17 s; GT1 8.11 s). The host prepared row, and host cold/dependency-warm rows below, may reuse warmed memory products under the existing routePolicy; they establish no fresh CLI cold speed. GT1 has no S3 receipt: its 14.9-minute quiet test step cannot fill the end-to-end S3 cell. GT2 host timing rows were measured after Sprint 3 on Sprint 2’s compiler (`efbff990`, docs-only delta), with the landed T3.16 route; historical host allocation is not supplied as a like-for-like GT2 cell in the tracked comparison. Each historical window retains its own environment and route limits.

## Routes, all timing cells and runtime counters

M2 has 105 valid timed samples, zero invalid timings; M3 has 70 valid timed samples, zero invalid timings, and 14 discarded warm-up samples. Timing validity does not qualify every allocation metric. Every host sample is served by PID 48636; the run stopped its host. Own-package private/public and 50k edits have pairwise distinct identities, compile their own product and have zero root executable-product memory/store hits. Kernel `std-private-edit` samples rebuild the dependency and permit root-product early cutoff: every `std-candidate-std-private-edit-r1` through `r5` in `scale-cli/results.json` has `executable-store-hit.calls=1`, while all five corresponding `scale-host/results.json` samples have `executable-cache-hit.calls=1`. All ten have `library-store-miss.calls=1` and `llvm-emit.calls=1`; all five host rows bind 279/lower 287/verify 294 (43 transient). All ten also record counter `link-store-miss=1` and `link-execute.calls=1`: Kernel compiles, the root executable product is reused from store (CLI) or memory (host), and the final executable is relinked. These are the permitted dependency-edit facts in `Assert-ScenarioWork`, not own-package root recompilation. Host 50k edits bind 1/replay 4,215, lower 1, verify 389 (388 transient); bsum edits bind 45, lower 82, verify 125 (72 transient), in every sample. `scale-*/results.json` retains input/authority/output hashes, invocations, correctness checks, serving PID, JIT/GC counters and phase records. Host process JIT/GC/peak gauges include accumulated host lifetime; they are not fresh-process per-row counters. `summary-scale-*.json` independently recomputes all-sample median/range arithmetic; numerical agreement does not qualify invalid allocation telemetry. Candidate-direct is a fresh direct `bukc-host` process, informative; it is separate from the retained host route.

| Program | Route | Scenario | Median [min–max] | Timing N | Allocated GB | Peak MB |
| --- | --- | --- | --- | ---: | ---: | ---: |
| bsum | CLI one-shot, BUK_HOST=0 | cold | 7.597348 s [7.259956–7.889649] | 5 | 3.278414 | 317.334 |
| bsum | CLI one-shot, BUK_HOST=0 | dependency-warm | 2.971102 s [2.944047–3.172403] | 5 | 1.097308 | 257.532 |
| bsum | CLI one-shot, BUK_HOST=0 | unchanged | 0.677845 s [0.658120–0.707569] | 5 | 0.169512 | 152.465 |
| bsum | CLI one-shot, BUK_HOST=0 | missing-output | 0.752219 s [0.742231–0.787079] | 5 | 0.170088 | 153.743 |
| bsum | CLI one-shot, BUK_HOST=0 | private-edit | 2.983654 s [2.925749–3.066308] | 5 | 1.097574 | 254.714 |
| bsum | CLI one-shot, BUK_HOST=0 | public-dependent | 7.446110 s [7.200094–7.579788] | 5 | 3.221113 | 312.230 |
| bsum | CLI one-shot, BUK_HOST=0 | inspection | 2.614607 s [2.499362–2.696846] | 5 | unavailable | unavailable |
| bsum | direct image (informative) | cold | 7.369131 s [7.251821–8.022259] | 5 | 3.278638 | 314.761 |
| bsum | direct image (informative) | dependency-warm | 3.011303 s [2.830338–3.078942] | 5 | 1.097442 | 255.406 |
| bsum | direct image (informative) | unchanged | 0.644787 s [0.631917–0.660948] | 5 | 0.169502 | 152.363 |
| bsum | direct image (informative) | missing-output | 0.736243 s [0.705905–0.750654] | 5 | 0.169893 | 153.670 |
| bsum | direct image (informative) | private-edit | 3.014066 s [2.960015–3.140925] | 5 | 1.097593 | 255.025 |
| bsum | direct image (informative) | public-dependent | 7.382879 s [7.216448–7.662114] | 5 | 3.221063 | 313.115 |
| bsum | direct image (informative) | inspection | 2.575410 s [2.469757–2.740191] | 5 | unavailable | unavailable |
| std | CLI one-shot, BUK_HOST=0 | cold | 7.517651 s [7.337134–7.591842] | 5 | 3.278457 | 315.425 |
| std | CLI one-shot, BUK_HOST=0 | std-private-edit | 3.219595 s [3.182225–3.306389] | 5 | 1.363632 | 266.998 |
| std | CLI one-shot, BUK_HOST=0 | prepared | 2.959479 s [2.944952–3.085906] | 5 | 1.097474 | 254.812 |
| buk-50000 | CLI one-shot, BUK_HOST=0 | cold | 35.949802 s [34.177899–37.670960] | 5 | 23.975853 | 1395.372 |
| buk-50000 | CLI one-shot, BUK_HOST=0 | warm | 1.240495 s [1.233555–1.308349] | 5 | 0.629699 | 307.732 |
| buk-50000 | CLI one-shot, BUK_HOST=0 | edit | 32.779582 s [31.875746–32.847685] | 5 | 21.888740 | 1286.005 |
| buk-50000 | CLI one-shot, BUK_HOST=0 | missing-output | 1.358503 s [1.313848–1.450831] | 5 | 0.630050 | 307.925 |
| bsum | retained host | cold | 0.249421 s [0.239466–0.263216] | 5 | 0.053163 | 2434.392 |
| bsum | retained host | dependency-warm | 0.202343 s [0.185542–0.206325] | 5 | 0.044690 | 2434.392 |
| bsum | retained host | unchanged | 0.125417 s [0.114136–0.132276] | 5 | 0.044220 | 2434.392 |
| bsum | retained host | missing-output | 0.202757 s [0.193621–0.229412] | 5 | 0.044594 | 2434.392 |
| bsum | retained host | private-edit | 0.652246 s [0.607380–0.696772] | 5 | 0.488956 | 2434.392 |
| bsum | retained host | public-dependent | 4.299122 s [4.211179–4.369322] | 5 | 3.079247 | 2434.392 |
| bsum | retained host | inspection | 0.400735 s [0.364324–0.419926] | 5 | unavailable | unavailable |
| std | retained host | cold | 0.208544 s [0.194131–0.226315] | 5 | 0.023842 | 2434.392 |
| std | retained host | std-private-edit | 1.134317 s [1.091712–1.174578] | 5 | 1.204169 | 2434.392 |
| std | retained host | prepared | 0.159480 s [0.153148–0.184677] | 5 | 0.015844 | 2434.392 |
| buk-50000 | retained host | cold | 0.755851 s [0.720006–0.777146] | 5 | 0.417152 | 2434.392 |
| buk-50000 | retained host | warm | 0.634217 s [0.611760–0.670463] | 5 | 0.401849 | 2434.392 |
| buk-50000 | retained host | edit | 18.145204 s [17.944817–18.518374] | 5 | 12.755008 | 2434.392 |
| buk-50000 | retained host | missing-output | 0.698003 s [0.657829–0.769025] | 5 | unavailable (invalid allocation metric; 4/5 nonnegative) | 2434.392 |

**Host allocation limitation:** `buk-50000-candidate-missing-output-r3` reports `gcAllocatedBytes=-27,644,485,232`, with valid timing 657.8288 ms, serving PID 48636 and successful generated-model native exit 42/stdout `98021`. Timing/output remain N=5; only 4/5 allocation values are nonnegative, so a reliable allocation aggregate for this cell is **unavailable**. Raw r1–r5 values are 402,218,504; 402,222,424; −27,644,485,232; 402,222,392; 402,223,256 bytes. Reproducible all-five arithmetic is median 402,222,392 bytes (0.402222392 GB, previously rounded 0.402222), min −27,644,485,232 and max 402,223,256 bytes; it is unqualified telemetry, not a valid allocation median. No sample is removed to compute a replacement median. A scan of M2/M3 top-level scalar metrics and M5 top-level metrics found no other negative value.

Host 50k **edit** allocation remains all-five arithmetic telemetry: median 12,755,007,912 bytes, range 12,755,001,352–40,801,700,136, including the positive r3 outlier. Those values and the comparison row remain informative, with allocation interpretation limited by the same run's anomaly; they do not establish an independently reliable allocation qualification. No causal relationship between the negative missing-output sample and positive edit outlier is established. All raw samples and the original summaries/write-up remain preserved. Timing, historical comparison, mirWork, M5 and heap targets/verdicts are unchanged.

## Attribution and missed timing rows (§5.9)

50k host private edit: `llvm-emit` 9,312.736 ms (about 51.3% of the 18,145.204 ms wall) alone exceeds 4 s. R9’s one-module constraint remains; PERF-PARALLEL-001 T5.4/T5.5 own partitioned emission and object reuse, with T5.7 pricing development codegen. The front end’s selected spans (`sf-parse`, `sf-bind`, HIR lower/verify) sum to 2,033.470 ms; the five selected MIR spans sum to 5,226.539 ms. `link-execute` is 68.059 ms. These medians describe attribution, not an exact wall partition (`phaseSplitExact=false`): spans may overlap and medians do not add to a median wall. The remaining query/replay, HIR, identity translation and instance/transform work is priced in T5.8; one body rebinds, while conservative complete-layer validity and unsliced later phases still cost whole-program work.

Bsum host private edit: 652.2457 ms [607.3798–696.7717] misses 500 ms by 152.2457 ms (N=5); the rounded table cell remains 0.652246 s. Selected medians: `llvm-emit` 134.158, instantiate 75.402, link 65.589, MIR lower 22.122, HIR verify 23.023, HIR lower 15.744, bind 16.537 and wire closure 20.207 ms. All 45 bodies bind and 82 functions lower; T5.8’s fine lookup/signature dependencies and stable MIR/range translation own that conservative reuse boundary. T5.4/T5.5/T5.7 own emission. No unmeasured saving, causal before/after ratio or exact unattributed partition is claimed. The targets remain 0.5 s and 4 s.

## M4: S3

Receipt interval: `2026-10-12T13:02:51.3809499+00:00` → `2026-10-12T13:24:17.1201017+00:00`, 1285.739152 s (21.428986 min). This excludes the separately timed pre-S3 grants and distinguishes the wrapper’s wall. There is no Sprint 4 S3 target. The tests step has 1145.978219 s wall, 11868.746403 test-seconds; effective average concurrency 10.357. Last four one-minute concurrency bins: 4.757, 4.000, 1.682, 0.100. `s4/trx-summary-s3.json` retains the complete concurrency tail and class/mode distributions.

| Corpus mode | Count | Mean seconds | Median seconds | P90 seconds |
| --- | ---: | ---: | ---: | ---: |
| check | 15 | 2.110044 | 0.657506 | 1.455842 |
| fail | 2562 | 0.300727 | 0.255633 | 0.613507 |
| run | 2214 | 0.897797 | 0.661833 | 1.492039 |

## M5: pathology no-regression check

All four fixtures ran at N=5. The three successful fixtures are slower than GT3 in this measured window; the no-regression check is **missed**, not relabeled as met. Historical windows are not interleaved with GT4; resource deviations and recorded toolchain differences prevent a causal attribution. Reprice at the existing PATH/front-end/HIR/MIR owners in PERF-PARALLEL-001 T5.8 and T5.2/T5.3 (codegen T5.7 as needed). No historical rebuild, source fix, weaker oracle or budget increase was performed.

| Fixture | GT1 | GT2 | GT3 | GT4 median [min–max], seconds | Outcomes | Verdict |
| --- | ---: | ---: | ---: | --- | --- | --- |
| repeat-4096 | 0.96 | 0.99 | 0.90 | 1.108625 s [1.059104–1.206421] | ok, ok, ok, ok, ok | observed regression |
| chained-8000 | 44.57 | 41.62 | 6.66 | 7.449487 s [7.250062–7.716377] | ok, ok, ok, ok, ok | observed regression |
| independent-8000 | 3.59 | 3.57 | 2.58 | 3.007407 s [2.967680–3.032897] | ok, ok, ok, ok, ok | observed regression |
| chained-generic-8000 | unavailable | unavailable | 46.09 (crash ×5) | 11.539247 s [11.352156–11.818095] | crash, crash, crash, crash, crash | known failure; no successful runtime claim |

The chained-generic sample is `CMP001` exit 2, with `BND001 relation solving exceeds the admitted input/fact budget`, in all five runs, matching GT3’s known failure class. Raw errors are in `s4/pathology/results.json` and its measurement reports; the owner is RELATION-BUDGET-CAPACITY-001. Faster failure time is not a compilation/runtime pass.

## T4.9: 50k, 50 edit/revert cycles, compacted managed heap

The ignored friend executable uses the existing `Buk.Tests` internal-access boundary only for measurement. It references exact M0 candidate assemblies and calls `NativeBuild.buildWithSessionMeasured` (`Inspect=false`, ordinary `WorkMeasure.Measured`) with one new `LibraryMemo` (default capacity 64), `retainWorkspaces=4`, and one `build|<manifest>|baseline` workspace for warm +100 requests. The standard generator materializes 50 private edit variants (50k requested lines, seed 1); every base source hash equals M3’s base. Each variant has its own model-derived stdout and exit; the edit and revert executables are run and checked. Stores/keys, graph authority, source/assembly/native/dependency-manifest/probe hashes and runtime configuration are preserved in `s4/heap/metadata.json`. Launch: `dotnet exec --depsfile <M0 image>/bukc-host.deps.json --runtimeconfig <probe>/Buk.Tests.runtimeconfig.json <probe>/Buk.Tests.dll <heap root>`, with the normal inherited PATH and server GC. This embeds the candidate’s production route; no compiler source is copied or reimplemented.

Collection at **every** cycle end: LOH `CompactOnce`; `GC.Collect(2, Forced, blocking=true, compacting=true)`; `WaitForPendingFinalizers`; the same forced compacting gen-2 collection again; `GetTotalMemory(false)`. The memo stays live throughout. All 50 JSONL rows preserve source identities, edit/revert physical-hit status, work/body/query/phase counters, GC counts, runtime/executable hashes and heap bytes. All 50 edits physically compile (zero executable hits), bind 1/replay 4,215; reverts use permitted physical hits and preserve one prior semantic backing. Query entries are 14,481 for edits and 14,482 for reverts, with zero stale/dirty entries and active observations. These counts do not establish the total-heap criterion.

**Heap verdict: missed.** Cycle 10 346,345,760 bytes; maximum cycles 11–50 457,331,968 bytes; growth +32.044916%, target ≤5%. `s4/heap/summary.json` and `cycles.jsonl` preserve the complete criterion; `make-gate.py` recomputes it and asserts all 50 identities and route counters. The four-body HostTests result remains separate and cannot fill this row.

The complete probe exits 1 because the growth criterion failed after all 50 cycles; it is a measured miss, not an infrastructure-aborted or unmeasured cell. Wall 839.022620 s. Before/after heap snapshots: CPU 2%/12%, free commit 10.1394/9.3018 GiB, free physical 17.9384/17.1921 GiB; the pre-step idle-resident check observed 0.015625 CPU seconds over four seconds. After-step CPU is not a quiet precondition.

Bounded owner inspection: LibraryMemo.Products is a separate SingleFlightLru of successful LibraryArtifact values whose PackageProduct contains Object:byte array. Capacity is the unchanged default 64; SingleFlightLru.publish evicts only above it. Warm telemetry records 9 library misses and 1 root miss, followed by 50 root misses and 50 revert memory hits. The private store holds 9 library, 51 executable and 51 link keys (`s4/heap/artifact-store-keys.json`, names/sizes/hashes); the root object is 2,750,223 bytes. `s4/heap/cache-attribution.json` records the facts. Sixty successful physical products fit below the table’s entry cap; the observed roughly one-object-per-cycle increase is consistent with bounded artifact-cache warming. The runtime Products table count is inferred from these complete events and the owning code, not directly exposed by this probe; heap categories were not profiled. Fixed query entries rule out an entry-count increase but do not prove the absence of every other retained reference. This is an attribution hypothesis, not an unbounded-leak finding or a waiver of the failed 5% criterion. No capacity, eviction, cache, GC or workload was tuned to make the row pass.

Scratch setup failures are preserved and excluded: two probe compile errors (test-only helper and function accessibility), wrong RID launch path, moved-graph grant refusal, omitted compiler dependency manifest (identity refused), and native lookup failures with reference-only host dependencies. Exact graph authority was reissued; the final launch supplies the unmodified candidate dependency manifest. `metadata-*-attempt*.json` and all failed logs/run JSONs are historical failed setup, including the explicitly invalid pre-validation metadata. They are not a passing route or measured cycle.

In particular, `metadata-path-attempt-invalid.json` contains an erroneous pre-validation hash-check claim and is **INVALID**, superseded by final `metadata.json` and actual final checks. Final probe source SHA-256 `9206a8c0c0b6774b7c6b4295e606d6bdbc1572e807dad218ba9924e9f2ef81e5`; binary SHA-256 `361dfdcc5b6e3c427cecd41e64272d42228a9ed1e6d62c07316b29e2e303af00`. Final metadata retains the exact graph authority, candidate assembly/native/dependency hashes and successful copied-assembly/native hash checks; no earlier setup claim substitutes for them.

## R125: priced retention repair assignment

R125 is a postqualification ruling under plan §5.9. This four-path records amendment assigns a priced task to existing [PERF-PARALLEL-001 T5.8](../../slices/PERF-PARALLEL-001.md#t58-priced-sprint-4-carries), at the LibraryCompilationMemo physical-product retention owner (T4.9 follow-up). It is a **REPAIR** of existing retention ownership/representation. The [tracked assignment in the Sprint 4 spec](../../slices/PERF-IDENTITY-001.md#r125-priced-retention-repair-assignment) carries the task within the authorized four-path scope; the later-slice spec is not amended here.

| Task field | Priced assignment |
| --- | --- |
| Observed price | +110,986,208 retained bytes after cycle 10: 346,345,760 → 457,331,968 (+32.044916%). Root object 2,750,223 bytes; queries fixed at 14,481/14,482. |
| Attribution limit | 60 successful physical products are inferred from complete telemetry and existing owner behavior below the unchanged 64-entry cap; neither a runtime table census nor profiled heap-category attribution was executed. Bounded warming is a hypothesis, not a leak finding or waiver. |
| Complete owning change | Attribute the retained bytes and repair their retention ownership/representation, preserving exact authority, admission, output, work/capacity, parent backing, cleanup and physical-hit policy. |
| Acceptance | Repeat the original 50k, 50 edit/revert cycle, forced-compaction ≤5% post-cycle-10 gate. Cover eviction beyond the existing capacity and cancellation/failure cleanup. |
| Fixed constraints | Default product capacity 64 and workspace capacity 4 remain unchanged; no smaller cap, cache disabling, source/workload/GC tuning, weaker oracle or budget increase. |

The code-candidate [coordinator-decisions snapshot](coordinator-decisions.md) covers R0–R124. R125 is recorded by GT4 and this four-path amendment; the snapshot does not include it. Timing/PATH repricing stays with T5.4/T5.5/T5.7/T5.8 (T5.2/T5.3 as appropriate). The second explain-borrow carry stays in [EXPLAIN-BORROW-QUERY-001](../../slices/EXPLAIN-BORROW-QUERY-001.md); R97 is complete and has no carry.

## Post-review fix (PR 77 review)

The independent PR 77 performance review (interleaved A/B, base `68061041` against code candidate `a0be1b5c`) showed that the one-shot CLI and pathology slowdowns were caused by the sprint, not only by the measurement window: the MIR query families (`Verified`, `MirLowered`, `Contracts`, cached phase-chain passes) were evaluated as executor queries, each with a SHA-256 input key, in request executors that retain nothing (one 50k edit: 10,446 family queries, zero hits). Fix commit `06577e78` keys and records family products only on a retained executor (`QueryExecutor.Retained`); a request executor computes them in place with identical work, and Production mirWork stays 5,344,379. The causal disclaimer of M5 above is superseded for these rows; the remaining one-shot overhead is priced in PERF-PARALLEL-001 T5.8.

Indicative A/B after the fix (same machine, interleaved, private stores; `scale` N=3 for bsum and 50k, N=2 for pathology; medians, base `a0be1b5c` → fix `06577e78`). These numbers are not a re-measured gate; the GT4 numbers above stay as measured on `a0be1b5c`, and M5 stays **missed** (the fixed pathology medians still exceed GT3).

| Row | `a0be1b5c` | Fix | Alloc GB |
| --- | ---: | ---: | --- |
| bsum private edit | 2.92 s | 2.72 s | 1.1 → 1.0 |
| 50k edit | 32.71 s | 31.39 s | 21.9 → 20.4 |
| 50k cold | 35.08 s | 33.80 s | 24.0 → 22.3 |
| 50k warm (store hit) | 1.21 s | 1.21 s | 0.6 → 0.6 |
| pathology repeat-4096 | 1.02 s | 0.95 s | — |
| pathology chained-8000 | 7.50 s | 7.07 s | — |
| pathology independent-8000 | 2.90 s | 2.79 s | — |
| family query records, 50k edit | 10,446 | 0 | — |

Raw output: `F:/Buk/.buk/orchestration/2026-10-11/perf-s4/pr77-fix-ab/` (`pr77-fix-ab`, `pr77-fix-ab-path`). Chained-generic-8000 still fails with the known BND001 capacity class on both compilers.

The fix `06577e78` was qualified by the focused set 2,697/2,697, corpus 4,819/4,819, numeric-policy 5,344,379 (0 violations), one full suite exactly as the pre-check runs it (`BUK_VERIFY=shadow-assert`, `test -Affected -AllowFullSuite`) 11,068/11,068 (TRX `k3nig_NULLPTRXDE_2026-10-12_20_58_28_net10.0.trx`), and an independent recheck (`pr77-perf-r2`, clear). S3 was not rerun: the S3 receipt covers code candidate `a0be1b5c`, not the merged tree. Known one-shot tradeoff: repair and explain candidates on a non-retained session no longer reuse MIR products across candidate requests (unpriced; this matches the binder's retained-only rule).

## Disposition

Comparator/output evidence and the carried mirWork target are met. Both host edit-time targets, the pathology no-regression check and the compacted heap criterion are missed. All misses are recorded under plan §5.9; no target or budget is raised and no wrong-code acceptance is deferred. Timing/PATH owners are the existing priced PERF-PARALLEL-001 tasks above. R125 assigns the measured retained-heap miss as the priced LibraryCompilationMemo physical-product retention REPAIR in T5.8 above (T4.9 follow-up). Query-entry stability alone is insufficient. Every actual result and failure remains available.

Pre-check, three final Tier C surfaces and exact S3 are complete on this candidate. PR77 remains an owner-merge candidate; the separate Tier A review of the four-doc gate records passed (`gate-records-r2.md`, clear). The implemented language ledger now records these completed executions and the GT4 misses; it is not promoted to validated. Owner merge and the priced later mechanisms remain open.
