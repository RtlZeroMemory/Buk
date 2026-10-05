# Explicit development codegen pricing (2026-10-05)

The `development` profile uses no LLVM IR passes and machine optimization `none`.
The existing baseline remains no IR passes with machine optimization `default`,
and remains the default user profile. Exact policy admission, toolchain binding,
profile identity and cache isolation use their existing owners. The development
profile is retained as an explicit latency/artifact-size choice after this
bounded comparison; it does not establish the requested incremental-build gates.

The measured candidate is based on `6c99170d26d1d912c980756b3c8204d032550b6a`,
tree `af6fd6ea1eda65b7d39ec248f9580cb5b83458f0`, tracked-content digest
`e47f53647f1671173371d1d3872bb0fc3ca5a36b4b2a3d7777a8db9bb692160c`.
Preserved bukc.dll SHA-256 is
`b38106ab4aa17cae6eb23f436c8d65ea4abcdf090702235d0e7f4ce3e8d47cc5`.
The control is the preserved object-only Stage 1 compiler using baseline
codegen; the candidate also contains the lock-owner repair described below.
This is not a same-image isolation of one compiler setting. Both images,
inputs, reports and checks remain under
`.buk/perf/user-path-development/` and `.buk/perf/user-path-stage1/`.

Three interleaved rounds alternate compiler order on private cache/key roots.
The checkout was frozen throughout and no other heavy job ran. All 66 samples
and 30 setup records passed. Runtime/model checks execute outside the ordinary
build stopwatch. Every paired canonical BKI section matches; differing native
bytes are expected for distinct policies. Cross-profile speedup ratios are
excluded. These are policy prices, not a same-policy compiler speedup claim.

| Program / scenario | Baseline / development invocation (s) | Development managed allocation (GB) | Estimated managed live (MB) | Private memory (MB) | Peak working set (MB) | Library misses / hits | Root compilations | LLVM emissions | Borrow attempts at codegen ready |
| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: | ---: | ---: |
| bsum / cold | 7.464 / 6.150 | 2.283 | 15.3 | 121.3 | 245.9 | 9 / 0 | 1 | 10 | 344 |
| bsum / unchanged | 1.026 / 1.024 | 0.123 | 10.6 | 85.4 | 134.0 | 0 / 9 | 0 | 0 | 0 |
| bsum / missing output | 1.011 / 1.015 | 0.123 | 10.8 | 85.5 | 133.7 | 0 / 9 | 0 | 0 | 0 |
| bsum / private edit | 4.137 / 3.945 | 0.805 | 15.1 | 122.3 | 233.9 | 0 / 9 | 1 | 1 | 65 |
| bsum / public dependency change | 7.358 / 6.073 | 2.230 | 36.0 | 134.8 | 261.8 | 6 / 3 | 1 | 7 | 340 |
| buk-50000 / cold | 38.524 / 32.565 | 29.981 | 935.6 | 1087.3 | 1432.6 | 9 / 0 | 1 | 10 | 5640 |
| buk-50000 / unchanged | 1.556 / 1.525 | 0.475 | 25.0 | 154.1 | 247.2 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / missing output | 1.510 / 1.595 | 0.475 | 25.0 | 150.5 | 247.2 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / private edit | 35.517 / 29.611 | 28.553 | 1046.4 | 1173.7 | 1491.8 | 0 / 9 | 1 | 1 | 5361 |

Values are three-sample medians, decimal units. The generated fixture's edit is
private; bsum exercises the public dependent change. Counts describe package
compilations/emissions and aggregate borrow attempts, not stable affected-body
sets. Every ordinary build still launches one linker and rewrites outputs.
LLVM text renders are zero. Warm 50k allocation remains 475 MB; the 100 ms
unchanged, 1 s bsum edit, 2 s 50k edit and 10 s 50k cold gates remain unmet.

Cold bsum total native objects grow from 222,552 to 559,266 bytes and its
executable from 184,832 to 517,632 bytes. Cold 50k total objects grow from
2,448,839 to 4,262,601 bytes and its executable from 1,973,760 to 3,680,256 bytes.
The existing output/cleanup oracles and six-profile runtime matrix pass; these
short correctness programs do not establish throughput for generated programs.
The explicit profile can trade native size and runtime performance for build
latency. No default-profile change is authorized by this experiment.

Allocation counts managed compiler allocation and excludes LLVM/linker heaps.
Managed live is `GC.GetTotalMemory(false)` at completion, not full-GC survivors.
Private/peak memory includes the compiler's native allocations and excludes the
linker child. Terminating processes do not establish a retained memory plateau.
Required authority setup and first-use probes are preserved separately in raw
records; setup has no allocation/live telemetry. The forced dependency-warm
and facts-inspection scenarios are diagnostic comparisons, not the edit path.
Including required setup as a sum of child-process wall times, development
medians are 6.610 s for cold bsum, 6.468 s for its public change, and 33.217 s
for cold 50k. These sums exclude orchestration between commands. First-use
discovery probes remain in the raw setup records. The short runtime oracles
include child startup: medians span 46.526–54.742 ms per bsum three-case set
and 21.662–26.677 ms per generated single run, not workload throughput.

Qualification passed 254 focused tests, zero failures/skips, in 136 s at tree
`d4e5ac96767e2bd6e4bc88118baeab52d1983e2b`; TRX
`201d43654d044269b3134f7486da966e/k3nig_NULLPTRXDE_2026-10-05_11_02_18_net10.0.trx`.
Only PackageTests subsequently changed, strengthening changed-image concurrency
and equal-image timestamp coverage. Both isolated regressions passed at the
measured tree; TRX
`2cabce8f02544d09b57dacc36085689e/k3nig_NULLPTRXDE_2026-10-05_11_06_40_net10.0.trx`.
Harness self-tests passed, including cross-profile BKI negatives and mixed-case
profile normalization.

An ordinary concurrent-build regression exposed the Windows lock publication
owner: overwrite-move conflicts with readers; ReplaceFile alone can expose a
missing name and conflict with another replacement. The repaired Loader owner
holds a same-user, normalized-absolute-path named gate over both verification
and publication, permits immutable old-image readers, and skips equal-image
publication. Changed images flush and replace under that gate. The scope is
the normalized path in the named namespace, not physical alias resolution.
Tests cover held old readers, alternating changed publications, equal writes,
exact stale diagnostics and temporary cleanup. Four failed earlier hypotheses
are retained as failures, not qualification.

The Stage 1 object-only and explicit development portions are qualified within
this scope. Retained native builds, completed-link reuse, body queries, native
partitions, memory plateau, full unchanged corpus, final Tier C review and S3
remain open. PR 47 stays draft. CS-NATIVE1 is owner-ratified, but no partition
implementation or native-layout qualification is claimed here.
