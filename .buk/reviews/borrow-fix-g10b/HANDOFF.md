# G10B hand-off (writer 3, 2026-10-02): NOT landed, one smoke regression open

Branch head `32c6bb09` (pushed as `slice/borrow-fix-g10b-w3`), rebased on main `0b8d48bd`.
Final worktree: `F:\Buk-worktrees\borrow-fix-g10b-final` (detached at 32c6bb09, built).
Base compiler of 0b8d48bd: `F:\Buk-worktrees\borrow-fix-g10b-scratch\base3-bukc\bukc.exe`.

## Results at 32c6bb09 (final worktree)
- build ok; corpus 2,497/2,497; store run: 1,675 ok, 58 unsupported, 80 marked, 0 stale/wrong/internal.
- smoke set (all additions + ScratchStorage + ArchitectureGate) 1,387/1,388: ONE REGRESSION
  `NativeConcurrencyTests.Iterator Collect discharges each materialized resource`: SEM125 "conflicting
  call authority in a closure" at main.buk:1:1 (inside a generic instantiation, Iterator Collect over a
  `Resources` iterator holding `Shared[State]`). base3 builds it; candidate rejects. Package copy:
  `F:\Buk-worktrees\borrow-fix-g10b-final\.buk\test-artifacts\iterator-collect-discharge-cb5ff3f866f342f5a07fa9f6dedc0725`
  (grant: Buk.Std.Kernel Buk.Std.Sync Buk.Std.Sys.Sync.Mutex Buk.Std.Sys.Sync.RwLock Buk.Std.Sys.Threading).
  Not caused by changedCapturePlaces (tried the view gate there: still SEM125). Remaining suspects, the
  widened gates still in place: `BorrowRecovery` general recovery `canCarryBorrow = canCarryLoan` (line ~1088)
  and `BorrowIssue.callRetentions.canHold` (canCarryLoan); narrow each to `canCarryView` outside the
  backing-only recovery and recheck the g10/g10b SEM202 retention cases (they held with the forwarding
  narrowed, run t8).
- snapshots (base at 0b8d48bd, after) and compare were still running in the ladder
  (`F:\Buk-worktrees\borrow-fix-g10b-scratch\final\ladder\status.txt`, outputs `final\snap-base`,
  `final\snap-after`, `final\ladder\compare.txt`).
- Std: all 20 packages build; `.bki` identical to base (no relation change after the review fixes).

## Review round (done, one round): see review-round1-summary.md; blockers fixed:
carriesLoan back to `not raw || canCarryView`; forwarding reads the view gate (rr01d); RetentionHolders
widening removed (false rejections g4b2a-n13, rr01a) and routed to G10B2 with marks.

## Next commands
1. Fix the SEM125 regression at its owner (above), rebuild in the final worktree
   (`pwsh ./tools/buk.ps1 build`), rerun the smoke set and the corpus through the gate.
2. Read `final\ladder\compare.txt`; classify (expected: g10b SEM202 cases accepted->rejected on base, new
   marked cases, nothing newly accepted).
3. Squash, update the G10B row (+ G10B2 row) in roadmap/slices/BORROW-FIX-ROUND-001.md and RR-11 in the
   consolidated table, `git push origin HEAD:main` alone.
Stale ladder from before the review fixes: pwsh PID 33424 (`ladder.ps1`), finished or still running.

## Compare result (ladder2, base 0b8d48bd vs 32c6bb09; F:\Buk-worktrees\borrow-fix-g10b-scratch\final\ladder\compare.txt)
28 cases differ; no newly accepted unsafe program:
- accepted -> rejected (wrong code fixed, 15): g10/g10-rr11b-scratch-fail-escape (SEM351), g10-rr11b-scratch-list-retained-outer (SEM202), g10b-interface-scratch-claim-escapes (SEM351); g10b/ add-outer-loop, box-in-box-outer, nested-scratch-add-outer, ownedarray-set-outer, smalllist-add-outer (SEM202); callable-param-claim-escapes, fail-holder-escape, generic-id-claim-escapes, local-callable-claim-escapes, retain-claim-escapes, sf-generic-id-claim-escapes (SEM351).
- internal -> rejected (1): g10b-downgrade-weak-escapes (MIR062 -> SEM351).
- internal -> accepted (3, valid programs, BKI202 fixed by projectedHoldsNoView): g10b-sf-from-take-generic-wrapper, g10b-sf-from-take-list-u8, g10r/g10r-sf-from-take-string.
- rejected -> rejected, diagnostic detail only (8): audit/b4/l05b-list-view-interface-change-add, audit/b4/l07-list-view-generic-interface-grow, audit/sf1/list-grow-method, g4b/z13, g4b/z8, g4b/z9, m7/i1-box-closure, m7/i1-box-struct-closure, m7/i1-shared-closure (SEM202 both sides; not inspected further).
- internal -> internal text only (1): t1/closure-in-both-packages (LNK006).
