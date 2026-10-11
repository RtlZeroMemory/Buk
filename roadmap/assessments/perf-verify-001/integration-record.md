# PERF-VERIFY-001 integration record

Integration branch `slice/perf-verify-001` (worktree `perf-verify-001`), base
`origin/main` `efbff990`, for Sprint 3 of the
[compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-VERIFY-001.md)). Members are merged `--no-ff` in the
order the coordinator orders, each at its CLEARED head, per
[orchestration](../../../development/orchestration.md) §2 phase 3. This record
holds every merge, conflict decision and post-merge selection, and the
integration-only work done once on the combined tree; member evidence lives in
the member matrices (`members/<member>.md`, merged with each member).

## 0. Base

- Base `efbff990` (Sprint 2 landed at `f5ba5310`; `efbff990` adds only its gate
  records). Base Release build passed (0 warnings, 0 errors, 129.7 s,
  `DOTNET_PROCESSOR_COUNT=2`); `grants` passed after one grant pass (20 lib
  packages prepared).

## Members

| Member | Branch | Tasks |
| --- | --- | --- |
| POLICY | `slice/perf-verify-001-policy` | T3.1, T3.5, T3.11, T3.6 (pinned test) |
| PLANS | `slice/perf-verify-001-plans` | T3.2, T3.3 |
| AWAIT | `slice/perf-verify-001-await` | T3.4 |
| DENSE | `slice/perf-verify-001-dense` | T3.7, T3.12 |
| HIR | `slice/perf-verify-001-hir` | T3.9, T3.10 |
| REPEAT | `slice/perf-verify-001-repeat` | T3.8, T3.13 |
| MEAS | `slice/perf-verify-001-meas` | T3.16, T3.15 |
| APPFACTS | `slice/perf-verify-001-appfacts` | APPFACTS1 (R61, R62, R64) |
| CONFREF | `slice/perf-verify-001-confref` | CONFREF1 (R61, R65, R66) |
| FIX | `slice/perf-verify-001-fix` | FINAL-FACTS F1 (R68) |

Merge-order constraint (ruling R5): PLANS and AWAIT merge before POLICY
(Production verifies SemanticGeneric only after the facts have moved). Every
other order is the coordinator's.

## Merges

