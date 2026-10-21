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
| R3 | `g2b3/fr03-failure-payload-take`, `fr03-c04-p51-stringmap-failure-payload` | SEM351 / 42 | NEW, implemented under BP-R167 as decision FR1 (see the FR1 section) | done |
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

## v11 local form and source-free pair

| Item | Evidence | State |
| --- | --- | --- |
| Local allocation-backed leaf (BP-R22 `owned-method-result-return`, BP-R133) | `BorrowIssue` `BackingLeaf.BackingLocal` (2fad78def); `run/memory-safety/v11-call-result-backing-local-valid` 42 native and oracle build; BorrowBaselineLedgerTests asserts the BP-R22 probe runs 42 | done |
| Unsafe twins | `fail/memory-safety/v11-call-result-backing-local-scratch` SEM351, `v11-call-result-backing-scratch` SEM329 | done |
| a13 / `v11-forged-stated` after T2.12b | SEM358 (forged-transfer-stated-backing too) | done |
| Source-free pair | `tests/borrow-matrix/g10b/sf-v11-call-result-backing{,-valid}`: SEM351 / 42 in source-path and published-artifact | done |
| BKI201 found by the source-free probe (BP-R147) | census row `internal-error/cleanup-export-without-must-drop-BKI201` (REPAIR, open, owner BKI-CLEANUP-CONTRACT-001); probe `probes/bki201-cleanup-export-without-must-drop` (exit 2 on 6383be76b and this branch; never a pin, BP-R129) | carried |

## FR1 failure relation atom (BP-R167, BP-R184; successor RESIDUALS-W4, 2026-10-17)

