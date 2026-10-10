# PERF-VERIFY-001 member PLANS: completion matrix

Member PLANS of [PERF-VERIFY-001](../../../slices/PERF-VERIFY-001.md): T3.2 (one
defer-exit plan) and T3.3 (one reclaim-liveness plan), under the binding rulings of
the [plan §10.4](../../../compiler-performance-plan.md#104-sprint-3-perf-verify-001)
and the sprint journal (R9, R10, R16, R18). Branch `slice/perf-verify-001-plans`,
base `efbff990`. mirWork base 6,983,797 (Production, numeric policy).

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`, `killed`,
`skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

## Baseline facts (read at `efbff990`, Phase A)

- The 21 later-only programs of the baseline assessment §5 split as **8 defer** cases
  (`split-source-defer-read`, the six `defer-alias-*` of `fail/borrow-fix-defer-alias`,
  `fail/borrow-aliases/write-before-pending-defer`) and **9 reclaim/scratch** cases
  (the seven `g10*` of `fail/memory-safety`, `g10b2b-param-allocator-store-change-param`,
  `scratch-exit-panicking-store`), plus 3 await and 1 Instantiated case (AWAIT). The
  spec and §10.4 say "9 defer, 8 reclaim"; the file list gives 8 + 9 (same 17 files).
  Which mechanism each scratch case needs is established by the direct acceptance
  test, not by the label.
- There is no `tests/corpus/run/defer/` directory. "run/defer/*" is read as every run
  case whose path names `defer` (27 at the base: `run/borrow-fix-defer-alias/*`,
  `run/memory-safety/*defer*`, `run/borrow-aliases/match-alias-defer`, ...).
- SemanticGeneric MIR carries `MirRegisterCleanup(id, action)` and `MirRunCleanups ids`
  (lowering's `runDefers` at scope exits, `break`, `continue`, `return`) and unwinds the
  whole active stack implicitly at `MirFail`/`MirPanic` terminators. The borrow solve
  ignores both instructions (`BorrowAccesses.pointUses`, `addInstructionAccesses`), so
  no cleanup execution and no storage reclaim exists for it before Primitive.
- `expandDefers` (MirTransforms.primitiveWithWork) is one cleanup-stack worklist that
  decides **every** registered action's execution (deferred thunks, static, intrinsic
  and callable cleanups) at `MirRunCleanups` sites and at fail/panic unwinding, strips
  cleanup ids, builds closure cleanup plans and cancellation snapshots from the same
  stack. `addReclaims` runs on the expanded body (availability fixpoint,
  `scopeEndLiveness`, `borrowedReclaimLocals`) and inserts reclaims before storage
  ends and overwrites, at exits, at goto edges and on new edge blocks of branch edges,
  and fills cancellation snapshot reclaims.

## Design note (Phase A; open points are the QUESTIONs sent to `main`)

### T3.2 `MirDeferPlan` (new `src/Buk.Mir/MirDeferPlan.fs`)

- Placement: after `MirAsync.fs` (it needs `MirAsync.invokeBlock` for the await fold),
  i.e. after `MirFacts.fs` as required and before every Borrow* file. fsproj and
  `status/compiler-architecture.json` in the same commit.
- Owner of the cleanup-stack semantics of one body: incoming stack per block (merge,
  MIR049), disarm by passes/transfers carrying cleanup ids (MIR052), exact LIFO runs
  (MIR049), fail/panic unwinding, return with an active stack (MIR049).
- Shape: `Map<BlockId * DeferSite, DeferExecution list>`;
  `DeferSite = RunAt of instruction index | Unwind` (the sites that exist in this MIR:
  a `MirRunCleanups` instruction, and the fail/panic terminator; there are no
  edge-placed executions); `DeferExecution = { Cleanup: CleanupId; Action:
  MirCleanupAction; Order: int }`, a `MirDeferredThunk(thunk, captures)` action giving
  `Thunk` and `Captures`. Every registered action is in the plan (one stack decides all
  of them; T3.3's availability needs the static cleanups' retirements).
- Await fold: the same walk records the await sites (instruction or terminator value
  containing a `MirAwait` outside an invoke-linked block) with their precommit
  cancellation origins, the invoke-linked terminators' rollback/cancellation origins
  and the closure cleanup origins; `containsAwait` is deleted.
- Consumers: (1) the SemanticGeneric solver: own top-level helper in `BorrowAccesses`,
  one call in `generateAccesses`, which adds at each site the **Primitive call form**
  of every planned execution (`emitCleanup`'s value: thunk call with
  `MirPass(i, mode, mode = Take, None, load capture)`; static cleanup call; intrinsic
  unary; callable discharge) as values evaluated at that point (loan uses via the
  ordinary point-use path, read/move/write/summary accesses via the ordinary value
  and call paths); (2) `expandDefers` becomes a stack-free rewrite that strips cleanup
  ids and transfers, fills closure plans and inserts executions and snapshots from the
  plan. Its worklist, `disarm`, `cancellationOrigins` stack walk and `containsAwait`
  are deleted.
- R10: the plan is computed by `MirDeferPlan.plan` where consumed (solver on the
  SemanticGeneric body, `expandDefers` on the Specialized body); corpus test that both
  plans agree per function modulo the instantiation's function/local maps.

### T3.3 `MirReclaimPlan` (new `src/Buk.Mir/MirReclaimPlan.fs`, after `MirDeferPlan.fs`)

- One producer of availability and liveness over a body: reads and retirements of an
  instruction are its values' plus, at a `RunAt`/`Unwind` site, those of the planned
  executions (defer-aware: storage a deferred thunk reads stays live to its site). On
  the expanded body the plan is empty and the inserted calls are ordinary values, so
  the same producer serves both bodies.
- Shape: per block, `(ReclaimSite * MirRollbackPlace) list` with
  `ReclaimSite = Before of instruction index | AtExit | OnEdge of BlockId`; the §10.4
  "(instruction index, local)" generalized to the field places of `MirStoreField`
  reclaims, exit reclaims and goto/branch edge reclaims that `addReclaims` inserts
  today; plus the availability before each instruction/terminator that cancellation
  snapshot reclaims read.
- Consumers: the solver (own helper in `BorrowAccesses`, one call in
  `generateAccesses`): a planned reclaim is the access and point-use of a
  `MirStorageReclaim` at its point (MoveAccess of the place; the allocation-backing
  use of `pointUses`, which is what makes the scratch cases SEM329 at Primitive);
  `addReclaims` inserts from the plan; its fixpoint, `scopeEndLiveness`,
  `borrowedReclaimLocals` call and availability tables are deleted (moved, one owner).
- R10: plan equality SemanticGeneric vs Specialized per function; the expanded-body
  plan is compared through the expansion's index shift.

### Tests

- New `tests/Buk.Tests/FactPlanTests.fs` (Slice=mir, Category=MirPlans; affinity rule
  `^tests/Buk\.Tests/FactPlanTests\.fs$`): (a) each of the 17 cases is rejected by
  SemanticGeneric admission alone with the corpus header's ID (and position where the
  header has one), observed through `MirAdmission.verifiedContracts`, failing at the
  parent (R16); (b) plan equality SemanticGeneric vs Specialized over the corpus
  `run/` cases with cleanups (R10); (c) unit plans for hand-built bodies (LIFO, disarm,
  unwind, loop back edge, MIR049/MIR052 problems unchanged).
