# ASYNC-FRAMES-001: Sprint 2, task core

| Field | Value |
| --- | --- |
| Lane | M (compiler owners coordinated) |
| Sprint | 2 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-PROTOCOL-001 (models P1, P2, P6 and the probes below); EXEC-ERGO-001; GENERIC-EFFECT-001; RELATION-SOURCE-001 and the BORROW-FINISH-001 facts its probes name; CAPSULE-PRIVATE-DISPATCH-001 (landed); ATOMIC-SUB-001 (counter decrements) |
| Unblocks | ASYNC-SCOPES-001 |
| Decisions | AT1, AT2, AT3; SB6, SB11, SB15 |
| Profile | advanced-concurrency |
| Status | queued |

## Goal

A single-lane runtime core.
- The compiler computes each task's continuation region (TaskBytes) on the
  final specialized graph, and projects it.
- The host admits tasks into explicitly configured task pools without
  overcommit.
- A stackless trampoline runs nested suspending calls by bump allocation inside
  the region, under LeafLock-protected runtime bookkeeping.
- Tasks park and wake through permanent headers and an intrusive ready queue.
- Tasks cooperate through the turn budget, `Yield` and `Checkpoint`.

After this sprint, the existing bounded single-worker continuation route, the
uniform frame pool and the hostwide nested-capacity failure are gone.

## Entry criteria

- Sprint 1 models P1 (tasks), P2 (regions) and P6 (Checkpoint order) are clear.
- EXEC-ERGO-001, GENERIC-EFFECT-001, RELATION-SOURCE-001 and ATOMIC-SUB-001
  have landed, and Sprint 1's probes for Direct await elision, generic effects
  and retained relations pass on the base.
- Sprint 1 has recorded the gap of its `runtime-test` probe, which this sprint
  closes (M3.6).

## Milestones and technical design

### M1. Compiler: layout, TaskBytes, projection and explain

Owners: `src/Buk.Mir/MirAsync.fs` and the MIR async layout, the Codegen runtime
plan (`RuntimePlanModel.fs`, `RuntimePlan.fs`), the projection async companion
and the verifiers.
1. **Frame layout.** A frame keeps only state live across a suspension (existing
   liveness). Values whose live ranges never overlap may share storage, unless
   one of them is a loan target that a pending operation or a retained relation
   still references.
   - `FrameBytes` and `FrameAlign` come from the exact target layout.
   - The root envelope holds the task metadata, the capture environment, typed
     result and control storage, and the root continuation when the body
     suspends.
