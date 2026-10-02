# Review (a) rules and soundness: BORROW-FIX-G2B1

Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate b090441b on base 6dc0cfae. Probes: F:\Buk-worktrees\borrow-fix-g2b1-scratch\review-a-opus-1\.
Verdict: clear (no blocking findings).

Newly accepted programs, each confirmed: rr43a, rr43b (callers keeping the result past a change of `arr` get SEM202; escape SEM351; generic SEM202), c01-p47 (change-after SEM202, escape SEM351, generic dispatch SEM202), c01-unannotated, sf-default-forwards-slot-view (source-free change-after SEM202).

Non-blocking:
- N1 [major] borrowing.md:113, generics-interfaces.md:156-163 and RE3 limited EL1 to bodyless slots; the slice extends it to default-body slots (changes the slot descriptor). Amend the owners. (Writer: owners amended in the slice; RE3 row left to the coordinator.)
- N2 [minor] the take-only default exception (`lendingInput`) is an undocumented carve-out for a SEM325 cycle; fails closed. (Writer: replaced by the over-Self rule after review (b) F1; documented.)
- N3 [minor] SEM356 for an imported generic template is located at main.buk:1:1 with a "closure" message; locate at the consumer's conformance instead.
- N4 [minor] missing cases: concrete application conformance (r02), imported generic struct with the conformance in main (u01, u02), mixed override + default (t01b, t02). Imported non-generic targets (u03/u04) still skip the members leg but are rejected later with SEM202 (pre-existing sibling gap).

Checked with no finding: generic/concrete .ExclusiveLend keeping an item across Next (SEM202); Span-of-T .Independent (r01, SEM356, base accepted); inherent override mixed with a default; two change sources with a writable default (SEM355, base SEM356); Unavailable applications left to MIR062; DefaultImplementation <> located skip.
