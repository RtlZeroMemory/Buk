# PERF-REDUNDANT-001: Sprint 1 record

Sprint 1 of the [compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-REDUNDANT-001.md)): repair the measurement path and
remove work the compiler repeats, without changing an output byte or a
diagnostic except where a decision says so (RA1, FB4-OBJ). It ran on
10 October 2026 as one integration wave of six members, each on its own
branch from `5ee3fece`, merged `--no-ff` into `slice/perf-redundant-001`.

- [Integration record](integration-record.md): every merge, conflict decision,
  golden composition and post-merge selection.
- [Coordinator decisions](coordinator-decisions.md): every ruling with its
  rationale.
- Member completion matrices: [MEAS](members/meas.md), [MIRA](members/mira.md),
  [MIRB](members/mirb.md), [BORROW](members/borrow.md),
  [FRONT](members/front.md), [NATIVE](members/native.md).

## Sprint gate (plan §6)

Gates 1 and 5 were proven before landing. The timing gates (2, 3 and the
quiet-machine values of 4) were measured on the landed commit in the first
quiet-machine window at the plan's N (5), per decision GT1: the coordinator
measured them on 10 October 2026, 14:01–14:36, in a detached worktree of
`423a623d` (compiler identical at `9a180efa`), before any Sprint 2 writer built
or measured (Sprint 2 ruling R2). Times are medians of 5 with [min–max], CLI
one-shot, on an AMD Ryzen 7 9800X3D (8 cores / 16 threads, 61.7 GB RAM,
Windows 11 Pro, .NET SDK 10.0.303). The raw data stays in the main checkout's
ignored `.buk/orchestration/2026-10-10/perf-s2/gate-s1/` (`gate.md`, `scale/`,
`pathology/`, `np-*.json`, `trx-summary-*.json`, `measure.log`). The sprint
landed at `423a623d` by a direct fast-forward push without an S3 receipt (GT1),
and none exists.

