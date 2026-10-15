# ASYNC-SCOPES-001: Sprint 3, owned pending work

| Field | Value |
| --- | --- |
| Lane | M (compiler owners coordinated) |
| Sprint | 3 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-FRAMES-001; ASYNC-PROTOCOL-001 (models P2–P4 and the probes below); ERROR-COMPOSE-001 (failure sets for `JoinValue`); OPAQUE-RESULT-001 (opaque `IntoEvents`/`IntoOutcomes`); GENERIC-SEND-BOUND-001 (the Send bound on the generic adapters and ChildSet) |
| Unblocks | ASYNC-WAITABLES-001 |
| Decisions | AT1, AT2, AT5, AT6; BA15; BF-G1C2; SB6, SB6a, SB8, SB11, SB15 |
| Profile | advanced-concurrency |
| Status | queued |

## Goal

Everything that owns pending work, on one lane:
- split-phase `Operation[T]` and `ExternalCompleter[T]` with exact settlement
  and producer rights;
- compiler-generated exit-drain and runtime containment;
- scheduled heterogeneous `Scope[E]`/`Child[T,E]` with fail-fast publication
  order, `Child.Cancel` and the required adapters;
- `ChildSet[T,E]`;
- long-lived `Supervisor` services.

The trusted synchronous closed-work `Scope.Spawn` bridge is replaced.

## Entry criteria

- Sprint 2 has landed: regions, parking and the `runtime-test` hooks.
- Sprint 1 models P2 (regions), P3 (operations) and P4 (structure) are clear.
- ERROR-COMPOSE-001, OPAQUE-RESULT-001 and GENERIC-SEND-BOUND-001 have landed.
  Sprint 1's probes for them and for forwarding a Work parameter through a
  generic adapter pass on the base.
- Sprint 1 has recorded the gap of its `PanicReport.Resume` probe, which this
  sprint closes (M2.5).

## Milestones and technical design

### M1. Operations and containment ([machinery §6–§7](../../std/runtime-machinery.md#6-operation-settlement-and-foreign-lifetime))

1. **Operation records.** Records come from the `operationCapacity`/
   `operationBytes` pool.
   - `Operation[T]` is MoveOnly/MustDrop, with `Await`, `CancelAndDrain`,
     `Cancel` and `Abandon`.
   - Each record has one immutable settlement gate, chosen at construction: the
     source gate for source-bound requests, an embedded gate for independent
     ones.
   - It has a consumer mode (Owned, TaskContained, HostContained, Disposing), a
     waiter key and a captured terminal disposition policy.
2. **Admission and producer rights.**
   - A nonconsuming start (`BeginReceive`, `BeginNext`,
     `ExternalCompletion.Create`) reports `OperationStartError` when operations
     are disabled, the pool is full or the record is oversized, and leaves its
     source unchanged. A consuming start returns its original input in typed
     rejection data.
   - Admission reserves the original, issuing and control rights, plus any
     dispatcher or queue right the provider can use.
   - `DecideOnce` grants one consuming or disposing right.
   - Terminal means "result published and every producer right retired". Reuse
     additionally requires the disposition and every unlink. No right is created
     after terminality.
   - Repeated `Cancel` adds no right or command.
   - Retargeting replaces the waiter key under the settlement gate, and the new
     consumer rechecks its predicate before parking; a hint copied before the
     retarget may still fire and is harmless.
3. **External completion.** `ExternalCompletion.Create` pairs one Operation with
   one `ExternalCompleter`:
   - `Complete` and `AbandonAfterDrain`;
   - an inline callback, a callback before the submit call returns and a delayed
     callback all use the same rights;
   - a duplicate completion is detected as misuse and reported as a Panic before
     any owner is corrupted;
   - a callback that never fires keeps its backing retained.
