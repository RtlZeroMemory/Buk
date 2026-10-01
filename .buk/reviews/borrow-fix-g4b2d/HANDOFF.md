# BORROW-FIX-G4B2D frozen preparation handoff

Worktree: F:/Buk-worktrees/borrow-fix-g4b2d. Branch: slice/borrow-fix-g4b2d. Base: 6cc38af964a4857936fdf8c15cdc42207dafb061. Candidate commit is the commit containing this file. Not reviewed or authorized for landing.

State: all three assigned G4B2C move-out defects (i2i/i2j/i2k) are now SEM202 in the focused run. Twenty permanent G4B2D matrix cases and twenty corpus mirrors cover whole, field, nested field, two field hops, element, branch, loop, MutView, source overwrite negative and a disjoint-field control. Three original known-failure marks are removed, with line positions preserved. Other marks untouched.

Changed production paths:
- src/Buk.Mir/BorrowModel.fs: HeldTokenLoans identity set.
- src/Buk.Mir/MirBorrow.fs: its only construction initialized.
- src/Buk.Mir/BorrowIssue.fs: held-token guard family populated; field carriers keep paths; existing elementStoreOwners exposed internally for reuse.
- src/Buk.Mir/BorrowForwarding.fs: held-token dependencies reissued through existing carrier-forwarding helper at the destination store, with ancestral source/Origin, SameAuthority pair and destination replay kill. Whole/field stores supported; element-view targets normalize to indexed owner; reaching-store lookup keeps source projection. Existing non-held forwarding retained.
- src/Buk.Mir/BorrowAccesses.fs: addStoreKills permits whole-carrier kills for HeldTokenLoans, leaving all other guards excluded; useCarriers unchanged.

Evidence (scratch root F:/Buk-worktrees/borrow-fix-g4b2d-scratch/initial/):
- Base Release build success; unchanged compiler copied to base-bukc.
- snap-base-supp, snap-base-supp2, snap-base-mutview, snap-base-respelled preserve earlier observations and speculative controls. Do NOT use these as baseline for finally respelled cases.
- Final formatted candidate Release build: success, 0 warnings/errors. No compiler changes afterward.
- snap-base-final-focused and snap-candidate2 cover the final 23 matrix programs. Base: 12 accepted exit9, 10 accepted exit7, one SEM351. Candidate: 12 SEM202 (MutView emits three at one position), 10 exit7, one SEM351.
- Tool compare: 12 differences, all class (a) wrong-code -> SEM202. Focused newly accepted: none. Safe lost acceptance: none. compare-focused.txt under this review directory contains full tool text.
- run-focused2: 23/23 ok, 0 internal/tool/stale failures. No background process remains when this handoff is delivered.
- format success, diff --check success.

Canonical owner sources read: AGENTS.md, CONTEXT.md, sol-worker-brief.md, BORROW-FIX-ROUND-001 protocol and G4B2D row, backlog item2 and G4B2C review reports, borrowing/ownership/callables and compiler borrow-solver store/replay/reaching-store/overwrite sections, F# and Buk source standards, greenfield rules, corpus/matrix case formats, relevant ledger/architecture rows. Ownership cleared with coordinator before compiler edits.

Remaining work:
1. Extend guardrails for destination overwrite (whole and field), overwritten carrier followed by a new move, explicit multi-iteration/backedge outside-carrier cases, Look downgrade and remaining consumer/holder combinations. Keep every corrected source's copied-base record matched exactly. Initial attempted borrowed whole-token multiple-move controls hit pre-existing MIR032; field-hop respelling is valid. A source holder token-field replacement while borrowed reports SEM351 at base parity; preserved negative boundary, not relaxed.
2. Run full final-build ladder through C:/Users/k3nig/buk-wt/coord/borrow/heavy.ps1: whole corpus, full smoke set, ArchitectureGate, whole matrix store; focused test classes (including FactProducerGate) also through gate. No whole corpus/smoke/gate or full store run yet.
3. Snapshot whole store plus all three assessment probe directories, use tool compare against coordinator shared current-base snapshot; classify every whole-record difference. Full acceptance guardrail remains unknown, especially projection-aware reachesLoad changes for pre-existing non-held loans and field-carrier precision.
4. Verify exact corpus diagnostic multisets/positions; headers prepared from candidate2, not yet exercised by corpus runner. MutView duplicates are recorded; duplicate cleanup is not part of this slice unless comparison shows a new regression in an existing rejected case.
5. Ask coordinator for three independent reviewers; save reports and backlog; repair blocking findings only. No reviews yet.
6. Update own execution status row and any explicitly assigned assessment rows only after final evidence.
7. G10R was reopened for narrow MIR019 repair; landing order remains that repair, then G11B, then G4B2D. Rebase onto their final origin/main and rebuild/rerun required full ladder/compare against updated base. Wait for reviewed-candidate authorization before landing.

No publication has happened. PLAN.md and compare-focused.txt are local ignored evidence next to this handoff. Hand-off itself is tracked intentionally so the frozen branch retains its state.

