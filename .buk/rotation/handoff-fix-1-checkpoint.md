# FIX-1 checkpoint handoff (owner's weekly limit, 2026-10-23)

Worktree `F:/Buk-worktrees/borrow-closeout-002-fix-001`, branch `slice/borrow-closeout-002-fix-001`, base `3cf422e1c`.
Head: the commit that adds this file (docs only on top of `6568c7cfa`, the last code commit). All pushed.
Coordinator `main`. Read first: `F:/Buk/.buk/orchestration/borrow-closeout-002/writer-addendum.md` (CO-R15: no
pop-ups; every build/test through `tools/machine.ps1`), role card `roles/fix-1.md`.

## State
Code is complete for review r1. Report `F:/Buk/.buk/orchestration/borrow-closeout-002/reviews/rev-fix-1-r1.md`.
- **P1** (direct closure literal whose body makes a Change call, change-self call or token pass on its capture loses the
  moved loan; n1a, n1a2, n1a3 with oracle 221): FIXED in `6568c7cfa`. Owner `src/Buk.Mir/BorrowRecovery.fs`
  `opaqueRoots` / `bodyChangesCaptures`: the direct literal is exempt only when its body, recursively, changes no
  capture parameter opaquely and passes no write token at all. The token-type test moved to
  `BorrowRecovery.holdsBoundaryWriteToken`; `BorrowIssue.holdsWriteToken` wraps it.
- **P2** (MIR061 on n2e-valid / n2e-token-nested, introduced by `c13c3483e`): FIXED in `6568c7cfa`. Cause: the
  widening gave an array root a whole-root `[]` carrier. `BorrowRecovery.originalSourcesCore` matches candidates
  with `carries`, so a later element store's exclusive loan inherited shared upstream loans, and `forwardedSources`
  raised MIR061. Fix: `BorrowIssue.widenChangedRoots.loanParts` gives arrays and spans the all-elements range
  `RangeProjection(0, MaxValue)` per element and views their referent parts. No whole-array carrier.
- **P3** (headers): FIXED (BorrowIssue.fs, BorrowForwarding.fs, BorrowRecovery.fs).
- **F4** (fixpoint cost): not addressed; name it for the performance lane in FIXED.
- Design `roadmap/assessments/borrow-closeout-002/designs/fix-1.md` and matrix `.../members/fix-1-matrix.md` are
  updated with the P1/P2/P3 rows. The evidence table still lists the `c13c3483e` runs; add the new runs (below).

## Evidence done on `6568c7cfa` (Release build of it, shadow-assert)
- Reviewer s1 rerun (119 cases, oracle, source-path) `.buk/fix1/snap-s1`, compared with
  `python .buk/fix1/cmp_s1.py`. Only 2 changed, both the defects: n1a accepted 7 -> SEM202, n2e-token-nested
  internal -> SEM202. 0 oracle violations.
- Pins oracle, source-path, `.buk/fix1/snap-pins2` (101 cases: 48 fail pins, 46 run pins, 4 library, 3 moved
  corpus): 50 rejected SEM202, 51 accepted 42, 0 oracle violations. Published-artifact `.buk/fix1/snap-pins2-pa`
  (4 library cases): writes SEM202, valid cases 42.
- Native rc/rc2/rc3 (38): as expected. n2b and n2c (SEM351 in the callee) and n5d (SEM105) are identical on base
  (`.buk/fix1/r1-native.txt`, `.buk/fix1/r1x.txt`).

## Runs finished at checkpoint (no run in flight)
- Corpus, shadow-assert, on `6568c7cfa`: 5969/5969 passed. TRX:
  `.buk/test-results/6811b7a3f3674007a78196cd71faf328/k3nig_NULLPTRXDE_2026-10-23_18_31_23_net10.0.trx`.
- Published-artifact `.buk/fix1/snap-pins2-pa`: the 2 write cases are SEM202 and the 2 valid cases exit 42.

## Rulings (verbatim, from the coordinator)
CO-R23: "Owner and fix accepted: the root fact is wrong, so fix it there — BorrowOriginFacts.Initializers ("the
local's one value") must hold only for a local that NO later write can change in part. State the invariant as
provenance, not as a shape: a local is in Initializers only if its definition is its only write; any partial write
invalidates it. Cover and pin each write route: direct field store, nested field store (v.A.B), a write through a
write token or MutableSpan/MutView derived from the local, the local passed by `change`, a match/`is` binding by
change, and a `take` of a field (C6's partial moves land later on the integration; leave a note in your record so
CO-INT's merge re-checks it). Keep the mirror false positive o4 as a pin: after the fix it must ACCEPT ... and run 42
native + oracle. Corpus moves of valid verdicts: list each; narrowing to the valueBoundaryAt shortcut only if a valid
move cannot be explained as a correct rejection."
CO-R27: "GO FIX-1 on the w3 class in this branch ... Rule (WC-15 applied at the caller, provenance form): after a call
that receives a root with Change authority (parameter, `change self` receiver, a Change closure capture at
invocation, a directly held write token/MutView over the root or a part), every loan and backing carried by ANY
part of that root before the call is carried by EVERY part of it after the call (equivalently by the whole root),
unless the callee's published contract states less ... Pin each route ... x read routes ..., plus the valid
neighbours ... running 42 native + oracle. ... list every move; each must be explainable as now-correct under WC-15
...; any move you cannot explain that way is a QUESTION to me before READY. Census row
soundness/change-call-field-rearrangement-carrier (CO-INT adds)."
r1 FIX order: rejection-only commits; P1, P2, P3 as above; then BP-R233: rerun the reviewer's s1 set + own pins,
corpus once (shadow), report `FIXED <shas>`.

## Next steps to FIXED
1. Add rows to the matrix evidence table for s1, the pins (source-path and published-artifact) and the corpus (5969/5969).
3. Run `pwsh ./tools/buk.ps1 check` via machine.ps1 light. Its architecture gates include no catch-all over IR forms
   in borrow producers and a borrow-function size ceiling (collectLoans is near it).
4. Commit, push, report `FIXED P1,P2,P3 6568c7cfa,<docs sha>` with the TRX paths. Note F4 for the performance lane.

## Cautions
- No rm/del/git clean/stash (CO-R15); write only inside this worktree's `.buk/`.
- The base compiler for comparisons is `F:/Buk-worktrees/rev-gates-1/src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe`
  (at 1aaf00252; no src/Buk.Mir change from 3cf422e1c). Pass it with `-Bukc` to `.buk/fix1/run.ps1` or `snap.ps1`.
- Probe runner: `.buk/fix1/run.ps1 -List <file> -Tag <t> [-Bukc]`. Classifier: `.buk/fix1/check.py <list> <results>`.
