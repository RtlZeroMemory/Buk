# BORROW-FINAL-ICE-001: the two reviewer internal errors (BP-R257)

Writer FINAL-ICE, branch `slice/borrow-final-ice-001`, created at FINAL-INT `d23d90e63`. Source: reviewer
rev-closeout-b-2 r4 (`sprint4-precision/reviews/rev-closeout-b-r4.md`) P3-1 and P3-2. Rulings: BP-R257,
BP-R257e, BP-R257f, BP-R249 (fresh `BUK_CACHE_DIR` per compiler build), BP-R233 (rerun earlier probe sets).

Every probe ran one at a time (`timeout 120` per compile, `tools/machine.ps1 -Class light`) with
`bukc build --locked`, natively and, when accepted, in a `BUK_RUNTIME_ORACLE=poison-quarantine-v1` build.
"Main" is landed main `6560eba58` (`F:/Buk-worktrees/cb3-bisect`, its own verified build and grants).

## Four-cell table (default job count)

| Probe | FINAL-INT Production | FINAL-INT shadow-assert | main Production | main shadow-assert |
| --- | --- | --- | --- | --- |
| ICE-1 fw-storage | CMP001 dup key TypeId 231 | same | same | same |
| ICE-1 fw-temp | CMP001 dup key TypeId 231 | same | same | same |
| ICE-2 lendc-mutate | HIR023 associated constraint #235 slot=#120 subject=#234 interface=#11 | same | same | same |
| control fx-temp | SEM329 @75:5 | same | SEM351 @60:23 | same |

The CMP001 is `LayerMap.Add` <- `BinderNodes.replayCore` (`applyEntry`) <- `mergeTask`: a parallel body
merge. With `BUK_JOBS=1` it disappears:

| BUK_JOBS=1, both modes | main 6560eba58 | FINAL-INT before BP-R257e | FINAL-INT after BP-R257e |
| --- | --- | --- | --- |
| fw-storage (valid) | SEM351 @60:23 | internal MIR062 (FillView[Resources]) | native 42, oracle build 42 |
| fw-temp (scratch item) | SEM351 @60:23 | SEM329 @75:5 | SEM329 @75:5 |

## BP-R257 (a): the MIR062 behind ICE-1 (fixed)

Programme-introduced: main gives a user diagnostic, FINAL-INT an internal error. The template
`FillView[I](change iterator: I, change items: List[I.Item]): Span[I.Item]` stores `I.Next`'s item
(an unnamed open origin) into `items` and returns `items.AsSpan()`. BP-R236g (a) keeps it Described:
`SharedBorrow(result, [items])`, `BackedBy(result, [items])`, retention `BackedBy(items, [iterator])`.
Each application (and the concrete twin) reads the view of `items` with every source stored there,
derived as the view's access (`InferredBorrowOrigin.derive`: the retained backing of `iterator`
becomes a Look): `SharedBorrow(result, [iterator, items])`, `BackedBy(result, [iterator, items])`.
The application's completed contract did not cover its own reading, so `verifyResultContract` failed
(MIR062). The template's reading was the narrow side (the deliberate derivation table is the owner of
the instance reading; BP-R187 is the precedent: a template contract covers each application).

Fix (one owner, `MirRelationInference.inferFrom`, the R236g (a) branch): when an unnamed open value was
read and the result only borrows input places, each borrow of an input also names that input's
retention sources (`inferRetentions`) with the same access. The exit stays Described with more facts
(fail-closed). Nothing else reads it differently.

