# Review (a) rules and soundness: G1b / BORROW-FIX-G1B

Reviewer: claude-opus-5-5 / buk-reviewer. Candidate HEAD 53f56734 on base 8f8132d5.
Verdict: blocked (two blockers, repaired by the writer).

- F1 [blocker] `MirFacts.structuredScopeBodies` was flow-insensitive: a closure stored in a local that is reassigned (p03d) or read on another branch by `Apply(change outer, take body)` (p03e) counted as a scope body, so its child's borrow of an outer-body local was accepted (wrong code, base parity). Repair: a local is followed only when it is stored once and read once. Cases `g1b/rv-reassigned-body-applied-on-outer`, `rv-branch-body-applied-on-outer`, `rv-closure-apply-on-outer-only`, neighbour `rv-n-stored-body-local`.
- F2 [blocker] A Take (by-value) capture of the body counted as held, but the child's Look borrow points into the body frame (p02 crashed 0xC0000005, base parity). Repair: only Look/Change captures are held by address; a Take capture contributes only its incoming borrow. Cases `rv-body-take-span-child-look`, `rv-body-take-array-child-look`, `rv-body-copy-capture-child-look`; neighbours `rv-n-body-take-span-child-take`, `rv-n-body-look-span-child-look`.
- F3 [non-blocking, pre-existing] MIR061 internal error when a stored `func` scope body is called directly with a Change scope (probe review-a-2/cases/p03b). Backlog.
- Checked with no finding: nested scopes (p06 accepted 42, now `rv-n-nested-inner-own-scope-outer-capture`), helpers/struct-held scopes fail closed, Take-capture paths through carried loans, only Scope's body argument can be a literal, imported Scope covered, RR-25 binding, Runtime per ruling.
Probes: F:\Buk-worktrees\borrow-fix-g1b-scratch\review-a-1 .. review-a-4.
