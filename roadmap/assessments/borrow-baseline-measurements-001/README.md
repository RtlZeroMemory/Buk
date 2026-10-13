# Borrow baseline measurement member

Provisional source implementation for
[BORROW-BASELINE-MEASUREMENTS-001](../../slices/BORROW-BASELINE-MEASUREMENTS-001.md).
No compiler, format, build, test, check, benchmark or native process has run for
this member yet. Source generation alone establishes bytes, not materialized
loans, summary admission or runtime behavior.

The starting commit is `f542889c50698bcf42873b74bb2dd5ba39918eeb`, tree
`c01502c169d941a9742deec307f39015dfa36c8f`. BR24 authorized one explicit dependency
merge: SOLVER commit `a269bfef0f9746bfd4e259628bbfe70f8805d3e8`, tree
`0e5fbf48f151f52f5ed3b90a7523b93c6b44aee4`, preserved by merge commit
`9628cbd3e7a662dbb67be9f81f5eaf587595345c`. This is dependency provenance, not
measurement execution evidence. INT integrates SOLVER independently first.

Read [methodology.md](methodology.md), [gate-table.md](gate-table.md),
[completion-matrix.md](completion-matrix.md), and
[source-fixtures.json](source-fixtures.json). Every numerical measurement and
budget remains pending until actual post-performance INT execution/review.

The original checkpoint's only executed preparation was compiler-free source generation: PowerShell's
AST selected the existing `Get-BorrowWorkloadSource` definition, which wrote
23 LF/UTF-8 fixture pins and one write-conflict twin. No compiler was invoked.
The fixture manifest hashes those actual bytes. The harness self-test will later
compare generator output against those pins; production tests will separately
observe actual input/solution facts. The two obligations are distinct.

Compiler-free consumer inspection after `e0a41365` found that the reused
`PrimitiveParity.caseSession` parses corpus headers. The generator and all
24 pins were repaired by ordinary source edits to add `// corpus: check`, and
the manifest hashes were refreshed. These are edited source-preparation bytes;
no second AST-extracted generator execution or generate-only command was added.
The existing L10 harness-test must establish actual generator/pin byte equality.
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
