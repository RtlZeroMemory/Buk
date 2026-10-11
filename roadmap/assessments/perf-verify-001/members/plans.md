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

Rulings: R22, R29 (shape: every registered action, sites `RunAt idx | Unwind`), R31 (phase-aware
program fields), R32 (one entry in `MirBorrow.deriveBoundaryLoans`), R33 (relocation, VC1-L), R39 (approach 2:
planned points), R40, R42. Commits: `0633b876` (goldens and tests at the parent), `ff94879d`
(T3.2, approach 1), T3.2 approach 2 (this matrix's commit; `IMPLEMENTED` names it).

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 2.1 | `MirDeferPlan.fs` producer (fsproj after MirAsync, architecture ledger) | done | parity 2.6, defer cases 2.7, R10 2.5; FactProducerGate 28/28 with `MirDeferPlan.fs` in `otherProducers` | `plan` split into top-level helpers (`walkValue`/`passArgument`, `walkRoots`, `walkTerminator`, `execute`, `runCleanups`, `walkInstruction`, `walkBlockTerminator`, `processSeed`; none over 150/60 lines). Catch-alls: `registersCleanups` and `walkInstruction` made exhaustive; the 9 remaining sites (moved from `primitiveWithWork/expandDefers/processSeed`, 10 sites at `efbff990`) allowlisted with their reasons |
| 2.2 | Solver models each planned execution in Primitive's call form at its site | done (approach 2, R39) | whole corpus 4745/4746 before the R42 header (TRX `.buk/test-results/d1664543b7f149b9bc0dfed2d8ff400c/`), the one failure rr24 (row 2.15), then rr24 1/1; the 5 approach-1 KILL cases pass; BorrowMatrixSample 4/4 (TRX `.buk/test-results/4ac1fd3b1899478f8bf3136d362ac1a0/`) | `MirFacts.withPlannedPoints` gives each planned execution its own point (`MirEvaluate` of `MirDeferPlan.callForm`, Primitive's instruction), before its `MirRunCleanups` point or before the unwinding terminator; edges into the site enter the first planned point; keys `(block, -1 - ordinal)`; the graph exists only in the solve of a body before Primitive (`BorrowAccesses.withPlannedPoints` substitutes the root body's structure in the boundary facts; `createGraph` unchanged). `BorrowAccesses.relocatePlanned` locates witnesses at the site (`expandDefers`' origin for the inserted calls). Approach 1 is Failed hypotheses |
| 2.3 | `expandDefers` consumes the plan; derivation deleted | done | parity 2.6 (340/340) at `ff94879d` | worklist, merge, disarm, stack threading and the local `containsAwait` deleted; positions without transfers, cleanup-bearing passes or closures not rebuilt |
| 2.4 | `containsAwait` re-walk folded into the plan | done | `MirDeferPlan.plan` uses `MirAsync.containsAwait` (made internal, R23) | mirWork: parent 6,983,797 (`.buk/perf/np-parent.json`), `ff94879d` 7,005,552 (`.buk/perf/np-t32.json`), approach 2 7,005,682 (`.buk/perf/np-t32b.json`): +21,885 (+0.31%) at parent; the SG plan walks and per-execution call forms plus the Primitive plan walk minus the fold (R22: member delta; Primitive verification still runs in Production on this branch) |
| 2.5 | R10 plan equality SemanticGeneric vs Specialized per emitted unit | done | `PlanEqualityTests` 277/277 (every `t3-2` and `t3-3` case; each Specialized function compared with its SemanticGeneric body, an application with its materialized Instantiated body) | compares the solve's part of the plan (executions, problem); T3.3 adds the reclaim plan |
| 2.6 | Primitive fingerprint parity (`t1-4`, `t3-2`, `t3-3`) | done | `ff94879d`: PrimitiveParityTests 50/50, DeferPlanParityTests 122/122, ReclaimPlanParityTests 168/168 | goldens captured at `efbff990` |
| 2.7 | The 8 defer cases rejected by SG admission alone with header diagnostics | done | FactPlanTests defer theory 8/8 at `ff94879d`; 0/8 at the parent (all admitted) | one VC1-L correction, row 2.12 |
| 2.8 | New fail cases: alias write on a loop back edge; on a `fail` exit | done | `fail/borrow-fix-defer-alias/defer-alias-continue-holder-write`, `defer-alias-fail-exit-holder-write`: corpus 2/2, and rejected by SG admission alone (defer theory 10/10) | at the parent both are Primitive-only rejections (the theory's SG-alone assertion is what fails there) |
| 2.9 | Run cases: no new false positive | done (approach 2) | whole corpus 2.2; new probes `run/borrow-fix-defer-alias/defer-alias-two-defers-one-site-valid` (two defers at one exit, writer then reader), `defer-alias-fail-exit-read-valid` (read through the alias across a fail exit): 2/2 | approach 1's 5 rejected run cases pass |
| 2.10 | Whole corpus, BorrowMatrixSample, dogfood | done (approach 2) | corpus and matrix 2.2; dogfood `grants -Manifest` (builds `--locked`) PASS for bsum, Rift, Weave | rerun at the head (3.9) |
| 2.11 | Shadow list loses the defer cases | integration-only(shadow run on the combined tree) | | member evidence: 2.7 |
| 2.12 | R33 relocation repaired (expandDefers, reclaim insertion and MirAsync origins composed in `MirTransforms.primitiveWithWork`) | done | PrimitiveOriginTests 2/2 at `ff94879d` | |
| 2.13 | R31 lazy facts: charged or not | done | `MirReclaimPlan.PlannedEventFacts.CheckWork` (moved from BorrowModel at r1, F6) charges every plan walk over a body; `StorageOwnerTypes` is catalog-level (type definitions), uncharged like `relationCatalog` | |
| 2.14 | R23 producer `plannedUses` | done (row 3.13) | | one producer over both plans |
| 2.15 | `fail/borrow-fix-g4a/rr24-copy-view-cannot-outlive-use-owner` second witness | done (R42) | header SEM202 @ 12:5 and @ 14:9 (the header grew by one line; same statements as 11:5 and 13:9 before); corpus 1/1 | see Multi-error first-error changes |

### Diagnostic corrections (VC1-L)

| Case | Before | After | Cause |
| --- | --- | --- | --- |
| `fail/borrow-aliases/write-before-pending-defer` | SEM202 @ 10:7 | SEM202 @ 10:74 | the base located the conflict through Primitive indices shifted by `expandDefers` (deleted `MirRegisterCleanup`), unrelocated; SG names the conflicting write `W(h.S)` (R33) |
| `fail/memory-safety/g10b-ownedarray-set-outer` | SEM329 @ 18:5 | SEM329 @ 13:5 (Primitive, with the repaired relocation) | same class (R40): 18:5 was the shifted index, 13:5 the scratch statement's true conflict origin; header updated; T3.3 must give SG the same 13:5 |
| `fail/borrow-fix-defer-alias/defer-alias-holder-read-while-pending` | SEM202 @ 13:1 (whole-line fallback) | SEM202 @ 13:127 (the true read) | listed by the integration writer (R58): the base had no SemanticGeneric defer fact and located the Primitive conflict at the line's start; SG names the read of the holder while the deferred write is pending |
| five more `defer-alias-*-holder-write` cases, `g10-scratch-helper-owner-escape-store`, `g10b-helper-wrap-store-outer`, matrix `g10b-sf-wrap-store-outer` | see [R59.L rows](#r59l-rows-vc1-l-reproduced-by-the-primitive-only-experiment) | | listed under R59 with their related spans; reproduced by the Primitive-only experiment |

## T3.3 One reclaim-liveness plan

Commits: `c5a4f1ab` (T3.3 checkpoint), `414e6e3f` (R51 headers, `plannedUses`, row 3.7 case). Evidence at `414e6e3f` (code and tests unchanged after it; later commits are this matrix).

| # | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| 3.1 | `MirReclaimPlan.fs` producer, defer-aware liveness (fsproj after MirDeferPlan, ledger) | done | parity 3.5, exactness 3.4, the 9 cases 3.6 | one producer: `borrowedLocals` (moved from MirCleanupVerification, one owner, R29), `retirements`, `scopeEndLiveness`, availability, instruction/end/edge reclaims; `beforeExpansion` plans a body before defer expansion over `MirDeferPlan.expandedValues` (the values Primitive evaluates) with each site's planned executions |
| 3.2 | Solver models each planned reclaim at its own point | done | 3.6; corpus and matrix 3.9 | `MirReclaimPlan.plannedEvents`/`plannedInstructions` (moved from BorrowAccesses at r1, F6) and `BorrowAccesses.withPlannedPoints`: a reclaim before instruction i is a `MirStorageReclaim` point before it; end reclaims follow the unwinding executions before the terminator; branch-edge reclaims sit on their edge (`MirFacts.withPlannedPoints` edge chains). The solver's existing `MirStorageReclaim` handling (MoveAccess, allocation-backing point use) applies unchanged |
| 3.3 | `addReclaims` inserts from the plan; derivation deleted | done | PerfParity 423/423 (t1-*, t2-*, int-*, t3-2, t3-3) | `scopeEndLiveness`, the availability fixpoint, `reclaimsWith`/`droppedAt`, the local `retirements`/`retireArguments` deleted from MirTransforms; cancellation snapshots read the plan's availability |
| 3.3a | Defer expansion's transfer rule has one owner | done | PerfParity 423/423 | `MirDeferPlan.rewriteNode` (rewriteValue's non-closure arms), `rewriteTerminator`, `evaluationKeepsTransfer` moved out of `expandDefers`; `expandDefers` and `expandedValues` both read them. Found by 3.4: 12 generated discharge bodies (`MirEvaluate(MirUnary(_, MirTransfer(true, load l)))`) where expansion drops the transfer and Primitive reclaims `l` at the return |
| 3.4 | R10 plan equality and exactness | done | `PlanEqualityTests`: SG plans = Specialized plans (defer and reclaim) 277/277; Specialized `beforeExpansion` plan = Primitive's inserted reclaims (origins-located) 277/277 | the SG side reads the Instantiated catalog (applied types), as SG verification's effective catalog does |
| 3.5 | Primitive fingerprint parity | done | PerfParity 423/423 | |
| 3.6 | The 9 reclaim/scratch cases rejected by SemanticGeneric alone with header IDs and positions | done | FactPlanTests reclaim theory 9/9 (0/9 at the parent and at f69c0140); `g10b-ownedarray-set-outer` gives 13:5 at SG (R40) | |
| 3.7 | Run case: deferred thunk reads storage otherwise reclaimed | done | `run/memory-safety/defer-reads-scratch-until-exit` corpus 1/1 (exit 42); `PlannedUsesTests` (the scratch List's only reclaims are end reclaims, after the deferred read on the return and on the unwinding fail; the thunk's call reads it before the `MirRunCleanups`); PlanEquality 2/2 on it (`414e6e3f`) | `scratch` is a keyword; the local is `notes` |
| 3.8 | Storage-reclaim and MIR verifier suites | done | one run, 1671/1671 (TRX `.buk/test-results/28d5a51b38e64452a4a9fd72573590ca/`): `Category=PerfParity` (PrimitiveParity 50, DeferPlanParity 122, ReclaimPlanParity 168, MaterializationParity 2, NativeOutputParity 25), FactProducerGate 28, `Slice=architecture`, `Category=MirPlans` (FactPlan 19, PlanEquality 556, PlannedUses 2, PrimitiveOrigin 2), MirVerifierTests 214, MirBorrowTests 53, MirAsyncTests 28, every test whose name says reclaim (RuntimeCancellation 111 and others) | |
| 3.9 | No accepted program rejected: corpus, BorrowMatrixSample, dogfood | done | whole corpus 4751/4751 (TRX `.buk/test-results/778cd2de85ff45079975be3f3fc64384/`; the harness withheld its evidence stamp because this matrix was edited during the run, the compiler and every test input unchanged); BorrowMatrixSample 4/4, no false rejection and no wrong diagnostic (TRX `.buk/test-results/66e3907a6a5241b3810726740d316c96/`); dogfood `grants -Manifest` (builds `--locked`) PASS for bsum, Rift, Weave | at `c5a4f1ab` before R51: corpus 4738/4750 and 12 wrong-diagnostic matrix cases (row 3.12) |
| 3.10 | mirWork at parent and head | done | parent 6,983,797; T3.3 7,165,127 (`.buk/perf/np-t33.json`); head `414e6e3f` 7,165,127 (`.buk/perf/np-g3.json`, 39 sources, 0 violations): +181,330 (+2.6%) | R22: SG, Instantiated and Specialized each plan executions and reclaims (plan walk, expanded values, reclaim plan) while Primitive still verifies in Production on this branch |
| 3.11 | Shadow list loses the reclaim cases | integration-only(shadow run on the combined tree) | | member evidence: 3.6 |
| 3.12 | 12 fail cases gain a SEM202 (statement-temporary reclaim) | done (R51) | headers updated at `414e6e3f`: corpus 12/12 (TRX below in Evidence at head); matrix mirrors `reject SEM354\|SEM202` | see Newly visible witnesses (R51); Primitive-only experiment (g2) gives exactly the SG diagnostics for all 12 |
| 3.13 | R23 producer `plannedUses` | done | `MirReclaimPlan.plannedUses facts : MirFunction -> Map<BlockId * BlockId option, Set<LocalId>> * Map<BlockId * int, Set<LocalId>>`; `PlannedUsesTests` 2/2 (`414e6e3f`): the deferred-read case, and every reclaim of the 18 `run/edge-reclaim` cases is the use its site names (goto and branch edges present) | execution at `RunAt i` and reclaim `Before i` -> pointUses (b, i); unwinding executions and end reclaims at exits -> exitUses (b, None); end reclaims at a goto -> (b, Some target); branch-edge reclaims -> (b, Some yes/no). Reads: the locals each execution's Primitive call form loads (`MirReclaimPlan.valueReads`, moved out of `scopeEndLiveness`), a reclaim's root. Partially applied over `MirReclaimPlan.PlannedEventFacts` (`plannedEventFacts checkWork builtins definitions fixedArrays isCopy movingStores`, catalog facts only, r1 F6), so the integration calls it directly where `MirAsync.semanticPlan` is reached (MirLowering, MirTransforms, MirVerification) |
| 3.14 | R38 matrix-only cases | done (1 PLANS) / routed (2 to AWAIT) | experiment below | `g10b/g10b-sf-wrap-store-outer`: SG alone rejects with SEM329 @ 9:5, the full pipeline's diagnostic. `g2b2/rr15b-generic-iterator-pull`, `g2b2/rr15b-pull-item-kept-across-write`: SG alone accepts; no cleanup or storage owner in Main or Pull (no planned event); the witnesses are on `c` at Main's head and the awaited `Pull(change c)` result: the awaited result relation and suspension (AWAIT, R20/R28); QUESTION sent |

## Failed hypotheses

- T3.2 solver, approach 1 (`ff94879d`): planned executions appended to the roots of their
  site's existing point. Several executions at one `MirRunCleanups` (LIFO of `use` cleanups)
  share one point, so the earlier cleanup's use of a borrow and the later cleanup's move of the
  borrowed owner coincide; Primitive evaluates them at separate points. Rejected accepted
  programs: `run/use-construction/{whole-match-transfer, nested-use-construction,
  explicit-arm-take}`, `run/borrow-fix-g6c/retain-param-returned-under-use`,
  `run/relations/exclusive-after-lock-relock-while-live`; `fail/borrow-fix-g4a/rr24-copy-view-cannot-outlive-use-owner`
  gains a second SEM202 (13:9, the modeled `use` cleanup's move) beside its base SEM202 (11:5).

## Multi-error first-error changes (R18)

| Case | Before | After | Cause |
| --- | --- | --- | --- |
| `fail/borrow-fix-g4a/rr24-copy-view-cannot-outlive-use-owner` | SEM202 (11:5, the scope end) | SEM202 @ 12:5 and SEM202 @ 14:9 (header lines +1) | R42: a two-error program whose first error is unchanged; SG now also reports the true second witness, the `use` cleanup `Close(take self)` moving `owner` at its run site while `escaped` still borrows it. Primitive reports the same pair: a throwaway experiment (env-gated skip of every borrow verification except Primitive's, in `MirBorrow.verifyBoundaryLoansWithReuse`, built, run on the case, reverted before any commit) gave exactly SEM202 @ 11:5 and @ 13:9 from Primitive's relocated verifier; the gate was checked active (`split-source-defer-read` then admitted at SG) |

## R38 routing experiment (row 3.14)

Throwaway env gate in `MirBorrow.verifyBoundaryLoansWithReuse` returning no witness for every phase
except SemanticGeneric, built at `414e6e3f`, `borrow-matrix.ps1 snapshot` over the three cases
with and without the gate (run directories `.buk/plans-r38/{full,sgonly}`, ignored), then reverted
and rebuilt; never committed.

| Case | Full pipeline | SemanticGeneric alone |
| --- | --- | --- |
| `g10b/g10b-sf-wrap-store-outer` | SEM329 @ app/src/main.buk:9:5 | SEM329 @ 9:5 (same) |
| `g2b2/rr15b-generic-iterator-pull` (known false-rejection) | SEM202 @ 30:1, 30:1, 34:17 | accepted |
| `g2b2/rr15b-pull-item-kept-across-write` | SEM202 @ 26:1, 26:1, 30:17, 31:5 | accepted |

## Newly visible witnesses (R51)

Every case keeps its base diagnostics; each gains the SEM202 of the planned storage reclaim of a
statement temporary (or owner) while a view lives, which SemanticGeneric now reports. The new
diagnostic is listed first, so the first reported error changes from the base's to the new
SEM202 (at the base's position except x06, y13, y16). Primitive-only experiment (g2, env-gated
skip of every non-Primitive borrow solve, reverted): exactly the same diagnostics for all twelve.
Positions are those of the file before the header grew; the headers now pin the new SEM202 one
line lower.

| Case (`tests/corpus/fail/`) | Before | After | Matrix mirror |
| --- | --- | --- | --- |
| `memory-safety/g3b1-v01-view-of-computed-arg-kept` | SEM354 @ 11:48 | SEM202 @ 11:48, SEM354 @ 11:48 | `g3b1/v01` |
| `memory-safety/g3b1-v02-view-of-computed-aggregate-kept` | SEM354 @ 11:48 | SEM202 @ 11:48, SEM354 @ 11:48 | `g3b1/v02` |
| `memory-safety/g3b1-v03-view-of-computed-field-kept` | SEM354 @ 11:48 | SEM202 @ 11:48, SEM354 @ 11:48 | `g3b1/v03` |
| `memory-safety/g3b3-x02-view-temp-kept-in-tuple` | SEM354 @ 9:48 | SEM202 @ 9:48, SEM354 @ 9:48 | `g3b3/x02` |
| `memory-safety/g3b3-x03-view-temp-kept-across-iterations` | SEM354 @ 14:19 | SEM202 @ 14:19, SEM354 @ 14:19 | `g3b3/x03` |
| `memory-safety/g3b3-x04-view-temp-field-kept` | SEM354 @ 10:48 | SEM202 @ 10:48, SEM354 @ 10:48 | `g3b3/x04` |
| `memory-safety/g3b3-x05-receiver-view-kept` | SEM354 @ 8:48 | SEM202 @ 8:48, SEM354 @ 8:48 | `g3b3/x05` |
| `memory-safety/g3b3-x06-use-keeps-temp-view` | SEM354 @ 12:62 | SEM202 @ 12:48, SEM354 @ 12:62 | `g3b3/x06` |
| `box-element-access/array-temporary-outlives` | SEM354 @ 9:5 | SEM202 @ 9:5, SEM354 @ 9:5 | `box-element-access/array-temporary-outlives` |
| `box-element-access/temporary-outlives-statement` | SEM354 @ 9:5 | SEM202 @ 9:5, SEM354 @ 9:5 | `box-element-access/temporary-outlives-statement` |
| `memory-safety/g4b-y13-option-is-take-read` | SEM202 @ 22:184 (out of scope), 22:203 (moved) | SEM202 @ 22:1 (moved: a planned end reclaim of a goto block with no source point; function-head fallback, r1 F3), 22:184, 22:203 | none |
| `memory-safety/g4b-y16-option-conditional-store-drop-read` | SEM202 @ 24:209 | SEM202 @ 24:1 (moved: planned end reclaim, function-head fallback, r1 F3), 24:209 | none |

The matrix mirrors `g3b2/st03-view-temp-let-escapes` and `g3b2/st04-view-temp-assign-escapes`
(no corpus twin among the twelve) gained the same SEM202; the twelve mirrors now expect
`reject SEM354|SEM202`. Before positions of the SEM354 cases are those of the unchanged base
diagnostic in the current output; y13/y16 "before" is the header's ID count with the new
diagnostic identified by kind and site.

## Review r1 fixes (ruling R57)

Commit `0d83056f`; evidence at it (the matrix commit after it changes no code or test input).
Review: `F:/Buk-worktrees/perf-verify-001/.buk/reviews/perf-verify-001/plans-r1.md` (blocked, F1-F7).

| # | Finding | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| r1.F1 | Unapplied templates whose only error is a defer or reclaim fact are now rejected (P1) | done (R57 option a, VC1-T) | new fail cases (IDs and positions pinned, corpus 3/3): `fail/borrow-fix-defer-alias/defer-alias-generic-unapplied-holder-write` SEM202 @ 11:85, `fail/memory-safety/g10b-generic-unapplied-ownedarray-set-outer` SEM329 @ 12:5, `fail/memory-safety/split-source-defer-read-generic-unapplied` SEM202 @ 16:5 | decision-log row VC1-T (BA12: templates are checked at the template); no template special case. The base accepted all three (exit 42; reviewer probes p43, p48, p49) |
| r1.F2 | Applied or suspending generic templates: SEM125 at the base, SEM202 now | done (VC1-T) | `fail/borrow-fix-defer-alias/defer-alias-generic-applied-holder-write` SEM202 @ 12:85 (base SEM125 @ 8:85 in the probe, p42); `defer-alias-await-generic-holder-write` SEM202 @ 17:70 (base SEM125 @ 14:70, p51); corpus 2/2 | the error is reported at the template with its true ID |
| r1.F3 | Function-head positions of y13 and y16 are a fallback | done (fallback kept; stub) | one attempt in `BorrowDiagnostics.sourceOrigins` (nearest real point in the site's block, before, else after; every phase): y13/y16 unchanged (their site blocks have no real source point), `g4b-y14-option-in-struct-drop-read` 22:1 -> 22:207 and `g10-stable-owner-union-payload-take` 22:1 -> 22:187 (outside the allowance): not adopted, reverted, never committed | y13/y16 headers say the column-1 position is a fallback; `roadmap/slices/PLANNED-SITE-ORIGIN-001.md` (bug stub: lowering records scope-exit source points). Attribution corrected: these witnesses are planned end reclaims of goto blocks (y13, y16 have no cleanups), or scope-exit `MirRunCleanups` sites in the reviewer's defer probes, not branch-edge chains |
| r1.F4 | Edge-chain placement and defer-plan problems untested | done | `PlannedPointsTests` 2/2 (`withPlannedPoints` on a lowered graph: chain order, entry retargeting, the yes edge into the target's chain, yes/no ordinals via `branchEdgeOrdinal`, locations, base graph unchanged); `DeferPlanTests` 9/9 (LIFO order and `Order`, MIR049 not exact LIFO, MIR049 run exceeds stack (exact text), MIR049 return bypass, MIR049 stack mismatch at a loop back edge, MIR052 invalid disarm, MIR019 no passing form, back-edge run, fail and panic unwinding); `PlannedUsesTests` 3/3 (`plannedInstructions`: every execution, before/end reclaim and branch-edge reclaim at its site and ordinal, with an independent yes=0/no=1 table; the edge-reclaim cases contain goto and branch edge reclaims) | mutation 1 (yes/no swap) now fails PlannedPoints, PlannedUses (both independent of the shared ordinal) through the one owner `branchEdgeOrdinal`; mutation 2 (edge chains dropped) fails the plannedInstructions test unless the one call in `BorrowAccesses.withPlannedPoints` drops its argument (no solver case can observe a branch-edge reclaim alone: reviewer's limitation, p79-p81). Positions pinned: `defer-alias-continue-holder-write` 11:152, `defer-alias-fail-exit-holder-write` 12:79. New corpus: `defer-alias-panic-exit-holder-write` SEM202 @ 12:80, run `defer-alias-panic-exit-read-valid` (42), `defer-alias-break-holder-write` SEM202 @ 17:51, `fail/borrow-fix-g4a/use-break-view-cannot-outlive-owner` SEM202 @ 9:175, `defer-then-use-view-cannot-outlive-owner` SEM202 @ 9:164, `two-uses-one-site-view-cannot-outlive-owner` SEM202 @ 10:90 and 10:123 |
| r1.F5 | NR1 reflective formatting | done | `MirDeferPlan.runCleanups`: requested and active counts; DeferPlanTests asserts the exact text | |
| r1.F6 | Joint producer placement, phase stand-in, two Borrowed builders | done | `MirReclaimPlan.PlannedEventFacts`, `plannedEventFacts`, `plannedEvents`, `plannedInstructions`, `plannedUses` (BorrowAccesses and BorrowModel read them); `reclaimBorrowed` is the one builder (MirTransforms' reclaim insertion and the solve), with `reclaimPhase = Primitive` named and documented | MirReclaimPlan compiles after MirAsync (it needs `containsAwait`), so the integration calls `plannedUses` from MirAsync's callers, not from inside MirAsync |
| r1.F7 | Quadratic edge-exit scan | done | `edgeExitsFrom` (edge chains grouped by source point) in `MirFacts.withPlannedPoints`; PerfParity and the corpus unchanged | MirFlowVerification's await detector is INT's (R57) |

### Evidence at `0d83056f`

- Whole corpus 4762/4762 (TRX `.buk/test-results/2e3c9c5344624fbb8ae2da20fe8e2df3/`, evidence issued).
- BorrowMatrixSample 4/4 (`.buk/test-results/14d3b4ab528f43218022e223f5e7b35b/`).
- One run 1735/1735 (`.buk/test-results/0ba24a16b4274438b54b567caac9213f/`): PerfParity, FactProducerGate 28,
  `Slice=architecture`, `Category=MirPlans` (FactPlan 19, PlanEquality 556, PlannedUses 3, PlannedPoints 2,
  DeferPlan 9, PrimitiveOrigin 2), MirVerifier, MirBorrow, MirAsync, BorrowDiagnostic, every reclaim-named test.
- Dogfood `grants -Manifest` PASS for bsum, Rift, Weave.
- mirWork 7,165,127 (`.buk/perf/np-r1.json`): unchanged from T3.3; +181,330 (+2.6%) at parent (R22).

### VC1-T cases (for the sprint report)

| Case | Base | Now |
| --- | --- | --- |
| reviewer p43 / `defer-alias-generic-unapplied-holder-write` | accepted (42) | SEM202 at the template |
| reviewer p48 / `g10b-generic-unapplied-ownedarray-set-outer` | accepted (42) | SEM329 at the template |
| reviewer p49 / `split-source-defer-read-generic-unapplied` | accepted (42) | SEM202 at the template |
| reviewer p42 / `defer-alias-generic-applied-holder-write` | SEM125 @ 8:85 (probe lines) | SEM202 @ 8:85 (probe lines) |
| reviewer p51 / `defer-alias-await-generic-holder-write` | SEM125 @ 14:70 (probe lines) | SEM202 @ 14:70 (probe lines) |

## Ruling R58: the used-later witness

Commit `d632308b`. Found by the integration writer on this branch alone at `8e6ab3e3`:
`fail/borrow-fix-g10b2/g10b2-temp-direct-escapes` kept SEM329 @ 15:5, but its related span
"'outer' is used later here" moved from 20:5 (`return i32.Truncate(Head(outer.AsSpan()))`) to 19:13
(`Clobber()`): the planned reclaim point before that statement won the nearest-use search.

Rule (code comment at `RelationInput.SyntheticPoints` and `Relations.nearestUseAmong`): a planned
point (an execution or reclaim of `MirFacts.withPlannedPoints`, `MirFacts.isPlannedPoint`) may be a
conflict, but a conflict's "used later" witness is the nearest use of the loan at a point outside
the synthetic set; a planned use is the witness only when no other use is reachable. `BorrowSolve`
passes the planned points of the solve's graph; every other solve passes none (unchanged search).
The edit is in `Relations.fs` and `BorrowSolve.fs` (outside PLANS' region, made under R58's "fix at
the owner").

| # | Obligation | Disposition | Evidence |
| --- | --- | --- | --- |
| R58.1 | g10b2-temp-direct-escapes used-later span at the read | done | `WitnessUseTests` pins SEM329 with "'outer' is used later here" at 20:5 (fails at `8e6ab3e3`: 19:13, reproduced by the integration writer) |
| R58.2 | Siblings | done | `WitnessUseTests` theory: every used-later span of `g10b2-temp-{aggregate,case,tuple,let-result}-escapes` is on a line naming the borrower (4/4); `temp-change-param-escapes` has no used-later span (the borrower is a Change parameter) |
| R58.3 | Every R33/R40/R42/R51/R57 case keeps its diagnostics | done | whole corpus 4762/4762 (TRX `.buk/test-results/7d5262d2decb46beb79f77e25dc74cdf/`), headers unchanged |
| R58.4 | Suites | done | BorrowMatrixSample 4/4 (`ff53aa8d22d848f2a182e92f4a20264c`); 1683/1683 (`b4b64b6f69c4411aa5772b5a55d5f0be`): PerfParity (PrimitiveParity 50, t3-2 122, t3-3 168), FactProducerGate 28, `Slice=architecture`, MirPlans (FactPlan 19, PlanEquality 556, PlannedUses 3, PlannedPoints 2, DeferPlan 9, PrimitiveOrigin 2, WitnessUse 5), BorrowDiagnostic 52, BorrowRelation 129, MirBorrow, MirVerifier |

## Ruling R59: the full-diagnostics comparison

Commits `b1b5c2ab` and `081aa263`. Tool: the integration writer's dump patch, `run-dump.ps1` and
`compare.py` (copied to the ignored `.buk/diag/`). The patch was applied uncommitted only in the
throwaway detached worktrees `perf-s3-plans-exp` (`efbff990`) and `perf-s3-plans-exp-head`
(head), both removed. The matrix sample in both was seeded with `efbff990c37033f0ba6f9016fc43d94a6670b77a`.

Rule (U1, U2; code comment at `BorrowAccesses.relocatePlanned`): a planned execution never
replaces the user statement's access. A conflict at a planned point (`MirFacts.withPlannedPoints`)
is dropped from the witnesses when the statement at its site (a real point) conflicts on the same
borrowed place (`Source.Root`); the user's access is then the one reported there. A scope's end is
no statement access, so a planned reclaim before a scope end stays its own witness (R51). The
first commit (`b1b5c2ab`) also counted scope ends and so dropped R51's ten SEM202 witnesses next to
SEM354. The comparison's own corpus run caught it (10 failed); `081aa263` restores them.

| # | Obligation | Disposition | Evidence |
| --- | --- | --- | --- |
| R59.B | the 7 g10b2/g10b2b SEM329 used-later cases (corpus and matrix) | done | not in the comparison `efbff990` vs `081aa263`: corpus g10b2-temp-{direct,aggregate,case,tuple,let-result}-escapes and g10b2b-param-allocator-{forwarded,read-after}-escapes and their 7 matrix mirrors keep the base's related spans exactly (R58's rule, `d632308b`) |
| R59.U1 | "is changed here" → "is moved here" (11 cases) | done | rule above. `WitnessUseTests` pins message and note for n33-var-holder-is-overwrite-live, field-alias-holder-replaced-live and g4b2b1-intoiter-reassign-then-read. All 3 rows fail without the fix ("'h' is moved here …"). None of the 11 cases (7 corpus, 4 matrix: yq1, yq3, yw03, yx03) is in the comparison |
| R59.U2 | related "'s' also borrows 'h' here" (3 cases + mirrors) | done (fixed, not R42-class) | the planned move at the overwrite was a second conflict in the same report group (`MirSourceDiagnostics.conflictDiagnosticsWith` `otherBorrows`). The same rule removes it, so no experiment classification was needed. `WitnessUseTests` asserts no " also borrows " span for g4b-z8, g4b-z9 and g4b2b5-ba10-alias-span-outlives-alias-holder-write (all 3 fail without the fix). None is in the comparison |
| R59.L | unlisted VC1-L rows | done (listed below) | Primitive-only experiment (uncommitted env gate `BUK_PLANS_EXP=prim` in `MirBorrow.verifyBoundaryLoansWithReuse`: phases before Primitive report nothing, R33's relocation repair in the tree) at `081aa263`. All 9 corpus cases (6 defer-alias, g10-scratch-helper-owner-escape-store, g10b-helper-wrap-store-outer, g10b-ownedarray-set-outer) and write-before-pending-defer render exactly as SemanticGeneric at head: ID, primary, message, related spans and notes. The same holds for the matrix mirrors, including g10b-sf-wrap-store-outer. The 3 defer-alias cases that differ under the gate are the VC1-T template cases (expected: their facts exist only at the template) |
| R59.C | comparison `efbff990` vs `081aa263`: only listed classes remain | done | corpus 4718 in both, 23 changed, 16 only at head (new PLANS cases); matrix 3005 in both, 26 changed. Every change belongs to R33 (write-before-pending-defer), R40 (g10b-ownedarray-set-outer), R42 (rr24), R51 (10 corpus / 12 matrix SEM202 next to SEM354), R57 F3 (y13, y16 whole-line SEM202), R58A (defer-alias-holder-read-while-pending) or R59.L (below). Outcomes unchanged: no accepted case rejected, no rejected case accepted. Both dumps' runs passed in full: base corpus 4746/4746 and sample 4/4; head corpus 4762/4762 and sample 4/4 |

### R59.L rows (VC1-L, reproduced by the Primitive-only experiment)

| Case (corpus; matrix mirror) | Before (`efbff990`) | After |
| --- | --- | --- |
| `defer-alias-early-return-holder-write`; `defer-alias/early-return-holder-write` | SEM202 @ 13:1 (whole line); 11:1 | SEM202 @ 13:71 (the holder write); 11:71. Related spans unchanged: "'t' is used later here" 13:101, "'h' is declared here" 13:8, "'t' is declared here" 13:42 |
| `defer-alias-loop-body-holder-write`; mirror | 13:1; 11:1 | 13:141; 11:141. Related spans unchanged (used later 13:141, 'h' 13:27, 't' 13:112) |
| `defer-alias-nested-scope-holder-write`; mirror | 13:1; 11:1 | 13:113; 11:113. Related spans unchanged (13:113, 13:27, 13:82) |
| `defer-alias-read-after-holder-write`; mirror | 13:1; 11:1 | 13:126; 11:126. Related spans unchanged (13:126, 13:27, 13:99) |
| `defer-alias-write-after-holder-write`; mirror | 13:1; 11:1 | 13:111; 11:111. Related spans unchanged (13:111, 13:27, 13:82) |
| `g10-scratch-helper-owner-escape-store`; `g10/…` | SEM329 @ 18:5; related "'temp' is borrowed here" 13:5-17:6, "'outside' is used later here" 18:5, "'outside' is declared here" 12:5 | SEM329 @ 13:5-17:6 (the scratch block); related "'temp' is borrowed here" 16:9-16:26 (the inner storing statement), "'outside' is used later here" 18:5, new "'temp' is declared here" 13:5-17:6, "'outside' is declared here" 12:5. Matrix: 17:5 → 12:5, same spans one line up |
| `g10b-helper-wrap-store-outer`; `g10b/…` | SEM329 @ 16:5; related borrowed 11:5-15:6, used later 16:5, 'outside' declared 10:5 | SEM329 @ 11:5-15:6; related borrowed 14:9-14:37, used later 16:5, new 'temp' declared 11:5-15:6, 'outside' declared 10:5. Matrix: 14:5 → 9:5 |
| matrix `g10b/g10b-sf-wrap-store-outer` | SEM329 @ 14:5; related borrowed 9:5-13:6, used later 14:5, 'outside' declared 8:5 | SEM329 @ 9:5-13:6; related borrowed 12:9-12:37, used later 14:5, new 'temp' declared 9:5-13:6, 'outside' declared 8:5 |

Cause (all rows): the base located these conflicts through Primitive's rendering. The defer-alias rows
used the whole-line fallback of that rendering (R58A's class). The scratch
rows used Primitive's shifted reclaim index (R40's class). SemanticGeneric now names the true access:
the holder write, or the scratch block whose storage the inner statement lends. The Primitive-only
experiment with R33's relocation repair renders every row exactly so.

### Evidence at `081aa263`

- Whole corpus 4762/4762 (TRX `.buk/test-results/c0d1996f28e041cc995e4a13b815b5aa/`).
- BorrowMatrixSample 4/4 (`ed292c7167124986a30c49b9a1b1e14f`; sample seeded by the merge base `efbff990`).
- 1213/1213 (`0d3b61d83f6c45698e46b8b32028762b`; `Category=MirPlans|BorrowDiagnostic|PerfParity|FactProducerGate`,
  `Slice=architecture`, `WitnessUseTests`):
  - PerfParity: PrimitiveParity 50, DeferPlanParity (t3-2) 122, ReclaimPlanParity (t3-3) 168.
  - MirPlans: FactPlan 19, PlanEquality 556, PlannedUses 3, PlannedPoints 2, DeferPlan 9,
    PrimitiveOrigin 2, WitnessUse 11.
- 551/551 (`f4bdb47ef63c41119501034cfb5cf045`): FactProducerGate 28, BorrowDiagnostic 52,
  BorrowRelation 129, BorrowRelationNative 75, MirBorrow 53, MirVerifier 214.
- `borrow-matrix.ps1 run` over every directory with a listed case (aliases, box-element-access, cleanup,
  defer-alias, g10, g10b, g10b2, g10b2b, g3b1, g3b2, g3b3, g4a, g4b2b1, g4b2b5, g4b): 645 cases, ok 644,
  known-failure 1 (`g10b2-overwritten-in-block-valid`, SEM351, marked in its header since G10B2B); run
  `.buk/plans-r59/run/report.md`.
- mirWork 7,165,127 (`.buk/perf/np-081aa263.json`): unchanged from `0d83056f` (parent 6,983,797, +2.6%, R22).
  The rule runs only on a rejected body's witnesses and is uncharged.
- Dogfood: `grants -Manifest` PASS for bsum, Rift and Weave.
- No `bukc-host` process is left running (checked after every run).
