# BORROW-CLOSEOUT-002 member C11: completion matrix

Member C11 (CLOSEOUT-NEXT3): four pre-existing, fail-closed internal errors. Writer C11-1, branch
`slice/borrow-closeout-002-c11-002`, base `3cf422e1c`. Rows are applied to the census by CO-INT.

| Row | Verdict | Fix (owner) | Committed cases | Executed result |
| --- | --- | --- | --- | --- |
| `internal-error/closure-env-associated-constraint-HIR023` | closed: located rejection (SEM351) for the probe; valid twins run 42 | `DeclarationCompletion.allocateClosureEnvironment`: the environment template is closed under the enclosing constraints and carries them, substituted | `tests/corpus/fail/closeout-c11/closure-env-associated-lend-store.buk`, `tests/corpus/run/closeout-c11/closure-env-associated-item-capture.buk`, `tests/corpus/run/closeout-c11/closure-env-constraint-chain.buk` | see HIR023 below |
| `internal-error/binder-parallel-replay-duplicate-type` | closed: probe runs 42 at every job count | `LayerScope.append`/`Within` (LayerTable.fs): a `Within` consequence belongs to the entry it is a consequence of, even while an enclosing entry is being created | `tests/corpus/run/closeout-c11/binder-parallel-replay-span-open-item.buk`, `tests/corpus/run/closeout-c11/binder-parallel-nested-shape-adoption.buk`, BinderNodeTests scenario `nestedadopt` | see CMP001 below |
| `internal-error/opaque-mutview-take-store-MIR056` | open | | | |
| `internal-error/gi02-match-move-out-of-look-MIR032` | open | | | |
| `wrong-code/concrete-list-intoiter-next-return-reclaim` (CO-R18, added by CO-INT) | closed: runs 42 | `MirTransforms.addReclaims`: an exit whose returned or failed value reads in place a local the exit reclaims evaluates the value into a fresh local before the reclaims | `tests/corpus/run/closeout-c11/list-intoiter-next-return-{concrete,generic,some-wrap,struct-literal,tuple}.buk`, `list-intoiter-next-twice-return.buk`, `tests/corpus/fail/closeout-c11/list-intoiter-return-span-of-local.buk` | see wrong-code below |
| `internal-error/smalllist-intoiter-direct-return-MIR062` (CO-R25) | open | | | |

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
  `return match it.Next() {...}`. After: all 42 in Production, `BUK_VERIFY=shadow-assert` and an
  oracle build. A view of the owned iterator returned (twin) stays SEM351 @ 11:5; a List of spans
  returned through `it.Next()` keeps its base verdict (SEM351).
- Review rev-c1-1 O-2: the in-source `FirstG[T]` probe runs 42 (Production, shadow-assert, oracle);
  its source-free pair, committed as `tests/borrow-matrix/closeout-c11/sf-first-g-valid`, is `ok` in
  both library modes (`tools/borrow-matrix.ps1 run -LibraryMode source-path|published-artifact`).
- Corpus and PerfParity under `BUK_VERIFY=shadow-assert` (`Category=Corpus|Category=PerfParity`):
  6342/6342 passed, no perf-parity golden moved
  (`.buk/test-results/6adf5212a8814b33a209b1d188856cd0/k3nig_NULLPTRXDE_2026-10-23_12_15_25_net10.0.trx`).
- Separate pre-existing row: a SmallList `IntoIter` + direct `return it.Next()` is an internal error
  `MIR062 relation contract of function#.. was not produced` (CO-R25, next).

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
