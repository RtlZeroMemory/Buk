# Focused review (rules + code), finisher 2, 2026-10-04

Reviewer: claude-opus-5-5/buk-reviewer (agentId abc4ffc10dc5d5986). Candidate 74ffe275 on origin/main 560cd93d; diff 7b040673..74ffe275.
Probes: `F:\Buk-worktrees\borrow-fix-g4b2b5-scratch\review-f2\` (results cmp-rf2a/b/c/g.tsv there).

Verdict: blocked (F1), then fixed by the writer.

- F1 [blocker] BorrowAccesses dropped the ScopeEndAccess for every view local `viewedPlace` resolves elsewhere, so a closure capturing such a local (`var s = a.AsMutableSpan()`, a BA10 alias) could be called after the local's scope (a3, a3d, a3g, a3k, a3h: base SEM202, candidate ran). Fix: the exemption now holds only when every loan rooted at the local is a shared/exclusive/backing reborrow and none is a capture loan (`reborrowedViewOnly`); a3* reject again, `ba10-alias-span-outlives-alias-valid` still runs 42. Regression cases: g4b2b5/view-local-capture-outlives-scope, view-local-capture-loop-next-trip, ba10-alias-capture-outlives-alias (+ corpus mirrors).
- F2 [minor] c12/c2v (second alias while a span through the first is live): BA10-mandated SEM202; diagnostic anchored at column 1, says "changed", printed three times. Backlog.
- F3 [process] the reviewer deleted one of its own scratch files (`review-f2\d10-...`); no tracked file touched.
- Confirmed: change 1 (match on alias in place) admits no second live exclusive view (d1-d12, g1-g5); change 3 (field-path whole-holder reborrows) e1-e3 correct; every base-run -> reject transition in cmp5.tsv is either wrong code on base (two live write tokens or use after drop) or BA10-mandated (k02, p09, p18, p-let-copy, p-var-copy, f5, n4); known lost acceptance whole-alias-reassigned-valid recorded; heldPlace shared in MirFacts, no new catch-all.
