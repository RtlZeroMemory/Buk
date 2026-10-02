# Review (b) code: G1b / BORROW-FIX-G1B

Reviewer: claude-opus-5-5 / buk-reviewer. Candidate HEAD 53f56734 on base 8f8132d5.
Verdict: blocked (one blocker, repaired by the writer).

- F1 [blocker] `rejectEscapingChildBorrows.held` accepted any capture parameter of the body, including Take/copy captures, which the body spills into its own frame; the child stored that slot's address (LLVM `review-b-1\take.ll`). Same as review (a) F2; repaired (by-address captures only). Case `g1b/rv-body-take-array-child-look-b`.
- F2 [minor, pre-existing] MIR061 internal error on a plain `func` scope body called directly (`review-b-1\cases3\direct-call-plain-func-body.buk`), base parity. Backlog.
- F3 [minor] `structuredScopeBodies` had no `checkWork` budget and filtered the store list per local. Partly addressed: it takes `checkWork` (BorrowModel passes `ignore`, like `catalogWithWork`). Backlog.
- F4 [minor] `MirTerminator.directInvoke` not adopted at the four-arm sibling in `closureCaptureParameters`. Backlog.
- Checked with no finding: `structuredWorkType` fully removed; no duplicate owner; `closureSource`/`directInvoke` total (no catch-all); FactProducerGate 6/6; function sizes under the gate; no reflection; RR-25 binding; fail-closed paths; doc consistent apart from F1.
Probes: F:\Buk-worktrees\borrow-fix-g1b-scratch\review-b-1.
