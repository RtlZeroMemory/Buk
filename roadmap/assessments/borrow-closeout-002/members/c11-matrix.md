# BORROW-CLOSEOUT-002 member C11: completion matrix

Member C11 (CLOSEOUT-NEXT3): four pre-existing, fail-closed internal errors. Writers C11-1 and C11-2, branch
`slice/borrow-closeout-002-c11-002`, base `3cf422e1c`. Rows are applied to the census by CO-INT.

| Row | Verdict | Fix (owner) | Committed cases | Executed result |
| --- | --- | --- | --- | --- |
| `internal-error/closure-env-associated-constraint-HIR023` | closed: located rejection (SEM351) for the probe; valid twins run 42 | `DeclarationCompletion.allocateClosureEnvironment`: the environment template is closed under the enclosing constraints and carries them, substituted | `tests/corpus/fail/closeout-c11/closure-env-associated-lend-store.buk`, `tests/corpus/run/closeout-c11/closure-env-associated-item-capture.buk`, `tests/corpus/run/closeout-c11/closure-env-constraint-chain.buk` | see HIR023 below |
| `internal-error/binder-parallel-replay-duplicate-type` | closed: probe runs 42 at every job count | `LayerScope.append`/`Within` (LayerTable.fs): a `Within` consequence belongs to the entry it is a consequence of, even while an enclosing entry is being created | `tests/corpus/run/closeout-c11/binder-parallel-replay-span-open-item.buk`, `tests/corpus/run/closeout-c11/binder-parallel-nested-shape-adoption.buk`, BinderNodeTests scenario `nestedadopt` | see CMP001 below |
| `internal-error/opaque-mutview-take-store-MIR056` | internal error closed: all 11 probe paths reach a verdict (4 valid run 42; 5 unsafe twins located SEM329/SEM351); 2 valid probes are now a located SEM351 (precision residual, see below) | `MirFacts.lendsHeldWriteToken`: a write token read in place out of an opaque holder lends, as out of a struct | `tests/corpus/run/closeout-c11/opaque-mutview-{f2-opaque-direct,f5-generic-opaque-direct,f6-inline-opaque,f7-inline-generic-opaque}-valid.buk`, `tests/corpus/fail/closeout-c11/opaque-mutview-{f2-opaque-direct,f5-generic-opaque-direct,f6-inline-opaque,f7-inline-generic-opaque,interface-scratch,take-store-scratch-box}.buk` | see MIR056 below |
| `internal-error/gi02-match-move-out-of-look-MIR032` | closed: located rejection SEM207 at the join, in the binder; valid twins run 42 | `BodyBinding` `borrowedJoinValue`: a join of pattern bindings a borrowed subject lent is borrowed after those bindings leave scope (`lentPatternLocals`, recorded beside `PatternBinding.borrowBindings`) | `tests/corpus/fail/closeout-c11/match-move-out-of-look-{generic,concrete,block-arm,take-argument}.buk`, `tests/corpus/fail/closeout-c11/match-move-out-of-owned-used-after.buk`, `tests/corpus/run/closeout-c11/match-look-{copy-field,borrowed-binding}.buk`, `tests/corpus/run/closeout-c11/match-take-scrutinee-move-out{,-generic}.buk` | see MIR032 below |
| `wrong-code/concrete-list-intoiter-next-return-reclaim` (CO-R18, added by CO-INT) | closed: runs 42 | `MirTransforms.addReclaims`: an exit whose returned or failed value reads in place a local the exit reclaims evaluates the value into a fresh local before the reclaims | `tests/corpus/run/closeout-c11/list-intoiter-next-return-{concrete,generic,some-wrap,struct-literal,tuple}.buk`, `list-intoiter-next-twice-return.buk`, `tests/corpus/fail/closeout-c11/list-intoiter-return-span-of-local.buk` | see wrong-code below |
| `internal-error/smalllist-intoiter-direct-return-MIR062` (CO-R25) | moved to C1-2 (CO-R29): owner is C1's MirModel element table | none here | none (C11-1's probe copies were handed to the coordinator) | not executed here |

## HIR023 (CLOSURE-ENV-CONSTRAINTS-001)

- Invariant: a closure environment template carries every enclosing constraint whose subject mentions
  one of its parameters, and its parameters are closed under those constraints' arguments, so every
  associated projection it names (`I.Item`) has its proving constraint in the template's own scope.
- Before the fix (base `3cf422e1c` binary): the census probe and
  `run/closeout-c11/closure-env-associated-item-capture.buk` fail with `infrastructure: ConsumerVerification
  HIR023 invalid generic type application metadata: associated constraint ...` (exit 2).
