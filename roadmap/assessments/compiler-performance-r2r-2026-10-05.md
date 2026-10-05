# ReadyToRun ordinary compiler pricing (2026-10-05)

The harness publishes a separate immutable ReadyToRun user compiler through
`build -UserCompiler` and selects it for compiler commands and CLI subprocess
tests. Plain compiler-development `build` and in-process tests remain IL. The
SDK owns crossgen; the harness admits and reuses its outputs. PR 47 stops at
this feature at the owner's request. Retained native hosting, completed-product
reuse, body queries and native partitions have not been started in this session.

Windows implementation and scoped qualification are complete. Linux execution
is blocked by the unavailable Docker Linux engine: two `linux-test` attempts
failed before container build, including after hidden Docker Desktop startup.
Both native x64 pack graphs are pinned, but locks/static checks do not qualify
Linux. This feature and COMPILE-SCALE-002 remain draft and unlanded; full corpus,
final Tier C attestation and S3 remain open.

## Publisher and cache contract

The publisher uses SDK noncomposite Crossgen2 with fixed 10.0.11 crossgen/runtime
packs, no custom arguments or PGO data, and committed Windows/Linux lock graphs.
Exact SDK selection is checked before emission. Reuse needs unchanged own IL
and an unchanged outgoing transitive catalog containing each reachable public
reference identity and implementation DLL hash. External DLLs, runtime/dependency
manifests, packs and admitted shared/project/publisher definitions form common
policy guards. This is deliberately conservative: dependent images can recross
even when their own IL did not change. There is no reflected semantic ABI clone.

One normalized-worktree, same-user named gate serializes publisher observation
and publication, including SDK intermediates. Exact complete output hashes/file
sets and clean parent paths authorize no-op admission. Reuse lists publish by
atomic replacement rather than writing through a linked leaf. Images remain
immutable and older images are not automatically deleted; disk retention awaits
an explicit lifetime/cleanup owner. Publication refuses changing build/fact inputs.

R2R retains IL module MVIDs and the authority identity. Physical compilation
keys additionally bind the actual eight compiler assemblies and FSharp.Core
image bytes. Missing/unlocated/unreadable images disable cross-process equality.
The focused regression proves distinct JIT/R2R cold cache admissions and later
R2R hits, identical native products and the runtime oracle. This feature provides
deployment and startup improvement, not a retained process or complete native AOT.

## Frozen ordinary build comparison

Measured source base `f85827f2ef5bef02e04ed05ccf95ddbd82ef360f`, tree
`7f96d546c750145b92a04fc601fa3727cf7fd8a6`, tracked digest
`f0266d4205a89f7c7ff7ce0c0c9c39729c6329910d262efe26e77d76887f8dc6`.
Both images came from the same fresh qualified build and use baseline native
codegen. Preserved JIT bukc.dll SHA-256 is
`e43afb2a1b48a549ee1be844b19d2276ec1cd55e7c85d4dc78f711ed31a698a9`;
R2R is `d01dc51f4aaac5503609eb838cd1359e555dda112a553094ae467fcb96775c0e`.
Full image inventories, qualification, source identity and the reproduction
scripts are in `.buk/perf/user-path-r2r/`.

Three interleaved rounds alternate compiler order on private cache/key roots.
All tracked files stayed frozen and no other heavy job ran. Ordinary
`build --report` wall time starts before the compiler child and ends after normal
output publication. It excludes compiler-image installation/admission, grant
setup, LLVM inspection and executable oracle runs. Raw results
`comparison/results.json` SHA-256:
`c8363cdcb477391a43d5acb8cecb7c260a44b8f4b756bb1b51baf8c94b0b66f3`.
All 66 samples (60 ordinary, six diagnostic inspection) and 30 setup records
passed. Checks include 330 paired native hashes, 4,410 canonical BKI sections,
6,342 before/after fixture hashes and 132 runtime/model oracles. Signed BKI
manifest authority/signature rows are excluded by the existing canonical oracle;
objects and executables retain strict byte equality under the same profile.

