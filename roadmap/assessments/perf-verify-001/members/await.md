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
| T3.4a | The SemanticGeneric solver forms the loans of an awaited call's result that the Primitive form forms | open | | Design D-a; QUESTION Q1 (carried relation vs look-through) |
| T3.4b | `MirFunction.AwaitPlan` set at lowering; `Frame.AwaitPoints` deleted; every reader moves; suspension demands exist at SemanticGeneric | open | | Design D-b; QUESTION Q2 (Selectable execution) |
| T3.4c | Instantiation materializes only applications SemanticGeneric verified, through one shared reachability function | open | | Design D-c; priced first (KILL: emitted applications change) |
| T3.4d | Explain the Instantiated-only case and move its fact to SemanticGeneric | open | | Design D-d; waits for POLICY's shadow data (R16) and own phase dumps |
| T3.4-inv1 | The 3 await cases keep SEM202 @ 23:5, 26:5, 25:5, produced at SemanticGeneric | open | | |
| T3.4-inv2 | `runtime-spawn-direct-change-parent-write` keeps SEM125 at today's position, produced at SemanticGeneric | open | | Position recorded at the parent before any change |
| T3.4-inv3 | SEM349 and transform-produced suspension conflicts (MIR052) keep IDs and positions | open | | `fail/closure-environment/*`, `fail/callable-env-drop/async-*`, `fail/diagnostics/*-across-await` |
| T3.4-inv4 | No accepted program rejected; no rejected program accepted | open | | Whole corpus, `Category=BorrowMatrixSample`, dogfood builds |
| T3.4-inv5 | Objects, executables and `.bki` bytes unchanged | open | | `NativeOutputParity`, `InterfaceRequest` goldens |
| T3.4-kill1 | Accepted program rejected, or a single-error case's ID/position changes: stop with the program | open | | |
| T3.4-kill2 | (c) changes which applications are emitted: stop | open | | Price-first experiment decides |
| T3.4-t1 | The 4 corpus cases, unchanged expectations | open | | |
| T3.4-t2 | Direct acceptance test: each of the 4 is rejected by SemanticGeneric admission alone (R16) | open | | Through `MirAdmission.verifiedContracts` (or the SemanticGeneric step of `instantiateWithWork`) |
| T3.4-t3 | Async suites `MirAsyncTests`, `RuntimeCancellationTests`; cancellation snapshot tests | open | | |
| T3.4-t4 | Generic await test through a capsule (source-free instantiation) | open | | |
| T3.4-t5 | New probes: forged AwaitPlan rejected at every phase; NoSuspend/view local across an await in a generic body; awaited result loan in a template and in its application | open | | |
| T3.4-fp1 | FP1 (R9): test-only structural comparison over every golden case; only the decided shape change differs | open | | Moved goldens listed as `integration-only(FP1)` |
| T3.4-mw | mirWork at parent (6,983,797) and head | open | | QUESTION Q3 |
| READY-ev | Focused selections, `Slice=architecture`, FactProducerGate, primitive inventory, `PerfParity`, whole corpus, matrix sample, dogfood, `check` | open | | |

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
