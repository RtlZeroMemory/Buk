# BORROW-CLOSEOUT-002: integration record

Record of [BORROW-CLOSEOUT-002-INTEGRATION-001](../../slices/BORROW-CLOSEOUT-002-INTEGRATION-001.md),
the one integration branch of [BORROW-CLOSEOUT-002](../../slices/BORROW-CLOSEOUT-002.md)
(`slice/borrow-closeout-002-integration-001`, base origin/main `3cf422e1c`). It records what was
executed on this branch only; the dated qualification record stays
[BORROW-QUALIFY-001](../borrow-qualify-001/README.md) (T5.6).

## Merges

Each member head merged with `git merge --no-ff`, in dependency order. Tests are the
`test -Affected` selection after the merge, under `BUK_VERIFY=shadow-assert`, counted from the TRX.

| # | Member | Member head | Merge commit | Conflicts and resolutions | Tests (TRX, passed/total) | Census script |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | C11 (HIR023, CLOSURE-ENV-CONSTRAINTS-001) | `4f5e3af08` | `3fd849952` | none | `test -Affected` shadow-assert: 12271/12271 passed (`.buk/test-results/28bab46c3f444aabb87b94b547c0b6f1/k3nig_NULLPTRXDE_2026-10-23_09_54_23_net10.0.trx`), but the harness issued no evidence because records were committed during the run (roadmap-only commits `1aaf00252`, `160127ce6`, `f4344de2b`); after the census step `BorrowBaselineLedgerTests` + `DisplayName~closeout-c11` 101/101 (`.buk/test-results/ad75bad3e2144c80b0fb13f508044762/`) | [merge-census.py](merge-census.py) `c11-hir023` |
| 2 | C1 F1 (soundness F1: initialized OwnedArray backed by its initializer) | `ae5bf5fe5` | `5f0624e1e` | none | wave run (CO-R24) with row 3 on `8d425791c`: `test -Affected` shadow-assert 12506/12507 (`.buk/test-results/24cc3023ac2e441d8b07894038056e1c/k3nig_NULLPTRXDE_2026-10-23_11_14_06_net10.0.trx`); the one failure is attributed to C1 F1: `BorrowRelationTests.initialized OwnedArray keeps destination backing beside initializer payload` (BorrowRelationTests.fs:5716) pins `BackedBy(result, [p1])` and now gets `BackedBy(result, [p1; p3])`, the F1 contract (the initializer callable joins the backing); owed by C1 as a FIXED commit | [merge-census.py](merge-census.py) `c1-f1` (row `soundness/owned-array-initializer-element-backing`) |
| 3 | C10 (harness guards T1-T6/T8, partial T7) | `1a34f459a` | `b6afae537` | census.json auto-merged; resolved by keeping the integration census (`git show HEAD^1:...`) and rerunning C10's migration (`census-anchor-repin.py --apply`, `borrow-core-001/integration-census-repin.py 3cf422e1c --apply`) | same wave run; Ledger + Replay tests in Production 102/102 (`.buk/test-results/c6f0be37e36c415cba857799c976f7b9/k3nig_NULLPTRXDE_2026-10-23_12_18_38_net10.0.trx`); `harness-test` PASS (architecture, 71 rejection cases, harness self-test) | C10 migration (`8d425791c`) |
| 4 | C11 wrong code (CO-R18: an exit evaluates a value that reads a local it reclaims before the reclaims, `MirTransforms.addReclaims`) | `83c91d018` | `615300e23` | none | wave 2 run on `f0782055e`: `test -Affected` shadow-assert 12537/12539 (`.buk/test-results/2b2bcc301d004f83af9ba2dd37b9d8e9/k3nig_NULLPTRXDE_2026-10-23_13_32_39_net10.0.trx`); the two failures are attributed: BorrowRelationTests.fs:5716 (C1 F1, row 2) and `FactProducerGateTests.the other fact producers keep only their allowlisted catch-alls` (C11: `MirTransforms.fs primitiveWithWork/addReclaims` 3 catch-all sites against an allowlist of 1, and `addReclaims/reclaimed` 1 site not allowlisted), owed by C11 as a FIXED commit; Production Ledger + Replay 102/102 (`.buk/test-results/b5891617928a48a68375dcad55c925ee/k3nig_NULLPTRXDE_2026-10-23_14_27_01_net10.0.trx`); `harness-test` PASS | [merge-census.py](merge-census.py) `c11-wrong-code` (row `wrong-code/concrete-list-intoiter-next-return-reclaim`, `f0782055e`) |
| 5 | C1 (soundness F2, F-3/F-1a, F-1b, F-1c/F-5, MIR062 pins, the F1 test-pin fix; contains WIP precision `4760502dc` under recheck) | `c7ca06273` | `886bc3197` | `tests/borrow-matrix/README.md`: kept both the `closeout-c11/` and `c1/` entries | wave 3 run on `f5961acdb`: `test -Affected` shadow-assert 12570/12574 (`.buk/test-results/44ed951748ac4f9282c8ad8fb68e8087/k3nig_NULLPTRXDE_2026-10-23_15_21_14_net10.0.trx`); the C1 F1 pin (BorrowRelationTests.fs:5716) now passes; the four failures are attributed: `FactProducerGateTests` core producers (C1: `BorrowCalls.collectionStorageDestination`, `ownerBackingCall/backing/callback`, `BorrowRecovery.recoverAggregate` new site, `recoverValue/bufferOnly`, `MirRelationInference.inferFrom/initializerCallbackDefault`), other producers (C1: `MirModel.elementCallbacks`, `MirModel.elements`; C11: `MirTransforms.addReclaims`, fixed by C11 `e728cb15d` in wave 4), size ceiling (C1: `BorrowRecovery.recoverValue` over 150 lines), and `BorrowParitySampleTests` (the sample holds 202 > 200: the members' new library pairs; CO-R34, PARITY-CEIL2); Production Ledger + Replay 102/102 (`.buk/test-results/1b83ebe5bbd949ce870bc7698a75ac12/k3nig_NULLPTRXDE_2026-10-23_16_05_03_net10.0.trx`); `harness-test` PASS; integration pin `gates-c1-i01` (SmallList IntoIter direct `return it.Next()`) runs 42 natively and 42 in an oracle build | [merge-census.py](merge-census.py) `c1-wave3` (rows `soundness/element-move-out-drops-allocation-backing`, `internal-error/smalllist-intoiter-direct-return-MIR062`, `f5961acdb`) |
| 6 | C11 (CMP001, MIR056, MIR032 SEM207, the FactProducerGate fix `e728cb15d`) | `dfdc08292` | `f1d891832` | none | wave 4 run on `6f7d031d5` (with PARITY-CEIL2 `562114d12`): `test -Affected` shadow-assert 12603/12606 (`.buk/test-results/5214818e0c404dd083768d5daf794d37/k3nig_NULLPTRXDE_2026-10-23_16_32_33_net10.0.trx`); `BorrowParitySampleTests` passes at the 240 ceiling and C11's addReclaims sites are gone; the three failures are the `FactProducerGateTests` sites of C1 (core producers: `BorrowCalls.collectionStorageDestination`, `ownerBackingCall/backing/callback`, `BorrowRecovery.recoverAggregate` new site, `recoverValue/bufferOnly`, `MirRelationInference.inferFrom/initializerCallbackDefault`; other producers: `MirModel.elementCallbacks`, `elements`, `kindElements`, `terminatorElements`; size: `BorrowRecovery.recoverValue`), owed by C1 (gate fix `092e7c1ea`, wave 5); Production Ledger + Replay 102/102 (`.buk/test-results/46a1359f9df04f9ea499e1a36794fbb8/k3nig_NULLPTRXDE_2026-10-23_17_12_19_net10.0.trx`); `harness-test` PASS | [merge-census.py](merge-census.py) `c11-wave4` (`6f7d031d5`) |
| 7 | C1 (soundness N-1: SmallList/OwnedArray Set returns the replaced element with its element backing) | `c05d42b1f` | `340e16063` | none | same wave run (row 6) | [merge-census.py](merge-census.py) `c1-n1` (`6f7d031d5`) |
| 8 | C1 (FactProducerGate fix: element-flow and creation readers match every IR form; recoverValue split) | `092e7c1ea` | `a2f9d45d8` | none | wave 5 run on `395fa68b9`: `test -Affected` shadow-assert 12539/12662 (`.buk/test-results/e24232bd4dbc497ba537b5d26871273d/k3nig_NULLPTRXDE_2026-10-23_17_36_31_net10.0.trx`), 123 failures, all attributed. (1) 43 ledger/replay-consumer failures: one census defect, a stale observation of the thinned `fail/control/fallible-take-sound-false-rejections` (C6). The first fix (`8c73d9d08`) compared observation inputs with the pin only and moved the observations of 380 rows to history (Ledger 71/102); `f275c0b8d` makes the stale predicate the ledger's own (`BorrowBaselineLedgerTests.observedInput`: the pin's `inputSha256` or the live projection's `wholeInputSha256`) and restores them (`merge-census.py restore-observations`); only that one observation stays history. Ledger + Replay 102/102 in Production (`.buk/test-results/5872b731bd7346ce968ef174b13502e2/k3nig_NULLPTRXDE_2026-10-23_19_27_29_net10.0.trx`) and shadow-assert (`.buk/test-results/26d5eb556d034321861b3503c0e939d5/k3nig_NULLPTRXDE_2026-10-23_19_40_22_net10.0.trx`); `harness-test` PASS. (2) 80 output-golden failures (ImportFacts T2.1 27, WireClosureParity 14, NativeOutputParity 17, DeferPlanParity 8, SpecializationResidual 3, PrimitiveParity 2, MirRenumbering 5, SealedShape 1, DenseParity 1, InterfaceRequest T1.7 1): every one is C6's. Bisect: on `a2f9d45d8` (this row's merge, before C6) the ten golden families pass 364/364; head versus `a2f9d45d8` dumps (BUK_PARITY_CAPTURE, BUK_PARITY_RENDER) move only the Std `Buk.Std.Kernel.bki` payload (55 case rows and the T1.7 row; CLOSEOUT-C6-LIST1), seven Kernel generic capsule hashes of the dogfood/Rift T2.1 selection, 14 sealed-MIR render rows of iterator, collect, try-await, maperror and std-kernel cases (Kernel template application numbering and access-summary order) and the DenseParity work charge of `maperror-handles` (28770 to 28810, decision unchanged, no conflict). No object, executable, LLVM, diagnostics or failure row moves, and no verdict. All 80 go to the single end-of-merges BP-R150 re-capture under C6, the classifier confirming each row's class there | none |
| 9 | C6 (partial-move reclaim, BB1 disposition carriers, generic list transfer, generic cleanup lend, fact-producer gate rewrite) | `94781bf5e` | `f931e0828` | `development/decision-log.md` (kept PARITY-CEIL2 and C6's rulings section), `development/test-affinity.json` (kept the integration lines, C6's moved `run/recursive-storage` pin and `partial-move/`) | same wave run (row 8) | [merge-census.py](merge-census.py) `c6` (`395fa68b9`), `rev-c6-1` |
| 10 | C11 fix round C11-3/C11-4 (ExitSpills mode agreement, F2 pins, P3s, BKI201 capsule opaque owner, rows u1 and SEM358) | `4e044ffeb` | `10c3b4d17` | none | smoke on `249987c6f` (shadow-assert; closeout-c11, partial-move, fallible-take, control, MustDropUse, FactProducerGate, ProjectionHostile, MirBorrow, Ledger, Replay): 650/658 (`.buk/test-results/d4d31f42064f42d9bc59d5eccdabbcb1/`); the 6 golden reds (DeferPlanParity and SpecializationResidual `run/control/value-if-await-{block,loan}`, PrimitiveParity `value-block-loop-exits`, `while-condition-nested-loop`) are C11's decided ExitSpills field (CO-R43), for the re-capture; the 2 ledger reds were this census step's (fixed in `249987c6f`); full run with wave 6 | [merge-census.py](merge-census.py) `c11-fix` |
| 11 | C6-3 (rev-c6-1 r1 fix round: F1 stale split, F2 representation privacy, F3 fail-closed hands-back beside write-capable arguments, P3s; F4 MIR arm reverted, carried NEW) | `1c2679acf` | `e0f500123` | none | same smoke (row 10); Ledger + Replay 102/102 in Production and shadow-assert on `8aa2916d8` (`.buk/test-results/baac3e914eb148b69ef0d30b1b162482/`, `.buk/test-results/076ba3f41f314a2fa71d82b9e05fd6b6/`) | [merge-census.py](merge-census.py) `c6-fix`; the two-module privacy pins are named in their row, not census cases (the census projection gives a corpus package directory no library closure) |
| 12 | C1-3 (REPAIRs of the soundness fixes `ab0ace134` with the backing-recovery fix `ecd3c9474`, F-1a pins, carried precision records) | `af07b7157` | `74f101b70` | `development/decision-log.md`: kept PARITY-CEIL2 and C1's EB-SOUNDNESS-COST1 in one table, then C6's rulings section | smoke shadow-assert (borrow-closeout/c1-, FactProducerGate, BorrowRelationTests, Ledger, Replay) 356/356 (`.buk/test-results/137cbf9ffab5441eb25adb20451e32ae/`); on the integration: v30 runs 42, `tests/borrow-matrix/closeout-c11/sf-first-g-valid` ok, `tests/borrow-matrix/qualification/stringview-live-backing` SEM202 at 16:9 | [merge-census.py](merge-census.py) `c1-repairs` |
| 13 | FIX-1 round 2 (view-struct field store of a call-result loan, change-call field rearrangement carrier, closure exemption narrowed, MIR061 fixed) | `26c6cca46` | `4dd523c99` | none | wave 6 (below) | [merge-census.py](merge-census.py) `fix1` |
| 14 | C6-4 (rev-c6-2 fix round: loop-restored split owners SEM123, splits only package-local types) | `abb4c2a57` | `3fdaf3b92` | none | wave 6 (below) | [merge-census.py](merge-census.py) `c6-fix2` |

**Known defects on the integrated tree (CO-R42).** The C6 member review rev-c6-1 r1 ([gates/reviews/rev-c6-1-r1.md](gates/reviews/rev-c6-1-r1.md)) is BLOCKED on three P1s the merged C6 introduced (a reassigned split `var` owner reads the old hidden local: wrong value; the `let` split bypasses representation privacy; carriers publish a false `Discharged` fact) and a P2 (MIR flow blind to non-MustDrop carriers at failure edges). C6-3 fixes them; the integration does not land before those fixes merge. Census rows `soundness/partial-move-stale-split-after-reassignment`, `soundness/hands-back-carrier-false-discharged` and `diagnostic/partial-move-split-bypasses-representation-privacy` (owner C6-3) track them.

**Golden attribution (CO-R60).** Wave 5's 80 golden reds are all C6's (CLOSEOUT-C6-LIST1): on `a2f9d45d8` the ten golden families pass 364/364; head against it moves only the Std Kernel.bki payload (55 case rows and T1.7), seven Kernel capsule hashes of the dogfood/Rift T2.1 selection, 14 sealed-MIR renders (Kernel template application numbering, access-summary order) and the DenseParity work charge of `maperror-handles` (28770 to 28810, decision unchanged). With C11's ExitSpills field (CO-R43) they go to the single end-of-merges BP-R150 re-capture; the classifier must place every row in these decided-delta classes, otherwise that row is BLOCKED.

**Wave 6 (rows 10-14) on `7b8e683bc`.** `test -Affected` shadow-assert 12368/12836 (`.buk/test-results/07eecc3b78cf47f5ac7f8f2aa9c76907/k3nig_NULLPTRXDE_2026-10-24_00_14_28_net10.0.trx`), 468 failures: 465 golden rows for the single re-capture (ReclaimPlanParity 168, DeferPlanParity 122, PrimitiveParity 50, SpecializationResidual 50, the MirRenumbering, SealedShape, Materialization and StructuralFingerprint sealed-phase rows: C11's ExitSpills field, CO-R43; ImportFacts T2.1 27, WireClosure T3.13 14, NativeOutput T1.11 17, InterfaceRequest T1.7 1: C6's Kernel.bki payload and the recursive-storage rows, CO-R60/CO-R87; DenseParity 1; SourceParse T4.2 94 to 96 trees: C6's two-module privacy pins); 2 corpus pins flipped as their headers said (the gate cases `gates-template-fixed-array-t-retention-{s7,s2v}` are admitted by the C1-3 REPAIR, 42 native and oracle; moved to run/, CO-R91); 1 open regression: `BorrowRelationNativeTests.derived-write joins stay bounded as writes through one token grow(form: closures, count: 6, written: storage)` exceeded 60 s, also alone (`.buk/test-results/30818d394e1641eeae695a72b34af399/`, 60.6 s, every row about 1.7x slower while a scratch-worktree build ran). Bisection found no code regression: the test run sequentially in one light slot under shadow-assert takes 48.9 s on `854a229e9` (before FIX-1 and C6-4) and 43.4 s on `7b8e683bc`; standalone warm builds of the n=6 program agree (production 16.5 s vs 19.4 s, shadow-assert 51.5 s vs 41.5 s, noise about 5 s). The miss is machine load on a row with about 20% headroom; its superlinear per-closure cost (warm production 1.6 s at n=1, 19.4 s at n=6) predates this sprint (BP-R238 join). Re-measured at the next wave run. Production Ledger + Replay 102/102 (`.buk/test-results/9fce41b2191940ffac5df2e84befcf15/`); `harness-test` PASS. rev-c6-2's ip2 set (FIX-1 Initializers against split owners): i01, i02, i03, i05 SEM202 at the backing write, i04 runs 42, native and oracle. v30 42, sf-first-g-valid ok, stringview-live-backing SEM202.

**Known defect on the integrated tree (CO-R100).** rev-c1-3: the merged C1 accepts a concrete helper moving an element out of a Take collection (`First(take vs)`) while losing its element backing at the caller (uR13 exit 47, uS13 oracle 261; main rejects SEM351). Row `soundness/take-helper-moved-out-element-loses-element-backing` (owner C1, open); C1-4 fixes it; the integration does not land before that merge.

## Census moves

Every census change is a committed script in this directory, run from the worktree root on the
committed LF bytes; the ledger tests run after each.

| Script | Rows | Move | Evidence |
| --- | --- | --- | --- |
| [gates/group-b-census.py](gates/group-b-census.py) | nine gate-2 rows of the gap list (the three JOINS T4.4 rows, TEMPLATE-SUSPENSION-FACTS-001, SPAN-INDEX-VIEW-COPY-001, GENERIC-PANIC-EDGE-001, VERIFIER-CONFORMANCE-EMPTY-SLOT-001, closure-await HIR079, RELATION-ANY-SOURCE-002) | case references and required-variant cases added; the gaps they answer closed with citations, leaving `current-execution` for the re-triage executor; six new headed corpus cases `tests/corpus/{run,fail}/borrow-core/gates-joins-*.buk` reconstructed from `roadmap/assessments/borrow-precision-001/probes/` (no internal error: run 42 in Production, shadow-assert and a poison-quarantine oracle build, or the located SEM202); the ledger affinity covers the newly pinned paths | `test -Filter Category=Corpus&DisplayName~gates-joins` 6/6; `BorrowBaselineLedgerTests` shadow-assert 93/93 |
| [c11-census.py](c11-census.py) | the four C11 internal-error rows (`internal-error/binder-parallel-replay-duplicate-type`, `internal-error/closure-env-associated-constraint-HIR023`, `internal-error/opaque-mutview-take-store-MIR056`, `internal-error/gi02-match-move-out-of-look-MIR032`) | `unassigned` to `programme-owned`, owner BORROW-CLOSEOUT-002 C11 (CLOSEOUT-NEXT3); status open until C11's executed anchors close them | `BorrowBaselineLedgerTests` under shadow-assert on `6bcbe6e6c`: 93/93 passed (`.buk/test-results/514b00d6ebdf4c8cbcfce10d3fdd02e9/k3nig_NULLPTRXDE_2026-10-23_09_23_53_net10.0.trx`) |
| [gates/drift-census.py](gates/drift-census.py) | CO-R20 (a)/(b): WC-03, WC-08, WC-09, WC-10, WC-11, IE-20, IE-24, RELATION-ANY-SOURCE-002, fallible-join/a/p-let, era1-n9, C33 c1/c3/read-through, six soundness rows with unsafe pins | historical probes to `historicalPins` (join-a-p-let stays a reference: the BORROW-BASELINE replay collection keeps its 25 records linked); headed copies and valid neighbours under `tests/corpus/{fail,run}/borrow-closeout-gates/` (generated by the ignored `.buk/gates/make-drift-corpus.py`, positions from the drift snapshots) as references; the unsafe pins of the six soundness rows become references and leave `unsafeTwinRefs` (never a row's own twin); C33 fixtures executed by their `RuntimeOracleTests` methods (ledger affinity now selects `RuntimeOracleTests.fs`) | gates corpus 32/32 in shadow-assert and Production (`.buk/test-results/279308f4f7d34bbdb28e6e4623acaaca/…12_40_14…trx`, `6407803d88a341c4b61f9d4b0109f04e/…12_42_02…trx`) |
| [gates/review-census.py](gates/review-census.py) | gate batches 1-3 per the reviews copied verbatim in [gates/reviews/](gates/reviews/) | rev-gates-1 r1: plain-struct rows 2, 3, 4, 8, 9, 10 accepted (scoped FIELD_STORE argument, twins reviewed, own-shape twins added); view-struct rows 1, 5, 6, 7 held (`repair-owner-FIX-1`) behind new row `soundness/view-struct-field-store-call-result-loan`. rev-gates-2 r1: all 11 rows accepted with F2 (two FR-04 write cases from references to twins), F3/F5 twins, F4 wording, new row `false-rejection/template-fixed-array-T-retention-not-inferred` (C4b). rev-gates-3 r1: rows 7-10, 12, 13 accepted (P3-3/4/5 pins added); rows 1-6 and 11 carry the reviewer's corrected argument and twins (u6, u7, after-block-escapes, rr15b-pull-item-kept-across-write, the four hand-back boundaries, bb1-u1/u6) and await the delta recheck; the g10b2 matrix case stays a reference (it is the rows' source pin; the ledger forbids a self twin) and the argument names it as the BP-R148 correct rejection; new residual row `residual/stable-shared-conformance-admits-reallocating-next` (P3-2). Observations of former references move to `historicalObservations`. Executed identity of the batch evidence: head `f4344de2b`, tree `bd9f7bfc` (`batch.py` EVIDENCE_IDENTITY), native leg [gates/evidence/native-results.txt](gates/evidence/native-results.txt) | Ledger + Replay 102/102 in Production (`.buk/test-results/48770b31d0654067ad92a2ec3d080d35/…13_11_48…trx`) and shadow-assert (`b5cfef86cd9b4c819f71cfeda9a820c7/…13_18_24…trx`); C10 repins no change |
| [gates/review-census.py](gates/review-census.py) (rev-gates-3 r2) | batch 3 rows 1-6 and 11; row 12 | rev-gates-3 r2 CLEAR ([gates/reviews/rev-gates-3-r2.md](gates/reviews/rev-gates-3-r2.md), tree `d295769b`): the rows close (argument recorded, twins reviewed); rows 1-2 close as not a false rejection (BP-R148 correct rejection; the panic-free forms run 42), not as repaired (P3-b); row 12's `member-review-pending` is answered by rev-repairs-1 r2 and r3, both CLEAR ([gates/reviews/rev-repairs-r2.md](gates/reviews/rev-repairs-r2.md), [r3](gates/reviews/rev-repairs-r3.md); P3-c); `batch.py` labels the list "References" and tags rejected ones "(correct rejection)" (P3-a) | Ledger + Replay 102/102 in Production (`.buk/test-results/d8384ef02f3f4a85ac7c6de96ad76355/…14_47_59…trx`) and shadow-assert (`e7b96cec0fd846e5accd3fbd85f1f5b6/…14_53_34…trx`) |

## Exit-gate evidence (T5.6)

The gap list of the dated record's gates 1-3 (every open soundness, internal-error and
programme-owned false-rejection row, grouped by what closes it) is `gates/gap-list.md` with its
JSON twin. Gate 4 (accepted-program regressions against the Sprint-1 baseline) and the
pre-check evidence are recorded here as they execute.

### Executor rules for the gate rows (CO-R20)

The re-triage executor (BP-R90; the sprint's copy of
`borrow-final-integration-001/retriage-census.py`) alone writes `adjudicated`. Coordinator ruling CO-R20 adds:

- (a) A historical probe that no longer reaches the borrow check (front-end drift) or now reports a different
  located diagnostic is not edited: it moves to the row's `historicalPins` (present, hash-bound, never executed
  evidence) and a committed headed copy "reconstructed from" it becomes the executing reference, beside its valid
  neighbour (the same program without the unsafe step, 42 natively and in an oracle build). A rejection closes a
  soundness row only when it is a located borrow or ownership diagnostic at the unsafe step; a copy that cannot
  reach the check leaves the row open with that reason. Each legitimate ID drift is one C9 diagnostic note (no
  verdict change). Script: [gates/drift-census.py](gates/drift-census.py).
- (b) The existing unsafe fail pins of a soundness row whose references were valid controls only become its case
  references (same script).
- (c) A soundness row whose defect was a miscompile of a VALID program closes when every valid reference meets its
  header natively and in an oracle build, for the explicit row list WC-05, WC-12, WC-17 and WC-18 (and rows added by
  name later), and only when each reference is a discriminating witness: a recorded run on the miscompiling code
  failed its header (exit 103, a double-reclaim or crash). A reference without such a recorded failing run keeps
  the row open until one is reconstructed.

### Gate 4 reference: base snapshot

The full `tests/borrow-matrix` snapshot of the base (compiler and matrix as origin/main `3cf422e1c`) ran on
`c4e019280` under `BUK_VERIFY=shadow-assert` with oracle builds (in-process engine, 8.5 min, heavy):
3299 cases, 3235 ok, 56 unsupported, 5 wrong-diagnostic (the audit b5/b6 `aw*` await cases report SEM416
where their headers expect SEM202/SEM349/SEM351), 2 known-failure (IE-40, C5), 1 internal error
(`audit/b6/gi02-generic-match-move-out-of-look`, MIR032, C11's row). Evidence:
[evidence/base-snapshot-3cf422e1c/](evidence/base-snapshot-3cf422e1c/manifest.json) (snapshot and manifest; the
plan and inputs are hash-pinned there, not committed). The final tree is compared with it (ruling CO-R13 (a)).

Matrix-store move (CO-R26): the five `aw*` cases were front-end drift, not borrow verdicts: `Main`'s closure
called the failing `Serve` without the visible `try` (SEM416, TRY-MARKER-001), deterministic over 14 runs, so they
never reached the borrow check. Each now reads `|runtime| try await Serve(runtime)` (headers unchanged) and, re-executed
under shadow-assert with oracle builds on `f0782055e` code, is rejected with its header's code at the unsafe step:
aw02 SEM351@11:5, aw03 SEM202@12:5, aw01b SEM349@12:5, aw02b SEM351@12:5, aw03b SEM202@15:5 (class ok;
[evidence/co-r26-aw-try/](evidence/co-r26-aw-try/)). Against the base snapshot these five move from
wrong-diagnostic to ok; the final comparison attributes them to CO-R26. Why the FINAL-INT `cand5` snapshot did not
show them: its comparison was a move comparison against `cand4` (0 verdict and 0 text moves on the common cases), not
a class census, so a case that was wrong-diagnostic in both snapshots raised nothing. That is a procedure gap, not a
misclassification (the snapshot classes them wrong-diagnostic): C10 tooling note, a gate comparison also lists every
standing non-ok class.

## End-of-merges work

| Item | Commit | Evidence |
| --- | --- | --- |
| Pure-move split of the oversized checker files (cut lines decided by the coordinator) | | |
| `roadmap/borrow-final-plan.md` and `roadmap/slices/BORROW-PRECISION-001.md` updated; census re-pinned by script | | |
| Single golden re-capture (BP-R150 classifier, every move attributed) | | |
| Decision-log rows owed by members | | |
| format, `check`, ledger tests in a clean checkout | | |
| Dated record filled from executed evidence | | |

## Pre-check

Recorded when it runs: full suite under `BUK_VERIFY=shadow-assert` (counted TRX), full
borrow-matrix snapshot against main with every move attributed, T5.5 soak, BP-R156 parity,
census re-triage and `harness-test`.

## Designs

[designs/](designs/) holds verbatim copies of the programme's close-out design notes (the sprint
spec's `closeout/designs/*.md`), copied at the sprint's start. Member designs written in this
sprint are added beside them by their members.

## Rulings index

The sprint's coordinator rulings (CO-R1 to CO-R8 at the start) are kept in the coordination
journal; the ones that change a contract or a gate are restated here when they apply:

| Ruling | Subject |
| --- | --- |
| CO-R3 | writer rotation at 500k context |
| CO-R4 | one pure-move split of the oversized checker files after the last merge, on this branch |
| CO-R5 | validation cuts and what is never cut |
| CO-R7 | time boxes and the code freeze (2026-10-24 21:00 GST); OR5 ejection |
| CO-R8 | C11 fixes HIR023 first; this branch merges it at once |
