# G2a / BORROW-FIX-G2A hand-off (2026-10-01, implementer 1 -> finisher)

Branch `slice/borrow-fix-g2a`, worktree `F:\Buk-worktrees\borrow-fix-g2a`, base origin/main
`2e06e46e`. Commits on top: `0e184619` + `4b92a981` (86 case programs, rebased verbatim from the
prep branch), `decd352b` (8 new matrix cases), then the WIP compiler commit that carries this file.
The WIP builds (`buk.ps1 build` green, incl. tests) but is NOT correct yet: Std.Kernel breaks
(see "Blocking now"). Nothing was reviewed. No corpus/smoke/gate run was done on it.

Scratch: `F:\Buk-worktrees\borrow-fix-g2a-scratch\s2e06\` (base compiler copy `base-bukc\bukc.exe`
= build of `4b92a981` = main `2e06e46e` code; `base-run\report.md` = base run of the 86 cases;
`base-snap-g2a\` = base snapshot of `tests/borrow-matrix/g2a` (94 cases), started through the gate,
use it for the compare; the 8 cases of `decd352b` are included). Shared base snapshot of main:
`F:\Buk-worktrees\coord-20261001\snap-2e06e46e\snapshot.json`.

## 1. Base outcomes on main 2e06e46e (86 prep cases; `base-run\report.md`)

ok 23, wrong-code 13, false-rejection 8, wrong-diagnostic 4, internal 38.
- WRONG CODE (13): RR-10 `rr10`, `rr10b`, `rr10c`; WC-15 `wc15-n01`, `-n03`, `-n04`, `-o01`, `-o02`,
  `-o03`, `-o04` (all exit 7: G10's localFlowFacts now "infers" them but without the Change-write
  join); closure carriers `cl-g4-closure-retains-field`, `r3-closure-carrier-keeps-captured-loan`;
  `r3-retained-var-narrowed-keeps-retained-loan`.
- FALSE REJECTION (8, SEM351 unless noted): `bl-i13` (SEM124, FR-25), `bl-ri02`, `r3-narrow-var-in-loop`
  (FR-14), `cb-e02`, `cb-q3` (callback-store recovery), `r3-exclusive-after-lock-and-double-store`,
  `r3-exclusive-after-lock-relock-while-live`, `r3-exclusive-var-narrowed-in-place` (the `changes` guard).
- WRONG DIAGNOSTIC (4, SEM351 for SEM202): `cb-b02`, `cb-q4`, `r3-change-pass-while-reborrow-live`,
  `r3-exclusive-var-narrowed-keeps-loan`.
- INTERNAL (38): MIR062 "relation contract ... not produced"/"inference failed" (IE-17 shapes:
  bl-i10a, bl-ri01, bl-ri05, bl-ri06, bl-ri08, bl-vt09 x2, r3 narrow/select/forward/shared-get/
  subview/var-reassigned, sg-i01d, wc15-n05 x2); MIR061 "forwarded relation cannot weaken its source
  loan" (IE-18: bl-i10c, r3 split-halves x2, view-struct-returned-whole x2); MIR061 "invalid
  compiler-known view source" (IE-19: bl-i22, r3-nested-exclusive-subslice x2); MIR006 malformed
  MirLoadLocal (IE-20: bl-ra02b, r3-generic-callable-exclusive-as-shared); NEW since prep: MIR027
  "invalid interface or conformance identity (phase=SemanticGeneric): function#191 relation boundary"
  on bl-i24 and r3-retained-var-returned-by-field x2 (not investigated).
- New cases `decd352b` on base: `ie17-take-param-reassigned-return-field` ok (SEM202) but its
  `-valid` MIR062; `ie17-local-reassigned-return-field` and `-valid` MIR062; `rr10e-stated-backed-closure`
  WRONG CODE exit 7 (a stated `backed_by(result, s)` on a closure result is never checked: P6 skipped
  callable results); `rr10f-closure-in-struct-returned` WRONG CODE exit 7 (valid twin ok);
  `rr10g-look-capture-returned` SEM351 (ok).
- Other routed items: IE-40 programs `tests/borrow-matrix/g1c/ie40-*` (marked SEM351); the three G10R2
  generic/source-free closure probes (`F:\Buk-worktrees\borrow-fix-g10r2-scratch\review-rules-sol\probes3\
  generic-closure-*.buk`, `sf-closure-*`) fail with "MIR061 scratch backing source is not resolved at
  this result" (scalar) / MIR019 (owner): an allocation-backing (G10B) / materialization (G5) problem of
  a callable invoke's result, not relation inference; recommend routing to G10B/G5 unless the RR-10
  change below changes them.

## 2. What the WIP commit changed (ported from R3, adapted to G10)

- `SemanticModel.fs` `InferredBorrowOrigin`: deleted `exclusiveAdmitted`; `relationsOf` and
  `inferredRelations` lost that parameter (Change origins alone are always an exclusive borrow).
  `CallableContract.admits`: IE-20 port (unknown result shape: a stated shared path that the supplied
  relations borrow exclusively is not admitted).
- `Concurrency.fs`: deleted `permitsChangedExclusiveReturn`.
- `MirRelationInference.fs`:
  - new `elementRootOf`, new `changeWriteFlows` (WC-15: every Change pass/receiver/capture and every
    deferred Change capture yields (root local, passed place));
  - `partialRetentionFlows` takes `canHold`; adds closure/deferred Change-capture flows, type-gated
    (R3 review-code F2 ruling: capture flows only between captures whose types can carry);
    `inferRetentions` passes its `canHold`;
  - catalog gained `CallableTypes` (callableReachableTypes); `BorrowModel` now reads it from the
    catalog (one computation); `mayCarryRelation` includes callable types (RR-10);
  - `inferFrom`: deleted `mutableLocals`, `writtenInPlace`, G10's `localFlows`, `singleStore`,
    `readingLocalFlows`, `localFlowFacts`, `readsWholeLocal`, all `changes*`, `hasCanonicalDisjoint*`,
    the inner duplicate `boundaryType`, `open System.Collections.Generic`. Replaced by ONE per-local
    join (ruling: one reader): `wholeStores` (every whole definition), `inPlaceFlows` =
    partialFlows @ changeWriteFlows, `flowTargets`; `joinedOrigins` over all whole stores (params
    seeded with their entry origin) + `retainedOrigins` (unprojected) + `incompleteOrigins`;
    `joinInto`, `passLimit`; facts tables `localFacts`/`retainedFacts` and
    `sourceFactsByLocal`/`retainedSourceFacts` over all whole stores and in-place flows, written
    parameters seeded with their entry fact (`writtenParameterEntries`); readers go through
    `localRead` (projected whole facts + unprojected in-place sources);
  - `closureFacts` (RR-10: a MirClosedThunk carries each capture's facts, flattened onto the
    closure), `DerivedView`/`payloadTarget`/`derivedFrom` (one helper for both readers: a derived
    view falls back to its operand's facts when origins are incomplete);
  - `addressBacked` recurses into struct/view struct/tuple/union fields (IE-18).
  - Entry points `inferWithWork`, `inferWithCatalogAndOwnerBacking`, `inferWithCatalog`, `infer`
    lost `mutableLocals`; callers updated: `MirSummaryScheduler.inferContract`,
    `BorrowExports.inferReturning`, `QueryTests`, `BorrowRelationTests`.
- `MirSummaryScheduler.describesResult`: callable-holding result types are described (RR-10).
- `BorrowExports.verifyResultContract`: also runs for callable-holding result types (closes rr10e).
- `BorrowRelationTests`: `relationsOf` calls updated; the old "non-admitted Change -> None" assertion
  now asserts `ExclusiveBorrow`.

NOT yet ported / not started: `BorrowRecovery` IE-19 (`recoverValue`, MirMutableSpanSlice arm: treat
an operand that is a compiler-known view reached through passes/transfers/checked predecessors as the
same one borrow, one `evaluated` peeler), FR-14 (`recoverLoadedLocal`: a genuine visited-cycle revisit
`(at, local, selection)` adds no origin; must not become a catch-all, FactProducerGateTests),
callback-store view recovery (`recoverCallbackStores`, the `| _ -> RecoveryProblem.set ... "MIR061
callback store origin is not admitted"` arm: push the compiler-known view over
`captureMap[capture]` when its operand peels to a capture-parameter load; otherwise
`RecoveryProblem.setRule` with a located SEM351 (BorrowedResultEscape at the mutation point), never
MIR061; R3's uncommitted `callerView` in `F:\Buk-worktrees\relation-ice-001` is starting text);
`compiler/borrow-solver.md` "Local values in inference" (rewrite by hand: one per-local join,
Change writes unprojected, closures carry captures); FR-25 (`bl-i13`, SEM124 in `BorrowIssue` view
sources: only if contained, else mark the case known-failure and move FR-25 to G5); IE-40.

