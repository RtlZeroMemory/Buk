# G11C review (b) code, round 1 (on 37ecbcb5)

Reviewer: buk-reviewer (Opus 5.5, medium). Recorded by the finisher from the writer's HANDOFF summary; the
reviewer's full text was not saved by the writer. Probes: `F:\Buk-worktrees\borrow-fix-g11c-scratch\review-b\`.

Verdict: BLOCKED.

- F1 (blocking, leak): a view struct with an owned field was moved into a carrier and its owned part was never
  dropped (`review-b/probes/m4/w1-viewstruct-owned-look-const.buk`). Fixed: `borrowedMoveOnly` requires
  `not (requiresCleanupWith true typeId)`; the probe is back to the base's fail-closed MIR046 (base parity).
- F2 (blocking): the carrier predicate was a narrow type whitelist. Fixed: it is `carriesView`-based.
- F3 (minor): `retires` was inferred from the value shape. Addressed by the finisher: `retires` now also requires
  that this operand's sequencing created a carrier (the `resultCarriers` count).
- F4 (minor): comments. Backlog.
- FactProducerGate passed on 37ecbcb5.
