# BORROW-FIX-G4BR review round (one round; candidate 601c970f on 5fd8945d; all reviewers claude-opus-5-5 / buk-reviewer)

## review-a (rules and soundness): BLOCKED
- All 14 newly accepted programs confirmed sound (built and ran; List runtime traps on double free and leak).
- F1 BLOCKING unsound: Change parameter's token stored into a Take holder field, `is .Some(take t)`, then `Both(take t, change c)`: two exclusive tokens, exit 9 (base SEM207); root cause pre-existing in TokenReach carrier closure (owned tuple local form accepted on base). Probe rev-a\src7\x01-two-tokens-in-callee.buk.
- F2 BLOCKING ICE MIR056 (base SEM207): holder built from a Change parameter's token, then take pattern (rev-a\src7\x04-ice-ctor-write.buk).
- F3 BLOCKING ICE MIR055 (base SEM207): generic `GH[T] { F: Option[T] }` instantiated with a MustDrop type (rev-a\src11\r01-generic-option-mustdrop.buk).
- Checked with no finding: drop-once on nested/literal unmatched edges, `and` combinations, reassignment, defer (SEM155), closures, loops, guards (SEM126), roots.

## review-b (code): BLOCKED
- F1 BLOCKING: `isTakenFieldSubject` `| _ -> false` is an unlisted catch-all in a gated fact producer (FactProducerGateTests). Fix: carry a moved flag.
- F2 non-blocking: `ownedRoot` partly duplicates existing root predicates.
- F3 non-blocking: comment wording (`match take`), origin at MirLowering.fs:2649.
- HIR arm is a re-proved admission, not a weakening; no shape aliasing; MIR056 agreement; source points fine.

## review-c (tests): BLOCKED
- F1 BLOCKING: ICE MIR013 (base SEM207) for fall-through `if` with a second non-Copy case (`union Slot { Empty, Left(Token), Right(Token) }`) or a nested pattern `.A(.Some(take t))`.
- F2/F3/F4 non-blocking: missing consumer contexts and uncased acceptances; loose c3/h1 expectations.
- All mirrors match; x1 mark format correct; every required item present with a neighbour.

Full reports were delivered to the writer's session; probes under F:\Buk-worktrees\borrow-fix-g4br-scratch\rev-a, rev-b, rev-c.