4. **Containment.**
   - Each task has an intrusive containment list. `Abandon` transfers the
     request, backing, policy and loans to it and never releases them.
   - Independent owned backing may move to host containment when allocator,
     provider and crossing facts allow it. Host containment is serviced
     throughout the host's life on the recorded home-lane disposal queue.
   - NoSend and ThreadLocal discharge never leave their lane, and a foreign
     NoSend discharge is rejected.
   - `Operation[T]`, `Executor` and `IoAuthority` keep their generative host
     relation when hidden in an aggregate, a Result or a closure. Projection and
     host-exit checking follow that relation, so none of them can escape its
     host ([machinery §17](../../std/runtime-machinery.md#17-compiler-projection-and-implementation-ownership)).
5. **Compiler exit-drain.**
   - An exit-drain state comes before any loan target is cleaned, moved, reset,
     rewound or accessed incompatibly, on return, typed failure, cancellation
     and Panic.
   - Direct code that would need to suspend to keep a caller-local loan is
     rejected.
   - BA15: after `Abandon`, a write to the source of a retained loan is SEM202.
   - Paved borrowed request cores live in the callee frame; movable Operations
     own their backing.
   - The task's bump offset rewinds past a frame only after its drain.
   - CodegenReady rejects a missing drain state and unpaired producer rights.
6. **Test infrastructure.**
   - Fake completion is ordinary test code over the public `ExternalCompletion`
     API: the test holds the `ExternalCompleter` and completes, fails or stalls
     it on command, and uses the `runtime-test` hooks for pauses. There is no
     second fake driver.
   - A process-isolation helper runs a deliberately nonterminating foreign
     callback in a child process.

### M2. Scheduled Scope and Child ([machinery §3, §8](../../std/runtime-machinery.md#8-scopes-and-services))

1. **Admission and entry.** `Scope.Create(executor, policy, capacity, in storage,
   eventDischarge)`. Spawn and `SpawnBudgeted(bytes:)` reserve a scope slot and a
   region before consuming the Work, and never invoke the body inline. A
   committed body is always invoked on its home lane, even when cancelled before
   its first turn.
2. **Publication.**
   - Direct and Suspending child bodies share this route.
   - A joinable root envelope stays with the Child record.
   - `Join` consumes the outcome and frees the slot.
   - `DeferToScope` (cleanup) moves observation to the scope. Deferred T is
     discharged on its home lane outside the gate, then E or status is queued.
   - A late Defer that races completion uses the embedded disposal link.
3. **Events.**
   - `Next`, `TryNext` and `BeginNext` (claim-kind) deliver events in publication
     order, and each delivered event frees its slot for a later Spawn. `Next`
     returns None when no deferred event is pending.
   - `Child.Index` equals the Index of that child's deferred event.
   - One consumer at a time; a second gets DirectionBusy.
   - `Finish` closes, waits and returns the undelivered events in a
     `ScopeOutcome` that owns their backing. `Abandon` cancels and transfers the
     drain.
4. **Policies.** FailFast closes admission in the same transition that publishes
   the first triggering outcome; the cancellation walk follows in fixed
   batches. A Cancelled outcome whose reason came from a `Child.Cancel` request
   that won the child's cancellation cell does not trigger it. CollectAll keeps
   siblings running. Both retain secondary failures. Every cancellation source
   of this sprint (the walk, `Child.Cancel`, parent and shutdown propagation)
   uses that one first-wins cell; Sprint 4 connects deadline expiry to the same
   cell.
5. **AT5 surface.**
   - `Child.Index`; `Child.Cancel` through the retained record (reason
     `Requested`, with its private origin).
   - `Scope[E] requires E: Send` and `Scope.SpawnRequired[T] … requires T: Send`,
     which disposes of rejected Work by its ordinary cleanup.
   - `Child.JoinValue`; `SpawnRejected`; `ChildCancelled`.
   - `PanicReport.Resume`: a compiler-owned Panic origin that keeps the report,
     with an entry in `status/compiler-primitives.json` and hostile verifier
     evidence.
   - `development/buk-code-standards.md` §3.8 gains the AT5 pointer:
     `ChildCancelled` is outcome data about another task, not the caller's own
     cancellation. This sprint's review applies the new standards hash.
6. **Crossing.** Outcome types must prove Send: SEM297 at a primitive Spawn or
   Start for a non-Send T, and SEM095 at an instantiation that does not satisfy
   a declared bound, such as a non-Send E for `Scope[E]`. Borrowed captures
   keep their loans until drain, and disjoint split views (`SplitAtMut`) may
   run as siblings.
7. **Bridge replacement.** The trusted synchronous closed-work route
   (`@trusted(runtime-scope-spawn)`) is deleted and its callers and tests migrate
   to scheduled children. The scheduled `Spawn`, `SpawnBudgeted`, `Start` and
   `StartBudgeted` primitives, and `BlockingExecutor.Run` in Sprint 5, keep one
   authenticated spawn-site role each, recorded in
   `status/compiler-primitives.json`. That role anchors SEM297 for their
   outcome types (BF-G1C2).
8. **Child work permission (CALLABLE-ENV-DROP-001, amendment K44).**
   `ChildWork[T,E]` and the work that `ScopeSpawn` returns in `Capacity` and
   `Closed` follow CE7 of
   [CALLABLE-ENV-DROP-001](CALLABLE-ENV-DROP-001.md): they are callable
   types, declared `must_drop` wherever the child may own resources, so a
   caller that receives unstarted work invokes it, binds it with `use` or
   forwards it to a `must_drop func take` parameter. The trusted bridge
   types its work by an unbounded `W` bound to the closure's environment
   type, so a resource-owning child is SEM095 at the call until this
   milestone. CALLABLE-ENV-DROP-001 deferred these items here (deferral
   verdict NEW):
   - its rule 8 runtime surface: a closure literal at the Spawn work
     parameter gets the surface's callable contract, `must_drop` when its
     environment carries an obligation;
   - its cells `runtime-scope-child` (a child with a storage capture and one
     with a resource capture, 42) and `runtime-scope-capacity` (a spawn past
     capacity returns its work, and the caller disposes of it: storage by
     drop, resource by `use`; 42);
   - its oracle O24 (a capacity failure returning storage-owning work that the
     caller drops frees it exactly once);
   - the replacement of its fail cell `runtime-scope-resource-child`, which
     pins today's SEM095.

### M3. ChildSet ([machinery §8](../../std/runtime-machinery.md#childset-typed-outcomes-in-completion-order))

1. **Core.** `ChildSet[T,E] requires T: Send, E: Send` is a thin generic shell
   over Scope's non-generic admission, record, gate, walk and containment core
   (SB15). Create preallocates `capacity` outcome slots.
2. **Transfer before publication.** Claim a Transferring record under the gate;
   move the outcome into its slot outside the gate; retire the root-dependent
   obligations and release the region; enqueue under the gate, closing admission
   in the same transition under FailFast. The admission plan carries the
   relation facts that show the outcome is independent of the region; Work
   without them is rejected at CodegenReady or projection, never admitted with a
   retained region.
3. **Delivery.** `Next`, `TryNext` and `BeginNext` deliver `ChildResult` in
   completion order and return None only when nothing is live, transferring or
   undelivered. There is one consumer at a time.
4. **Lifecycle.** `Cancel` closes admission and walks the live children. `Finish`
   waits for Transferring records and returns a `ChildSetOutcome` that owns its
   outcomes. `Abandon` is Direct and never waits: in one set-gate transition it
   closes admission, switches the set into containment mode and takes the
   undelivered outcomes, then cancels the live children. Each later step 4
   reads the mode under the gate and links its outcome into containment's
   disposal queue on the owner's lane, which disposes of each outcome once
   through `outcomeDischarge` and releases the set backing after the last
   record retires. `SpawnRequired` covers admission.

### M4. Supervisor and services ([machinery §8](../../std/runtime-machinery.md#8-scopes-and-services))

1. `Supervisor.Create(executor, capacity, in storage)`.
2. Start, `StartBudgeted(bytes:)` and `StartRequired[E] … requires E: Send` share
   the admission machinery. Each service has its own E and
   `Discharge[ServiceEvent[E]]`.
3. `ServiceHandle.Stop` cancels, drains and returns the typed `ServiceEvent`.
4. `Finish` drains every service. `Abandon` transfers containment.
5. There is no restart and no detach.

## Out of scope

- Deadlines, Shield and the Until variants (Sprint 4).
- Multiple lanes, so every test here runs on one lane (Sprint 5).
- Native IO operations (Sprints 6–7).

## Acceptance

1. Operations:
   - Await, CancelAndDrain, Cancel and Abandon each settle a record exactly once
     in every order of publish, last release, cancel and Abandon.
   - The record is reused only after its three facts and every unlink.
2. A callback before the submit call returns, an inline callback and a delayed
   callback all keep the issuing right until the issuer's last access; a
   duplicate completion Panics before any owner corruption.
3. A cancel request never releases backing before quiescence: storage and the
   region stay retained until the original right retires.
4. Abandon:
   - transfers loans and backing to containment;
   - a write to the source of an abandoned loan is SEM202;
   - containment drains on the legal lane.
5. Exit-drain states run on return, typed failure, cancellation and Panic.
   - Cleanup runs only after drain.
   - Direct code needing a suspension for a caller-local loan is rejected.
   - CodegenReady rejects forged plans with missing drains.
6. A stuck foreign callback, run in an isolated child process, keeps its storage
   (checked by handle and allocation counts) until the parent ends it.
7. Spawn never runs a child inline. A child cancelled before its first turn is
   invoked and cleans up its captures through its body.
8. Join against a late Defer: one disposition, the deferred T discharged on its
   home lane, E queued in publication order, and no duplicate event.
9. With only joinable children live, Next returns None, and a later Defer makes
   the event observable.
10. A second consumer gets DirectionBusy. Finish and Abandon cannot invalidate
    live handles, and ScopeOutcome owns its event backing after the Scope is
    consumed.
11. FailFast:
    - the trigger's outcome is observable before any induced cancellation;
    - Spawn racing closure returns Closed with the Work;
    - secondary failures are retained.
12. `Child.Cancel` takes effect at the child's next suspension point. A finished
    child still reports its real outcome. Cancel through a stale key is
    impossible (no API takes one).
13. `SpawnRequired` disposes of rejected Work once, never invokes it, and fails
    with the right `SpawnRejected` case.
14. `JoinValue` maps Completed, Failed, Cancelled and Panicked as specified. The
    caller's own cancellation is not intercepted, and `Resume` keeps the original
    PanicReport.
15. A non-Send T at a primitive Spawn is SEM297 at the spawn, and a non-Send E
    is SEM095 at the `Scope[E]` or `ChildSet[T,E]` instantiation. Borrowed and
    split captures behave as specified.
16. ChildSet delivers typed outcomes in completion order.
    - A paused large transfer against Cancel, Next, Finish, Abandon and
      immediate region reuse keeps every invariant.
    - The region is free after transfer.
17. A ChildSet capacity of one serializes correctly; Cancel is idempotent; Next
    returns None only when the set is empty.
18. Services: Start, StartRequired and Stop return the typed ServiceEvent;
    Capacity and Closed return the Work; Finish drains; unobserved events use the
    policy.
19. Source-free parity holds for every public declaration of this sprint.
20. The synchronous Spawn bridge and its tests are removed, and every caller is
    migrated.
21. Admission: with operations disabled, the pool full or the record oversized,
    a nonconsuming start reports `OperationStartError` and leaves its source
    unchanged, and a consuming start returns its original input.
22. Retarget then final release settles once, and a hint copied before the
    retarget wakes nothing wrongly; the new consumer rechecks.
23. An `Operation`, `Executor` or `IoAuthority` hidden in an aggregate, a Result
    or a closure cannot escape its host, from source-present and source-free
    consumers. A foreign NoSend discharge is rejected.
24. `Child.Index` equals the Index of the child's deferred event. Direct and
    Suspending child bodies behave alike. Events streamed by `Next` free their
    slots, and later Spawns reuse them while the stream continues.
25. In a FailFast scope, `Child.Cancel` yields `Cancelled(Requested)` without
    closing the scope or cancelling siblings, and the first cancellation reason
    of a child is never overwritten by a later request.
26. ChildSet under FailFast: with a paused large transfer of the trigger racing
    a second failure and the induced cancellations, the first non-completed
    outcome `Next` delivers is the trigger.
27. ChildSet `Abandon` during a paused transfer returns without waiting, and the
    outcome reaches containment, which disposes of it once with no later owner
    action. ChildSet Work without independence facts is rejected.
28. The generic adapters and ChildSet are admitted under their Send bounds,
    without trusted roles; a non-Send instantiation is rejected at the user's
    call, with source-free parity.
29. The code standards' §3.8 carries the AT5 pointer.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | DRT | settlement orders under hooks (publish, last release, cancel, Abandon) | one disposition; reuse only after all facts | both |
| T2 | DRT | ExternalCompleter inline, before submit returns, delayed; duplicate completion | rights held; Panic on duplicate | both |
| T3 | FI | backing retention after cancel until the test's completer releases the right | no early free (allocator fixture counts) | both |
| T4 | COR | Abandon then write to source (fail SEM202); Abandon with retained loan (run) | as specified | both |
| T5 | UNIT | exit-drain placement on every exit; forged plan missing a drain | inserted; CodegenReady rejects | both |
| T6 | ISO | nonterminating foreign callback in a child process | storage retained; parent ends child | both |
| T7 | DRT | no inline Spawn; child cancelled before first turn | body entered once; captures cleaned once | both |
| T8 | DRT | Join against a late Defer under hooks | single disposition; home-lane discharge | both |
| T9 | DRT | Next with only joinable children, then Defer | None, then the event | both |
| T10 | DRT | second consumer; Finish with a live handle (fail); ScopeOutcome iteration after Scope consumed | DirectionBusy; rejection; backing valid | both |
| T11 | DRT | FailFast trigger ordering against induced cancellation; Spawn racing closure | trigger first; Closed with Work | both |
| T12 | DRT | `Child.Cancel` before, during and after completion | as specified | both |
| T13 | COR | `SpawnRequired` with Capacity and Closed; capturing closure with a resource | Work cleaned once; SpawnRejected | both |
| T14 | COR | `JoinValue` for all four outcomes; caller cancelled while joining | mapping as specified; caller cancellation unaffected | both |
| T15 | UNIT | `PanicReport.Resume` primitive authentication; forged role | admitted only from the authenticated owner | both |
| T16 | COR fail | non-Send T at a primitive Spawn; non-Send E at `Scope[E].Create` | SEM297 at the spawn; SEM095 at the instantiation | both |
| T17 | DRT | ChildSet transfer races under hooks; region freed after transfer | invariants hold; counters show the release | both |
| T18 | DRT | ChildSet capacity one, Cancel twice, Next on empty | as specified | both |
| T19 | DRT | services Start/StartRequired/Stop/Finish; Capacity and Closed | typed events; Work returned | both |
| T20 | SF | source-free consumers of Scope, ChildSet, Supervisor, adapters | parity | both |
| T21 | STR | Scope and ChildSet steady state | no allocation after admission | both |
| T22 | DRT | disabled operations, full pool and oversized record for each nonconsuming start; consuming start rejection | `OperationStartError` with the source unchanged; original input returned | both |
| T23 | DRT | retarget then final release; old hint firing after retarget (hooks) | one settlement; new consumer rechecks | both |
| T24 | COR fail | Operation, Executor and IoAuthority hidden in an aggregate, a Result and a closure, source-present and source-free; foreign NoSend discharge | escape and crossing diagnostics | both |
| T25 | DRT | Index against the deferred event; Direct and Suspending bodies; streamed slot reuse | as specified | both |
| T26 | DRT | `Child.Cancel` in a FailFast scope; cancel racing the walk and the parent | scope stays open only when `Child.Cancel` won; first reason kept and observed | both |
| T27 | DRT | ChildSet FailFast trigger transfer paused against a second failure and induced cancellations | trigger delivered first | both |
| T28 | DRT and UNIT | ChildSet Abandon during a paused transfer; forged plan without independence facts | no wait; one disposal with no later owner action; rejection | both |
| T29 | COR | generic adapters under the Send bound; non-Send instantiation (fail) | admitted; SEM095 at the call | both |

## Review surfaces

1. **Operation protocols and compiler drain.** Settlement, rights, containment,
   exit-drain, verifiers.
2. **Structured semantics.** Scope, Child, adapters, `Resume`, ChildSet and
   services against AT5, AT6 and machinery section 8, including failure
   precedence.
3. **Evidence.** Matrix completeness, source-free parity, process isolation,
   bridge removal and caller migration.

## Greenfield

- **Adds:** Operation settlement, containment, the scheduled Scope and Child,
  ChildSet, services, `PanicReport.Resume` and the §3.8 pointer.
- **Deletes:** the synchronous closed-work Spawn bridge, value-backed
  Operation/completer stand-ins and the yield/retry completion stand-ins, with
  their trusted roles and tests.

## Evidence

May add evidence to `std.async-core` for operations, scopes and services. The
row stays below `implemented` until Sprints 4–5 close its waitable and worker
blockers.

## Exit and stop conditions

- **Landable boundaries.** After M1 (operations and containment replace the
  value-backed stand-ins), after M2 (scheduled scopes replace the synchronous
  bridge) and after M3. M4 completes the sprint.
- A counterexample against P3 or P4, or a native contradiction, stops the sprint
  until the machinery contract is repaired.
- If `Resume` cannot be expressed as one authenticated Panic origin, stop and
  record a decision gate; never fall back to translating Panic into typed
  failure.
