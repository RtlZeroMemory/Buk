# Backlog BORROW-FIX-PERF-DIAMOND (non-blocking review findings)
- No unit case combines a cut-free type reached both inside and outside a cycle with real borrows (review-a-identity.md N1).
- A type on a BorrowPaths cycle (or a diamond above a cut) is never memoized and stays exponential; unreachable from source today (SEM044) (review-a-identity.md N2, review-b-code-tests.md N2).
- The 60 s diamond time bound fails only after the walk returns; the hang guard still waits; the shape-count fact is the fast guard (review-b-code-tests.md N1).
- "Twice" (unknown borrow reached twice) also passes on the base: a correctness pin, not a regression detector (review-b-code-tests.md N3).
