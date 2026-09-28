# BORROW-OWNERS-003 implementation handoff (impl writer 1, stopped at the token budget)

Branch `slice/borrow-owners-003`, rebased on origin/main `3ebacc43` (S1a). The WIP commit
on top of the two prep commits builds (`pwsh ./tools/buk.ps1 build` green). PLAN.md is the
design; this file is the state.

## Done (stages 1-5, 7 partly)
- D-4: `MirLowering` HirLocalDeclaration stores a borrowed-root alias non-retiring
  (`borrowedPatternLocals.Contains local`); `HirBorrowedFacts.direct` and
  `MirCleanupVerification.borrowedLocals.direct` include generic Look params (GC4);
  MIR placement admits `local := load borrowedRoot` (validBorrowedPatternProjection).
- Coordinator ruling (a): `FunctionSummaries.inferAccessSummary` roots follow immutable `let`
  aliases of parameter places (`roots` is a Dictionary; `BoundLocalDeclaration(local,false,..)`).
  If S1b lands first and deletes inferAccessSummary, DROP this edit and check
  `fail/memory-safety/generic-let-alias-param-live-view` still gives SEM202.
- D-3: `BorrowAccesses` roots loop: `MirTransfer(true, _, operand)` is a MoveAccess, except an
  owned array (`movesStableBacking`, the same predicate readValuePlaces uses). First try without
  the exception rejected Std.Runtime ChannelCreate (`Storage: take slots` under a live
  StablePointer); with it no Std/corpus program regressed on D-3 (corpus below). So D-3 stays a
  move access; "loans follow a let-moved token" is on the backlog.
- Fact: `src/Buk.Base/TokenReach.fs` (algorithm, Join step), `src/Buk.Mir/BorrowTokenReach.fs`
  (MIR adapter + `firstSharedWrite`), called from the facade `MirBorrow.verifyBoundaryLoans`
  before `solveAccesses`; `BoundaryLoanProgram.DeclaredLocals` (source let/use locals, generic
  instances mapped via FunctionApplications.LocalIds; `boundaryLoanProgram` takes
  `body.FunctionApplications`). `sharedParameters`/`sharedRoots` deleted; `addLentTokenWrite`
  only adds the access. Rule is `SharedTokenWrite of SharedTokenSource`; message names the source
  (MirSourceDiagnostics). Pattern stores into temporaries and stores out of a retired
  (MirRetireLocal / codegen discard) local are moves; fixed-array element views are not shared.
- Stage 4: HirFieldAssignment lowering materializes a MutView receiver (a field of any holder)
  as the store's root carrier (`carrier` helper).
- Stage 5: binder deletions (sharedDowngrade, sharedContainer, markReachedAuthority,
  isSharedView, LocalBinding.SharedDowngrade and every use). `rg
  "SharedDowngrade|sharedDowngrade|sharedContainer|sharedRoots|markReachedAuthority" src` shows
  only the unrelated Shared.Downgrade operation. Tuple bindings of a borrowed tuple are no longer
  discarded (`completeTupleBinding ... (isCopy || borrowedBound value)`).
- HIR adapter `src/Buk.Semantics/Hir/HirTokenReach.fs` written (not yet wired: stage 6 waits S2).
- Corpus: staged cases moved into tests/corpus (fail/ and run/ memory-safety) except the two
  SEM125 cases (still staged; need S2). New run case
  `run/memory-safety/shared-downgrade-look-tuple-pattern-read`. Committed case edits:
  `-look-holder-var-alias-index` renamed `-var-alias-pass` (index write on a MutableSpan is
  SEM079 now), `-look-mutview-alias-pass` reads via RP (i32.From(ps[0].X) is a base HIR027),
  `-look-tuple-pattern` uses an all-token tuple (mixed tuple = HIR048, IE-08).

