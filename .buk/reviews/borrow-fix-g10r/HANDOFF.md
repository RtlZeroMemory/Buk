# BORROW-FIX-G10R hand-off (writer 1, stopped at the token boundary, 2026-10-01)

Branch `slice/borrow-fix-g10r`, base origin/main `05a787af`. Worktree `F:\Buk-worktrees\borrow-fix-g10r`.
Scratch `F:\Buk-worktrees\borrow-fix-g10r-scratch\` (base compiler copy in `base-bukc\`, before snapshot in
`snap-before\snapshot.json`, taken on the base build WITH the three g10r cases already added).

## Diagnosis and fix of the four failures (all four now pass)

1. ResidualExit "container-exits" MIR032 (list-partial: `use items: List[Resource]`, `for value in take items { break; }`).
   G10 made `MirTransforms.addReclaims` reclaim a storage owner at its `MirStorageDead`. The `for` iterator's
   cleanup runs at the function exit, AFTER its scope end (it Take-retires the local there), so the reclaim
   retired the local before that read. Fix (same owner, `addReclaims`): a backward liveness (`reads`,
   `readBefore`, `liveIn`, `reclaimedAtScopeEnd`); a scope end reclaims (and ends availability) only when no
   later instruction reads the local before it is declared again. The G10 scratch/loop cases that need the
   scope-end reclaim keep it (checked: without any scope-end reclaim they are MIR042).
2./3. ResidualConstruction "construction"/"source-free" MIR061 invalid imported boundary place
   (`OwnedArray[Stored].Create(2, [storage] |index| Initialize(index, in: storage))`). Allocation backing now
   gives the initializer closure a relation on an element FIELD path (`BackedBy(result.Items, env.storage)`);
   `BorrowIssue` (the call-loan issuer, `carrierFor`) resolved the initializer's path in the OwnedArray type.
   Fix: resolve it in the element type (`MirOwnedArray element`) and prefix the element range, as before.
4. NativeGeneric "consuming From preserves allocated diagnostic backing" false SEM356.
   G10's inference now describes `From(take value: String): AppError { AppError { Message: take value } }` as a
   Take transfer `BackedBy(result.Message, [value])`; `RelationDescriptor.refines` (B4) compared every Take
   transfer, and the generic `From[S]` slot states nothing. Fix: `refines`/`satisfies` take
   `holdsNoView: BoundaryPlace -> bool`; a transfer from an input whose type has no borrowed path is
   allocation backing (not compared), every other transfer still is (g10-interface-take-transfer-unstated keeps
   its SEM202s). One predicate owner: `BorrowClassifier.holdsNoView` (SemanticModel.fs). Callers:
   MirSummaryScheduler (`refinesContract` with `program.Classifier`: generic parameters unknown -> compared;
   used by the SEM356 member/default checks and P3b `associatedRelations`), MirContracts verifier
   (`targetHoldsNoView`), `CallableContract.admits`; ProjectionConformanceVerify passes `fun _ -> false`
   (no classifier over projected types: fail-closed; backlog item). BorrowRelationTests: `noView` helper and a
   new transfer/holdsNoView assertion block.

## What ran (worktree build of the fix, before `format`; format changed whitespace only)

- Base reproduction: the three classes, 4 failed / 50 passed.
- After the fix: `test -Filter ResidualExit|ResidualConstruction|NativeGeneric|BorrowRelationTests` 145/145.
- `borrow-matrix run -Path tests/borrow-matrix/g10r`: ok 3 (base: 1 internal, 2 false rejections... see
  cases: MIR032, MIR061 internal; SEM356 false rejection).
- NOT run yet: after snapshot + compare, whole corpus, smoke set (with all notes' additions), ArchitectureGate,
  stored matrix run, review round, landing.

## Remaining steps

1. `pwsh ./tools/buk.ps1 build` (after format).
2. After snapshot with the same `-Path` list as the notes (six paths) to a new dir on F:, then
   `borrow-matrix.ps1 compare -Baseline F:\Buk-worktrees\borrow-fix-g10r-scratch\snap-before\snapshot.json`.
   Expected: only the three g10r cases change (internal/false-rejection -> accept 42). Any other difference is (c).
   Probes worth adding for reviewer (a): a From/interface conformance whose Take input HOLDS a view (must stay
   SEM356/SEM202); a callable coercion `|take s: String| ...` to `func take(String): AppError` (now admitted
   by `admits`); an initializer closure returning a struct with a Span field borrowed from a captured array
   (loan must be carried per element, a later write must conflict).
3. Ladder: whole corpus, smoke set + notes' additions, ArchitectureGate, stored matrix run, format.
4. One review round (three foreground buk-reviewer), blocking fixes, backlog file.
5. Land per notes: squash, message `G10R BORROW-FIX-G10R BORROW-FIX-ROUND-001: ...`, add the row
   "1 (repair) | G10R / BORROW-FIX-G10R" after the G10 row of the Execution status table in
   roadmap/slices/BORROW-FIX-ROUND-001.md (no other row), rebase, rebuild, push fast-forward, push branch.
   G11 edits BorrowAccesses/BorrowArguments/MirLowering argument lending/BorrowSolve: this slice touches none.
