# Backlog BORROW-FIX-G4B2B5 (non-blocking; one line each)

- Lander: a mutating storage member through a BA10 exclusive alias (`if h.L is .Some(x) { x.Add(42) }` under a var holder) is rejected ("List.Add requires a mutable list"); base gave SEM039. Exclusive aliases could admit it; follow-up (scratch probe `F:\Buk-worktrees\borrow-fix-g4b2b5-scratch\lander1\p5.buk`).
- Lander: `whole-alias-reassigned-valid` (`var s = h; s = Holder{other}; W2(s.Span, h.Span)`) is a lost acceptance (false SEM125), marked known-failure; same solver limitation as `var s = h.Span; s = ...` on the base (a whole reassignment of a carrier does not end its old loans).
- Implementer 2: loop `let s = h` with `h` reassigned before the back edge stays SEM123 (`BodyState.finishLoop` counts retirements; needs path-sensitive availability at continue/break edges). Binder follow-up.
- Implementer 2: the four false SEM351 marks (addreserved-owned-temporary-valid, addreserved-view-temporary-valid, field-store-token-valid, field-store-product-valid) unchanged; plan in implementer 1's HANDOFF (git bdc885ea).
- Implementer 1: G4B2B5 code items not done: MirLowering `borrowedSource | _ -> true` explicit; one shared ResultRoot-source helper in BorrowCalls; linear `BorrowIssue.retainCarriedLoans`.