## Corpus (whole, after stage 5): 1252 passed, 6 failed
1. `fail/memory-safety/affine-index-{closure-change,change-in-index,stale-initializer,reassigned,if-change}`:
   expected 5 SEM202, found 1. Their `Pair(a: Option[MutView[P]], ...)` writes `x.X = 7` through a
   MutView bound out of a LOOK Option: a shared downgrade (OD2b; the binder missed it). MIR now
   reports it first and skips the conflict solve. Fix the tests, not the rule: make Pair's params
   `take a: Option[MutView[P]]` (call `Pair(take a, take b)`) so the cases keep testing the
   affine-index conflicts; re-pin the counts from the actual output. Add one fail case pinning the
   Look-Option downgrade.
2. `run/generics/argument-snapshot-generic-later-take`: infrastructure HIR027 "borrowed non-Copy
   parameter cannot transfer ownership": `var current = initial` with `initial: T requires T: Copy`.
   Cause: D-4's generic Look param in `HirBorrowedFacts.direct` ignores the Copy bound (the function
   uses CopyBounds.concrete). Fix: include a generic Look param only when its type is not proven
   Copy (pass the body's Copy bounds, or exclude Copy-bound type params), in HirBorrowedFacts AND
   MirCleanupVerification.borrowedLocals (the MIR `isCopy` there is concrete too). Rerun this case,
   the staged run/generic-let-copy-copy-type and the IE-07 cases.

## Remaining
- Fix the two items above; rerun those cases, then the whole corpus once.
- Matrix: `borrow-matrix.ps1 run` (0 internal, 0 wrong code) and `snapshot` + `compare` against
  `F:\Buk-worktrees\coord-snap-3ebacc43\snapshot.json` (the C:\ one is all tool-error; snapshots
  must be written under F:). List every difference against PLAN 9.1.
- Smoke set once.
- Stage 6 after S2 lands: wire HirTokenReach.firstSharedWrite into HIR verification on imported
  executable-capsule bodies only, reusing S2's HIR027 capsule gate; new HIR code (next free after
  HIR085); F# tests from staged/SharedDowngradeCapsuleTests.draft.fs (+ fsproj + test-affinity.json
  rule); move the two SEM125 staged cases in.
- Docs: compiler/borrow-solver.md "Verification firewall"; BR-81 ledger if tracked.
- Reviews (three buk-reviewer, one message, foreground), fixes, squash as
  "S3 BORROW-OWNERS-003 ...", land after S2 (fast-forward).
- Coordinator IE items: IE-02b original probe (closeout p2/i23) now gives a located SEM207 (no
  internal error); IE-04 and IE-05 still reproduce and are not S3 roots (backlog).

## Finisher state (2026-09-28, commit after 56b2e918): step 1 done, waiting for S2
- Ruling 1: the five affine-index cases take `Pair(take a, take b)` (5 SEM202 each, unchanged);
  new `fail/memory-safety/shared-downgrade-look-option-mutview-write` (SEM202 @ 13:24, Pair's
  original Look form) and run twin `run/memory-safety/shared-downgrade-take-option-mutview-write` (7).
- Ruling 2: `HirBorrowedFacts.borrowedPatternLocals/borrowedOwnershipLocals` and
  `MirCleanupVerification.borrowedLocals/borrowedOwnershipLocals` take the body's CopyBounds
  (HIR `context.CopyBoundTypes`, MIR `MirRetirementFacts.CopyBound`, lowering `copyBound`); a
  `requires T: Copy` Look parameter is a copy. CopyBounds.concrete allowlist updated
  (OwnershipDefinitionGateTests). MirVerifierTests "SemanticGeneric cleanup facts honor generic
  Look and Change authority" updated for D-4 (unproven Look param borrowed; Copy-bound one not;
  a forged projection out of a Look param is its borrowed alias, out of Change a move).
  `run/generics/argument-snapshot-generic-later-take` passes.
- Ruling 3: StablePointer is a raw pointer but carries an Exclusive+Backing loan
  (BorrowCalls.fs:188; BA8: raw-pointer loans travel through fields, fixed arrays, owned arrays),
  so the D-3 exemption stays. Loans already follow a moved owned array (stable backing): cases
  `fail/memory-safety/owned-array-move-live-view-write` (@17:5), `-live-view-change-call` (@18:5),
  `-live-mutspan-read` (@17:5); run `owned-array-move-live-view-read` (42),
  `owned-array-move-write-after-view` (5). `let n = arr` of an OwnedArray is SEM149, so the struct
  form `H { A: take arr }` is the tested move. Comment in BorrowAccesses D-3 arm.
