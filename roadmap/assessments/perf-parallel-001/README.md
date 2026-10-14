# PERF-PARALLEL-001: Sprint 5 record

This is Sprint 5, the last sprint of the [compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-PARALLEL-001.md)). It makes the compiler use every core while keeping
byte-identical results. One process-wide worker budget (T5.1) drives three parallel routes:
body binding (T5.2), MIR by function and component (T5.3), and native emission per stable
partition with a per-partition object cache (T5.4, T5.5). T5.7 prices development-build codegen,
T5.8 carries Sprint 4's priced remainders, and T5.6 covers gates and documentation.

The sprint ran from 12 October 2026 as one integration wave from base `2d5e2a3b`, the PR77
merge. Members BUDGET, FRONT5, MIR5 and PARTS each worked in their own worktree, and INT
integrated them on `slice/perf-parallel-001`. BUDGET merged first. FRONT5, MIR5 and PARTS were
reviewed and cleared independently, then merged `--no-ff` in that order (S5-R108/R109).
Coordination passed from Sol through Muse to Claude (S5-R82, S5-R111).

> Status: **code candidate `62af509a0` validated by S3; GT5 measured ([gate](gate.md)).** Combined-tree defects found at integration and repaired
> by their owners before the candidate: INT-1 (job-dependent `mir-work` in build-level partition
> parity; MIR, `9eb9f6cce`), INT-2 (host 50k private-edit MIR regression, 131 s at jobs 1
> against GT4's 18 s; MIR-INT2, `10615f5a9`), INT-3 (body reuse dependent on job width; the host
> 50k edit bound 1 body at jobs 1 and 1,035 at jobs 8; FRONT-INT3 `12594972d`) and the final-review code
> findings (FIX-C1, `690b3c665`; PARTS-INT4 `c248795c3`). The full
> pre-check ran at 11,465/11,471, and PC-1..PC-5 repaired the failures. All merges are in; the one recapture is
> [executed](golden-transition/README.md), and the post-merge proof is in the
> [integration record](integration-record.md). GT5 is measured on the code candidate (gate table
> below). The text "landed through PR #78" elsewhere describes the state after the owner's merge.
>
> **S3 passed** on code candidate `62af509a0` (tree `8172f3fe`): tests 11,474/11,474, wall
> 23 min 59 s. That misses the ≤ 16 min target; Sprint 4's S3 took 21.4 min. The receipt is
> `F:/Buk-worktrees/perf-parallel-001/.buk/receipts/stdlib-core/2d5e2a3bb2a0c69fadfe7b52ebc1e71e1f47cc20-1f7501e462f7a6c106dc676193f48a02f390239403c68e4ab6758350214da03d.json`
> (SHA-256 `312a023bab6a7b4bab2fffb2aa881ba1af61e0094e3a5947aad5930b27a8917e`). The first attempt,
> on `50527e49b`, passed the suite (11,474/11,474) but failed its `native-run` step (NR-1 below).
>
> **Owner item (S5-R135):** fresh restores now fail with NU1902/NU1903 advisories on
> `Microsoft.NETCore.App.Runtime` 10.0.11 (win-x64 and linux-x64): GHSA-3rxq-g8rj-r2cf,
> GHSA-4mpw-cpwj-hxxj, GHSA-87vj-4hqv-22p9, GHSA-mc4q-93x5-f6hj and GHSA-wxxw-5cvc-53j7.
> S3 passed on a cached restore. The GT5 gate builds with `NuGetAudit=false`, a disclosed
> deviation. [BUILD-RUNTIME-PATCH-001](../../slices/BUILD-RUNTIME-PATCH-001.md) updates the
> pinned runtime pack to a patched 10.0.x and re-qualifies. It comes first, before any new work,
> because no fresh worktree restores until then.

- [Integration record](integration-record.md): every merge, conflict decision, the INT-1
  defect, the shared-ownership audit and combined evidence with executed counts.
- [Coordinator decisions](coordinator-decisions.md): one row per journal ruling S5-R1 onward.
- Member completion matrices: [BUDGET](members/budget.md), [FRONT5](members/front5.md),
  [MIR5](members/mir5.md), [PARTS](members/parts.md), [INT](members/int.md).

## Sprint gate (spec Acceptance; plan §6)

