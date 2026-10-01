# Review (c) tests and evidence: G4B2A / BORROW-FIX-G4B2A
Reviewer: claude-opus-5-5/buk-reviewer (medium). Candidate: base 05a787af, digest a0901696..., tree 79b3d365, patch 62d69c2c...fcd.
Probes: F:\Buk-worktrees\borrow-fix-g4b2a-scratch\review-c-probes\ (p01-p21, q18-q21), run on candidate and base.
Verdict: clear (all findings non-blocking).

F1 [minor] Unrecorded lost acceptances beyond n9: p01 (view read while a fixed array `[take arr]` lives), p05 (nested holder G{I: take h} with live view),
p13 (FH{F: [take arr]} with live view): fixed-array literals are not followed and a moved holder reaches its sources.
F2 [minor] Base wrong code fixed but not pinned: p04 (holder into outer holder, dropped, read), p08 (h.A = .Some(take arr) on a .None holder, drop, read),
p10 (holder overwritten in a while loop), p14 (fixed array in a product dropped, read), p17 (var o = Some(take arr); o = .None; read), q18 (conditional
replace in a callee), q19 (replace through an intermediate callee), q20 (Option field set to .None by a Change callee), q21 (callee replaces the whole holder).
F3 [minor] Diagnostic precision: n11, y15, y17 and corpus/fail/memory-safety/owner-replace-live-span now say "the borrowed place" instead of the local
name and lose the "declared here" span; the corpus runner does not check messages.
F4 [minor] Stale comment tests/borrow-matrix/g4b/y3-fixed-array-drop-read.buk:3 ("follow the array into ... an element").
Checked with no finding: matrix and corpus mirrors identical with correct headers; every rejection has an accepted neighbour (n4/n13, n11/n3, n9/n12,
y*/n1,n2,n5-n8,n10); no-op change callees stay accepted; compare classification complete (18 differences, no newly accepted program); the
BorrowRelationTests change is a call-site update; a unit test for stableBackingMoves is not needed.
