# Review (b): code and tests — BORROW-FIX-PERF-DIAMOND
Reviewer: buk-reviewer (claude-opus-5-5), candidate d38084e2 (git tree 13bcd66f) on base 5ae17dfc. Verdict: CLEAR.

Blocking: none.

Non-blocking:
- N1 minor: the 60 s stopwatch bound only fails after the walk returns, so a regression still holds the suite 18-30 min; the shape-count fact is the fast guard.
- N2 minor: a diamond above a recursion cut (synthetic self-cycle leaf) is never memoized and stays exponential; unreachable from source (SEM044).
- N3 minor: the "Twice" assertion also passes on the base; it is a correctness pin, not a regression detector.

Checked: memo soundness, one owner (in the walk, per call, keyed by type), no fail-open arm, output order kept, unit test fails fast on base (2^21 calls), mutual case kills a "memoize cut subtrees" mutant, F# standards.
