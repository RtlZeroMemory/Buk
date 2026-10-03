# Review BORROW-FIX-G3B4 (c) tests and evidence
Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate head 01ad1a95 (tree 7e727060), base 8f05349f. Probes: F:\Buk-worktrees\borrow-fix-g3b4-scratch\rev-c-src, rev-c-1/3/5.
Verdict: blocked.

- F1 [blocking]: four corpus fail twins (w03p, md-replace-all-no-cleanup, md-replace-mustdrop-field, md-replace-nested-mustdrop) expect only SEM118 but the compiler also reports a cascade SEM170 on the source parameter; the matrix `SEM118|SEM170` hides it. Fix in the binder: a rejected with-update still consumes its source; tighten the matrix to `reject SEM118`.
- F2 [major]: fr27-return-take-with went from a located SEM118 (base) to MIR032 (candidate); the mark hides a new internal error. Same for a moved-MustDrop `return take t with {...}` (m-return).
- F3 [major]: rebuild consumers not covered and newly accepted (base SEM118, now 42): aggregate field, tuple, Option payload, straight-line assignment, closure capture of the result, rebuild inside a closure, `func take()` closure capturing the source. Correct rejections worth storing: reuse-after SEM117, change-param SEM207, field-source SEM118.
- F4 [minor]: retirement of a replaced List is not observable.
- F5 [minor]: `}func Make` on one line in w03-keep-field-closes-once.
- Checked: exactly-once counters observable (42/51); expected transitions match; twin headers match; each new rejection has a valid neighbour; loop known-failure honest.
