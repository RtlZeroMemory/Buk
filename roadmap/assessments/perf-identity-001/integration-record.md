# PERF-IDENTITY-001 integration record

Integration branch `slice/perf-identity-001` (worktree `perf-identity-001`), base
`origin/main` `68061041`, for Sprint 4 of the
[compiler performance plan](../../compiler-performance-plan.md)
([spec](../../slices/PERF-IDENTITY-001.md)). Members are merged `--no-ff` in the
order the coordinator names, each at its named head, per
[orchestration](../../../development/orchestration.md) §2 phase 3. This record
holds every merge, conflict decision and post-merge selection, and the
integration-only work done once on the combined tree; member evidence lives in
the member matrices (`members/<member>.md`, merged with each member).

## 0. Base

- Base `68061041` (Sprint 3 landed at `2f25b663`; `0a4c7df8`/`68061041` add only
  its gate records, GT3). The first Release build ran after the first merge
  (AUDIT changes one `Buk.Compiler` file and tests), so the base build and the
  first merge build are one build: 0 warnings, 0 errors, 119.4 s
  (`DOTNET_PROCESSOR_COUNT=2`, `MSBUILDDISABLENODEREUSE=1`); `grants` passed after
  one grant pass (20 lib packages prepared).

## Members

| Phase | Member | Branch | Tasks |
| --- | --- | --- | --- |
| 1 | AUDIT | `slice/perf-identity-001-audit` | T4.1 (a) leak audit, (b) incremental parity comparator |
| 1 | SYNTAX | `slice/perf-identity-001-syntax` | T4.2, T4.3 (ID1) |
| 1 | DIAG | `slice/perf-identity-001-diag` | T4.4 (DS1), T4.11(f), T4.11(g) |
| 1 | MIRID | `slice/perf-identity-001-mirid` | T4.5 function-local numbering, per-function work capture |
| 1 | SYMBOLS | `slice/perf-identity-001-symbols` | T4.5 `MirFunction` stable key; T4.6 |
| 1 | SCC | `slice/perf-identity-001-scc` | T4.11(a) |
| 1 | PATH | `slice/perf-identity-001-path` | T4.11(d), T4.11(c) |
| 1 | FRONT | `slice/perf-identity-001-front` | T4.7 phase 1 (a), (b) |
| 1 | DRIVER | `slice/perf-identity-001-driver` | T4.7 item 6, T4.10 |
| 2 | FRONT2 | `slice/perf-identity-001-front2` | T4.7 (c), (d); T4.9 |
| 2 | MIRQ | `slice/perf-identity-001-mirq` | T4.8, T4.11(b), T4.11(e) |

## Merges

