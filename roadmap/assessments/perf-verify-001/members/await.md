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
| T3.4a | The SemanticGeneric solver forms the loans of an awaited call's result that the Primitive form forms | implemented-unverified | `2035c110`: `MirAsync.awaitStripped` (one shared function; same reference without an await) used by `prepareSpecialization` (Direct), `MirAsync.primitive` and `MirBorrow.deriveBoundaryLoans` (R20, R28); no stored relation on `MirAwait`. The 3 await cases are rejected by SemanticGeneric alone: `AwaitFactTests` theory 4/4 (TRX `66eace94`). rr15d (matrix g2b2, shadow list: Specialized-only SEM202) is now rejected by SemanticGeneric itself with SEM202 @ 26:5, the parent's ID and position (probe, g2) | R20 evidence test: see T3.4-r20 |
| T3.4-r28 | R28: MirAwait arms the solver can no longer reach | implemented-unverified | g2: the 11 arms in my regions (BorrowIssue 4: `standingPlace`, `viewed`, `heldTokenComponents`, `find`; BorrowAccesses 7) each name `MirAwait` in its own arm calling one invariant `MirAsync.unstrippedAwait` (an internal failure: the solver reads `awaitStripped` bodies only, its one entry `deriveBoundaryLoans`). Kept live, not dead: `BorrowForms.call`/`passing`/`movedLocal` and `BorrowAffine`/`BorrowRecovery` arms are reached by `MirRelationInference` on unstripped bodies (R28 accepted the split) | Corpus/matrix rerun pending at the g2 tree |
| T3.4-r20 | R20/R41: SG loans of every await equal Primitive's after the strip, corpus + matrix | implemented-unverified (3 rows wait for the R52 set) | g2: `MirBorrow.collectBoundaryLoans` (the loan-collection prefix of `deriveBoundaryLoans`, same statements and order) and `MirBorrow.boundaryFunctions` (the per-function program loop `boundaryConflicts` uses) (R41). `AwaitFactTests` theory over every corpus case (99) and borrow-matrix file (42) that awaits: loans issued at each read of an awaited success value and the point after it, SG (stripped, R45 facts) vs the raw Primitive chain. 155/159 rows; 3 differing cases share one cause unrelated to the strip: instantiation's `resolveInterfaceCalls` devirtualizes an interface invoke inside a materialized application (`g10b-collect-shared-claim` corpus + matrix: SG slot contract issues no loan, Primitive's concrete `Next` a BackingLoan on the iterator; matrix `rr15d`: SG slot contract issues Shared+Backing, Primitive none) | R50/R52: the devirtualized rows are verified by the narrowed Instantiated verifier; the theory will assert those functions are in the R52 set (g10b: slot stricter-or-weaker is unordered, CONFREF1 proposed; rr15d: slot stricter) |
| T3.4b | `MirFunction.AwaitPlan` set at lowering; `Frame` deleted; every reader moves; suspension demands at SemanticGeneric | implemented-unverified | `2035c110`: `MirFramePlan`/`Frame` deleted; `AwaitPlan: MirAwaitPoint list` planned by `MirAsync.plan` at lowering (`withSemanticPlans`), for SG-materialized applications (`MirVerification`), after instantiation, re-planned at Specialized/Primitive; `frameValid` checks `semanticPlan` before specialization; readers moved (BorrowAccesses, MirAsync, MirFacts, RuntimePlan, LlvmFunctions, tests). Selectable planned as Suspending (R21); templates take no demands (R35) | R23 contract in `MirAsync.plan` (exitUses, pointUses; empty here). R21 measurement over Std/dogfood still open |
| T3.4c | Instantiation materializes only SG-verified applications, one shared reachability | open | | Pricing plan in the handoff (g2) |
| T3.4d | Explain the Instantiated-only case and move its fact | done-diagnosis; fact stays at Instantiated (R52) | Diagnosis (g2, uncommitted instrumentation): SG verified the materialized application `Serve[C]` with a body identical to the Instantiated one and accepted. The Instantiated body has `FunctionApplications = []` (instantiation consumes them), so `BorrowModel.boundaryLoanProgram`'s `perFunction` maps no template pattern/declared local onto the application; `child` and the spawn result become single-store argument temporaries (`MirBorrow.argumentTemporaries`), and `BorrowArguments.transientFacts` follows `child` -> case payload -> `MirScopeSpawn` closure -> its `change value` capture: fact {value, Exclusive, Transient, argument 1} -> MIR066 SEM125. With the template's facts the program is accepted (Spawn runs the work to completion; `Child[i32,i32]` cannot hold the closure). Failed hypotheses: H-a argument windows (erasing them at SG kept it accepted), H-b devirtualization, H-c unreached application (it is reached and verified at SG). R45's interim (SG applications without the mapping) was implemented and KILLED by its own corpus/matrix run: 4751/4752, `fail/memory-safety/generic-let-holder-token.buk` (SEM202) became accepted, because its rejection is SG-only and needs the mapping (MIR067 via `BorrowTokenReach.firstSharedWrite` reads the application's declared/pattern locals); TRX `ca203040a23a46d597aa672f2ff0c3f4`. Reverted (never committed). Mapped and unmapped facts are unordered: today's acceptance needs both verdicts. R52: Production keeps the Instantiated verifier for the functions whose instantiated form or facts differ (T3.4-r52). APPFACTS1 stays proposed (decision log) | |
| T3.4-shadow | POLICY's shadow list (R16, R38): my rows | done / dependency | 3 await cases: SG (T3.4a). runtime-spawn + matrix mirror: R45. rr15d: SG via the R20 strip. ThreadCrossingTests `lock guard bound with use across await names the binding`: `held` is read only by its use-cleanup after the await, which SG liveness does not see (`MirRunCleanups` evaluates nothing): exactly R23's `exitUses (b, None)` -> `dependency(PLANS plannedUses, INT wiring)`, no AWAIT change. The six Specialized SEM349 cases stay with the async planner (R38) | |
| T3.4-inv1 | The 3 await cases keep SEM202 @ 23:5, 26:5, 25:5, produced at SemanticGeneric | done | `AwaitFactTests` theory (SG-only diagnostics equal headers); whole corpus run below | |
| T3.4-inv2 | `runtime-spawn-direct-change-parent-write` keeps SEM125 @ 22:34 | open | Parent and head: SEM125 @ 22:34 (scratch `bukc build`) | Produced at Instantiated still (T3.4d) |
| T3.4-inv3 | SEM349 and MIR052 keep IDs and positions | done (one R18 case) | `generic-guard-across-await`: before SEM349 @20:5 + @27:5 (specialization's crossing list), after SEM349 @27:5 only (SG rejects caller `Use` first). Accepted under R18/R35; header updated, line numbering kept; instance rejection pinned by `AwaitFactTests` (caller removed; no source split exists: every caller holds the taken guard across its own await) | Other `*-across-await`, closure-environment, callable-env-drop cases unchanged (corpus run) |
| T3.4-inv4 | No accepted program rejected; no rejected program accepted | done (corpus, matrix) / open (dogfood) | Corpus + `BorrowMatrixSample` at `2035c110` (pre-commit tree): 4749/4750, only `generic-guard-across-await` (R35), TRX `b6e68d04`. First attempt (template demands) rejected 3 run cases (`await-checked-operand-span-snapshot`, `g3b3-a10-await-in-statement`, `await-checked-result-frame-value`: SEM349 on unused `SumLater[C]`); fixed by R35 (2) | Dogfood builds and Std (R21) open |
| T3.4-inv5 | Objects, executables, `.bki` unchanged | open | | `NativeOutputParity`, `InterfaceRequest` |
| T3.4-kill1 | KILL: accepted program rejected / single-error change | not triggered | See inv4 | |
| T3.4-kill2 | KILL (c): emitted applications change | open | | |
| T3.4-t1 | The 4 corpus cases | done (3) / open (d) | Corpus run above | |
| T3.4-t2 | SG-only acceptance test (R16) | done (3 + R35 pair) | `AwaitFactTests` 8/8 rows, TRX `66eace94` | runtime-spawn case waits for (d) |
| T3.4-t3 | Async suites | done | `MirAsyncTests`, `AsyncExecutionTests` (migrated to AwaitPlan): TRX `66eace94` 68/68 with AwaitFacts; `RuntimeCancellationTests` in the earlier focused run 343/344 (only the R35 case) | |
| T3.4-t4 | Generic await through a capsule | open | | |
| T3.4-t5 | Probes: forged plan; template pair; planned uses | done | `AwaitFactTests`: forged plan (dropped plan, dropped live local, moved point) rejected; template pair (corpus `run`/`fail memory-safety/await-*-generic-span-template`, SEM349 @10:60); R23 contract (after/before/exit/edge) | Applied-template fail case: parent outcome not yet captured (expected the same SEM349 from the Primitive verifier) |
| T3.4-fp1 | FP1 structural comparison | open | | Every sealed-MIR golden moves (`Frame` -> `AwaitPlan`) |
| T3.4-r52 | R52: instantiation reports the functions whose instantiated form or facts differ from SG; a MirVerification entry verifies that subset with the Instantiated rules; price first | open (priced; set definition approved) | Price (g2, uncommitted instrumentation at `c592431d`, patch kept in the scratchpad; instantiated functions compared structurally with their SG originals, AwaitPlan ignored): 50k program (scale 50000 cold+warm+edit, 12 instantiations) 16,443 functions: unchanged 11,339 (69%), argument-window erasure only 1,376, otherwise rewritten 2,675, materialized applications 1,053 -> set 5,104 (31% of functions, 41.8% of instructions 258,928/619,423); Instantiated verification time (Stopwatch per verifyFunction, indicative) 15.96 s total, set 6.69 s (42%), unchanged 9.27 s (58%, the saving of narrowing). Std (numeric-policy, 40 instantiations) 921 functions, set 34 (3.7%), 21% of instructions. Instantiated verification charges ~0 mirWork (checkWork delta 0 per function in Std and 50k); numeric-policy mirWork at this tree 6,983,797. Approved definition: every materialized application plus every function a rewriting step replaced (window erasure, conformance interning, interface resolution, materialization), tracked inside one instantiation by record identity (an equal rebuilt record counts as rewritten; never a cache key), AwaitPlan re-planning excluded; corpus test: every function structurally different from its SG original (modulo AwaitPlan) or an application is in the set CONFREF1 proposed (decision log): the slot/devirtualized contract order (g10b: conformance 94 Resources -> Iterator `ItemRelation = ExactRelation []`, `Resources.Next` fn 293 `BackedBy(result.Some.State <- self.State)`) |
| T3.4-mw | mirWork parent/head | done (head `cb2912bb` tree) | `numeric-policy -Strict -Output .buk/perf/np-await-head.json` at the `2035c110` compiler (tests-only commits after it): mirWork 6,983,797, distinctMirWork 1,217,271; parent 6,983,797: delta 0. Std charges nothing for the await plan, the strip or the SG demands (no Std function awaits in a charged path that changed) | Re-measure at the final head |
| READY-ev | Evidence set and `check` | open | | |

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
