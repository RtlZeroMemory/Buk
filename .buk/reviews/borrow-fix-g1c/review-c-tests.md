# Review: BORROW-FIX-G1C (c) tests and evidence

Reviewer: claude-opus-5-5/buk-reviewer. Candidate base c1e2b386, head ad44572a.
Verdict: blocked by F1 (fixed by the writer). (Condensed by the writer from the reviewer's hand-back.)

- F1 [blocker, FIXED] Both IE-40 known-failure marks were stale: on c1e2b386 the programs give SEM351 (closure escape), not MIR062. Writer re-marked ie40-scope-fail-span-escape as `wrong-diagnostic SEM351` and ie40-scope-fail-span-read-after as `false-rejection SEM351`, owner G2a; backlog updated.
- F2 [minor] WC-18 tested only with List[ThreadScopeEvent[E]]; a user @must_drop element (probe rev-c-src/list4-generic.buk: 103 base, 42 candidate) and the MirOwnedArray arm have no case. Writer added generic-use-list-fail-exit.buk (user @must_drop Resource); OwnedArray case is backlog.
- F3 [minor] Panic edge only verified, not executed; wc17-two-handles-look reaches 42 even if children never ran (change-disjoint and WC-18 `total` observe the join); no WC-17 case with differently sized nested capture environments.
- F4 [minor] CS-24's guard is unreachable behind SEM227, so no CS-24 case fails before the fix; the report must say so.
- Checked: each of WC-17 and WC-18 has cases failing on base (crash 0xC0000005/0xC0000374; exit 103); corpus and matrix copies identical; exit-paths arithmetic correct; double reclaim would trap (leak counter check); MIR057 deferral to G5 acceptable (ICE on base too); other marks match; compare complete (8 records, all classified, no newly accepted program); SmallList and Shared probes unchanged.
