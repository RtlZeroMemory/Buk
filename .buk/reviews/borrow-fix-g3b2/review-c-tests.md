# Review: BORROW-FIX-G3B2, surface (c) tests and evidence
Reviewer: claude-opus-5-5/buk-reviewer (agent aea233547fa7242dc). Candidate bf2f7068 on 48d4e03f (tree 175c76df).
Verdict: clear.

- F1 [minor] unpinned consumer forms (MIR055 on base, SEM166 now): q04 negated `is not Cell { Value: 1 }` on a struct temporary, q10 `let b = Plain() is Cell {...}`, p07 payload wildcard `match MkU(flag) { .Has(_) => 0, .Nothing => 0 }`. Lander added q04 as r07 and p07 as r08; q10 to backlog.
- F2 [minor] Close count pinned only on the unmatched path; p01 `is .Has(_)` matched path and p05 while-is exit 42. Lander added p01 as r09 (matrix + corpus); p05 to backlog.
- F3 [minor] md13 ID shared by two files; one has no corpus twin (backlog).
- F4 [minor, pre-existing] `use c = Plain(); return match c { _ => 42, };` HIR047 internal on base and candidate (backlog).
- Checked, no finding: md13 (both), u04, cl01 internal on base, now SEM166/SEM170; st marks match base (MIR015/MIR046); s06/v05 retargets text-only; st03/st04 SEM354 both; every rejection has an accepted neighbour; q02, q06, q07, q09, q11, q05 behave correctly; twins identical; F# expectation changes meaningful.
Probes: F:\Buk-worktrees\borrow-fix-g3b2-scratch\review-c-r1\.