| # | Member | Member head (CLEARED tree) | Merge commit | Conflicts | Post-merge selections |
| --- | --- | --- | --- | --- | --- |
| 1 | REPEAT (T3.8 `skipped-ruling(R34)`, T3.13) | `95d8978c` (tree `15c9e113`) | `4275c8dc` | none (first merge) | 292/292 and 349/349, see [REPEAT merge](#1-repeat) |
| 2 | HIR (T3.9, T3.10 `measured-short`) | `69a8b328` (tree `0f6dc7e2`) | `34acc8de` | none textual (`test-affinity.json`, `compiler-architecture.json`, `Buk.Tests.fsproj` auto-merged) | 2,062/2,062 and 292/292, see [HIR merge](#2-hir) |
| 3 | DENSE (T3.7 re-scoped by R46, T3.12 `measured-short`, R43) | `fc335b86` (tree `c91684bb`) | `1516792d` | none textual (`test-affinity.json`, `compiler-architecture.json`, `Buk.Tests.fsproj` auto-merged) | 919/919 and corpus 4,746/4,746, see [DENSE merge](#3-dense) |
| 4 | MEAS (T3.16, T3.15) | `a27321ea` (tree `df3d3774`) | `f01f8d3c` | none textual (`tools/compile-scale.ps1`, `compiler/incremental-compilation.md` auto-merged) | 320/320, `harness-test` and `harness-test -WithCompiler` passed, see [MEAS merge](#4-meas) |
| 5 | PLANS (T3.2, T3.3) | `8e6ab3e3` (tree `0058ba68`) | `3cb31062` | `test-affinity.json`, `Buk.Tests.fsproj` (union); R46 rule applied in the merge | corpus 4,762/4,762; focused 1,953/1,954 (`t3-7`, R58), see [PLANS merge](#5-plans) |
| 5a | PLANS fixes (R58, R59) | `977d45b9` (tree `41d25ad8`) | `374468a5` | none textual; interaction fix in the merge (`DenseParityTests` `SyntheticPoints`) | corpus 4,762/4,762; focused 1,964/1,965 then `t3-7` re-captured (`55bc76c4`); comparison: listed classes only, see [PLANS fixes](#5a-plans-fixes) |
| 6 | POLICY (T3.1, T3.5, T3.11, T3.6 pinned test), ahead of AWAIT by R67 | `6839381f` | `81f64c37` | `PackageCompilation.projectPackageInterface` (HIR claim check vs request policy); R11 mapping in the merge | focused 4,097/4,098; corpus + sample 4,760/4,766; every failure an AWAIT-moved await case, see [POLICY merge](#6-policy) |
| 7 | AWAIT (T3.4, R63 fix pass) | `71f0d29c` | `67c2f376` | `test-affinity.json`, `Buk.Tests.fsproj` (union), `MirAsync.fs` (doc line); R41/R46/R52/R53/R63/R23 wiring in the merge | one combined run with APPFACTS, see [AWAIT and APPFACTS](#7-await-and-appfacts) |
| 8 | APPFACTS (APPFACTS1, R61, R62, R64) | `8f95c67c` | `3971158b` | `test-affinity.json` (union); bound-child test retargeted | corpus + sample 4,779/4,779; focused 4,595/4,595 after FP1 (`fef43407`), see [AWAIT and APPFACTS](#7-await-and-appfacts) |
| 9 | CONFREF (CONFREF1, R61, R65, R66) | `cf57fad8` (tree `0be4a1ac`) | `80453b88` | `decision-log.md` CONFREF1 row (CONFREF's ratified text); interaction fixes R69 and the FP1 x CONFREF1 parity composition in the merge | one combined run with FIX, see [CONFREF and FIX](#8-confref-and-fix) |
| 10 | FIX (FINAL-FACTS F1, R68) | `24be7fd7` | `939ced87` | `ApplicationLocalsTests.fs` SealedShape comment (both notes kept) | focused 4,755/4,755; corpus + sample 4,787/4,787; dogfood grants pass |

## 1. REPEAT

- Merge `4275c8dc` = `fed0f077` + `95d8978c`; no conflicts. The merge tree
  differs from REPEAT's cleared head only by this record
  (`git diff 95d8978c 4275c8dc`: one file).
- Build passed (0 warnings, 0 errors); `grants` passed (compiler changed).
- REPEAT's READY selection on the combined tree:
  `Category=WireClosure|Category=ImportFacts|FullyQualifiedName~ImportAdmission|Slice=projection|FullyQualifiedName~ProjectionConcurrency`
  292/292 passed (TRX `.buk/test-results/d4bda9bd7ebd46959ac32ba1b7d56ebc`),
  the same count as REPEAT's fix-pass evidence (TRX `d75dd714`).
- Cross-member contracts:
  `Slice=architecture|FullyQualifiedName~FactProducerGate|FullyQualifiedName~PrimitiveInventory|Category=PerfParity`
  349/349 passed (TRX `.buk/test-results/1eae8502d98c46c783cca30ac432ea33`).
- No earlier merged member.

## 2. HIR

- Merge `34acc8de` = `bdbbb9ce` + `69a8b328`; no textual conflict.
  Auto-merged shared files, each a union of rows:
  `development/test-affinity.json` (`HirCallSummaryTests` → `Slice=semantics`),
  `status/compiler-architecture.json` (`HirCallSummaries.fs`),
  `tests/Buk.Tests/Buk.Tests.fsproj` (`HirCallSummaryTests.fs`).
- HIR's production call sites (`CompilerSession`, `PackageCompilation`,
  `SourceFreeCompilation`) pass `HirContractCheck.PublishedClaims` explicitly;
  the `VerificationPolicy` mapping (R11, R30) waits for POLICY's merge.
- Build passed (0 warnings, 0 errors); `grants` passed.
- HIR's READY selection plus the cross-member contracts on the combined tree:
  `Slice=semantics|Category=HIR|Category=HirVerifier|Category=HirContracts|Category=PerfParity|FullyQualifiedName~InterfaceRequest|FullyQualifiedName~NativeOutputParity|Slice=architecture|FullyQualifiedName~FactProducerGate|FullyQualifiedName~PrimitiveInventory|FullyQualifiedName~Ffi`
  2,062/2,062 passed (TRX `.buk/test-results/1a6cb7b494b443dbbde2dd5608ecfe5b`;
  HIR's head: 1,957, without REPEAT's tests in the union).
- REPEAT's selection (HIR touched `SourceFreeCompilation.fs`, REPEAT's closure
  region): 292/292 passed (TRX `.buk/test-results/e76693cd7a1b4b25946adec336afe99c`).

## 3. DENSE

- Merge `1516792d` = `7b83fbd9` + `fc335b86`; no textual conflict.
  Auto-merged shared files, each a union of rows:
  `development/test-affinity.json` (`DenseAnalysisTests` → `Slice=mir`,
  `DenseParityTests` → `Category=PerfParity`), `status/compiler-architecture.json`
  and `src/Buk.Mir/Buk.Mir.fsproj` (`DenseAnalysis.fs`; the fsproj had no
  concurrent edit), `tests/Buk.Tests/Buk.Tests.fsproj` (the two test files).
  `FactProducerGateAllowlist.fs` changed only on DENSE's side.
- DENSE edited no HIR or REPEAT file (`MirRelationInference.fs` is REPEAT's
  region for T3.8, which REPEAT did not commit, R34), so their selections were
  not rerun; `Slice=architecture` and `Category=PerfParity` cover their parity
  goldens.
- Build passed (0 warnings, 0 errors); `grants` passed.
- DENSE's READY selection on the combined tree:
  `Category=DenseAnalysis|Category=PerfParity|FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~MirBorrowTests|FullyQualifiedName~BorrowStructureTests|FullyQualifiedName~BorrowDiagnosticTests|FullyQualifiedName~NativeCollectionTests|FullyQualifiedName~HirVerifierTests|Category=BorrowMatrixSample|FullyQualifiedName~FactProducerGate|FullyQualifiedName~PrimitiveInventory|Slice=architecture|FullyQualifiedName~MirVerifierTests`
  919/919 passed (TRX `.buk/test-results/46d589d7cf0540afb139174ddcbfbec7`).
- Corpus (borrow analyses changed): `Category=Corpus` 4,746/4,746 passed
  (TRX `.buk/test-results/ae0e9439de1f4a63b2c75e021a9f03e7`).
- Carried to later merges (R46): DENSE's `a8093a05` turned
  `MirFunctionGraph`'s five point maps (`Entries`, `Terminators`,
  `Predecessors`, `FlowSuccessors`, `FlowPredecessors`) and
  `BorrowStoreGraph.Environments` into `DenseMap`s. Its transformation rule
  (matrix row T3.7-GRAPH) is re-applied to code PLANS (`MirFacts.withPlannedPoints`,
  planned events) and AWAIT add. `DenseParityTests` (`t3-7.json`) hashes work and
  diagnostic text; a later decided change that moves it is re-captured only
  under a recorded delta (its header's rule).

## 4. MEAS

- Merge `f01f8d3c` = `17f4045a` + `a27321ea`; no textual conflict.
  `tools/compile-scale.ps1` auto-merged DENSE's pathology region (the
  `chained-generic` shape, `Get-PathologyGrowthFits`, its fixture checks) with
  MEAS's `-ViaHost` route, edit recipes, oracles and self-test; the merged
  script parses with no error and both harness self-tests below pass over it.
  `compiler/incremental-compilation.md` auto-merged REPEAT's selection-index
  paragraph with MEAS's text. `TestHelpers.fs`: only MEAS's one-line
  `Helpers.run` change (R49) so far; the POLICY merge reconciles it.
- MEAS touched no HIR, REPEAT or DENSE source file (DENSE's
  `compile-scale.ps1` region is covered by the harness self-tests), so their
  selections were not rerun.
- Build passed (0 errors); `grants` passed (compiler changed).
- MEAS's READY selection plus `Slice=architecture` on the combined tree:
  `Slice=client|FullyQualifiedName~RequestInputTests|FullyQualifiedName~CompilerClientTests|FullyQualifiedName~LibraryArtifactCacheTests|Category=CompileHost|Category=LinkReceipt|Category=StoreIndex|Category=LibraryCache|Category=PreparedStd|Slice=architecture`
  320/320 passed (TRX `.buk/test-results/75353b7850c54def9f291c04daa69f68`).
- `harness-test`: exit 0 (harness-state, architecture, architecture-self-test
  46 rejection cases, harness-self-test).
- `harness-test -WithCompiler`: exit 0, including `PASS scale workloads:
  generated 1k program builds and exits 42, one-shot and through the compile
  host (a new edit per round, compiled)` (the real 1k `-ViaHost` smoke run).
- Linux paths (R14), members merged so far: MEAS's Linux lane ran on its own
  branch. REPEAT, HIR and DENSE changed no Linux path (`LinkPlan`,
  `CompilationHost` process code, client, store, backend platform code;
  DENSE's `MirStoreRecovery.fs` is borrow store recovery, not the artifact
  store). To be completed after the remaining merges.

## 5. PLANS

- Merge `3cb31062` = `232cb8fe` + `8e6ab3e3`. Conflicts:
  `development/test-affinity.json` and `tests/Buk.Tests/Buk.Tests.fsproj`, both
  a union (DENSE's `DenseAnalysisTests`/`DenseParityTests` rows beside PLANS'
  `FactPlanTests`). Auto-merged: decision log (VC1-L, VC1-T rows),
  `BorrowAccesses.fs`, `BorrowModel.fs`, `Buk.Mir.fsproj` (`MirDeferPlan.fs`,
  `MirReclaimPlan.fs` beside `DenseAnalysis.fs`), `MirFacts.fs`,
  `compiler-architecture.json`, `BorrowRelationTests.fs`,
  `FactProducerGateAllowlist.fs` (union of DENSE's and PLANS' rows).
- `MirBorrow.deriveBoundaryLoans`: PLANS' one line
  (`BorrowAccesses.withPlannedPoints program boundaryFacts function'`) sits
  after the boundary facts, beside DENSE's internals (R32, R41); AWAIT's strip
  and `collectBoundaryLoans` come with its merge.
- R46 interaction, in the merge commit: `MirFacts.withPlannedPoints` builds the
  extended graph's `FlowSuccessors` (`DenseMap.group`), `FlowPredecessors`
  (`DenseMap.group` over swapped edges), `Predecessors` (the flow predecessors,
  then each synthetic exit's base predecessors, `DenseMap.ofSeq`: last wins, as
  `Map.add`) and `Entries` (base entries, then the planned ones,
  `DenseMap.ofSeq`), with size = first planned id + planned count; it rebuilds
  `ExitsByPredecessor` from the extended graph's own exits and predecessors
  (R39). `FactPlanTests.pointOf` reads `Entries` through `DenseMap.toSeq`
  (ascending, as `Map.findKey`). Exactness: PLANS' `PlannedPointsTests`,
  `PlannedUsesTests` and parity goldens (`t3-2`, `t3-3`) pass on the combined
  tree, and the corpus is green.
- Build passed (0 warnings, 0 errors); `grants` passed.
- Corpus: 4,762/4,762 passed (TRX `.buk/test-results/86a4fc5f604042f5a50b069bc69f1ea2`).
- PLANS' READY selection with DENSE's (shared borrow files):
  `Category=PerfParity|FullyQualifiedName~FactProducerGate|Slice=architecture|Category=MirPlans|FullyQualifiedName~MirVerifierTests|FullyQualifiedName~MirBorrowTests|FullyQualifiedName~MirAsyncTests|FullyQualifiedName~BorrowDiagnostic|FullyQualifiedName~reclaim|Category=DenseAnalysis|FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~BorrowStructureTests|FullyQualifiedName~NativeCollectionTests|FullyQualifiedName~HirVerifierTests|FullyQualifiedName~PrimitiveInventory|Category=BorrowMatrixSample`
  1,953/1,954 (TRX `.buk/test-results/624bdd57d16547f09d9e00a41dded638`); the
  one failure is `DenseParityTests` (`t3-7`), below.
- Dogfood `grants -Manifest` PASS for bsum, Rift and Weave.
- mirWork (numeric policy, Production): 7,165,127 (`.buk/perf/np-int-plans.json`),
  equal to PLANS' head: +181,330 (+2.6%) against 6,983,797 before POLICY (R22).
- `t3-7` delta (uncommitted instrumentation dumping each case's pre-hash text;
  pre-PLANS `232cb8fe` in the experiment worktree `perf-s3-int-exp` against the
  merge): 66 of 100 corpus cases moved, the 100 relation rows did not. 64 are
  work-only (SemanticGeneric borrow work +33 to +2,963, every delta positive:
  the planned defer and reclaim events PLANS adds). Two change a diagnostic,
  and both reproduce on PLANS' head alone (`8e6ab3e3` built in the experiment
  worktree):
  - `fail/borrow-fix-defer-alias/defer-alias-holder-read-while-pending`
    SEM202: primary 13:1 (length 162, the whole line) → 13:127 (length 12, the
    read of `h`); related spans unchanged; the header pins no position.
  - `fail/borrow-fix-g10b2/g10b2-temp-direct-escapes` SEM329 @ 15:5
    unchanged; related "'outer' is used later here" 20:5 (the return's use of
    `outer`) → 19:13 (`Clobber()`, which does not use `outer`).
  Sent to the coordinator as a QUESTION; the re-capture waits for its ruling.
- Ruling R58: (A) accepted under VC1-L; (B) is fixed on PLANS' branch and
  merged as a PLANS fix; `t3-7` is re-captured after that merge.
- Full-diagnostics comparison (R58), pre-PLANS `232cb8fe` against the merge
  `3cb31062`: every corpus case's build outcome (`ok` or the complete
  `buk.cli-diagnostics.v1` document: IDs, primary ranges, messages, related
  spans with labels, notes) and every borrow-matrix sample case's build exit and
  stderr (sample seeded by `efbff990c37033f0ba6f9016fc43d94a6670b77a` on both
  sides). Tool, uncommitted and reusable for the final base-versus-candidate
  run: `.buk/int-diag/diag-dump.patch` (a `BUK_DIAG_DUMP` hook in `CorpusTests`
  and in the borrow-matrix engine), `run-dump.ps1`, `compare.py`. Result:
  corpus 4,718 cases on both sides, 39 changed, 16 new (PLANS' new cases);
  matrix sample 3,005 cases on both sides, 43 changed (corpus mirrors, plus
  `g10b-sf-wrap-store-outer`, `g3b2/st03`, `g3b2/st04`, `g4b/yq1`, `yq3`,
  `yw03`, `yx03`). Classification:
  - VC1-L location corrections: `write-before-pending-defer` (R33),
    `g10b-ownedarray-set-outer` (R40), `defer-alias-holder-read-while-pending`
    (R58 A); same class, not yet listed: the other five
    `fail/borrow-fix-defer-alias/defer-alias-*-holder-write` and
    `read-after-holder-write` cases (13:1 whole line → the true access), and
    `g10-scratch-helper-owner-escape-store`, `g10b-helper-wrap-store-outer`,
    matrix `g10b-sf-wrap-store-outer` (SEM329 18:5 → 13:5 as R40, with their
    related spans changed too: "'temp' is borrowed here" moves from the scratch
    block to the inner statement and "'temp' is declared here" is added).
  - R42 and R51 new true witnesses: `rr24-copy-view-cannot-outlive-use-owner`
    (R42); the 12 R51 corpus cases and their matrix mirrors (including
    `g3b2/st03`, `st04`); their positions shift by the one header line PLANS
    added.
  - (B), being fixed: the seven `g10b2`/`g10b2b` SEM329 cases (corpus and
    matrix): "'outer' is used later here" moves to an unrelated call.
  - Unlisted: (U1) "is changed here" → "is moved here" (message and note) when
    a borrowed holder is overwritten (`h.A = .None` and similar): corpus
    `n33-var-holder-is-overwrite-live`, `g4b2b1-intoiter-reassign-then-read`,
    `field-alias-holder-replaced-live`, `field-alias-list-holder-replaced-live`,
    `g4b-z13`, `g4b-z5`, `g4b-z9`; matrix also `yq1`, `yq3`, `yw03`, `yx03`.
    The planned cleanup of the overwritten value now conflicts first and is
    rendered as a move. (U2) a related span "'s' also borrows 'h' here" is
    added: `g4b2b5-ba10-alias-span-outlives-alias-holder-write`, `g4b-z8`,
    `g4b-z9` (corpus and matrix).
  - VC1-T: no change among existing cases (its cases are among the 16 new).
- Ruling R59: (B) and U1 fixed at their owner (PLANS); U2 removed by the same
  rule; the unlisted VC1-L cases accepted only as reproduced by PLANS'
  Primitive-only experiment (R59.L, listed in PLANS' matrix).

## 5a. PLANS fixes

- Merge `374468a5` = `9896ec5d` + `977d45b9` (PLANS' `d632308b`: a used-later
  witness prefers a use at a source point, `RelationInput.SyntheticPoints` and
  `nearestUseAmong` in `Relations.fs`, `BorrowSolve.fs`; `b1b5c2ab`,
  `081aa263`: `relocatePlanned` drops a planned conflict that shares its site
  and borrowed place with the user statement's conflict, a scope end excepted;
  `WitnessUseTests`). No textual conflict: `Relations.fs` auto-merged beside
  DENSE's dense sets (PLANS' change touches only the witness search).
  Interaction fix in the merge commit: `DenseParityTests`' seeded
  `RelationInput` sets `SyntheticPoints = Set.empty` (an empty set keeps the
  witness search exactly as before, so the relation rows of `t3-7` do not move).
- Build passed (0 warnings, 0 errors); `grants` passed.
- PLANS∪DENSE selection plus `FullyQualifiedName~WitnessUse`: 1,964/1,965
  (TRX `.buk/test-results/89c753fdbb374afd9342a0dee5aa13d2`), the one failure
  `t3-7`, re-captured below; afterwards `DenseParityTests` 1/1.
- Corpus: 4,762/4,762 (TRX `.buk/test-results/8db8622064ba4c9aa364ada8a4e30332`).
- mirWork: 7,165,127 (`.buk/perf/np-int-plans-fix.json`), unchanged by the
  fixes (the witness search runs only on rejecting programs).
- Full-diagnostics comparison, pre-PLANS `232cb8fe` against `374468a5`
  (`.buk/int-diag/plans-232cb8fe-vs-374468a5.md`; both dump runs passed in
  full: corpus 4,762/4,762, sample 4/4): corpus 4,718 on both sides, 23
  changed, 16 new; matrix sample 3,005 on both sides, 26 changed; no outcome
  change. Every change is in a listed class: R33
  (`write-before-pending-defer`), R40 (`g10b-ownedarray-set-outer`), R42
  (`rr24`), R51 (`box-element-access` ×2, `g3b1-v01..v03`, `g3b3-x02..x06`, and
  matrix `g3b2/st03`, `st04`), R57 F3 and R51 (`g4b-y13`, `g4b-y16`), R58 A
  (`defer-alias-holder-read-while-pending`), R59.L (the five other
  `defer-alias-*` cases, `g10-scratch-helper-owner-escape-store`,
  `g10b-helper-wrap-store-outer`, matrix `g10b-sf-wrap-store-outer`). The
  (B), U1 and U2 cases are gone from the comparison. PLANS' own comparison
  (`efbff990` against `081aa263`) found the same 23 and 26.
- `t3-7` re-captured in `55bc76c4` (`#decided-delta`): 66 of the 100 pinned
  corpus cases move, the 100 relation rows do not; 65 are work-only
  (SemanticGeneric borrow work +33 to +2,963 per case, +63,356 in total,
  every delta positive: the planned events' charges and, on rejecting
  programs, R58's witness search, PLANS r3 F1); one diagnostic,
  `defer-alias-holder-read-while-pending` (R58 A). The same 100 keys: the new
  hashes come from a dump of each pinned case at `374468a5`; the capture mode
  was not used because PLANS' new corpus cases would change its fresh pick.


## 6. POLICY

- Order: R67 relaxes R5 deliberately; POLICY merges before AWAIT and APPFACTS
  (nothing lands in between). The intermediate tree's Production failures must be
  exactly the await-fact cases AWAIT moves.
- Merge `81f64c37` = `5d446b59` + `6839381f`. One textual conflict:
  `PackageCompilation.projectPackageInterface` (HIR's `HirContractCheck.PublishedClaims`
  argument against POLICY's request policy, which had called the `Hir.verifyLibrary`
  test facade). The other shared files auto-merged, among them `TestHelpers.fs`
  (MEAS's `Helpers.run` line, R49, and POLICY's helpers both kept),
  `CompilationHost.fs`, `CompilerSession.fs`, `SourceFreeCompilation.fs`,
  `MirBorrow.fs`, `MirVerification.fs`, `FactProducerGateAllowlist.fs`,
  `test-affinity.json`, `compiler-architecture.json`, `tools/buk.ps1` and
  `tools/compile-scale.ps1`.
- R11/R30 mapping, done in the merge: `VerificationShadow.hirContractCheck`
  (Production → `PublishedClaims`, Paranoid → `ResolvedComparison`, Shadow →
  `ResolvedReport`) and `VerificationShadow.reportHir`. `reportHir` turns each Shadow
  contract difference into a shadow record (phase `HIR`, rule `contract:<contract>`,
  ID HIR088, located at the function's origin through the new
  `DriverVerification.Locate`). It keeps HIR's canonical order, and shadow-assert fails
  the request with every record. All five HIR call sites use it: `CompilerSession`
  `Hir` and `PublicProjection`, `PackageCompilation` interface and leaf, and
  `SourceFreeCompilation`. The leaf and source-free routes now create the driver
  verification before HIR. The interface-only projection uses
  `VerificationShadow.forBoundModule`, whose records have no case.
- R12: `SourceFreeDependencies.fs` (the incremental wire closure) reads no policy.
- Interaction fix: `FactPlanTests` calls `Pipeline.verifiedContracts Paranoid`
  (SemanticGeneric admission with re-derivation, as before POLICY).
- POLICY's end-to-end Shadow defer test was retargeted, not deleted. With PLANS'
  planned defer events, its fixture (`defer-alias-read-after-holder-write`) is
  rejected at SemanticGeneric. The test now asserts that Production, Paranoid, Shadow
  and shadow-assert report the same SEM outcome and that Shadow writes no record.
  POLICY's skipped-check, record and driver-transition tests still pin the recording
  mechanism. New test: `VerificationPolicyTests."each policy selects its HIR contract
  check and Shadow records every contract difference"`.
- `Instantiated` stays verified for every function (`MirAdmission.verifyInstantiated`)
  until AWAIT's rewritten set is wired (R52, R53).
- Build passed; `grants` passed.
- Focused selection (POLICY's READY set plus HIR's and PLANS∪DENSE's):
  4,097/4,098 (TRX `.buk/test-results/a19c3c26812f469e9dd176f3777df8dc`). The
  one failure is `ModeParityTests` `fail/memory-safety/await-result-loan-write-next-statement`
  (Production accepts it, Paranoid rejects it), one of the three await cases.
- Corpus + `BorrowMatrixSample` in Production: 4,760/4,766 (TRX
  `.buk/test-results/df484005bf2e46d9b3bd505128fe216e`). Corpus failures: the three
  await cases `fail/memory-safety/await-call-result-loan-write`,
  `await-result-loan-write-next-statement` and `await-result-loan-write-later-statement`.
  Matrix shards 0 to 2 fail on the three g2b2 iterator-pull mirrors from POLICY's
  shadow list. `rr15b-pull-item-kept-across-write` is accepted (wrong-code, exit 7).
  `rr15b-generic-iterator-pull` and `rr15d-generic-iterator-first-item` are accepted
  where a known failure is recorded (stale-known-failure). AWAIT's matrix row
  T3.4-shadow lists exactly these three as rejected by SemanticGeneric through the
  R20 strip on its branch. `runtime-spawn-direct-change-parent-write` stays rejected
  (the kept Instantiated verifier, R52). Nothing else changed: no other interaction.
- `harness-test`: PASS (architecture-self-test 50 rejection cases).
- mirWork: 6,153,419 (`.buk/perf/np-int-policy.json`, Production). That is
  -1,011,708 against the PLANS-fixes tree (7,165,127) and -830,378 (-11.9%) against
  the base 6,983,797. The two members' deltas would add up to 6,173,724 (POLICY's
  branch after R52 was 5,992,394, -991,403; PLANS was +181,330). The combined tree
  is 20,305 lower. My reading: SemanticGeneric work is reused when PLANS' charges and
  POLICY's skipped later-phase verification meet. Not separately measured.


## 7. AWAIT and APPFACTS

- R67: merged back to back with one combined verification run.
- AWAIT merge `67c2f376` = `767e2083` + `71f0d29c`. Conflicts: `test-affinity.json` and
  `Buk.Tests.fsproj` (union); `MirAsync.fs` (AWAIT's doc line on the shared
  `containsAwait`). Interaction wiring in the merge commit:
  - R41/R32: `collectBoundaryLoans` runs strip, then PLANS' planned points, then collect,
    and carries the planned locations (`BoundaryLoanCollection.PlannedLocations`) to
    `deriveBoundaryLoans`' `relocatePlanned`. R46: `InvokedEnvironments` is a `DenseMap`.
  - R52/R53 and R63: `MirAdmission.verifyRewritten`. Every policy verifies fresh, as
    mir-work, the functions instantiation rewrote (Instantiated; its body-wide checks
    always run) and the functions specialization resolved Suspending (Specialized;
    nothing runs for an empty set). The functions outside each scope are a skipped check:
    Paranoid verifies the whole body, and Shadow records rejections there as
    `Instantiated` or `Specialized` records (derivation and Instantiated rejections
    concatenated). `suspensionConflictsWithWork` ignores the resolved set.
  - R23: `MirVerification.semanticPlannedUses` applies PLANS'
    `MirReclaimPlan.plannedUses` to a body and its effective definitions (projection stores
    classified over the body's own functions and templates). It is passed lazily to
    `MirAsync.semanticPlan`, `withSemanticPlans` and `frameValid`:
    - from lowering (definitions: the body's types plus one materialization's);
    - from instantiation (the instantiated types);
    - from SemanticGeneric application planning;
    - from the frame check (`MirTypeFacts.PlannedUses`, the same inputs).
    Producer and checker therefore agree by construction.
  - REV-AWAIT r2 P2: lowering materializes once, with the real `checkWork`, for the closure
    types and the planned-use definitions; `semanticClosureTypesOf` is deleted.
  - Test call sites follow the new shapes (`FactPlanTests`, `MirAsyncTests`, and
    `AwaitFactTests`' explicit Paranoid contracts form).
- APPFACTS merge `3971158b` = `67c2f376` + `8f95c67c`. Conflict: `test-affinity.json`
  (union). AWAIT g4 and APPFACTS compose without textual conflict: the R53 rewritten set sits
  beside the retained applications and the novel `ApplicationLocals`, and
  `boundaryLoanProgram` reads `ApplicationLocals`. The deleted BorrowDiagnosticTests
  bound-child SEM125 test is retargeted as a positive test that builds and exits 46 (`"an
  already bound child whose application keeps its template facts is accepted and runs"`).
- Build passed; `grants` passed; dogfood `grants -Manifest` passed for bsum, Rift and Weave.
- Corpus + `BorrowMatrixSample` in Production: 4,779/4,779 (TRX
  `.buk/test-results/49ea253320db4451b6f0175bb5ac2092`). Production corpus failures are
  zero. The three await cases and the three g2b2 matrix mirrors are rejected at
  SemanticGeneric. `runtime-spawn-direct-change-parent-write` and its matrix mirror are
  accepted (exit 46).
- Focused selection (AWAIT's, APPFACTS', POLICY's, HIR's and PLANS and DENSE's): the first
  run gave 4,300/4,595 (TRX `.buk/test-results/c3e3ad450961438f95c7d237407d5a22`). The 295
  failures were:
  - t3-2 (122) and t3-3 (168): PLANS' Primitive goldens, moved by the FP1 shape fields;
  - t3-7: two work-only rows;
  - ModeParity and InstantiationScope: pins of the moved fail case;
  - the R23 theory on two matrix files the build rejects (known failures).
  After the fixes and the FP1 re-capture: 4,595/4,595 (TRX
  `.buk/test-results/2020365165a44f19b9d345f099c588ee`).
- FP1 (R9, R64), the sprint's one re-capture, is in `fef43407` (`#decided-delta`):
  - Moved: t1-4 50/50, t1-5 20/20, t1-6 50/50, t3-2 122/122 and t3-3 168/168. Every
    sealed-MIR fingerprint moves, because APPFACTS1 adds a field to `UncheckedMir` and to
    the authority.
  - `SealedShape` normalizes both decided changes. It leaves out `ApplicationLocals`
    (body and authority). It leaves out the await fields before specialization and
    compares them as points from Specialized on (R63 F6).
  - `SealedShapeParityTests` recomputes the comparison against `t3-fp1.json`: 410 rows
    captured with the same form at `efbff990` in the experiment worktree. All 410 are
    equal.
  - AWAIT's `t3-4` and APPFACTS' `t3-appfacts` comparisons and fixtures are deleted, since
    one comparison covers both.
- R68 recorded delta (`#decided-delta`): the Specialized await plan takes the R23 planned
  uses (FINAL-FACTS F1), in `prepareSpecialization` and `frameValid`'s Specialized arm. One
  sealed-MIR row moves, `t1-6/run/recursive-storage/bounded-template-async-consumed`
  (SpecializationResidual `t1-6.json` and `t3-fp1.json`), by its Specialized await points only:
  with the planned uses disabled (experiment, reverted) both goldens hold at their earlier
  values. Primitive rows (t1-4, t3-2, t3-3), objects and executables are unchanged.
- t3-7 recorded delta (rule of item 10): dumps at `767e2083` and on the combined tree. Two
  pinned cases move, by SemanticGeneric borrow work only:
  - `run/borrow-fix-g4a/external-completer-terminal-disposition`: 19,030 to 19,025;
  - `run/borrow-typed-edges/maperror-handles`: 10,843 to 10,831.
  The cause is AWAIT's await strip (R20/R41). Decisions are unchanged. Only those two
  hashes are rewritten, for the same 100 keys.
- R23 test: `AwaitFactTests."SemanticGeneric await live sets equal Primitive's"` passes over
  every awaiting run corpus case and every accepted awaiting matrix file. A matrix file the
  build rejects compares nothing. `fail/memory-safety/await-result-kept-by-defer` joined the
  SemanticGeneric-alone await cases and passes. The ThreadCrossingTests use-guard row
  passes.
- mirWork: 6,088,773 (`.buk/perf/np-int-await-appfacts.json`, Production). That is -64,646
  against the POLICY merge (6,153,419) and -895,024 (-12.8%) against the base 6,983,797.
  AWAIT's branch alone measured -57,761.
- The R52/R63 scopes now carry AWAIT's sets. Still open: the R61 empty-scope shadow run and
  the seam decision, and AWAIT r2's note on residual interface sites at specialization.

## 8. CONFREF and FIX

- CONFREF `cf57fad8` (branched from INT `9896ec5d`) merged `--no-ff` as `80453b88`; FIX
  `24be7fd7` (branched from `1514d645`, ruling R68) merged as `939ced87`. One combined
  verification run covered both (coordinator's order).
- Conflicts:
  - `development/decision-log.md`: the CONFREF1 row. CONFREF's ratified text is taken and
    AWAIT's proposed version is dropped; the APPFACTS1 row is kept.
  - `tests/Buk.Tests/ApplicationLocalsTests.fs` (FIX merge): the SealedShape comment keeps
    both notes.
  - Std.Kernel lock files merged without conflict (CONFREF's regenerated locks; INT changed
    no Std source after `9896ec5d`).
- Interaction defect R69 (neither member alone; found by the discovery run on the merged
  tree, 4,779/4,783: corpus `run/memory-safety/g10b-collect-shared-claim-valid` and
  `run/memory-safety/g3c-default-collect-fail-path-closes`, their two matrix mirrors, and the
  `t3-2` DeferPlanParity row of the first, all `MIR061 invalid imported boundary place`, an
  internal compiler error, under Production and Paranoid):
  - Std.Kernel `CollectStep[I]` awaits `I.Next(change iterator)`, which stays an interface call
    at Instantiated (a Selectable call resolved at specialization). AWAIT's await strip (R20,
    R28) lets the borrow solver read that awaited call's result relations; before AWAIT the
    `MirAwait` form issued none.
  - CONFREF1's class-B fallback gives `Resources -> Iterator` the inferred `ItemRelation`
    `BackedBy(result.Some.State <- self.State)`.
  - `BorrowCalls.effectiveInterfaceRelations` returned the slot's declared result type
    (`Option[Self.Item]`, whose payload is the associated placeholder), so the result path
    `Some.State` did not resolve and the carrier was missing.
  - Fix at the owner: with an exact conformance, the call's result type is the bound member's
    (the devirtualized call's reading, `FunctionAt` or `Imports` of the binding's target); a
    member the body does not hold, and a call without an exact conformance, keep the slot's.
  - Regressions: the two corpus cases and mirrors, and the new run case
    `run/relations/confref-collect-forwarded-item-field` (an explicit `.Forwarded` relation
    into `result.Some.State` across Collect's awaited generic `Next`): `MIR061` before the fix,
    passing after.
  - A generic-conformance twin (`conform[T] Resources[T] to Iterator`) could not be written:
    the front end rejects every variant for unrelated reasons (SEM095/SEM100/SEM124 on a
    generic `@cleanup` owner). For a template member, `FunctionAt` holds no concrete body at
    Instantiated, so such a call keeps the slot's result type (the behaviour before R69).
- Parity composition (FP1 x CONFREF1, each decided delta recorded once):
  - `confref1-over-t3-3.json`: CONFREF captured its three migrated rows at `9896ec5d`, before
    FP1's shape change; re-captured on the combined tree (the note says so). FP1 stays recorded
    in `t3-3.json` itself (`fef43407`).
  - New `confref1-over-t3-fp1.json`: the same three rows of the normalized FP1 comparison (the
    migrated sources), chained by `SealedShapeParityTests`, which now reports every differing
    row instead of the first.
  - R68's delta (FIX) edits one disjoint row, `t1-6/run/recursive-storage/bounded-template-async-consumed`,
    in `t1-6.json` and `t3-fp1.json`.
  - Every other golden passes unchanged, including CONFREF's `confref1-over-t1-7`, `-t1-11`,
    `-t2-1`, `-t3-13` chains (NativeOutputParity, ImportFacts, InterfaceRequest, WireClosure).
- R46 rule: CONFREF branched after the DENSE merge, so its code already uses `DenseMap`;
  nothing to re-apply.
- Evidence on `939ced87` (Production, uncapped, one chain):
  - `grants`: 20 Std packages re-prepared (Std.Kernel `.bki` changed), strict numeric policy
    needs no further grant.
  - Focused selection plus CONFREF's (`Slice=projection|Category=WireClosure|...`, the handoff
    selection with ImportFacts, BorrowRelationTests, PerfParity, architecture, FactProducerGate,
    PrimitiveInventory, AwaitFacts, MirAsyncTests, ModeParity): 4,755/4,755 (TRX
    `a8259ce25b274b02a0161b4e17d8bb12`).
  - `Category=Corpus|Category=BorrowMatrixSample`: 4,787/4,787 (TRX
    `4e34d728aca04346b1c0010ab37bc50f`).
  - Dogfood `grants -Manifest` bsum, Rift, Weave: pass.
  - mirWork 6,086,425 (`.buk/perf/np-int-confref-fix.json`): -2,348 against 6,088,773 (AWAIT and
    APPFACTS merges); -897,372 (-12.8%) against the base 6,983,797.

## 9. Final-review fix batch

Routed by the coordinator from FINAL-CONFREF r1, FINAL-FACTS r1, FINAL-ANALYSES r1 and
FINAL-POLICY r1.

- FINAL-CONFREF F1: `BorrowRecovery`'s G10B caller-default comment says that slots state
  their backing under CONFREF1 except a transfer from a Take input whose type holds no view,
  so the default stays load-bearing for slots. New corpus fail case
  `fail/relations/confref-exempt-transfer-escape` (probe p7, SEM351) pins it; CONFREF's matrix
  row is corrected ("still load-bearing for exempt transfers").
- FINAL-CONFREF F2: CONFREF's pricing table states the landed class-A migration (a forwarded
  associated `ClaimRelation`) and the failed first hypothesis.
- FINAL-CONFREF F3 (limitation, not fixed): the verifier's conformance invariant
  (`MirContracts.invalidConformanceTarget`) still skips empty slots. The shared carve-out (one
  `RelationDescriptor` helper for P6 and the verifier) was tried: the borrow-matrix sample then
  failed three accepted `From` cases with MIR027 at SemanticGeneric
  (`g10b-sf-from-take-generic-wrapper`, `g10b-sf-from-take-list-u8`,
  `g10r-sf-from-take-string`), because the verifier's and P6's transfer exemptions classify the
  Take input differently. Reverted; the CONFREF1 row states the limitation and
  VERIFIER-CONFORMANCE-EMPTY-SLOT-001 holds the tripwire and the shared classification. The R61
  argument rests on P6 (SEM356) and BKI202, which Production runs.
- Bug stubs from FINAL-CONFREF r1 (pre-existing at the base): SCRATCH-CLAIM-CONTAINER-ESCAPE-001
  (X1, probes c1 and c3), MATCH-TAKE-TRANSFER-PLACEMENT-001 (X2, MIR056), SPAN-INDEX-VIEW-COPY-001
  (X3, HIR054).
- FINAL-FACTS F2: codegen's runtime plan raises `RuntimePlanInvariant` for a broken verified
  frame-closure fact; `RuntimePlan.plan` returns `CodegenFailure` (`CodegenRejected` |
  `CodegenInvariant`), `Abi.planVerifiedForLoaderProfile` carries it, and the hosts map an
  invariant to `CompilerInvariantFailure` (`CompilerFailure.ofCodegen`; the source-free route to
  `ConsumerInvariant`): `internal compiler error: CGN004 ...`, exit 5, instead of the escaping
  `InvalidOperationException` (`CMP001`, exit 2). `Abi.plan`/`planVerified` keep their string
  errors. The s16 outcome (Production CGN004, Paranoid MIR051) is pinned in `ModeParityTests` and
  recorded in the ASYNC-GENERIC-CLOSURE-FRAME-001 stub.
- FINAL-ANALYSES F1: `DenseMap.find` and `DenseMap.toList` deleted (no production reader); the
  two tests read `toSeq` and the indexer. DENSE's matrix row EV-FIX ("`find` kept") is history.
- FINAL-ANALYSES F2: `HirCallSummaryTests."a 4,000-function call chain passes under both
  parameter values"` pins the iterative resolver.
- FINAL-POLICY F1: `test -VerifyShadow` writes the merged records and then fails when the test
  run failed (`testRunFailure` names it); self-test in `Test-VerifyShadowMerge`.
- FINAL-POLICY F3: every `validate` step except `tests` runs with `BUK_VERIFY` and
  `BUK_VERIFY_SHADOW_DIR` cleared (`Invoke-WithoutVerifySetting`, restored afterwards, also on
  failure); `Test-ShadowAssertRouting` checks the dispatch and the restore.
- Evidence on the batch tree (uncapped): focused (HirCallSummary, ModeParity incl. the s16 pin,
  DenseAnalysis, BorrowRelation, Backend, AsyncExecution, SummaryProduction, projection,
  Specialization, MirVerifier, Hostile, architecture, FactProducerGate, PerfParity, CLI,
  SourceFree, NativeOutputParity, InterfaceRequest, ImportFacts, WireClosure) 1,757/1,757 with
  the F3 attempt, then 612/612 (SummaryProduction, MirVerifier, ModeParity, architecture,
  FactProducerGate, Specialization, ProjectionFormat) after its revert; corpus + matrix sample
  Production 4,788/4,788; corpus Paranoid 4,784/4,784; `harness-test` pass.

## 10. Base-versus-candidate comparison and mode parity (evidence helper COMPARE)

Run by the coordinator's read-only helper COMPARE with this record's comparison tool
(`.buk/int-diag/`, copied) in its own throwaway worktrees, on `939ced87` (after the CONFREF and
FIX merges, before the fix batch); raw files in the coordination directory
`F:/Buk/.buk/orchestration/2026-10-10/perf-s3/evidence/`:

- `compare-efbff990-vs-939ced87.md`: full diagnostics, every corpus case and the borrow-matrix
  sample, base `efbff990` against `939ced87`: 58 changed (29 corpus, 29 matrix), every one a
  listed class (README, "Decided diagnostic changes"), 0 unlisted.
- `compare-samesource-basecompiler-vs-headcompiler.md`: the base compiler against the candidate
  compiler on the candidate's sources, for cases added after the base: 8 cases differ, all in
  listed classes and now listed in the README (six VC1-L, one R42, one R60).
- `run-modeparity-full.log`: `ModeParityTests` full entry (Production against Paranoid):
  zero differences over 4,783 corpus cases, bsum, Rift, Weave, the 20 lib packages and the 50k
  program.

The fix batch (`73958477`) changes one outcome class on purpose (s16, FINAL-FACTS F2) and the R61
seam decision may change more, so COMPARE re-runs the candidate side on the final tree.

## 10a. COMPARE on the code-final tree (R71)

COMPARE re-ran the candidate side on `77705cd5` (code final under R70), files in the same
evidence directory:

- `compare-efbff990-vs-77705cd5.md`: base against the final code: 58 changed (29 corpus, 29
  matrix), all listed, the same set as on `939ced87`; corpus 4,717 in both, 1 only before (the
  APPFACTS1 `fail/` case that became a run case), 39 only after.
- `compare-939ced87-vs-77705cd5.md`: 0 existing cases changed (corpus 4,755 in both, matrix
  3,005 in both); 1 new case, `fail/relations/confref-exempt-transfer-escape` (probe p7, SEM351,
  as its header states). R70 moved no diagnostic and no outcome.
- After `77705cd5`, R72 and the `ModeParityTests` case (FINAL-CONFREF r2 N1) change no corpus
  case ([§13](#13-records-and-r72)).

## 11. R61 outcome: the Instantiated seam deleted (R70)

- Shadow run with the current scopes on `73958477` (filter `Category=Corpus|Category=BorrowMatrixSample|FullyQualifiedName~MirVerifierTests|FullyQualifiedName~Hostile|Category=Native`):
  6,209/6,209, **0 programs, 0 records** (`.buk/perf/shadow-scoped.json`). Every check Production
  skips (Instantiated outside its scope, Specialized outside `resolvedSuspending` including the
  residual interface rewrites at specialization, Primitive, CodegenReady, P6 re-derivation)
  agrees with Production's verdict: FINAL-FACTS F3's scoped-versus-full comparison.
- Empty-scope shadow run (both scopes `Set.empty`, uncommitted experiment, reverted), same
  filter: 6,205/6,209, **4 programs, 12 records**, all `SEM349` "suspension" at Specialized (and
  again at Primitive and CodegenReady), all Selectable at SemanticGeneric and resolved Suspending
  at specialization: `fail/memory-safety/await-selectable-suspending-span` (R63 F1),
  `await-selectable-suspending-defer-span`, `-defer-span-on-fail`, `-defer-span-in-scope` (R68).
  No Instantiated record, no matrix record; the four failing rows are exactly these cases.
- Decision (R70, R61's pre-decided step): the Instantiated seam is deleted. Instantiation no
  longer reports a rewritten set (`rewrittenFunctions` and the record-identity preservation that
  served it are deleted), `MirAdmission.instantiateWithWork` runs the Instantiated verifier only
  as a skipped check (Paranoid; Shadow records), and `verifyRewritten` serves the Specialized
  scope alone. `InstantiationScopeTests`, the `InstantiationScope` module and its affinity
  category are deleted. Replacement pins: `AwaitFactTests."Production runs no Instantiated
  verification"` (Production charges no verify-work and the same mir-work checks as Paranoid's
  own); the four Selectable-to-Suspending fail cases stay rejected in every policy; the R20 theory
  now asserts that at a devirtualized await Primitive's loans are a subset of SemanticGeneric's
  (CONFREF1).
- The Specialized scope keeps exactly one named class: functions Selectable at SemanticGeneric
  and resolved Suspending at specialization (R63, R68). Residual interface rewrites stay outside
  it: CONFREF1 makes slot contracts cover concrete members (P6, BKI202; not the MIR verifier's
  conformance invariant, FINAL-CONFREF F3), and the scoped shadow run above found no record.
- Gate after the deletion: final-tree shadow run, same filter: 6,209/6,209, 0 programs, 0 records
  (`.buk/perf/shadow-final.json`); corpus Paranoid 4,784/4,784; focused 2,044/2,044 (AwaitFacts, AwaitCapsule, FactPlan, MirPlans, ModeParity, VerificationPolicy, Query, Ffi, MirAsync, architecture, FactProducerGate, PerfParity, ApplicationFacts, Specialization, SummaryProduction, CLI, SourceFree).
- mirWork: 5,925,947 (-160,478; -15.1% against the base) (`.buk/perf/np-int-final.json`) against 6,086,425 before the deletion
  (`939ced87`; the fix batch moved no MIR work) and the base 6,983,797.
- Decision-log VC1 amended (the text above); `compiler/borrow-solver.md` and
  `status/compiler-architecture.json` follow.

## 12. Linux-path report (R14)

Beyond MEAS (T3.15: `ChildProcess`, `CompilerBuildIdentity`, client `HostLaunch`, run in the
Linux container by MEAS), no merged member changed Linux process, store, link or client code:
REPEAT, HIR, DENSE, PLANS, APPFACTS, FIX: MIR or semantics only. AWAIT: MIR, `Codegen.RuntimePlan`
and `LlvmFunctions` consume the await plan (platform-neutral). POLICY: `CompilationHost` (the work
record's `Verification` and `verify-work`, no process code), `BuildRequest` (`BUK_VERIFY`),
`NativeBuild`/`SingleFlightLru` (Result plumbing), `LlvmModule`/`BackendApi` (per-pass verify
policy): platform-neutral. CONFREF: Base, MIR, projection, the portable Std.Kernel source and the
lock files. INT: the codegen failure type and host mapping, `tools/buk.ps1` (validate environment
clearing). Recommendation: no Linux rerun; the coordinator decides.

## Integration-only work (once, after the last merge)

| Item | Ruling | State |
| --- | --- | --- |
| Map `VerificationPolicy` to HIR's claim-check parameter at the call sites (Production → `PublishedClaims`, Paranoid → `ResolvedComparison`, Shadow → `ResolvedReport` with its differences mapped to POLICY's shadow records) | R11, R30 | done in `81f64c37` ([POLICY merge](#6-policy)) |
| Incremental wire closure has no policy branch | R12 | done (no policy read in `SourceFreeDependencies.fs`) |
| Wire PLANS' `plannedUses` into AWAIT's `MirAsync.plan`; test SemanticGeneric await live sets equal Primitive's (corpus, borrow-matrix sample) | R23, R29 | done (`67c2f376`, test `fef43407`) |
| Compose the `deriveBoundaryLoans` lines (AWAIT strip and `collectBoundaryLoans`, PLANS planned points, DENSE internals) | R32, R41 | done (`67c2f376`) |
| Re-apply DENSE's PointId-table transformation rule to code other members added | R46 | done for AWAIT (`67c2f376`); CONFREF needed none (branched after DENSE) |
| Dead `MirAwait` arm cleanup list | R28, R41, R72 | done ([§13](#13-records-and-r72)): solver arms collapsed to `MirAsync.unstrippedAwait`; the remaining arms are live (R41); the duplicated await detection in `MirFlowVerification` deleted (R72) |
| Shadow run empty (`test -VerifyShadow`: corpus, borrow-matrix sample, MIR verifier, hostile, native) | R5, R7 | done: 6,209/6,209, 0 records on the final code ([§11](#11-r61-outcome-the-instantiated-seam-deleted-r70)) |
| Mode parity Production vs Paranoid; pinned 50-case test | T3.6 | done: full entry zero differences (COMPARE, [§10](#10-base-versus-candidate-comparison-and-mode-parity-evidence-helper-compare)); pinned test in every focused run; candidate side re-run on `77705cd5` ([§10a](#10a-compare-on-the-code-final-tree-r71)) |
| FP1 re-capture of sealed-MIR StructuralFingerprint goldens with `#decided-delta` | R9 | done (`fef43407`) |
| mirWork (numeric policy, Production) against 6,983,797 | T3.5 | done: 5,925,947 (−15.1%, [§11](#11-r61-outcome-the-instantiated-seam-deleted-r70)) |
| T3.14 attribution (Kernel private edit → bsum) | R13, R71 | moved to the post-landing gate (R71): quiet machine, landed commit |
| Linux path report | R14 | done ([§12](#12-linux-path-report-r14)): no rerun recommended |
| §10.4 text amendments (T3.8 key, T3.2 shape, insertion point) | R27, R29, R32 | done (plan §10.4, "Amended" paragraphs) |
| Carried tasks into PERF-IDENTITY-001 | R34, R44, R47, R56 | done (PERF-IDENTITY-001 T4.11 (a)–(f)) |
| PERF-PARALLEL-001 note: `HirCallSummaryOracle` is request-scoped and single-threaded | HIR review r1 F4 | done (PERF-PARALLEL-001 T5.2) |
| APPFACTS1 owner item in the sprint report | R45, R61 | done: ratified by the owner (R61); README "Owner-ratified acceptance changes" |
| Records (spec status, ledgers, architecture, roadmap/CONTEXT, sprint report) | packet §9 | done ([§13](#13-records-and-r72)) |

## 13. Records and R72

- R72 (`933cc417`, code): `MirFlowVerification.verifyFunction` kept a local copy of the await
  walk; R23 makes `MirAsync.containsAwait` the one await detection of MIR. The copy and its
  FactProducerGate allowlist row (`verifyFunction/containsAwait`) are deleted; the async-phase
  check calls `MirAsync.containsAwait` (compiled before `MirFlowVerification`). Behaviour is
  identical. The dead-arm list (R28, R41) is otherwise empty: the borrow solver's `MirAwait`
  arms (`BorrowAccesses`, `BorrowIssue`) are one invariant, `MirAsync.unstrippedAwait`, and the
  arms in `BorrowForms`, `BorrowAffine`, `BorrowRecovery`, relation inference and the
  verifiers are live (relation inference and verification read unstripped bodies, R41).
  The same commit adds FINAL-CONFREF r2 N1: `ModeParityTests.Cases` gains the R69 pin
  `run/relations/confref-collect-forwarded-item-field`, which after R70 discriminates only under
  Paranoid, so the default test run fails if R69 is reverted.
  Evidence after a build (before N1): `MirVerifierTests`, FactProducerGate, `AwaitFactTests`,
  `MirAsyncTests`, `VerificationPolicyTests`, `AsyncExecutionTests` and the corpus `await`
  cases, 637/637 (TRX `.buk/test-results/020bc5ddf500423798327d22962e6964`).
- FINAL-POLICY r2 F5 (`76a670f6`, comments and documentation only): the `MirAdmission` header,
  the `VerifiedCodegenReady` doc, the skipped-check comment, the transition doc in
  `MirAdmission.fsi` and the tests-step paragraph of `development/validation-policy.md` follow
  R70 (Production verifies SemanticGeneric plus the Specialized resolved-Suspending class;
  Instantiated only under Paranoid, recorded under Shadow). The same commit carries FINAL-ANALYSES
  r2 N1 and N2 (comments only): `VerificationShadow.reportHir`'s doc states that Paranoid's HIR088
  admission also returns its contract differences (a `contract:` record when a shadow directory is
  set; the request fails either way), and the header of
  `run/relations/confref-collect-forwarded-item-field` says the path is resolved at SemanticGeneric
  in every policy and again at Instantiated under Paranoid only. It also carries FINAL-FACTS r2
  N1 (comment only): `MirTransforms.specializedPlannedUses` states why its inputs (instantiated
  types, functions before the residual rewrites) agree with the frame check's (the specialized
  body's effective definitions); unifying them is listed in TEMPLATE-SUSPENSION-FACTS-001.
- Evidence after the F5 and ANALYSES comment fixes (build, then `Category=ModeParity`, `VerificationPolicyTests`
  and the corpus `confref` cases): 77/77 (TRX `.buk/test-results/96d0c39e81e74ff48f551eb904301a73`),
  including the R69 row added to `ModeParityTests.Cases`.
- Records: the spec's Status is `landed` (the gate docs slice fills the commit), with R70's
  amendment of T3.5 item 2; the README's remaining cells, the multi-error and owner-ratified
  lists and the carried stubs; the roadmap's Delivery-order row and lane C (nine bug stubs, the
  last FORWARDED-LENDING-DEFAULT-ICE-001: FINAL-CONFREF r2's MIR062 internal error, present at
  the base, fails closed) and CONTEXT's current work (Sprint 3 landed, PERF-IDENTITY-001 next, gate after landing).
  VERIFY-CONSOLIDATE-001 and COMPILE-SCALE-003 item 3 were already marked closed by this sprint;
  the ledgers (`status/compiler-architecture.json`, the `lang.borrow-core` and `std.kernel`
  evidence) were updated with their members.
- R73 (the first full pre-check on `7c81414f` under shadow-assert: 10,784/10,788, TRX
  `.buk/test-results/db6128563d2e4c1db59f79790a166527`; the same 4 fail under Production, TRX
  `2c39b393bedc4a80934492d5a181240b`, so they are code, not mode):
  - Three `SemanticExplanationTests` rows (`execution explanation retains suspension cause and
    source witnesses` retained-backing and NoSuspend, `generic suspension explanations retain
    distinct source locations and dead values do not conflict`). Cause: T3.4 and R63 moved the
    await facts to SemanticGeneric, and `MirAdmission.suspensionConflictsWithWork` (the
    `explain execution` producer) instantiated first, so SemanticGeneric admission rejected these
    sources and the report became a plain rejection instead of "invalid suspension crossing"
    entries. Fix at the owner (explain-only; builds never call it): when SemanticGeneric rejects
    for suspension crossings alone (no borrow or rule violation), the report takes
    SemanticGeneric's crossings and then runs the same transforms (`MirTransforms.instantiate`,
    `prepareSpecialization`) on the source for the crossings specialization finds, as the route
    did before the move; any other rejection stays the outcome. The three rows are the regression
    (failing before, passing after). `bukc explain execution --json` on the three test programs is
    byte-identical to the compiler at `767e2083` (before the AWAIT merge, experiment worktree).
  - `StructuralFingerprintTests."sealed phase fingerprints preserve complete canonical roots
    across repeated fresh and concurrent reads"`: its 5 sealed-phase goldens are the one golden
    set FP1's single re-capture (`fef43407`) missed. A throwaway probe (experiment worktree,
    reverted) computed the program's SealedShape-normalized fingerprints at all 5 phases at
    `efbff990` and at `7c81414f`: equal at every phase, and the head's raw hashes equal the
    failing actuals. The goldens are re-captured (#decided-delta: T3.4's `AwaitPlan`, APPFACTS1's
    `ApplicationLocals`), and `SealedShapeParityTests."sealed phase fingerprint goldens differ
    from the sprint base only by the decided shape changes"` pins the base's normalized values
    (`SealedShape.fingerprint` now also reads a `VerifiedCodegenReady`).
  - Evidence: StructuralFingerprint, SealedShapeParity, SemanticExplanation, ApplicationLocals,
    PerfParity, AwaitFacts, ModeParity, MirVerifierTests, `Slice=architecture`: 1,286/1,286 (TRX
    `.buk/test-results/304017d9c83d452fb3d09f33bf145a2a`).
- T3.14 (R71): not run here; four final reviewers and an evidence run share the machine. Its
  attribution belongs to the post-landing gate.