| Program / scenario | JIT / R2R invocation (s) | R2R allocation (GB) | Estimated managed live (MB) | Private memory (MB) | Peak working set (MB) | Library misses / hits | Root compilations | LLVM emissions | Borrow attempts at codegen ready |
| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: | ---: | ---: |
| bsum / cold | 7.272 / 5.564 | 2.324 | 26.3 | 147.2 | 251.4 | 9 / 0 | 1 | 10 | 344 |
| bsum / unchanged | 1.011 / 0.729 | 0.158 | 23.1 | 83.6 | 129.2 | 0 / 9 | 0 | 0 | 0 |
| bsum / missing output | 1.015 / 0.732 | 0.158 | 22.5 | 83.9 | 129.5 | 0 / 9 | 0 | 0 | 0 |
| bsum / private edit | 4.047 / 2.508 | 0.842 | 37.9 | 129.9 | 232.8 | 0 / 9 | 1 | 1 | 65 |
| bsum / public dependency change | 7.312 / 5.456 | 2.270 | 33.7 | 145.9 | 250.9 | 6 / 3 | 1 | 7 | 340 |
| buk-50000 / cold | 37.164 / 36.022 | 29.990 | 890.9 | 1047.8 | 1332.2 | 9 / 0 | 1 | 10 | 5640 |
| buk-50000 / unchanged | 1.508 / 1.220 | 0.503 | 21.6 | 134.8 | 217.4 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / missing output | 1.501 / 1.251 | 0.503 | 21.6 | 145.2 | 233.7 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / private edit | 34.336 / 33.030 | 28.594 | 946.0 | 1115.5 | 1384.2 | 0 / 9 | 1 | 1 | 5361 |

Values are three-sample medians in decimal units. The generated fixture has
49,641 lines and exercises a private edit; bsum supplies the public dependent
change. The forced dependency-warm diagnostic removes the root compilation
receipt: JIT/R2R medians are 4.021/2.497 s with one root compile/emission,
65 borrow attempts and one link. This differs from unchanged physical reuse.
That R2R cell allocates 0.842 GB, estimates 38.2 MB managed live, and observes
128.8 MB private / 232.9 MB peak memory.

All ordinary cells render zero LLVM text, still launch one linker and rewrite
outputs. Work counts are package compiles/emissions and aggregate borrow attempts,
not stable affected-body sets. R2R does not reduce those counts. Native 50k
recomputation remains whole-root and expensive. The 100 ms unchanged, 1 s bsum
edit, 2 s 50k edit and 10 s 50k cold gates remain unmet. The unchanged under-5 s
criterion was already met by JIT at this checkpoint; it is not newly established
by relabeling the older dependency-warm experiment.

JIT/R2R managed allocations rise from 0.139/0.158 GB for unchanged bsum and
0.483/0.503 GB for unchanged 50k. Physical-image admission reads compiler/FSharp
bytes once per process and is included in these observations. The preserved IL
build directory is 131,091,268 bytes/43 files; its R2R published image is
151,112,924 bytes/36 files (different SDK file sets). No persistent-host memory
plateau follows from terminating processes.

Allocation excludes LLVM/linker heaps. Managed live is `GC.GetTotalMemory(false)`
at completion, not full-GC survivors. Private/peak includes compiler native
allocations and excludes the linker child. Setup has no allocation/live telemetry.
Including successful required grants as a sum of child wall times, R2R medians
are 5.872 s for cold bsum, 5.742 s for its public change and 36.559 s for cold
50k. Discovery probes remain separately preserved. These sums exclude orchestration
between commands. The historical baseline role redundantly refreshes private/edit
grants; workflow ratios therefore do not isolate equal-work compiler invocation.

## Compiler-development edits and qualification

| Compiler-development case | Whole harness wall (s) | SDK publish wall (s) | Own IL DLLs changed | Crossgens / reused images |
| --- | ---: | ---: | ---: | --- |
| equivalent private Semantics edit | 63.132 | 3.249 | 3 | 5 / 6 |
| equivalent private bukc leaf edit | 32.628 | 1.050 | 1 | 1 / 10 |
| no-op build | 6.044 | 0 (no invocation) | 0 | 0 / 11 |

The Semantics edit changes Semantics, Mir and bukc IL and invalidates the five
reachable source images through exact implementation/reference catalogs.
The leaf edit changes only bukc IL and recrosses only bukc. Commands include
verified incremental IL rebuild, dependent test-project rebuilding, pack/fact
hashing and publication; they are not ordinary Buk application-build latency.
Compiler-development allocation/live memory was not collected. Both unchanged
concurrent harness builds exit zero, use the same image/manifest and launch no
SDK publish; their combined elapsed time is 9.059 s.

