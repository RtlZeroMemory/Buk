# PERF-PRODUCTS-001: Sprint 2 record

This is Sprint 2 of the [compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-PRODUCTS-001.md)). It shares products across
requests, cuts dependents off early, makes an unchanged build a true no-op and
adds the compile host, without changing an output byte or a diagnostic (ruling
R7: no output-changing decision row). It ran on 10 October 2026 as one
integration wave of five members, IMPORTS, KEYS, LINK, HOST and CLIENT. Each
member worked on its own branch from `9a180efa`, and all were merged `--no-ff`
into `slice/perf-products-001`.

- [Integration record](integration-record.md): every merge, conflict decision,
  request routing, interaction fix and post-merge selection.
- [Coordinator decisions](coordinator-decisions.md): every ruling with its
  rationale.
- Member completion matrices: [IMPORTS](members/imports.md),
  [KEYS](members/keys.md), [LINK](members/link.md), [HOST](members/host.md),
  [CLIENT](members/client.md).

## Sprint gate (plan §6)

Measured on the landed commit `f5ba5310` on 10 October 2026 in a detached worktree on a quiet machine (observed by the coordinator before the run, not saved by the script: S3 slot free, CPU 9%, 18.9 GB free commit; the measurement script aborted at M3 before writing its environment record; N = 5; raw data in the coordination directory `perf-s2/gate-s2/`); M1 mirWork 6,983,797 in all three runs. Under decision GT2 (ruling R56, on the owner's instructions), the timing gates
M1, M2, M3 and M5 are measured on the landed commit in the first quiet-machine
window at the plan's N (≥ 5), as Sprint 1's were under GT1, and M4 comes from
this sprint's S3 TRX; a missed gate goes through plan §5.9. On the owner's
instruction (ruling R52), the Linux lane, the timed `-ViaHost` rows and the 50k
host-memory check (KILL: workstation GC for the host above the ceiling) also
move after landing; a real `-ViaHost` smoke run of the 1k program is part of
`harness-test -WithCompiler` before landing (R56). The Linux verification is carried to PERF-VERIFY-001
T3.15. Member numbers below are indicative: they were measured on a shared
machine.

| # | Gate | Baseline (`8c1767cb`) | Sprint 1 (GT1) | Sprint 2 target | Sprint 2 result |
| --- | --- | ---: | ---: | ---: | --- |
| 1a | Host: bsum unchanged | — | — | ≤ 60 ms | **met**: 58.7 ms [57.0–75.7] (measured 11 October 2026 on `efbff990` (Sprint 2's compiler; docs-only diff from `f5ba5310`) with PERF-VERIFY-001 T3.16's landed `-ViaHost` route (ruling R2), N = 5) |
| 1b | Host: bsum private edit | — | — | ≤ 1.3 s | **met**: 0.999 s [0.987–1.010] (R2 run, as 1a) |
| 1c | Host: 50k private edit | — | — | ≤ 45 s | **met**: 33.27 s [32.81–33.63] (R2 run, as 1a; a new edit each round, compiled by the host); CLI one-shot 50k edit is 36.35 s (row 2e) |
| 1d | Host: Std.Kernel private edit → bsum | — | — | ≤ 3.0 s | **met**: 1.541 s [1.504–1.640] (R2 run, as 1a); CLI one-shot 3.39 s (row 2d) |
| 2a | CLI one-shot: bsum unchanged | 0.85 s | 0.702 s | ≤ 0.60 s | **missed**: 0.707 s [0.677–0.784] (client, `BUK_HOST=0`); direct `bukc-host` 0.645 s [0.627–0.666] |
| 2b | CLI one-shot: bsum private edit | 3.78 s | 3.153 s | ≤ 2.9 s | **missed**: 3.140 s [3.040–3.175]; direct 3.055 s |
| 2c | CLI one-shot: first build with prepared Std | — (cold, Std from source: 10.17 s) | — (cold: 8.11 s) | ≤ 2.9 s | **missed narrowly**: 2.962 s [2.959–3.371]; cold with Std from source 7.03 s |
| 2d | CLI one-shot: Std.Kernel private edit → bsum | 9.94 s | 7.89 s | ≤ 4.0 s | **met**: 3.391 s [3.353–3.462] |
| 2e | CLI one-shot: 50k private edit / cold (informative) | 67.4 / 56.2 s | 46.59 / 51.76 s | — | 36.35 s [36.21–36.63] / 39.39 s; managed allocation 41.6 GB; peak 2.24 GB (server GC, SGC1) |
| 2f | Pathology (M5, informative; owner PERF-VERIFY-001 T3.12) | — | 0.96 / 3.59 / 44.57 s | — | `[42; 4096]` 0.99 s [0.99–1.05] (+0.03 s, overlapping Sprint 1's range: not a regression); independent 8,000 3.57 s; chained 8,000 41.62 s (both improved) |
| 3a | S3 end to end | 31.5 min | not measured (no S3 receipt; quiet full suite 14.9 min, not like for like) | ≤ 22 min | **met**: 11.1 min end to end (receipt `startedUtc` to `completedUtc`); test step 545 s wall, 6,172 test-seconds, 9,441 tests (M4) |
| 3b | mirWork | 9,655,514 | 6,983,797 | unchanged or lower | met: 6,983,797 on the combined tree (`numeric-policy -Strict`, compliant, 0 violations) |
| 4 | Parity: host = one-shot = clean build (outputs, diagnostics) | — | — | equal | met on the combined tree: every `t1-*`/`t2-1` parity golden passes unchanged (`Category=PerfParity`); host equals one-shot over bsum, Rift, Weave (`CompileHostTests`) and through the real client over bsum and three corpus cases (`ClientHostEndToEndTests`); `BUK_HOST=0` equals `bukc-host` directly (`CompilerClientTests`) |

## Member results

The headline numbers come from the member matrices. Times were measured on a
shared machine (indicative, ruling R1). mirWork was 6,983,797 at every member
head (exact). `measured-short` marks a task that is exact and kept but missed
its estimate; the owner of the remaining cost is named.

| Member | Task | Result | Disposition |
| --- | --- | --- | --- |
| IMPORTS | T2.1 per-bundle import facts (narrowed, plan §10.3) | role `import-facts` and shared selection indexes over one `SingleFlightLru` (R19, R33): corpus per-bundle overlay 45.0 → 22.9 s summed, selection indexes 15.7 → 0.19 s; corpus test-seconds did not fall ≥ 800 (removed work about 60 test-s) | measured-short; remainder: T2.1b and per-root preparation |
| IMPORTS | T2.1b per-root selection cuts | priced: exact index cuts reach about 40–50 test-s (< 150, R34); the real cost (re-verifying selected conformances every round, about 303 test-s) is a new mechanism | skipped-ruling (R41), carried to PERF-VERIFY-001 T3.13 |
| KEYS | T2.3 early cutoff (ECUT1) | keys bind the closure's interface vectors and scopes; a private Kernel edit recompiles exactly Kernel: Kernel edit → bsum 9.34 → 5.72 s (−39%) | measured-short (≤ 4.0 s); remainder Kernel's own pipeline 3.61 s: PERF-VERIFY-001 T3.14, PERF-IDENTITY-001 T4.10 |
| KEYS | T2.4 prepared Std (`bukc prepare`, R13) | `grants` prepares `lib/*` into the store; first bsum build with prepared Std 4.05 s against 10.22 s from an empty store (−60%) | measured-short (≤ 2.6 s member target); remainder: root import preparation, root MIR, process start (host) |
| KEYS | R43 snapshot source replacement | one owner (`WorkspaceSnapshot.withSources`); lazy SEM212 dependency parse | done |
| LINK | T2.2 lazy projection signer | the signer is created on first seal or reseal; the CLI no-op still reseals Std store hits (CC1a not adopted, R6) | done; CLI effect about 0, as R6 predicts |
| LINK | T2.5 completed-link receipt (XR1, LK1b) | an unchanged closed-plan build skips verification, the linker and payload copies: CLI bsum unchanged 957 → 847 ms (−11.5%); the linker runs without `LINK`/`_LINK_` | measured-short (≤ 0.60 s); remainder: Std re-admission, process start and JIT (host); Linux plans relink (R17: [LINK-RECEIPT-LINUX-001](../../slices/LINK-RECEIPT-LINUX-001.md)) |
| LINK | T2.6 store index | authenticated append-only size/recency journal; publish cost independent of entry count (10,000 vs 100 entries: ratio 0.943) | done |
| HOST | T2.7(a) explicit `BuildRequest` (R26) | every environment, directory, console and temporary-path read goes through the request; an architecture test enforces it | done |
| HOST | T2.7(b) `bukc host` | warmed host against one-shot: bsum unchanged 0.157 vs 0.760 s, private edit 1.043 vs 3.402 s, 50k private edit 59.2 vs 62.2 s | measured-short (bsum unchanged ≤ 60 ms, 50k ≤ 45 s; the 50k remainder is the root's own compile: PERF-IDENTITY-001 T4.10) |
| CLIENT | T2.7(c) NativeAOT client `bukc`; image renamed `bukc-host` | routes to the image's host or runs one-shot; byte-exact passthrough; 2 s fallback | done |
| CLIENT | T2.7(d), T2.9 scale routes | gate rows run the user command (`bukc`, `BUK_HOST=0`); `-ViaHost` against a warmed host, each sample proven served by the client's route record (R56); a real 1k `-ViaHost` smoke run in `harness-test -WithCompiler` | implemented-unverified (the timed `-ViaHost` run, M3, is the post-landing gate, R52, GT2) |
| CLIENT | T2.8 server GC (SGC1 amended, R47) | the adoption rule passed for one-shot as well (worst bsum −0.5%, peak 1.38× at the 50k edit); the client gives host and one-shot one effective environment | implemented-unverified (the 50k host-memory KILL check and the quiet re-check of the rule are the post-landing gate, R52; the pricing's raw data is gone, see SGC1) |
| CLIENT | HS6 path-independent builds (`PathMap`, R32) | identical MVIDs and R2R images from two checkouts; no checkout path in CodeView, PDB or IL user strings | done |

## Integration

The integration produced four interaction fixes, each found only on the combined
tree ([integration record](integration-record.md)):
- a process-wide store-scan counter raced by parallel store tests (R48);
- two tests that named the store's old `package-v3` directory;
- LINK's store paths, which HOST's request rule rejected.

The integration also routed every member's environment, directory and console
reads through HOST's request. The linker runs as the request's environment
without `LINK`/`_LINK_`, and the receipt key hashes exactly that environment.
`bukc prepare` takes the request, and import reuse reads diagnostic
verification from it.

New end-to-end tests (`ClientHostEndToEndTests`) cover the following:
- The real client and the real host name the same pipe.
- bsum and three corpus cases built through a real host equal the client's
  one-shot route byte for byte.
- The client falls back to one-shot when the host is killed mid-request.

Every test-spawned compiler now uses a private store (R36).

## Findings carried to later sprints

- PERF-VERIFY-001 T3.13: incremental wire closure (R41, about 303 corpus test-s).
- PERF-VERIFY-001 T3.14: the Kernel private edit's remainder (KEYS T2.3).
- PERF-VERIFY-001 T3.15: Linux verification of this sprint's paths (R52).
- PERF-IDENTITY-001 T4.10: per-root import preparation (IMPORTS attribution) and
  body-level reuse for the 50k and Kernel edits.
- [LINK-RECEIPT-LINUX-001](../../slices/LINK-RECEIPT-LINUX-001.md): closed
  Linux link plans for completed-link receipts (R17).
- Post-landing gate: the timing rows above, the `-ViaHost` smoke run, the 50k
  host-memory check and the server-GC rule re-check (SGC1).

## Gate findings after landing

- **`scale -ViaHost` cannot yet measure the host gates.** Its scenarios assume a
  fresh process: the `dependency-warm` oracle requires root compile phases the
  host serves from memory, and every round repeats one edit, which the host
  serves from memory after the first round. The 50k `-ViaHost` rows (cold 0.61 s,
  edit 0.60 s) are memory hits, not edits; only the `warm` (unchanged) row (0.189 s
  [0.153–0.221]) is valid. Rows 1a–1d move to PERF-VERIFY-001 T3.16 (per-round
  edits and host-aware oracles, then M3). They were measured after Sprint 3 landed,
  on this sprint's compiler with T3.16's route (ruling R2, 11 October 2026), and all
  four are met (table above). The run used a detached worktree at `efbff990` with only
  `tools/compile-scale.ps1` and `tools/generate-scale.ps1` from `2f25b663` overlaid,
  uncommitted. T3.16(a) changed only those two files, and T3.16(b)'s client change does
  not affect host service (the host starts with server GC in both versions). It ran one
  host, with 60 valid samples and 14 discarded warm-up samples; raw data is in the
  coordination directory `perf-s3/gate-s3/r2/`. Free commit was below plan §6's 16 GB in
  two of the run's three snapshots; the
  [Sprint 3 gate environment](../perf-verify-001/README.md#sprint-gate-plan-6) records the
  deviation for both runs. The host stayed under its memory
  ceiling on the 50k program (peak working set 2.43 GB against the 4 GB
  managed-heap ceiling), so R8's KILL does not apply.
- **SGC1 re-check.** Direct `bukc-host` bsum rows under server GC against the
  M2 workstation rows (same quiet machine, not interleaved): cold −4.4%,
  dependency-warm −0.9%, unchanged +2.4%, missing-output +4.3%, private edit
  −0.3%, public-dependent −6.0%; peak 0.83–1.32×. Two scenarios exceed the
  adoption rule's 2%, so by the rule the one-shot part of SGC1 reverts;
  PERF-VERIFY-001 T3.16(b) performs the revert, and an interleaved quiet A/B may
  re-adopt it under the same rule. The host keeps server GC.
- **Missed CLI rows.** 2a and 2b are about Sprint 1's values: the one-shot no-op
  still re-admits Std store hits, starts the runtime and JITs (the host removes
  these), and the client adds about 60 ms over direct `bukc-host`. 2c misses by
  0.06 s. Per plan §5.9 these are recorded, not re-scoped; the host rows carry
  the sprint's edit-latency targets.
