# PERF-VERIFY-001 member AWAIT: completion matrix

Member AWAIT of the Sprint 3 integration wave: T3.4 (await facts and generic
coverage at SemanticGeneric). Branch `slice/perf-verify-001-await`, base
`efbff990`. Packet: `F:/Buk/.buk/orchestration/2026-10-10/perf-s3/packets/await.md`;
binding scope: spec T3.4 as amended by plan §10.4 and rulings R9, R10, R16, R18.

Dispositions: `open`, `implemented-unverified`, `done`, `measured-short`,
`killed`, `skipped-ruling`, `dependency(<member>)`, `integration-only(<what>)`,
`out-of-scope(<reason>, <owner>)`.

Time numbers are indicative (ruling R1): seven writers share the machine; A/B
interleaved, N >= 5, medians and ranges. mirWork is exact.

## Tasks and obligations

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| T3.4a | The SemanticGeneric solver forms the loans of an awaited call's result that the Primitive form forms | done | g3: R20 theory 150/150 corpus+matrix rows and the routed matrix theory 3/3 in the final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after). `2035c110`: `MirAsync.awaitStripped` (one shared function; same reference without an await) used by `prepareSpecialization` (Direct), `MirAsync.primitive` and `MirBorrow.deriveBoundaryLoans` (R20, R28); no stored relation on `MirAwait`. The 3 await cases are rejected by SemanticGeneric alone: `AwaitFactTests` theory 4/4 (TRX `66eace94`). rr15d (matrix g2b2, shadow list: Specialized-only SEM202) is now rejected by SemanticGeneric itself with SEM202 @ 26:5, the parent's ID and position (probe, g2) | R20 evidence test: see T3.4-r20 |
| T3.4-r28 | R28: MirAwait arms the solver can no longer reach | done | g3: no internal failure (`MirAsync.unstrippedAwait`) in the final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after); corpus 4,720/4,720, matrix sample 4/4 shards. g2: the 11 arms in my regions (BorrowIssue 4: `standingPlace`, `viewed`, `heldTokenComponents`, `find`; BorrowAccesses 7) each name `MirAwait` in its own arm calling one invariant `MirAsync.unstrippedAwait` (an internal failure: the solver reads `awaitStripped` bodies only, its one entry `deriveBoundaryLoans`). Kept live, not dead: `BorrowForms.call`/`passing`/`movedLocal` and `BorrowAffine`/`BorrowRecovery` arms are reached by `MirRelationInference` on unstripped bodies (R28 accepted the split) | Corpus/matrix rerun pending at the g2 tree |
| T3.4-r20 | R20/R41: SG loans of every await equal Primitive's after the strip, corpus + matrix | done | g3 (`090f8015`): a site whose awaited interface invoke instantiation devirtualized (SG source terminator an interface invoke, Instantiated a direct one) asserts its function is in instantiation's rewritten set (R52) instead of loan equality; every other site asserts equality. All rows pass (TRX `629c389e`). g2: `MirBorrow.collectBoundaryLoans` (the loan-collection prefix of `deriveBoundaryLoans`, same statements and order) and `MirBorrow.boundaryFunctions` (the per-function program loop `boundaryConflicts` uses) (R41). `AwaitFactTests` theory over every corpus case (99) and borrow-matrix file (42) that awaits: loans issued at each read of an awaited success value and the point after it, SG (stripped, R45 facts) vs the raw Primitive chain. 155/159 rows; 3 differing cases share one cause unrelated to the strip: instantiation's `resolveInterfaceCalls` devirtualizes an interface invoke inside a materialized application (`g10b-collect-shared-claim` corpus + matrix: SG slot contract issues no loan, Primitive's concrete `Next` a BackingLoan on the iterator; matrix `rr15d`: SG slot contract issues Shared+Backing, Primitive none) | The 3 devirtualized rows (g10b corpus+matrix, rr15d) are covered by the narrowed Instantiated verifier (R52); CONFREF1 proposed |
| T3.4b | `MirFunction.AwaitPlan` set at lowering; `Frame` deleted; every reader moves; suspension demands at SemanticGeneric | done (g4: R21 fallback, R63 F1/F2) | g4: see rows R63-F1 and R63-F2: R21's KILL fired in the early review (a Selectable application that specializes Direct was rejected, probe s1), so a Selectable function plans no awaits before specialization and specialization reports the ones it resolves Suspending; the stored plan and the frame check share one type-facts function. Superseded g3 claim: R21 measured: Selectable-as-Suspending at SG rejects no accepted program: corpus 4,720/4,720 and matrix 4/4 in the final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after); Std (`grants`, `numeric-policy -Strict`) and the dogfood builds (`grants -Manifest` bsum, Rift, Weave: PASS) at the head compiler. `2035c110`: `MirFramePlan`/`Frame` deleted; `AwaitPlan: MirAwaitPoint list` planned by `MirAsync.plan` at lowering (`withSemanticPlans`), for SG-materialized applications (`MirVerification`), after instantiation, re-planned at Specialized/Primitive; `frameValid` checks `semanticPlan` before specialization; readers moved (BorrowAccesses, MirAsync, MirFacts, RuntimePlan, LlvmFunctions, tests). Selectable planned as Suspending (R21, superseded by R63); templates take no demands (R35) | R23 wiring: integration-only(INT with PLANS plannedUses) |
| T3.4c | Instantiation materializes only SG-verified applications, one shared reachability | done | `27fa25ba`: `MirMaterialization.reachabilityRoots` (the roots SemanticGeneric used: targets of functions and templates, concrete applications, entry point and failure reporter/cleanup, C exports, conformance bindings, interface methods, imported take-failure dispositions) and `reachabilityTargets`; `MirVerification` (SemanticGeneric) and `MirTransforms.instantiateWithWork` both materialize `ReachableApplications` over them (one function, no copy). Roots are lazy (`ReachableApplications` reads them only when the body has an eligible application). Price first (uncommitted instrumentation, never committed): (1) applications instantiation materialized with `AllApplications` but not reached, and applications not among SemanticGeneric's reached set (same roots over the SG body): corpus theory 3,739 instantiations / 2,292 applications, Std (numeric-policy) 40 / 0, 50k + bsum + rift + weave (`scale`) 95 / 1,611: zero and zero. (2) After adoption, Reachable vs All materialization outputs compared structurally (functions, interned type applications, structural types, context fingerprint): corpus 3,741/3,741 and scale 95/95 identical. mirWork 6,983,797 -> 6,926,036 (-57,761, lazy roots: Std bodies without applications no longer compute them) | KILL not triggered: emitted applications unchanged (T3.4-kill2) |
| T3.4d | Explain the Instantiated-only case and move its fact | done-diagnosis; fact stays at Instantiated (R52) | Diagnosis (g2, uncommitted instrumentation): SG verified the materialized application `Serve[C]` with a body identical to the Instantiated one and accepted. The Instantiated body has `FunctionApplications = []` (instantiation consumes them), so `BorrowModel.boundaryLoanProgram`'s `perFunction` maps no template pattern/declared local onto the application; `child` and the spawn result become single-store argument temporaries (`MirBorrow.argumentTemporaries`), and `BorrowArguments.transientFacts` follows `child` -> case payload -> `MirScopeSpawn` closure -> its `change value` capture: fact {value, Exclusive, Transient, argument 1} -> MIR066 SEM125. With the template's facts the program is accepted (Spawn runs the work to completion; `Child[i32,i32]` cannot hold the closure). Failed hypotheses: H-a argument windows (erasing them at SG kept it accepted), H-b devirtualization, H-c unreached application (it is reached and verified at SG). R45's interim (SG applications without the mapping) was implemented and KILLED by its own corpus/matrix run: 4751/4752, `fail/memory-safety/generic-let-holder-token.buk` (SEM202) became accepted, because its rejection is SG-only and needs the mapping (MIR067 via `BorrowTokenReach.firstSharedWrite` reads the application's declared/pattern locals); TRX `ca203040a23a46d597aa672f2ff0c3f4`. Reverted (never committed). Mapped and unmapped facts are unordered: today's acceptance needs both verdicts. R52: Production keeps the Instantiated verifier for the functions whose instantiated form or facts differ (T3.4-r52). APPFACTS1 stays proposed (decision log) | |
| T3.4-shadow | POLICY's shadow list (R16, R38): my rows | done / dependency | g3 (R38 follow-up, coordinator routing): matrix g2b2 `rr15b-generic-iterator-pull` (SEM202 @30:1, 30:1, 34:17) and `rr15b-pull-item-kept-across-write` (SEM202 @26:1, 26:1, 30:17, 31:5) are rejected by SemanticGeneric alone with exactly the parent's diagnostics, equal to the build's (`AwaitFactTests` routed matrix theory 3/3, with rr15d SEM202 @26:5); mechanism: the R20/R28 strip. 3 await cases: SG (T3.4a). runtime-spawn + matrix mirror: R45. rr15d: SG via the R20 strip. ThreadCrossingTests `lock guard bound with use across await names the binding`: `held` is read only by its use-cleanup after the await, which SG liveness does not see (`MirRunCleanups` evaluates nothing): exactly R23's `exitUses (b, None)` -> `dependency(PLANS plannedUses, INT wiring)`, no AWAIT change. The six Specialized SEM349 cases stay with the async planner (R38) | |
| T3.4-inv1 | The 3 await cases keep SEM202 @ 23:5, 26:5, 25:5, produced at SemanticGeneric | done | `AwaitFactTests` theory (SG-only diagnostics equal headers); whole corpus run below | |
| T3.4-inv2 | `runtime-spawn-direct-change-parent-write` keeps SEM125 @ 22:34 | done (fact stays at Instantiated, R52) | Corpus header holds in the final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after). Parent and head: SEM125 @ 22:34 (scratch `bukc build`) | Produced at Instantiated still (T3.4d) |
| T3.4-inv3 | SEM349 and MIR052 keep IDs and positions | done (one R18 case) | `generic-guard-across-await`: before SEM349 @20:5 + @27:5 (specialization's crossing list), after SEM349 @27:5 only (SG rejects caller `Use` first). Accepted under R18/R35; header updated, line numbering kept; g4 (R63 F4): the g3 claim that no source split exists was wrong; the split is corpus `fail/diagnostics/generic-guard-across-await-instance` (SEM349 @ 26:5 at parent and head, rejected by SemanticGeneric alone: `AwaitFactTests` R16 theory), which replaces the synthetic caller-removal test | Other `*-across-await`, closure-environment, callable-env-drop cases unchanged (corpus run) |
| T3.4-inv4 | No accepted program rejected; no rejected program accepted | done | g3: final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after): corpus 4,720/4,720 and `BorrowMatrixSample` 4/4 shards (headers unchanged since g1's R35 update); dogfood bsum, Rift, Weave build (`grants -Manifest`, PASS); Std builds (grants, numeric-policy). Corpus + `BorrowMatrixSample` at `2035c110` (pre-commit tree): 4749/4750, only `generic-guard-across-await` (R35), TRX `b6e68d04`. First attempt (template demands) rejected 3 run cases (`await-checked-operand-span-snapshot`, `g3b3-a10-await-in-statement`, `await-checked-result-frame-value`: SEM349 on unused `SumLater[C]`); fixed by R35 (2) | Dogfood builds and Std (R21) open |
| T3.4-inv5 | Objects, executables, `.bki` unchanged | done | `NativeOutputParity` 25/25 (t1-10b, t1-11: objects, executables, optimized IR) and `InterfaceRequest` 4/4 (`.bki`) at `271bc0d0` (TRX `629c389e`; `ad99b0df` also holds a failing earlier `AwaitCapsuleTests` row, so `629c389e` is the citation, R63 F7). | `NativeOutputParity`, `InterfaceRequest` |
| T3.4-kill1 | KILL: accepted program rejected / single-error change | not triggered | See inv4 | |
| T3.4-kill2 | KILL (c): emitted applications change | not triggered | Instantiated bodies identical under Reachable and All on corpus, Std, 50k and dogfood (T3.4c); `NativeOutputParity` 25/25 and `InterfaceRequest` 4/4 at `271bc0d0` (TRX `ad99b0df`) | |
| T3.4-t1 | The 4 corpus cases | done (4) | final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after). Corpus run above | |
| T3.4-t2 | SG-only acceptance test (R16) | done (3 + R35 pair); runtime-spawn stays at Instantiated (R52) | `AwaitFactTests` 8/8 rows, TRX `66eace94` | runtime-spawn case waits for (d) |
| T3.4-t3 | Async suites | done | g3: `MirAsyncTests` 28, `AsyncExecutionTests` 31, `RuntimeCancellationTests` 177, `ThreadCrossingTests` 15 (lock-guard row as before, dependency PLANS/INT), all passed in the final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after). `MirAsyncTests`, `AsyncExecutionTests` (migrated to AwaitPlan): TRX `66eace94` 68/68 with AwaitFacts; `RuntimeCancellationTests` in the earlier focused run 343/344 (only the R35 case) | |
| T3.4-t4 | Generic await through a capsule | done | `271bc0d0` `AwaitCapsuleTests`: library `aw-later` exports generic `Later[C]`/`SumLater[C]` that await `Runtime.Yield`; the consumer instantiating `Later` runs 42 on the source path and source-free (sources deleted, bundles only); a consumer applying `SumLater` with a Span across the await is rejected SEM349 source-free (`ConsumerDiagnostics`) and on the source path. 1/1 (log `.buk/perf/capsule-g3.log`) | R35 (2): the consumer's own applications carry the template's demands |
| T3.4-t5 | Probes: forged plan; template pair; planned uses | done | `AwaitFactTests`: forged plan (dropped plan, dropped live local, moved point) rejected; template pair (corpus `run`/`fail memory-safety/await-*-generic-span-template`, SEM349 @10:60); R23 contract (after/before/exit/edge) | `await-applied-generic-span-template` is a new case (no parent expectation); its parent outcome was not captured |
| T3.4-fp1 | FP1 structural comparison | done; moved goldens integration-only(FP1) | g4 (R63 F6): from Specialized on the comparison keeps each function's await points (head `AwaitPlan`, parent `Frame.AwaitPoints`, no frame = no points) instead of dropping the field, so plan content is compared at t1-4 and t1-6; SemanticGeneric/Instantiated rows still drop it (the decided change). Re-captured at `efbff990` in the throwaway worktree `perf-s3-await-exp` (removed) with the same `AwaitShape` code: 120 rows, the 100 t1-4/t1-6 rows changed hash, t1-5 unchanged; `AwaitShapeParityTests` 1/1 at `8f21a4a3` (TRX `f4edd1f6`): head plan content equals the parent's frame points at every Specialized and Primitive golden. g3 `271bc0d0`: `AwaitShape` (test-only) hashes a sealed body (authority, body without functions/templates, each function's record fields except `AwaitPlan`/`Frame` by reflection, templates likewise), so one code runs at both commits. Captured at `efbff990` in the throwaway worktree `perf-s3-await-exp` (removed): `tests/fixtures/perf-parity/t3-4.json`, 120 rows (t1-4 Primitive 50, t1-6 Specialized 50, t1-5 SemanticGeneric+Instantiated 20). `AwaitShapeParityTests` at head: equal, 1/1 (TRX `ad99b0df`). Moved raw goldens at head, `integration-only(FP1)`: t1-4 50/50, t1-6 50/50, t1-5 (its one fact fails at the first row, keep-copy/generic); unchanged: `NativeOutputParity` (t1-10b, t1-11) 25/25, `InterfaceRequest` 4/4 (objects, executables, `.bki`) | The integration writer re-captures t1-4/t1-5/t1-6 once (R9) |
| T3.4-r52 | R52/R53: instantiation reports the functions whose instantiated form or facts differ from SG; a MirVerification entry verifies that subset with the Instantiated rules; price first | done (member half); wiring integration-only(INT at MirAdmission, R52) | `090f8015`: `MirTransforms.instantiateWithWork : ... -> Result<UncheckedMir * Set<FunctionId>, string>`; the set = FunctionIds of the Instantiated body whose record is not reference-equal to the SG input function of that id (applications are new ids), observed before `withSemanticPlans` (AwaitPlan re-planning excluded); identity only inside the call. Steps keep identity for untouched functions: window erasure (already), interning and materialization (keep `generic.Functions`), `resolveInterfaceCalls` keeps a record its rewriter left equal (structural `=`, no charge), `prunePanicExits` keeps a function whose edges and blocks are unchanged. `MirAdmission.instantiateWithWork` takes `fst` (R53, one line). `MirVerification.verifyScopedWithStructures (scope: Set<FunctionId> option)` is the core; `verifyUncheckedWithStructures = verifyScopedWithStructures None`; the scope filters only the per-function `verifyFunction` loop. Tests: `InstantiationScopeTests` theory (every function structurally different from its SG record modulo AwaitPlan, and every application, is in the set): corpus-wide 4,725/4,725 at `090f8015` (TRX `1320a72f`); g4 (R63 F3): reduced to a pinned 114-case sample (every second single-file corpus case declaring a generic function that awaits or conforms), 114/114 at `8f21a4a3` (TRX `f4edd1f6`); evidence, not proof: R52 asks for MIR or facts, the theory checks MIR records only; the facts-level evidence is INT's scoped-versus-unscoped Instantiated verdict comparison over the corpus and the matrix sample; applications reported, `Plain`/conformance method `Size` not reported; scoped Instantiated verification rejects a forged plan in scope, accepts it outside (not visited), unscoped rejects. Price (g2): 50k set 5,104/16,443 functions (31%), Std 34/921 | |
| T3.4-mw | mirWork parent/head | done | `numeric-policy -Strict`: parent `efbff990` 6,983,797; `2035c110` 6,983,797; R52 `090f8015` adds no charge (no checkWork added); (c) tree (= head compiler `271bc0d0`) 6,926,036 (`.buk/perf/np-await-c.json`, distinctMirWork 1,207,921): delta -57,761 (-0.83%), owner: lazy reachability roots at SemanticGeneric | |
| READY-ev | Evidence set and `check` | done (g4: see R63-ev) | g3: final run at `271bc0d0` (TRX `629c389e`, 10,451 rows: 10,349 passed; the 102 failures are the 101 FP1 golden rows t1-4/t1-5/t1-6 and the FactProducerGate rename fixed in `1b9f31fe`, 28/28 after); `check`: see the READY event. | |


## R63 fix pass (g4, early review r1 blocked)

Review: `await-r1.md` (two P1 KILLs). Fix commit `8f21a4a3`. The reviewer's probes
(`rev-s3-await-1`) ran with private caches and `BUK_HOST=0` against the head build and an
`efbff990` build.

| Row | Obligation | Disposition | Evidence | Notes |
| --- | --- | --- | --- | --- |
| R63-F1 | R21's KILL fired (s1: Selectable `Sum[Fixed]` resolves Direct, rejected SEM349 at SG): apply the fallback | done; Specialized scope wiring integration-only(INT at `MirAdmission.specializeWithWork`, POLICY's seam) | `MirAsync.semanticPlan` plans only Suspending bodies (Selectable and Direct plan none before specialization), so SG takes no suspension demands for a Selectable function. `MirTransforms.prepareSpecializationWithWork : ... -> Result<(UncheckedMir * conflicts) * Set<FunctionId>, string>`: the set = functions Selectable in the Instantiated input and Suspending in the output (`resolvedSuspending`); `MirAdmission` takes `fst` (one line). Corpus: `run/memory-safety/await-selectable-direct-span-parameter` (s1) and `-direct-guard` (a Direct instance holding a lock guard across the erased await) exit 42 at parent and head; `fail/memory-safety/await-selectable-suspending-span` SEM349 @ 16:5 and `-suspending-guard` SEM349 @ 18:5 at parent and head. `AwaitFactTests`: the Direct twins are admitted by SG alone with an empty resolved set and no planner conflict; the Suspending twins are admitted by SG alone with `func Sum` in the resolved set (TRX `f4edd1f6`). Which mechanism rejects the Suspending twins (temporary probe, reverted): the guard twin by the async planner's crossing conflict (kept in Production, R38); the Span twin by the Specialized verifier only, so INT's scoped Specialized verification over this set is required for it under verify-once | The coordinator's "NoSuspend-guard twin that must stay rejected": a Direct instance holding the guard is accepted at the parent (the await is erased), so it is pinned as a run case; the guard twin that must stay rejected is the Suspending one |
| R63-F2 | Plan producer and `frameValid` use different type facts (s2, s2c, s2d: MIR051 ICE) | done; §10.4 text unchanged (the plan is still set at lowering) | One type-facts function `MirMaterialization.semanticClosureTypes body materialized` (the body's definitions plus its materialized type applications', as SemanticGeneric verification materializes them), read by the lowering-time plan (`semanticClosureTypesOf`, which materializes the lowered body's type applications, forced lazily only when a Suspending body awaits), by SG application planning (`MirVerification`) and by the SG frame check (`typeFacts.ClosureEnvironments` at SemanticGeneric). Instantiated reads its body's own definitions on both sides. Corpus run cases exit 42 at parent and head (exit 5 at `8d6c5842`): `await-closure-holder-application` (s2d), `await-closure-holder-in-generic` (s2c), `await-closure-generic-holder` (s2) | mirWork unchanged (lowering materializes with no work charge) |
| R63-F3 | The corpus-wide structural InstantiationScope theory leaves the suite | done | Pinned 114-case sample (T3.4-r52); 116 InstantiationScope rows (TRX `f4edd1f6`) instead of 4,722 | INT's verdict comparison is the evidence |
| R63-F4 | Source split of generic-guard-across-await | done | `fail/diagnostics/generic-guard-across-await-instance` (s5) SEM349 @ 26:5 at parent and head; SG alone rejects it (R16 theory); the synthetic caller-removal test is deleted; the `generic-guard-across-await` header points to it (line count kept) | |
| R63-F5 | An await result kept live only by a defer (s12) | done (case); the SG-level catch is integration-only(INT R23 wiring with PLANS plannedUses) | `fail/memory-safety/await-result-kept-by-defer` SEM202 @ 18:5 at parent and head (produced at Primitive on this branch) | The case for INT's SG-versus-Primitive live-set test |
| R63-F6 | FP1 compares plan content at Specialized and Primitive | done | T3.4-fp1 | |
| R63-F7 | s13/s15 pinned (R18); Selectable arm; headers; TRX citation | done | `fail/memory-safety/await-result-across-second-await` (s13): parent SEM349 @ 18:5, head SEM202 @ 18:13 (both genuine errors; SG reports the write first); `fail/memory-safety/await-nested-generic-span-parameter` (s15): parent SEM349 @ 11:58 (outer await), head SEM349 @ 10:58 (inner application, SG). Both are rejected at parent and head; the first error changes once (VC1/R18, listed for the report). `MirAsync.primitive`'s Selectable arm is an internal error (MIR051). The `MirAsync` header (lowering-time plan, Selectable fallback, solver `awaitStripped`) and the `MirModel.AwaitPlan` comment are updated. inv5 cites `629c389e`. s16 (MIR051 at Primitive for a closure type in `Box1[T]` across an await) is a parent defect: INT's bug-slice stub | |
| R63-R60 | R60 listing | done | `await-call-result-loan-write`, `await-result-loan-write-later-statement`, `await-result-loan-write-next-statement`: same ID and position; the related span "this call instantiates the generic body" disappears because SG now rejects the generic template `Serve[C]` (a type-independent violation) instead of Primitive rejecting one application (VC1-T, BA12) | |
| R63-diag | Full-diagnostics comparison `efbff990` vs `8f21a4a3` (INT's `run-dump.ps1`/`compare.py`, throwaway worktree `perf-s3-await-exp`, removed) | done | Corpus 4,729 compared, 6 changed: `generic-guard-across-await` (R35), the three R60 cases, s13 and s15 (R63-F7); matrix sample 3,005 compared, 0 changed. The parent side is g3's `efbff990` dump plus the 11 new cases dumped at `efbff990`; the two g3 cases absent from that dump (`await-unused-/applied-generic-span-template`) were built with the parent compiler: exit 42 and SEM349 @ 10:60, equal to head | No unlisted change |
| R63-ev | Evidence at `8f21a4a3` | done | Corpus + `BorrowMatrixSample`: 4,763/4,763 (TRX `8cca4d27`: `CorpusTests` 4,731, `CorpusHeaderTests` 27, `CompileHostTests` 1, matrix shards 4); `Category=Corpus` is 4,759 rows (4,731 cases + 27 header + 1; 4,748 before the 11 new cases). Focused (TRX `f4edd1f6`, 922 rows, 821 passed): `AwaitFactTests` 178, `InstantiationScopeTests` 116, `AwaitCapsuleTests` 1, `AwaitShapeParityTests` 1, `MirAsyncTests` 28, `AsyncExecutionTests` 31, `RuntimeCancellationTests` 177, `ThreadCrossingTests` 15, `MirVerifierTests` 214, `FactProducerGateTests` 28, `NativeOutputParityTests` 25, `InterfaceRequestTests` 4; the 101 failures are exactly the integration-only(FP1) golden rows (`PrimitiveParityTests` t1-4 50, `SpecializationResidualTests` t1-6 50, `MaterializationParityTests` t1-5 1). `Slice=architecture` 188/188 (TRX `a92f2d5f`). Dogfood bsum, Rift, Weave: `grants -Manifest` PASS; Std: `grants` PASS. mirWork (`numeric-policy -Strict`, `.buk/perf/np-await-g4.json`): 6,926,036 (= the g3 head; parent `efbff990` 6,983,797, -57,761). `check`: see the IMPLEMENTED event | |

## Design note (Phase A, from reading at `efbff990`)

### D-a: awaited call results (T3.4a)

Lowering (`MirLowering` `HirAwait`) turns `await f(x)` into an invoke terminator
(`MirInvokeNoPanic`/`MirCallableInvoke`/`MirInterfaceInvokeNoPanic`) in the
predecessor and `MirAwait(MirInvokeSuccess predecessor)` in the success block.
`BorrowForms.call` classifies `MirAwait _` as `NotACall`, so the initializer
`let head = await HeadLater(runtime, buffer)` forms no result loan at
SemanticGeneric (nor Instantiated, Specialized). `MirAsync.primitive` strips the
wrapper (`stripAwait`), leaving `MirInvokeSuccess predecessor` (`InvokedCall`), so
`BorrowCalls.initializerStorageBacking`/`terminatorCall` read the invoke's
callee contract and form the `ResultRoot` loans; that is where SEM202 appears.

Recommended mechanism (Q1): the awaited value's call form is its operand's
form. `BorrowForms.call` classifies `MirAwait nested` as `call nested`, and every
borrow producer arm that names `MirAwait` (`BorrowIssue` 352/491/1577/2171,
`BorrowAccesses` 1182/1282/1476/1600/1690/1726/2206, `BorrowRecovery` 1747/1818,
the `MirAwait` arms of `MirRelationInference`) treats it exactly as its operand,
so the SemanticGeneric facts equal the Primitive facts after `stripAwait`. No
relation is stored on `MirAwait`: the relation is the invoke callee's contract,
read where Primitive reads it; a stored copy would be a second source of truth
that materialization would have to substitute. Spec text "MirAwait carries the
awaited call's result relation" is satisfied by the classification (the awaited
value has the call's relation) unless the coordinator rules a stored field.
Risk: relation inference also runs at SemanticGeneric and feeds published
relations; `.bki` parity (`InterfaceRequest` goldens) must stay unchanged, or the
change is confined to the borrow solver's consumers.

### D-b: AwaitPlan (T3.4b)

Today: `MirFunction.Frame: MirFramePlan option` with `MirFramePlan = { AwaitPoints:
MirAwaitPoint list }` (`MirModel` ~928-965). Set only by
`MirAsync.prepareSpecialization` (Suspending functions, Specialized) and re-planned
by `MirAsync.primitive`; lowering (`MirLowering` ~5149) and materialization
(`MirMaterialization` ~3535) set `None`; `MirAsync.frameValid` requires `None` at
SemanticGeneric/Instantiated. `BorrowAccesses.plannedSuspensions` reads `Frame`
only when no `MirSuspendPoint` exists, so suspension demands exist at Specialized
and Primitive only.

Shape: `MirFramePlan` is deleted (its only field moves); `MirFunction.Frame` is
replaced by `AwaitPlan: MirAwaitPoint list` (empty = no await site). Producer: one
function `MirAsync.plan` (unchanged algorithm: sites in canonical order, liveness,
closure-flow expansion, pending details, frame closure sites, cancellation from
snapshots when present). Set at lowering for every function with an await site, as
a post-pass once the body's type definitions exist (MirAsync precedes MirLowering
in compile order); applications re-planned at materialization (substitution can
change `HoldsClosure`, so the template plan is not substituted); specialization
sets `[]` for Direct and re-plans Suspending (as today); Primitive re-plans after
snapshots (as today). Readers moved: `BorrowAccesses.plannedSuspensions`,
`MirAsync` (`cleanupAuthority`, `cancellationSnapshotsComplete`,
`cancellationPlansValid`, `frameValid`, `repeatedFrameClosures`,
`prepareSpecialization`, `primitive`), `MirFacts` ~2965, `RuntimePlan` ~1094,
`LlvmFunctions` ~342, `LlvmAsyncTypes`/`LlvmAsyncFunctions` (via the async edges).
Verification: `frameValid` at SemanticGeneric/Instantiated becomes "AwaitPlan
equals `plan` of the body" (a forged plan is rejected; nothing is weakened); later
phases keep their checks over `AwaitPlan`.

Suspension demands at SemanticGeneric: `plannedSuspensions` reads `AwaitPlan`.
Open (Q2): execution is inferred at specialization (`Execution.infer`); at
SemanticGeneric a function can be `Selectable` and later resolve Direct (awaits
stripped, no demands) or Suspending. Demands for Suspending only leave a Selectable
template's Suspending applications without demands in Production; demands for
Selectable as Suspending can reject a program accepted today. Plan: measure on the
corpus, matrix sample and Std which SemanticGeneric-Selectable functions with await
sites carry a demand that would fail, then apply the ruled option.

Known divergence (dependency on PLANS): MirAsync liveness at SemanticGeneric does
not see deferred-thunk captures (`MirRegisterCleanup`/`MirRunCleanups` evaluate no
values) or storage reclaims (`MirStorageReclaim` is a use only at Primitive), so a
local kept live only by a pending defer or a later reclaim is live across an await
at Primitive but not at SemanticGeneric. Exact equality needs the liveness at
SemanticGeneric to read PLANS' planned defer executions and reclaims:
`integration-only(MirDeferPlan/MirReclaimPlan uses in await liveness)`, or a
QUESTION once PLANS' plan shape exists.

### D-c: one reachability (T3.4c)

SemanticGeneric (`MirVerification.verifyUncheckedWithStructures` ~192-247)
materializes with `concreteOnly=false` and `ReachableApplications(roots, targets)`;
instantiation (`MirTransforms.instantiateWithWork` ~1150) runs
`withoutArgumentWindows` and `internConcreteConformanceMethods` first, then
`concreteOnly=true` and `AllApplications`. Mechanism: lift the root computation
(`originals`' targets, concrete applications, `MainFunctionId`, entry failure
reporters/cleanups, C exports, conformance method bindings, interface methods,
imported take-failure dispositions) into one top-level function in
`MirMaterialization` (`reachabilityRoots`), used by both phases with
`ReachableApplications`. Price first (uncommitted instrumentation): over the corpus
and Std builds, count applications instantiation materializes that the shared
reachability does not reach, and whether any reaches an object (symbol diff of the
`NativeOutputParity` cases). Zero emitted difference: adopt. Otherwise KILL (c),
keep (a), (b), (d), report the applications.

### D-d: the Instantiated-only case (T3.4d)

SEM125 inside `Serve[C]` (`runtime-spawn-direct-change-parent-write`).
Hypotheses, to be decided from POLICY's shadow record and `bukc` phase dumps after
GO: H1 the rejecting application is reached at Instantiated but not by
SemanticGeneric's reachability (would make (c) prune it and accept the program:
then (c) must extend, not prune, and this is reported); H2 instantiation's
`resolveInterfaceCalls` devirtualizes a call (`scope.Spawn`, `child.Join`) to a
concrete target whose contract carries the Change-capture retention that the
interface slot's contract lacks at SemanticGeneric; H3 a relation of the generic
`Spawn` application is undetermined at SemanticGeneric. The fact moves by the same
rule as (a): SemanticGeneric reads the same contract the later phase reads.

### Tests and pricing plan

Parent captures before any change (at `efbff990`): positions of the 4 cases,
mirWork, the FP1 baseline dumps. Then (a), (b), (c), (d) as separate commits,
each with its regression shown failing at the parent. mirWork by
`numeric-policy -Strict` at parent and each task commit.

### Risks

- K1: (b) Selectable execution (Q2); (b) defer/reclaim liveness (PLANS).
- `.bki` drift through relation inference (D-a).
- FP1: every sealed-MIR golden moves (field rename); comparison test must normalize
  `AwaitPlan`/`Frame` and nothing else.
- mirWork rises at member level: SemanticGeneric gains loans, demands and a plan
  check before POLICY removes the later verifiers (Q3).
