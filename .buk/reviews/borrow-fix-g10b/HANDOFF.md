# G10B hand-off (finisher 4, 2026-10-02): landed

- Regression fixed: NativeConcurrencyTests "Iterator Collect discharges each materialized resource" (false
  SEM125). Cause: G10B widened the borrow recovery (not only the backing recovery) to allocation-backed
  owners, so a Shared claim retained from `Next(change self)` borrowed the iterator and List mutator retention
  put that loan into `items`. Repair: `BorrowRecovery.carriesBacking` reads canCarryLoan (+ callables) only in
  the backing recovery and canCarryView in the borrow recovery (main's gate). Cases
  g10b-collect-shared-claim-valid and g10b-loop-shared-claim-valid (matrix + corpus run).
- Evidence: tests step 3,899/3,899 (corpus, smoke with all additions, gates); store 1,688 ok / 58 unsupported /
  89 marked / 0 wrong / 0 stale; compare vs 6dc0cfae classified in the commit message.
- Reviews: round 1 in review-round1-summary.md; finisher repair review in review-f4-repair.md (clear).
- Open: G10B2 (roadmap row), backlog-borrow-fix-g10b.md.
