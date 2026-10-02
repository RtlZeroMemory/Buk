# Review: BORROW-FIX-G3B2, surface (a) rules and soundness
Reviewer: claude-opus-5-5/buk-reviewer (agent adf5aa55387e6ee1d). Candidate bf2f7068 on 48d4e03f.
Verdict: blocked (no unsound acceptance; new false rejections outside the guardrail).

- F1 [major, blocking: guardrail false rejection] BodyBinding.fs `residualCleanup` required exact cleanup of every case's MustDrop fields, including the selected case's, where MIR (`remaining`, MirLowering.fs 1220-1243) needs it only for the non-selected cases when payload patterns are irrefutable. Newly SEM166, accepted 42 on base: a01 `MkO() is .Some(p)` on Option[Pair], a03 user union `is .Has(p)`, a12 `for p in g` over an iterator of Option[Pair], b06 `is not .Some(p)`. Correctly newly rejected (MIR055 on base): a02 `is .None` on Option[Pair], a05 generic `Maybe[Pair] is .Nothing`. Probes: F:\Buk-worktrees\borrow-fix-g3b2-scratch\review-a-r1\{p,q} with reports new2, base2, qnew, qbase.
- F2 [minor] the residual admission is restated in the binder instead of one shared owner (backlog).
- F3 [minor] BooleanTests transitive-residual test no longer pins MIR055 (backlog).
- Checked, no finding: u02/u03 observable, a06 refutable copy payload, d01 single Close, a07 while-is, a08, a10, a11, a09/b05 match all arms consume, a13 for over Option[Cell]; all three SEM166 call sites run after SEM170/SEM207; catch and take-parameter probes match base; closure SEM170 change (b01 SEM169, b02 accept, b03 SEM170) and BlockClosureTests HIR046->SEM170 correct.

Lander resolution: F1 fixed (selected case taken by irrefutable payload patterns is exempt, as MIR's `remaining`); a01/a03/a12/b06 added as accept cases r01-r04, a02/a05 as SEM166 cases r05/r06.
