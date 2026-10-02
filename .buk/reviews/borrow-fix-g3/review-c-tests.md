# Review G3a (c) tests and evidence
Reviewer: claude-opus-5-5/buk-reviewer (agent a7c12db45012c1dcc). Candidate da3e1721 on 00f81d0e. Verdict: clear (no blocking finding).
Probes: F:\Buk-worktrees\borrow-fix-g3-scratch\rev-c\p1..p5, runs rev-c\run-{new,base}-p*.

- F1 [non-blocking] Run twins use a no-op Close; exit 42 does not prove the discharge. Observable Close (stores 42 into a retained Shared[Flag]) runs for Box[T], Holder[T].B, Shared[T], Shared of S{H}, Box of Option[Handle], Box of a union case, source-free Box (rev-c\p3, p5). Adopted: wc09-generic-box-close-observed, wc09-generic-shared-close-observed and corpus twins.
- F2 [non-blocking] No case covers the union/Option branch of the walk: Box[T] of Option[H2] and of `union U { A(H2), B }` are MIR055 on the candidate and lost on base. Adopted as known-failure cases. Source-free twins (p5\sf-box-h2, sf-shared-h2, sf-shared-struct-h2) not yet added (backlog).
- F3 [non-blocking] The expected IDs on WC-09 known-failure cases are a guess pending BF-G3.
- F4 [non-blocking] Box[Box[T]] (SEM150) and fixed arrays (SEM166) never reach the nested arms.
- Checked: compare classification recomputed (7 of 1,889: 2 HIR046->SEM170, 4 accepted->MIR055, 1 path noise); respellings; Unit fallthrough probes no new false rejection (`use y = x` gains a cascaded SEM170 beside SEM171); Std Shared payloads unaffected; g3/ is in the S3 fixed core; twins match.
