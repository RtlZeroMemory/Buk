# Review (a): results identical, memo key complete — BORROW-FIX-PERF-DIAMOND
Reviewer: buk-reviewer (claude-opus-5-5), candidate d38084e2 on base 5ae17dfc. Verdict: CLEAR.

Blocking: none.

Non-blocking:
- N1 minor: no unit case combines a cut-free type reached from inside and outside a cycle with real borrows.
- N2 info: a type on a BorrowPaths cycle is never memoized; a diamond of cyclic types would stay exponential (not writable in source today: SEM044, views/arrays/opaques are single paths).

Checked: cut-free memo independent of the stack (induction incl. memo hits), None propagation and path order identical, key = type (all the walk reads), shape pure, no other exponential walk on the diamond.
Probes (scratch rev2-a-union11, rev2-a-uview5): emit mir, explain borrow --json, explain api --json, facts borrow byte-identical base vs candidate; rev2-a-union24 candidate only: 1-2 s.
