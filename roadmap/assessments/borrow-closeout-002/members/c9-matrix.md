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
| diagnostic/g4b2b3-fail-change-param-aggregate-unlocated | `MirLowering` match arm lowering: a non-block arm value is its own source point | SEM202 @ 14:97 (the `F(change h) catch` expression) | SEM202 @ 14:122 (`W(e.Span)`) | corpus header `fail/memory-safety/g4b2b3-fail-change-param-aggregate` | implemented |
| (moves of the arm-point repair, attributed to the row above) | same | `fail/memory-safety/shared-downgrade-match-binding-write` SEM202 @ 13:5; `g10-stable-owner-union-payload-take` 3 x SEM202; `g4b-y6-option-match-take-drop-read` 2 x SEM202 | 13:35 (the arm value); + SEM202 @ 24:234; + SEM202 @ 22:214 (an arm's move, formerly folded into the statement's location, is its own located report of the same unnamed place; codes and verdicts unchanged) | the three corpus headers | implemented |
| diagnostic/defer-reset-primary-span | `MirLowering` sequence end: a scope end that runs a `defer` is a source point at that `defer` (`deferOrigins`); exits (`return`, `break`) keep their own point | SEM202 primary and activation at `let borrowed = Borrow(cell);` (350:28) | primary and activation at `defer { Reset(change cell); }` (381:29); borrow-issued stays at the `let` | ExplainBorrowGoldenTests `defer.json`/`defer.txt` re-captured (only those two; diff is the activation/primary location) | implemented |
| diagnostic/thread-scope-spawn-loan-origin-unnamed | `MirSourceDiagnostics.conflictDiagnosticsWith` reservation branch: the reservation's issue point is the start call | "'left' is changed here while a structured child's reservation of it is still live" / related "'left' is borrowed here" | "'left' is changed here while the structured child started by the call to 'Spawn' still reserves it" / related "the call to 'Spawn' starts a structured child that reserves 'left' here" | ThreadScopeNativeTests/ThreadScopeCaptureNativeTests SplitAtMut cells, ThreadBoundaryTests (2), WitnessDiagnosticTests reservation test | implemented |
| diagnostic/bp-r255-replace-span-payload-escape-wording | `MirModel.BorrowEscapeDestination.ReturnFromUntracedView` (new), `BorrowExports.authenticateReturn` (loan left on a non-parameter view/token local), renderer | SEM351 @ 13:5 "a borrowed value in 'Swap' escapes through this return, which outlives 'span'" | "a borrowed value in 'Swap' is returned here, but it is read out of 'span', and bukc cannot trace it to an input the function's result relation lists" / "list every input whose values may reach this return in the result relation (`backed_by(result, <source>)`), or return an owned value" (all four replace-span-payload pins) | CorpusDiagnosticTextTests (put-before) | implemented |
| backlog/DQ-14 | binder: `BodyState.retiredUse`, `ArgumentBinding.retireExplicit` (records the taking argument), call argument binding in `BodyBinding` (scoped per call); shared text `CallAuthorityText` (Diagnostics.fs) also used by MIR's SEM125 | `Pick(take bx, bx)`, `Pick(take bx, take bx)`: SEM117 "binding 'bx' was retired"; `Pick(bx, take bx)`: SEM125 | SEM125 in all three, one text ("conflicting call authority: the arguments of this call use 'bx' at the same time, ..."), binder form with a related span at the taking argument; a use after the call stays SEM117. Decision CLOSEOUT-C9-ARGRETIRE1 (the one allowed code move) | BorrowDiagnosticTests "a binding taken by an earlier argument is the call's conflicting authority"; corpus `fail/diagnostics/dq14-{take-then-look,take-then-take,look-then-take,take-then-use-after-call}`; matrix `tests/borrow-matrix/diagnostics/take-then-look-current` re-pinned SEM117 -> SEM125 (census: CO-INT applies the code move) | implemented |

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
