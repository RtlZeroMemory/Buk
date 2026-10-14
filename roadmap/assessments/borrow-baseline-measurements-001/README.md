# Borrow baseline measurement member

Provisional source implementation for
[BORROW-BASELINE-MEASUREMENTS-001](../../slices/BORROW-BASELINE-MEASUREMENTS-001.md).
L10 has executed focused compiler and compiler-free harness qualification.
Native workload measurements, performance gates and numeric freeze remain
pending the settled post-PERF integration candidate. Source generation alone
establishes bytes, not materialized loans or runtime behavior.

The starting commit is `f542889c50698bcf42873b74bb2dd5ba39918eeb`, tree
`c01502c169d941a9742deec307f39015dfa36c8f`. BR24 authorized one explicit dependency
merge: SOLVER commit `a269bfef0f9746bfd4e259628bbfe70f8805d3e8`, tree
`0e5fbf48f151f52f5ed3b90a7523b93c6b44aee4`, preserved by merge commit
`9628cbd3e7a662dbb67be9f81f5eaf587595345c`. This is dependency provenance, not
measurement execution evidence. INT integrates SOLVER independently first.

Read [methodology.md](methodology.md), [gate-table.md](gate-table.md),
[completion-matrix.md](completion-matrix.md), and
[source-fixtures.json](source-fixtures.json). Cardinalities below are provisional
executed producer facts; numerical performance measurements and budgets remain
pending until actual post-performance INT execution/review.

The first focused run at `243f6f42c0791a2eae2c1b7172ee6496dc2583b3`, tree
`a409ffffd020a06caf6973c92b9cb31abe2973cb`, executed 53 tests: 29 passed and
24 failed with SEM041 because the generated type name `View` is reserved.
The generator and all 24 pins were repaired together to `BorrowScaleView`.
The affected-only rerun at `542a04d09581e98f8f0d3f6730be4e5a1017ad62`, tree
`b7a34585e762c507264a4246f5a3c22eb5092604`, passed 24/24 with zero skipped.
Both runs retain authentic TRX/logs and 77 stable pre/post source, driver,
selected R2R host/compiler/client and separately loaded test-IL artifacts.
The unchanged 29 passing summary tests were not repeated; this is not a
combined 53/53 claim for the repaired tuple.

The 15 loan cases observed actual L=0/1/8/32/64. Live and distinct-root shapes
have maximum live width L; nonempty sequential cases have width 1. Distinct-root
cases have L roots; nonempty shared-root cases have one. All observed
SameAuthorityLoans and DisjointLoans counts are zero, so distinct backing roots
do not establish an explicit Disjoint relation. The eight summary cases check
actual scheduler histograms and Verified member states: rings contain one
recursive component of size 1/2/8/32; chains contain only singleton components.
The live-write twin rejects with SEM202. Native exit 42 has not been exercised.

The first harness attempt at the repaired focus tuple failed when an existing
failure-envelope hash mock outlived its intended scope. Commit
`127a9f7029796e734954bb01f06096de52d8c773`, tree
`974120ada4c203a915c0b75054bdfb811eba0e45`, confines that complete mock/cleanup
block to a child scope. `harness-test` without `-WithCompiler` then passed,
including all 24 generator/pin comparisons and negative/boundary selftests.
Its Administrator-only file-symlink check was skipped as recorded in the log.
Temporary fixture train/S3 logs are harness tests, not repository receipts.
See [validation identities and artifacts](evidence/validation.json) for the
separate attempts and final check outcome. Public evidence is retained with
assessment-local `-text` attributes; committed blobs preserve its exact bytes.

The first check at `48d197b637c7f8239b9759073b20f7e0c0272761`, tree
`93d435702c97a26053f699dc6d3bf5af5d52309d`, passed 32/33 architecture-gate tests;
the added counter bookkeeping grew nested `solve` to 62 lines, above its
60-line limit. The sole existing component-pass call and counter updates moved
to `inferPass`, preserving evaluation order and work charges; `solve` is now
54 lines. No allowlist or verifier changed. At
`bb83a7749a594770432a84027187f355a0fba934`, tree
`e8caea6d18f1641b8cc523a2eb7b32531081e0d7`, the incremental build and supported
R2R preparation passed, the changed producer's summary selection passed 37/37,
and check passed with 33/33 architecture-gate tests and zero skipped. Both runs
retain 77 stable pre/post artifacts. The unchanged loan and harness surfaces
were not repeated for this F# counter refactor. The final evidence-only commit
does not relabel earlier observations as executions of its newer Git tuple.

The original checkpoint's only executed preparation was compiler-free source generation: PowerShell's
AST selected the existing `Get-BorrowWorkloadSource` definition, which wrote
23 LF/UTF-8 fixture pins and one write-conflict twin. No compiler was invoked.
The original fixture manifest hashed those bytes. L10 subsequently proved
generator/pin equality and production input/solution facts separately. The two
obligations are distinct.

Compiler-free consumer inspection after `e0a41365` found that the reused
`PrimitiveParity.caseSession` parses corpus headers. The generator and all
24 pins were repaired by ordinary source edits to add `// corpus: check`, and
the manifest hashes were refreshed. These are edited source-preparation bytes;
no second AST-extracted generator execution or generate-only command was added.
The existing L10 harness-test subsequently established generator/pin byte equality.
The old unexecuted checkpoint remains in history.

The [calibration contract](calibration.md) separates Sprint 1 numeric budget
setting from Sprint 2 generator/reference/mutant qualification. It records exact
existing selections, absent or conditional controls and the limits of each proxy.
No measurement or reviewed inapplicability is invented by that research.

Reviewer entry points are `New-BorrowPrograms`, `Measure-Pathology`,
`Get-PathologyTelemetrySummary`, `Assert-ColdFixtureRoute`, the real
`MirSummaryScheduler.produceWithBudgetAndWork` component loop, the added
`BorrowBaselineProductionTests` measurement methods, and the added
`SummaryProductionTests` SCC theory.

Post-performance correction (BP-R31 F7): the telemetry summary function is
`Get-TelemetrySummary` in `tools/compile-scale.ps1` (no `Get-PathologyTelemetrySummary`
exists). After the PERF-PARALLEL-001 merge, the component pass counting described above as
`inferPass` lives in `MirSummaryScheduler`'s `SolveEnv.CountPass`; speculative solves count
privately and add only when applied (`applyPrecomputed`), and component sizes are counted once
over the schedule. The `inferPass` narrative above and `evidence/validation.json` are historical
and stay as recorded.
