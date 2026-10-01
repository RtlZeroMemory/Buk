# HANDOFF: G1a BORROW-FIX-G1A (structured reservations and capture accesses)

Written 2026-10-01 by the G1a writer at its context stop. Branch `slice/borrow-fix-g1a`
(worktree `F:\Buk-worktrees\borrow-fix-g1a`, scratch `F:\Buk-worktrees\borrow-fix-g1a-scratch`).
Branch base: origin/main `c1e2b386` (G4B2A). **origin/main has since moved to `b586f639`
(G1c: MirTransforms.expandDefers, MirFlowVerification, RuntimePlan, LlvmConcurrency): the
finisher must rebase onto it.** Not landed. The review copies and backlog are in the
ignored `.buk/reviews/borrow-fix-g1a/` of the worktree.

## Mechanism (done, in the branch)

- `BorrowAccesses.addCallAndCaptureAccesses` (MirClosedThunk arm): a closure literal's
  captures access their places where the literal is evaluated (BA2): Look = ReadAccess,
  Change = WriteAccess, Look-captured write token = `addLentTokenWrite`, retiring Take =
  MoveAccess (G10's arm, unchanged). This covers a literal argument (WC-10, A01: the
  conflicting loan may predate the call), a literal inside a wrapper or nested call, and
  `MirScopeSpawn` (WC-14, no reservation: direct work completes inside Spawn). Two other
  owners hold Look/Change captures and are skipped by reference identity:
  - structured child work: `CallAccessRules.StructuredWork`, the set that
    `addStructuredChildReservations` now returns;
  - closures stored into a carrier: `BorrowCollectedLoans.LoanedClosures`, filled by
    `BorrowIssue.issueCaptureDependencies` (the capture walk is now
    `closureCaptureDependencies`, pairing each dependency with its closure;
    `captureDependencies` is its projection). The token write stays for stored closures.
- `addStructuredChildReservations`: a Look/Change capture reserves the captured place AND
  the carried loan's place (R2b review a F1: reassigning a captured span local before the
  join is now SEM202).
- `structuredSharedLoanUses`: a structured shared loan is used by every later access, loan
  issue and structured reservation of an overlapping place, so it lasts until the join
  (WC-11; RR-12's taken Look closure: its carried shared loan is held the same way).
- `BorrowSolve.structuredReports`: an error involving a structured loan or reservation is
  reported only at that loan's first witnessed conflict point (the SEM202 flood: the split
  case `scope-child-view-body-split` keeps exactly one SEM202 at 23:9).
- `compiler/borrow-solver.md` concurrency paragraph rewritten (reservations until the join,
  captured place + carried loan, stored closures own captures by loans, literal accesses,
  Runtime Scope, per-variable captures).
- What G10/G11 already covered: G10's Take-capture MoveAccess arm (kept, reused); G11's
  argument windows (a literal beside a span argument in one call gives SEM125). RR-12,
  fx06 (WC-11 no-later-use), s03, s04, c03 were already rejected on c1e2b386.

## Findings

WC-10 fixed (fx04, fx05, a01-inline/p41, p09; controls p10, p42 stay rejected); WC-11 fixed
(fx06, fx07); WC-14 fixed (`g1a-runtime-scope-change-capture-view-live`, base accepted exit 6);
RR-12 rejected (already on base; still rejected); R2b review a F1 fixed. FR-28, DQ-04, DQ-20
NOT addressed (backlog).

## Tests (all on the branch; counts)

- New cases: 20 corpus fail + 9 corpus run (`tests/corpus/{fail,run}/memory-safety/g1a-*`),
  14 matrix cases `tests/borrow-matrix/g1a/` (matrix run: ok 14/14).
- Whole corpus on `078174ec`: **2022/2022 passed**.
- Compare (base `c1e2b386` with `base-bukc-c1e2\bukc.exe` vs candidate before the last
  commits) over tests/borrow-matrix, the three probe dirs and the memory-safety corpus:
  30 differences, all accepted->rejected (the findings) or rejected->rejected header line
  shifts; **no newly accepted program** (guardrail list empty).
  Files: `snap-before-c1e2\snapshot.json`, `snap-after2\snapshot.json`, `compare2.txt`,
  `cmp-g1a3.txt` (WC-14 base supplement); tabulator `tab.ps1`.
- Review round (one, on `078174ec`): (a) rules clear (52 probes, no unsound acceptance);
  (b) code BLOCKED on F1 only: `solveBoundaryLoans` over the 150-line gate
  (FactProducerGate); (c) tests clear. Reports: `.buk/reviews/borrow-fix-g1a/review-*.md`.
- Blocking fix applied in the last commit: the filter is lifted into
  `BorrowSolve.structuredReports`; also b-F2/F3/F4 (comment, "retiring Take", token write on
  `addLentTokenWrite`). On that commit: build green; FactProducerGate plus the focused
  g1a/scope-child/capture-demand/take-transfer/write-token corpus cases **70/70 passed**.
- NOT run yet: smoke set, ArchitectureGate, full matrix `run -Path tests/borrow-matrix`.

## Remaining steps (finisher)

1. Rebase onto origin/main (`b586f639` or later); rebuild.
2. Run, through the gate, one at a time: the whole corpus; the smoke set (agent brief filter
   plus `SharedDowngrade|ArgumentAuthority|SummaryProduction|SharedWeak|NativeCallable|
   BooleanTests|BindingHir|ResidualExitNativeTests|ResidualConstructionNativeTests|
   NativeGenericTests`); `test -Filter "Category=ArchitectureGate"`; `FactProducerGate`;
   `borrow-matrix.ps1 run -Path tests/borrow-matrix`; `buk.ps1 format`.
3. Redo the compare on the new base (take a base snapshot with that base's compiler copy;
   same paths as above) and confirm no newly accepted program.
4. Optional non-blocking items from `.buk/reviews/borrow-fix-g1a/backlog-borrow-fix-g1a.md`
   (copy that file to the coordinator).
5. Squash into one commit "G1a BORROW-FIX-G1A BORROW-FIX-ROUND-001 WC-10 WC-11 WC-14 RR-12: …"
   with the guardrail list (empty), update only the G1a row of the Execution status table
   in `roadmap/slices/BORROW-FIX-ROUND-001.md` and the G1a findings' rows of the
   consolidated table (WC-10, WC-11, WC-14, RR-12 fixed; FR-28, DQ-04, DQ-20 open), push
   `HEAD:main` fast-forward, push the branch.
