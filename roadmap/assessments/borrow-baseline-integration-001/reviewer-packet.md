# BORROW-BASELINE-001 final reviewer packet (early review)

Five independent Tier C reviewers each take one surface. Reviewers never edit tracked files. They
cite the candidate identity below in their report, and they count tests from the TRX they produce
themselves (`pwsh ./tools/buk.ps1 trx-summary <trx>`).

## Frozen early-review candidate

| Fact | Identity |
| --- | --- |
| Candidate commit | `82e966d1050f40580de8882b39c20c5d1f76fa00` (branch `slice/borrow-baseline-integration-001`) |
| Candidate tree | `6494e71043fc9611112f85935a12ebb414a0cf68` |
| Original base | `f542889c50698bcf42873b74bb2dd5ba39918eeb` (members' provisional tuples stay on it) |
| Merged main | `ef13ad251b9869414f46cb07c8d6b1acbc4b47f6` (PR78) at merge `a50af0923` |
| Changed paths | `git diff --name-only ef13ad251...82e966d10` (src: Backend.Llvm 7, Codegen 4, Compiler 11, Mir 3; tools 4; tests) |

Common reading for every surface: [integration record](integration-record.md) from "Post-performance
main merge (BP-R5, Claude INT-B1)" to the end; [completion matrix](completion-matrix.md) section
"Post-PERF dispositions"; the slice spec [BORROW-BASELINE-001](../../slices/BORROW-BASELINE-001.md);
plan §3 invariants in [borrow-final-plan](../../borrow-final-plan.md) (Sprint 1 changes no verdict).

The performance-to-borrow interaction analysis is the record's table "Post-performance re-anchoring
(Step 2)". It lists each claim with its old anchor, the landed owner change and an
unchanged/moved/flipped verdict. Every surface checks the rows that touch it.

## Surfaces

### 1. Census soundness and partition honesty (T1.1, T1.3, CP01–CP09)
- Entry files: `roadmap/assessments/borrow-baseline-001/census.json`, `census-join-provenance.json`,
  `roadmap/assessments/borrow-baseline-integration-001/probes/` (BP-R22), the census README and policy.
- Tests: `BorrowBaselineLedgerTests`, `BorrowBaselineReplayTests` (25-input collection),
  `BorrowBaselineReplayConsumer`/`Policy` classes.
- Matrix rows: T1.1, T1.3, CP01–CP09. Record sections: "Census re-anchoring", "BP-R8 … infrastructure
  collision" (BP-R9, census-pin fix), the BP-R22 entry.
- Check: no row is closed without executed observation, no wrong-code or internal-error mark, C33
  stays contract-unsound, Join(a) stays suspected, and the accounting is 552/283/388/164.

### 2. Gate tooling: the oracle, the mark policy and DenseParity (T1.4, R1–R7, CM15)
- Entry files: `src/Buk.Backend.Llvm/LlvmStorage.fs` (`declareOracle`, `leakTrap`, trap handler),
  `LlvmDeclarations.fs` (`requireAnchors`, `declarePartitionMode`), `LlvmLowering.fs`, `LlvmStartup.fs`,
  `src/Buk.Compiler/NativeBuild.fs` (`verifyDependencyInstrumentation`, `linkVerifiedFor`),
  `tests/Buk.Tests/NativeSupport.fs`, `tools/borrow-matrix.ps1` (`Get-NativeRunWitness`,
  `Get-SafeName`, `Get-SourceTree`).
- Tests: `RuntimeOracleTests`, `LinkReceiptTests`, `BorrowMatrixToolTests`, `DenseParityTests`,
  `NativeOutputParityTests`, the corpus (oracle on) and the borrow-matrix sample shards.
- Matrix rows: T1.4, R1–R7, CM15. Record sections: BP-R20, BP-R23, BP-R25, BP-R18 M1–M4, B(1),
  BP-R26, "PERF parity goldens".
- Check: poison, no reuse, canaries and unknown/duplicate refusals hold with the address index and
  region chains. Every runtime-controlled exit sweeps, and the leak trap keeps its precedence. Each
  partition proves its mode (ORC002/ORC003). No verifier or limit was weakened.

### 3. Benchmark methodology and truth repairs (T1.2, T1.6, CM01–CM05, CM08–CM11)
- Entry files: `roadmap/assessments/borrow-baseline-measurements-001/{methodology,calibration,gate-table}.md`,
  `tools/compile-scale.ps1`, `src/Buk.Mir/MirSummaryScheduler.fs` (`CountPass`, `applyPrecomputed`),
  [truth reconciliation](truth-reconciliation.md), `status/language-capabilities.json`.
- Tests: `BorrowBaselineMeasurement` category, `SummaryProductionTests`, `MirQueryFamilyTests`
  ("summary inference and component size counts are job independent under speculation").
- Matrix rows: T1.2, T1.6, CM01–CM05, CM08–CM11. Record: "Step 2" rows on measurements, M2,
  numeric policy (mirWork 5,344,379 exact).
- Check: counts stay a function of the serial schedule, every pre-PERF number counts as void, the
  BP-R10 ceiling rules hold, and the truth repairs cite only executed merged-tree evidence.

### 4. SOLVER dedicated (T1.5, T1.8, R8–R13)
- Entry files: `src/Buk.Mir/BorrowSolve.fs`, `BorrowAccesses.fs` (diff against `ef13ad251`),
  `roadmap/assessments/borrow-baseline-solver-evidence-001/`, `solver-repairs-001*.md|json`,
  `solver-overlap-reconciliation.json`.
- Tests: `BorrowRelationTests`, `DenseParityTests`, `BorrowBaselineProductionTests`
  (`BorrowBaselineExperiment`).
- Matrix rows: T1.5, T1.8, R8–R13. Record: Step 2 rows "Borrow solver facts", "Raw contracts",
  "C05 / C20 … MIR051".
- Check: the solver diff changes no verdict, the raw assertions are exact, and the C05/C20 labels and
  the separate MIR051 row are honest.

### 5. CONTRACT dedicated (T1.7, T1.9, T1.10, CM06, CM07, CM12–CM14)
- Entry files: `tests/Buk.Tests/BorrowBaselineContractTests.fs`, `tests/corpus/{run,fail}/borrow-baseline/`,
  `roadmap/assessments/borrow-baseline-contracts-001/`, `language/arrays.md`, `language/borrowing.md`,
  `development/decision-log.md` (BB1–BB3, INSTRUMENTATION-ANCHOR1).
- Tests: `BorrowBaselineContract`, `BorrowBaselineCapture`, `CallableIdentity` categories.
- Matrix rows: T1.7, T1.9, T1.10, CM06, CM07, CM12–CM14. Record: Step 2 "Diagnostic snapshots, C28";
  truth reconciliation "Post-performance execution".
- Check: diagnostics are deterministic across routes, the C28 verdicts hold, the language-text
  repairs match executed behaviour, and BB1–BB3 stay proposed and owner-only.

## Personal re-derivation: one census row per reviewer

Run from a clean checkout of the candidate, after `pwsh ./tools/buk.ps1 build` and `grants`. Derive
the row's kind, partition, open gaps and today's outcome yourself, then compare with `census.json`.

| Reviewer | Row | Command |
| --- | --- | --- |
| 1 Census | `fallible-join/a/p-let` (Join(a), suspected) | `pwsh ./tools/buk.ps1 test -Filter "Category=BorrowBaselineReplay"` (its record in the replay evidence) |
| 2 Gate tooling | `claim/C33/c1` (contract-unsound, oracle) | `pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~C33 original probes retain contract unsoundness"` |
| 3 Methodology/truth | `integration-observation/BP-R22/holder-from-scratch-MIR062` | `pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~BP-R22 census probes"` |
| 4 SOLVER | `claim/C04/T1a` (raw duplicate loan) | `pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~C04 raw duplicate loan with access throws"` |
| 5 CONTRACT | `member-observation/CONTRACT/C28/conditional-reborrow-live` | `pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~C28 source probes retain today's corpus verdict"` |

## One bounded benchmark per reviewer (run after D on the final candidate)

These are single workloads at `-Repeat 1`, taken from the calibrated set in the measurements
methodology. Run them through the exclusive wrapper, which holds both machine-wide heavy slots
(`pwsh -NoProfile -File F:/Buk/.buk/orchestration/borrow-programme/tools/heavy-exclusive.ps1 -Command "…"`),
with no processor cap, only inside a quiet window the coordinator announces. Record the process
population and CPU noise before and after, then compare against D's gate table (BP-R31 F4; the
earlier `heavy.ps1 -Slots 1` wording held only one of the two slots). **Run after D on the final
candidate.**

