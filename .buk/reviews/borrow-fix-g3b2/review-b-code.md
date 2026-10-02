# Review: BORROW-FIX-G3B2, surface (b) code
Reviewer: claude-opus-5-5/buk-reviewer (agent a4fe92e8027f65ecc). Candidate bf2f7068 on 48d4e03f.
Verdict: clear.

- F1 [minor] binder `residualCleanup` (BodyBinding.fs ~2125) is a second copy of MIR's `validCaseFieldCleanup` (MirLowering.fs:167) / `cleanupCases`; agrees for concrete types (probes p2, p4 accept; p3 Choice[Plain] SEM166, MIR055 on base). Share one predicate (backlog).
- F2 [major, pre-existing, outside slice] MIR055 internal error on `Choice[T]` temporary in a generic body (`Make(take v) is not .Wanted(_)`, `match Make(take v) { _ => 42 }`), base and candidate; binder isMustDrop treats unconstrained T as not MustDrop (backlog). Probes review-b-opus1\p5, p7.
- F3 [minor] `exactCleanup` maps Error to false; `completeOwnerPattern` maps it to true (backlog).
- Checked, no finding: no gate-counted catch-all (BoundPattern is not guarded); BodyBinding.fs/BodyState.fs not in the size-ratchet list; `irrefutablePattern` hoisted not copied; `validateFallthroughTakeParameters` replaces the inline filter; test expectation changes lose no coverage (MIR055 covered elsewhere); no FS1182 risk.
