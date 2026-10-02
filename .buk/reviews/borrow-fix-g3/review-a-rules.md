# Review G3a (a) rules and soundness
Reviewer: claude-opus-5-5/buk-reviewer (agent a15019404f09e0359). Candidate da3e1721 on 00f81d0e. Verdict: clear (no blocking findings).
Probes: F:\Buk-worktrees\borrow-fix-g3-scratch\rev-a\r1..r5, runs run1..run5, run1-base, run2-base.

- F1 [non-blocking] Closure sibling of the SEM170 fix: `|take h| { }` falling through is still HIR046 (base and candidate, r1/p09, r2/p09); explicit `return;` gives SEM170 (r2/q07). Share one fallthrough helper.
- F2 [non-blocking] Uncovered closed shapes (wrong code on base, MIR055 now): union wrapping Box[T] (r1/p05), Box[T] of a tuple holding H2 (r1/p07), Shared[Box[T]] (r1/p08), source-free Wrap[T] (r1/p14), union MustDrop case payload (r5/s07), fixed-array payload (r5/s08).
- F3 [non-blocking] Run twins claim Close runs but exit 42 does not prove it; add an observable effect.
- F4 [non-blocking, docs] Backend reclaimOwnedValue skips a cleanup on a storage-owning type; unreachable because SEM150 rejects storage in Box payloads and MustDrop user types; name the dependency.
- Checked: exactCleanupOwners and LayoutPlan cleanupTargets share one source; List/Box[Box]/closure routes already rejected; Std Shared payloads unaffected; SEM170 change gives identical verdicts on pattern owners, defer, loop, cleanup self.
