# HANDOFF: G4B2C / BORROW-FIX-G4B2C (writer 1, stopped at ~315k tokens before the reviews)

Branch `slice/borrow-fix-g4b2c`, one WIP commit on origin/main `c1e2b386` (G4B2A; G11 under it).
Base compiler copy (on `d9c5fc20`): `F:\Buk-worktrees\borrow-fix-g4b2c-scratch\base-bukc\bukc.exe`.

## Items (all implemented, builds, cases pass on the rebased build)

1. **g4br/y1** (carrier token passed by Take/Change): `src/Buk.Mir/BorrowTokenReach.fs` `writeUse` now
   returns a list: a pass is Write (token, or Change with a MutView) AND Escape (Take/Change, non-Copy).
   HIR twin `src/Buk.Semantics/Hir/HirTokenReach.fs` `tokenUses`. y1 mark removed.
2. **One-body duplicate** (`x.S = c.Span; W(c.Span); W(x.S)`): `src/Buk.Mir/BorrowIssue.fs` `collectLoans`
   issues `issueHeldTokenReborrow` for a `MirStoreField` whose value lends a held token, unless the source
   root is a Look parameter; carrier `StoredInto(local, pointId)` (whole local, killed when the store
   re-executes; a RetainedInto carrier wrongly rejected the in-loop valid case).
3. **F-B** (`t.Other = t.Span` in a Change parameter): `src/Buk.Base/TokenReach.fs` `lentStore` (lent or
   carried value into a LentHolder target; `lent` hoisted, facts gain `LentBindings`); called from
   BorrowTokenReach `storeUse` and HirTokenReach `statementUses`, excluding a store that overwrites the
   place it reads (`overwritesSource`/`readPath`, e.g. `t.Other = (change t.Other)[0..2]`).
4. **s9** (aggregate around a token read in place, handed on): `TokenReach.handOff` = `escape` or
   `aggregateReadsHeldToken` (body field `HeldToken`: MIR `lendsHeldWriteToken` minus whole-local loads;
   HIR named-field chain, not tuple), new source `SharedTokenSource.InPlaceAggregate` (message in
   `src/Buk.Compiler/MirSourceDiagnostics.fs`). Used for Take/Change passes and failure values; a result
   stays `escape` (its projected relation carries it, case i4v5 accepted). s9 mark removed.
5. **g4b2a/i2** NOT done: owner is the stable-backing mechanism (G4B2A landed it marked for us). Diagnosis
   from G4B2A: an explicit `IntoIter` local is its own owner, so dropping it is not traced to the array's
   backing. Goes first in the backlog / to the coordinator.

## Cases
- `tests/borrow-matrix/g4b2c/` 38 cases (i3v2 marked known-failure SEM351, base parity of the forwarding
  check); corpus `tests/corpus/{fail,run}/memory-safety/g4b2c-*` 18 fail + 10 run.
- Expectation changes: `g9b/esc-take-span-store-change-field-holder` (+corpus twin) SEM351 -> SEM202;
  `g4a2/valid-{change,owned,take}-span-take-argument-product` marked known-failure false-rejection SEM202
  (G4B2B), their corpus twins now expect SEM202 (coordinator notified).

## Ran
- Probes (scratch p1..p4) on base and new compilers.
- Snapshot compare (on `d9c5fc20`, before = base-bukc, 2,613 programs; scratch `snap-before`,
  `snap-after`, `compare.txt`): 28 differ. (a) fixed: s9, y1 and the 18 new g4b2c rejections (base:
  accepted wrong code). Newly accepted: NONE. Lost acceptances: 3 safe programs (+3 corpus twins), the
  g4a2 take-argument-product trio, by the fail-closed ruling. Diagnostic moves (still rejected): i3c, i3g,
  g9b/esc-take-span-store-change-field-holder SEM351 -> SEM202; i4h message text; t1 LNK006 path text.
- Rebased build OK; matrix store (`tests/borrow-matrix`, scratch `store1`): 1,302 cases: 1,201 ok,
  58 unsupported, 43 known-failure, 0 stale, 0 internal, 0 wrong code.
- NOT run: whole corpus, smoke set, ArchitectureGate (FactProducerGate: `writeUse`/`storeUse`/
  `terminatorUse`/`collectLoans` keep one catch-all each; check it), compare on the rebased base,
  reviews.

## Remaining steps
1. Squash; rebase on origin/main; build.
2. Background corpus (`test -Filter "Category=Corpus"`) + three foreground buk-reviewer reviews
   ((a) rules: hunt a remaining second-writer shape, confirm the 3 lost acceptances and no newly accepted;
   (b) code; (c) tests). Then smoke set with all notes additions, ArchitectureGate, format.
3. Backlog file `.buk/reviews/borrow-fix-g4b2c/backlog-borrow-fix-g4b2c.md` (item 5 diagnosis first).
4. Add row `| 2 (follow-up) | G4B2C / BORROW-FIX-G4B2C | ... |` after the G4B2 row of the Execution
   status table in `roadmap/slices/BORROW-FIX-ROUND-001.md`; land (`git push origin HEAD:main`).
