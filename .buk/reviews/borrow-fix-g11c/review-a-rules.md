# G11C review (a) rules and soundness, round 1 (on 37ecbcb5)

Reviewer: buk-reviewer (Opus 5.5, medium). Recorded by the finisher from the writer's HANDOFF summary; the
reviewer's full text was not saved by the writer. Probes: `F:\Buk-worktrees\borrow-fix-g11c-scratch\review-a\`.

Verdict: BLOCKED.

- F1 (blocking, wrong code): an exclusive subslice wrapped in an Option, a tuple or a union result in a non-last
  argument was still accepted beside a later change of its root (`review-a/src1`). Fixed: the carrier covers every
  borrowed MoveOnly result without cleanup (`borrowedMoveOnly`); cases `carrier-*-change`.
- F2 (blocking, lost acceptance): an aggregate holding the carrier (`.Some(carrier)`, tuple, struct literal) was a
  self-conflict SEM125. Fixed in `BorrowArguments.carriedFacts` (invoke-result carriers are created facts).
- F3 (minor): diagnostic wording (the SEM202 text names the callee, not the carrier). Backlog.
- Confirmed: the `excl-later-read` rejection (its let twin `excl-let-later-read` is rejected on the base) and the
  `i22-nested-subslice` acceptance (MIR061 -> accept 42).
- Found newly accepted programs, correct by the rules: `review-a/src6/catch-ctrl.buk` and
  `review-a/src8/catchl-ctrl.buk` (false SEM125 on the base for a catch-wrapped argument beside a change of an
  unrelated array). Stored as `excl-catch-result-control` and `excl-catch-subslice-control`.