## 3. Blocking now (first thing to do)

On the WIP every program importing Std.Kernel fails with SEM356 x3: `Map`, `Filter`, `MapError`
default bodies in `lib/Std.Kernel/src/kernel.buk` (:112, :125, :138) "do not refine the relations of
their interface method". Cause: `mayCarryRelation` now admits callable types, so a `take transform:
func...` parameter stored into the returned `MapIterator` gives `(transform, Take)` ->
`BackedBy(result.<field>, [transform])`, which the slot's contract (EL1 reading) does not state.
Choose one (record it in the commit, one-line notice to the coordinator, public semantics):
(a) keep RR-10 to closure literals: a callable-typed parameter's entry value stays independent as
before (`CallableContract.sources`: "a consumed environment is not read as a transfer source by
default") - e.g. in `inferFrom` the origin seed / `factsCore` treats a load of a parameter whose type
is only callable-holding (in `CallableTypes`, not in `RelationTypes`/`AllocationBackedTypes`) as
owned; precision gap `return take f` to the backlog with a case; or (b) make the slots' EL1 reading
state the transfer (larger, touches Std contracts). (a) is the contained choice.
Then rebuild and rerun the 25-case smoke subset `F:\Buk-worktrees\borrow-fix-g2a-scratch\cand1-in`
(`borrow-matrix.ps1 run -Path <dir> -Jobs 2 -Output <new dir>`; all 25 were SEM356 on the WIP).

## 4. Rulings in force

One reader (done: G10's localFlowFacts replaced, not kept beside); FR-25 only if contained in
`BorrowIssue`, else G5; type-gated capture flows (done), exact closure retention to the backlog; a
Change pass/capture is an in-place write into the whole local (done) - fall back to the old fail-closed
guard only for those forms if Std breaks; callback-store MIR061 -> `BorrowRecovery` recovery or SEM351.
Protocol: writer notes `C:\Users\k3nig\buk-wt\coord\borrow\fix-round-writer-notes.md` (ladder, smoke
additions, compare classification, landing, no deletions, pushes as separate commands, no force).

## 5. Next steps

1. Fix section 3; rebuild; rerun the 25-case subset, then the whole `tests/borrow-matrix/g2a` (94,
   through `heavy.ps1`); classify against `base-run`.
2. BorrowRecovery items of section 2; IE-18 recheck (addressBacked recursion may already fix the
   MIR061 cases); investigate MIR027 on bl-i24 / r3-retained-var-returned-by-field.
3. Std `.bki` relation-section compare base vs candidate (R3 scripts `bki-*.{sh,py}` in
   `F:\Buk-worktrees\relation-ice-001-scratch\`), list every changed Std relation.
4. Corpus headers: the matrix headers are hypotheses; corpus `expect-error` is an exact multiset, so set
   them from candidate output after checking each is correct; add the 8 `decd352b` cases to the corpus
   (`tests/corpus/{run,fail}/relations/g2a-*`).
5. `compiler/borrow-solver.md`; then the ladder (corpus once in background with the 3 reviews, smoke
   set + additions, ArchitectureGate, matrix store run, snapshot+compare vs `snap-2e06e46e` + the g2a
   base snapshot, format), one review round, land per the writer notes.
