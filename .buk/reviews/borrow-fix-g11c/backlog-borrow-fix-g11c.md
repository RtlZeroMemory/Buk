# G11C backlog (non-blocking findings)

- SEM202 for a carrier names the callee (`'WH', which borrows from it`) instead of the argument's subslice; reword to name the carried result (review a F3, review c F5; .buk/reviews/borrow-fix-g11c/review-a-rules.md, review-c-tests.md).
- Comments in MirLowering.snapshotValue / sequenceValue could say more about why only cleanup-free MoveOnly results get a carrier (review b F4; .buk/reviews/borrow-fix-g11c/review-b-code.md).
- A view struct with an owned field in a non-last argument stays fail-closed MIR046 (base parity, not a regression); a proper owner for it belongs with BOX-TAKE-PAYLOAD-001 / MEMORY-SAFETY-003 (review b F1; review-b-code.md, probe review-b/probes/m4/w1-viewstruct-owned-look-const.buk).
- `retires` on a carrier Take is now tied to the carrier count, but the shape check (`MirLoadLocal` after sequencing) remains; a typed carrier marker on the value would remove it (review b F3; review-b-code.md).
- After the rebase on G2a, a carrier conflict reports SEM202 twice at one site (the carrier's loan and the source reborrow's loan; 8 for carrier-final-copy-view, 5 instead of 3 for fail/relations/nested-exclusive-subslice-keeps-loan); the corpus headers pin the counts; dedupe per site and loan root in the SEM202 reporter (finisher, corpus2.log).
