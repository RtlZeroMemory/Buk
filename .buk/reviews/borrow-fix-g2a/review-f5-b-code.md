# G2a review (b) code (round 1, finisher 4)
Reviewer: claude-opus-5-5 / buk-reviewer. Candidate head 7547f1f5, base 03a74854, tree 31ae7fc7.
Own build F:/Buk-worktrees/borrow-fix-g2a-scratch/rev-b-opus-wt (0 warnings); focused tests 322/322;
probes rev-b-opus-probes/p1..p12 (cand vs base).
Verdict: CLEAR (no wrong code, ICE or new fail-open arm). F1, F2 major (fix this round if possible).

F1 [major] namedPath (MirRelationInference ~610-629) is a third copy of the type-path walker beside
boundaryType (~565) and publicPath (~586). Fix: one walker with a stop policy, or namedPath as the longest
prefix with boundaryType Some.
F2 [major] operandOrigin classifier (~82-114) used only by joinedOrigin; `origin` (~816-826) keeps its own
copy of the same arms (already diverged on MirProcessArgument); DerivedView (~1260) repeats a third list.
F3 [minor] coarse capture flows publish upper-bound retentions (6-7 SemanticExplanation shapes); track
"exact closure retention" as a named backlog item.
F4 [minor] storedValues / storeCounts / wholeStores (~720/894/910, and inferRetentions ~378) compute the
same store list three times.
Checked: replaced code gone; allowlist shrink real (not renames); calleeFree/callerView exhaustive;
FR-14 revisit arm sound (p12); Change-result guard removal probes p1-p5, p10 correct (p2, p3 wrong code
on base fixed); test changes justified; sizes within ceilings; no reflection.
Suggested case: deferred store into a Change parameter (p11: base SEM351, cand accepted with retention,
caller SEM202).