| # | Gate | Target | Result | Evidence |
| --- | --- | --- | --- | --- |
| 1 | mirWork | ≤ 7,600,000 | met: 6,983,797 on the integrated tree (−27.7% of 9,655,514); the GT1 window reproduced it in three runs (6,983,797 each; compliant, 0 violations) | `numeric-policy -Strict`, [integration record §6](integration-record.md#6-mirb), GT1 `np-1..3.json` |
| 2 | S3 end to end | ≤ 27 min | not measured: no S3 receipt exists (GT1). A quiet full suite stands in for S3 (R2) and is not like for like: `test -FullSuite` 9,308/9,308 passed, harness step 892.1 s (14.9 min), TRX wall 873 s, 10,124 test-seconds. The target is end to end (locked full rebuild, grants, numeric policy and the other profile steps beside the tests), so this bounds the test step only; Sprint 2's S3 is the next end-to-end measurement. The loaded pre-check on the same tree took 1,346 s (22.4 min), 15,311 test-seconds | GT1 `trx-summary-quiet.json`, `trx-summary-precheck.json` |
| 3 | bsum private edit / bsum unchanged / 50k private edit | ≤ 3.4 s / ≤ 0.75 s / ≤ 55 s | met: 3.153 s [3.028–3.172] / 0.702 s [0.676–0.748] / 46.59 s [46.04–49.14] (baseline 3.78 / 0.85 / 67.4 s). Informative: 50k cold 51.76 s (56.2), bsum cold with Std from source 8.11 s (10.17), Std.Kernel private edit → bsum 7.89 s (9.94), 50k edit managed allocation 41.6 GB (47) | GT1 `scale -Workloads bsum,std,scale -Sizes 50000 -Repeat 5 -OrdinaryBuilds -SkipRust` (`scale/`) |
| 4 | 8,000-statement function; `[42; 4096]` | ≤ 3 s; ≤ 2 s | 8,000 statements missed in both shapes, owned by PERF-VERIFY-001 T3.12: independent 3.59 s [3.47–3.65] (top phase `sf-mir-instantiate` 1,416 ms), chained 44.57 s [44.05–44.63] (`sf-mir-instantiate` 37,426 ms); the chained generic use/defer/panic shape is not a `scale` fixture and stays with T3.12 (ADV-1's probe). `[42; 4096]` met: 0.96 s [0.94–0.99] (59.2 s at base) | GT1 `scale -Workloads pathology -Repeat 5` (`pathology/`), [FRONT matrix](members/front.md), [NATIVE matrix](members/native.md) |
| 5 | Byte parity of `.bki`, objects, executables (except RA1 and FB4-OBJ) | equal | equal except RA1 and FB4-OBJ: parity goldens per task, composed at integration and proven by test; final reviewer ADV-2 also compared the 50k program, Rift and Weave at o2 and an all-Std consumer base against candidate (50k root object byte-identical, every `.bki` payload equal; only RA1 Std objects and executables differ) | [integration record §4](integration-record.md#4-native), final review ADV-2 |
| 6 | Every test passes; S3 receipt | pass | tests met, receipt missing: full suite 9,308/9,308 on the landed tree (`test -Affected -AllowFullSuite`, loaded) and again in the quiet GT1 window (`test -FullSuite`, 9,308/9,308); no S3 receipt exists (direct push, GT1); the Linux lane ran only on NATIVE's member head (failures = the base set) | [integration record](integration-record.md), GT1 `trx-summary-quiet.json` |

## Member results

mirWork deltas are exact and deterministic (`numeric-policy -Strict`, against
the baseline 9,655,514). Time numbers are member evidence on a shared machine
(ruling R4); `measured-short` marks an acceptance number that fell short without
a KILL (ruling R17).

| Member | Task | Result | Disposition |
| --- | --- | --- | --- |
| MEAS | T1.1 measurement path | scale recipes repaired; `std` and `pathology` workloads (both statement shapes, growth exponents); `buk.measure.v2` JIT/GC counters; numeric-policy per-package table (`buk.numeric-policy.v3`) | done |
| MEAS | T1.14(a) S3 order (HS4) and compiler identity (HS5) | the S3 order drops the separate `build -Full`; the compiler image embeds no commit stamp or SourceLink | done |
| MEAS | T1.14(b) one compile per matrix case | the S3 sample explains 0 of 3,005 cases, so the premise does not hold | killed (R19) |
| MEAS | T1.14(c) gate scan | FactProducerGate scan 23.95 → 1.43 test-seconds | done |
| MEAS | T1.15 content-keyed authority facts | corpus 6,902 → 5,166 test-seconds (−25%) | done |
| MIRA | T1.2 classify contracts from the last inference pass | −602,934 | done |
| MIRA | T1.3 fused MIR verification walk | −718,631 | done |
| MIRA | T1.5 materialize applications once | −84,846 (estimate ≥2%) | acceptance not met, kept (R22) |
| MIRA | T1.10(c) flow and cleanup verification superlinearity | chained flow-verification exponent 1.82 → 0.87 | done |
| MIRB | T1.4 linear reclaim insertion | −632,698 (`sf-mir-primitive` at 50k −3.2%) | done; time measured-short |
| MIRB | T1.6 residual-only second interface resolution | −569,212 | done |
| MIRB | `expandDefers` | priced at about 1.4% | out of scope (R21), carried to PERF-VERIFY-001 T3.2 |
| BORROW | T1.8(a)-(e) exact borrow and relation memos | mirWork unchanged, outputs identical; 50k MIR chain −1% | acceptance not met, kept (R26) |
| BORROW | T1.8(f) | dropped by plan §10.2 | skipped-ruling (R6) |
| BORROW | T1.10(a)/(c) affine evaluation | stack-safe for chains and cycles; chain 4,000 instantiate 66.2 → 26.2 s | done |
| FRONT | T1.10(a)(c) statement sequences, lexer, lowering | front-end phases linear in both shapes; base stack overflows removed | done |
| FRONT | T1.9 HIR verifier prologue once per body | allocation −16.5%, time unchanged | measured-short (R24), carried to PERF-VERIFY-001 T3.10 |
| FRONT | T1.7 remove the binder's eager requests (FB4) | −64,512 (estimate ≥1%); `.bki` unchanged; object delta FB4-OBJ | measured-short |
| NATIVE | T1.10(b) large repeats (RA1) | `[42; 4096]` 59.2 → 0.8 s | done |
| NATIVE | T1.11 single verify, in-memory objects, one emission | `llvm-emit` −4.9% (estimate ≥10%) | measured-short |
| NATIVE | T1.12 toolchain lease (LK1, LK1a) | hashed once per lease; held revalidation by USN on Windows | done |
| NATIVE | T1.13 write outputs only when they change | unchanged outputs not rewritten | done |

Combined mirWork 6,983,797 is 1,116 units above the sum of the member deltas,
because cuts on the same work count once: 378 were measured at the MIRA merge
(FRONT × MIRA); the other 738 are attributed to MIRB × FRONT T1.7 overlap and
were not measured ([integration record §6](integration-record.md#6-mirb)).

## Findings carried to later sprints

- PERF-VERIFY-001: T3.10 HIR verification allocation (FRONT's attribution);
  T3.11 structural shape verification before every fact producer (R16);
  T3.12 chained-statement pathology (R33); T3.2 defer-expansion re-walk (R21);
  the verify-once lever with BORROW's 50k attribution in T3.5 (R26).
- PERF-PRODUCTS-001 T2.7: path-independent compiler images for host and store
  keys (HS5).
- PERF-IDENTITY-001 T4.8: borrow explanation as a query over build products
  (R19).
- Native emission: large repeats without a place of their own (struct and tuple
  fields, returns, arguments, nested `[Row; 64]` repeats) still lower through
  aggregates (NATIVE review r1 F4: `[42; 4096]` as a returned value 2.1–2.5 s,
  as an argument 2.3–2.7 s, against 0.15 s for `let`); RA1's acceptance covers
  the `let` form. No sprint owns this yet.
- Final review ADV-2 P3s, for Sprint 2's integration: the `src/Buk.Mir/`,
  `src/Buk.Semantics/` and `src/Buk.Codegen/` test-affinity rules should also
  select `NativeOutputParityTests` and `InterfaceRequestTests`, and
  `tests/fixtures/perf-parity/` should map to them; the `NativeOutputParityTests`
  header should say the two executable delta values are captured from the
  combined tree (object values are derived).
  Done in PERF-PRODUCTS-001's integration.
- PERF-VERIFY-001: extend the parity goldens with o2 rows for Rift, Weave and
  every Std package, and a 50k row (ADV-2 F1).
- Bug slice [CLEANUP-JOIN-TAKE-001](../../slices/CLEANUP-JOIN-TAKE-001.md):
  an internal MIR049 error on two `use` owners taken in different orders on two
  branches, present at the base (found by MIRA).
