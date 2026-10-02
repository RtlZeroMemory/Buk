# Review (c) tests and evidence: G1b / BORROW-FIX-G1B

Reviewer: claude-opus-5-5 / buk-reviewer. Candidate HEAD 53f56734 on base 8f8132d5.
Verdict: clear (F1 needs a ruling).

- F1 [major, non-blocking] Two safe programs, accepted 42 on the base, are SEM351 now and no case pinned them: an inner Scope body spawning on the outer scope a child that borrows only Run's locals (p02), a closure run through `Apply(change scope, ...)` spawning a child borrowing only Run's `seen` (p03). Writer: pinned as `g1b/rv-lost-nested-direct-run-local`, `rv-lost-apply-closure-run-local` (fail-closed, backlog); solver doc reworded.
- F2 [minor] Vertical-tab characters in `runtime-v-body-look-write-after-spawn.buk` comments (and mirror). Fixed.
- F3 [minor] `wc-helper-span-param-slot-look` claimed a base crash; it is SEM039 on the base. Comment fixed.
- F4 [minor] G1C2's row does not list HIR058 for generic helpers. Backlog (coordinator's row).
- F5 [minor] Suggested cases p01, p09, p07, p08, p14: added as `rv-nested-direct-inner-local`, `rv-body-local-field`, `rv-body-inner-block-local`, `rv-helper-take-span-param`, `rv-rr25-helper-other-fails`.
- Checked with no finding: finding probes verbatim and failing on base; accepted twins; corpus mirror positions; Runtime verification cases observe the child effect; existing SEM202 reservation kept; named work unbindable.
Probes: F:\Buk-worktrees\borrow-fix-g1b-scratch\review-c-1.