| Item | Evidence | State |
| --- | --- | --- |
| Atom, `.bki` row, importer, stated `failure` target, inference at fail exits, export check, caller reading | `BoundaryRelations` `FailureRelation`; `MirRelationInference` `FailureExit`; `BorrowExports` fail exits; `BorrowCalls.resolvedCall` and `BorrowRecovery.resultCall` read an invoke failure value; decision row FR1; `language/borrowing.md` | done |
| FR-03 cells | `g2b3/fr03-failure-payload-take`, `fr03-c04-p51-stringmap-failure-payload`: SEM351 / 42 natively and in a `poison-quarantine-v1` build | done |
| Generic applications (W4, 2026-10-18) | `MirSummaryScheduler.applicationRelations` completes an application's failure facts by the EL1 reading of the substituted failure type (P3c), as for results; the WIP's inference stays limited to view-holding payload paths of non-closure bodies. fr03-c04 (`StringMap[Span[u8]].Add`) runs 42; `carried-loan-std-stringmap-add-failure-payload` moves fail to run (42, formerly SEM351 fail-closed); twins `fr1-generic-failure-payload-kept-{write,scope}` SEM202, valid `fr1-generic-failure-payload-kept-valid` 42 (native and oracle build) | done |
| Source-free pair | `g2b3/sf-fr1-failure-transfer{,-valid}` in both library modes; forged failure atoms refused (ProjectionHostileTests) | done |
| Pins | `run/relations/fr1-*-valid`, `fail/relations/fr1-*` | done |
| IE-40 | stays SEM351: the Scope part was dropped by the KILL clause (callable failure facts are a NEW mechanism, census argument) | verdict |
| BP-R205 | `g4b2d-guard-consumer-failure-token-reject` (SEM351, the pre-FR1 rule "no loan follows a failure") is the FR-03 class: moved to `run/memory-safety/g4b2d-guard-consumer-failure-token-lent` (9 natively and in an oracle build; its result twin is accepted on `ffe430cce`) and `g4b2d-guards/consumer-failure-token-lent` (accept 9). The guard-consumer rule now applies to the caught value; located twins `fail/memory-safety/fr1-g4b2d-guard-consumer-failure-{token-live, forwarded-live, stored-live}` (SEM202) and `-{frame-escape, return-escape}` (SEM351), with matrix mirrors `g4b2d-guards/consumer-failure-fr1-*`; the carrier sibling `consumer-failure-lent` stays SEM207 | done |
| b3 diagnostic move | `fail/memory-safety/b3-user-rejected-failure-value-escapes`: SEM351 at the callee's fail becomes SEM202 @ 18:5 at the caller (the payload carries h's Take transfer, so keeping it past `a`'s block is the located rejection); valid twin `run/memory-safety/fr1-b3-user-rejected-failure-value-valid` 42 natively and in an oracle build | done |
| Writer failure test move | BorrowRelationTests "Writer failure payload cannot retain call only offered bytes" x3: MIR061 becomes MIR062 (the member's inferred failure fact does not refine the `Writer.Write` slot, which states an owned failure payload); still rejected | done |
| BP-R28 MIR032 probe | accepted through CRS1 (sound by decision; Main never calls Move), FINAL-INT's wording; 42 natively and in an oracle build; neighbours `view-replace-result-scratch-escape-{c2,q1}` SEM351; census by script | done |
| Collect SEM358 (5 corpus cases, NativeConcurrency) | inherited BP-R191 (T2.12b x CRS1 on FINAL-INT): identical SEM358 with the FINAL-INT compiler (99a6829f9); FR1 infers no failure fact in these programs (instrumented build) | inherited, owner BP-R196 |
| rev-residuals-1 r1 (BP-R209, 2026-10-18) | P1-1: `BorrowExports.verifyStatedFailureExit` checks a stated failure contract as a ceiling over each fail exit with the same inference (`inferReturning` over FailureExit), SEM358 at the `fail`; a payload path that cannot carry a borrow and is backed only by transfer sources is not asked for (BA1). Pins `fail/relations/fr1-stated-failure-wrong-source{,-heap}` SEM358 (the heap form was accepted, oracle 221), `run/relations/fr1-stated-failure-heap-valid` 42 native and oracle build, `g2b3/sf-fr1-stated-failure-write` SEM202 in both library modes. Stated failure pins now state `backed_by(failure, s)`, as a stated result contract must (`[borrows(result, s)] return s` is SEM358 without it). P2-1: `BorrowForwarding.exactMaterialization` takes a fail exit of the borrowed call value as a direct exit, so `try` propagation infers through the invoke failure value: `run/relations/fr1-try-propagated-{valid,struct-valid}` 42 native and oracle build, `fail/relations/fr1-try-propagated-kept-write` SEM202. The degenerate f1 (a callee with a view result that never returns) is a pre-existing MIR062 internal error on `ffe430cce` too (also with an owned failure type), reported to the coordinator. P3-2: v11 `holdsNoView` excludes callables. P3-3: the `retainedOwner` entry stays (no form without a catch-all short of widening to every claim-count operation or an exhaustive value-kind match). | done |
| BP-R209 siblings (W5, 2026-10-21) | The fail exit has its own violation `FailOutsideStatedRelation` (SEM358 "this fail ... stated failure relation", `compiler/diagnostics.md`, `language/borrowing.md`). Every sibling was accepted by the pre-fix compiler (f1cee3880; native 1, the kept view read the written array) and is now SEM358 at the exit: `fail/relations/fr1-stated-failure-{generic,try,set,second-exit,member}-wrong-source`; valid twins `run/relations/fr1-stated-failure-{try,set,two-exits}-valid` 42 native and oracle build. Source-free: `g2b3/sf-fr1-stated-failure-{wrong-source,try-wrong-source}` SEM358 at the producer in both library modes. A stated failure path through a field (`failure.V`) is SEM201 (only the whole payload is spelled), so no sibling there. | done |
| BP-R220/BP-R220a never-returning result contract (W5, 2026-10-21) | Internal errors on `ffe430cce` and this branch: a view-result function that never returns made its forwarder MIR062 (`return try Fl(s)`) and a caller with borrowed locals MIR061. Repair at the producer: `MirSummaryScheduler.inferContract` publishes the ceiling (`completedReading`, as at budget exhaustion) for a body with no return exit whose result needs a contract; it holds vacuously, failure facts still come from the fail exits. An empty contract would be indistinguishable from an undescribed one and would have to be trusted from a `.bki`; the ceiling cannot be weakened by a forged copy. Pins `run/relations/never-returns-{owned-failure-try,borrowed-arguments,view-failure-try,trap-only,stated-result}-valid` 42 native and oracle build; twins `fail/relations/never-returns-local-view-failure` SEM351, `never-returns-view-failure-try-kept-write` SEM202; source-free `g2b3/sf-never-returns-{valid,write}` in both library modes. Census row `internal-error/never-returning-result-contract-MIR062` by script. | done |
| rev-residuals-2 r2 P1-1/P1-2, BP-R228 (W5, 2026-10-21) | An explicit contract is checked against its stated failure set at every fail exit, empty or not (`BorrowExports.authenticateExits` runs `verifyStatedFailureExit` for every borrow-capable fail exit; an empty set is the owned-payload ceiling); `authenticateFailure` stays the gate only for an inferred contract without failure facts. The P2-1 `try` relaxation leaked a borrowed payload out of a result-only stated contract (f17 oracle 221, f11 native 1; f14 MIR062) and `fail Sub(s)` leaked on `f1cee3880` too (f18 oracle 221). Pins `fail/relations/fr1-stated-result-only-{try-payload,try-payload-scratch,try-payload-heap,fail-call-payload,fail-call-payload-scratch}` SEM358 at the try/fail; valid twin `run/relations/fr1-stated-result-and-failure-try-valid` 42 native and oracle build. The reviewer's a1-a8, b1-b8, c1-c3, f9-f18 all rejected located or 42/42 as before; their inferred-contract variants (no stated contract) are SEM202/SEM329 in the caller. Moves (located, same point): `fail/relations/fr1-stated-contract-omits-failure` SEM351 -> SEM358 @9:24; BorrowRelationNativeTests "boundary return loans import into MIR NLL" (`Escape` fails with `Borrow(source)` under a result-only contract) MIR061 -> MIR062 fail-exit ceiling, admitted by its conflict filter. | done |
| FactProducerGate | `inferFrom/returned` restructured to one catch-all; `inferFrom/replacedBacking` is inherited from FINAL-INT (CORE-INT has the fix) | done / inherited |

## Evidence (member level)

| Line | State |
| --- | --- |
| Focused selection (claim, collect, crs1, confref, carried-loan, T4.5, v11, t212b corpus; BorrowDiagnostic, ModeParity, NativeConcurrency, BorrowRelation, BorrowRelationNative, the importer forgery test, BorrowBaselineLedger, `Slice=architecture`), Production: 927/927, `.buk/test-results/572990fb583c422aa073b2dea6d66643/k3nig_NULLPTRXDE_2026-10-17_01_17_28_net10.0.trx` | done |
| Same selection, `BUK_VERIFY=shadow-assert`: 927/927, `.buk/test-results/db59bfb00bab419bbdb2e36c7259e722/k3nig_NULLPTRXDE_2026-10-17_01_40_43_net10.0.trx` | done |
| Oracle corpus subset (`BUK_RUNTIME_ORACLE=poison-quarantine-v1` in the in-process build): 258/258, `.buk/test-results/8bf91a36b2eb446c96a8b620a4516465/k3nig_NULLPTRXDE_2026-10-17_03_58_22_net10.0.trx` | done |
| Heavy, shadow-assert, `Category=Corpus\|Category=BorrowMatrixSample` (BP-R142): 5047/5060, `.buk/test-results/71c03049289b4183a88d35c4959f18bc/k3nig_NULLPTRXDE_2026-10-17_05_14_01_net10.0.trx`. All 13 failures are infrastructure: 8 corpus cases and CompileHostTests lost their `.buk/test-artifacts` directories to the BP-R161 disk prune in their first 17 s, and the 4 sample shards failed only on compile timeouts under machine load (an earlier attempt died on a full disk). The 9 tests rerun by name under shadow-assert: 9/9, `.buk/test-results/63ea71b5b87e4a2ba360a2c9d0ac6b92/k3nig_NULLPTRXDE_2026-10-17_06_48_57_net10.0.trx`; the sample is superseded by the full snapshot below (coordinator ruling) | done |
| BP-R157 full `tests/borrow-matrix` snapshot (3188 cases) against `ffe430cce` (places `snap-base`, 3182): the tool's compare reports input drift on every case because each input hashes the library (CRS1 changed `kernel.buk`), so outcomes were compared per case id (outcome, run exit, class, diagnostic ids). One in-place move, `g10b/collect-claim-retaining-resources-discharge` SEM351 to 42 (CRS1); renamed CRS1 flips `g10b/claim-change-to-change-store(-valid)`, `g10b/g10b-collect-shared-claim-(change-helper→valid)`, `g10b/g10b-loop-shared-claim-(change-helper→valid)` SEM351 to 42 and `g3c/default-collect-(claim-change-helper→fail-path-closes)` SEM351 to 41; new pairs `g10b/sf-crs1-change-retention{,-valid}`, `g10b/sf-v11-call-result-backing{,-valid}`, `diagnostics/sf-inferred-invalidation{,-valid}` (unsafe rejected, valid 42). The 2 internal outcomes (gi02 MIR032, dg01b HIR055) are unchanged from the base. No other move | done |
| Corpus verdict moves against `ffe430cce` (BP-R38): CRS1 fail→run `collect-claim-retaining-resources-discharge`, `g10b-collect-shared-claim-valid`, `g10b-loop-shared-claim-valid`, `g3c-default-collect-fail-path-closes` (41), `confref-collect-forwarded-item-field`; T4.5 `undeclared-parameter-invalidation` → `run/memory-safety/inferred-parameter-invalidation`; the CRS1 unsafe twins keep SEM351 (positions re-pinned to the caller's region exit) | done |
| Census by script (BP-R77, BP-R149): `python roadmap/assessments/borrow-precision-001/members/residuals-census.py ffe430cce` (idempotent): library identity re-pinned, every file and package case re-projected through `tools/borrow-matrix.ps1 census`, 19 observations moved to history by the tool's own step, no row lacked a required current observation; BorrowBaselineLedger in the focused runs | done |
| Gate fixes after the first `check` (3f3e85b84): the v11 and CRS1 code moved into module-level helpers (`retentionKeeps`, `retainedOwner`, `holdsNoView`, `resultSourceBacking`, `resultBackingLeaves`, `issueBackingLeaves`) so every borrow function is within 150/60 lines; allowlist `callerOrigins` renamed `callerOriginsOf` (T4.5 moved the same site) and `retainedOwner` added as `keeps`. Re-run on that tree: focused Production 927/927 `.buk/test-results/c285bd0d34da419a991720238883d786/k3nig_NULLPTRXDE_2026-10-17_10_39_18_net10.0.trx`, shadow-assert 927/927 `.buk/test-results/9143c009ef9544078a8c6e837aada58b/k3nig_NULLPTRXDE_2026-10-17_10_49_39_net10.0.trx`; full matrix snapshot on 97cc771ae identical to the earlier one (0 moves between them; the same CRS1/v11/T4.5 moves against `ffe430cce`) | done |
| `check`: truth, format, build and architecture pass; the only failing gate is `FactProducerGateTests` "core borrow producers" on `src/Buk.Mir/BorrowCalls.fs readsContract`, inherited from MERGE-BASE 728524c42 (EXITS T2.12b; CORE-INT replaces it with the no-catch-all form, BP-R165; no allowlist entry here by ruling); `git diff --check ffe430cce` clean | done (one inherited gate failure) |
| CB1/CRS1 triage rows (BP-R173): g10b-collect-shared-claim-change-helper, g10b-loop-shared-claim-change-helper, g3c-default-collect-claim-change-helper, confref-collect-forwarded-item-field-change-helper and claim-change-to-change-store are fixed by CRS1 on this branch (each runs; see the snapshot moves and the CRS1 table); `claim-change-stated-without-retention` is the stated-upper-bound boundary twin (SEM351) | done |
