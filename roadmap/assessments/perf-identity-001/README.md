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

> Status: The single final-review repair batch has complete owning proof at source
> `22e0f2ce`: **1,048/1,048**, zero skips, and Production mirWork **5,344,379**
> ([final repair evidence](integration-record.md#23-final-repair-owning-proof)).
> Once evidence and every earlier failed execution remain preserved. PR77 is a
> [draft candidate](https://github.com/RtlZeroMemory/Buk/pull/77). Final pre-check,
> three Tier C reviews, S3 and quiet-machine GT4 remain pending. R108 requires
> S3 and GT4 on the exact code candidate, followed by docs-only gate records and
> Tier A review, before the owner's merge. “Landed through PR77” in the lane/spec
> texts describes the state after that merge; it does not claim the draft is merged.

- [Integration record](integration-record.md): every merge, conflict decision, interaction fix,
  post-merge selection and the once-only integration work (FP1 §10).
- [Coordinator decisions](coordinator-decisions.md): every ruling with its rationale.
- Member completion matrices: [AUDIT](members/audit.md), [SYNTAX](members/syntax.md),
  [DIAG](members/diag.md), [MIRID](members/mirid.md), [SYMBOLS](members/symbols.md),
  [SCC](members/scc.md), [PATH](members/path.md), [FRONT](members/front.md),
  [DRIVER](members/driver.md), [FRONT2](members/front2.md), [MIRQ](members/mirq.md).
- [Final diagnostic classifications](diagnostic-classification.md), including every
  head-only case and reused-baseline provenance.

## Sprint gate (spec Acceptance; plan §6)

GT4 runs on the S3 code candidate before owner merge under R108 (superseding
the earlier after-landing timing). Member and integration numbers remain
indicative on a shared machine; neither their counters nor their timing is a
quiet-machine M2/M3 gate receipt.

| # | Gate | Baseline (`8c1767cb`) | Sprint 1 (GT1) | Sprint 2 (GT2) | Sprint 3 (GT3) | Sprint 4 target | Sprint 4 result |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 1 | Comparator on every pinned program and edit script | — | — | — | — | passes | combined retained ordinary/aggregate scripts, both 50k pins and negative oracle self-tests pass; final pre-check/S3 pending |
| 2a | Host: 50k private edit | — | — | 33.27 s | 18.97 s | ≤ 4 s (LLVM one module) | quiet-machine GT4 on S3 code candidate pending; indicative20.72s, see R9 below |
| 2b | Host: bsum private edit | — | — | 0.999 s | 0.789 s | ≤ 0.5 s | quiet-machine GT4 pending; indicative0.676s |
| 3 | Memory plateau over 50 edit/revert cycles | — | — | — | — | plateau | four-body regression passes (+0.0751% after cycle 10); 50k/50-cycle protocol row not measured yet, belongs to GT4 |
| 4 | Decided one-time changes only | — | — | — | — | ID1, DS1, CS-NATIVE2, MIR renumbering | [FP1 re-capture](integration-record.md#10-fp1-re-capture-and-phase1-baseline-rulings-r8-r90-r91); final diagnostics exactly 45 corpus +48 matrix DS1 changes versus 68061041, 0 phase-2 or package differences; phase-2 goldens unchanged |
| 5 | mirWork (Production), carried from GT3 | 9,655,514 | 6,983,797 | 6,983,797 | 5,925,947 | ≤ 5.5M | combined strict numeric policy 5,344,379, distinct 1,019,595; exact unchanged phase-2 value, −581,568 versus Sprint 3; protocol M1/S3 still pending |

**R9 (50k attribution).** At `2f25b663` the host 50k private edit is 18.97 s: `llvm-emit` 8.32 s
(one LLVM module, fully re-emitted by every edit), `sf-mir-instantiate` 4.92, `sf-bind` 2.33,
`sf-mir-lower` 1.40, `sf-hir-verify` 0.50, `sf-mir-primitive` 0.47, `link-execute` 0.34 s. With
LLVM one module in this sprint, ≤ 4 s cannot be met while `llvm-emit` alone is 8.3 s; that cost is
owned by PERF-PARALLEL-001 T5.4/T5.5 (and priced by its T5.7). This sprint removes the front-end and
MIR share as far as its mechanisms reach and reports the row with this attribution.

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
- All actual phase-2 carries are priced with explicit REPAIR/NEW verdicts in
  [PERF-PARALLEL-001 T5.8](../../slices/PERF-PARALLEL-001.md#t58-priced-sprint-4-carries).
  The [EXPLAIN-BORROW-QUERY-001](../../slices/EXPLAIN-BORROW-QUERY-001.md) second
  carry records reachable-build versus all-materialized explain applications,
  requires today's complete-output golden first and keeps one witness/render owner.
  R97 is complete and has no candidate-wiring carry. No confirmed wrong-code
  acceptance, weaker verifier or increased budget is deferred.
- New ledger evidence and the unchanged-state parse evidence are mapped to
  exact passing names in `.buk/int/evidence-claims.json`. The coordinator
  reconciles them with actual final pre-check and S3 names before clearance.
