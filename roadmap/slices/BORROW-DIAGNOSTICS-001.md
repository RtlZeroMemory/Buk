# BORROW-DIAGNOSTICS-001: Source-owned borrow diagnostics

Implement the remaining G7B diagnostics under the 6 October 2026 assignment
`sol-prompt-07-diagnostics.md`. Preserve source verdicts except for the two
assigned invalid closure bodies, which must receive source admission errors
before the independent HIR invariant. Deliver one reviewed PR; no merge.

Canonical owners: [borrowing](../../language/borrowing.md),
[ownership](../../language/ownership.md), [callables](../../language/callables.md),
[effects](../../language/effects-capabilities.md), BA/BF decisions, and
[G7](BORROW-FIX-ROUND-001.md#g7-diagnostics-wave-5-medium-p3).
The [finite manifest](../assessments/borrow-diagnostics-001/manifest.md)
freezes the implementation and evidence scope.

Production owners are MirSourceDiagnostics, BorrowDiagnostics, MIR
materialization/source origins, FunctionApplications/DeclarationCompletion,
FunctionSummaries/Effects, and the closure binding/exit producer actually reached.
No new public semantics, verifier weakening, retirement timing change, or
structure-followup work is included.

Checks: exact-base whole matrix snapshot, focused cases and added-input base
supplements, one combined corpus/borrow-smoke/architecture/diagnostic batch,
v2 store/whole comparisons, genuine published-artifact origins, and structural
harness checks. Three independent semantic, architecture and outcome reviews.
No full suite or generated triples; unresolved historical records retain owners.
