# BORROW-PRECISION-001 RESIDUALS member: completion matrix

Member of [BORROW-PRECISION-001](../../../slices/BORROW-PRECISION-001.md) (T4.2, T4.5, CRS1 and v11
under BP-R101), branch `slice/borrow-precision-residuals-001`, base `ffe430cce` (the soundness bundle
tip), MERGE-BASE `728524c42` (EXITS T2.12b). Design note: [residuals-design.md](residuals-design.md).
Verdict moves are reported against `ffe430cce` (BP-R38). Census updates are made only by
[residuals-census.py](residuals-census.py).

States: `open`, `in-progress`, `done` (evidence named), `verdict` (REPAIR/NEW given, ruling named).

Probe tool: `.buk/res/probe-run.sh <base|cand> <case>` (ignored; one single-module package, private
cache, native and `poison-quarantine-v1` runs when accepted). Base is the soundness-integration build of
`ffe430cce`.

## T4.2 REPAIR versus NEW (out-of-programme census rows; rulings BP-R115, BP-R133)

| Row | Census key(s) | base / branch | Verdict | State |
| --- | --- | --- | --- | --- |
| R1 | `g2b2/rr15b-generic-iterator-pull`, `rr15d-generic-iterator-first-item` | SEM202 / SEM202 | REPAIR (associated-relation forwarding inside today's contract) | repair in progress: BORROW-PRECISION-REPAIRS-001 (BP-R133) |
| R2 | `g10b2/g10b2-overwritten-in-block-valid` | SEM351 / SEM351 | REPAIR (flow-sensitive `storesLocalAllocation`, body-local) | repair in progress: BORROW-PRECISION-REPAIRS-001 |
| R3 | `g2b3/fr03-failure-payload-take`, `fr03-c04-p51-stringmap-failure-payload` | SEM351 / SEM351 | NEW: no failure relation atom; owner FN3 stage 2 (design-gated decision row); Std impact: failure payloads holding an argument view | verdict |
| R4 | `g1c/ie40-scope-fail-span-read-after` (BP-R115: the escape cell is RESIDUALS') | SEM351 / SEM351 | NEW, as R3 | verdict |
| R5a | f09/FR08 | 42 / 42 (native and oracle) | REPAIR already landed before this sprint; reconciled header stale | done |
| R5b | i13/FR25 | 42 / 42 (`run/relations/g2a-bl-i13-field-of-elem-asspan`) | REPAIR already landed (closeout group 4) | done |
| R5c | rr23/PP-04 | SEM202 / SEM202 | NEW: BA16 keeps the token-move rule; owner BA16 follow-up decision row | verdict |
| R6 | `residual/token-inside-aggregate-callee-store` (j1, j2, x11, x8, n1, n3-n5, z twins; BP-R117 n1) | rejected | NEW (record); owner OD2b follow-up decision row | verdict |
| R7 | `residual/token-referent-buffer-backing` (r3b) | rejected | NEW (per-allocation own-buffer backing fact) | verdict |
| R8 | `residual/token-allocator-or-look-claim-retained` | rejected | NEW (OD2b follow-up) | verdict |
| R9 | `residual/CRS1/*` (5 rows, formerly CB1) | SEM351 / run | NEW at the contract level, ratified CRS1 (BP-R101) | done |
| R9a | CB1 renamed CRS1: decision log, `language/borrowing.md`, `compiler/borrow-solver.md`, MirModel, census (script) | - | - | done |
| R9b | BP-R88 native Collect discharge test restored (`NativeConcurrencyTests` "Iterator Collect discharges each materialized resource", 42) | - | - | done |
| R10 | `precision/v11-call-result-backing-loan` and BP-R22 `owned-method-result-return` | SEM351 / 42 | REPAIR (v11, inside today's contract), landed after T2.12b | done |
| R11 | BP-R22 `plus-chain-view-recursion` | SEM351 / SEM351 | REPAIR, repair in progress: BORROW-PRECISION-REPAIRS-001 | verdict |
| R11b | BP-R53 `x-field-loop-view` | SEM351 | REPAIR, re-owned to PLACES (BP-R133) | verdict |

## CRS1 (BP-R101 conditions)

| Condition | Evidence | State |
| --- | --- | --- |
| Admission, inference, caller retention | `BoundarySignature.isRetentionSource`/`isBackingOnlyRetentionSource`, `RelationDescriptor.validateSignature`, `MirRelationInference` (Change non-token sources), `BorrowForwarding.retainedBacking`, `BorrowIssue` (`AllocationBacking` keeps), `MirSummaryScheduler` holders for symbolic item types | done |
| `Iterator.Collect` contract and `.bki` | `lib/Std.Kernel/src/kernel.buk`: `[backed_by(result, storage, self)]`; no format-version bump here (the Sprint 4 integration takes one step for PriorBackedBy, Reclaimed and CRS1) | done |
| Every newly accepted program runs 42 natively and under the oracle | `run/memory-safety/{g10b-collect-shared-claim-valid, g10b-loop-shared-claim-valid, g3c-default-collect-fail-path-closes (41: one item discharged on the failure path, the pre-C33 expectation), collect-claim-retaining-resources-discharge, claim-change-to-change-store-valid, crs1-collect-async-carrier-valid}`, `run/relations/confref-collect-forwarded-item-field`, corpus under `poison-quarantine-v1` | done |
| Verdict matches source-free in both modes | `g10b/sf-crs1-change-retention{,-valid}`; ModeParityTests `run/relations/confref-collect-forwarded-item-field` | done (matrix sample run pending) |
| The importer rejects a forged Change-source `backed_by` | ProjectionHostileTests "an imported Change-source retention names a whole input that is not a write token" (write token, target itself, path: BKI223; the whole Change input is admitted) | done |
| Every bundle unsafe set and every CRS1 unsafe twin stays rejected | c1 `scratch-claim-container-collect`, c3 `-loop`, `-change-shared-helper`, `-generic-pull`, `-callable-pull`, `-box-holder`, `-interface-stated` (SEM351 now at the caller's region exit, headers re-pinned), `-closure-change-capture`, `-inline-loop`, `claim-change-stated-without-retention`, `carried-loan-stated-retention-change-source-view` | done |
| Closure-capture and async-carrier variants probed | closure variants above; `crs1-collect-async-carrier-{valid,scratch}` | done |

## T4.5 invalidation-event inference (DIAG-003 item 12, DG2)

| Item | Evidence | State |
| --- | --- | --- |
| E1 | `MirSummaryScheduler` + `BorrowExports` call-event reading (9737d952a); BorrowRelationNativeTests reset and transferred-release cases | done |
| E2 | `run/memory-safety/inferred-parameter-invalidation` (42) | done |
| E3 | `fail/.../inferred-parameter-invalidation-{use-after,transitive,field,recursive}` SEM202 with valid twins | done |
| E4 | `diagnostics/sf-inferred-invalidation{,-valid}` | done |
| E5 | `stated-contract-omits-parameter-invalidation` SEM353 | done |
| E6 | DG2, DIAG-003 item 12, `compiler/diagnostics.md`, `compiler/borrow-solver.md` | done |

## Evidence (member level)

| Line | State |
| --- | --- |
| focused selections, Production and `BUK_VERIFY=shadow-assert` (TRX counted) | in progress (rerun after MERGE-BASE) |
| corpus (whole) and the borrow-matrix sample, shadow-assert (heavy) | open |
| every flip: unsafe twin rejected; 42 native and oracle; source-free | done for CRS1 and v11 |
| C33 / BP-R89-R92 unsafe probes still rejected | in the corpus run |
| census re-pin (BP-R77) by script, `BorrowBaselineLedgerTests` | open |
| `Slice=architecture`, `check` | open |