Known difference: inference calls `inferRetentions` with its own `canHold` (`mayCarryRelation`, which
includes the open-type gate), while the scheduler publishes retentions with `RetentionHolders`
(scheduler-private program state). Where the two ever disagree for a shape, the template states fewer
sources than its published retention and the application fails closed with MIR062 again; never wrong code.
The source-write pin records a conservative rejection (the concrete function's reading), not a required one.

Default-job-count variant `fwv1` (no `Look` helper; reads the span inside the scope) reaches the same
route without the binder crash. Before the fix (`final-ice-pre`, d23d90e63): valid form and the
source-write twin internal MIR062 in both modes. After:

| Pin (both modes) | Verdict |
| --- | --- |
| run/borrow-closeout/open-span-input-retention-storage | native 42, oracle build 42 |
| fail/borrow-closeout/open-span-input-retention-scratch-item | SEM329 @79:29 |
| fail/borrow-closeout/open-span-input-retention-items-write | SEM202 @79:13 |
| fail/borrow-closeout/open-span-input-retention-escape | SEM351 @74:5 |
| fail/borrow-closeout/open-span-input-retention-source-write | SEM202 @80:9 (the concrete function's reading) |

### Delta: every retention of an input counts (coordinator review of 8d3318fc0)

The first version read `inferRetentions` into a map with `Map.ofList`, which keeps the last fact per
root. `inferRetentions` groups its facts by parameter root today, so nothing was lost, but the reader
must not depend on that: the retentions whose target lies in one input are now united
(`List.groupBy`, `List.collect`, `List.distinct`). Pins for an input that retains two different
sources (two Change iterators stored into one Change list; on d23d90e63 the valid form was MIR062 in
both modes, before and after the grouping it is as below):

| Pin (both modes) | Verdict |
| --- | --- |
| run/borrow-closeout/open-span-two-source-retention-storage | native 42, oracle build 42 |
| fail/borrow-closeout/open-span-two-source-retention-scratch-item | SEM329 @80:29 |
| fail/borrow-closeout/open-span-two-source-retention-items-write | SEM202 @79:13 |
| fail/borrow-closeout/open-span-two-source-retention-escape | SEM351 @72:5 |
| fail/borrow-closeout/open-span-two-source-retention-source-write | SEM202 @80:9 (conservative, as above) |

After the grouping: the same focused selection, shadow-assert 3376/3390 (TRX
`.buk/test-results/1869e541c60f4a3b8def213302a5c8b2/`) and Production 3376/3390 (TRX
`.buk/test-results/d3a6b53056f14d17adfa3293438f0b86/`): the 13 ReplayConsumer cases above plus the new
source-write pin, whose comment line `// source: ...` the corpus parser read as a header directive. The
comment was reworded and two blank lines lost trailing spaces; the ten open-span pins then pass in both modes (shadow-assert TRX
`.buk/test-results/ab22bfde9efe42fa8c528d809d6e54f9/`, Production TRX
`.buk/test-results/ab67642735a84246a145732cee5e3fc6/`, 10/10 each). Std contract diff after the grouping:
the same single move (GetOrInit) against d23d90e63, none against the first version of the fix.

A holder struct whose two fields each retain a different source is not expressible with these MustDrop
items: a generic `@must_drop struct Holder[T] { A: List[T]; B: List[T]; }` cannot consume its lists in its
cleanup (`use` of a `List[T]` is SEM164 even under `requires T: MustDrop`; without it SEM095). Leaving them
unconsumed gives an internal `MIR055 MustDrop owner escapes return` in both modes, identically on main
6560eba58 and d23d90e63 (probe `.buk/ice/p/mir055-min.buk` in this worktree, reported to the coordinator;
not a borrow owner).

## BP-R257g: MIR055 on a generic Take `List[T]` (fixed)

Found while building the two-field holder probes: `func Sink[T](take a: List[T], take b: List[T]) requires T:
MustDrop { return; }` is internal `MIR055 MustDrop owner escapes return` in both modes, identically on main
6560eba58 and d23d90e63. Variants (both modes, main = d23d90e63):

| Variant | Before | After BP-R257g |
| --- | --- | --- |
| concrete two `take` lists of `@must_drop Resource`, unconsumed | SEM170 @16:61 | same |
| concrete one `take` list, unconsumed | SEM170 @16:38 | same |
| generic `take a: List[T]` (T: MustDrop), unconsumed, return | MIR055 | SEM170 (pin) |
| generic two `take` lists, unconsumed | MIR055 | SEM170 (pin) |
| generic `take a: List[T]`, unconsumed, fallthrough | MIR055 | SEM170 (pin) |
| generic `take a: T` (T: MustDrop) called with a list | SEM170 @16:49 | same |
| generic `return take a` (helper returning `List[T]`), concrete caller `use`s it | 42 / 42 | 42 / 42 (pin) |
| generic forward with `take` to that helper | 42 / 42 | 42 / 42 (pin) |
| concrete `use x = take a` of `take a: List[Resource]` | 42 / 42 | same |
| generic `use x = take a` of `take a: List[T]` | SEM164 | same (row below) |

Owners: `BodyBinding.ownedDispositionQuery` (the BF-G3 ruling-A policy-discharged List root permission,
which CLOSEOUT-A a64688df2 narrowed to the queried root "as MIR exempts only a storage-owner root"), asked by
the incoming-parameter disposition checks (`requiresIncomingDisposition`, read by `validateMustDropExit` /
`PatternBinding.parameterExitDiagnostic`, the panic/cancellation edges and consistent ownership; and
`BodyState.validateFallthroughTakeParameters`); the verifier site is `MirFlowVerification.verifyWellFormed`'s
return check (`unresolvedOwner`). MIR exempts only a registered storage-owner root, never an incoming Take
parameter. BP-R257g (b): the programme changed the owning function.

Fix: the incoming-parameter queries ask `ownedDispositionQuery false false` (`incomingRequiresDisposition`,
the payload query `bindDischarge` already uses); the local storage-owner root permission is unchanged. Only
rejections are added, and each is the concrete twin's.

False rejection kept (coordinator, 22 October): a generic body cannot `use` a policy-discharged `List[T]`
(SEM164), while the concrete body can. Census row
`false-rejection/generic-use-policy-discharged-list-SEM164` (programme-owned, REPAIR), probe
`probes/generic-use-policy-discharged-list.buk`; for BORROW-CLOSEOUT-002 C6 (ownership precision): admit `use`
of a policy-discharged List root.

Review pins (rev-final-ice r1, probes `rev-closeout-b-1/.buk/rv/p5`): field route
`fail/borrow-closeout/open-span-field-retention-mutate` (SEM202 @43:5) and `run/.../open-span-field-retention-valid`
(42); nested generic helper `fail/.../open-span-nested-helper-scratch` (SEM329 @82:29) and
`run/.../open-span-nested-helper-storage` (42); source-free pair `tests/borrow-matrix/closeout-b/
sf-open-span-input-retention-{scratch-escape,valid}` (borrow-matrix closeout-b ok 11/11 in Production and in
shadow-assert).

Unchanged: CLOSEOUT-A's MIR025 set (`fail/borrow-closeout/generic-struct-list-var-mustdrop` SEM166,
`fail/borrow-closeout/nested-list-create-without-discharge` SEM227, `run/borrow-closeout/
generic-struct-list-var-mustdrop-valid`, `run/borrow-closeout/generic-struct-tuple-list-field` and
`-concrete-use`) and the BF-G3 local-List corpus (memory-safety g3*/g3c*, control/discard-*, box-take,
interfaces, borrow-typed-edges/maperror-handles, borrow-fix-g6a/match-use-owner-wildcard, the collect cases)
pass in both modes inside the focused selection below.

Evidence (code 6ed2437db plus the two-SEM170 header fix): focused selection (corpus memory-safety, ownership-ice,
owner-integrity, recursive-storage, borrow-cleanup, callable-env-drop, generics/, borrow-closeout, control/,
box-take, collect, interfaces/, borrow-fix-g2b1, borrow-fix-g6a, borrow-typed-edges, relations/,
forwarded-lending, borrow-fix-g1c, borrow-fix-g5b, borrow-core/; BorrowBaselineLedger, ReplayConsumer,
NativeConcurrency): shadow-assert 3726/3740 (TRX `.buk/test-results/39c5c5487f4d41efbd8202778d0fa75f/`),
Production 3726/3740 (TRX `.buk/test-results/9969a6d43c4940f1a3ad23144b305f83/`): the 13 ReplayConsumer cases
(BP-R234a) and generic-take-two-lists-unconsumed, whose header named one SEM170 where each parameter gets one;
with two expectations the 19 new pins pass in both modes (shadow-assert TRX
`.buk/test-results/c76a207f13464eed82dd9b7a9f44ed98/`, Production TRX
`.buk/test-results/27ad5ce45f1d49999eff1ae08e2087a4/`, 19/19 each). Std builds and grants pass; Std contract
diff 0 moves against the BP-R257e state (the GetOrInit move against d23d90e63 remains the only one);
`grants -Manifest` passes for Weave, bsum and Rift.

## BP-R257h: the suspension edge of a generic Take `List[T]` (review rev-places-s3 F1-F3)

F1 (fixed): the cancellation edge (`exitEdgeDiagnostics`, `cancellationObliged`) still asked `isMustDrop` for
parameters, so a generic `take a: List[T]` live at an `await` was accepted (q16: 42, on main 6560eba58 and
d23d90e63) while its concrete twin q16c is SEM170 "still live at this suspension". `cancellationObliged` now
takes the disposition query: locals keep `isMustDrop` (the registered storage-owner root), parameters ask
`incomingRequiresDisposition`; the NoSuspendRequired exclusion stays. Pins (both modes):
`fail/ownership-ice/generic-take-list-live-at-suspension` (SEM170 @18:5), its concrete twin
`fail/ownership-ice/concrete-take-list-live-at-suspension` (SEM170 @17:5), and
`run/ownership-ice/generic-take-list-transferred-before-suspension` (the list moved into a local by a
returning helper before the await, returned after it: native 42, oracle build 42). Std builds and grants
pass with the change (no Std generic async body holds a Take `List[T]` across an await).

F2: `incomingRequiresDisposition` is now defined as `payloadRequiresDischarge`, one named query: neither a
stored payload nor an incoming parameter is a registered storage-owner root.

F3 (recorded, not fixed): the visible-take checks read `isMustDrop`, so a generic `return a;` of a Take
`List[T]` without `take` is accepted (42) where the concrete twin is SEM170 + SEM120. Census row
`diagnostic/generic-return-take-list-without-visible-take-SEM120` (programme-owned, REPAIR, for
BORROW-CLOSEOUT-002 C6), probe `probes/generic-return-take-list-without-visible-take.buk`.

Reviewer q-probes (q1-q16 and twins, copied from rev-places-s3) on this head, both modes: q16 now SEM170 @14:5
as q16c; every other generic/concrete pair agrees except q1 (generic `use` of a policy-discharged List,
SEM164; the C6 false-rejection row above) and the q15 family (SEM118/SEM124 binding errors in both forms).

Evidence (code ae88a0895): the focused selection of BP-R257g, shadow-assert 3730/3743 (TRX
`.buk/test-results/117a667734b74b6c8ba24fe44a8c8be2/`) and Production 3730/3743 (TRX
`.buk/test-results/398ed5af1a9444769087acf44e181914/`); the 13 are the ReplayConsumer cases (BP-R234a), and the
three new pins pass. Std builds and grants pass; Std contract diff 0 moves against BP-R257g; `grants -Manifest`
passes for Weave, bsum and Rift.

## BP-R257 (c): rows, not fixes

- ICE-1 CMP001: `internal-error/binder-parallel-replay-duplicate-type`, unassigned, lane C,
  [BINDER-PARALLEL-REPLAY-001](../../slices/BINDER-PARALLEL-REPLAY-001.md). `BinderNodes.fs` and
  `LayerTable.fs` have no commit in 6560eba58..d23d90e63.
- ICE-2 HIR023: `internal-error/closure-env-associated-constraint-HIR023`, unassigned, lane G,
  [CLOSURE-ENV-CONSTRAINTS-001](../../slices/CLOSURE-ENV-CONSTRAINTS-001.md). Suspected site (a reading):
  `ClosureBinding.environmentHeader` (`Constraints = []`). The seven programme commits to
  `ClosureBinding.fs` touch only the capture-demand walker and capture origins (BP-R257f).

Both rows are written by `ice-census.py` (idempotent); probes under `probes/`.

## Evidence

Temporary worktree left for the owner's cleanup: `F:/Buk-worktrees/final-ice-pre` (detached at d23d90e63,
the pre-fix build).