GT5 was measured on 14 October 2026 on the S3 code candidate `62af509a0` (tree `8172f3fe`),
before the owner's merge. Timing cells use N=5 at the default 16 jobs, M1 runs three times, and
M4 comes from the S3 receipt; the full record is in the [GT5 gate](gate.md). The Sprint 4 column
holds the GT4 values measured on the PR77 code candidate ([Sprint 4 record](../perf-identity-001/README.md#sprint-gate-spec-acceptance-plan-6)).
Every miss is carried under plan §5.9 to the owner and slice named below. No target or budget
was raised.

| Scenario | Sprint 4 (GT4) | Sprint 5 target | Sprint 5 measured | Verdict |
| --- | --- | --- | --- | --- |
| CLI 50k cold, prepared Std | 35.949802 s | ≤ 8 s (aspiration 5 s) | 23.551074 s [22.797574–24.634448]; jobs 1 37.595470 s | missed (MIR 9.5 s, LLVM 4.6 s, front 3.1 s; [PERF-MIR-COLD-001](../../slices/PERF-MIR-COLD-001.md), [PERF-LLVM-COLD-001](../../slices/PERF-LLVM-COLD-001.md), [PERF-FRONT-COLD-001](../../slices/PERF-FRONT-COLD-001.md)) |
| Host 50k private edit | 18.145204 s | ≤ 1 s | 10.656619 s [10.459389–11.841491]; jobs 1 10.217609 s | missed (`llvm-emit` 9.3 → 0.83 s; MIR 5.6 s and front 2.35 s remain; T5.8 carries below, [PERF-HIR-SPAN-OWNER-001](../../slices/PERF-HIR-SPAN-OWNER-001.md)) |
| Host bsum private edit | 0.652246 s | ≤ 0.3 s | 0.493775 s [0.481259–0.509159] | missed (all 45 bodies bind; [PERF-FINE-READS-001](../../slices/PERF-FINE-READS-001.md)) |
| Host bsum unchanged | 0.125417 s | ≤ 30 ms | 177.690 ms [175.336–195.273] | missed and regressed (`library-cache-hit` 2 → 33 ms; [PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md)) |
| S3 minutes | 21.428986 | ≤ 16 | 23.977762 (receipt on `62af509a0`; serial tail gone, average concurrency 11.4) | missed ([PERF-S3-WALL-001](../../slices/PERF-S3-WALL-001.md)) |
| Parity matrix (jobs 1/2/8 × fresh/incremental; bsum, 50k, corpus) | not applicable | identical | INT jobs 1/2/8 matrix ([integration record](integration-record.md)); S3 parity, partition and incremental-corpus classes passed | met |
| Corpus and native suites | S3 11,067/11,067 | green | S3 11,474/11,474, zero skips | met |
| 50k 50-cycle compacted heap after cycle 10 | +32.044916% | ≤ 5% | +27.106105% (653,411,504 → 830,525,912 bytes) | missed ([PERF-HOST-HEAP-001](../../slices/PERF-HOST-HEAP-001.md)) |
| mirWork (Production numeric policy) | 5,344,379 | exact 5,344,379 unless a ruling removes work | 5,344,379 ×3, compliant | met |
| T5.2: 50k cold front end, parse through HIR verify, jobs 8 | not measured | ≤ 1.5 s | 3.294950 s (exclusive phase sum, indicative) | missed (`sf-bind` 2.19 s, HIR verify 0.71 s; [PERF-FRONT-COLD-001](../../slices/PERF-FRONT-COLD-001.md)) |
| T5.3: 50k cold MIR, jobs 8 | not measured | ≤ 3 s | 9.628779 s (exclusive phase sum, indicative) | missed ([PERF-MIR-COLD-001](../../slices/PERF-MIR-COLD-001.md)) |
| T5.5: 50k cold LLVM, jobs 8 | 9.312736 s `llvm-emit` (host edit) | ≤ 2 s | 5.125819 s (exclusive phase sum, indicative) | missed (LLVM-F5; [PERF-LLVM-COLD-001](../../slices/PERF-LLVM-COLD-001.md)) |
| T5.5: one-body edit re-emits partitions | whole module | ≤ 2 | 1 of 128 (`partition-store-published`, every sample) | met |

Regressions against GT4 on rows without a Sprint 5 target:

| Row | GT4 | GT5 | Main change | Owner |
| --- | ---: | ---: | --- | --- |
| Host 50k cold | 0.756 s | 1.633 s | `executable-store-publish` 7 → 540 ms | [PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md) |
| Host bsum first build memory (Std prepared) | 0.159 s | 0.213 s (+34%; whole range above GT4) | `library-cache-hit` 1.9 → 33.0 ms, `library-cache-key` 0.2 → 10.9 ms, `executable-store-publish` 3.4 → 15.7 ms; allocation 16 → 145 MB | [PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md) |
| CLI bsum unchanged | 0.678 s | 0.891 s | `library-store-hit` 2 → 43 ms, `library-store-admit` 64 → 103 ms; allocation 170 → 336 MB | [PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md) |
| Host 50k edit allocation | 12.76 GB | 25.49 GB | **unattributed** | investigation row ALLOC.1 in [PERF-HOST-HEAP-001](../../slices/PERF-HOST-HEAP-001.md) |

Informative, small: CLI bsum private edit 2.984 → 3.104 s (+4%) and CLI 50k edit allocation
21.89 → 22.55 GB (+3%).

M5 pathology: independent-8000 is 1.2% slower than GT4, a missed no-regression check carried to
[PERF-PATH-001](../../slices/PERF-PATH-001.md); repeat-4096 and chained-8000 did not regress. chained-generic-8000 still fails with BND001
(RELATION-BUDGET-CAPACITY-001). Deviations: `NuGetAudit=false` was set for the build steps only
(S5-R135), and the ignored heap probe binds the `Result` that `sessionFromSnapshot` now returns.

## Member results

| Member | Tasks | Cleared head (review) | Result |
| --- | --- | --- | --- |
| BUDGET | T5.1; recorder extraction (S5-R7); LRU waits (S5-R77) | `9e1dd3f8` merge, wait repair in `a8c4b6bd` (budget-r77 r1/r2) | One `WorkerBudget` ceiling, request widths (JOBS1), ordered `Map`, permit-surrendering waits; `nativeEmissionGate` deleted; `QueryWorkRecorder` is the one collector. The flight registry was implemented and qualified but has no production caller; S5-R112 deletes it at INT. |
| FRONT5 | T5.2; front-end T5.8; R125 attribution | `2b0e1164` (front-muse r1/r2) | Bodies bind on private forks and merge in header order with canonical work replay; jobs 1/2/8 corpus 4,818×3 and IncrementalParity 360/360 at jobs 8. Whole-closure import bottom layer wired (NEW, done). R125 attributed to physical object bytes (99.63%); the repair is open. |
| MIR5 | T5.3; MIR T5.8 identity transport; INT-1 and INT-2 fixes | `c2087fac` (mir-muse r1/r2); INT-1 fix `9eb9f6cce` (REVMIR-r3 cleared); INT-2 fix `10615f5a9` | Contract components, verification, instantiation, primitive and codegen-ready stages dispatch per function with canonical replay; `MirLowered` survives identity shifts. Specialize stays serial. |
| PARTS | T5.4, T5.5, T5.7 | `3393eadb3` (parts-muse r1/r2) | Sealed `EmissionPlan` (`buk.native.partition.v2`), parallel per-partition emission, partition cache, ordered object sets; native physical authority qualified (S5-R79); T5.7 priced (CODEGEN-DEFAULT1, owner decision). |
| INT | S3 composition, console repair, seams, golden transition, T5.6 | this branch | S3 tail split into disjoint default-collection classes (S5-R12/R64); CONSOLE-CHILD-PROCESS1; shared-ownership audit; WorkerSingleFlight deleted (S5-R112); field-level golden attribution and the one recapture; full diagnostics equal to the base (0 differences over 4,791 corpus, 3,005 matrix and 23 package dumps); T5.6 documents. |

## Recorded deviations from the spec text

- **Re-entrant body demands (T5.2).** The spec says a body that demands another body awaits
  that query's single-flight result. Instead, workers are demand-free. Each body binds against a
  private fork with a private constant budget, and duplicate private computation is discarded;
  the canonical receipt replay decides. The proof is S5-R87(2) and FRONT RF-1 (equal budget
  trajectories, fingerprints and diagnostics at jobs 1/2/8). The unused flight API is removed
  under S5-R112.
- **Instantiation rounds (T5.3).** The spec asks for rounds sorted by stable application key.
  PAR.4 instead speculates in serial demand order with hit-only validation, so dense IDs, work and
  fingerprints keep the serial allocation order. This was accepted conditionally (S5-R100), and
  REVMIR-r1/r2 confirmed the equivalence (S5-R104).
- **Partition policy spelling.** S5-R3 and CS-NATIVE2-PARTITION1 named `buk.native.partition.v1`.
  PARTS raised it to `v2` when partition identity became read-complete and sliced (`121a9ca8`).
  Membership rules are unchanged; the decision row records v2 with v1 as history (S5-R113).

## Defects found and repaired at integration

Each defect was found on the combined tree. Its owner repaired it before the candidate, and
each fix carries a regression that fails without it.

| Defect | Cause | Owner | Fix | Regression |
| --- | --- | --- | --- | --- |
| INT-1 | Build-level `RequestWork` differed by width: workers recorded `mir-work` that the serial check does not charge (3,772 only at jobs 8) | MIR | `bc6b37d2b` (merged `9eb9f6cce`) | NativePartition build-level parity at jobs 1/8; aggregate fact on the INT-1 fixture |
| INT-2 | Host 50k private edit took 131 s (GT4 18 s): the `MirLowered` environment was captured per body | MIR | `fa4772c00` (merged `10615f5a9`) | MirQueryFamily, MirLoweredIdentityProduct and HirIdentityCatalog facts |
| INT-3, INT-3b, DET-F2 | Body reuse depended on width (the 50k edit bound 1 body at jobs 1 and 1,035 at jobs 8); retained replay crashed with BND003 at jobs 2/8 | FRONT (binder) | `54ae3c2a7`, `88b1a4bfe` (merged `12594972d`) | BodyReplay facts at jobs 8 inside the test; IncrementalParity at jobs 1/2/8 |
| INT-4 | Native gate checks were costly and current leaves were republished | PARTS | `33f290e2c` | NativeImage region-query count; NativePartition current-leaf counter |
| INT-5 | Gate cost on reuse rows; held-scope identity reuse re-reads the file tuple (S5-R131); the loaded identity now stores the tuple its hash was validated under (S5-R132) | PARTS, INT | `7c097934e`, `e64546217`, `50527e49b` | NativeImage held-scope observation count and changed-tuple refusal; ToolchainFileLease validated tuple |
| Final-review code findings | SCHED-F1/F2/F4/F5, LLVM-F1/F2/F6, DET-F3 | FIX-C1 | `a75d30997`..`690b3c665` | WorkerBudget, TargetMachinePool, NativePartition, WorkerEmission facts |
| Final-review P3s | Pool key separator (N1); store `current` table keyed by key ID and cleared on every non-hit outcome (recheck2 N1-N3) | INT | `9c47386f1`, `7949f1c54` | LibraryArtifactStore/Cache |
| PC-1 | A sixth inline sealed-phase golden set, outside PerfParity, was missed by the recapture | INT | `edf8af426` | StructuralFingerprintTests (classified old/new) |
| PC-2 | A runtime-helper test looked symbols up by their pre-CS-NATIVE2 names | INT | `81d7980c0` (`NativeSymbols.keyedHelper` is now the one owner) | AsyncExecution queue wrap |
| PC-3 | The prepared-Std test counted store entries without the partition entries | INT | `c108c237c` | PreparedStd, exact library and partition entries |
| PC-4 | The session measurement expected import preparation on a layer hit (FRONT5 I1) | INT | `3572c7789` | CompilerCli route assertion (hit or prepare, never both) |
| PC-5 | The borrow-matrix fsi driver called a test-only object writer; partition file naming existed three times | INT | `0cd27e303` (`NativeObjects.partitionPath`/`write`) | BorrowMatrixArtifactEngine |
| NR-1 | S3 attempt 1: `native-run` expected a single `native-spine-basic.obj` | INT | `62af509a0` | the strict partition-set check in the step itself |

## Measured-short and open rows

| Row | Owner | Current evidence | REPAIR or NEW |
| --- | --- | --- | --- |
| T5.3 50k cold MIR ≤ 3 s | MIR phase owners | GT5 9.63 s at jobs 8 (9.50 s at jobs 16); dispatch width is not the bottleneck | REPAIR within existing waves plus FINE.1 (NEW) |
| T5.2 50k cold front end ≤ 1.5 s | binder and HIR owners | GT5 3.29 s at jobs 8 (`sf-bind` 2.19 s, `sf-hir-verify` 0.71 s, `sf-hir-lower` 0.32 s) | REPAIR ([PERF-FRONT-COLD-001](../../slices/PERF-FRONT-COLD-001.md)) |
| Host 50k edit allocation 12.76 → 25.49 GB | unattributed | GT5 N=5 | investigation ([PERF-HOST-HEAP-001](../../slices/PERF-HOST-HEAP-001.md) ALLOC.1) |
| R125 compile-host heap | `LibraryCompilationMemo` physical-product retention | GT5 +27.11% (cycle 10 → max 11–50); 99.63% physical byte arrays (FRONT5 census) | REPAIR |
| No-compile reuse rows worse than GT4 (S5-R117, S5-R130) | PARTS store/memo, native image observation owner | GT5 (N=5): CLI bsum unchanged 0.891 s, host bsum unchanged 0.178 s, host 50k cold 1.633 s (`executable-store-publish` 540 ms). Earlier, after INT-5 (Repeat 1, indicative): CLI bsum unchanged 0.862 s vs 0.678 s; host bsum unchanged 0.312 s vs 0.125 s; host 50k cold `executable-store-publish` 571 ms vs 7 ms (151 leaves × gate + fsync'd entry + index append); `library-cache-hit` 31.6 ms vs 2.2 ms (R79/R80 gates per library hit and per leaf) | REPAIR + owner decision ([PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md)) |
| Dependency route ~0.17 s vs GT4 0.01 s | same | four ~3.5 ms gates per library hit plus keys | REPAIR ([PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md)) |
| Retained HIR lowering refusals on the host 50k edit (~0.46 s) | FRONT/HIR catalog owner | `MissingOwner` for span iteration (398 per edit) and `InvalidSource` for imported Std bodies; `sf-hir-lower` 786-931 ms vs GT4 332 ms | REPAIR ([PERF-HIR-SPAN-OWNER-001](../../slices/PERF-HIR-SPAN-OWNER-001.md)) |
| RF-2/P11 eager retained worker tasks | binder (`BinderNodes.ordinaryBodies`) | a warm retained request at width privately binds every body | REPAIR ([PERF-BIND-DEMAND-001](../../slices/PERF-BIND-DEMAND-001.md)) |
| S3 wall ≤ 16 min | S3 composition / suite owners | 23 min 59 s on `62af509a0` (Sprint 4: 21.4 min) | REPAIR ([PERF-S3-WALL-001](../../slices/PERF-S3-WALL-001.md)) |
| Per-body HIR (D3: H1, H3, H4) | front-end/HIR query owner | raw lowering product done; verification and admission open | REPAIR |
| Fine lookup answers and signature fan-out (F1–F5) | Body validity owner | not started | REPAIR |
| Contract/verification identity translation and environment slices (ID.3, ID.4) | MIR identity owner | `MirLowered` only | NEW |
| Content-keyed substitution (SUB.1–SUB.3) | substitution/catalog owner | not started | NEW |
| Per-instance and finer transform products (FINE.1) | MIR phase owner | not started | NEW |
| Shape pre-pass before P6 (SHAPE.1) | MirVerification | not started | REPAIR |
| Keyed work-receipt dedup (RECEIPT.1) | driver/receipt owner | not started | NEW |
| Remaining one-shot overhead (O1, ONCE.1) | front-end, binder and MIR owners | R45 recording facet done; parse/HIR/MIR remainders open | REPAIR |
| PATH remainders (O2, PATH.1, PATH.2) | binder/HIR/flow/reclaim owners | not repriced | REPAIR |
| Generic Handle sharing refusal (G1) | sharing/translation owner | not started | REPAIR |
| Genuine non-success delay-loader status (R81) | native image observation owner | refusal path, never executed | REPAIR (evidence) |
| Whole-program tables re-derived per partition (LLVM-F5) | LLVM backend (`MirTypeKeys.ofProgram` and siblings per partition) | final review S5-R121/R122; GT5 50k cold LLVM 5.13 s at jobs 8 against ≤ 2 s | REPAIR ([PERF-LLVM-COLD-001](../../slices/PERF-LLVM-COLD-001.md)) |
| `NativePartitionCache.Publish` is a production no-op (LLVM-F4) | compiler store owner | documented as a test seam; the memo's `publishObjects` is the only store writer | recorded |
| `WorkerBudget` `Active`/`Peak` kept as test instrumentation (SCHED-F5) | BUDGET | recorded exception to S5-R112's "only members src calls" | recorded |
| Explain workspace/witness lifecycle | [EXPLAIN-BORROW-QUERY-001](../../slices/EXPLAIN-BORROW-QUERY-001.md) | separate slice | REPAIR |

Follow-up slice stubs (one per priced remainder; the GT5 misses map to them as the gate table shows):

- [PERF-MIR-COLD-001](../../slices/PERF-MIR-COLD-001.md): the T5.3 cold MIR gap, FINE.1, ONCE.1, SHAPE.1.
- [PERF-MIR-IDENTITY-002](../../slices/PERF-MIR-IDENTITY-002.md): ID.3, ID.4.
- [PERF-SUBSTITUTION-001](../../slices/PERF-SUBSTITUTION-001.md): SUB.1-SUB.3.
- [PERF-RECEIPT-DEDUP-001](../../slices/PERF-RECEIPT-DEDUP-001.md): RECEIPT.1.
- [PERF-HIR-BODY-001](../../slices/PERF-HIR-BODY-001.md): D3 (H1-H4).
- [PERF-FINE-READS-001](../../slices/PERF-FINE-READS-001.md): F1-F5, G1.
- [PERF-BIND-DEMAND-001](../../slices/PERF-BIND-DEMAND-001.md): RF-2, O1.
- [PERF-HOST-HEAP-001](../../slices/PERF-HOST-HEAP-001.md): R125.
- [PERF-PATH-001](../../slices/PERF-PATH-001.md): O2, PATH.1, PATH.2.
- [NATIVE-IMAGE-DELAY-STATUS-001](../../slices/NATIVE-IMAGE-DELAY-STATUS-001.md): R81.
- [PERF-REUSE-GATES-001](../../slices/PERF-REUSE-GATES-001.md): reuse-row gate costs, batched leaf publication, gate granularity (owner decision).
- [PERF-HIR-SPAN-OWNER-001](../../slices/PERF-HIR-SPAN-OWNER-001.md): HIR catalog coverage for span iteration and imported Std bodies.
- [PERF-S3-WALL-001](../../slices/PERF-S3-WALL-001.md): S3 wall ≤ 16 min.
- [PERF-LLVM-COLD-001](../../slices/PERF-LLVM-COLD-001.md): LLVM-F5 and the T5.5 cold LLVM row.
- [PERF-FRONT-COLD-001](../../slices/PERF-FRONT-COLD-001.md): the T5.2 cold front-end row.
- [BUILD-RUNTIME-PATCH-001](../../slices/BUILD-RUNTIME-PATCH-001.md): patched .NET runtime pack (NEW; first, before new work).

## Decided output changes (one recapture, executed at `1c1d79082`)

- **CS-NATIVE2 partition transition (S5-R4).** Object and executable bytes change from the
  historical single object to the ordered partition set. ABI, `.bki`, runtime, cleanup and work
  stay exact.
- **STABLE-FUNCTION-TRANSPORT1 and SOURCE-COORDINATE-TRANSPORT1 (S5-R23/R46).** 515 metadata
  rows: 415 complete authority/body hashes change because of exactly one new field each, and
  100 are unchanged.
- **T2 import-facts goldens.** 27 rows, attributed to the same transitions (S5-R86).

INT recaptures these once, in one commit that contains nothing else, with an old/new hash table
and per-row attribution. Any delta that cannot be attributed stops the recapture. The
classification ran before the recapture ([integration record](integration-record.md#step-34-classification-before-the-recapture-int-c2)):
every MIR row is attributed to exactly the two metadata fields, and every native row is
attributed to the partition object set. With only the partition transforms applied, the LLVM
texts match base entity for entity, and the object symbol sets match too. S5-R118 adds the two
metadata fields to the decided rank form, so `t4-5` stays unchanged.
