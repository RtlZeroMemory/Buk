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
