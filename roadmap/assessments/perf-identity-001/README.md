# PERF-IDENTITY-001: Sprint 4 record

This is Sprint 4 of the [compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-IDENTITY-001.md)). It makes every identity that crosses a product
boundary stable (ID1, ID1b, CS-NATIVE2's symbol half, function-local MIR numbering), makes
diagnostic selection canonical (DS1), and starts the front end and MIR as demand-driven query
families whose cache unit is the module and whose compute unit is the body. Execution stays
serial (Sprint 5 parallelizes the same graph). It ran from 11 October 2026 as one integration
wave: phase 1 members AUDIT, SYNTAX, DIAG, MIRID, SYMBOLS, SCC, PATH, FRONT and DRIVER branched
from `68061041` and were merged `--no-ff` into `slice/perf-identity-001` (PHASE1 MERGED
`737476b3`, PHASE1 BASELINE `11252dda` after the FP1 re-capture); phase 2 members FRONT2 and
MIRQ branched from the integration branch and are merged. The Once source
checkpoint was `1d272814e6937378d53aaf2165600dde8fa0d764`; Once measurements and
diagnostics used the pushed records checkpoint `3911f37b6b758a1119f2cba6339da3b63260a0ec`.

> Status: Source repair checkpoint `22e0f2ce` has complete owning proof:
> **1,048/1,048**, zero skips, and Production mirWork **5,344,379**
> ([final repair evidence](integration-record.md#23-final-repair-owning-proof)).
> Exact code candidate `a0be1b5c01eb86037b26433b912cb4c9291f2c4c`, tree
> `98149b27125db985f8eab261abde1830f2fa5d46`, passed the corrected authorized
> full pre-check **11,067/11,067**, three independent final-r2 Tier C surfaces,
> and authentic S3 **11,067/11,067**, zero skips, all ten steps passed.
> [GT4](gate.md) is measured on that candidate before owner merge under R108:
> comparator/output and carried mirWork gates are met; both host edit-time gates,
> pathology no-regression and the 50k/50-cycle heap criterion are missed.
> The Tier A review of these four records passed (`gate-records-r2.md`, clear). [PR77](https://github.com/RtlZeroMemory/Buk/pull/77)
> is an owner review/merge candidate; “landed through PR77” elsewhere describes
> the state after merge. All earlier failed executions remain preserved.

- [Integration record](integration-record.md): every merge, conflict decision, interaction fix,
  post-merge selection and the once-only integration work (FP1 §10).
- [Coordinator decisions](coordinator-decisions.md): code-candidate snapshot R0–R124 with rationale; postqualification R125 is recorded in GT4 and the four-path amendment below.
- [Measured GT4 record](gate.md): all 35 timing cells, raw paths, route/counter evidence, S3, pathology, heap, setup failures and environment deviations.
- Member completion matrices: [AUDIT](members/audit.md), [SYNTAX](members/syntax.md),
  [DIAG](members/diag.md), [MIRID](members/mirid.md), [SYMBOLS](members/symbols.md),
  [SCC](members/scc.md), [PATH](members/path.md), [FRONT](members/front.md),
  [DRIVER](members/driver.md), [FRONT2](members/front2.md), [MIRQ](members/mirq.md).
- [Final diagnostic classifications](diagnostic-classification.md), including every
  head-only case and reused-baseline provenance.

## Sprint gate (spec Acceptance; plan §6)

GT4 was measured on the exact S3 code candidate before owner merge under R108
(superseding earlier after-landing timing). The full 18-scenario comparison uses
tracked GT1–GT3 history. Current timings are N=5 medians with min–max ranges;
displayed allocation values retain all-sample arithmetic telemetry with the
host metric limitation disclosed below. M1 uses three deterministic runs.
Member/integration timings in later sections remain historical indications on
a shared machine. The
[full record](gate.md) retains all 35 M2/M3 cells, raw locations and routes.
Timing units are seconds, allocation is decimal GB, S3 is minutes. “Unavailable”
in historical columns means no like-for-like row, not zero. No historical image was rebuilt.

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

Prepared-Std differs from historical bsum cold builds with Std from source
(baseline 10.17 s; GT1 8.11 s). Host cold/dependency-warm/prepared cells may use
warmed memory products and establish no fresh CLI cold speed. GT1 has no S3
receipt: its 14.9-minute quiet test step cannot fill end-to-end S3. GT2 host rows
were measured after Sprint 3 on Sprint 2 compiler `efbff990` with the landed
T3.16 route; no like-for-like GT2 host allocation is supplied in tracked history.
Every historical window retains its environment and route limits.

Exact host bsum private edit is **652.2457 ms [607.3798–696.7717]**, rounded above
to 0.652246 s. Host 50k edit is **18.145204 s [17.944817–18.5183737]**. Every
50k edit binds 1/replays 4,215, lowers 1 and verifies 389 (388 transient); bsum
binds 45/lowers 82/verifies 125 (72 transient). Own-package private/public and 50k
edits compile their own product with zero root executable-product memory/store
hits. Kernel `std-private-edit` instead compiles Kernel and permits root-product
early cutoff: all five `std-candidate-std-private-edit-r1` through `r5` CLI rows
have `executable-store-hit.calls=1`; all five corresponding host rows have
`executable-cache-hit.calls=1`. All ten have `library-store-miss.calls=1`,
`llvm-emit.calls=1`, counter `link-store-miss=1` and `link-execute.calls=1`;
host rows bind 279/lower 287/verify 294 (43 transient). The root executable
product is reused from store (CLI) or memory (host), then the final executable
is relinked. These dependency-edit rows do not claim root recompilation.

**Allocation limitation:** host `buk-50000-candidate-missing-output-r3` has
`gcAllocatedBytes=-27,644,485,232`, valid timing 657.8288 ms, PID 48636 and
successful generated-model native exit 42/stdout `98021`. Timing/output N=5
remains valid; allocation has only 4/5 nonnegative values and its reliable
aggregate is **unavailable** in the [full timing table](gate.md#routes-all-timing-cells-and-runtime-counters).
Raw r1–r5 allocation bytes are 402,218,504; 402,222,424; −27,644,485,232;
402,222,392; 402,223,256. All-five arithmetic median 402,222,392 bytes
(0.402222392 GB, rounded 0.402222) is reproducible but unqualified; min/max are
−27,644,485,232/402,223,256 bytes. No filtered replacement median is supplied,
and valid timings/zero invalid timings do not clear allocation telemetry.
M2/M3/M5 top-level metric scans found no other negative value.

Host 50k **edit** allocation keeps its all-five arithmetic median
12,755,007,912 bytes and range 12,755,001,352–40,801,700,136, including the positive
round 3 outlier. This is informative telemetry with interpretation limited by
the same run's anomaly, not an independently reliable allocation qualification.
No causal relationship between that outlier and the negative missing-output
sample is established. Every raw sample and original summary/write-up remains
preserved; timing/history, mirWork, M5 and heap targets/verdicts are unchanged.

**Timing attribution (§5.9):** 50k `llvm-emit` 9.312736 s alone exceeds 4 s;
T5.4/T5.5 own partitioned emission/object reuse and T5.7 prices codegen. Selected
front-end spans total 2.0334704 s, selected MIR spans 5.2265387 s, link 0.0680592 s.
These phase medians overlap (`phaseSplitExact=false`) and are not an exact wall
partition. Query/replay, HIR, identity translation and instance/transform costs
remain priced in T5.8. No causal historical ratio, unmeasured saving or raised
target is claimed.

### Post-review fix (PR 77 review)

The independent PR 77 A/B showed that the one-shot CLI and pathology slowdowns
were caused by the sprint: the MIR query families were keyed and recorded in
request executors that retain nothing (10,446 family queries in one 50k edit,
zero hits). Fix commit `06577e78` keys them only on retained executors; a
request executor computes them in place with identical work (Production mirWork
5,344,379). Indicative A/B, base `a0be1b5c` → fix, same machine, N=3/N=2
medians: bsum private edit 2.92 → 2.72 s, 50k edit 32.71 → 31.39 s, 50k cold
35.08 → 33.80 s, repeat-4096 1.02 → 0.95 s, independent-8000 2.90 → 2.79 s.
This is not a re-measured gate: the GT4 numbers stay as measured on `a0be1b5c`,
M5 stays missed, and the remaining one-shot overhead is priced in
PERF-PARALLEL-001 T5.8 ([gate record](gate.md#post-review-fix-pr-77-review)).
The fix `06577e78` was qualified by the focused set 2,697/2,697, corpus
4,819/4,819, numeric-policy 5,344,379 (0 violations), one full suite exactly as
the pre-check runs it (`BUK_VERIFY=shadow-assert`, `test -Affected
-AllowFullSuite`) 11,068/11,068 (TRX
`k3nig_NULLPTRXDE_2026-10-12_20_58_28_net10.0.trx`), and an independent recheck
(`pr77-perf-r2`, clear). S3 was not rerun: the S3 receipt covers code candidate
`a0be1b5c`, not the merged tree. Known one-shot tradeoff: repair and explain
candidates on a non-retained session no longer reuse MIR products across
candidate requests (unpriced; this matches the binder's retained-only rule).

### M5 and the completed heap gate

All four fixtures ran at N=5. The three successful fixtures are slower than GT3
in the observed windows, so the no-regression check is **missed**:

| Fixture | GT1 | GT2 | GT3 | GT4 median [min–max], seconds | Outcomes | Verdict |
| --- | ---: | ---: | ---: | --- | --- | --- |
| repeat-4096 | 0.96 | 0.99 | 0.90 | 1.108625 s [1.059104–1.206421] | ok ×5 | observed regression |
| chained-8000 | 44.57 | 41.62 | 6.66 | 7.449487 s [7.250062–7.716377] | ok ×5 | observed regression |
| independent-8000 | 3.59 | 3.57 | 2.58 | 3.007407 s [2.967680–3.032897] | ok ×5 | observed regression |
| chained-generic-8000 | unavailable | unavailable | 46.09 (crash ×5) | 11.539247 s [11.352156–11.818095] | crash ×5 | known failure; no successful runtime claim |

Chained-generic fails with CMP001 exit 2 and BND001 relation-budget refusal in all
five runs, owned by RELATION-BUDGET-CAPACITY-001. Faster failure is not a
compilation/runtime pass. Timing/PATH repricing stays at existing T5.8 and
T5.2/T5.3 (codegen T5.7 as needed); raw errors and ranges remain in the gate.

The heap probe completed all **50** 50k edit/revert cycles in one production
`NativeBuild.buildWithSessionMeasured` route, PID 34564, one retained
LibraryMemo/workspace, server GC, default product capacity 64 and workspace
capacity 4. Every edit/revert executable matched model stdout/exit; all edits
physically compiled and all reverts used permitted physical hits. Each cycle
ended with LOH CompactOnce, forced blocking compacting gen-2 collection,
finalizer wait, a second identical collection and `GetTotalMemory(false)` while
the memo stayed live. Query entries stayed 14,481/14,482 with zero stale/dirty
entries and active observations. Heap grew **+110,986,208 bytes (+32.044916%)**
after cycle 10, from 346,345,760 to maximum cycles 11–50 457,331,968 bytes. The
unchanged **≤5%** criterion is missed. Probe exit 1 is the completed criterion failure,
not an infrastructure abort. Four-body HostTests cannot fill this 50k row.

### Qualification and protocol limits

Authentic receipt/TRX are named in [GT4](gate.md#evidence-and-environment):
receipt SHA-256 `d2cdc5cf2559c629208bb014ac86cea49172b8907d2206d199e838c626a50734`,
final Tier C report SHA-256 `69b10587523320912569e4532013cd47497f7205dd2a21f28f1958074cc50765`.
M4 uses receipt interval **1285.739152 s = 21.4289858667 min**, not wrapper
1291.3260618 s or separately timed 34.0722142 s pre-S3 grants. There is no Sprint 4
S3 target. All 74 selected comparator/parity/host/retention S3 outcomes passed.
M1 is compliant over 39 sources, zero violations, mirWork 5,344,379 and distinct
work 1,019,595 ×3; wall median 22.6282033 s.

Machine: uncapped Ryzen 7 9800X3D, 8 cores/16 threads, Windows 11 Pro 26200,
SDK 10.0.303, LLD 21.1.8. Every step had fresh pre-step CPU <10%, free S3 slot
and no active Buk build/test/host. Free commit missed the requested 16 GiB:
M0–M5 snapshots 9.5960–11.3610 GiB, heap before/after 10.1394/9.3018 GiB.
Unrelated resident dotnet/MSBuild PID 34000 remained, with idle checks retained;
heap pre-step delta 0.015625 CPU seconds/4 seconds. Heap CPU 2% before/12% after;
after-step readings are not preconditions. Private stores and inherited
environment checks are retained. This is measured evidence with disclosed
deviations, not fully strict protocol compliance or causal historical comparison.

All failed setup is preserved and excluded: scratch compile errors, wrong RID,
relocated graph-grant refusal, missing compiler dependency manifest and native
lookup failures. Final probe identities are exact candidate assemblies/native/
dependencies. Pre-validation metadata is explicitly INVALID and superseded by
actual final hash checks; failed setup is not measured cycles or a pass.

The `lang.compiler-feedback-throughput` ledger stays **implemented**. Its
blocker, first written at the **12 October 2026 code-candidate pre-qualification
checkpoint**, now records the completed executions (pre-check, three Tier C
reviews, S3 11,067/11,067, GT4 measured) and the GT4 misses carried to
PERF-PARALLEL-001 T5.4/T5.5/T5.7/T5.8. Measured misses and priced carries remain
open. No ledger promotion to validated occurs.

## Member results

| Task | Member | Disposition | Measured (indicative unless exact) |
| --- | --- | --- | --- |
| T4.1 (a) leak audit, (b) incremental parity comparator | AUDIT | done | IncrementalParity 26/26; 50k scale case 1/1 |
| T4.2 file-relative syntax products | SYNTAX | done | rebase oracle over 91 packages (`t4-2.json`); reuse 100% of unchanged files |
| T4.3 ID1 names and keys (with ID1b, C3–C5) | SYNTAX | done | Std `.bki`: 40 ID1 rows, 20 ID1b reorderings, 27 C5 positions; 0 diagnostics changes; longest generated key 125 characters |
| T4.4 DS1 canonical diagnostic selection | DIAG | done | corpus 45/4,756 outputs changed (11 point, 1 rule, 33 witness), matrix 48/3,005 (see below) |
| T4.5 function-local MIR numbering, per-function work | MIRID | done | renaming pass 37 ms (1.2% of SemanticGeneric); objects, executables and `.bki` identical |
| T4.5 `MirFunction` stable key; T4.6 CS-NATIVE2 symbol half | SYMBOLS | done | LLVM texts identical after rename normalization; objects +4.2%, `llvm-emit` +2.7% |
| T4.7 phase 1 (a) fact inventory and binder nodes, (b) overlay interner | FRONT | done | 4,756/4,756 diagnostics byte-identical; `sf-bind` cold +3%, edit +7–14% (owners carried to FRONT2) |
| T4.7 item 6 one driver; T4.10 import environment | DRIVER | done; T4.10 `measured-short` | outcome diff vs parent empty over 4,756 files |
| T4.11(a) contract inference per SCC | SCC | done | mirWork 5,925,947 → 5,344,379 (−9.8%; ≤ 5.5M met on the branch) |
| T4.11(c), T4.11(d) | PATH | T4.11(d) exponent met; chained 8,000 and `sf-hir-verify` `measured-short` | chained-generic exponent 1.84 → 0.88; chained 8,000 8.95 → 8.43 s; `sf-hir-verify` 943 → 813 MB |
| T4.11(f), T4.11(g) | DIAG | done | host `link-execute` 608 → 88.5 ms |
| T4.7 (c), (d); T4.9 | FRONT2 | exact stage-1 replay done; finer granularity measured-short | combined actual host 50k binds1/replays4,215 of4,216 in every N=5 sample; complete body-state/range/authority/policy oracles pass. HIR/fine dependencies/import bottom-layer work carried |
| T4.8, T4.11(b), T4.11(e) | MIRQ | stages1/3/4 done; stage2/5 and shape ordering carried | combined host 50k lowers1/verifies389 (388transient); SCC equal-contract edit infers1 versus3 for contract change; registry own-SCC reader repair passes both orders/kinds. Dense/range shifts miss safely |

The combined frozen selections passed 7,851/7,851 after the second merge,
2,954/2,954 after R113 and 499/499 after R97 wiring. FRONT2 coverage has
2,414 direct names plus four intentional MIRQ replacements, all executed;
zero unexplained omissions. R113's old 11/15 and canceled-publication 0/1
failures remain recorded; fixed 80 Query tests include 17 scope rows. R115's
old 0/3 and fixed 3/3 remain in FRONT2's matrix. Original historical evidence
is retained, including invalid or failed runs; compilation is not runtime proof.

## Combined indication and T4.10 re-pricing

At pushed `3911f37b`, grants then Production strict numeric policy passed:
39 sources, zero violations, exact mirWork 5,344,379. Candidate-only ordinary
ViaHost used N=5 plus a discarded round0, private stores and the heavy wrapper:
`scale -ViaHost -OrdinaryBuilds -Sizes 50000 -Repeat 5 -SkipRust`.
Raw `.buk/int/g6-viahost/results.json`, summary `.buk/int/g6-host-summary.json`;
source/identity hashes, all samples and serving-host PIDs are retained.

| Edit | Median ms | Range ms | Median allocated bytes | Actual counters in every sample |
| --- | ---: | ---: | ---: | --- |
| 50k | 20,721.2358 | 19,882.5671–20,838.2530 | 12,751,169,232 | bind1/replay4,215; lower1; verify389,388transient |
| bsum private | 675.5431 | 665.1919–741.4637 | 488,920,000 | bind45; lower82; verify125,72transient |

No historical host A/B was executed (R109); no SessionEdits/BaselineCompiler
route or historical image build was used. Cold/unchanged host cells can use
physical hits; the edited rows require actual compile work and distinct edits.
Phase groups may overlap (`phaseSplitExact=false`), so they are not an exact
wall partition. Owned hosts stopped and R13 released before diagnostics.

T4.10 current import preparation was re-priced from these same ordinary edit
reports: 50k median36.3800ms [22.3629–75.8527], bsum37.0536
[29.6076–37.3766]. Historical R64's warm in-process prices were about51/12ms
in a different window; no before/after speed ratio is supported. Current 50k
exclusive medians: wire closure22.7088ms, declarations6.9123, wire merge3.2337,
type catalog1.9454; bsum21.0592/5.4651/4.1895/1.5756. The duplicate root
`import-parse` has zero calls (DRIVER's removed row); active authenticated
preparation remains. Whole preparation is an upper bound, not isolated bottom-
layer savings. The unused ImportLayer API is deleted; its actual bottom-layer
wiring is a priced NEW mechanism. T4.10 remains measured-short.

## Decided output changes

- **ID1, ID1b, C5** (SYNTAX): closure/defer keys and names, take-failure and constraint order,
  file-relative capsule positions; `.bki` bytes and private symbols change once.
- **CS-NATIVE2 symbol half** (SYMBOLS): private symbols and literals named from stable keys;
  objects and executables change once.
- **MIR renumbering** (MIRID) and MIR stable keys (SYMBOLS): sealed-MIR fingerprints change once.
- **DS1 first-error changes** (DIAG): listed in the [DIAG matrix](members/diag.md) and the
  integration record's full-diagnostics comparison.
- **Defect fixes** R63 and R83 (FRONT): listed in the [FRONT matrix](members/front.md).
- **DK1** (DRIVER): capacity key text; **QC1**: capacity independent of query granularity.

## Findings carried to later sprints

- Bug stubs: [BUILD-FFI-TREATY-001](../../slices/BUILD-FFI-TREATY-001.md) (possible trust gap,
  owner priority), [BUILD-SYNTAX-CAPACITY-001](../../slices/BUILD-SYNTAX-CAPACITY-001.md) (R51),
  [APPLICATION-KEY-LENGTH-001](../../slices/APPLICATION-KEY-LENGTH-001.md),
  [CLOSURE-RAW-VIEW-EVIDENCE-001](../../slices/CLOSURE-RAW-VIEW-EVIDENCE-001.md) (R78); a second
  CGN004 repro on [ASYNC-GENERIC-CLOSURE-FRAME-001](../../slices/ASYNC-GENERIC-CLOSURE-FRAME-001.md);
  [GENERIC-FAILS-HEADER-ORDER-001](../../slices/GENERIC-FAILS-HEADER-ORDER-001.md) fixed here (R63).
- Follow-ups: [NR1-TYPE-AWARE-001](../../slices/NR1-TYPE-AWARE-001.md) (R35, R69);
  PERF-PARALLEL-001 T5.7 development-build codegen cost (R73).
- Existing phase-2 carries are priced with explicit REPAIR/NEW verdicts in
  [PERF-PARALLEL-001 T5.8](../../slices/PERF-PARALLEL-001.md#t58-priced-sprint-4-carries).
  The [EXPLAIN-BORROW-QUERY-001](../../slices/EXPLAIN-BORROW-QUERY-001.md) second
  carry records reachable-build versus all-materialized explain applications,
  requires today's complete-output golden first and keeps one witness/render owner.
  R97 is complete and has no candidate-wiring carry. No confirmed wrong-code
  acceptance, weaker verifier or increased budget is deferred.
- New ledger evidence and unchanged-state parse evidence were reconciled with
  actual completed pre-check/S3 names; `.buk/int/evidence-claims.json` maps exact
  passing names. The frozen ledger remains implemented as dated above.

### R125 priced retention repair assignment

Postqualification R125 assigns the measured **+110,986,208-byte** heap remainder
to existing **PERF-PARALLEL-001 T5.8**, at **LibraryCompilationMemo physical-product
retention** (T4.9 follow-up): **REPAIR** of retention ownership/representation.
The [Sprint 4 spec amendment](../../slices/PERF-IDENTITY-001.md#r125-priced-retention-repair-assignment)
is the tracked priced assignment within four authorized records paths; the
later-slice spec and code-candidate coordinator snapshot are not edited. The
snapshot covers **R0–R124**; [GT4](../../../development/decision-log.md) records R125.

Attribute retained bytes and repair the owning representation while preserving
default product capacity **64**, workspace capacity **4**, exact authority/
admission, outputs, work/capacity, parent backing, cleanup and physical-hit
policy. Repeat original **50k/50-cycle ≤5% post-cycle-10** compacted-heap gate,
with eviction beyond existing capacity and cancellation/failure cleanup. No
smaller cap, cache disabling, source/workload/GC tuning, weaker oracle or budget increase.

Root object **2,750,223 bytes**, fixed queries **14,481/14,482**. Nine library
products plus 51 root versions (**60 successful products**) are inferred from
complete telemetry and existing below-capacity behavior, not a runtime table
census or profiled heap attribution. Bounded warming is a hypothesis, not a
leak finding or waiver. Timing/PATH repricing stays T5.4/T5.5/T5.7/T5.8
(T5.2/T5.3 as appropriate); second Explain stays its own slice; R97 has no carry.
