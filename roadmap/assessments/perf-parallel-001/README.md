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

> Status: **integration in progress.** Combined-tree defects found at integration and repaired
> by their owners before the candidate: INT-1 (job-dependent `mir-work` in build-level partition
> parity; MIR, `9eb9f6cce`), INT-2 (host 50k private-edit MIR regression, 131 s at jobs 1
> against GT4's 18 s; MIR-INT2, `10615f5a9`), INT-3 (body reuse dependent on job width; the host
> 50k edit bound 1 body at jobs 1 and 1,035 at jobs 8; FRONT-INT3 `12594972d`) and the final-review code
> findings (FIX-C1, `690b3c665`; PARTS-INT4 `c248795c3`). The full
> pre-check, S3 and GT5 follow the last merge. All merges are in; the one recapture is
> [executed](golden-transition/README.md), and the post-merge proof is in the
> [integration record](integration-record.md). The rows below say `pending GT5` until they are
> measured. The text "landed through PR #78" elsewhere describes the state after the owner's merge.

- [Integration record](integration-record.md): every merge, conflict decision, the INT-1
  defect, the shared-ownership audit and combined evidence with executed counts.
- [Coordinator decisions](coordinator-decisions.md): one row per journal ruling S5-R1 onward.
- Member completion matrices: [BUDGET](members/budget.md), [FRONT5](members/front5.md),
  [MIR5](members/mir5.md), [PARTS](members/parts.md), [INT](members/int.md).

## Sprint gate (spec Acceptance; plan §6)

GT5 has not been measured. The Sprint 4 column holds the GT4 values measured on the PR77 code
candidate ([Sprint 4 record](../perf-identity-001/README.md#sprint-gate-spec-acceptance-plan-6)).

| Scenario | Sprint 4 (GT4) | Sprint 5 target | Sprint 5 measured | Verdict |
| --- | --- | --- | --- | --- |
| CLI 50k cold, prepared Std | 35.949802 s | ≤ 8 s (aspiration 5 s) | pending GT5 | pending |
| Host 50k private edit | 18.145204 s | ≤ 1 s | pending GT5 | pending |
| Host bsum private edit | 0.652246 s | ≤ 0.3 s | pending GT5 | pending |
| Host bsum unchanged | 0.125417 s | ≤ 30 ms | pending GT5 | pending |
| S3 minutes | 21.428986 | ≤ 16 | pending S3 | pending |
| Parity matrix (jobs 1/2/8 × fresh/incremental; bsum, 50k, corpus) | not applicable | identical | pending (INT step 3) | pending |
| Corpus and native suites | S3 11,067/11,067 | green | pending pre-check/S3 | pending |
| 50k 50-cycle compacted heap after cycle 10 | +32.044916% | ≤ 5% | pending GT5 | pending |
| mirWork (Production numeric policy) | 5,344,379 | exact 5,344,379 unless a ruling removes work | pending on final tree | pending |
| T5.2: 50k cold front end, parse through HIR verify, jobs 8 | not measured | ≤ 1.5 s | pending GT5 | pending |
| T5.3: 50k cold MIR, jobs 8 | not measured | ≤ 3 s | indicative MIR-exclusive 10.2 s (MIR member, shared machine) | expected miss; pending GT5 |
| T5.5: 50k cold LLVM | 9.312736 s `llvm-emit` (host edit) | ≤ 2 s | pending GT5 | pending |
| T5.5: one-body edit re-emits partitions | whole module | ≤ 2 | 1 (PARTS build-level counter) | pending GT5 confirmation |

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

## Measured-short and open rows (to be finalised after GT5)

| Row | Owner | Current evidence | REPAIR or NEW |
| --- | --- | --- | --- |
| T5.3 50k cold MIR ≤ 3 s | MIR phase owners | indicative 10.2 s at jobs 8; dispatched stages are not yet the bottleneck | REPAIR within existing waves plus FINE.1 (NEW) |
| One-body edit binds 1 of 4,619 bodies at 50k | binder sharing/current owner | 1,438 binds, 3,181 replays at jobs 8; outputs equal; identical at the pre-T5.2 base | REPAIR |
| RF-2 retained route builds every worker task early | binder (`BinderNodes.ordinaryBodies`) | priced; correctness unaffected | REPAIR |
| R125 compile-host heap | `LibraryCompilationMemo` physical-product retention | +31.52% reproduced; 99.63% physical byte arrays | REPAIR |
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
| Whole-program tables re-derived per partition (LLVM-F5) | LLVM backend (`MirTypeKeys.ofProgram` and siblings per partition) | final review S5-R121/R122; priced at GT5 against the 50k cold LLVM row | REPAIR |
| `NativePartitionCache.Publish` is a production no-op (LLVM-F4) | compiler store owner | documented as a test seam; the memo's `publishObjects` is the only store writer | recorded |
| `WorkerBudget` `Active`/`Peak` kept as test instrumentation (SCHED-F5) | BUDGET | recorded exception to S5-R112's "only members src calls" | recorded |
| Explain workspace/witness lifecycle | [EXPLAIN-BORROW-QUERY-001](../../slices/EXPLAIN-BORROW-QUERY-001.md) | separate slice | REPAIR |

Follow-up slice stubs (one per priced remainder; GT5 misses add rows after the gate):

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
