# HANDOFF BORROW-FIX-G4B2B5 (lander 1, 2026-10-04; stopped at the token budget)

Branch `slice/borrow-fix-g4b2b5` rebased on origin/main c8fbaaf0 (SMALL1), WIP commits on top (squash at landing).
Base compiler: `F:\Buk-worktrees\coord-20261002\compiler-ba7db8da\bukc.exe`; baseline snapshot
`F:\Buk-worktrees\coord-20261002\snap-ba7db8da\snapshot.json`. Scratch `F:\Buk-worktrees\borrow-fix-g4b2b5-scratch`
(`probe.ps1 -Source <f> -Name <unique> [-Bukc]`). Earlier implementer notes: git history of this file (cdabea64, bdc885ea).
Backlog: `.buk/reviews/borrow-fix-g4b2b5/backlog-borrow-fix-g4b2b5.md` (force-added; .buk is gitignored).
Review reports (round 1, all three BLOCKED) are in this conversation's lander report to the coordinator; reviewers'
probes: `scratch\review-a\` (q*, w*, p*), `scratch\review-b\` (p-*, s-*, t-*), `scratch\review-c\`.

## Lander 1 done (BA10 kept, not reverted)

- 10 g4b regressions fixed: alias member calls take the general receiver route (`BodyBinding.localReceiverRoute`);
  read-only storage observers through the alias MutView (`HirExpressionVerification.verifyObserved`,
  `MirValueVerification.verifyObserved`); tuple elements projected through a view are lent (`MirFacts.lendsHeldWriteToken`
  structOwner); `take`/transfer of an alias SEM207 (`BodyState.transferAuthority`). a6/h1 expected SEM019 -> SEM207.
- createdOrdinary split under the 60-line ceiling (`createdByCall`).
- New cases g4b2b5 ba10-alias-method-change-valid, -method-holder-write, -tuple-holder-write, -tuple-match-valid,
  -tuple-write-after-valid (+ corpus mirrors).
- After review: `is` on an alias subject matches through the alias MutView (`aliasSubject`; q01/q11 run 41, q04 SEM202);
  `p.A` field step of an alias reads the field place (`fieldAliasStep`, `PlaceBinding.fieldPlaceRoot`/`viewReadOfLocal`
  generalized); arm-evidence of an exclusive match reads alias payload types (`aliasEvidence`); discovery locals name
  aliases by payload type; whole-holder reborrows walk tuples and reborrow token-carrying fixed-array fields whole
  (`BorrowIssue.carriesToken`, `declaredHeldTokens`, unchecked `issueTokenReborrow`): w03/w04 now SEM125.
  z5/z6 matrix: `accept 0` + known-failure false-rejection SEM202; corpus mirrors rewritten in place as SEM202 neighbours.
  HIR ownership: a match on a View/MutView local subject does not retire it (`HirOwnershipVerification` HirMatch).

## OPEN (blocking landing)

1. `match` on an alias subject (q03, q09, q15, q16 in scratch\review-a): MIR032 internal error: MIR lowering/verification
   still retires the MutView match subject local (HIR side fixed). Fix in MirLowering's match subject handling (a
   View/MutView local subject is observed, not transferred) or route `match` alias subjects like `is`. Base accepted (41).
2. Corpus duplicate-count headers: 13 corpus fail cases failed in the ladder (tests.log in
   `scratch\ladder-1004-023344`): `expect-error` multiplicity differs (e.g. SEM202 x3/x6/x8/x10). Re-run each with the
   current compiler and write the exact multiset; `fail/borrow-fix-g2b3/getter-result-field-let-write-read.buk` changed
   SEM351 -> SEM202 x2 (from implementer 2's createdFacts/directlyCarries) - classify (likely more precise, both reject).
3. Verify: (b)F2 probes `scratch\review-b\s-pfieldlook`, `s-pfieldcount`, `r-pfieldassign`, `r-wholeandpart` after
   `fieldAliasStep`; fixed-array whole holder w05 still runs 14 and field-path holder w02 still runs 14 (both
   pre-existing wrong code on base): either fix (the w05 loan seems not to reach `s.A[0]`'s use) or mark both as
   `known-failure: wrong-code` cases + backlog.
4. Add cases for the review findings: q11/q09/q15 valid + q04 SEM202; w03/w04 SEM125 + sequential valid twins; review (c)
   F4 twins (putview-local-source-dropped, capture of an alias c1/c2/c3, Change-param holder write p1).
5. Then: format, focused classes, matrix g4b2b5/g4b2b4/g4b/g4br/small1, the ladder ONCE, update the G4B2B5 roadmap row
   (known limitations: whole-alias-reassigned-valid, z5/z6 mutating member through alias, finishLoop item), squash,
   push as `slice/borrow-fix-g4b2b5-land`.

## Tests run (lander 1)

- Focused classes 388/388 at e404fc6f+createdByCall (before the review fixes).
- Matrix g4b2b5+g4b2b4+g4b+g4br at that point: ok 296, known-failure 12 (+ z5/z6 since re-marked).
- Ladder at e03395d0: tests 5052/5065 (13 corpus count failures above); store/snapshot/compare INVALID (the compiler was
  rebuilt under it). Nothing has run on the current head beyond single probes.
