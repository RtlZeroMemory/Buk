# Review d: BORROW-FIX-G3B4 delta since reviews a, b, c (rules + code + tests)

Reviewer: claude-opus-5-5/buk-reviewer (medium effort), agent ac672de772f804ff8.
Candidate: base dd7845e9, head 93bb11f5 (slice/borrow-fix-g3b4-wip3), delta `git diff 1868e9af~2 93bb11f5 -- src language`.
Probes: F:\Buk-worktrees\borrow-fix-g3b4-scratch\rev-d-*.

Verdict: blocked (F1, tests only); the F#/semantic delta is sound.

## Findings
- F1 [blocker, fixed by the writer] fr27-generic-two-mustdrop (matrix + corpus twin) gave SEM095 on a tree with G3C's
  `requires T: MustDrop`; fr27-generic-may-panic-mustdrop's MIR055 mark was stale (SEM095). Rewrite with the bound and
  `return take t with {...}`: 52 and SEM170 (p25, p26). With the bound, `let d = take t with {...}; return d;` is SEM166.
- F2 [minor] The comment on `| _ when value.Kind.IsBoundMatch -> Ok value` (BodyBinding) said "explicit take"; the arm
  also covers an implicit MustDrop transfer of a match result (sound: p01 71, as main). HANDOFF wording stale.
- F3 [minor] No stored user `take match` with a MustDrop result; p18 (generic `take match` over One[T], T: MustDrop,
  Handle and List) gives 71, main MIR032: a good regression. p03 (71), p06d (162) further candidates.
- F4 [pre-existing, fix-round] MIR032 internal error when a MustDrop field of a Look parameter is a match-arm result
  (`return take match f { true => b.H, false => b.H, }` with b a Look Box2): binder admits, MIR catches (rev-d-src
  p17_1, p17_2); identical on main 98fa6cdf.

## Checked with no finding
- New bind arm sound for MustDrop and non-MustDrop: BoundTransfer(false, None, x) of a non-local is transparent to every
  HIR consumer (HIR027, HIR047, HIR048, TokenReach, BorrowedFacts, Authority); no verifier weakened. Runtime: p01/p03 71,
  p06d 162 (= main), return-take-match-temporary 42 (main MIR032), fr27-return-take-with 42, p11 42 (main SEM118).
- Only user `match` and the with-update single arm produce BoundMatch; catch handlers are wrapped in BoundCatch; `is`
  is Copy Bool.
- Fact-producer gate: siblings are syntax constructors; not flagged.
- Source order: rank/early/late split correct (order-source 23, order-copy-reversed 12, early reads 42, p08 51, p20/p22).
  Late read SEM118 (also `change c` p07, capture p10), late span read SEM202 at MIR (p21), late transfer+exit SEM173,
  early `take c` SEM117.
- Exit paths: fr27-fail-exits 26; may-panic-replacement 42; moved-mustdrop-may-panic SEM170.
- Transfer first: md-replace-* and w03p emit exactly one SEM118, no SEM170 cascade.
- Whole g3b4 matrix: 39/41 as expected apart from F1. Rewritten ownership-ice cases still SEM118.
- Fantomas --check passes on both F# files; types.md matches the implementation.
- Lens note: the source-order ruling is recorded in the backlog (G8), not in the decision log.