- `PrimitiveParityTests` gains `t3-2` and `t3-3` goldens captured at `efbff990`
  (Primitive fingerprints of every defer/cleanup/scratch/reclaim/await run case,
  ~120 cases); `t1-4` keeps passing.
- New corpus: `fail/` defer writing through an alias on a loop back edge
  (`continue`), and on a `fail` exit (unwind site); `run/` cases: defer reading
  storage that would otherwise be reclaimed before the exit (identical output), a
  view read by a defer across `fail take x`, two defers at one site, branch-edge
  reclaim with a view live on the other edge (false-positive probes).
- Suites: MIR verifier, storage-reclaim, `MirBorrowTests`, `BorrowRelationTests`,
  `PrimitiveParityTests`, `Slice=architecture`, FactProducerGate, whole corpus,
  `Category=BorrowMatrixSample`, dogfood (bsum, Rift, Weave).

### Pricing plan

- mirWork at parent and at each task commit (`numeric-policy -Strict`). Expected on
  this branch alone: up, because SemanticGeneric gains the plan walks and the solver
  events while Primitive is still verified in Production until POLICY's switch; the
  `containsAwait` fold removes at most ~1.4% (QUESTION 1).
- Indicative time A/B (`BUK_HOST=0`, N ≥ 5) on bsum and Std only if mirWork moves by
  more than 0.5%.

