# BORROW-FIX-G10B hand-off (2026-10-02, writer 2; writer 3 update first)

## Writer 3 update (paused: drive F: full)

- Std blocker FIXED: `BorrowForwarding.carriesLoan` now lets a carrier that holds no view but is
  allocation-backed carry only allocation backing loans (a raw pointer or view loan never reaches
  an owner/claim; ruling B3). One view gate `BorrowRecovery.canCarryView` (Exports, Forwarding use
  it). All 20 Std packages build (`bki-cand2`). Std `.bki` compare vs `bki-base1`: the ONLY relation
  change is Std.Memory `StringMap.Add`: `backed|r|p1` -> `backed|r|p0,p1` (true: Add stores
  `take key` String into self's list; declarations/generics hashes follow from it).
- New case `g10b-raw-pointer-owner-shared-valid` (Channel.Create shape). Fixed malformed writer-2
  cases (fail-param-storage-valid, helper-store-change-param-default-valid, retain-claim-outer-valid,
  param-allocator-store-change-param, ownedarray-set-outer, box-in-box-outer header). Marks: G5 on
  generic-closure-scalar, sf-closure-scalar, sf-closure-owner; G10B2 on option-store-inner-valid;
  `g10b-upgrade-claim-escapes` marked internal-error HIR047 (pre-existing on base, also without a
  scratch block: returning `weak.Upgrade()` of a use-bound Weak; backlog).
- Rebased onto 00f81d0e (G1b) as local commit (not pushed). Base worktree for the base compiler:
  `F:/Buk-worktrees/borrow-fix-g10b-scratch/base2-src` (detached 00f81d0e), build failed on disk.
- Remaining: rebuild; rerun g10/g10b matrix; corpus mirrors; full ladder; base supplement snapshot
  with a 00f81d0e compiler + after snapshot + compare; review; land.

Branch `slice/borrow-fix-g10b`, worktree `F:\Buk-worktrees\borrow-fix-g10b`, base origin/main
`63ddeb94`. Writer 2 stopped at its token budget (300k) at a buildable WIP commit. Scratch:
`F:\Buk-worktrees\borrow-fix-g10b-scratch\` (base compiler `base-bukc\`, probe helpers
`probe.ps1` / `dbg.ps1`, corpus-mirror generator `mirror.py`, Std `.bki` scripts `bki-hash.sh`
with `stdall\`; run directories `run-w2-*`).

## BLOCKER found first (fix before anything else)

The branch breaks Std: the Std-wide build (`bash bki-hash.sh <label> <bukc> stdall`) passes with
the base compiler (`bki-base1`) and FAILS with the candidate (`bki-cand1/build.log`):
`lib/Std.Runtime/src/runtime.buk:1228` `Channel.Create` SEM351, an unauthenticated
`ExclusiveLoan` of local 893 carried by local 482 at the return of `ChannelEndpoints`. It is NOT
caused by writer 2's changes: it persists with the backing-only recovery switched off and with the
retention-holder change reverted. Cause (hypothesis, not proven): writer 1's widened
`BorrowRecovery.canCarryLoan` (AllocationBackedTypes) makes the GENERAL recovery/forwarding treat an
allocation-backed aggregate (`ChannelControl[T]`, which holds a raw `Slots` pointer from
`slots.StablePointer()` and the `OwnedArray` `Storage`) as a view carrier, so the exclusive loan
behind the raw pointer travels through `Shared.Create(take control)` / `Retain` into the result.
Direction: allocation-backed carriers should carry only allocation backing loans in the general
recovery (or the widened gate should apply only where backing loans are issued and forwarded). Every
program that imports Std.Runtime fails today, so no corpus, smoke or snapshot run is meaningful
until this is fixed. Reproduce: `bash F:/Buk-worktrees/borrow-fix-g10b-scratch/bki-hash.sh candN
<candidate bukc.exe> F:/Buk-worktrees/borrow-fix-g10b-scratch/stdall`.

## State of each item (verdicts from direct matrix runs `run-w2-3`..`run-w2-7`)

1. RR-11 retention (`g10-rr11b-scratch-list-retained-outer`): SEM202 (writer 1). Mark removed.
2. Caller default (slot, callable value, callable parameter, template application): FIXED in the
   scratch backing recovery only. `BorrowRecovery.recoverAllocationBacking` (used by
   `BorrowIssue.issueScratchBackingLoans`) sets `AllocationBackingOnly`; then
   (a) `undescribedBacking`: a call whose contract states no result fact other than `Owned` (the EL1
   reading reads a no-view result as owned) and whose result type is allocation-backed is followed
   into every argument that can carry backing, a callable value included (its closure captures);
   (b) operation backing (`Retain`, `Downgrade`, `Upgrade`) is followed into its operand;
   (c) callable types are recovery carriers (`carriesBacking`). No argument storage is lent, so
   `g10b-interface-claim-outer-valid` stays accepted. Now ok: interface-scratch-claim-escapes (mark
   removed), local-callable, callable-param, generic-id, sf-generic-id; valid neighbours ok. Direct
   `shared.Retain()` returned from a scratch block was ALSO wrong code (base too); now SEM351
   (`g10b-retain-claim-escapes`).
3. Failure payload: FIXED. `BorrowExports.authenticateFailureBacking`: a failure value that holds no
   view but is allocation-backed (`canCarryLoan`) and carries an allocation backing loan of a
   non-parameter local (a scratch owner) is SEM351. `g10-rr11b-scratch-fail-escape` (mark removed)
   and `g10b-fail-holder-escape` ok.
4. Take into a Change parameter: FIXED for a local scratch: `MirSummaryScheduler.RetentionHolders`
   now includes `AllocationBackedTypes`, so a body that stores a Take owner into a Change parameter
   states the retention. `g10-rr11b-scratch-helper-store-change-param` (mark removed) and
   `g10b-sf-helper-store-change-param` reject. NOT done: the allocator-parameter half (the
   "target retains storage" fact, then removing `BorrowForwarding.unretained`'s
   `parameterAllocationBacking` exemption): new case `g10b-param-allocator-store-change-param`
   carries a `known-failure: wrong-code` mark naming G10B2. This retention change alters Std `.bki`
   relations (Std.Memory `StringMap.Add` gains `backed|r|p0,p1`, loses `backed|r|p1`, seen before the
   Std.Runtime failure stopped the compare): classify after the blocker is fixed.
5. Generic closure probes (`g10b-generic-closure-scalar`, sf twins): internal MIR061 "scratch
   backing source is not resolved", same on base. Debug: `scratchAllocatorOwners` is asked for an
   allocator local (`LocalId 19/33`, a `Look` pass) at a point of another graph (recovery crossed
   into a callee or application body). Not inside the backing rule itself: route to G5 and mark
   (`known-failure: internal-error MIR061 ... (G5)`), not yet marked.
6. SEM329 retirement and `g10b-option-store-inner-valid` (binder false rejection): G10B2, not
   started (see the backlog's first two lines).

## New cases this run (tests/borrow-matrix/g10b/)

`g10b-fail-param-storage-valid`, `g10b-retain-claim-escapes`, `g10b-retain-claim-outer-valid`,
`g10b-downgrade-weak-escapes`, `g10b-upgrade-claim-escapes`, `g10b-callable-param-claim-outer-valid`,
`g10b-helper-store-change-param-default-valid`, `g10b-param-allocator-store-change-param` (marked).
The last six are not yet run. Base supplement snapshot of `tests/borrow-matrix/g10b` with
`base-bukc` NOT yet taken (the old `snap-base` read broken early versions).

## Remaining steps

1. Fix the Std.Runtime blocker; rerun the Std build and the `.bki` section compare
   (`bki-extract.py` / `bki-sections.py` in `F:\Buk-worktrees\relation-ice-001-scratch\`).
2. Run g10, g10b (gate; a run `run-w2-8` was queued on an intermediate binary: ignore it); mark
   every still-failing case (generic-closure -> G5; option-store-inner-valid -> G10B2; any other).
3. Corpus mirrors: `python mirror.py <results.json> F:/Buk-worktrees/borrow-fix-g10b/tests/corpus
   <names...>` (writes only new files, only ok file cases).
4. Ladder: corpus, smoke set (all notes' additions incl. ScratchStorage), ArchitectureGate, store run
   (0 stale marks), format; base supplement + after snapshot + compare; list every lost acceptance.
5. One review round, land, update the G10B row (and add G10B2) and RR-11's row.