| # | Member | Member head (tree) | Merge commit | Conflicts | Post-merge selections |
| --- | --- | --- | --- | --- | --- |
| 1 | AUDIT (T4.1) | `e8a3c591` (tree `86326434`) | `f2421089` | none (first merge); R31 affinity rows in the record commit | 767/767 and 1/1, see [AUDIT](#1-audit) |
| 2 | SCC (T4.11(a)) | `2e8ed996` (tree `eb521b0f`) | `276f24b4` | none textual (`test-affinity.json`, `Buk.Tests.fsproj` auto-merged) | corpus + sample 4,788/4,788; focused 1,127/1,127; mirWork 5,344,379, see [SCC](#2-scc) |
| 3 | DRIVER (T4.7 item 6, T4.10 `measured-short`, R24, DK1, QC1) | `624e11ec` (tree `90da7af1`) | `51b43eae` | none textual; R29 interaction fixed in `f5ffc138` | corpus 4,784/4,784; focused 1,176/1,176; Scale 1/1; `harness-test -WithCompiler` pass; mirWork 5,344,379, see [DRIVER](#3-driver) |
| 4 | PATH (T4.11(d), T4.11(c)) | `89a02ce1` (tree `e17a0a61`) | `32552e9f` | `test-affinity.json`, `Buk.Tests.fsproj` (union) | corpus + sample 4,788/4,788; focused 1,111/1,111, see [PATH](#4-path) |
| 5 | SYNTAX (T4.2, T4.3 ID1, C3/C4/C5, ID1b) | `b0b80655` (tree `a15252cc`) | `38f3bdce` | `CompilerSession.fs` (R25: Parse moves into `DriverParse.parsePackage`), `QueryTests.fs` (parse-key assertion) | corpus 4,788/4,788; focused 1,035/1,302 with 267 decided golden rows; Scale 1/1, see [SYNTAX](#5-syntax) |
| 6 | DIAG (T4.4 DS1, T4.11(f), T4.11(g)) | `529caafa` (tree `65e11fde`) | `85a516d7` | none textual; R42 test interaction `0b0ff9fc`; NR1 debt move `2cfd83f6` (R87) | corpus + sample 4,794/4,794; focused 781/996 = decided rows only; `harness-test` pass after `2cfd83f6`, see [DIAG](#6-diag) |
| 7 | MIRID (T4.5 numbering, work capture) | `b5589458` (tree `79daaef6`) | `66963cc6` | `CompilationDriver.fs`, `CompilerSession.fs`, `PackageCompilation.fs`, `SourceFreeCompilation.fs` (R52 onto DRIVER's driver), `MirVerification.fs` (R53), `Buk.Mir.fsproj`, `compiler-architecture.json` (union), `QueryTests.fs` | corpus + sample + Native 5,862/5,935; focused 752/976; 10 undecided failures open, see [MIRID](#7-mirid) |
| 10 | MIRQ (T4.8, T4.11(b), priced carries) | `6cc360ef` (tree `e604d574`) | `a4257ffd` | none; phase-1 records retained | combined READY union 7,740/7,740, see [MIRQ](#12-mirq-phase-2-merge) |

## 1. AUDIT

- Merge `f2421089` = `68061041` + `e8a3c591`; no conflicts. The merge tree equals
  AUDIT's head tree (`86326434`).
- R31: this record's commit adds `Category=IncrementalParity` to the src rules of
  `Buk.Semantics`, `Buk.Mir`, `Buk.Codegen`, `Buk.Backend.Llvm` and `Buk.Compiler`
  in `development/test-affinity.json` (the 50k pin `Category=IncrementalParityScale`
  stays out of the src rules).
- Build and `grants`: see [Base](#0-base).
- AUDIT's READY selection on the combined tree, one run (heavy slot, R70):
  `Category=IncrementalParity|Slice=architecture|Category=PerfParity|FullyQualifiedName~ImportFactsTests|FullyQualifiedName~LibraryArtifactCacheTests|FullyQualifiedName~LibraryCompilationMemoTests|FullyQualifiedName~LinkReceiptTests|FullyQualifiedName~EarlyCutoffTests`
  767/767 passed, 0 skipped (TRX `.buk/test-results/0fae19067553455f98d4294ff908ad35`,
  3 min 22 s); 28 of the rows are `IncrementalParityTests` (AUDIT's 28/28).
- `Category=IncrementalParityScale` (50k pin) 1/1 passed (TRX
  `.buk/test-results/e3c3f659c08a412cbdb24159e1462010`, 1 min 34 s, heavy slot).

## 2. SCC

- Merge `276f24b4` = `98a8eb85` + `2e8ed996` (SCC CLEARED at r2, tree `eb521b0f`);
  no textual conflicts (`test-affinity.json`, `Buk.Tests.fsproj` auto-merged). No
  seam with AUDIT. R28: SCC did not apply the multi-start walk to
  `MirRelationInference.survives` (its matrix A.4), so there is nothing to
  deduplicate when PATH merges. SCC's F.6 (row-granular reads) is
  `integration-only(MIRQ)`.
- Build passed (0 warnings, 0 errors, 153.9 s); `grants` passed (compiler changed).
- `Category=Corpus|Category=BorrowMatrixSample` 4,788/4,788 passed (TRX
  `.buk/test-results/7bb2f6356088442f8d5d545d0b134ec4`, 7 min 16 s, heavy slot).
- `FullyQualifiedName~ContractSchedule|~SummaryProduction|~BorrowRelation|~MirVerifier|~FactProducerGate|Category=PerfParity|Slice=architecture|Category=IncrementalParity`
  1,127/1,127 passed (TRX `.buk/test-results/360c04e6892f40e2b14c1262ad2cfbd5`,
  3 min 22 s, heavy slot); includes `t4-11a` and `IncrementalParity` 28/28.
- `numeric-policy -Strict` (Production): 39 sources, 0 violations, compliant;
  mirWork **5,344,379** (base 5,925,947; SCC's READY value reproduced on the
  combined tree; `.buk/perf/np-int-scc.json`).

## 3. DRIVER

- Merge `51b43eae` = `dd0acd72` + `624e11ec`; no textual conflicts. AUDIT's R29
  entry (`NativeBuild.buildRootMeasured` returns the request executor on every
  outcome once the work exists) auto-merged intact beside DRIVER's one driver.
- Interaction (build break, fixed in `f5ffc138`): DRIVER's
  `CompilationDriverTests.DriverFixture.build` matched `CompilerFailure` on
  `buildWithSessionMeasured`, which now fails with `CompilerFailure * QueryExecutor
  option` (R29); the fixture maps the error to its failure (`Result.mapError fst`),
  the executor not being under test there. Both intents kept.
- Build passed (0 warnings, 0 errors); `grants` passed.
- `Category=Corpus` 4,784/4,784 (TRX `.buk/test-results/f2e3a445783949a1a628987a1ed4abe4`, heavy slot).
- `Category=Driver` + `QueryTests`, `CompilerCliTests`, `LibraryArtifactCacheTests`,
  `ImportFactsTests`, `LibraryCompilationMemoTests`, `ImportAdmissionTests`,
  `LinkReceiptTests`, `NativeOutputParityTests`, `CapsuleDispatchTests`,
  `SemanticExplanationTests`, `CompileHostTests`, `ClientHostEndToEndTests`,
  `PreparedStdTests`, `EarlyCutoffTests`, `VerificationPolicyTests`,
  `NumericPolicyTests`, `Slice=architecture`, `Category=PerfParity`,
  `Category=IncrementalParity`: 1,176/1,176 (TRX
  `.buk/test-results/10385fae0a4c42029a9ccaa6e1f8978c`, 3 min 48 s, heavy slot).
- `Category=IncrementalParityScale` 1/1 (TRX `.buk/test-results/5815cea3d2154551ab1f9dba13391d9c`).
- `harness-test -WithCompiler` passed (R22 span readers; harness-state,
  architecture self-test 50 cases, harness self-test).
- `numeric-policy -Strict`: 0 violations; mirWork 5,344,379 (unchanged by DRIVER;
  `.buk/perf/np-int-driver.json`).
- Integration-only rows carried from DRIVER's matrix: C4 (R49 `ImportLayer` →
  FRONT's `LayerTable`), C5 (R52 `DriverWork` ↔ MIRID's `MirWork`), R1F1 (rerun the
  R75 two-package parse regression after SYNTAX). Decision rows QC1 and DK1 are
  added in the once-on-the-combined-tree records step.

## 4. PATH

- Merge `32552e9f` = `5d6f9f25` + `89a02ce1`; conflicts only in
  `development/test-affinity.json` and `tests/Buk.Tests/Buk.Tests.fsproj`, resolved
  as the union (SCC's `ContractScheduleTests` beside PATH's `PathologyParityTests`;
  PATH's `PathologyAnalysisTests` rule). `compiler/borrow-solver.md` auto-merged.
  R28: SCC did not copy the multi-start walk, so nothing is deduplicated. R48 is
  reconciled when FRONT merges.
- Build passed (0 warnings, 0 errors, 114.8 s); `grants` passed.
- `Category=Corpus|Category=BorrowMatrixSample` 4,788/4,788 (TRX
  `.buk/test-results/cb972a931ef544e98866057ee2f6f6f5`, heavy slot).
- `Category=PathologyAnalysis|~PathologyParity|~BorrowRelation|~MirVerifier|~Recovery|~Forwarding|~FactProducerGate|Category=PerfParity|Slice=architecture|Category=IncrementalParity`
  1,111/1,111 (TRX `.buk/test-results/e23af48e30f84da48f448aec201f0b64`, heavy
  slot; includes `t4-11d`, `t4-11a`).

## 5. SYNTAX

- Merge `38f3bdce` = `cdb0c1ce` + `b0b80655`. Conflicts and resolutions:
  - `src/Buk.Compiler/CompilerSession.fs` (R25): DRIVER's side kept
    (`Parse()` = `driver.Parse()`); SYNTAX's `Parse()` body moved into DRIVER's
    `DriverParse.parsePackage` in `CompilationDriver.fs`: member key
    `ParseFile:{len}:{RelativePath}:{content hash}:{Parser.identity}`, compute
    `Parser.parseFile` counted under `files-parsed`, fingerprint = hash of the key,
    then `Parser.rebase member'` on retrieval; the package query (session route,
    syntax capacity) fingerprints with `Parser.packageFingerprint sources`. The
    R75 file id leaves the key: the file-relative product takes its member's file id
    and base only in `Parser.rebase`, so two packages sharing a member share the
    product and keep their own identities (R75's regression passes, below). SYNTAX's
    `ModuleHeader` change has no target (DRIVER deleted that query).
  - `tests/Buk.Tests/QueryTests.fs`: DRIVER's DK1 phase assertions kept; the member
    parse key assertion takes SYNTAX's `ParseFile:12:src/main.buk:` prefix.
  - Same prefix in `CompilationDriverTests` (`a build parses its root once`).
- Build passed (0 warnings, 0 errors, 100.5 s); `grants` passed.
- `Category=Corpus` 4,788/4,788 (TRX `.buk/test-results/32ba02b5942f4cb9be5e1fcd29615d01`).
- `SourceParseTests|GeneratedNameTests|ClosureContextTests|EarlyCutoffTests|ProjectionHostileTests|ProjectionConcurrencyTests|AsyncExecutionTests|Category=Projection|Slice=projection|Slice=architecture|Category=PerfParity|Category=IncrementalParity|CompilationDriverTests`:
  1,302 run, 1,035 passed, 267 failed (TRX
  `.buk/test-results/775aebfd51d94d39aa0fc15ed6b3e014`). The failed set (recomputed
  by name from both TRX files) is SYNTAX's E7/r2 set of 266 decided golden rows
  (SYNTAX TRX `23b524dc`: 266 common, 0 SYNTAX-only) plus one interaction row:
  `ContractScheduleParityTests.pinned borrow cases admit the parent's contracts`
  (SCC's `t4-11a`). Its digest orders and labels bodies by HIR name, and ID1's
  display names (R58: `closure_at_<offset>` → `closure_<n>`, `defer_<n>`) are in that
  name column: a head capture (`BUK_PERF_PARITY_CAPTURE=1`, not committed) changes
  33 of 100 rows, every one a case with a closure or a `defer`; no row without one
  changes. Decided (ID1), re-captured once at the FP1 step (R8).
  `CompilationDriverTests` (incl. the R75 two-package parse regression) and
  `EarlyCutoffTests` (R78(5)) pass.
- `Category=IncrementalParityScale` 1/1 (TRX `.buk/test-results/7b0de35279924376b922944fb4872d39`).
- Integration-only rows carried: R86 (SEM420 → `CompilerInvariantFailure`, after
  FRONT), R71 (C4 spelling into `FunctionKeys.generativeDomainPaths` at SYMBOLS),
  R38/R55 (ID1 branch into `FunctionKeys.declaration` at SYMBOLS), R81 F2 (one
  rollback mechanism: FRONT's discard supersedes SYNTAX's `SyntheticTypes` truncation).

## 6. DIAG

- Merge `85a516d7` = `1d037a2e` + `529caafa`; no textual conflicts (DIAG's
  `SemanticOperations` label edit, R68, auto-merged beside DRIVER).
- Interactions fixed:
  - R42 (DIAG x PATH, build break, `0b0ff9fc`): PATH's transient-memo model test
    built `BorrowRecoveryProblem` records without DIAG's new `Order` field; the
    cells now come from `RecoveryProblem.create MirDiagnosticOrder.unmapped`, as
    DIAG's own tests do. The memo writes only `RecoveryProblem.set` (an invariant
    problem, no point or rule), so DS1's minimum is unaffected by its replay; the
    equivalence test `PathologyAnalysisTests` passes on the combined tree (below).
  - NR1 (DRIVER x DIAG, `2cfd83f6`, ruling R87(1)): DRIVER moved one `%A` (the
    projection error rendering) from `PackageCompilation.fs`/`SourceFreeCompilation.fs`
    into `CompilationDriver.fs`; DIAG's gate refused the new site and the stale
    counts. The debt count moves with the code: `CompilationDriver.fs` 1,
    `PackageCompilation.fs` 6 → 5, the `SourceFreeCompilation.fs` row removed
    (net −1, never extended).
- Build passed (0 warnings, 0 errors); `grants` passed.
- `Category=Corpus|Category=BorrowMatrixSample` 4,794/4,794 (TRX
  `.buk/test-results/0f5f1769813d4dd79ee3d999a33a793e`; DIAG's DS1 corpus
  expectations included).
- `DiagnosticSelectionTests|ReflectionTextTests|MirBorrowTests|BorrowRelationTests|RequestInputTests|SemanticExplanationTests|PathologyAnalysisTests|FactProducerGate|Category=PerfParity|Slice=architecture|Category=IncrementalParity`:
  996 run, 781 passed, 215 failed (TRX `.buk/test-results/46ce3c2c10cd414ab73c87bc4c90c3f9`):
  213 are SYNTAX's decided golden rows (name-diff against the SYNTAX merge run:
  every one in it) and 2 are DS1 golden rows: `DenseParityTests.pinned borrow cases
  decide and charge as at the parent commit` (`t3-7`) and `PathologyParityTests.borrow
  walk cases decide and charge as at the parent commit` (`t4-11d`).
- DS1 golden rows, classified by bisection (uncommitted instrumentation of
  `DenseParity.caseHash` dumping the hashed text; detached worktree
  `perf-s4-int-exp`): four cases differ from the pre-DIAG tree `1d037a2e`:
  `fail/borrow-fix-g10b2b/g10b2b-readline-scratch-outer-reader-escapes.buk`,
  `fail/memory-safety/carried-loan-look-list-element-stored.buk`,
  `fail/relations/g2a-rr10c-returned-closure-through-local.buk` (SemanticGeneric
  conflict-list witness: same error point, another loan/issue point; admission text
  unchanged) and `fail/memory-safety/g10-rr11-scratch-escape-take-capture.buk`
  (SEM351, same ID and position, the witness message DIAG's matrix lists). DIAG's
  head `529caafa` alone produces exactly the combined tree's text for all four;
  reverting PATH's union walk, its transient memo, or both on DIAG + PATH leaves
  them unchanged. So they are DIAG's decided DS1 witness changes, not a PATH
  interaction (R87(2) lapses). `t3-7` and `t4-11d` are recomposed once at the FP1
  step (R8). Evidence gap recorded: DIAG's READY claimed `PerfParity` green, but
  `t3-7` fails on DIAG's branch (its retained TRX files hold no `DenseParityTests`
  run).
- `harness-test` (NR1 gate and self-tests) failed on the NR1 count before
  `2cfd83f6`; rerun after it with the next merge's evidence.

## 7. MIRID

- Merge `66963cc6` = `1a37b127` + `b5589458`. Conflicts and resolutions:
  - R52 onto DRIVER's one driver: DRIVER's side of the four compiler files kept;
    `DriverWork` becomes `{ Inference: unit -> unit; Mir: MirWork }` (one MIR work
    capability per request, built once: `DriverWork.ofCompilation` =
    `MirWork.ofExecutor work.Queries work.Cancellation checkMirWork checkVerifyWork`;
    the session builds `mirWork` the same way from its executor and passes it in its
    `DriverInputs` and to its library `lowerWithWork`); every transition call passes
    `inputs.Work.Mir` (MIRID's `...WithWork` signatures). MIRID's old-driver
    constructions in `PackageCompilation`/`SourceFreeCompilation` had no target (DRIVER
    deleted those routes).
  - R53 `MirVerification.verifyScopedWithStructures`: DIAG's `(function', result)`
    pairs keep MIRID's `functionSegment` capture around `verifyFunction`.
  - `Buk.Mir.fsproj`, `status/compiler-architecture.json`: union (`MirDiagnosticOrder.fs`,
    then `MirLocals.fs`, both after `MirModel.fs`).
  - `QueryTests.fs`: DRIVER's cancelled-reuse-facts test kept (MIRID's version built the
    deleted MIR-only driver).
- Build passed (0 warnings, 0 errors, 91.6 s); `grants` passed.
- `Category=Corpus|Category=BorrowMatrixSample|Category=Native`: 5,935 run, 5,862
  passed, 73 failed (TRX `.buk/test-results/18b4ab9f137842a6ba6084da8015595c`): 72 are
  SYNTAX's decided rows (name-diff: all in SYNTAX's 266) and 1 is open:
  `BorrowRelationNativeTests.generic interface specialization applies exclusive
  ItemRelation` (a pinned per-case hash list over `run/interpolation/public-radix-128-panics`
  differs at its first entry).
- Focused `Category=MirWork|Category=MirIdentity|MirLocalNumberingTests|MirRenumberingParityTests|MirVerifierTests|QueryTests|VerificationPolicyTests|FactProducerGate|Category=PerfParity|Slice=architecture|Category=IncrementalParity`:
  976 run, 752 passed, 224 failed (TRX `.buk/test-results/233fd33f8cbb40e09c2a219262563580`):
  215 are the decided rows already classified at DIAG (213 SYNTAX + `t3-7` + `t4-11d`),
  9 are open: `MirLocalNumberingTests.the boundary-loan program rejects a template local
  the application does not map` (no exception thrown), `MirRenumberingParityTests.sealed
  MIR parity rows differ from the parent only by function-local renumbering` (rank forms
  differ, for example `t1-4/run/borrow-cleanup/published-generic`), and seven
  `MirVerifierTests.callable coercion retypes need an admitting contract in HIR and MIR`
  rows (for example `call`: reported `MIR031 invalid interface call signature`, expected
  `MIR003`).
- `harness-test` passed (NR1 gate with the R87 count); `numeric-policy -Strict` 0
  violations, mirWork 5,344,379.
- Open: the 10 rows above are not yet classified (candidates: MIRID x SYNTAX ID1
  names in rank forms; MIRID x DIAG first-problem selection in the verifier tests);
  INT generation 2 classifies or fixes them before SYMBOLS.
- `roadmap/slices/ASYNC-GENERIC-CLOSURE-FRAME-001.md`: MIRID's CGN004 reproduction added
  as a second reproduction (fails at `68061041`).

### 7a. Classification of the 10 open rows (ruling R88)

Bisected on the member heads (a detached `perf-s4-int-exp` worktree, removed after use).

- `BorrowRelationNativeTests.generic interface specialization applies exclusive
  ItemRelation`: fails identically on DIAG `529caafa` alone (its built test assembly, filter
  run): `explain-borrow`'s `expansion =` line prints `RelationAtom.render` text
  (`exclusive|...`) instead of F#'s `ExclusiveBorrow(...)` layout. This is DIAG's listed r1 F4
  explain/facts output change (DIAG never ran `Category=Native`). The handoff's "hash list"
  description was wrong; the message is `Not found: "ExclusiveBorrow"`. **Decided**:
  assertion now reads `ItemRelation = .ExclusiveLend; expansion = exclusive|` (`75e32463`).
- `MirLocalNumberingTests.the boundary-loan program rejects a template local the application
  does not map`: **interaction (test only)**. DIAG added `pointOrder` as the last parameter of
  `BorrowModel.boundaryLoanProgram`; MIRID's test passed one argument fewer, so
  `program forged |> ignore` built a partial application and never threw. The test passes
  `MirDiagnosticOrder.pointOrder body` and types `program`'s result `BoundaryLoanProgram`, so an
  arity drift cannot compile again (`75e32463`; passes on the combined tree).
- `MirRenumberingParityTests`: rank-form text dumps (uncommitted instrumentation) of MIRID
  `b5589458` alone and the combined tree: 200 rows differ. 193 are exactly SYNTAX's ID1 sets
  (`t3-2` 67 = DeferPlanParity, `t3-3` 71 = ReclaimPlanParity, `t1-6` 44 =
  SpecializationResidual, `t1-4` 11 = PrimitiveParity; per-golden case sets equal SYNTAX's
  failing rows, `.buk/int/rankcmp.py`). 7 are `t3-7` rows: DIAG alone, with DenseParity's
  stop-at-first-mismatch loop removed, moves exactly these 7 cases against the base golden,
  and their conflict lists and admission text equal the combined tree's
  (`g10b2b-readline-scratch-outer-reader-escapes`, `g4b2b2-mustdrop-for-take-view-after-next`
  [SEM202 "moved" to "changed", in DIAG's list], `g4b2b5-fresh-span-aggregate-source-live`,
  `g4b2b5-whole-alias-union-holder`, `rr20-take-self-caller-backing-rejected`,
  `callback-stored-view-source-write`, `g2c-capture-view-store-owner-conflict`: SemanticGeneric
  conflict lists in DS1 point order). **Decided** ID1 + DS1; recomposed at FP1.
  Correction to §6: the DS1 set of `t3-7` is 7 cases, not 1 (the earlier dump stopped at
  DenseParity's first mismatch); `t4-11d` keeps its 3.
- Seven `MirVerifierTests.callable coercion retypes need an admitting contract in HIR and MIR`
  rows: fail identically on DIAG alone (`MIR031`). The shared prefix declared the generic
  `Through` (the bounded shape's site) before `Main`; under the forged contract both functions
  fail (invariant class) and DS1 reports the first failing function in source order. Not a
  weakened check (the program stays rejected). Per R88 the expectations are kept and `Through`
  is declared only for the bounded shape, so each row reports its own rule (`4a9e2d84`).

## 8. SYMBOLS

- Merge `4de6dd66` = `75e32463` + `dc22d17a`. Conflicts and resolutions:
  - `CompilerSession.fs`: SYMBOLS' `ProjectPublic` (one projection pipeline for the interface
    and its symbol table) carries DRIVER's `driver.Hir LibraryShape` and MIRID's `mirWork`.
  - `MirLowering.fs`: applications keep MIRID's per-application local numbering
    (`applicationLocalIds`) and are completed by SYMBOLS' instance key over the program's type
    catalog; SYMBOLS' lowering-time snapshot allocation and its `Context = localContext` line
    are gone (no MIR local allocation remains there).
  - `MirMaterialization.fs` (auto-merged, did not compile): discovered applications number
    their own locals (MIRID) and take the materialization catalog again for their instance key
    (SYMBOLS); `intern` passes it.
  - `ProjectionSourceIndex.fs` + `FunctionKeys.fs` (R38/R55/R71, one owner of key spelling):
    SYNTAX's ID1 branch (`GeneratedFunctions` origins, `StableKey.generated` steps) and its
    generative-domain rule (allocating declaration + site order, `GenerativeSites`) move into
    `FunctionKeys.ownerPath`/`generatedPath`/`generativeDomainPaths`; SYMBOLS' application-order
    domain rule and its `GenerativeDomains` table (deleted by SYNTAX) are gone; the resolvers'
    conformance key is computed on demand (`Result` option) with the caller's `Invariant`
    error. Projection keeps no copy. HIR keys: `localKeys` keys closures and defers by ID1, and
    `programTypeKeys` keys closure environments (`<closure key>/environment`) and generative
    domains below their origins, nominal types as before.
  - `NativeOutputParityTests.fs`: chains `t4-5-over-t1-11` and `t4-6-over-t1-11` (each captured
    over the parent alone; keys both move are recomposed at FP1).
  - `GeneratedNameTests.fs`: SYNTAX's R59 key-length test calls `FunctionKeys.applicationKey`
    (SYMBOLS moved `Projection.genericFunctionApplicationKey`).
- Seams (`4a9e2d84`): R32 (DS1 ties by `MirFunction.StableKey` text; test "functions with one
  origin order by stable key, not by list order"); R85 (test "user functions named like former
  closure and defer keys build beside them"; the module-insertion test gains a capturing
  closure, a defer and a `RuntimeHost.Run` generative application in the observed module `Zed`
  and a defer in the inserted function, and checks the closure and defer keys
  `app/App.Zed/function/Zed/closure/0`, `.../Deferred/defer/0`).
- Build passed; `grants` passed. Focused first run: 67 run, 66 passed; the insertion test
  needed explicit `RuntimeHost.Run[_,i32,i32]` (SEM083 inference of `E` in a `let`), then
  passed.
- `Category=Corpus|Category=BorrowMatrixSample|Category=Native`: 5,939 run, 5,863 passed,
  76 failed (TRX `.buk/test-results/8d34f828bc6d4f819b96148e8a989617`): 72 are SYNTAX's decided
  rows (as at MIRID), the MIRID-time open row passes, and 4 are new
  `NativeOutputParityTests` corpus rows (`generics/argument-snapshot-concrete-later-change`,
  `modules-three`, `panic-exit-code`, `typed-failure-catch`): exactly the cases whose keys both
  `t4-5-over-t1-11` (T4.5 LLVM local names) and `t4-6-over-t1-11` (CS-NATIVE2 symbols) move;
  each overlay was captured over the parent alone, so the chained value is neither. Decided
  (T4.5 x CS-NATIVE2), recomposed at FP1 (the other overlap cases already fail as SYNTAX rows).
- Focused (`NativeSymbolTests|FunctionKeyParity|PlanEquality|NativeGenericTests|Link|DiagnosticSelectionTests|Category=PerfParity|Slice=architecture|Category=IncrementalParity|MirVerifierTests|MirLocalNumbering|Category=MirIdentity|GeneratedNameTests|ProjectionConcurrency|ImportFactsTests|FactProducerGate`):
  1,643 run, 1,197 passed, 446 failed (TRX `.buk/test-results/78eda7bf56884208bbcd2a5808b496a0`).
  Every failing name is in SYMBOLS' 392 by-design FP1 rows (member TRX
  `f639b2d27b0d451b8d4abac2cf65493c`) or SYNTAX's 266 ID1 rows, except 8 already classified:
  `t4-11a` (§5), `t3-7`, `t4-11d` (§6, §7a), `MirRenumberingParity` (§7a) and the 4
  NativeOutputParity overlap rows above. All seven callable-coercion verifier rows, the
  boundary-loan test, `Slice=architecture`, `Category=IncrementalParity` and the new tests pass.
- `Category=IncrementalParityScale|WireClosureParity`: 34 run, 7 passed, 27 failed (TRX
  `.buk/test-results/cdfa2e27ffcd4c53bd5b9c4acd643482`): the 27 are SYNTAX's decided
  WireClosure rows; Scale passes.

## 9. FRONT

- Merge `714ff0b1` = `26e33c80` + `dc90a858`. Conflicts and resolutions:
  - R81 (one rollback mechanism): SYNTAX's ID1 origin stores (`GeneratedFunctions`,
    `GeneratedEnvironments`, `GenerativeSites`) become `LayerList`s in the binding's
    `LayerScope`; SYNTAX's `inferFailureMembers` truncation is deleted (FRONT's speculative
    frame discards every layered store).
  - FRONT's `GenerativeDomainOrigins` map is dropped: it fed the base's `GenerativeDomains`
    module table, which SYNTAX replaced by `GenerativeSites`; FRONT's owned `domain` claim stays.
  - `DeclarationCompletion`: FRONT's `Layers.Close()` before SYNTAX's environment-origin triple.
  - R48: PATH's per-interface rule buckets are a `LayerMap` of `LayerList`s in the rules' scope
    (`TypeNormalization.RulesByInterface`, `RuleScope`), so a discarded frame leaves no bucket
    entry and buckets keep registration order.
  - `status/compiler-architecture.json`: `BinderNodes.fs`, `Binding.fs`, `FunctionKeys.fs`.
- Seams (`bdd64802`):
  - R86: a generated function or closure environment without its own origin is a binder result
    of category `Invariant` (`BND004`, `BindingModel.invariantDiagnostic`); the one driver route
    (session and source-free, after DRIVER) classifies a failed binding holding one as
    `CompilerInvariantFailure` (`DriverBindFailure.classify`); SEM420 is removed (code,
    `compiler/projection-interface.md`, `HirModel` comment); test "a closure without a generated
    origin is a compiler invariant failure" forces the missing-origin path.
  - R84: `SemanticContext.reserveLocalsThrough` deleted; `QueryTests` advances the frontier
    through `SemanticContext.addLocal`.
  - R83: DIAG's R34 pin ("instantiation growth is reported at one site whatever body enters
    the cycle") has no bare-`fails` requester, so it encodes no rounds-first order: unchanged.
  - Three `BinderNodeTests` environment counts filtered by the former `Closure` name prefix;
    with ID1 names (`closure_<n>_environment`) they select environments by origin
    (`Modules.ClosureEnvironments`).
  - `members/front.md`: F-i1 cell count, F-p1 repeated clause.
  - R47 (R89): satisfied by construction, no change: FRONT spells generated functions,
    environments and domains as body-local owned entries (`owned/<role>/<ordinal>`,
    `BinderNodes.spellEntries`) that never cross a product boundary; the cross-product identity
    is ID1's `FunctionKeys` key.
  - R49/DRIVER C4 (R89): `CompilationDriver.ImportLayer()` feeding the `LayerTable` bottom layer
    is carried to FRONT2.
- Build passed; `grants` passed.
- `Category=Corpus|Category=BorrowMatrixSample|Category=Native`: 5,964 run, 5,888 passed,
  76 failed (TRX `.buk/test-results/5b2175911b5d4017917d33c6656a83c5`): exactly the 76 of the
  SYMBOLS run (72 SYNTAX ID1 + 4 NativeOutputParity T4.5 x CS-NATIVE2 rows).
- Focused (`Category=BinderNodes|Slice=semantics|Category=Projection|Slice=projection|CompileHostTests|Slice=architecture|Category=PerfParity|Category=IncrementalParity|Category=IncrementalParityScale|PathologyAnalysisTests|QueryTests|NativeSymbolTests|DiagnosticSelectionTests|MirVerifierTests|MirLocalNumbering|WireClosureParity|FactProducerGate|FunctionKeyParity`):
  2,867 run, 2,394 passed, 473 failed (TRX `.buk/test-results/982a66206b8e41f5b46e34526c8911eb`);
  every failing name is in SYMBOLS' FP1 set, SYNTAX's ID1 set or the classified rows of §7a/§8.
  BinderNodes (incl. the corpus-wide re-commit oracle), semantics, projection, CompileHost,
  `PathologyAnalysisTests` (R42 memo rerun), IncrementalParity and Scale pass.
- `numeric-policy -Strict`: 0 violations, mirWork 5,344,379 (unchanged since SCC);
  `harness-test` passed.

## Phase-1 failure ledger (resolved by the FP1 re-capture, §10)

| Set | Rows | Tests |
| --- | --- | --- |
| SYNTAX ID1/ID1b/C5 | 266 | DeferPlan, ReclaimPlan, SpecializationResidual, Primitive, ImportFacts T2.1, WireClosure T3.13, NativeOutput T1.11, SealedShape, InterfaceRequest T1.7 |
| SYMBOLS CS-NATIVE2 + stable keys (MIR fingerprints) | 392 (overlapping SYNTAX's) | DeferPlan, ReclaimPlan, SpecializationResidual, Primitive, Materialization, SealedShape |
| T4.5 x CS-NATIVE2 overlay overlap | 4 | NativeOutput T1.11 corpus rows (§8) |
| ID1 display names (SCC) | 1 | ContractScheduleParity t4-11a (§5) |
| DS1 | 2 | DenseParity t3-7 (7 cases), PathologyParity t4-11d (3 cases) (§6, §7a) |
| ID1 + DS1 in rank forms | 1 | MirRenumberingParity t4-5 (193 ID1 + 7 DS1 rows, §7a) |

## 10. FP1 re-capture and PHASE1 BASELINE (rulings R8, R90, R91)

The single re-capture of every golden the decided changes moved, on PHASE1 MERGED `737476b3`,
before phase 2 branches. Commit `3bb1a626` (tests and fixtures only; recorded here).

**Layout (R90, R91).** One golden set: every base file is rewritten in place with the combined
tree's value of each of its keys; a `#decided-delta` key names the Sprint-4 changes and the proof,
a `#history` key carries the notes of every folded overlay. Deleted: all 21 overlay files of
Sprints 2-4 (`t1-10b`, `int-t1-7-over-t1-11`, `int-t1-10b-over-t1-7`, six `confref1-over-*`, eight
`t4-5-over-*`, four `t4-6-over-*`) and every chain line (`PrimitiveParity.goldenChain` and
`NativeOutputParity.goldenChain` removed; golden readers skip `#` keys). Deleted tests that only
read overlays: NativeOutputParity "CONFREF1 deltas replace only the Kernel and Platform interface
payloads" and "integration deltas are exactly the decided RA1 and FB4-OBJ deltas" (R91: their
proofs stay in the Sprint 2 and Sprint 3 records and git history; the FB4-OBJ `#parent` keys of
`t1-7` go with it), NativeSymbol "the stable symbol parity deltas replace only native outputs".

**Moved rows (combined tree vs the committed chains before FP1; non-stopping capture).**

| Golden | Rows | Moved vs base file | Decided changes |
| --- | --- | --- | --- |
| t1-11 (NativeOutput T1.11) | 280 | 155 (63 vs the chain: 40 `.ll` T4.5 x CS-NATIVE2, 20 `.bki` payloads ID1, 3 objects) | ID1, CS-NATIVE2, T4.5 local names |
| t2-1 (ImportFacts) | 327 | 132 (45 vs chain: 34 payloads ID1, 11 objects ID1 x CS-NATIVE2) | ID1, CS-NATIVE2 |
| t3-13 (WireClosure) | 129 | 87 (45 vs chain: 27 closures, 15 payloads, 3 objects) | ID1, CS-NATIVE2 |
| t1-7 (InterfaceRequest) | 43 | 12 (4 vs chain: 3 `.bki`, 1 object) | ID1, CS-NATIVE2 |
| t1-4, t3-2, t3-3, t1-6 | 50, 122, 168, 50 | all | MIR stable keys, T4.5, ID1 (C5 for one t1-6 row) |
| t1-5 (Materialization) | 20 | 20 | MIR stable keys, T4.5 |
| t3-fp1 (SealedShape) | 410 | 410 | as its source rows |
| sealed-phase inline (StructuralFingerprint, SealedShapeParity) | 5 + 5 | all | MIR stable keys, T4.5 |
| t3-7 (DenseParity) | 200 | 108: 7 DS1 corpus rows, 88 relation rows (DS1 error order), 13 T4.5 conflict locals | DS1, T4.5 |
| t4-11a (ContractScheduleParity) | 100 | 33 (the test stopped at the first; the ledger's "1" undercounted) | ID1 display names (R58) |
| t4-11d (PathologyParity) | 126 | 3 | DS1 |

No other golden moved; no row moved outside these sets (the proofs below).

**Recomputing proofs (committed).** Parent forms were computed by the same committed code from
texts the parent `68061041` produced (an exp worktree, removed): the rank texts of all 515 rows
(head's `MirRenumberingParityTests` copied to the parent with a text dump), the relation solutions,
and SYMBOLS' 44 parent LLVM texts (`perf-s4-symbols-exp`, verified equal to the parent chain's
hashes 44/44 before use).
- `MirRenumberingParityTests` "sealed MIR parity rows differ from the parent only by the decided
  changes": rank form with `StableKey`, `IdentityPackage`, `StableInterfaceKeys` and the generated
  types' ID1 keys omitted and generated names erased to their kind (`MirRenumbering.decidedText`);
  `t4-5.json` re-captured in that form (515 rows + `c5/` row). Exactly 8 rows differ, listed in the
  test: the 7 DS1 t3-7 rows (R87 amended, R88: DIAG-alone dumps reproduce them) and C5's
  `t1-6/run/memory-safety/carried-loan-channel-create.buk`, whose file-relative capsule positions
  reorder the instance FunctionIds; its position-free form (FunctionIds, origin offsets and order
  erased) equals the parent's, and under the legacy switch its form equals the parent's exactly.
- `NativeOutputParity.checkDecided` in the dogfood and corpus-sample Native tests: both LLVM texts
  rename-normalized (generated symbols by first occurrence across both spellings, literal
  linkage/COMDAT spelling, per-function SSA values and labels) equal `t4-6.json` (44 texts).
- `DenseParityTests` "seeded relation solutions differ from the parent only by the DS1 error
  order": `relationDecidedHash` (errors in ordinal order) equals `t4-4.json` for all 100 seeds.

**Legacy-spelling run (uncommitted, recorded).** SYNTAX's E5 switch (`BUK_ID1_LEGACY=1`; adapted:
the generative-domain edit moved to `FunctionKeys.generativeDomainPaths`, and the decoder's
canonical-order refusals BKI115/BKI154 added after E5 accept the legacy order) on `737476b3`:
every non-native row equals its pre-Sprint-4 value (t1-11 95, t2-1 156, t3-13 72, t1-7 21 rows:
payloads, selections, closures, diagnostics), every object and executable equals SYMBOLS'
CS-NATIVE2 value exactly (108 + 88 + 45 + 5), the only other moved rows are t1-11's 40 `.ll`
texts (T4.5 local names, covered by `t4-6`), and t4-11a equals its pre-Sprint-4 golden (33/33).
The switch does not restore the MIR rank texts of closure rows on the combined tree (SYMBOLS'
stable keys are computed beside it); the MIR proof is the committed decided form.

**Evidence on `3bb1a626`.**
- `Category=Corpus|Category=BorrowMatrixSample|Category=Native|StructuralFingerprintTests`:
  5,984/5,984 (TRX `.buk/test-results/8b3e230ab69f450d967009e48c6d5f9c`).
- `check`: passed.
- Focused selection (the §9 filter plus `ImportFactsTests|InterfaceRequestTests|MirWorkTests|FactPlanTests|StructuralFingerprintTests|ApplicationLocalsTests|SpecializationResidualTests|MaterializationParityTests`):
  2,911/2,911 (TRX `.buk/test-results/31a561bf987d4198915f07255e46cdbb`). A first run on the same
  tests before the StructuralFingerprint inline update failed only "sealed phase fingerprints
  preserve complete canonical roots ..." (its five inline sealed-phase values carry the MIR stable
  keys; the ledger missed it because the earlier selection did not run that class).
- PHASE1 BASELINE for FRONT2 and MIRQ: any golden failure on top of it is theirs.

## 11. Full-diagnostics comparison, PHASE1 BASELINE versus base (packet "Once" 4)

Combined tree `11252dda` against `68061041`, each in a detached experiment worktree (removed after
use). Both trees ran the uncommitted dump instrumentation used by Sprint 3 and DIAG. Each corpus
case's complete build outcome was dumped (`ok` or the `buk.cli-diagnostics.v1` document), and
each borrow-matrix sample case's exit code and stderr (base pinned `efbff990`). A throwaway test
dumped the build outcome of every dogfood package (bsum, Rift, Weave; `Service.build`) and every
Std package (20; `Service.prepareFor`, each with its own graph's grant). The comparison is
SYMBOLS' and DIAG's `compare.py`, which compares outcome, diagnostic IDs, positions, messages,
related spans and notes.

| Set | Cases in both | Changed | Only at the head |
| --- | ---: | ---: | ---: |
| Corpus | 4,756 | 45 (33 witness or message, 11 position, 1 rule) | 35 new phase-1 cases (outcomes asserted by their headers; corpus run 5,984/5,984, §10) |
| Borrow-matrix sample | 3,005 | 48 (43 witness or message, 4 position, 1 rule) | 0 |
| Dogfood | 3 | 0 (all `ok`) | 0 |
| Std | 20 | 0 (all `ok`) | 0 |

**Classification.** All 93 changes are **DS1**:
- The combined tree's dump equals DIAG's own head dump (DIAG alone, `.buk/int-diag/head` in the
  DIAG worktree) case for case: corpus 4,756/4,756 and matrix 3,005/3,005, 0 differences.
- The two parent dumps are also equal (0 differences).
- DIAG's change list therefore covers them exactly: the "DS1 change list" of
  [members/diag.md](members/diag.md); R87 amended and R88 keep the t3-7 and t4-11d rows in DS1.

Changes from the other classes:
- **R58 thunk-name text**: 0 (no corpus, matrix, dogfood or Std output prints a thunk name; this
  agrees with SYNTAX E4).
- **R63/R83 defect fixes**: 0 among existing cases. They appear only in FRONT's new corpus pairs,
  which are among the 35 head-only cases.
- **R66 DK1 capacity text**: 0 (no case crosses capacity).
- **R68**: 0.

**Unclassified: 0. No defect found.**

## 12. MIRQ phase-2 merge

INT-g4 merged the exact frozen member head
`6cc360ef249ce2a671224960561c954977df8543` (tree
`e604d5748278aa50b6863c79a913f6313cc53423`) with `--no-ff` after fetching and
verifying `origin/slice/perf-identity-001-mirq`. Merge commit
`a4257ffdf348572ea07e1b4ed7bfaa97fb42aede`, combined tree
`3a3379a416eb785681ab92f3b39d46ddbef14f8e`. There were no textual conflicts;
the phase-1 records and 45 MIRQ paths coexist. No parity golden changed.

The combined Release build passed (zero warnings/errors, 101.3 s); `grants`
passed after that rebuild. The heavy-wrapped selection used process-local
`DOTNET_PROCESSOR_COUNT=2` and `MSBUILDDISABLENODEREUSE=1`, with no compiler,
test or tracked-document edits while it ran. This is post-merge interaction
evidence, not the separately authorized full pre-check or S3.

Selection: `Category=Corpus|Category=BorrowMatrixSample|FullyQualifiedName~MirVerifierTests|FullyQualifiedName~Hostile|Category=Native|Category=PerfParity|Slice=architecture|FullyQualifiedName~FactProducerGate|Category=MirFamily|FullyQualifiedName~QueryTests|FullyQualifiedName~FfiTests|FullyQualifiedName~MirWorkTests|FullyQualifiedName~AwaitFactTests|FullyQualifiedName~IncrementalParity|FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~CompilerCliTests|FullyQualifiedName~ContractScheduleTests|FullyQualifiedName~SummaryProductionTests|FullyQualifiedName~VerificationPolicyTests`.

Executed **7,740/7,740**, zero skipped, test interval 874.6 s; TRX
`.buk/test-results/aff19f9f66934d318cb4f230b412152e/k3nig_NULLPTRXDE_2026-10-12_09_38_53_net10.0.trx`.
`trx-summary` reports 14.5 min wall and 8,796 test-seconds. Counted classes:
MirQueryFamily 19, Query 61, IncrementalParity 28 plus Scale 1,
FactProducerGate 28, VerificationPolicy 14, NativeSymbol 3, ContractSchedule 5
plus its parity case 1. The recursive-SCC reader regression and completed-callee
neighbors pass on this tree; the member's failing-before proof remains in
[MIRQ's matrix](members/mirq.md).

R94-a needs no duplicate range-function resolution: MIRQ retains conservative
absolute-range fingerprints and carries stable translation; FRONT2's
`BodyReuse.encode/decode` remains the relativization owner. FRONT2 retention,
aggregate work with its retained executor, R97/R113 candidate accounting, final
diagnostics and the combined host indication remain integration obligations.

## 13. R114: remove unused import-layer scaffolding

The pre-removal search found `ImportLayer` only at its type, member and member
return annotations in `CompilationDriver.fs`; no production or test caller
used it. Removed that type and `CompilationDriver.ImportLayer()` (21 source
lines), preserving `DriverImports`, `DriverImportProduct`, `Imports()`,
`ConsumerBinding` and ordinary import preparation. Production, tests, compiler
documents and architecture status now contain zero `ImportLayer` references.
The DRIVER T2/C4 rows and historical pricing text distinguish the active Imports
query from the postponed whole-closure bottom layer. C4 is carried with FRONT2
I1 under R104/R114: REPAIR of the existing driver/layer boundary, destined for
PERF-PARALLEL-001; FRONT2's one-run 50k preparation upper bound is 9 ms retained
edit / 1,528 ms cold, not an isolated wiring measurement.

Formatting passed with no unrelated file changes. The deletion rebuilt the
compiler and test projects with zero warnings/errors; the subsequent grant
refresh passed. Heavy-wrapped
`FullyQualifiedName~CompilationDriverTests|FullyQualifiedName~ImportFactsTests|FullyQualifiedName~FunctionKeyParityTests|Slice=architecture`
executed **273/273**, zero skipped, 51.5 s test interval: CompilationDriver 21,
ImportFacts 42, FunctionKeyParity 20, and architecture 190. TRX
`.buk/test-results/824122516b4440aa82600bcfdad4d06c/k3nig_NULLPTRXDE_2026-10-12_09_59_34_net10.0.trx`.
After that selection, stale driver comments describing the deleted MIR
reuse-facts route were corrected; the final checkpoint runs `check` over those
comments and this record. That checkpoint passed truth/links, format, rebuild,
architecture and **33/33** architecture-gate tests, locks, scalars and diff-check
(TRX `.buk/test-results/eb7e5d5f83984d2283ac6c9ff94629f7/k3nig_NULLPTRXDE_2026-10-12_10_04_34_net10.0.trx`).
The subsequent record-only result annotation is checked with truth and
diff-check; grants are refreshed again for the compiler rebuilt by `check`.
No runtime mechanism, capacity policy, output golden
or active import owner changed.

R113 remains pending until FRONT2 is cleared and merged: compare a fresh and
nested candidate's demand budget and first crossing with a full parent budget,
including shared cache hits and Internal-query neighbors. This is a settled
request-scope repair if the probe confirms it; optional production wiring is a
separate disposition.

## 14. FRONT2 phase-2 merge

INT-g5 fetched and verified the exact frozen FRONT2 head
`60db1846f7e632cb1c0d14d77d2a84e8f3d08eca`, tree
`914956a57c64d11b6dea200ed76687c9094f54d0`, then merged the complete member
with `--no-ff`: merge `7c91db21d094a3bc7ebb5bbcf4a4bbfecdee0c2e`, tree
`1956072cefdb9b5f2adb56c04e4487233e9de5de`. Its final source checkpoint is
`ea69b0f92ada0679f2e19c5799f007b6f803b789`; later member changes are records.

Five conflicts were resolved at their owners. Query's `Evaluate` keeps both
MIRQ's transience declaration and FRONT2's current-value predicate; BinderNodes
names the predicate argument. NativeBuild selects FRONT2's retained workspace
executor while keeping MIRQ's aggregate-work flag and measurement mode. The
decision-log and test-project/test-source conflicts retain both members' rows.
IncrementalParity retains both workspace retention and `runAggregate`. R114's
unused ImportLayer API remains deleted. BodyReuse.encode/decode is the one
declaration-relative range owner. No output golden changed.

Format passed with zero changes. The heavy-wrapped full Release build passed
with zero warnings/errors (94.4 s build); grants refreshed and prepared all 20
libraries. The frozen MIRQ selection plus FRONT2 replay/host interaction subset
executed **7,851/7,851**,
zero skipped, 857.6 s command wall. TRX
`.buk/test-results/ab924936498341199ffc3deba50821aa/k3nig_NULLPTRXDE_2026-10-12_11_38_15_net10.0.trx`;
summary `.buk/int/g5-front2-trx-summary.json`. Selection:
`Category=Corpus|Category=BorrowMatrixSample|FullyQualifiedName~MirVerifierTests|FullyQualifiedName~Hostile|Category=Native|Category=PerfParity|Slice=architecture|FullyQualifiedName~FactProducerGate|Category=MirFamily|FullyQualifiedName~QueryTests|FullyQualifiedName~FfiTests|FullyQualifiedName~MirWorkTests|FullyQualifiedName~AwaitFactTests|FullyQualifiedName~IncrementalParity|FullyQualifiedName~BorrowRelationTests|FullyQualifiedName~CompilerCliTests|FullyQualifiedName~ContractScheduleTests|FullyQualifiedName~SummaryProductionTests|FullyQualifiedName~VerificationPolicyTests|FullyQualifiedName~BodyReplayTests|FullyQualifiedName~BodyReuse|FullyQualifiedName~HostTests|FullyQualifiedName~SourceParseTests|FullyQualifiedName~CompilationDriverTests|FullyQualifiedName~ImportFactsTests|FullyQualifiedName~FunctionKeyParityTests|FullyQualifiedName~BinderNodeTests|FullyQualifiedName~LayerTableTests`.

This includes all-domain claim rehydration, R115 simultaneous-first-use,
construction-failure retry and inventory isolation, R110 cached-root retention,
R112 authority/policy isolation, retained body and aggregate comparators, and
both 50k parity/reuse pins. Inputs stayed frozen during build/grants/tests.
No full pre-check, S3 or host measurement was performed for this merge.
The exact-name intersection with FRONT2's 2,418-test frozen focus is 1,037;
1,381 semantic/projection cases were not selected. The merged-member procedure
therefore also requires its complete semantic/projection focus after the R113
repair. This run alone does not complete FRONT2's combined READY selection.

The expanded owning selection at the first R113 repair (`afc01bdd`) passed
**2,953/2,953**, zero skipped, 459.6 s command wall. TRX
`.buk/test-results/ccd8e1fa63db4ea3853db5def6f18138/k3nig_NULLPTRXDE_2026-10-12_12_11_39_net10.0.trx`;
`.buk/int/g5-r113-owning-trx-summary.json`. It includes Slice=semantics and
Slice=projection, BodyReplay/BodyReuse (including Scale), Host, Query,
SourceParse, CompilationDriver, architecture, PerfParity, every IncrementalParity
pin, MirFamily/MirWork, imports/function keys, policy, borrow/await, summary and
contract-schedule checks. Exact-name comparison finds 1,377 of the 1,381 missing
names and 2,414 of FRONT2's 2,418 names. The other four were replaced deliberately
by MIRQ (`11252dda` to `6cc360ef`), rather than lost at merge; every current
replacement below also passed this run. There are zero unexplained omissions.
The retired names themselves were not executed. Comparison/mapping:
`.buk/int/g5-front2-focus-coverage.json`.

| FRONT2 inherited test name | Current passing test |
| --- | --- |
| QueryTests.retained flow proofs exclude roots that enter crossing owners | MirQueryFamilyTests.roots that enter the shared crossing owner are transient |
| QueryTests.fresh candidate binding reuses only completed exact input function proofs | QueryTests.fresh candidate binding has identical output and work to a clean session |
| QueryTests.a seeded candidate rejects an unchanged caller whose callee now retains another argument | QueryTests.a candidate rejects an unchanged caller whose callee now retains another argument |
| QueryTests.retained flow proofs compare current type and function header meanings | QueryTests.a retained lowering misses exactly the bodies a type or header meaning change reaches |

## 15. R113 request-scope budget matrix

R97 requires an independent nested request's demand retention budget, including
cached child demands, while preserving ordinary nonnested semantics. Before
implementation, the finite probe matrix is:

| Contract | Scenario | Expected result | Disposition |
| --- | --- | --- | --- |
| Independent retention | Parent fills limits 0/1/2/4; candidate uses shared hits or all-new identities | Fresh/nested acceptance and exact first crossing (key, limit, maximum, observed) agree | done; final17 scope rows/80Query tests below |
| Parent isolation | Candidate-only Demand products followed by another parent demand | Candidate records do not consume the parent's budget; parent work/counters/capacity are restored | done; final17 scope rows/80Query tests below |
| Cached dependencies | Demand root/child at limit 2, then third key; repeated/diamond dependencies | Every unique reached Demand identity counts, including child work replay, in original trace order | done; child-prefix/sticky/cancellation probes below |
| QC1 | Internal root/children at zero demand limits | Internal products remain outside retention/evaluation/depth limits | done; zero-limit Internal probe below |
| Nested lifecycle | Repeated and nested scopes, throwing callback, capacity failure | Independent budgets and exception-safe restoration; candidate-only Internal products sweep at outer completion | done; final17 scope rows/80Query tests below |
| Ordinary semantics | Existing evaluation/depth/retained-record tests across BeginRequest | No new evaluation/depth attempts from replay; existing nonnested limits remain unchanged | done; final2,954/2,954 owning recheck below |

R113 is an existing-owner REPAIR if confirmed. Production candidate wiring is
a separate lean-optional R97 task; its disposition cannot close a failed scope
contract or weaken this matrix.

The old combined production scope (at `75e59816`) was probed with the first 15
rows: **11 passed, 4 failed**, zero skipped, TRX
`.buk/test-results/e4c9bf9b929a41eea6b9d389c295aa52/k3nig_NULLPTRXDE_2026-10-12_11_59_34_net10.0.trx`.
The all-new candidate cases at limits 1/2/4 were refused by the full parent's
records, and the deeper nested scope inherited records rather than reaching
the intended injected exception. This confirms a settled R97 scope defect.

Query now owns a stack of Demand identity sets. The outer set preserves ordinary
retained-record behavior across BeginRequest; each Nested callback pushes an
empty set and pops it in finally. Publishing records charges the current scope,
and work replay admits cached child identities in trace order without new
evaluation/depth attempts. A retention-only step preserves a transient Demand
identity when its work folds into a cached parent. Internal classification removes
that identity from all active budgets; RetainCurrent/Release clear released
Demand backing. There is no separate executor, cache or capacity policy.

The original 15 rows passed after the repair, TRX
`.buk/test-results/5d289bb88db24262b9ce32526859844e/k3nig_NULLPTRXDE_2026-10-12_12_04_17_net10.0.trx`.
An additional prefix-budget probe requires a cached root's child to be the exact
first crossing (`child`, retained-queries, maximum 2, observed 3), with fresh
work equality and sticky repeat. All **16/16** final probes pass, zero skipped,
TRX `.buk/test-results/f372e2e6cade4e8b83670425e88a79c2/k3nig_NULLPTRXDE_2026-10-12_12_07_18_net10.0.trx`.
The initial before-fix run contains 15 rows; no before-fix result is claimed for
the later neighbor. Full semantic/projection and owning interaction rechecks
remain pending. Production R97 wiring is still a separate pending disposition.

The first owning recheck is the 2,953-test result in section 14. A subsequent
producer audit found one additional cancellation boundary: a pre-canceled hit
to a parent-only cached Demand key still published a record after the candidate's
retention budget refused it. The newly added probe failed **0/1** on `afc01bdd`,
TRX `.buk/test-results/7d87f71ec28c4f0a837be58bdde51fcc/k3nig_NULLPTRXDE_2026-10-12_12_24_22_net10.0.trx`.
That publication enlarged the candidate set and made the next crossing observed
3 instead of fresh observed 2. The producer now tests the current scope's Demand
membership, preserving the existing cancellation-before-capacity precedence
without admitting an unrelated cached record. This completes the same scope
repair, not a second replay approach.

All **80/80 Query tests** pass after this delta (17 R113 rows), zero skipped,
TRX `.buk/test-results/e214908b49e0422c986562e5b531c551/k3nig_NULLPTRXDE_2026-10-12_12_28_10_net10.0.trx`.
The fresh/nested canceled-hit crossing is exactly `third`, retained-queries,
maximum 1, observed 2. The final expanded owning recheck on frozen `50bffd26`
passed **2,954/2,954**, zero skipped, 437.7 s command wall, TRX
`.buk/test-results/d6a407a14a6b457fb337b3e40fc40514/k3nig_NULLPTRXDE_2026-10-12_12_33_32_net10.0.trx`.
This is section 14's expanded selection plus the new cancellation probe.
Grants were refreshed after the last compiler rebuild. R113's finite matrix is
closed by the final 17 rows, all 80 Query tests and these owning interactions.
Ordinary nonnested retained records, evaluation/depth semantics, R95 transience,
R110 retention, R112 authority/policy, large-to-small limits, both 50k pins and
unchanged output goldens pass. Production R97 wiring is a separate task.

## 16. R97 candidate wiring

CompilerSession.WithCandidate evaluates the existing Candidate constructor in
the parent's Nested request when the complete QueryLimits records agree; a
different policy uses a fresh executor, released after the callback. The query
owner still owns every budget/cache/trace rule. All four owning regions call the
helper: authenticated iterator and body relation fixes in CanonicalFixes,
SemanticOperations.applySemanticRepairInSession and the complete edited
measurement sequence. Original HIR evaluation is outside the nested repair;
measurement releases only its independent fresh control, and the shared parent
releases after candidates. No second compilation route or import interface was
added.

The old release-before-candidate test pattern is deleted. The existing candidate
parity test now proves one edited function lowers, fewer verification products
compute than fresh, and the complete work map and object bytes equal fresh. It
compares the parent's original work/counters, object bytes and diagnostics
before and after successful, rejected and repeated candidates. MIR-work limits
0/actual-1/actual compare fresh with both a seeded equal-limit parent and the
unequal-limit fallback. Changed-callee rejection uses the actual shared scope
and leaves the original parent accepted. These assertions retain the current
MirLowered/Verified owners; retired borrow/flow counters are not restored.

Format passed. The compiler/test rebuild passed with zero warnings/errors;
grants refreshed and prepared 20 libraries. The frozen owning selection
`FullyQualifiedName~QueryTests|FullyQualifiedName~CompilerCliTests|FullyQualifiedName~SemanticRepair|FullyQualifiedName~Canonical|Category=MirFamily|FullyQualifiedName~MirWorkTests|Slice=architecture|FullyQualifiedName~CompilationDriverTests|FullyQualifiedName~SourceParseTests`
passed **499/499**, zero skipped, 85.5 s command wall, TRX
`.buk/test-results/760e8a4507a64ee9b6b2957e2661927a/k3nig_NULLPTRXDE_2026-10-12_13_01_14_net10.0.trx`;
summary `.buk/int/g5-r97-trx-summary.json`. Inputs stayed frozen during each run.
R97 wiring is done by this focused green owning change, separately from the
mandatory R113 repair; no candidate speedup or gate timing is claimed here.
The large Once/records/diagnostics/indication stage and final pre-check/review/S3
remain coordinator/successor work. No ViaHost run or full pre-check was started.

## 17. Final integration-only dispositions

INT-g6 continues from clean pushed `3911f37b` (source `1d272814`). Sections
12–16 retain the original merge, failing-before and repair evidence. The final
combined dispositions below do not create new runs: `MERGE` is section 14's
7,851/7,851 TRX `ab924936498341199ffc3deba50821aa`; `OWNING` is section 15's
2,954/2,954 TRX `d6a407a14a6b457fb337b3e40fc40514`; `CANDIDATE` is section
16's 499/499 TRX `760e8a4507a64ee9b6b2957e2661927a`. All have zero skips.
The source-changing R97 delta is covered by CANDIDATE; unchanged Query/body/MIR
owners retain their earlier executed evidence rather than being rerun without cause.

| Assigned row | Final disposition | Executed owning evidence and limit |
| --- | --- | --- |
| AUDIT B6a; MIRQ W.4 | done | MERGE/OWNING: `MirQueryFamilyTests.an aggregate-mode edit script charges every step's mir-work exactly as a clean build`. IncrementalParity.runWithMeasure enables retained workspace checkout for ordinary and aggregate routes; every step compares nonzero complete work and outputs with clean. |
| DRIVER C1 | done | MERGE/OWNING: `IncrementalParityTests.the comparator detects a stale retained result` asserts the failed build retains its executor and nonzero inference work. `run fails naming the step when a retained observation is stale` proves the negative oracle. |
| DRIVER C4; FRONT2 I1 | carried, NEW mechanism | No caller supplied a frozen whole-closure bottom layer. R114 deleted the unused type/member, preserving active Imports. T4.10 re-pricing is section 18; PERF-PARALLEL-001 T5.8 owns actual wiring. The predecessor's REPAIR wording referred to the boundary, not an implemented bottom layer. |
| FRONT F-b2 | done for body frames; bottom-layer carry separate | OWNING: `BodyReplayTests.a body bind changes no package state that replay does not account for`, `the bound-tree rewriter moves every source range a bound function holds`, the complete BodyReuse fact scripts and LayerTable rollback tests. Imports bottom-layer wiring is C4/I1, not claimed done. |
| SCC F.6 | done | MERGE/OWNING: `MirQueryFamilyTests.an equal-contract body edit infers one component and a contract edit reaches its callers` (1 versus3); `a cached pass replays its work and a declared callee read invalidates only by its kind` (both kinds), and `a recursive component reads pass inputs in either member order and its callers read outputs` (four orders/kinds). |
| SYMBOLS K.6/RV1.F2/RV1.F3 (R39/R85) | done | MERGE: `NativeSymbolTests.inserting a declaration in one module renames nothing else` now includes closure, defer and generative application; `user functions named like former closure and defer keys build beside them` executes the collision neighbor. ID1/C4 is merged; no duplicated fixture needed. |
| SYMBOLS INV.5; FP1 obligations | done | The R90/R91 single golden set and decided-delta recomputing proofs (section10) pass unchanged in MERGE/OWNING. Historical member overlays remain evidence in Git; no phase-2 recapture. |
| MIRID W-scc | done | Kinded Contracts products, equal-contract cutoff and complete request work pass the SCC tests above and final numeric qualifications (section18). |
| MIRID W-lazy | done through R95 owner | `MirQueryFamilyTests.a function that touches the shared substitution catalog is transient and charges once`, `roots that enter the shared crossing owner are transient`, and `an edited program reused charges exactly what its clean compile charges` (use-cleanup/generic-defer) pass MERGE/OWNING. The final transience/scope mechanism supersedes the phase-1 proposed separate-lazy segment arrangement; no new independent lazy segment is claimed. |
| MIRID W-tr | measured-short | Registry order, Paranoid hook and kinded cached-pass tests pass. Built-in codegen-ready is uncached, specialize/primitive remain typed whole-program transitions, Instances retains its FIFO package worklist. Finer instance/transform product granularity carries with stage2 to PERF-PARALLEL-001 T5.8/T5.3, priced from MIRQ P.1. |
| MIRID W-sum | done | MERGE/OWNING `MirWorkTests.each phase's segments compose the request's MIR work for bsum` and `for a corpus sample`, aggregate comparator and final numeric 40 package/target qualifications prove exact own/replayed attribution. The old Std.Kernel library nonclaim is closed within this scope. |
| MIRQ W.6 | done | OWNING/CANDIDATE: `BodyReuseParityTests.a product kept under large limits is not replayed under smaller ones`; R113 17 finite scope rows and R97 MIR-work equal/fallback boundaries. No smaller policy hits a larger policy's executor. |
| MIRQ A.1; FRONT2 D6 | body/lowering done; verification measured-short | Section18's actual ordinary-host N=5: bind1/replay4,215, lower1, verify389 with388transient in every 50k edit. Remaining transients/misses are exact measured costs, not an edited-function-only verification claim. GT4 timing/50k heap remains unexecuted. |
| MIRQ I.1; FRONT2 E1 | done for full diagnostic/output scope | MERGE/OWNING comparator and unchanged PerfParity/native goldens; section19 final full diagnostics versus68061041 and11252dda. |
| FRONT2 R97; MIRQ Q.2 | done | CANDIDATE actual parent-shared family hits, complete work/object/diagnostic equality, equal/unequal limits and changed-callee rejection; sections15/16 own R113 versus production wiring separately. |
| SYNTAX all parse sites; SEM420 classification seam | done | MERGE/OWNING/CANDIDATE SourceParse and CompilationDriver root-once/insertion/rebase tests; `GeneratedNameTests.a closure without a generated origin is a compiler invariant failure` passes in the combined selection. Phase1 resolution is preserved, not reimplemented. |

FRONT2's direct-name coverage is 2,414/2,418; all four inherited names were
deliberate MIRQ replacements and all four current names executed (section14).
No removed certificate/flow-proof test or owner was restored. Every remaining
member carry is priced with a REPAIR-versus-NEW verdict in PERF-PARALLEL-001
T5.8 or EXPLAIN-BORROW-QUERY-001; no confirmed wrong-code acceptance is carried.

## 18. Combined Production metric, host indication and T4.10

The pushed checkpoint for all runs is
`3911f37b6b758a1119f2cba6339da3b63260a0ec`, tree
`2234aa8186710d969f0af2ff879268006e83b7ca`; the last code change is
`1d272814e6937378d53aaf2165600dde8fa0d764`. Tracked inputs, including documents,
were frozen throughout grants/numeric, the host indication and diagnostics.
All heavy runs used the one-at-a-time heavy wrapper, inner processor count2,
MSBuild node reuse disabled and private stores/keys. No real user store was cleared.

Refreshed private grants passed, then `numeric-policy -Strict` passed with
39 sources, zero violations, 40 qualified package/target products and exact
mirWork **5,344,379**, distinct **1,019,595**. Base is 5,925,947; reduction
581,568 (9.81%); gate <=5.5M is met by this deterministic combined measurement.
Raw `.buk/int/g6-numeric.json`, logs `g6-numeric{,-grants}.log`. This does not
replace S3's numeric step or quiet-machine protocol M1.

COORD-2 transferred INT-g5's unused R13 reservation. INT-g6 sent HOST START
with the exact pushed commit and raw path before starting. Command:
`scale -ViaHost -OrdinaryBuilds -Sizes 50000 -Repeat 5 -SkipRust`.
Candidate-only ordinary host, baseline profile; round0 discarded, N=5 per
cell, distinct edit identities, successful runtime/artifact/work checks and
serving-host route records. No SessionEdits, BaselineCompiler or historical
image build; no historical host A/B claim. Raw
`.buk/int/g6-viahost/results.json`, `summary.txt`, log `g6-viahost.log`;
extraction `.buk/int/g6-host-summary.json` retains counters and per-span ranges.

| Private edit | Median ms | Range ms | Median allocation bytes | Counters in all five samples |
| --- | ---: | ---: | ---: | --- |
| 50k | 20,721.2358 | 19,882.5671–20,838.2530 | 12,751,169,232 | demanded4,216/bound1/replayed4,215; lowered1; verified389,388transient |
| bsum | 675.5431 | 665.1919–741.4637 | 488,920,000 | bound45; lowered82; verified125,72transient |

Indicative/shared machine only. Name-aggregated phase groups may overlap
(`phaseSplitExact=false`), so no exact wall partition or quiet-machine gate
result is claimed. 50k median LLVM group9,980.5881ms owns the largest remaining
edit share; native partition/codegen policy work remains T5.4/T5.5/T5.7.
All owned hosts stopped; R13 RELEASE was sent after process verification.

T4.10 re-pricing uses these same ordinary edit reports, N=5. Import preparation
inclusive: 50k median36.3800ms [22.3629–75.8527], bsum37.0536
[29.6076–37.3766]. Current exclusive medians are:

| Owner span | 50k ms | bsum ms |
| --- | ---: | ---: |
| import-wire-closure | 22.7088 | 21.0592 |
| import-declarations | 6.9123 | 5.4651 |
| import-wire-merge | 3.2337 | 4.1895 |
| import-type-catalog | 1.9454 | 1.5756 |
| import-parse (deleted duplicate root parse) | 0 calls | 0 calls |

R64's historical warm API preparation was about51ms50k/12msbsum; its corpus
price and DRIVER's duplicate-parse removal remain in the member matrix.
The windows/routes are not interleaved and support no speed ratio. Whole
preparation is an upper bound, not isolated bottom-layer savings. T4.10 stays
measured-short; active Imports preparation remains and new whole-closure
LayerTable wiring is carried. No unimplemented API was retained.

## 19. Final full diagnostics

The owned detached experiment at `3911f37b` used the existing uncommitted
SYMBOLS dump patch and corrected DiagPackagesTests helper, built/granted through
its own harness, then dumped Corpus + pinned BorrowMatrixSample + packages.
It passed **4,824/4,824**, zero skips, 348.2s test command wall. Original TRX
`.buk/test-results/c62dc7595f1348c4b273242b04a8154f/k3nig_NULLPTRXDE_2026-10-12_13_40_09_net10.0.trx`
was copied to `.buk/int/g6-diag-head.trx` before cleanup; actual class/count
summary `.buk/int/g6-diag-trx-summary.json`, complete log `g6-diag-head.log`.
Raw final dumps, instrumentation patch and test-assembly hash are preserved.

[The final classification](diagnostic-classification.md) records all35 phase1
head-only cases. Versus68061041: **45/4,756 corpus and48/3,005 matrix changes**,
exactly the phase1 DS1 set; all3dogfood/20Std package outcomes remain `ok`.
Versus11252dda: all4,791corpus/3,005matrix/23packages have **zero differences**,
zero missing/extra. The comparator checks outcome, IDs, positions, messages,
related spans and notes; packages were compared separately because the existing
comparator handles only corpus/matrix. No new phase2 difference or unclassified
delta exists. No golden was recaptured.

Baseline reuse was qualified by exact tracked corpus discovery at68061041,
same matrix seedefbff990 and full23package coverage, plus hash equality with
the independent DIAG parent corpus/matrix dump. The original baseline combined
run's package-copy helper failure remains failed; its dedicated corrected1/1
helper rerun supplies only package coverage. Provenance/hashes are in
`.buk/int/g6-diag-provenance.json`; comparisons `g6-diag-{base,phase1}-compare.md`,
summary `g6-diag-summary.json`. No historical compiler was rebuilt.
After preserving data and confirming zero owned processes, INT verified the
absolute owned experiment target and removed it with git worktree remove.

## 20. Records and final-support boundary

The member matrices, compiler owner docs/architecture, capability ledger,
roadmap/CONTEXT and scoped QUERY-DRIVER/COMPILE-SCALE item8 closeout are
reconciled. The draft PR77's landed-through text is prospective owner-merge
state. All actual carries are priced in PERF-PARALLEL-001 T5.8, with a separate
EXPLAIN-BORROW-QUERY-001 second-carry/domain-mismatch stub linked in lane C.
New evidence IDs, including unchanged-state parse evidence, map to exact
passing tests/TRXs in `.buk/int/evidence-claims.json`; coordinator reconciliation
against actual full pre-check and S3 names is still required. Std states/evidence
IDs are unchanged: no Std public API changed and all20 package outcomes match.

COORD-2 confirmed no ruling newer than R117. Coordinator decisions are
regenerated from the journal, then amended for superseded R105/R106 mechanics,
R108 publication and R116/R117 worker/coordinator context rules. R117 keeps
COORD-2; retired INT-g5 is never messaged. The remaining final full pre-check
requires PRECHECK GO; three independent reviewers and S3 are coordinator-owned.
No full pre-check, validate, publication, main push or owner merge is claimed
by these Once results.

## 21. Once checkpoint checks

The records check passed truth/links, format, unchanged build reuse,
architecture **33/33**, zero skips, ten current locks, scalars and diff-check.
TRX `.buk/test-results/df2f0ec1c1ef468cb9b927f38dbf8876/k3nig_NULLPTRXDE_2026-10-12_14_02_03_net10.0.trx`,
log `.buk/int/g6-check-owner-fixed.log`. The first check refused an unregistered
ledger owner spelling before executing tests; the ledger now keeps its canonical
registered Service owner, while compiler docs name the actual CompilationDriver.
No compiler, test, tool, Std or golden input changed after source1d272814.
The final records receive check/grants/identity at the pushed READY checkpoint;
their exact identity and subsequent pre-check/review/S3 results are coordinator
evidence, never inferred from these focused checks.


## 22. Final-review repair round: INT-g7 WIP checkpoint

The single authorized repair batch follows R118–R123. Source checkpoint
`4df3c1c5063bad4be0f4879eb4db0fcf2f3811c6` implements iterative retention,
canonical header Body keys through FunctionKeys, the complete-limit ordinary
IncrementalParity route, explicit phase work ownership and terminal failure
accounting, the MIR local-origin test migration and the diagnostic wording fix.
`22e0f2ce9715cae650edce6488d5478b255c0ed8` additionally makes header key reads
observational through the existing discarded layer frame. This is a **WIP
checkpoint, not FIXED or publication clearance**: the final broader replay
recheck, records/claims reconciliation, check/identity and corrected replacement
precheck remain pending after the coordinator-directed writer rotation.

| Item | Executed disposition at this checkpoint |
| --- | --- |
| R119 / QUERY Q1 | The 12,000-node current-first/prior-backing closure, missing/dirty/cycle/no-previous cases, diamond/shared/current neighbors and Demand-child refusal pass. One iterative owning traversal; no limit/depth change. Original isolated crash frames/script/hash remain in final-query-r1.md. |
| R121 / IDENTITY F1 | Module/name ordinals deleted; completed headers and bound functions share FunctionKeys. Exact before/insert/reorder prefixes, complete generic/conformance/default/generated neighbors and native module/type parity pass. ID1c records completion of the existing identity contract; conservative input hashes remain. The broader catalog mismatch below required the final observational-read delta. |
| R120/R123 / DIAG D1 | Existing comparison algorithm accepts one complete equal QueryLimits policy. Actual generic-body edit measures inference work22→226; measured and aggregate routes execute limits21/22/225/226, refusal/retry/revert/recovery, exact typed key/limit/maximum/observed/work, unchanged failure outputs and native42. Work owners are declared by the existing driver Evaluate envelope and preserved in query replay/transient folding. Failed workspace release clears all products/backing/recipes while terminal accounting remains observable. |
| R122 / SharedDowngrade | Unchanged valid-environment row reproduced0/1 at the MIR transfer assertion. Existing MIR LocalOrigins now resolve function-local identities; source, both non-move assertions, whole-transfer presence, hostile mutation-found and MIR rejection assertions remain. All55 SharedDowngrade tests pass on4df3c1c5. |
| DIAG D2 | Completed list-order exception removed; final FunctionKeys tie-break and actual SEM150 caveat documented. |

Failing-before SharedDowngrade TRX:
`.buk/test-results/2936232886b946a49b45b170b3c3591f/k3nig_NULLPTRXDE_2026-10-12_14_53_33_net10.0.trx`.
The new canonical-prefix regression failed0/1 against the old ordinal owner:
`.buk/test-results/f3cdb572b14d4d44af3c52610471b121/k3nig_NULLPTRXDE_2026-10-12_15_02_17_net10.0.trx`.
Fixture compile failures remain separate ignored logs; they executed no tests.

The first heavy focus passed144/148, zero skips, TRX
`.buk/test-results/45828970360249409be82469c44638fb/k3nig_NULLPTRXDE_2026-10-12_15_16_00_net10.0.trx`.
Four new fixtures required correction: measurement was off for a counter;
R110's physical-cache revert correctly retains the prior ordinary Extra backing;
and the measured/aggregate loop edits did not grow inference work. A real generic
inline-array body edit replaced that inadequate workload, without synthetic
charges. The next4-row focus passed1/4, TRX
`.buk/test-results/56ddc14701554c81b4991c50b2fc4d91/k3nig_NULLPTRXDE_2026-10-12_15_20_07_net10.0.trx`:
both actual capacity routes exposed Body-versus-Bind owner keys and lost retained
failure work, leading to R123. The third failure was a guessed nominal-only key
for a generic applied owner; the exact canonical FunctionKeys comparison remains.
All original failures and comparator fields are preserved.

After R123, the frozen heavy focus passed **152/152**, zero skips, TRX
`.buk/test-results/68e21ce12d0c4bd9a9c906b0c981d1ca/k3nig_NULLPTRXDE_2026-10-12_15_40_03_net10.0.trx`:
92 Query,55 SharedDowngrade,2 BodyReplay,1 BodyReuse and2 ordinary capacity rows.
Builds passed with zero warnings/errors; heavy grants refreshed20 libraries,
39 sources and zero violations. Raw logs, run metadata, exact passing/failing
names and capacity matrices remain in `.buk/int/g7-*`.

The frozen broader owning selection on4df3c1c5 passed **1,045/1,048**, zero skips,
347.9s dotnet interval, TRX
`.buk/test-results/eeac01836e904e7bbf1a70d7cdbb64d2/k3nig_NULLPTRXDE_2026-10-12_15_42_56_net10.0.trx`.
All3 failures are unchanged BodyReplay oracles: unchanged source (21 violations),
first-body comment (16) and first-body new local (16), each differing only in
StableTypeKeys for generic cases. Header identity called the catalog's canonical
key resolver outside a body capture; its derived memo offers altered shared
catalog state compared with fresh binding. The final22e0f2ce delta discards those
memo writes through LayerScope.Speculate, preserving the same key algorithm and
all comparison fields. Its build passed; the two narrow identity regressions,
including a new exact fresh BoundModule fingerprint comparison, passed **2/2**,
zero skips, TRX
`.buk/test-results/511c996f7f1e438ab3b43db7bf7ab506/k3nig_NULLPTRXDE_2026-10-12_15_53_54_net10.0.trx`.
The three broader sweeps have **not** been rerun after22e0f2ce. The broader failure
is therefore still open pending executed recheck; no oracle/golden was weakened
or recaptured. The numeric step was correctly skipped on the red broader run.

All heavy runs used the sprint wrapper, inner processor count2, no MSBuild node
reuse, shadow-assert and private stores/keys; BUK_HOST was removed. All tracked
inputs, including documents, stayed frozen during each run. No full replacement,
host indication, S3, final reviewer delta clearance or GT4 was started. Original
invocation-invalid g6 precheck11046/11050 remains preserved/no clearance. The
coordinator requested a clean pushed WIP rotation before further substantial work.

## 23. Final repair owning proof

INT-g8 completed the same single repair batch under R119–R124. No compiler or
test input changed after source `22e0f2ce9715cae650edce6488d5478b255c0ed8`.
The complete owning selection ran on clean pushed checkpoint
`f6047e48884753e563a5b87d3164054f13c7e503`, tree
`0a2d8e096aa71ef3837a9acce91c23c1c92fc0b2`. Section 22 remains the exact failed
and WIP provenance; its broader-proof blocker is resolved by this execution.

The frozen heavy command used private `.buk/int/g7-store` and `g7-keys`,
shadow-assert, inner processor count 2 and disabled MSBuild node reuse. BUK_HOST
was absent. Grants refreshed 20 libraries, 39 sources and zero violations before
native tests. The exact selection was:

```text
test -Filter 'Category=PerfParity|Category=BodyReplay|Category=BodyReuse|Category=IncrementalParity|Category=MirFamily|FullyQualifiedName~QueryTests|FullyQualifiedName~SharedDowngradeTests|FullyQualifiedName~CompilerCliTests|FullyQualifiedName~CompilationDriverTests|FullyQualifiedName~SourceParseTests|FullyQualifiedName~HostTests|FullyQualifiedName~MirWorkTests|Slice=architecture|FullyQualifiedName~GeneratedNameTests|FullyQualifiedName~NativeSymbolTests'
```

Result: **1,048 executed, 1,048 passed, 0 failed, 0 skipped**; dotnet interval 357.2 s,
command wall 370.0942755 s. TRX
`.buk/test-results/83c94c76df604069aab197689e03a191/k3nig_NULLPTRXDE_2026-10-12_16_04_55_net10.0.trx`.
Raw `.buk/int/g8-owning.log`, `g8-owning-run.json` and `g8-owning-summary.json`
hold the exact names/classes. All 1,048 names match the prior red selection;
all 152 g7 repair-focus names occur in this passing run, with no omissions.

| Repair | Final executed disposition |
| --- | --- |
| QUERY Q1 / R119 | REPAIR complete. All 92 Query rows pass, including five 12,000-node current-first/prior-backing modes, shared/diamond/current backing and Demand-child refusal. One iterative RetainCurrent traversal retains complete clean Internal closures and refuses dirty/missing/cyclic/ineligible closures. No graph cap, budget change or second route. Original isolated stack-overflow script, frames and hash remain in final-query-r1.md. |
| IDENTITY F1 / R121 / ID1c | REPAIR complete. Header and bound identities share one FunctionKeys declaration rule; module/name ordinals are deleted. Exact insertion/reorder prefixes, module/type/conformance/default/generated neighbors and native parity pass. Broad input invalidation and all output/work oracles remain. |
| DIAG D1 / R120–R123 / DK1 | REPAIR complete. All 30 IncrementalParity rows pass, including both ordinary retained/fresh capacity routes. Real generic inline-array edit inference 22→226, limits 21/22/225/226, exact typed key/limit/maximum/observed/partial work, failed retry/revert/recovery, preserved failure outputs, native 42 and complete failed workspace cache/backing/record cleanup pass. Scope replay/transient/unwind and terminal-release regressions pass. |
| SharedDowngrade / R122 | REPAIR complete. All 55 owning rows pass. The original 0/1 failure remains; function-local MIR LocalOrigins resolve the unchanged source's identities, preserving both earlier non-moves, later whole transfer, hostile mutation-found and verifier rejection. |
| DIAG D2 | Completed list-order exception removed. Current FunctionKeys equal-origin tie-break is documented; SEM150 caveat remains. |
| Observational header keys / R124 | REPAIR complete. All 13 BodyReplay and 22 BodyReuse rows pass, including unchanged-source, comment-edit and new-local broad sweeps and the complete generic-neighbor fresh BoundModule fingerprint. The prior 21/16/16 StableTypeKeys violations remain in the red TRX. Existing LayerScope.Speculate discards identity-read memo offers; catalog publication/body replay and the shared key algorithm remain unchanged. |

The same run also passes 19 MIR query-family, 21 driver, 3 SourceParse, 3 Host,
18 CompileHost, 14 generated-name and 5 native-symbol rows, alongside complete
selected CLI, MIR work, architecture and output/work parity neighbors. No
golden/output recapture, comparison-field exclusion, verifier relaxation or
budget increase was used.

Production strict numeric policy then passed: **mirWork 5,344,379**, distinct
**1,019,595**, 39 sources/0 violations/compliant=true, 40 qualified package/target
products; command wall 22.5132669 s. Raw `.buk/int/g8-numeric.json`,
`g8-numeric.log`, `g8-numeric-run.json`. The initial copied script incorrectly
set BUK_VERIFY=production and was rejected before measurement. Its complete
`g8-numeric-invalid-production-env.log` and original script remain preserved;
the numeric-only corrected invocation removed BUK_VERIFY (Production default).
The already-green owning selection was not repeated.

All tracked files, including documents, stayed frozen during both heavy runs.
The seven capability claims now map 132 exact passing named rows; each older
scale/Once row keeps its source provenance. `.buk/int/evidence-claims.json`
checks every actual language state/evidence-ID addition against 68061041. Std
states/IDs remain unchanged. Coordinator decisions are regenerated through R124
and amended for supersession while preserving R117. Owner docs and the frontend
matrix now name the final canonical observational header boundary. R97 is fully
wired, with no new carry; all priced R104 carries remain unchanged.

Prior Once diagnostic proof remains exactly 45 corpus + 48 matrix versus 68061041,
and zero phase2 deltas over 4,791 corpus / 3,005 matrix / 23 packages versus 11252dda.
No new diagnostic capture or historical compiler build was required. The
original invocation-invalid full precheck 11046/11050 (4 failed, 0 skips) and all
three authentic blocked r1 reports remain untouched.

Final records/check/grants/identity are reported at the clean pushed FIXED
checkpoint. The first records check passed truth/format/build reuse, then refused
the architecture ledger's stale FunctionKeys position before tests. R121 moved
that source after BindingModel; the ledger now matches the project dependency
order. The failed log is preserved as
`.buk/int/g8-check-final-architecture-order-failure.log`; no compiler/test source
or owning proof changed. Corrected full precheck waits for explicit PRECHECK REPLACEMENT GO;
the same three reviewers recheck the delta. These focused results are no S3,
final review or GT4 clearance. COORD-2 owns S3; the owner alone merges PR77.