### Risks

- K1 false positives from point sharing: unwind executions and exit reclaims share the
  terminator's point (Primitive gives them their own points before the terminator);
  several executions at one `MirRunCleanups` share a point; branch-edge reclaims have
  no point of their own at SemanticGeneric. Mitigation: probes above; a branch-edge
  reclaim's move is argued redundant (a loan of a place dropped at a join is live
  there only if the moving path already conflicts) and is checked by the probes; if a
  probe fails, ask for synthetic points (MirFacts graph) rather than weaken.
- Generic bodies: storage-owner reaching depends on concrete types, so a template's
  SemanticGeneric reclaim plan can lack reclaims of type-parameter locals that its
  Specialized instance has. The R10 test reports this; QUESTION 3.
- Dependency order: `MirCleanupVerification.borrowedLocalsForRetirement` (file after
  the borrow files) is needed by the reclaim plan before `BorrowAccesses`; it moves to
  its one owner earlier in the compile order (no copy).
- Region overlap: the AwaitCancellation snapshot insertion inside `expandDefers` is
  where the `containsAwait` fold happens (AWAIT owns "the AwaitCancellation snapshot
  region"); QUESTION 4.
- Diagnostic positions: Primitive locations of inserted instructions resolve through
  shifted indices; the 17 cases' expected positions came from Primitive. A changed
  position on a single-error case is the KILL (R18); measured by test (a).

## T3.2 One defer-exit plan

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 2.1 | `MirDeferPlan.fs` producer (shape §10.4, fsproj, architecture ledger) | open | | |
| 2.2 | Solver models each planned execution as the thunk call at its site (own helper, one call in `generateAccesses`) | open | | |
| 2.3 | `expandDefers` consumes the plan; its derivation deleted | open | | |
| 2.4 | `containsAwait` re-walk folded into the plan (mirWork at parent and head) | open | | ceiling ~1.4% |
| 2.5 | R10 plan equality SemanticGeneric vs Specialized (corpus test) | open | | |
| 2.6 | Primitive fingerprint parity, goldens `t3-2.json` captured at parent; `t1-4` passes | open | | |
| 2.7 | The 8 defer cases keep ID and position, now rejected by SemanticGeneric alone (R16 test) | open | | R18 list if any multi-error case changes |
| 2.8 | New fail cases: alias write on a loop back edge; on a `fail` exit | open | | |
| 2.9 | Run cases: no new false positive (defer run cases, probes) | open | | |
| 2.10 | No accepted program rejected: whole corpus, BorrowMatrixSample, dogfood | open | | KILL |
| 2.11 | Shadow list loses the defer cases | integration-only(shadow run on the combined tree) | | member evidence: 2.7 |

## T3.3 One reclaim-liveness plan

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 3.1 | `MirReclaimPlan.fs` producer, defer-aware liveness (fsproj, ledger) | open | | |
| 3.2 | Solver models each planned reclaim as a kill/write event at its point (own helper) | open | | |
| 3.3 | `addReclaims` inserts from the plan; `scopeEndLiveness`, `borrowedReclaimLocals`, availability derivation deleted | open | | |
| 3.4 | R10 plan equality (corpus test) | open | | generic-template caveat |
| 3.5 | Primitive fingerprint parity, goldens `t3-3.json`; `t1-4`, `t3-2` pass | open | | |
| 3.6 | The 9 reclaim/scratch cases keep ID and position, rejected by SemanticGeneric alone | open | | |
| 3.7 | Run case: deferred thunk reads storage otherwise reclaimed before the exit (accepted, identical output) | open | | |
| 3.8 | Storage-reclaim suites, MIR verifier suites, PrimitiveParityTests | open | | |
| 3.9 | No accepted program rejected: whole corpus, BorrowMatrixSample, dogfood | open | | KILL |
| 3.10 | mirWork at parent and head | open | | |
| 3.11 | Shadow list loses the reclaim cases | integration-only(shadow run on the combined tree) | | member evidence: 3.6 |

## Failed hypotheses

(none yet)

## Multi-error first-error changes (R18)

(none yet)