Two competing publishers with the current manifest removed also pass: one SDK
publish recrosses all eleven images in 4.881 s and the other consumer reuses
that publication with zero crossgen. Both select the same image; total elapsed
time is 16.245 s. The republished complete output set is byte-identical to the
qualified/priced image. Raw proofs and logs remain under `incremental/`.

The initial global-catalog design failed incremental acceptance by recrossing
all eleven images and is preserved as failure evidence. Equivalent edit source
bytes restored exactly, but incremental F# DLL/ref rebuild bytes did not restore
to the earlier full-build products. That exact-image restoration check failed
and is preserved, not counted as a pass. A fresh locked full build then passed
with zero warnings in 53.3 s, and its selected image passed all 441 focused tests
with zero failures/skips (90.1 s test command). The priced images are that fresh
build; the earlier failed/rebuilt images are not the timing control.

Final TRX `a415cb6aaebe461a86d6cb819fb60ed3/k3nig_NULLPTRXDE_2026-10-05_14_06_56_net10.0.trx`,
SHA-256 `111ad350687710fbb18cdf203f7c466452c3307516819bd60f02a99fab62e7e7`.
`priced-image-qualification.json` binds it to the final image inventories.
The earlier `qualification-final.json` is retained with its earlier TRX and is
not the post-full-build qualification. Final harness self-tests pass, including
transitive/diamond/unrelated/missing-reference/private-implementation guards,
exact file-set/byte/timestamp tests, linked-parent and linked-writable-leaf refusal,
CLI compiler routing and locked Linux-lane argument admission. Scoped reviews
are preserved under `.buk/reviews/compile-scale-002/r2r/`; they grant no complete
PR/S3 clearance. CS-NATIVE1 is owner-ratified but unimplemented.

## Bounded GC acceptance experiment

Nine candidate-only bsum runs rotate three variants across three rounds using
the same frozen image and private caches. There are 54 valid ordinary samples
plus nine diagnostic inspections; native outputs and canonical BKI sections
match across all variants/rounds, and the existing runtime/model oracles pass.
`gc-study/ordering.json` records exact order, commands and inherited settings;
`gc-study/summary.json` includes every scenario's allocation/live/private/peak
memory and ranges. No other heavy work ran and no tracked files changed.

| bsum scenario | Default GC median (range), s | Concurrent off median (range), s | Concurrent off + 8 MiB minimum gen0 median (range), s |
| --- | --- | --- | --- |
| cold | 5.714 (5.597–5.778) | 5.715 (5.656–6.038) | 5.622 (5.541–5.758) |
| unchanged | 0.728 (0.721–0.744) | 0.747 (0.735–0.759) | 0.752 (0.740–0.755) |
| dependency-warm diagnostic | 2.512 (2.506–2.557) | 2.520 (2.511–2.528) | 2.506 (2.494–2.561) |
| private edit | 2.502 (2.502–2.537) | 2.525 (2.521–2.527) | 2.505 (2.501–2.543) |
| public dependent change | 5.440 (5.402–5.466) | 5.478 (5.458–5.529) | 5.525 (5.415–5.526) |

The variants set `DOTNET_gcConcurrent=0` and then additionally the diagnostic
`DOTNET_GCgen0size=800000` (hexadecimal 8 MiB); default clears both and their
COMPlus counterparts. No GC configuration is changed in production. There is
no latency benefit beyond variation on the warmed/root-edit path. The larger
budget reduces private/peak memory for warmed/root-edit cells in this bounded
study; cold peak instead rises from 249.0 to 273.3 MB. It does not meet the
slice's latency-gain condition. Defaults therefore remain unchanged.

For the private edit, allocation is 842.1/841.8/842.8 MB; estimated managed live
39.0/14.6/14.6 MB; private memory 128.0/141.1/88.9 MB; peak working set
232.5/243.4/200.6 MB (default/off/off+8 MiB). These are completion observations,
not retained-live survivor or plateau claims. Work counts remain nine library
hits, one root compile/emission, 65 borrow attempts, one link and zero renders.
