# Review: G10B finisher 4 repair (b415031d), rules and code
Reviewer: claude-opus-5-5/buk-reviewer (medium). Verdict: clear.

- Soundness: with AllocationBackingOnly=false the borrow recovery equals main's (carriesBacking = canCarryView,
  undescribedBacking [] and the Retain/Weak/Upgrade push guarded). An allocation-backed type outside BorrowTypes
  holds no view (BorrowTypes is borrowReachableTypes), so it carries no borrow loan of an argument; backing stays
  with recoverAllocationBacking. No counterexample found. Matrix g10b on the repair build: ok 45, known-failure 11.
- Newly accepted g10b-collect-shared-claim-valid and g10b-loop-shared-claim-valid: valid (owned claim, no view,
  cleanup order and claim release correct, exit 42).
- Code: one owner (carriesBacking chooses by mode), dead alias removed, no fail-open arm; retention and changed
  captures keep canCarryLoan consistently.
- minor: `canCarryBorrow` names a different gate in BorrowRecovery.fs:1347 and BorrowForwarding.fs:52.
- minor: BorrowRecovery.fs:477-482 doc says a raw pointer's loan reads canCarryView; true for forwarding only (the
  recovery's MirPointerRead arm reads carriesBacking).
