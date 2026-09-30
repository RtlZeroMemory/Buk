# G10 handoff 3 (third Claude finisher, 2026-09-30): NOT landed, green on base 97e8287d

Branch `slice/borrow-fix-g10`, pushed; it sits on origin/main `97e8287d` (G4b part 1). origin/main is now `5fd8945d`
(G9B): ONE more rebase and ladder remain. Worktree `F:\Buk-worktrees\borrow-fix-g10`; no background run is left.
Scratch `F:\Buk-worktrees\borrow-fix-g10-scratch-claude\`: mine are `f3-*`; `base-main-2\` = built detached worktree at
`97e8287d`; reviewer probes `rv-src-k7q2\`; `f3-lib.sh` (`mk <name> < file.buk`, candidate and base); `f3-cmp.py`
(classifier of two snapshots); `f3-commit-message.txt` (the commit message draft). Pre-rebase state: local branch
`g10-f3-prerebase` (on `d2a40d33`).

## Fixes since 0a4421bc

- B3 (ruling): `src/Buk.Mir/BorrowAccesses.fs`: `takeAccess` and `addTransferAccess` record `MoveAccess` (the
  `TransferAccess` kind and its solver arm in `Relations.fs` are gone); `addTerminatorAccesses` records the Take payload
  of `MirBoxCreate`/`MirSystemBoxAllocate` in `AccessPass.OwnerCreationPayloads`; `addStableOwnerAccesses` does not
  expand those moves to stable sources. Every other move reaches the stable sources, as on main. `var q = p` of a
  self-referential aggregate is rejected as on main.
- B4 (ruling): `src/Buk.Base/BoundaryRelations.fs` `RelationDescriptor.refines signature expected actual` / `satisfies`
  drop allocation backing on both sides; callers: `MirSummaryScheduler.fs` (3), `MirContracts.fs`
  `invalidSpecializedTarget`, `SemanticModel.fs` `CallableContract.admits`, `ProjectionConformanceVerify.fs`.
  `MirRelationInference.fs` `undescribedIndependent` (used by `callFacts`).
- Base internal MIR062 (reassigned Take parameter): `MirRelationInference.fs` `localFlows` and the single-store loop.
- Review d F1/F2: the B3 narrowing above; cases `g10-stable-owner-union-payload-take`, `-replace`,
  `g10-stable-owner-rebound-list-element`.
- Rebase on `97e8287d`: `BorrowCalls.compilerKnownLoan` = G10's classifier, then G4b's `projectedFieldView`
  (allowlist entry `projectedFieldView`, 1, in place of main's `compilerKnownLoan`, 1).
- g4a2 `store-look-span-field-assign-branch-reset-then-return`: mark was changed to `internal-error MIR062`. G9B has
  landed since: at the rebase take main's version of that file and see what the case gives.
- 14 new g10 cases (matrix + corpus): selfref, take-param-reassign (3), interface (4), scratch-claim-direct,
  g10b-interface-scratch-claim-escapes (matrix only, known-failure, first G10B item), stable-owner (3).

## What ran, on which commit

- On `f967ef7b`+format (rebased on `97e8287d`, nested `projectedFieldView`; identical compiler source to the
  final commit): store run `f3-store-3`: 1,037 cases, 925 ok, 58 unsupported, 54 known-failure, 0 wrong code, 0 stale;
  snapshots `f3-snap-after3` / `f3-snap-base3` (base = `base-main-2`), 2,269 programs; smoke set + ScratchStorage +
  FactProducerGate + ArchitectureGate (`f3-smoke3.log`): 1,201/1,202, the one failure = the allowlist entry (fixed).
- On the inline variant of `compilerKnownLoan` (behaviour-identical, since restored to the nested form): whole corpus
  `f3-corpus3.log`: 1,768/1,770; the 2 failures were the headers of the two union-payload cases (corrected: 2 and 6
  SEM202, as main reports them).
- On the final commit: `f3-final-focus2.log`: FactProducerGate, ArchitectureGate, BorrowRelation, the FfiTests
  stable-backing test and the three `g10-stable-owner` corpus cases: 178/178.
- Format: clean.

## Compare (tool: 190 differ; classification in `f3-cmp3.txt`)

- accepted -> rejected 43: rr04a-e, rr05a-c, rr08, rr11 and their g10 twins, box/s5, leading-destination (RR-46),
  helper/shared scratch escapes, scratch-claim-direct; fx06 and rr12 (headers expect the rejection). All (a).
- internal -> rejected 4, internal -> accepted 3: take-param-reassign cases; rr15c (expects accept). (a).
- rejected -> accepted 1: `borrow-backlog-2026-09-probes/f12-take-of-borrowing-result` (b), confirmed by review d.
- internal text 2: i24 (MIR062 -> MIR027, still internal, in the backlog) and the g4a2 case.
- count only 2 (`g10-stable-owner-rebound-list-element`), message/position only 135. Nothing unexplained.
- Newly rejected, found by review d, no stored case: `list.Add(take arr)` of an OwnedArray under a live span (b08).

## Reviews

Round of three: done earlier. Targeted rules review (review d): finished, verdict BLOCKED on F1/F2; both repaired by
the narrowing, NOT re-reviewed. Report `review-d-rules.md`; non-blocking items in `backlog-borrow-fix-g10.md`.

## Remaining steps

1. `git fetch; git rebase origin/main` (5fd8945d). Expect conflicts in the g4a2 case mark (take main's), maybe
   `BorrowTokenReach.fs` (G10's classifier vs G9B's 62 lines), the allowlist, the status table and consolidated rows.
2. Build; new base worktree at the new main in a NEW folder; whole corpus; smoke set + gates; store run (0 stale);
   after and base snapshots over the six paths; `compare`; classify with `f3-cmp.py`.
3. The G10 status row and the consolidated rows (RR-04, 05, 08, 11, 33, 36, new RR-46) are already written as
   "landed in this commit": refresh the counts in the status row.
4. Squash, commit with `f3-commit-message.txt` (refresh base and counts), `git push origin HEAD:main`, push the branch.