2. **Demand** ([machinery §2](../../std/runtime-machinery.md#task-regions-and-demand)):
   `ChainBytes` and `TaskBytes` are computed on the final specialized graph,
   including generated suspending adapters and exit-drain states, with:
   - the target's frame unit `Unit` and region alignment `RegionAlign`;
   - an over-alignment charge;
   - checked arithmetic;
   - sealed dispatch taking the maximum over its targets.

   Cycles and open dispatch are Unbounded and carry a witness diagnostic. A
   frame or root alignment above RegionAlign rejects at compile time.
3. **Projection.** The executable/async companion carries symbolic `TaskBytes`
   and `ChainBytes` with the typed root and frame layouts, recomputed for the
   exact target.
   - A private body edit changes the admission identity and leaves
     PublicContractHash unchanged.
   - An explicit public bound participates in the public contract.
   - Missing, malformed, stale or wrong-target facts reject; the consumer never
     assumes a finite demand.
4. **Verifiers.** CodegenReady rejects: unresolved Selectable dispatch; an
   unsupported frame layout or alignment; a missing demand summary; a budgeted
   spawn whose budget is below a known TaskBytes; a frame release placed before
   its exit-drain state.
5. **Explain.** `bukc explain` reports, per spawn site and per entry: TaskBytes,
   the largest-demand call path with each frame's charge, the root-envelope size,
   and the pool a given configuration would choose.

### M2. Runtime: LeafLock, configuration, pools, admission and trampoline

Owners: `lib/Std.Runtime`, the `Std.Sys` runtime substrate and
`status/compiler-primitives.json` roles.
1. **LeafLock** ([machinery §5](../../std/runtime-machinery.md#5-metadata-gates-and-memory-model)).
   - One authenticated internal primitive: an SRW exclusive lock on Windows and
     a nonrecursive pthread mutex on Linux, initialized once and destroyed only
     after every possible user is gone.
   - Its entry in `status/compiler-primitives.json` records the irreducible
     reason: a bounded metadata gate that never waits for application progress.
   - The region verifier forbids, while a LeafLock is held: a nested LeafLock;
     a user callback or discharge; a syscall, await or allocation; a failure or
     Panic exit; an unbounded traversal. Critical regions have a static small
     bound. CodegenReady rejects an unverified LeafLock region.
   - Because each record has one immutable gate, the no-nesting rule also
     proves that no path takes a source gate and then a record gate.
2. **Configuration.**
   - `RuntimeConfig.Create(workers:, taskPools: Span[TaskPool], …)` with
     `TaskPool { Bytes, Count }` and the public constant `MaxTaskPools = 8`.
   - Validation reports `RuntimeConfigError` with
     `RuntimeConfigField.TaskPools` for: zero pools, too many pools, a zero
     Count or Bytes, non-increasing Bytes, a misaligned Bytes and arithmetic
     overflow.
   - `frameCapacity`, `frameBytes` and `queueCapacity` are deleted.
3. **Capacity cases.** `RuntimeCapacityError { RegionsExhausted, TaskTooLarge,
   RootBudget }`; `RuntimeHost.Run` and `FakeMonotonic.Run` take `rootBytes:`.
   The authenticated configuration and capacity roles in
   `status/compiler-primitives.json` and `Builtins.fs` change in the same edit.
   A root Panic is reported with the same nominal `PanicReport` as every other
   containment outcome, and its authenticated primitive role migrates with
   source-free evidence.
4. **Startup transaction.** Allocate every pool and its dense header array from
   the explicit storage. On failure, roll back and discharge the uninvoked body
   through `bodyDischarge`. No body runs on a partly initialized host.
5. **Pools and admission.**
   - Each pool has a LeafLock-protected free list.
   - Admission takes the smallest pool whose Bytes covers the logical size, with
     no fallback to a larger pool, and checks the root envelope before admission
     commitment.
   - Each region records its logical end.
   - Reclamation follows the five conditions of machinery section 2, and the
     header generation advances before reuse.
6. **Budgets.** Byte budgets reject before commitment, as machinery section 2
   specifies. A push past the logical end exits the task with `FrameBudget`; the
   calling frame's pre-reserved exit state disposes of staged Take arguments.
7. **Trampoline.**
   - `Call` places the child frame at `AlignUp(top, FrameAlign)`; `Complete`
     restores the exact earlier offset.
   - One native resume activation runs at a time: a nested suspending call or
     return is a worker-loop step, never a nested native call. Root completion
     is distinct from nested completion, and the parent is copied before the
     child is released.
   - Direct callees erase to ordinary native calls with no frame. Direct
     recursion uses the native stack; a region budget bounds only suspending
     frames and makes no native stack or preemption guarantee.
   - `CompleteTask` keeps the region for its result owner.
   - Runtime counters decrement with `FetchSub`/`Decrement` (ATOMIC-SUB-001).

### M3. Runtime: headers, ready queue, parking, sleep and cooperation

1. **Headers and Notify.** Permanent region headers live in dense per-pool arrays;
   keys are (pool, index, generation).
   - One CAS covers the Running, Parked, Queued and Terminal transitions.
   - A notifier reads the home lane or payload only after winning Queued.
   - Old-generation keys are ignored.
2. **Ready queue.** An intrusive MPSC list per lane, protected by a LeafLock.
   - The winner of Queued holds an enqueue right until its link is published.
   - The consumer detaches entries in bounded batches, and an entry is never
     enqueued twice.
3. **Parking.** Prepare to wait (clear the hint, install the waiter, recheck the
   predicate), then CommitPark. A late notifier owns the enqueue.
4. **Idle sleep.** The single lane sets `sleeping` with SC, rechecks every
   producer list under its LeafLock, and waits on a coalescing native doorbell
   (an event object on Windows, eventfd on Linux). Interrupted waits recheck
   work and time. Multiple lanes arrive in Sprint 5.
5. **Cooperation.**
   - The turn budget is a private named constant, initially 128.
   - Ready-path invariant: a successful first-attempt observation or claim
     neither parks, enqueues nor allocates.
   - `Runtime.Yield` always requeues.
   - `Runtime.Checkpoint` observes unmasked cancellation, charges the budget once,
     yields only when the private policy decides and rechecks after a yield.
   - Its deadline-settlement step and the Shield mask attach in Sprint 4; until
     then, both are explicit no-op hooks with a test asserting their position in
     the order.
6. **Test builds** (owners: the compiler's build options, Std.Runtime and
   the `RuntimeSupport` test helpers).
   - **Selection.** A `runtime-test` build option, separate from the
     optimization profile: `--profile` names only `baseline`, `o2`, `o3`, `size`
     and `size-aggressive`, and the option combines with any of them. The option
     is part of the artifact and library-cache identity, so a test-build
     artifact or companion never satisfies a production dependency.
     `compiler/services-tooling.md` documents it.
   - **Mechanism.** Std.Runtime marks each protocol transition (publish, park,
     notify, enqueue, dequeue, retire, release and pool operation) with one
     compiler-owned test point. Under `runtime-test` the point calls a hook
     table supplied by a linked C fixture, the existing `RuntimeSupport`
     fixture route. The fixture pauses and resumes threads at named points and
     keeps the structural counters (park, enqueue, wake, pool operation,
     allocation and syscall). Without the option the point lowers to nothing.
   - **Inventory.** The test point has an entry in
     `status/compiler-primitives.json`. Its reason is zero-cost interposition at
     protocol transitions, which no ordinary facility provides before Meta's
     manifest features; when those land, a decision moves the points onto them.
     A forged point in a production build is rejected.
   - **Proof of absence.** A production build of Std.Runtime contains no hook or
     counter symbol, and its `.bki` public facts equal the `runtime-test`
     build's.
   - Hooks add no exported API and are never a second scheduling route.

## Out of scope

- Operations, containment and exit-drain for pending operations (Sprint 3).
- Scheduled children (Sprint 3).
- Timers and Shield (Sprint 4).
- Multiple lanes (Sprint 5).

The trusted synchronous `Scope.Spawn` closed-work bridge keeps its current
behavior until Sprint 3 replaces it. It uses no frame pool.

## Acceptance

1. TaskBytes equals an independently computed oracle for each fixture graph:
   - a linear chain;
   - a diamond;
   - sealed dispatch;
   - a generic instantiation;
   - generated adapters;
   - exit-drain states;
   - an over-aligned frame;
   - a large result with a tiny body;
   - a Direct root.
2. Values with disjoint lifetimes share frame storage, and no loan target's
   storage is reused while its loan is live.
3. A cycle or open dispatch produces Unbounded with a witness. An unbudgeted
   spawn of such work rejects with the documented diagnostic.
4. Each budget class rejects before commitment: zero, above the largest pool,
   below a known TaskBytes, below the root envelope. Spawn returns the Work with
   `Capacity { Limit: TaskBytes }`; the host maps to `RootBudget` or
   `TaskTooLarge`. An exact-fit budget is admitted.
5. A budget smaller than its pool region stops at its logical end: the class
   slack is never used.
6. A FrameBudget exit disposes of staged Take arguments exactly once, allocates
   no frame, and leaves sibling tasks running.
7. Admission picks the smallest fitting pool. A full pool yields
   `Capacity { Limit: Regions }` or `RegionsExhausted`, with no fallback; the
   exact-fit and one-over boundaries are covered.
8. A nested suspending call or return performs no pool operation and no
   allocation (structural counters).
9. A completed, unobserved root keeps its region. Reuse happens only after the
   five conditions, with a new generation, and an old key's Notify has no
   effect.
10. Every `RuntimeConfig` validation case reports its field and problem.
11. Startup rollback: a pool or header allocation failure returns
    `Start(Allocation)`, leaks nothing and discharges the body uninvoked.
12. Source-free parity:
    - identical TaskBytes for source-present and source-free consumers;
    - a private body edit changes the admission identity but not
      PublicContractHash;
    - hostile, malformed, stale and wrong-target summaries reject.
13. Notify covers every header transition, including Notify on a reused region
    and a home read only after the CAS, under transition hooks.
14. The ready queue never enqueues twice, keeps FIFO order and batch-detaches; an
    enqueue right prevents reuse.
15. No lost wake-up under any clear, publish or sleep interleaving (hooks). An
    idle host performs zero wakes over advancing fake time.
16. The ready path neither parks, enqueues nor allocates (counters).
17. Yield requeues every time. Checkpoint with budget left does not requeue.
    After the budget is exhausted, Checkpoint yields once, and repeated calls
    yield at least once per budget period.
18. A latched cancellation request is observed at Checkpoint and propagates
    structured cancellation.
    - A function calling Checkpoint is Suspending.
    - A NoSuspend value live across Checkpoint is rejected.
19. Explain reports TaskBytes, the largest path and the pool choice.
20. The uniform frame pool, `frameCapacity`/`frameBytes`/`queueCapacity`, the
    BoundedFifo queue, the hostwide nested-capacity failure and the
    queue-roundtrip continuation code are removed. A search proves zero stale
    references.
21. LeafLock: the verifier rejects a nested LeafLock and a callback, discharge,
    syscall, await, allocation, Panic exit or unbounded traversal while one is
    held; CodegenReady rejects an unverified region; the primitive's inventory
    entry exists, with hostile verifier evidence.
22. One native resume activation: the native stack depth of a lane is the same
    at every nesting level of suspending calls. Direct callees erase to native
    calls, and deep Direct recursion runs on the native stack outside the region
    budget.
23. A root Panic returns `RuntimeRunError.Panicked` with the same nominal
    `PanicReport` as other containment outcomes, from source-present and
    source-free consumers.
24. Source-free admission covers non-generic native imports as well as generic
    capsules: a non-generic export without its async companion rejects instead
    of guessing a demand.
25. A production build of Std.Runtime contains no hook or counter symbol, and
    its `.bki` public facts equal the `runtime-test` build's.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | UNIT | TaskBytes oracle for each graph of acceptance 1 | equal values | both |
| T2 | UNIT | frame storage sharing, including a loan target held across a suspension | sharing only when legal | both |
| T3 | COR fail | cycle and open dispatch without a budget | Unbounded witness diagnostic | both |
| T4 | DRT | each budget rejection class and exact fit | the documented Capacity case; Work returned | both |
| T5 | DRT | 3 KiB budget in a 4 KiB pool, recursion past 3 KiB | FrameBudget at the logical end | both |
| T6 | FI | FrameBudget push failure with staged Take arguments | one cleanup each; no allocation; siblings run | both |
| T7 | DRT | smallest fit, full pool, exact fit, one over | the documented cases; no fallback | both |
| T8 | STR | deep nested suspending calls | zero pool operations and allocations after admission | both |
| T9 | DRT | unobserved completed root at full capacity, then observed | region retained, then reused with a new generation | both |
| T10 | UNIT | RuntimeConfig validation matrix | field and problem per case | both |
| T11 | FI | allocation failure at each startup step | `Start(Allocation)`; nothing leaked; body discharged once | both |
| T12 | SF | source-present against source-free TaskBytes; private edit; hostile summaries | parity; identity change; rejections | both |
| T13 | DRT | Notify transitions under hooks, including a stale key on a reused region | no wrong-lane or stale enqueue | both |
| T14 | DRT | ready-queue FIFO, duplicate notify, batch detach | single enqueue; order kept | both |
| T15 | DRT | sleep handshake interleavings under hooks; idle host over fake time | no lost wake; zero idle wakes | both |
| T16 | STR | ready-path operations | no park, enqueue or allocation | both |
| T17 | STR | Yield and Checkpoint budget behavior | counters as specified | both |
| T18 | COR | Checkpoint observes cancellation (run); NoSuspend across Checkpoint (fail) | cancellation exit; rejection diagnostic | both |
| T19 | UNIT | explain output for a fixture | expected report | both |
| T20 | UNIT | verifier negatives: forged demand summary, missing exit-drain before release, alignment above RegionAlign | rejected at CodegenReady with exact IDs | both |
| T21 | MEAS | RSS and region usage for 10,000 small tasks against the previous route | recorded in the sprint report | Windows, Linux |
| T22 | UNIT | LeafLock verifier negatives (nested lock, callback, syscall, await, allocation, Panic exit, unbounded loop); forged inventory role | rejected at CodegenReady with exact IDs | both |
| T23 | STR | native stack depth across nested suspending calls; deep Direct recursion | constant depth; recursion on the native stack | both |
| T24 | DRT | root Panic, source-present and source-free | `Panicked` with the nominal report | both |
| T25 | SF | non-generic native export with and without its async companion | parity; rejection without the companion | both |
| T26 | UNIT | production and `runtime-test` builds of Std.Runtime: symbol scan and `.bki` comparison; forged test point in a production build | no hook symbols; identical facts; rejection | both |

## Review surfaces

1. **Compiler.** Layout, TaskBytes, projection identity and verifiers.
2. **Runtime protocols.** Pools and reclamation, headers and Notify, queue,
   parking, sleep, cooperation.
3. **Evidence and migration.** Test adequacy against the matrix, source-free
   parity, greenfield removal and the measurement report.

## Greenfield

- **Adds:** LeafLock, region pools, TaskBytes, the trampoline, headers, the
  ready queue, parking, Checkpoint, and the `runtime-test` hooks and counters.
- **Deletes:** the uniform frame pool and its credits, the BoundedFifo queue,
  QueueCapacity and frame configuration roles, the hostwide nested-capacity
  cancellation and the recursive or queue-roundtrip continuation code.
- **Tests:** replaces the tests that assert deleted behavior, such as nested
  capacity failure cancelling active owners. Their history stays in git.
- **Callers:** migrates every RuntimeHost caller in `lib/`, `dogfood/`, `tests/`
  and the documentation examples.

## Evidence

May add evidence to `std.async-core` for regions, admission and parking. It may
not promote the row while scheduled children, operations and the remaining
blockers stay open.

## Exit and stop conditions

- **Landable boundaries.** None before M3: the three milestones together
  replace the frame pool, the queue and the continuation route, so a split
  would leave two owners of frame demand or scheduling.
- A model counterexample or a native contradiction stops the sprint until the
  owner contract is repaired.
- If the `runtime-test` option cannot be built as specified, stop and record
  its owner; never ship hooks in a production build.
- If TaskBytes cannot be made source-free sound with the existing companion,
  stop and record the projection blocker; never fall back to source.
