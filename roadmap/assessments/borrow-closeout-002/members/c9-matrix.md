# BORROW-CLOSEOUT-002 C9: explain and diagnostics quality (completion matrix)

Member C9 of [BORROW-CLOSEOUT-002](../../../slices/BORROW-CLOSEOUT-002.md#c9-explain-and-diagnostics-quality-witnessdiagexplain-area).
Branch `slice/borrow-closeout-002-c9-001`, merge base integration `f275c0b8d`. Kind: diagnostics only; no
verdict moves (accept/reject and codes identical) except the DQ-14 row, which has decision CLOSEOUT-C9-ARGRETIRE1.

## Rows

| Row | Owner function | Before | After | Pin | State |
| --- | --- | --- | --- | --- | --- |
| diagnostic/bp-r232-reborrow-escape-wording | `MirModel.BorrowEscapeDestination.BackingNotKept` (new case), `BorrowForwarding` BP-R232 producer, `MirSourceDiagnostics.ruleDiagnosticsWith` | SEM351 @ 11:53 "'x' in 'Main' escapes into storage, a result or a failure, which outlives 'b'" / "return or store an owned value instead of the borrowed one" | SEM351 @ 11:53 "a value borrowed through 'x' in 'Main' is used here, but it needs the allocation backing of 'b', which bukc cannot track through 'x'" / "read the value through 'b' directly, or move it out of 'b' before borrowing it" | BorrowDiagnosticTests "a reborrow that loses its backing names the backing, not an escape" (`fail/borrow-core/bp-r232-var-holder-box-get-is`) | implemented |
| diagnostic/sem351-heap-local-names-allocator-as-source | `MirSourceDiagnostics.ruleDiagnosticsWith` (BorrowedResultEscape: an allocator source is no source) | "'t' in 'Fill' escapes into 'l', which outlives 'storage'" (+ related "'storage' is declared here"); "'m' in 'Build' escapes into 'l', which outlives 'storage'" | "'t' in 'Fill' escapes into 'l', which outlives what it borrows from"; "'m' in 'Build' escapes into 'l', which outlives what it borrows from" (no allocator related span) | BorrowDiagnosticTests "a heap-owned local's escape does not name its allocator as the source" (bp-r271-closure-heap-span-escape, carried-loan-look-list-element-stored-callee-local); probe `roadmap/assessments/borrow-final-integration-001/probes/sem351-heap-local-direct-store.buk` renders the same | implemented |
| diagnostic/j-renderer-pins-removed | `RelationDescriptorError.describe` (J-1), `MirSourceDiagnostics.contractDiagnostic` (J-5), `functionNameIn` (J-6) | no pin since BP-R192 | text pinned on live cases | CorpusTests `CorpusDiagnosticTextTests` (restored): `fail/diagnostics/j1-stated-exclusive-pair-conflict` (SEM201 @ 7:1, new), `fail/borrow-joins/callable-owned-for-borrowing-reading` (SEM359 contract side "the callable's environment", absent "captured environment"), `fail/diagnostics/j6-internal-producer-named` (SEM358 @ 10:92 names the `internal func` 'Make', absent "a closure", new) | implemented |
| diagnostic/bp-r144-per-arm-forged-input-pins | `BorrowSolve.solveBoundaryLoans` unlocated suspension arms | no per-arm pin | each arm pinned with a forged demand at an absent point: ContextRequirement send -> UnprovenCrossingRequirement send naming the place root; NoSuspend, RetainedSharedBacking -> UnwitnessedBorrowConflict; ClosureEnvironment, ErasedSelectableDispatch -> refused by the solver as invalid input (no rule) | BorrowRelationTests "an unlocated suspension demand is reported by its own arm" | implemented |

## Spec extras

| Item | Owner | Before | After | Pin | State |
| --- | --- | --- | --- | --- | --- |
| `compiler/diagnostics.md:140` journal ids | doc | "(the owned-payload ceiling, BP-R228) ... (decision FR1, FAIL-EXIT1, BP-R245)" | decision ids only (FR1, FAIL-EXIT1); row names the new ceiling text | truth | implemented |
| SEM358 under an empty failure set (rev-final-s2 r2 N2) | `MirModel.FailOutsideStatedRelation` gains `ownedCeiling` (stated failure facts empty, `BorrowExports.verifyStatedFailureExit`); renderer | "this fail in 'F' borrows from a source outside the function's stated failure relation" | "this fail in 'F' fails with a borrowed value, but 'F' states no failure relation, so its failure payload must be owned" / "fail with an owned value, or state the borrow on the function: `borrows(failure, <source>), backed_by(failure, <source>)`" | BorrowDiagnosticTests "an input payload under the empty failure ceiling is SEM358 with the failure facts as advice" | implemented |
| SEM170 suspension advice for generic `take a: List[T]` (N3) | `PatternBinding.exitEdgeDiagnostic` | suggested `use retained = take a;` | closed by C6 (advice offers `use` only for a registrable type) | C6 `OwnershipPrecisionTests` advice test (c6-matrix row C3) | closed by C6 |
| F11 failure-payload shorthand | decision log | - | proposal CLOSEOUT-C9-FAILREL1 (language change; not implemented) | - | proposed |

## EXPLAIN E13 (residual/explain-e13-pricing)

Command (one, committed): `pwsh -NoProfile -File roadmap/assessments/borrow-closeout-002/members/c9-e13.ps1 -Rounds 7 -Out <json>`
from the worktree root (ExplainPricingTests in `tests/Buk.Tests/ExplainBorrowGoldenTests.fs`: per workload one
untimed warm-up of each route, then 7 interleaved rounds of fresh `explain borrow` and build-then-explain on one
retained session, both through `createSession` + `explainWithRepairs`; documents asserted equal each round; current
thread managed allocations per step). Without the environment it runs one smoke round in the suite.

Indicative pass (machine not quiet; other writers running), medians of 7, sample
`c9-evidence/indicative-1.json`, summary `c9-evidence/indicative-1.summary.json`:

| Workload | Fresh ms | Build ms | Explain after build ms | Fresh bytes | Explain after build bytes |
| --- | --- | --- | --- | --- | --- |
| composite | 58.38 | 48.04 | 16.18 | 5,765,080 | 2,987,200 |
| generic-reachable | 136.82 | 52.60 | 98.36 | 19,197,568 | 15,380,912 |
| kernel-closure | 453.01 | 400.39 | 255.88 | 118,569,376 | 73,006,480 |
| two-functions | 43.73 | 37.79 | 24.85 | 7,217,800 | 3,837,584 |

Reading: explain after a build costs 37-72 % of a fresh explain in time and 52-80 % in allocation; the build's
instantiated MIR is not what explain needs (explain reads SemanticGeneric witnesses), so build + explain exceeds a
fresh explain. E8's counters (equal work, zero accepted recomputes) stand. The gate (quiet) run is CO-INT's, once,
at code freeze (CO-R61).