- Focused selection (corpus borrow-closeout, relations/, forwarded-lending, generics/, collect (the BP-R191
  Collect cases), recursive-storage, memory-safety (the Std.Thread scope cases), borrow-fix-g1c,
  callable-env-drop, borrow-fix-g5b, borrow-core/; BorrowBaselineLedgerTests, BorrowBaselineReplayConsumerTests,
  NativeConcurrencyTests): shadow-assert 3372/3385, TRX `.buk/test-results/1e1027cc9f1e4517ba1877f5fe44d4a1/`;
  Production 3372/3385, TRX `.buk/test-results/537f2406c65848be9db5e4e6014d78ae/`. The 13 are
  BorrowBaselineReplayConsumerTests "collection input drift", identical on d23d90e63 before the fix
  (13/21 failed, TRX `F:/Buk-worktrees/final-ice-pre/.buk/test-results/8e095eec6f314992a12cf6b4cda267a6/`;
  BP-R234a, re-captured at BP-R150).
- Std contract diff (`bukc explain borrow --json` of all 20 Std packages, d23d90e63 vs this fix): 1115 public
  subjects, one move, no fact lost. `Once[T].GetOrInit` (Std.Sync application) gains `ParameterRoot 0` (`init`)
  in `SharedBorrow(result, [self, init])` and `BackedBy(result, [self, init])`; its retention
  `BackedBy(self, [init])` is unchanged. Argument: the view of `self` reads what `init`'s result stored there,
  as each application reads it; more facts, fail-closed. once-getorinit-storage-init runs 42; oi-storage 42/42,
  oi-temp SEM329 @18:13 (unchanged).
- `grants -Manifest` passes for dogfood/Weave, dogfood/bsum and dogfood/Rift.
- BP-R233: the reviewer's 72 probes (rev-closeout-b-1 `.buk/rv/p`) rerun in both modes after the fix. Against
  the reviewer's recorded r4 (or earlier) results, the only moves are s1-copied-into-from-before (MIR062 ->
  SEM351 @9:5), s5-stored-via-alias-into-from (MIR062 -> SEM351 @10:5) and s4-view-alias-before (SEM358 ->
  SEM351 @10:5); all three give the same verdict on d23d90e63 before the fix (FINAL-INT merges, not this
  change). oi-*, fx-temp (SEM329 @75:5) and dl1-3 (SEM202, SEM351, 42) are identical before and after. fw-*/fv-*
  still CMP001 at the default job count (ICE-1 row). lendc-mutate still HIR023 (ICE-2 row).