- After: the probe gives `SEM351 @ 30:115` (the store, the closure-free lend-mutate verdict) in Production
  and under `BUK_VERIFY=shadow-assert`; both run twins build and run 42 in Production, shadow-assert and an
  oracle build (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`).
- The constraint-chain twin (`U: From[I.Item]`, capturing only `U` values) also ran 42 with the closure
  disabled: no current verifier observes a template constraint that names a parameter outside its template,
  so it pins the chained shape positively; the closure is the well-formedness rule, not a verdict change.
- Corpus under `BUK_VERIFY=shadow-assert`: `DisplayName~closeout-c11` 8/8 passed
  (`.buk/test-results/88b9e22b746141c291145f5c0a65ce6b/k3nig_NULLPTRXDE_2026-10-23_09_40_03_net10.0.trx`);
  `DisplayName~closure|callable|thunk` 1614/1614 passed
  (`.buk/test-results/c140c2907e114a508bc844e25f05829b/k3nig_NULLPTRXDE_2026-10-23_09_40_44_net10.0.trx`).

## Wrong code: exit reclaims before the returned value (CO-R18, CO-R25)

- Cause: `MirReclaimPlan` places an exit's storage reclaims `AtEnd`, before the terminator, and the
  terminator evaluates its value only then. `MirLowering` returns a view-classified value directly
  (no return spill); `carriesView` is conservatively true for `Option[Box[i32]]`, so
  `return it.Next()` read the iterator after the exit reclaimed it (use after free, then a double
  free of the returned Box). Generic and concrete forms alike.
- Invariant: an exit terminator never reads storage its own reclaims freed. Owner: the reclaim
  insertion (`MirTransforms.addReclaims`), after the borrow solve, so no verdict changes. A first
  attempt in `MirLowering` (route such returns through the lowering spill) moved borrow verdicts
  (four `fail/borrow-core-exits/t212b-*` cases lost SEM351, two run cases gained one) and was
  dropped.
- Failure exits: a `fail` value is spilled by lowering and a propagated failure is the callee's
  result, so no failure exit reads a body local in place; the same rule covers `MirFail` anyway.
- Before (experiment build with the spill disabled): concrete, generic, next-twice, `.Some(it.Next())`,
  struct literal and tuple returns exit 0xC0000374 (-1073740940). Already 42 before: `for b in take`
  early return, match/if value arms (block results are spilled), field move out of the item,
  `return match it.Next() {...}`. After: these committed cases run 42 in Production,
  `BUK_VERIFY=shadow-assert` and an oracle build. A sibling through a concrete change helper
  (`return NextOf(change it)`) still disagreed by mode until the C11-3 fix round (section below). A view of the owned iterator returned (twin) stays SEM351 @ 11:5; a List of spans
  returned through `it.Next()` keeps its base verdict (SEM351).
- Review rev-c1-1 O-2: the in-source `FirstG[T]` probe runs 42 (Production, shadow-assert, oracle);
  its source-free pair, committed as `tests/borrow-matrix/closeout-c11/sf-first-g-valid`, is `ok` in
  both library modes (`tools/borrow-matrix.ps1 run -LibraryMode source-path|published-artifact`).
- Corpus and PerfParity under `BUK_VERIFY=shadow-assert` (`Category=Corpus|Category=PerfParity`):
  6342/6342 passed, no perf-parity golden moved
  (`.buk/test-results/6adf5212a8814b33a209b1d188856cd0/k3nig_NULLPTRXDE_2026-10-23_12_15_25_net10.0.trx`).
- Separate pre-existing row: a SmallList `IntoIter` + direct `return it.Next()` is an internal error
  `MIR062 relation contract of function#.. was not produced`; moved to C1-2 with the MIR062 family
  (CO-R29), not C11's.

## CMP001 (BINDER-PARALLEL-REPLAY-001)

- Cause: `LayerScope.append` sent every event to the entry being created before a `Within`
  attribution. A body that creates a shape (`Span[Resource]`) while its function application entry
  (`FillView[Resources]`) is still being created logged the shape's adoption writes
  (`ApplicationIndex` row and `ById` add, growth record, request) on the application entry. When an
  earlier merged body already held the shape, the merge skipped the shape entry but replayed those
  writes from the application entry: `LayerMap.Add` duplicate key (CMP001).
- Invariant: a consequence write belongs to the entry it is a consequence of (`Within`), so a replay
  that skips a held entry skips its consequences. `append` now prefers the `Within` entry while no
  entry was opened inside that attribution (`attributingDepth`); an entry opened inside it still
  takes its own events. The skip rule itself is unchanged: an entry is skipped only when its
  structural spelled key is already assigned, so a same-key replay of a different shape still fails
  closed.
- Before (experiment build without the fix): the census probe and the plain `Fill[CrateX]` form fail
  with CMP001 at the default job count; BinderNodeTests `nestedadopt` fails (duplicate key TypeId 66).
  After: both run 42 at the default job count and at `BUK_JOBS` 1, 2 and 8, in shadow-assert and an
  oracle build; `emit hir` and `emit mir` are byte-identical at `BUK_JOBS` 1, 2 and 8
  (hashes 28ba0aa0fc2fe865 and 5796a5887f56d5a4); `nestedadopt` passes (serial-equal at 2 and 8).
- Tests under `BUK_VERIFY=shadow-assert`: BinderNodeTests, BodyReplayTests and `closeout-c11` 81/81
  (`.buk/test-results/dc37fc3e9dd742448203afab0dbaea6e/k3nig_NULLPTRXDE_2026-10-23_12_57_24_net10.0.trx`);
  `Reuse|Replay|Session|Incremental|Binder|Layer` and PerfParity 753/754
  (`.buk/test-results/73d37b7b1d774785a3a8ac7b33264aaf/k3nig_NULLPTRXDE_2026-10-23_13_01_53_net10.0.trx`):
  the one failure, `WorkerEmissionTests` sixteen concurrent LLVM programs at jobs 8 (LLVM object
  bytes, untouched by this change), passed 7/7 when rerun alone; recorded as load-sensitive.

## MIR056 (OPAQUE-VIEW-TAKE-STORE-001)

- Cause: `s.Value.B = take t` with `take s: Slot` (`opaque Slot: MutView[Pair]`) lowers to a carrier
  local initialized with `MirField(s, Value)`, then a store through it. The storage-transfer
  placement check accepts that initializer only when the projected write token is lent
  (`MirFacts.lendsHeldWriteToken`), whose holder rule named struct, view struct and tuple holders
  but not an opaque, so the identical MIR passed for `struct Slot { Value: MutView[Pair]; }` and
  failed with MIR056 for the opaque.
- Invariant: a write token read in place out of a held aggregate is a reborrow, whatever the
  holder's kind; an opaque's representation field is a named field like a struct's. The same
  predicate feeds the borrow solver's reborrow loans (BorrowIssue), so the opaque now gets the
  struct's loan facts.
- After (Production and `BUK_VERIFY=shadow-assert`; the four valid runs also in an oracle build):
  the four `revfix1-*-sv` probes run 42; their four unsafe twins are SEM329 at the scratch end;
  `tw-r1-...-interface-scratch` and a scratch-Box twin are SEM351 at the store.
- Residual (precision, not soundness): the stub's main valid probe
  (`mir056-opaque-mutview-take-store-valid.buk`) and `tw-r1-...-interface-valid.buk` are now a located
  SEM351 at the store ("through write token 's.Value', which Take input 's' holds; the caller cannot
  retain into that token's referent", BorrowForwarding ThroughWriteToken, OD2b). The same program
  with a struct holder runs 42 and its scratch twin is rejected at the caller (SEM329), so the
  struct holder's retention is published while the opaque's is not. Verdict: REPAIR of the boundary
  retention naming for an opaque representation path (BorrowForwarding/BorrowExports, lane C borrow
  precision); no wrong code, fail-closed. Not pinned as a fail case.
- Corpus and PerfParity under shadow-assert: 6353/6354
  (`.buk/test-results/1ed42f851bbb4657a1d6a203891778ac/k3nig_NULLPTRXDE_2026-10-23_14_02_00_net10.0.trx`); the
  one failure is again `WorkerEmissionTests` sixteen concurrent LLVM programs at jobs 8 under load (also
  failed in the CMP001 wide run, passes alone; LLVM object emission, not touched by C11).

## MIR032 (MATCH-BORROWED-MOVE-OUT-001)

- Cause: `return match x { .Some(v) => v, .None => trap, }` over a Look `x` binds `v` as a lent
  binding and publishes the match result as a borrowed join (`borrowedResultLocals`). The transfer
  check of a direct join (`bindOrdinaryTransferInto`, and the `take` argument check) asked
  `borrowedJoinValue`, which scanned the live locals for a `Borrowed` binding; the arm's pattern
  bindings are out of scope once the match is bound, so it answered false and MIR flow verification
  failed with MIR032 (`MirFlowVerification.retireOwnedLocal`). `let r = match ...; return r` and an
  arm-local `return v` already gave SEM207.
- Invariant: a pattern binding a borrowed subject lent stays lent for every transfer that reads it,
  in or out of its scope. The binder records those bindings (match arms and `is` patterns) where
  `PatternBinding.borrowBindings` marks them, and `borrowedJoinValue` counts them as it counts an
  in-scope lent binding; the SEM207 is located at the join, as every GC4 join case
  (`fail/control/gc4-join-*`).
- A first form read the match's published disposition (`borrowedBound`); the corpus-wide run showed
  it also counts a write-token field reborrowed from a Change holder (`run/borrow-aliases/generic-join`,
  `arm-change-mutview-field-return` and `fail/borrow-aliases/returned-view-caller-conflict` moved) and,
  with an arm-result range, moved the four GC4 join ranges. It was replaced (477a708ac), not pinned.
- Before (base binary, `.buk/c11/m32-before.log`): the generic census probe gi02, its concrete twin,
  a block arm (`=> { v }`) and `Keep(take match x {...})` fail with `internal compiler error: MIR032`.
  After: all four SEM207 at the join (generic 9:39, concrete 8:44, block arm 8:44, take argument 9:42) in
  Production and `BUK_VERIFY=shadow-assert`; the matrix probe
  `tests/borrow-matrix/audit/b6/gi02-generic-match-move-out-of-look.buk` (header `reject SEM207`) is `ok` (SEM207 @ 6:39) under `tools/borrow-matrix.ps1 run -LibraryMode source-path`
  over `audit/b6` (29 ok, 13 unsupported, 3 wrong-diagnostic `aw0*b` SEM416, all as in the CO-INT base snapshot).
- A value `if` over an `is` pattern (`return if x is .Some(v) { v } else { trap }`) is SEM207 at the join
  as well (probe only; not pinned).
- Unsafe twin: an owned scrutinee whose payload a match moves out, used after, stays SEM117 @ 9:158
  (unchanged before and after).
- Valid twins (Copy field `v.Value`, borrowed binding observed through `r.Value`, `take` scrutinee,
  generic `take` scrutinee): run 42 before and after, in Production, shadow-assert and an oracle build
  (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`).
- Corpus and PerfParity under shadow-assert (`Category=Corpus|Category=PerfParity`, on 477a708ac): 6363/6363
  (`.buk/test-results/110214ed49bb478ea189140677956aa8/k3nig_NULLPTRXDE_2026-10-23_15_36_13_net10.0.trx`); no perf-parity golden moved.

## FactProducerGate fix (coordinator FIX, wave-2 run)

- 83c91d018 added two catch-alls to `primitiveWithWork/addReclaims` (`reclaimed` choose and the
  terminator rebuild). The reclaimed roots now come from the plan's places; the spill is two guarded
  arms (`MirReturn`, `MirFail`) of the existing terminator match, so addReclaims keeps its one
  allowlisted site. The MIR032 fix adds no catch-all and no allowlist entry.
- Under shadow-assert, `FactProducerGateTests`, `closeout-c11`, `gc4-join`, `borrow-aliases` and the four
  borrow parity selections (ContractSchedule, Pathology, Dense, MirRenumberingDense2): 115/115
  (`.buk/test-results/f1022d2efe24486097adf51af2412ada/k3nig_NULLPTRXDE_2026-10-23_15_23_24_net10.0.trx`).

## Fix round C11-3 (review rev-c11-1 r1, ruling CO-R38)

- F1 cause: `BorrowExports.authenticateReturn`. In the Primitive body the exit spill local's `.Some`
  payload carries the change call's ExclusiveLoan of `it`, which `NextOf`'s
  `BackedBy(Result.Some, [Param0])` does not authorize, so paranoid gave SEM351 and shadow-assert an
  internal error; the SemanticGeneric solve checked the direct `return NextOf(change it)`, whose call
  value has no returned place, and whose backing scan (`backedByLocal`) accepts it.
- F1 fix (invariant: the borrow solve reads a post-solve exit spill as the exit value itself). The
  exact record route: `MirFunction.ExitSpills` lists the locals `MirTransforms.addReclaims` creates
  through `MirReclaimPlan.spillExit`; `MirReclaimPlan.unspilled` turns each recorded spill of that exact
  form back into the exit value, after the exit's reclaims, as SemanticGeneric modelled it with the
  reclaims at planned points (the initialization becomes the spill's storage end, so every point keeps
  its position). `MirBorrow.collectBoundaryLoans` reads the body through it; `MirAuthority` rejects a
  body before Primitive that records a spill. A user `let` or lowering spill is never resolved.
- F1 results (`.buk/c11-3/all-out.txt`, Production / paranoid / shadow-assert / oracle): wc-b5 42 in
  all four (was 42 / SEM351 / internal error / 42); wc-b6, wc-b7, wc-d1, wc-d2, wc-d3, wc-d5, wc-a1,
  wc-a2, wc-a4, wc-c3, wc-c5 42 in all four; wc-d6 SEM351 in all four (pre-existing precision, as
  base). Coordinator soundness twins (a helper whose result borrows its change input through a span,
  an Option payload or a struct field; a local fixed array and a local List; the direct and the `let`
  exit): all twelve SEM351 at the return in all four modes; seven pinned as
  `fail/closeout-c11/exit-spill-twin-*`.
- Census row `false-rejection/let-bound-change-call-result-return` (CO-R43; owner BORROW-CLOSEOUT-002
  C11 (open)): `let r = NextOf(change it); return r;` is SEM351 in every mode on base and candidate
  while the direct `return NextOf(change it)` runs 42 (probe `.buk/c11-3/probes/u1-let-return.buk`).
  REPAIR: `authenticateReturn` already follows a returned let to its call (`returnedCallPaths`), but
  judges the change call's ExclusiveLoan carried into `r` against `BackedBy`, which authorizes only
  backing loans, where the direct form is judged by `backedByLocal`; the let form should be judged
  the same way. Superseded by the C11-4 analysis and fix below (CO-R51, CO-R59a).
- Perf-parity goldens (CO-R43): the new field changes every Primitive StructuralFingerprint; this
  branch does not re-capture. CO-INT re-captures once with the decided-delta note "C11 adds one
  empty MirFunction.ExitSpills field per function (CO-R43)". Seen moving: DeferPlanParity
  `run/borrow-aliases/match-alias-defer.buk` (every perf-parity row is expected to move).
- F2 pins (`run/closeout-c11/`): `list-intoiter-next-return-change-helper` (wc-b5),
  `-change-helper-generic` (wc-b6), `-in-loop` (wc-d3), `-two-owners` (wc-d5), `-after-await`
  (wc-d2, deps Std.Kernel, Std.Runtime) and the fail-exit contract pin `list-next-fail-exit` (wc-d1).
- P3-1: HIR note owner named (Carried). P3-2: transfer recorded in
  `roadmap/slices/OPAQUE-VIEW-TAKE-STORE-001.md`. P3-3: MIR062 text corrected. P3-4: the
  `MirFacts.lendsHeldWriteToken` outer comment names opaque representations. P3-5 (syntactic
  `readsExitReclaim`) recorded: latent, unreachable from source per the review; carried here.
- Focused evidence (`.buk/c11-3/tests.ps1`, filter FactProducerGate | closeout-c11 | gc4-join |
  borrow-aliases | t212b | borrow-core-exits), one run per mode, 153 tests each: every corpus case
  passed under shadow-assert, paranoid and Production (no verdict moved); the only failures were the
  FactProducerGate catch-all/size rows (fixed by keeping addReclaims' record form and selecting
  through MirInstruction/MirTerminator helpers) and the perf-parity golden above. Post-fix rerun (C11-4, build of the BKI201 head, `BUK_VERIFY=shadow-assert`,
  same filter): 153 results, 152 passed, 1 failed, counted from
  `.buk/test-results/5f9c60eaffc2412cb8adb33276a0565d/k3nig_NULLPTRXDE_2026-10-23_19_45_15_net10.0.trx`;
  the FactProducerGate rows (28) and every `closeout-c11` result (53) pass; the one failure is the
  expected DeferPlanParity golden `run/borrow-aliases/match-alias-defer.buk` (CO-R43, CO-INT
  re-captures).
- Projection selection (`FullyQualifiedName~ProjectionHostile|~ProjectionFormat|~ProjectionGeneric`,
  after the BKI201 fix): 159/159 passed, counted from
  `.buk/test-results/ebd29fa205ac4244b6b594023bb74b52/k3nig_NULLPTRXDE_2026-10-23_19_42_53_net10.0.trx`.

## BKI201: a capsule's private opaque owner (review rev-c11-1 "Elsewhere", CO-R38 triage)

- Cause (owned by the projection contract check, so fixed here): `ProjectionIndexVerify.validOpaqueAccess`
  looked each OpaqueAccess owner up in the PUBLIC index. An exported generic that constructs or opens an
  opaque type its package keeps private (`opaque G[T]: MutView[T]`, or a non-generic private opaque)
  names an owner that is absent there, so the library failed with `BKI201 invalid callable contract`
  in both library modes, on base and candidate alike.
- Fix (invariant: every OpaqueAccess row is authenticated by the one check that can see its owner): for
  a declaration with a generic capsule, an owner this package owns and the public index lacks is left to
  the capsule check. That check binds the declaration row to the capsule definition
  (`ProjectionConformanceVerify.genericDefinitionMatchesDeclaration`, called by the capsule check for every
  capsule definition, `contract.OpaqueAccess = definition.OpaqueAccess`) and the capsule row
  to the facts it derives from the body against the capsule's private declarations
  (`ProjectionGenericVerify.invalidDefinitionOpaqueAccess`, `rowMismatch`). The owner's module and
  field conditions on every row (Look and Change included) come from the capsule check's `privateIndex`
  re-run of this same index check over declarations that include the capsule's private ones; that
  re-run is the module authenticator (review rev-c11-2 P3-2). The precedent is
  the callable-type check's `|| declaration.GenericCapsule.IsSome`. A foreign owner, and every owner of
  a non-capsule declaration, are checked as before.
- Hostile test `ProjectionHostileTests.generic capsule admits a private opaque owner and rejects forged
  private owner rows`: the honest capsule loads (before the fix: `VerificationFailed "BKI201 invalid
  callable contract: Read"`, verified by disabling the rule and rebuilding); five forged private-owner
  rows (unknown field, an unread field, construction of a missing type, forged change and take
  operations), each on the declaration alone and on declaration and capsule together, are rejected.
- Source-free pins (`tools/borrow-matrix.ps1 run`, source-path and published-artifact): committed
  `tests/borrow-matrix/closeout-c11/sf-private-opaque-replace-scratch` (reviewer's bm2 scratch pair;
  before: BKI201 in both modes) is ok, SEM329 at the scratch end, in both modes; `sf-first-g-valid`
  stays ok.
- Census row `false-rejection/source-free-generic-opaque-replace-SEM358` (owner BORROW-CLOSEOUT-002 C11
  (open)): the reviewer's storage pair (`.buk/c11-3/bm2/sf-generic-opaque-replace-storage`, expected
  42) is a located SEM358 at the consumer's `Put` call ("this return in 'Lib.Put' borrows from a source
  outside the function's stated result relation") in both library modes; the same body in one package
  runs 42 (review), and with `G` exported the verdict is the same SEM358 (C11-3), so it is independent of
  the BKI201 fix. The axis is same-package (42) versus library-consumer instantiation (SEM358 in both
  library modes, source-path included). REPAIR (likely): instantiating the library's `Put` for the
  consumer reads `Replace`'s owned result through the opaque holder as a borrow of `v`, where the
  same-package instantiation does not; fail-closed, no wrong
  code. Not fixed here (precision; no runtime claim made, so no oracle build applies).
  C11-4 triage (CO-R51; the fix is C11-5's, CO-R59): REPAIR. The opaque holder is irrelevant: a plain
  library `export func Put[T](take v: MutView[T], take x: T): T { return v.Replace(take x); }` gives the
  same SEM358; with a Look token (`v: MutView[T]`) the library projects `BackedBy(result, v)` and the
  storage program runs 42 (probes `.buk/c11-4/s358/{plain,look,opaque}`). Owner: MirRelationInference's
  Replace-result reading (BP-R175/T2.12c, `replacedBacking`/`factsAt` on the token): a Take token
  projects no result fact, so the consumer's Explicit application is compared against an empty
  contract (`verifyResultContract`, statedWitness). Boundaries the fix must keep: `callerDefaultBacks`
  does not follow a token's referent (BP-R158), and the wrong-code family
  `tests/borrow-matrix/g10b/sf-generic-replace-result-escape` and its BP-R158 twins stay rejected in both
  library modes.

## Fix round C11-4 (review rev-c11-2 r1, rulings CO-R51, CO-R58, CO-R59, CO-R59a)

- u1 cause: not the return check. `NextOf(change it)`'s inferred contract (read from List's generic
  Next, where T may hold a view) states `ExclusiveBorrow(result.Some, it)` beside
  `BackedBy(result.Some, it)`, so the caller's call-result issue (BorrowIssue.issueCallResultLoans)
  gave `r` an exclusive loan of `it`. Witness without any exit: `let r = NextOf(change it); let s =
  NextOf(change it);` was SEM202 at the second call, while direct `it.Next()` calls ran 42.
- Fix (invariant: a value whose concrete type holds no view cannot point into any place, so its only
  dependency on a call's argument is that argument's backing (BP-R202, CRS1)): at the call-result issue,
  an access atom (SharedBorrow/ExclusiveBorrow) whose concrete target holds no view (`holdsNoView`,
  CRS1's predicate) is issued as a BackingLoan of the same source, once beside a BackedBy atom that
  already states it. Never for a template's open type (MirFacts.openTemplateType, BP-R195), a type that
  may hold a write token or a callable (WriteTokenHolderTypes), or a contract with a Disjoint. The
  call's own exclusive conflict during the call is unchanged. The C11-4 let-substitution in
  authenticateReturn was removed: the fix reaches every u1 case alone.
- Verdict moves (Production sweep, 131 probes: C11's sets, the twins below and rev-c5-1's 78 forwarding
  probes, before = the 4e044ffeb build): exactly four, each a REPAIR acceptance: u1 (SEM351 -> 42), u4
  let chain (SEM351 -> 42), u7 second change call (SEM202 -> 42), d4c defer spill (SEM351 -> 42).
  Unchanged twins: NextOf[T] at T = Span, concrete Option of span, MutableSpan item, struct holding a
  view and an owner, scratch-backed Box element (let and direct, SEM351 scratch backing), a span's
  borrowed element view, a struct holding a callable, a Take parameter's view and the C11-3 escape
  twins. Four modes (`.buk/c11-4/modes-{prod,oracle,paranoid,shadow}.txt`): u1, u3, u4, u7, d4c and n12
  run 42 natively, in an oracle build, under paranoid and under shadow-assert; every twin is SEM351 at
  the same location in all four.
- Pins: run/closeout-c11 `let-bound-change-call-result-return`, `let-chain-change-call-result-return`,
  `change-call-result-live-across-second-call`, `defer-return-change-helper` (d4c),
  `list-next-return-storage-local` (n12, P3-7: base gave a silent 103); fail/closeout-c11
  `view-free-twin-{generic-span-item,concrete-span-item,mutspan-item,view-owner-struct,callable-item,
  scratch-box-element,borrowed-element-view}` (SEM351).
- CO-R58 F2: committed the reviewer's bm3 accept pairs (`sf-priv-inline-read-accept`,
  `sf-priv-generic-take-accept`, `sf-priv-two-capsules-accept`) under tests/borrow-matrix/closeout-c11;
  P3-6 narrowed the scratch pin to SEM329. P3-1 MirReclaimPlan header; P3-2 above; P3-5 addReclaims binds
  the blocks before building the record.
- Heavy evidence (CO-R59a), one run under `BUK_VERIFY=shadow-assert`, filter
  `FullyQualifiedName~BorrowMatrixSampleShard|Category=Corpus`: 5935 results, 5934 passed, 1 failed,
  counted from `.buk/test-results/a4ede644fae34228871444ad75c3a5d5/k3nig_NULLPTRXDE_2026-10-23_21_36_01_net10.0.trx`.
  The 4 sample-shard results passed (no sampled verdict moved). The one failure was a header error in
  the new n12 pin (a comment line read as a directive), fixed afterwards and rerun in the focused selection.
- Source-free (`tools/borrow-matrix.ps1 run`, source-path and published-artifact): tests/borrow-matrix/
  closeout-c11 ok 5/5 and tests/borrow-matrix/g10b ok 174/174 in both modes (sf-generic-replace-result-escape
  and the BP-R158 twins stay rejected; sf-scratch-claim-token-put-valid stays 42).
- FactProducerGate: the rule lives in its own function `BorrowIssue.accessIssueKind` (issueCallResultLoans
  stays under the size ceiling). P3-5 builds the record with its blocks and then sets ExitSpills in a
  second update (a named `blocks` binding would add a gate site over the size ceiling).
- Focused selection on the final build (`.buk/c11-3/tests.ps1 -Mode shadow-assert`, filter FactProducerGate |
  closeout-c11 | gc4-join | borrow-aliases | t212b | borrow-core-exits): 165 results, 164 passed, 1 failed,
  counted from `.buk/test-results/6cb78f1148b4489dae5771ba73c25f0e/k3nig_NULLPTRXDE_2026-10-23_23_33_27_net10.0.trx`;
  FactProducerGate 28/28 and closeout-c11 65/65 pass; the failure is the expected DeferPlanParity golden
  `run/borrow-aliases/match-alias-defer.buk` (CO-R43).
- P3-8 precision note (wc-d6 family, not fixed here): n9b, `Pick(change it, change other)` with a local
  `other` created in `storage`, is SEM351 "'other' ... outlives 'storage'" on base and candidate alike.


## Fix round C11-5 (CO-R59 SEM358, CO-R58 P3-3/P3-4, review rev-c11-3 r1 / CO-R95, CO-R96, CO-R98)

- SEM358 (census row `false-rejection/source-free-generic-opaque-replace-SEM358`): REPAIR, fixed. Cause:
  the Replace reading (MirRelationInference `factsAt`, Replace branch) turned a taken token's origin
  (`take v: MutView[T]`, origin Take) into `ExclusiveBorrow(result, v)` beside the backing. The signature
  refuses an exclusive borrow of a Take parameter, so `authorized` dropped the whole reading, the template
  stated no result fact, and every library consumer's application was SEM358. The rule (invariant: a
  taken token moves in while its referent stays the caller's, so the payload moved out is backed by what
  backs that referent): a Take token's sources read as `BackingOrigin` only. The library now projects
  `backed_by(result, v)`. The token's sources are also stated on the read's own target, not on the path
  within the token (an opaque holder's `w.Value` gave `result.Value`, MIR027 once the reading was
  authorized). The caller-default predicate (`callerDefaultBacks`, CO-R78) is untouched.
  Pins (tests/borrow-matrix/closeout-c11): `sf-generic-replace-take-token-valid` (the storage pair; base
  SEM358, now 42), `sf-generic-replace-take-token-kept-valid` (base SEM358, now 42),
  `sf-generic-replace-take-token-escape` (SEM329 on base and now). g10b `sf-generic-replace-result-escape`
  and its BP-R158 twins stay rejected in both library modes (evidence below).
  Side record (CO-R98): `SwapG[Resource](take slot, ...)` with `slot` bound by a match arm and fed to
  `kept.AddReserved` is SEM173 ("owning call transfer must follow every argument that can exit") even
  without any escape, on base too (`.buk/trash/swapg-take`, `.buk/c11-5/pins/esc-noscratch`). Census row
  `false-rejection/take-token-replace-result-owning-transfer-SEM173`: REPAIR (likely), owner the owning
  call-transfer rule (BorrowArguments / the SEM173 site) reading a Take token's Replace result; fail-closed.
- F1 (CO-R95, CO-R96): the view-free access reading (`BorrowIssue.accessIssueKind`, CO-R59a) applies only
  to INFERRED callee contracts. A stated `borrows` stays exact for direct callers. Local callees: the
  contract state (`ContractStates`, Explicit = stated); imported callees: the new projected bit
  `FunctionContract.StatedRelations` (projection-22, ProjectionContracts `current`; carried through
  `ImportedFunction`, `HirImportedFunction`, `MirImportedFunction`). The predicate is
  `BorrowCallFacts.RelationsStated` (unknown reads as stated, fail closed: callable, interface and
  initializer readings stay exact). Capsule definitions carry no bit (relations re-derived at each
  instantiation, so inferred); an application inheriting a local Explicit template stays Explicit.
  Failure-payload atoms (FR1, result-shaped through the same call) follow the same rule (P3-1).
  The open-type guard is now `MirFacts.holdsOpenTemplateType` (deep, BP-R227; P3-2).
  Pins: fail `closeout-c11/stated-borrows-view-free-result-exact` (s01, SEM202 as base); run
  `change-call-result-outlives-moved-source` (c05) and `change-call-result-readd-to-same-list` (c04b);
  source-free `sf-inferred-viewfree-access-accept` (sf01a, accept 42 both modes),
  `sf-inferred-viewfree-access-scratch-escape` (sf02, SEM351), `sf-stated-viewfree-access-exact` (the
  stated twin, SEM351 at FirstBox's return in both modes where the inferred twin runs 42: the bit is read across the boundary). Format: ProjectionFormatTests
  "function rows carry the stated relation bit and a row without it is refused" (BKI113 for a row
  without the field); compiler/projection-interface.md names the field under projection-22.
- E1 (review rev-c11-3, source-free generic `NextOfG[T]` at Box[i32], SEM358 both modes, same package 42):
  REPAIR, fixed. The application inherited its imported capsule template's Explicit state (an imported
  template is Explicit only as the body its published contract must cover), so its body was compared
  exactly with the template's empty contract. BorrowModel.boundaryLoanProgram no longer passes an
  imported template's Explicit state to its applications. Pins `sf-generic-next-box-accept`,
  `sf-generic-next-box-two-live` (42 both modes), `sf-generic-next-box-scratch-escape` (SEM351).
- E2 (h03, MIR062 internal error, base too): open in C11-6 (see handoff). Cause: the application's P3c
  contract is its template's (no result fact) completed by the EL1 reading of the substituted signature;
  with a callable parameter that reading is undetermined, so the application states nothing while its
  body infers `SharedBorrow/BackedBy(result.V, [l, f])`; verifyResultContract then has no rule for an
  application's uncovered body and raises MIR062. REPAIR: a located rejection at the template's return
  (statedWitness for an application) or an EL1 reading for callable inputs.
- E3 (h07, `Box[T].Create(T.From(take l.AsSpan()), in: storage)` SEM351 "outlives 'storage'" in Wrapper,
  base too): precision record, REPAIR-vs-NEW verdict REPAIR (likely): the template reads the `From`
  slot's result (a T built from a borrowed span) as escaping `storage`; the program is a UAF attempt in
  `Mid`, so the rejection is sound but located one frame early. Owner: the T.From slot reading
  (BA11 instantiatedSlotReading) at a template's Box payload. Census row
  `precision/template-from-slot-box-payload-SEM351`.
- P3-3 hostile cells: ProjectionHostileTests "generic capsule admits a private opaque owner and rejects
  forged private owner rows" gains the capsule-only forgery under an honest declaration row
  (genericDefinitionMatchesDeclaration); new test "generic capsule rejects a private opaque owner claimed
  by another module" (two-module package; the capsule's private owner declaration forged to the other
  module; rejected as VerificationFailed: the private-index re-run's same-module owner condition).
  The reviewer's s01/sf01a/sf02/c05/c04b cells and the stated twin are committed (P3-4 of rev-c11-3).
- P3-4 (rev-c11-2): FactPlanTests `ExitSpillTests` (exact form read as the exit value; an unrecorded local
  and a user `let` read as they stand; a trailing non-reclaim instruction and a mutable declaration break
  the form), MirVerifierTests "MIR authority refuses an exit spill recorded before reclaim insertion",
  MirLocalNumberingTests maps ExitSpills through the rename.

## Fix round C11-7 (spawn order 2026-10-24, Muse writer; code by inspection, head built+grants)

- MERGE-BASE: integration `ffe5db65f` merged `--no-ff` as `4d0acb6d8` (no conflicts); the
  coordinator checkpoint `17c022125` under it verified as debug `eprintfn` instrumentation only
  (two `BUK_C11_DEBUG` prints in `MirRelationInference.fs`), removed in this round's diff.
  Build + `grants` clean on the merged head before any fix.
- Element-copy MIR062 (CO-R117, open ICE at spawn): FIXED at the inference fact read. Trace:
  `Make`'s exit value `MirBinary(arr, MirFixedArrayIndex, 0)` had no `factsComposite`/
  `sourceFactsComposite` arm (a field copy projects the source's facts; `DerivedView` covers the
  GetChecked spellings only), so the exit reading was None and the contract unproduced. Both
  readers now read a fixed-array element copy as the copied element's facts with no added path and
  no loan of the array's storage (an array is one borrowed path, `publicPath`; the recovery follows
  the same step, CO-R29's element table untouched: a Copy-typed index is not a move-out).
  Regression-before-fix: all five `r117` variants MIR062 on the merged build (native+oracle);
  after: 42 native. Pins: run `fixed-array-element-copy-return`,
  `fixed-array-element-copy-overwrite-return` (overwritten element's span, 42 not 1); fail
  `fixed-array-element-copy-local-escape` (SEM351 @ 8:96), `fixed-array-element-copy-write-while-live`
  (SEM202 @ 13:5, as for a directly taken span). Parameter-array and struct-element copies probed
  green (`.buk/c11-7/elem`, pre/post tags pre1/f1).
- CO-R124 REPAIR row (let-bound Change call with a callable argument, SEM351): FIXED in
  `BorrowRecovery.derivedWriteSites`. Cause (instrumented): `Mid`'s point read of the result local
  `w` recovered `[(l, [], EntryOrigin); (call, [V], DefinedAt)]`; the whole-result
  `AccessOrigin Change` of `l` beside the correct `SharedBorrow(V, [l, f])` came from the
  derived-write join: the callable argument counts as a token holder, `reaches` returned true for
  every local, so the call's Change input was joined as a possible content of the fresh result
  local. A holder-held token can write only storage it could already name: a parameter's storage,
  or storage the body hands out by Change or addresses with a write token (`localExposed`, read off
  the same body scan). Direct token steps keep their element-storage scoping. Pins: run
  `change-call-letbound-callable-forward` and `...-forward-generic` (42; before: SEM351/SEM358);
  fail `change-call-letbound-callable-grow-uaf` (SEM202 @ 15:21 at the grow; before the fix this
  cell was SEM351 at the return, so the rejection is also better located). No-callable control 42
  before and after; scalar-callable variant 42 after (`.buk/c11-7/r124`, tags r1/r2, oracle r2o).
- E3 (`Box[T].Create(T.From(take l.AsSpan()), in: storage)`): FIXED; the C11-5 record's verdict
  holds (REPAIR) but the mechanism is the allocator caller default, not the slot reading: the valid
  program itself was rejected (valid-direct control SEM351 too). The application's completed
  contract states the payload's access fact (`ExclusiveBorrow(result, [l])`) and EL1 never names an
  allocator a backing source, so the Box's backing by its `storage` argument was unauthenticated
  once `statesResultFact` switched the caller default off (TV-11). One rule on its three readers:
  backing by an allocator parameter/argument is the caller default beside stated access facts -
  `BorrowExports.callerDefaultBacks` (callee authentication), `BorrowRecovery.undescribedBacking`
  (callers follow the allocator argument of an allocation-backed result), and the
  `verifyResultContract` comparison for produced contracts (allocator-default `BackedBy` sources
  do not count against it; an Explicit stated contract stays exact, BP-R111, and
  `callerDefaultCovers` keeps its no-result-fact gate). Pins: run
  `generic-from-slot-box-application` (42; concrete control 42 before and after); fail
  `generic-from-slot-box-application-grow-uaf` (SEM202 @ 16:21 at the grow),
  `generic-from-slot-box-application-scratch-escape` (SEM329 @ 17:5). Census row
  `precision/template-from-slot-box-payload-SEM351` closes by its run pin.
- BP-R233 rerun and focused selections: see "READY evidence (C11-7)" below (filled from the runs).

## Fix round C11-8 (ruling CO-R146, review rev-c11-4 r1 T1/T2 and F1 under CO-R145)

- CO-R146 REPAIR row `internal-error/replace-exchange-result-as-template-part-MIR062` (new row for
  CO-INT's census script): a template returning the element a `Replace` moved out of a template
  local as a result part (`PutG[T, B]` returning `(take s, take old, take y)`, C3-2's h2a/h2b/h2v)
  made instance inference `Undescribed`, MIR062 "inference failed" on a valid program. Reproduced on
  this branch's head `b70a48bd1` (MIR062, probes `.buk/c11-8/r146`, tags head1/fix1/fix2o/fix2s) and
  on the integration base by C3-2's A/B; on origin/main `3cf422e1c` the same programs are a located
  SEM351 at the template's return (tag main1), so the internal-error form is integration-side and
  the false rejection is the older shape. Cause, at the one inference owner
  (`MirRelationInference.inferFrom` point reading): the current (recovery) reading of a composite
  exit value failed whole when another part could not be point-read, and the historical reading
  cannot describe a Replace result, leaving the exit undescribed. Two defects: (1) an origin
  recovered at an element prefix (`[IndexProjection 0; S]` inside the returned array) has no
  boundary name, so `projectionNames` refused the whole read; a public path names no element
  (`publicPath` stops at the container, as `selectedEntry` reads such a selection), so the prefix
  now stops at its container and the origin backs the whole container part, an upper bound.
  (2) A stored place whose type can carry no relation (a forwarded scalar part) was sent to store
  recovery, whose empty result reads as unknown; it now reads through `factsCore`, as every other
  place of that type does, in both fact readers (`factsAt`, `sourceFactsAt`). MIR062 is untouched.
  Pins (regression-before-fix by the probe tags above): run
  `replace-exchange-part-return`, `replace-exchange-part-noarray-return`,
  `replace-exchange-part-concrete-return` (42 native and oracle, tags p2/p2o); fail
  `replace-exchange-part-old-local-escape` (SEM351 @ 19:5),
  `replace-exchange-part-array-local-escape` (SEM351 @ 19:5),
  `replace-exchange-part-grow-while-live` (SEM202 @ 23:21); C3's invalid sibling h2 stays SEM351.
  A neighbour left as found: the whole-result form (`PutG[T]` returning `old` alone) is a located
  SEM358 on base and candidate alike (probe `.buk/c11-8/min/m2`), no internal error.
- T1 (P3): the reviewer's source-free shapes committed under `tests/borrow-matrix/closeout-c11`:
  `sf-from-slot-box-application-valid` (sf5, accept 42), `sf-from-slot-box-application-scratch`
  (sf2, SEM329), `sf-element-copy-write-while-live` (sf3, SEM202; base MIR062),
  `sf-generic-callable-application-grow` (sf4, SEM202; base SEM358). The member's directory now runs
  ok 19/19 in source-path mode (run dir `.buk/borrow-matrix/20261024-111118`) and 19/19 in
  published-artifact mode (`.buk/borrow-matrix/20261024-111243`).
- T2 (P3): no source pin discriminates `localExposed`'s body-scan disjunct
  (`BorrowRecovery.derivedWriteSites`, BorrowRecovery.fs:2315); recorded here with the argument.
  The disjunct only gates `reaches` for a holder-typed (non-write-token) token, joining a call's
  other inputs into the recovery of a fresh local. Whenever a holder in the body can genuinely hold
  a token into that local, the token was minted from it in this body, and that minting is itself a
  Change pass or a write-token-typed value naming the local - the scan's own condition - and it
  also creates the direct loan chain (local -> token -> holder) whose conflicts are decided before
  any recovery join: every attempted shape is rejected earlier (SEM202 at the mutable-span mint
  beside a live shared span, SEM202 at a shared read beside the live holder token, SEM351 on a
  borrowing payload stored through a Take holder inside the callee, SEM329 by the callee's stated
  retention at the scratch end). Executed mutation evidence (`.buk/c11-8/t2`, tags t2e/t2emut,
  plus `.buk/c11-7/pins.ps1` tags mut7/mut7t): with the body scan disabled by an env-gated mutant,
  all 10 candidate shapes (the reviewer's d1/d2 and v1-v8 here) and the 10 committed C11-7 pins
  keep their verdicts exactly; with the mutant forcing exposure true, exactly the CO-R124 pins
  regress to their pre-fix verdicts (SEM351/SEM358), so the mutant plumbing is proven and the
  scan's false side is the side the CO-R124 pins cover. The holder route itself is pinned for
  soundness by run `holder-token-replace-storage-valid` (42) and fail
  `holder-token-replace-scratch-escape` (SEM329 @ 21:5), native and oracle (tags p2/p2o).
- F1 (P2, CO-R145): `ProjectionFormatTests` "function rows carry the stated relation bit..." was
  red on this head in both modes. Two fixture defects in this member's own test: its stated source
  stated `borrows` without the backing a stated contract must also state (SEM358 class), and its
  row-splitting transform split declaration rows on `|` where rows are tab-joined, so it never
  removed the bit. Both fixed in the test only; the selection is 85/85 in Production
  (`.buk/test-results/86ec6111f2ad4c56a5914437b469732f/k3nig_NULLPTRXDE_2026-10-24_15_52_42_net10.0.trx`)
  and shadow-assert
  (`.buk/test-results/fa0e8b84c3cd464992bf75019e27273d/k3nig_NULLPTRXDE_2026-10-24_15_52_02_net10.0.trx`).
- Evidence (C11-8): BP-R233 sweep (`.buk/c11-7/sweep7.ps1`, 72 cells) verdict-identical to the
  C11-7 record, zero internal errors; new pins as probes native + oracle (tags p2/p2o, modes agree);
  focused selection under shadow-assert: see below, filled from the final run.

## Fix round C11-9 (CO-R151 dispositions)

- CO-R151(b) `c1-f4-owned-array-init-captures-temp-returns-storage-box-valid` (valid, must run 42):
  false SEM329, never re-pin. Two sufficient causes, each proven by single-hunk revert at the
  commit that introduced it (probes `.buk/c11-9`, tags b70allrev/b70localback/b70undescback/
  wipUndescR146rev/narrow1): (i) at b70a48bd1, `BorrowRecovery.undescribedBacking`
  (BorrowRecovery.fs:2101, E3 caller-default reader) following Allocator-typed arguments beside
  described contracts puts a backing loan on `keep` from the scratch `temp` allocator (`keep`
  borrows the storage of `temp`, `BackingLoan` in the borrow explain); the temp-unused twin
  (`.buk/c11-9/b2-temp-unused-valid.buk`, initializer returns a constant storage Box) is also
  SEM329, so no data flow from `temp` is needed; the named-function twin (scratch inside the
  callee) runs 42. This reader is C2-6's CO-R143 single-rule unification: not edited here,
  QUESTION to the coordinator. (ii) At the WIP head the CO-R146 stored-place gate in
  `MirRelationInference.factsAt`/`sourceFactsAt` (non-relation-carrying stored places bypassing
  store recovery for `factsCore`) is independently sufficient; narrowed here to a fallback used
  only when store recovery cannot read the place, which is the CO-R146 ICE shape (without any
  fallback `replace-exchange-part-{return,noarray-return}` are MIR062 inference-failed). With
  the narrowing, the Replace-exchange pins and twins keep their verdicts native and oracle
  (tags narrow1/narrow1o: 4 run pins 42, escape SEM351, grow SEM202, scratch SEM329), and (b)
  remains red from cause (i) alone, as at b70.
- CO-R151(a) `chain-view-type-drop-escape`: not re-pinned. SEM358 @ Pair's return is from a
  wrong fact (REPAIR), not the correct first error: the valid twin
  `.buk/c11-9/a2-pair-span-param-valid.buk` (Pair[Span[u8]] over a parameter span, used while
  its backing lives) is rejected with the same SEM358, and Pair[i32] and the no-Box
  Two[Span] shapes run 42. Exact mismatch (full text in
  `.buk/c11-3/pk/at-f1bee-a2-pair-span-param-valid/build.log`, where the same body is MIR062
  before E2): inferred `BackedBy(result.Tail.Some, [second, storage])` against the completed
  contract's `SharedBorrow(result.Tail.Some, [second])` + `BackedBy(result.Tail.Some, [storage])`;
  the view field copied directly (`Head`) carries borrow only in both readings, so the extra
  backing source enters through the Box.Create transfer reading. At b70 with every C11-7 hunk
  reverted the verdict is unchanged (tag b70allrev), so this row predates E3/element-copy/
  CO-R124 and is not one of the caller-default readers; it is the export inference's reading of
  a transferred payload's backing at the container place against the scheduler's contract.
  REPAIR (this member's inference area), left open for the coordinator's ruling beside (b):
  C2's unified caller-default rule may also settle which side of this comparison states the
  backing of a listed borrow source.

## Carried

- HIR check (C11-1 ruling): "a closure environment template's constraints name only its own
  parameters" is not enforced by a HIR verifier; carried as this one-line record (HIR023's fix makes
  it hold by construction in `allocateClosureEnvironment`). Owner: lane G, a HIR verification
  follow-up (a HIR verifier check that every carried environment constraint names only the
  template's own parameters), to be filed with the next lane G HIR-verification slice.
- MIR056 precision residual (two valid probes located SEM351): owned by C2-2's row
  `precision/opaque-holder-mutview-take-slot-SEM351`, not carried by C11.
- MIR062 family: moved to C1-2 (CO-R29).

## READY evidence (C11-2)

- `Slice=architecture` under shadow-assert: 192/192
  (`.buk/test-results/befea65ae14849629de919d11947b576/k3nig_NULLPTRXDE_2026-10-23_15_57_36_net10.0.trx`).
- MIR032 valid twins on the final build (477a708ac): 42 in Production, shadow-assert and an oracle build.

## READY evidence (C11-7)

- New pins as probes on the final build: native tag `p2` and oracle tag `p3o` (`.buk/c11-7/pins.ps1`),
  5 run pins exit 42 in both, 5 fail pins at their pinned ids/positions in both (modes agree, VC1).
- Focused selection (`.buk/c11-3/tests.ps1` filter: FactProducerGate, closeout-c11, gc4-join,
  borrow-aliases, t212b, borrow-core-exits): Production 175 passed / 7 failed / 182
  (`.buk/test-results/a09de6c928f94b19bf951bce8fdf70ca/k3nig_NULLPTRXDE_2026-10-24_12_54_55_net10.0.trx`),
  shadow-assert 175 / 7 / 182, the same seven
  (`.buk/test-results/052a0ab9085844788d56dfe7b8a3c5c6/k3nig_NULLPTRXDE_2026-10-24_12_56_03_net10.0.trx`).
  All seven are parent-golden or gate sites outside this diff: 5 parity/import goldens A/B-identical
  with and without the C11-7 source changes on the merged head (subset 5 failed / 13 both ways;
  base `.buk/test-results/1707a3570d9845f5bb758d7fa26d656a/...12_34_23...trx`, fix
  `.buk/test-results/ac8b9a90cf5b4c40a04be70cd0d6fc32/...12_39_11...trx`), and 2 FactProducerGate
  ratchets in files this round does not touch (`MirBorrow.collectBoundaryLoans` size,
  `BorrowIssue.inferredCallContract` catch-alls). This round's own gate sites
  (`BorrowRecovery.derivedWriteSites/localExposed`, `BorrowExports.verifyResultContract` size from
  the comparison) were fixed in code, no new allowlist entries. A wider selection first run
  (tests7, corpus relations/memory-safety samples included) read 3247 passed / 105 failed, every
  failure in the same parent-golden classes; its evidence stamp was voided by a matrix edit during
  the run and is not counted here.
- Corpus pin corrected under the merge: `take-owned-list-before-exiting-argument` SEM173 moved
  12:12 -> 13:12 (the offending call; same diagnostic, integration-sourced position).
- BP-R233 rerun (`.buk/c11-7/sweep7.ps1`, output `.buk/c11-7/sweep7-out.txt`): 72 cells across
  c11-3 probes+tw, c11-5 e, c11-6 e2x+e3n+s173c+r117, c11-7 elem+r124+e3+e3c - 40 accept (42),
  32 located rejections, zero internal errors. (`wc-*` SEM105/SEM214/SEM168 authoring cells and the
  absent c11-5/tr holding directory as before.)
