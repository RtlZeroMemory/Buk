# Object-only ordinary native builds (2026-10-05)

The ordinary backend now emits zero LLVM text renders. Its artifact carries
object bytes and exact CodegenIdentity; optional raw/final inspection renders
through the same native owner. A later inspection re-emits captured managed
inputs and a sealed plan, with no retained native handles or staging paths.
Executable receipts contain no LLVM text. The authenticated package-store and
executable compilation-key schemas moved to version 3 and reject prior schemas;
the executable receipt bound is
1 KiB, with the existing library/object/work bounds unchanged.

The frozen comparison uses base `9e34c56c44dd4295a9b268d376996693f2f60ba9`,
tracked-content digest `6fda708d238ac581c6ddd254b681847266c078d8aaae65b0da166df27e6701c4`,
and tree `be8f2f34009999037bcd959c9b377af7542e01d2`. Candidate bukc.dll SHA-256 is
`00dc834d6d6062517f0377085561d47eb6ddb3b1d103e9fc5278691e991cf630`.
The comparison compiler is the preserved Stage 0 telemetry image. Raw inputs,
reports, runtime oracles and hashes are in `.buk/perf/user-path-stage1/comparison/`;
the compiler and independent extraction are in `.buk/perf/user-path-stage1/`.

Three interleaved rounds alternate compiler order, with separate empty caches
per compiler/round. Both use the existing baseline codegen profile and ordinary
`build --report`. All 66 scenario samples and every setup passed. Objects,
executables and canonical BKI sections are identical between compilers for each
paired source state; signed manifest authority/signature rows are excluded by
the existing BKI oracle. Runtime checks execute outside the build stopwatch.
No other heavy job ran during this comparison.

| Program / scenario | Prior / candidate build invocation (s) | Candidate managed allocation (GB) | Estimated managed live (MB) | Private memory (MB) | Peak working set (MB) | Library misses / hits | Root compilations | LLVM emissions | Borrow attempts at codegen ready |
| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: | ---: | ---: |
| bsum / cold | 7.414 / 7.310 | 2.281 | 14.6 | 124.0 | 257.6 | 9 / 0 | 1 | 10 | 344 |
| bsum / unchanged | 1.002 / 0.995 | 0.122 | 10.4 | 85.8 | 133.7 | 0 / 9 | 0 | 0 | 0 |
| bsum / missing-output | 1.015 / 1.005 | 0.122 | 10.4 | 74.5 | 126.6 | 0 / 9 | 0 | 0 | 0 |
| bsum / private-edit | 4.058 / 4.049 | 0.803 | 22.0 | 117.9 | 239.3 | 0 / 9 | 1 | 1 | 65 |
| bsum / public-dependent | 7.185 / 7.243 | 2.228 | 14.7 | 120.1 | 261.1 | 6 / 3 | 1 | 7 | 340 |
| buk-50000 / cold | 38.186 / 37.243 | 29.942 | 1052.4 | 1162.5 | 1464.3 | 9 / 0 | 1 | 10 | 5640 |
| buk-50000 / unchanged | 1.651 / 1.506 | 0.466 | 21.6 | 147.3 | 244.4 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / missing-output | 1.638 / 1.506 | 0.466 | 21.7 | 146.5 | 244.3 | 0 / 9 | 0 | 0 | 0 |
| buk-50000 / private-edit | 35.670 / 34.382 | 28.522 | 1074.3 | 1165.9 | 1454.0 | 0 / 9 | 1 | 1 | 5361 |

Each value is a three-sample median using decimal units. Bsum's latency change
is within run-to-run noise. The 50k unchanged build reduces managed allocation
from 1.036 GB to 466 MB, estimated managed live from 535 MB to 22 MB, and private
memory from 655 MB to 147 MB. Its latency improvement is modest; no constant-time
edit or native-partition result follows. The generated fixture has a private
edit; the public dependency change is exercised by bsum. Work counts above are
package compilations/emissions and aggregate borrow attempts, not stable
affected-body sets. Unchanged builds still link and rewrite products.

With required authority setup included as a sum of child-process wall times,
candidate medians are 7.700 s for cold bsum, 7.628 s for its public change, and
37.888 s for cold buk-50000. Setup medians alone are 0.390 s, 0.386 s and 0.645 s.
The first rounds include discovery probes, giving 9.792 s and 38.939 s for the
first cold bsum/generated graph respectively. These sums exclude orchestration
between commands; grant allocation/live telemetry is unavailable. Private edits
and unchanged builds need no grant refresh. The historical control redundantly
refreshes private-edit grants; practical-workflow ratios include that setup and
are not evidence of a same-work compiler speedup. The invocation table above is
the equivalent comparison.

Allocation counts managed compiler allocation, excluding LLVM and linker heap.
Managed live is `GC.GetTotalMemory(false)` at request completion, not full-GC
survivors. Private/peak memory includes the native compiler but excludes the
separate linker. These terminating processes do not establish a retained-host
memory plateau. Ordinary emission counters are complete for their path;
diagnostic inspection deliberately re-emits later and its emission is not
included in the ordinary query counters.

Qualification passed 216 focused tests, no failures/skips, in 191.2 s; TRX
`ef52f433d3494ba89bb0e5929a3d0893/k3nig_NULLPTRXDE_2026-10-05_09_59_15_net10.0.trx`.
Coverage includes object/inspection byte parity, concurrent captured inspection
after edits and staging deletion, exact UTF-8 receipt boundaries, hostile cache
roles/content, replay/cancellation, locked builds and ordinary CLI behavior.
Harness self-tests passed, including 46 architecture rejection cases. Failed
and refused earlier runs are retained. The three scoped reviews found no
production defect; two stale documentation statements were repaired afterward.
This qualifies the object-only portion. The explicit development profile is
priced in the [following assessment](compiler-performance-development-2026-10-05.md).
The retained native host, true completed-product reuse, body queries, partitions,
memory plateau, full unchanged corpus, final Tier C review and S3 remain open.
PR 47 stays draft.
