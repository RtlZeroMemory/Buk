# ASYNC-SCOPES-001: Sprint 3, owned pending work

| Field | Value |
| --- | --- |
| Lane | M (compiler owners coordinated) |
| Sprint | 3 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Depends on | ASYNC-FRAMES-001; ASYNC-PROTOCOL-001 (models P2–P4); ERROR-COMPOSE-001 (failure sets for `JoinValue`); OPAQUE-RESULT-001 (opaque `IntoEvents`/`IntoOutcomes`) |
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

- Sprint 2 has landed: regions, parking and the test hooks.
- Sprint 1 models P2 (regions), P3 (operations) and P4 (structure) are clear.
- ERROR-COMPOSE-001 and OPAQUE-RESULT-001 have landed, or their Sprint 1 probes
  pass.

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
2. **Producer rights.**
   - Admission reserves the original, issuing and control rights, plus any
     dispatcher or queue right the provider can use.
   - `DecideOnce` grants one consuming or disposing right.
   - Terminal means "result published and every producer right retired". Reuse
     additionally requires the disposition and every unlink. No right is created
     after terminality.
   - Repeated `Cancel` adds no right or command.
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
   - NoSend and ThreadLocal discharge never leave their lane.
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
   - A fake completion driver (test builds only) completes, fails or stalls
     records on command.
   - A process-isolation helper runs a deliberately nonterminating foreign
     callback in a child process.

### M2. Scheduled Scope and Child ([machinery §3, §8](../../std/runtime-machinery.md#8-scopes-and-services))

1. **Admission and entry.** `Scope.Create(executor, policy, capacity, in storage,
   eventDischarge)`. Spawn and `SpawnBudgeted(bytes:)` reserve a scope slot and a
   region before consuming the Work, and never invoke the body inline. A
   committed body is always invoked on its home lane, even when cancelled before
   its first turn.
2. **Publication.**
   - A joinable root envelope stays with the Child record.
   - `Join` consumes the outcome and frees the slot.
   - `DeferToScope` (cleanup) moves observation to the scope. Deferred T is
     discharged on its home lane outside the gate, then E or status is queued.
   - A late Defer that races completion uses the embedded disposal link.
3. **Events.**
   - `Next`, `TryNext` and `BeginNext` (claim-kind) deliver events in publication
     order. `Next` returns None when no deferred event is pending.
   - One consumer at a time; a second gets DirectionBusy.
   - `Finish` closes, waits and returns the undelivered events in a
     `ScopeOutcome` that owns their backing. `Abandon` cancels and transfers the
     drain.
4. **Policies.** FailFast closes admission in the same transition that publishes
   the first non-completed outcome; the cancellation walk follows in fixed
   batches. CollectAll keeps siblings running. Both retain secondary failures.
5. **AT5 surface.**
   - `Child.Index`; `Child.Cancel` through the retained record (reason
     `Requested`).
   - `Scope.SpawnRequired`, which disposes of rejected Work by its ordinary
     cleanup.
   - `Child.JoinValue`; `SpawnRejected`; `ChildCancelled`.
   - `PanicReport.Resume`: a compiler-owned Panic origin that keeps the report,
     with an entry in `status/compiler-primitives.json` and hostile verifier
     evidence.
6. **Crossing.** Outcome types must prove Send (SEM297). Borrowed captures keep
   their loans until drain, and disjoint split views (`SplitAtMut`) may run as
   siblings.
7. **Bridge replacement.** The trusted synchronous closed-work route
   (`@trusted(runtime-scope-spawn)`) is deleted and its callers and tests migrate
   to scheduled children.

### M3. ChildSet ([machinery §8](../../std/runtime-machinery.md#childset-typed-outcomes-in-completion-order))

1. **Core.** `ChildSet[T,E]` is a thin generic shell over Scope's non-generic
   admission, record, gate, walk and containment core (SB15). Create
   preallocates `capacity` outcome slots.
2. **Transfer before publication.** Claim a Transferring record under the gate;
   move the outcome into its slot outside the gate; retire the root-dependent
   obligations and release the region; enqueue under the gate, closing admission
   in the same transition under FailFast.
3. **Delivery.** `Next`, `TryNext` and `BeginNext` deliver `ChildResult` in
   completion order and return None only when nothing is live, transferring or
   undelivered. There is one consumer at a time.
4. **Lifecycle.** `Cancel` closes admission and walks the live children. `Finish`
   returns a `ChildSetOutcome` that owns its outcomes. `Abandon` and
   `outcomeDischarge` cover cleanup, and `SpawnRequired` covers admission.

### M4. Supervisor and services ([machinery §8](../../std/runtime-machinery.md#8-scopes-and-services))

1. `Supervisor.Create(executor, capacity, in storage)`.
2. Start, `StartBudgeted(bytes:)` and `StartRequired` share the admission
   machinery. Each service has its own E and `Discharge[ServiceEvent[E]]`.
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
15. A non-Send outcome type is rejected with SEM297. Borrowed and split captures
    behave as specified.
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

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | DRT | settlement orders under hooks (publish, last release, cancel, Abandon) | one disposition; reuse only after all facts | both |
| T2 | DRT | ExternalCompleter inline, before submit returns, delayed; duplicate completion | rights held; Panic on duplicate | both |
| T3 | FI | backing retention after cancel until the fake driver releases the right | no early free (allocator fixture counts) | both |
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
| T16 | COR fail | non-Send outcome type | SEM297 at the spawn | both |
| T17 | DRT | ChildSet transfer races under hooks; region freed after transfer | invariants hold; counters show the release | both |
| T18 | DRT | ChildSet capacity one, Cancel twice, Next on empty | as specified | both |
| T19 | DRT | services Start/StartRequired/Stop/Finish; Capacity and Closed | typed events; Work returned | both |
| T20 | SF | source-free consumers of Scope, ChildSet, Supervisor, adapters | parity | both |
| T21 | STR | Scope and ChildSet steady state | no allocation after admission | both |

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
  ChildSet, services and `PanicReport.Resume`.
- **Deletes:** the synchronous closed-work Spawn bridge, value-backed
  Operation/completer stand-ins and the yield/retry completion stand-ins, with
  their trusted roles and tests.

## Evidence

May add evidence to `std.async-core` for operations, scopes and services. The
row stays below `implemented` until Sprints 4–5 close its waitable and worker
blockers.

## Exit and stop conditions

- A counterexample against P3 or P4, or a native contradiction, stops the sprint
  until the machinery contract is repaired.
- If `Resume` cannot be expressed as one authenticated Panic origin, stop and
  record a decision gate; never fall back to translating Panic into typed
  failure.
