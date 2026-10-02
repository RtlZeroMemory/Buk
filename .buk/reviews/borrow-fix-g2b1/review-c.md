# Review (c) tests and evidence: BORROW-FIX-G2B1

Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate b090441b on base 6dc0cfae. Probes: F:\Buk-worktrees\borrow-fix-g2b1-scratch\review-c-1, review-c-2.
Verdict: blocked on test adequacy only (no wrong code, internal error or broken test found).

- F1 [major] the newly accepted default-body arm had no negative consumer case. Added (writer): default-result-assign-after, -change-after, -return-local, -case-payload, -closure-capture, -call-argument, -generic-caller(-change-after), default-param-view-change-after/-read, default-change-self-change-after/-read, sf-default-change-after, sf-default-generic-caller-change-after.
- F2 [major] no source-free twin with the generic conformance in the library. Added: sf-generic-conformance-forwarded-in-lib (base MIR027), sf-generic-conformance-access-in-lib.
- N1 [minor] take-every-input default had no case. Added default-take-self-forwards-view (SEM356).
- N2 [minor] three negatives are unchanged from base (pins only).
- N3 [minor] override refinement case. Added override-refines-completed-default-slot.
- N4 [nit] missing final newlines in some matrix files.
- N5 [info] no focused MirBorrowTests case (matrix and corpus cover the behaviour).

Checked with no finding: every corpus fail position matches the new compiler; headers follow both READMEs; mirror bodies equal their twins; base->new classification matches the brief; reverting either source change fails cases.
