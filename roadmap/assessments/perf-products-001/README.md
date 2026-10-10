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

Under decision GT2 (ruling R56, on the owner's instructions), the timing gates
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
| 1a | Host: bsum unchanged | — | — | ≤ 60 ms | measured after landing (plan §6) |
| 1b | Host: bsum private edit | — | — | ≤ 1.3 s | measured after landing (plan §6) |
| 1c | Host: 50k private edit | — | — | ≤ 45 s | measured after landing (plan §6) |
| 1d | Host: Std.Kernel private edit → bsum | — | — | ≤ 3.0 s | measured after landing (plan §6) |
| 2a | CLI one-shot: bsum unchanged | 0.85 s | 0.702 s | ≤ 0.60 s | measured after landing (plan §6) |
| 2b | CLI one-shot: bsum private edit | 3.78 s | 3.153 s | ≤ 2.9 s | measured after landing (plan §6) |
| 2c | CLI one-shot: first build with prepared Std | — (cold, Std from source: 10.17 s) | — (cold: 8.11 s) | ≤ 2.9 s | measured after landing (plan §6) |
| 2d | CLI one-shot: Std.Kernel private edit → bsum | 9.94 s | 7.89 s | ≤ 4.0 s | measured after landing (plan §6) |
| 3a | S3 end to end | 31.5 min | not measured (no S3 receipt; quiet full suite 14.9 min, not like for like) | ≤ 22 min | from this sprint's S3 TRX (M4, GT2) |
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