- Docs: compiler/borrow-solver.md "Write-token reach: the shared downgrade" / "As implemented (S3)".
  The "Verification firewall" paragraph is still the old text: update it in stage 6.
- Matrix: gated snapshot fin-snap2 vs coord-snap-3ebacc43: no verdict change, 1 internal (t1, base),
  19 diffs = 13 message/location (PLAN 9.2) + 5 new o3 cases (as expected) + t1 path noise.
  Ungated run fin-matrix-run1 had 16 OOM errors (machine memory), all fine in the gated snapshot.
- Smoke set: 1009/1009 (gated). Focused: MirVerifierTests 112/112, corpus subset 23/23.
- Whole corpus NOT rerun since the WIP (1252/6): rulings 1-2 fixed the 6.

## Remaining after S2 lands
1. Rebase onto origin/main (S1b first: DROP the FunctionSummaries let-alias edit if
   inferAccessSummary is gone and check `fail/memory-safety/generic-let-alias-param-live-view`;
   re-spell S1b's `fail/memory-safety/write-token-forward-generic-let-alias.buk` so the SEM202
   comes from the write through `g(y)` (under D-4 `let y = x` is legal), update its header, and
   remove its "D-4 re-check" backlog line (coordinator note)). S2 deleted binder `conflictAt`;
   R2/R2b edited capture rules: keep both sides.
2. Stage 6: in `HirOwnershipVerification.verifyBody`, when
   `HirExpressionVerification.importedGenericBodyWithFacts context (Some body)`, run
   `HirTokenReach.firstSharedWrite context.TypeDefinitions body` and fail with HIR086
   (next free code; check S2 did not take it). F# tests from staged/SharedDowngradeCapsuleTests.draft.fs
   (new file + fsproj + development/test-affinity.json rule). Move the two staged SEM125 cases in.
   Update the "Verification firewall" paragraph.
3. Whole corpus (gated, background) + three reviewers (foreground, one message); fix blocking only.
4. Squash "S3 BORROW-OWNERS-003 ...", rebase, rebuild, corpus + smoke if main moved, push HEAD:main,
   push branch. All heavy runs through `pwsh C:\Users\k3nig\buk-wt\coord\borrow\heavy.ps1 ...`.

## Finisher 2 state (2026-09-28, stopped at the token budget): review round done, BLOCKED
Commit on slice/borrow-owners-003 after 3a38d4ad (rebased on bc64d331; origin/main has since moved to
1ff059e9, R8: rebase again, keep both sides).
Done since "Finisher state":
- Rebased on S2/S1b/R5/R6 (squashed to one commit first). FunctionSummaries let-alias edit dropped
  (S1b deleted inferAccessSummary); generic-let-alias-param-live-view still SEM202.
- S1b's write-token-forward-generic-let-alias re-spelled (SEM202 @ 20:5 from g(y); header explains D-4);
  run twin write-token-forward-generic-let-alias-no-call (42). A read-only callable is still rejected
  (a Look callable is lent the token exclusively, OD2b), so the old "must run" note was wrong.
- Stage 6: HirOwnershipVerification.verifySharedDowngrade -> HIR086 on imported capsule bodies
  (importedGenericBodyWithFacts). tests/Buk.Tests/SharedDowngradeTests.fs (HIR086/MIR agreement theory,
  10 rows) + fsproj + test-affinity (borrow rule). Two SEM125 staged cases moved in; both pass.
- NEW soundness fix found in stage 6: D-4 let alias of a token was a separate place (wrong code:
  `let t = w; let r = w.AsSpan(); W(t); ReadS(r)` exited 7). MirFacts.lendsHeldWriteToken now treats a
  token local read in place as an exclusive reborrow. Cases: fail concrete-let-alias-write-under-root-view
  (3 SEM202), -view-then-root-write (SEM202), run concrete-let-alias-write-after-root-view (7);
  concrete-let-alias-token-twice now SEM125 (was compiling).
