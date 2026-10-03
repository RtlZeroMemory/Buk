# HANDOFF BORROW-FIX-G4B2B5 (implementer, 2026-10-03; stopped at the token budget)

Branch `slice/borrow-fix-g4b2b5` = G4B2B4's branch (034576fc, not yet landed) + WIP commits.
When G4B2B4 lands: rebase onto origin/main dropping the G4B2B4 commits (f0a8df64, eea0b13d, 034576fc).
Scratch: `F:\Buk-worktrees\borrow-fix-g4b2b5-scratch` (base compiler `base-bukc\bukc.exe` = G4B2B4 head
build; `probe.ps1 -Source <file> [-Emit hir|mir] [-Bukc]` handles `// deps:` and grants;
`cases.ps1 -Files ... [-Bukc]` prints expected vs actual).

## Done (compiler)

1. **BA10 exclusive field aliases (item 1).** `if h.F is .Some(t)` / `match h.F` under a holder that may be
   changed (var local, Change parameter; `BodyBinding.exclusiveFieldLoan`) matches the field through a
   MutView; the bindings are recorded in `BodyState.FieldAliases` and a name use reads them as the payload
   place (`fieldAliasUse` -> `BoundViewRead` of the MutView local, payload-typed); field/index steps go
   through the MutView (`fieldAliasPlace`), `change t` takes the alias's authority
   (`ArgumentBinding.authority` via `mutableViewBoundary`), Look of `t` reads in place (HIR
   `verifyPassed` and MIR `passedValue` accept a Look ViewRead of a MutView), and a value move/copy out
   (`let u = t`, `u = t`) is SEM207 (`exclusiveAliasValueProblem` in `letInitializerProblem`; return,
   aggregate, take were already SEM207). Let/Look holders keep the shared View form (SEM122 on change).
   MIR side, two pre-existing borrow bugs of field-place MutViews fixed in their owners:
   - `MirFacts.lendsHeldWriteToken` got a `stored` flag: the loan issuer (`BorrowIssue.issueHeldTokenReborrow`,
     `heldTokenComponents`) asks `stored=true` (the field holds a token BY DECLARATION); a MutView formed
     from a plain field (`let m: MutView[T] = h.F`) is lent once by the view issue, not reborrowed a second
     time (the two exclusive loans conflicted: `mv.Value = 42` was a false SEM202 on the base too).
     Cleanup verification, BorrowArguments and TokenReach keep `stored=false` (old semantics).
   - `MirFacts.formedFieldView` + `BorrowPlaces.placeWith`: a field step through a MutView formed in place
     from a held field names the narrower place (`h.P.A`), and `BorrowCalls.compilerKnownLoan`
     (`projectedFieldView`, now recursive, also case payloads through such a view) borrows that narrower
     place, so sibling bindings `Pair { A: a, B: b }` are disjoint.
2. **MIR061 PutView(change ts[k], ...) (item 2).** Owner: `BorrowRecovery` source expansion. An EXCLUSIVE
   loan of a slot holding a SHARED view (Span/View/StringView: `change ts[k]` over an array of spans)
   borrows the slot to replace the view; it no longer forwards (and so no longer "weakens") the slot's
   shared upstream loans (`BorrowForwarding.borrowsSlot`, expansion field `BorrowsSlot: LoanKind -> Place -> bool`).
   Found and fixed WRONG CODE on the base: `PutView(change hs[0].S, take a.AsSpan()); Drop(take a); Head(hs[0].S)`
   was accepted (retention into a field of a constant-index element was lost): `BorrowIssue.callRetentions`
   `argumentPlace` now resolves element places through `BorrowPlaces.argumentPlace`.
3. **False SEM351, partly (item 3).** `fresh-span-array-source-valid` fixed: `BorrowForwarding.directlyCarries`
   follows `MirField`/`MirCasePayload` to the call result (a component moved out of a borrowing call result
   is exactly materialized); the loans flow (live twins give SEM202).

## Not done

