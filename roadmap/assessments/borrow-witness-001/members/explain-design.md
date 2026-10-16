# EXPLAIN design note (T3.6, EXPLAIN-BORROW-QUERY-001)

**Today.** Two borrow explanation routes, both re-solving outside the build:
(1) `SemanticOperations.explainBorrowRequest` (`Service.explainBorrow`, text) -> `CompilerSession.BorrowDiagnostics`;
(2) `CompilerSession.Explain "borrow"` (CLI `bukc explain borrow`), which calls
`Pipeline.borrowConflictsWithWork` twice (explanations, then `borrowDiagnostics`). Both reach
`MirAdmission.boundaryConflicts`: its own `AllApplications` materialization and boundary-loan program, and
`body.CanonicalDisjointFunctionId` for every function. The build verifies SemanticGeneric through
`MirVerification.verifyScopedWithStructures` over `effectiveFunctions` (ReachableApplications), each
function as its `Verified(function)` product (`MirFlowVerification.verifiedFunction`), whose rejection
already carries that function's `BoundaryWitnesses` from the same `verifyBoundaryLoansObserved` call.
Route (2) refuses source dependencies (SVC007) and composite packages (SVC017); route (1) does not.

**Target.** One producer, one renderer:
- Producer: SemanticGeneric verification itself. An admission entry (`MirAdmission`, same
  `verifyScopedCore` under the session's families) returns every function's outcome in DS1 canonical
  order; the build keeps taking the head. Witnesses are the rejections' `Borrows`, located by
  `BorrowDiagnostics.locate` (WITNESS's T3.1 model).
- Renderer: only the `borrow` handler of `CompilerSession.Explain`. `Service.explainBorrow*`,
  `CompilerSession.BorrowDiagnostics` and `MirAdmission.borrowConflictsWithWork` are deleted; tests migrate.
- Accepted functions' products are reused after a build (zero computes); rejected ones stay transient (R95).

**Owned functions in shared files.** `CompilerSession.Explain` (borrow branch) and `borrowDiagnostics`;
`SemanticOperations.explainBorrowRequest`/`explainBorrow` (deleted) and the `semanticExplanationInSession`
guards for subject `borrow` only; `MirAdmission.borrowConflictsWithWork`/`boundaryConflicts` (borrow half);
the result shape of `MirVerification.verifyScopedWithStructures`. Nothing in `CanonicalFixes`; in
`MirSourceDiagnostics` only calls; the code-argument dispatch of `explain` is DIAG's (BP-R95).

**Contracts needed.** WITNESS: the T3.1 `SourcedBorrowConflict` shape, and whether the unwitnessed
conflicts T3.1 now reports arrive as `Borrows` entries of the same rejection.

**Risks.** (a) Domain: unreachable non-concrete applications are explained today but never verified by
the build (Q1). (b) Canonical-disjoint: at SemanticGeneric the id set is the singleton, so the routes
should agree; proved by test, not assumed. (c) Dependencies and composite packages (Q3). (d) Ranges are
package offsets (F5, Q2). (e) Verdicts: none move; diagnostics never feed admission.

**KILL.** If the full-domain golden cannot be met by the verifier's set and the extra applications cannot
be demanded through the existing families, stop E6 (today's route stays) and report with the fixture.

**Evidence.** New `ExplainBorrowGoldenTests` (affinity rule), counter tests in a retained workspace,
two-mode focused runs, borrow-matrix sample, job-count parity, pricing N>=5.