Bounded guardrail preparation (2026-10-01):
- Added 23 permanent matrix cases under `tests/borrow-matrix/g4b2d-guards` and 23 corpus mirrors named `g4b2d-guard-*`. Whole/field destination overwrites followed by a new move; Take/Change owned and lent consumers; Look read/write downgrade; direct and copied-carrier result consumers; failure consumers; outside-carrier CFG backedges, definite overwrite and break controls are covered.
- No compiler edits after 78da5f78. Exact field source-store kill precision is deferred in `backlog-borrow-fix-g4b2d.md`; old guards are preserved.
- BF-G4B2D-LOOP records the delegated conservative finite-count acceptance loss, pending rules review. The runtime two-trip source is safe but its unchanged carrier stays live on the possible CFG backedge. No numeric-loop special case was added.
- Initial probes and corrected-source records remain separately preserved under `F:/Buk-worktrees/borrow-fix-g4b2d-scratch/guards-20261001`. Final permanent source snapshots supersede all provisional snapshots for comparison.
- Supplemental guard records have seven differences: unsafe whole and field destination-new-live, unsafe loop ordering and repeated-else controls now SEM202; finite-count safe accepted42 -> SEM202; two preexisting field-source replacement rejections retain their old two SEM202 and add the correct third through moved `y`. Sixteen unchanged records; no newly accepted program.
- Shared exact 6cc38af9 snapshot is ready at `F:/Buk-worktrees/coord-20261001/snap-6cc38af9/snapshot.json` (1531 cases). Full base suite passed 5552/5552 in the coordinator lane. Current origin/main 7c2aa451 is docs only; no heavy ladder was rerun here. Final rebase and whole evidence wait for G10R2 then G11B landing.
- Final matched texts: `guards-20261001/snap-base-final/snapshot.json` and `snap-candidate-final/snapshot.json`; tool compare saved in `compare-guards.txt`, exactly seven differences. `run-final`: 23/23 ok (0.8 min), candidate nine accepted and fourteen rejected. Corpus mirrors assert exact diagnostic counts/positions derived from the final candidate records; corpus execution remains in the deferred final ladder.
- Final guardrail commit is followed by a harness build with compiler edits frozen. Its result is saved locally in `build-guards.txt`; no heavy validation, review, landing or publication is claimed at this boundary.

## Reviewed preparation checkpoint (2026-10-01)

This section supersedes the earlier pending-review and corpus-header readiness notes above. Preparation only; no rebase, compiler change, full ladder or publication performed. Frozen reviewed production remains f35b53e2fd59cc1b53abe64402b1f75bf2b9cba5 against 6cc38af964a4857936fdf8c15cdc42207dafb061. CODE CLEAR and RULES CLEAR reports are local `review-code-sol.md` and `review-rules-sol.md`; `review-evidence-sol.md` verified bounded evidence and identified fourteen corpus line-offset errors. All fourteen headers are repaired with diagnostic IDs, multiplicities, columns and source bodies preserved.

- Adopted two distinct reviewer regressions and two accepted neighbors under `tests/borrow-matrix/g4b2d-guards/held-*`, with four exact-body corpus mirrors. No exact body duplicates in the existing guard directory. Independent evaluations cannot share one evaluation's authority; continue/backedge flow keeps the later destination use live. Neighbors end the previous use before a new evaluation, or break after the final use.
- Matched permanent-path snapshots: `F:/Buk-worktrees/borrow-fix-g4b2d-scratch/preparation-20261001/snap-base-permanent/snapshot.json` and `snap-candidate/snapshot.json`. Retained compiler paths remain `initial/base-bukc` and the frozen Release candidate. Four records: both valid neighbors accept exit 42 on both compilers; `held-independent-evaluation` base accepted exit 42 -> candidate three SEM202; `held-backedge-continue` base accepted exit 1 -> candidate one SEM202. Official whole-record compare has exactly two justified unsafe acceptance-to-rejection changes, zero newly accepted programs and zero additional safe acceptance losses. Exact final report: `compare-review-adopted-final.txt`. Scratch `snap-base` used copied source paths and is preliminary, not the permanent-path compare baseline. Source copies and hashes are retained in the preparation scratch root.
- Heavy-gated focused corpus on unchanged production: 47 executed / 47 passed / 0 skipped / 0 failed, build reuse, exit 0. Filter `FullyQualifiedName~CorpusTests&DisplayName~g4b2d`; local output `corpus-preparation-final.txt`; TRX `.buk/test-results/ca7273d5c87c4135822386fe1e259d83/k3nig_NULLPTRXDE_2026-10-01_18_21_42_net10.0.trx`. This clears the actual fourteen-header blocker and validates all four new mirrors; it is not a whole-corpus claim.
- Existing final guard compare remains seven differences as independently verified; `compare-guards.txt` is retained unchanged. No stale-compare claim. Earlier snapshot provenance limits in the evidence review remain explicit.
- Safe lost acceptance list remains exactly `loop-backedge-finite-count-conservative`: base exit 42 -> SEM202, justified by RULES CLEAR under BF-G4B2D-LOOP as CFG precision. G7 owns exact field-overwrite old-guard precision and duplicate cleanup; no BorrowIssue edit for diagnostic count.
- G10R2 landed at 2e06e46eed8ce64aa98e7905bd920d047af8fbab. Still wait for G11B landing and coordinator's updated baseline/resume instruction before rebasing, rebuilding and running the complete final ladder/shared compare. Review reports do not authorize publication. All preparation commands finished; no process owned by this writer remains.