- Docs: borrow-solver.md firewall paragraph rewritten (HIR086), S3 section notes reborrow and capsules.
- Evidence: focused (SharedDowngrade, ArgumentAuthority, MirVerifier, gate, corpus subset) run before the
  reborrow fix: only the two issues then fixed failed. Reviewer (b) ran SharedDowngrade|OwnershipDefinitionGate|
  MirVerifierTests 128/128 and ArgumentAuthority|ProjectionHostile|OwnershipAgreement 77/77 on 3a38d4ad.
  Whole corpus + focused classes was running through heavy.ps1 at the stop:
  log F:\Buk-worktrees\borrow-owners-003-scratch\fin-corpus1.log (it will show the two swapped owned-array
  pins as failures; those are fixed in the handoff commit). Smoke set not rerun since the rebase.
- Review round 1: all three blocked. See review-round1-summary.md: blocking items 1-4 remain.

## Remaining
1. Rebase on origin/main (R8 changed closure capture lowering).
2. Fix blocking 1-3 in BorrowTokenReach and HirTokenReach together (moves only for pattern bindings;
   Change pass of a Shared token is a write use; immutable non-token pattern bindings are ImmutableHolder),
   with corpus cases and SharedDowngradeTests rows for each. Decide blocking 4 (D-4 alias for a cleanup T,
   pre-existing MIR032): fix in D-4 lowering or record as out of scope with the coordinator.
3. Whole corpus + smoke set through heavy.ps1; matrix run of o3/m8 (-Filter) through the gate.
4. No second review round (BA5); squash "S3 BORROW-OWNERS-003 ...", land by fast-forward, push branch.

## Finisher 3 state (2026-09-28)
Rebased on 1ff059e9 (R8, clean). Review blocking items fixed in both adapters:
1. Temporaries carry reach: BorrowTokenReach `moves` = pattern binding (MirBody.SourcePatternLocals, new
   authority-bound field from HirFacts.bodyPatternLocals, mapped to instances in BoundaryLoanProgram.PatternLocals)
   or a retiring transfer of a whole local (a match subject moved into its temporary) or a read out of a retired
   local. Field-store carriers and match results keep the reach they read.
2. Every pass of a token (Look, Change, Take) is a write use in both adapters. Binder: GetDisjointMut outside
   Std.Kernel needs a mutable receiver place (SEM202, was infrastructure HIR026).
3. Immutable non-token pattern bindings are ImmutableHolder in both adapters.
4. Out of scope (backlog).
Evidence: corpus + SharedDowngrade/MirVerifier/ArgumentAuthority/PrimitiveMemory 1566/1566 (fin3-corpus2.log);
smoke 1009/1009 (fin3-smoke2.log); reviewer probe sets rerun (fin3-p14.txt: no wrong code beyond backlog items).
Remaining: matrix run + snapshot/compare (fin3-matrix-run, fin3-snap), squash, land.
Matrix (finisher 3): audit run 460 ok / 58 unsupported, no not-ok (fin3-matrix-run); m6/m7/m8/o3/t1 run 134 ok,
t1 known-failure LNK006 (base), m7/i1-erased-arg-let-bound-span wrong-diagnostic SEM125 for SEM202 (S2's argument
rule, not S3). Snapshot fin3-snap2 (654) vs coord-snap-3ebacc43: no accept/reject flip, no new internal error;
verdict-code changes lt03 (binder SEM202 gone, known), b8/cv05, b8/mm01, m7/i1-erased (SEM202 -> SEM125: S2);
message/location changes: SEM125 wording (S2), mall/m8 SEM202 wording (PLAN 9.2), m7 i2 (S1b/S2); o3 5 new cases.
Compare file: F:/Buk-worktrees/borrow-owners-003-scratch/fin3-compare2.txt.
