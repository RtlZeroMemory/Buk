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
MIRQ branch from the integration branch.

> Status: in progress. Phase 2 and the final review are pending; landing commit, S3 receipt and
> the gate (measured after landing, decision GT4) are filled in when they exist.

- [Integration record](integration-record.md): every merge, conflict decision, interaction fix,
  post-merge selection and the once-only integration work (FP1 §10).
- [Coordinator decisions](coordinator-decisions.md): every ruling with its rationale.
- Member completion matrices: [AUDIT](members/audit.md), [SYNTAX](members/syntax.md),
  [DIAG](members/diag.md), [MIRID](members/mirid.md), [SYMBOLS](members/symbols.md),
  [SCC](members/scc.md), [PATH](members/path.md), [FRONT](members/front.md),
  [DRIVER](members/driver.md); FRONT2 and MIRQ pending.

## Sprint gate (spec Acceptance; plan §6)

Measured after landing (decision GT4), as Sprints 1–3 were (GT1, GT2, GT3). Member and
integration numbers are indicative (shared machine).

| # | Gate | Baseline (`8c1767cb`) | Sprint 1 (GT1) | Sprint 2 (GT2) | Sprint 3 (GT3) | Sprint 4 target | Sprint 4 result |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 1 | Comparator on every pinned program and edit script | — | — | — | — | passes | pending (phase 2; AUDIT's comparator passes on the phase-1 tree) |
| 2a | Host: 50k private edit | — | — | 33.27 s | 18.97 s | ≤ 4 s (LLVM one module) | measured after landing (GT4); see R9 below |
| 2b | Host: bsum private edit | — | — | 0.999 s | 0.789 s | ≤ 0.5 s | measured after landing (GT4) |
| 3 | Memory plateau over 50 edit/revert cycles | — | — | — | — | plateau | measured after landing (GT4) |
| 4 | Decided one-time changes only | — | — | — | — | ID1, DS1, CS-NATIVE2, MIR renumbering | phase 1: [FP1 re-capture](integration-record.md#10-fp1-re-capture-and-phase1-baseline-rulings-r8-r90-r91) and the full-diagnostics comparison; final: pending |
| 5 | mirWork (Production), carried from GT3 | 9,655,514 | 6,983,797 | 6,983,797 | 5,925,947 | ≤ 5.5M | phase 1: 5,344,379 (SCC, T4.11(a)); final measured after landing |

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
| T4.7 (c), (d); T4.9 | FRONT2 | pending | |
| T4.8, T4.11(b), T4.11(e) | MIRQ | pending | |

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
- Measured-short remainders and phase-2 results: pending.
