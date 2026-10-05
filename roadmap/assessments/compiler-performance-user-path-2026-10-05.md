# Final CFG/async qualification and ordinary-build baseline (2026-10-05)

Candidate base `6ceef025f473e99d0e2461e4aa8079c9357b5067`; frozen tracked-content digest `1a418d7fb19feb3ff84e5f3f2ec8b4cda99d1048a35b7e250d810b6641f44d1d`, tree `ed5ed5f2c7b9c6728b327bf85afb5519ac8e512e`. The preserved compiler and raw samples are in `.buk/perf/user-path-stage0/`.

Final focused qualification: 1,115 passed, no failed/skipped tests; TRX `2efa0ff2db614b94a28edfc0a6b6b6b8/k3nig_NULLPTRXDE_2026-10-05_09_22_06_net10.0.trx`. The initial empty-CFG test expected the wrong exception; historical `.Blocks.Head` throws InvalidOperationException. The expectation was corrected without altering CFG production or MIR admission. Failed runs are retained.

Ordinary `build --report` invokes the existing build owner, writes its normal lock according to `--locked`, and publishes runnable products. The harness times the whole child process; executable oracles and artifact checks run outside that timer. Diagnostic LLVM dumps and compiler-launched execution are excluded. Three rounds per cell; these are baseline observations, not historical speed ratios. Round 1 overlapped harness self-tests and is retained as a noisy sample. Cold means a private empty compilation cache; it includes Std construction.

| Program / scenario | Median build invocation (s) | Managed allocation (GB) | Estimated managed live (MB) | Private memory (MB) | Peak working set (MB) | Library misses / hits | Root compilation calls | LLVM emissions | Borrow attempts at codegen ready |
| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: | ---: | ---: |
| bsum / cold | 7.449 | 2.292 | 43.6 | 152.5 | 263.0 | 9 / 0 | 1 | 10 | 344 |
| bsum / unchanged | 0.996 | 0.128 | 34.4 | 94.0 | 142.0 | 0 / 9 | 0 | 0 | 0 |
| bsum / missing-output | 1.034 | 0.128 | 34.4 | 94.2 | 142.0 | 0 / 9 | 0 | 0 | 0 |
| bsum / private-edit | 4.068 | 0.810 | 24.7 | 122.7 | 239.4 | 0 / 9 | 1 | 1 | 65 |
| bsum / public-dependent | 7.341 | 2.238 | 16.4 | 126.3 | 260.0 | 6 / 3 | 1 | 7 | 340 |
| buk-50000 / cold | 39.052 | 30.621 | 1557.1 | 1820.9 | 1872.9 | 9 / 0 | 1 | 10 | 5640 |
| buk-50000 / warm | 1.667 | 1.036 | 534.9 | 655.1 | 697.4 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / missing-output | 1.713 | 1.036 | 534.9 | 633.3 | 675.7 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / edit | 36.445 | 29.197 | 1585.2 | 1813.5 | 1855.8 | 0 / 9 | 1 | 1 | 5361 |

Memory values use decimal units. Allocation is managed process allocation and excludes LLVM/linker allocations. Live managed memory is GC.GetTotalMemory(false), an estimate at operation completion, not a forced full-GC survivor measurement; private/working-set memory includes native compiler allocations but excludes the separate linker. No plateau claim follows from these terminating processes. Borrow attempts count verifier work across compiled packages, not an exact affected-body set. Stable affected parse/bind/MIR/native-body counts remain to be added at their incremental owners.

The table starts at the ordinary build process, with authority already granted.
Required grant setup is preserved separately in `results.json.setups`. Summed
build-plus-required-setup medians are 7.846 s for cold bsum, 7.747 s for its
public dependency change, and 39.703 s for cold buk-50000. Setup medians alone are
0.401 s, 0.399 s and 0.651 s respectively. These sums exclude harness orchestration
between processes. First-use scope discovery also includes the preserved failed
build probe; subsequent rounds know the scope. Unchanged and private-root edits
reuse the current grant. Grant allocation and live-memory telemetry were not
collected, so the memory columns cover the build process only.

The generated 50k fixture supplies a private edit; public-contract change is exercised by bsum. This stage does not claim a 50k public-change result. Unchanged builds still run the linker and rewrite products; zero root-compilation calls are compilation receipt reuse, not completed-product reuse.

Ordinary output hashes, canonical BKI section hashes, input/authority before/after hashes and runtime controls all passed. Raw missing-output samples were preserved despite the original scorecard omission; the harness now includes this cell. Supplemental retained tests currently include Explain before codegen and fixed fresh-first ordering: direct codegen with alternating order, cheap-edit distributions, and multi-generation memory plateau remain outstanding. Final PR clearance and S3 are outstanding. CS-NATIVE1 was explicitly ratified by the owner in this chat on 2026-10-05.