- **SEM351 `l.AddReserved(One(11, in: storage))` / `AddReserved(View(a))`** (2 marks): rejected by
  `BorrowForwarding.rejectInexactMaterialization` (`exactMaterialization`, instruction None, the call result
  is an argument of a retaining call, `consumedByTake` fails). Not investigated further.
- **SEM351 `o.In = Holder { Span: h.Span }` / `o.In.Span = h.Span` (field-store-*-valid, 2 marks)**: rejected by
  `BorrowForwarding.unretained` for a LOCAL target ("older rule": storesCarriedLoan/storesDirectBorrow),
  reached from `rejectEscapingStores` (MirStoreField). Root cause: `BorrowIssue` issues only held-token
  reborrows for a MirStoreField, not the stored value's carried loans; for a moved token
  (`MirTransfer(true, MirField(h, Span))`) not even the reborrow (lendsHeldWriteToken sees a MirTransfer).
  Suggested fix: issue the field store's loans like a whole store (`issueStoredLoans` with a carrier at the
  field path; `LoanCarrier.RetainedInto fieldPlace` works but never kills, or add a field-path StoredInto),
  then drop the local-target branch of `unretained`. Probe every consumer (let, assignment, aggregate, take,
  return, loop re-store) and the live twins.
- **Item 4 code items** not done: MirLowering `borrowedSource | _ -> true` explicit; one shared ResultRoot-source
  helper in BorrowCalls for `BorrowIssue.resultRelationSources` / `BorrowArguments.resultBorrows` /
  `BorrowAccesses`; `BorrowIssue.retainCarriedLoans` linear.
- Corpus mirrors of the new/unmarked cases are NOT written yet (tests/corpus/run/borrow-fix-g4b2b5/ ...):
  every unmarked case of tests/borrow-matrix/g4b2b5 plus g4b/x1, x2 and the unmarked g4b2b4 ba10-*,
  putview-*, fresh-span-array-source-valid.
- Tests NOT run: no focused F# classes, no corpus, no smoke, no gates, no matrix store run, no snapshot/compare.
  Only the cases below by hand. FactProducerGate: I avoided new catch-alls in gated files (BodyBinding uses
  `PlaceBinding.viewReadOfLocal`; `lendsHeldWriteToken` keeps its one catch-all; `projectedFieldView` keeps one)
  but the gate has not run.

## Case state (hand runs, current head)

- Marks removed: g4b/x1, g4b/x2, g4b2b4 ba10-var-holder-match-change, ba10-var-holder-read-after-binding-valid,
  4x putview-element-target-*, fresh-span-array-source-valid. Remaining g4b2b4 marks: addreserved-owned-temporary-valid,
  addreserved-view-temporary-valid, field-store-token-valid, field-store-product-valid, capture-run-then-holder-valid (G2C).
- New `tests/borrow-matrix/g4b2b5/` (41 cases): ba10-alias-* (BA10 consumers), putview-*/putmut-* (slot loans and
  element-field retention; `putmut-*` are struct-field spellings despite the name), fresh-span-* (call-result
  components). All give their expected outcome except `fresh-span-take-argument-valid` (marked known-failure,
  SEM124 binder limitation, unchanged).

## Newly accepted programs (guardrail list for review (a))

- BA10: g4b/x1, g4b/x2, ba10-var-holder-match-change, ba10-var-holder-read-after-binding-valid and the g4b2b5
  ba10-alias-*-valid cases (base SEM122/SEM202): an exclusive alias of a var/Change holder's field.
- Field-place MutViews: `let mv: MutView[T] = h.F; mv.Value = 42` (base false SEM202).
- putview-element-target-valid, -constant-valid (base MIR061).
- fresh-span-array-source-valid and g4b2b5 fresh-span-*-valid (base SEM351).
- Newly rejected: putview-struct-element-field-source-dropped, putmut-element-target-source-written (base: WRONG CODE accepted).

## Decisions (no public semantics beyond BA10 as ratified)

- BA10 alias bindings are payload-typed in source and stored as MutView in HIR/MIR; a whole assignment
  `t = ...` to an alias is rejected (SEM025), moving/copying the payload out is SEM207.