| Reviewer | Command |
| --- | --- |
| 1 | `pwsh ./tools/buk.ps1 scale -Workloads borrow -LoanCounts @(32) -SummaryMembers @(8) -Repeat 1 -Seed 1 -SkipRust -Output .buk/review/r1-borrow` |
| 2 | `pwsh ./tools/buk.ps1 scale -Workloads borrow -LoanCounts @(64) -SummaryMembers @(2) -Repeat 1 -Seed 1 -SkipRust -Output .buk/review/r2-borrow` |
| 3 | `pwsh ./tools/buk.ps1 scale -Workloads pathology -PathologyStatements 2000 -Repeat 1 -Seed 1 -SkipRust -Output .buk/review/r3-pathology` |
| 4 | `pwsh ./tools/buk.ps1 scale -Workloads borrow -LoanCounts @(8) -SummaryMembers @(32) -Repeat 1 -Seed 1 -SkipRust -Output .buk/review/r4-borrow` |
| 5 | `pwsh ./tools/buk.ps1 scale -Workloads bsum -Repeat 1 -Seed 1 -OrdinaryBuilds -SkipRust -Output .buk/review/r5-bsum` |

## Still to come (not part of this early review)

- **C**: re-merge BUILD-RUNTIME-PATCH-001 after it lands (`git merge --no-ff origin/main`). Builds
  meanwhile use the cached restore; `NuGetAudit` has not been disabled.
- **D**: the gate table under BP-R10/R11/R14 (N=5, quiet window, every timed run through
  `heavy-exclusive.ps1`, no processor cap)
  on the post-C candidate, published as `roadmap/assessments/borrow-baseline-001/gate-table.md`. It
  includes the paired normal/oracle suite row (BP-R10(c)) and the C11 known exceedance (BP-R10(a)).
- **H**: `test -Affected` pre-check on PRECHECK GO, then READY. Reviewers recheck the C/D delta on
  the final candidate.
