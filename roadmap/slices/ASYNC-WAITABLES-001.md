# ASYNC-WAITABLES-001: Sprint 4, waiting: time, synchronization, channels and selection

| Field | Value |
| --- | --- |
| Lane | M (compiler owners coordinated for entry plans) |
| Sprint | 4 of 8 in the [async sprint plan](../async-sprint-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | ASYNC-SCOPES-001; ASYNC-PROTOCOL-001 (models P5–P7 and the fixed resource-array probe for `Select.Any`); STD-TIME-001 (monotonic domains and Deadline); STD-PLATFORM-001 (qualified Std.Sync and the AT4 callback contracts) |
| Unblocks | ASYNC-WORKERS-001 |
| Decisions | AT1, AT3, AT4, AT7; SB6, SB8, SB11, SB15 |
| Profile | advanced-concurrency |
| Status | queued |

## Goal

Everything a task waits on, on one lane:
- per-task timers and deadline sources;
- `Runtime.WithDeadline` and `Shield`, with authenticated entry plans;
- the runtime Mutex with grant/commit callback semantics;
- Semaphore and ManualResetSignal cohorts;
- the bounded Channel;
- lossless selection (`Select.Two`, `TwoAndDrain`, `DrainSet`, `Select.Any`)
  with rotation.

Every timeout is a matching-domain monotonic Deadline, and tests drive time with
FakeMonotonic.

## Entry criteria

- Sprint 3 has landed: operations, containment and scopes.
- Sprint 1 models P5 (waitables), P6 (time) and P7 (selection) are clear.
- STD-TIME-001 and STD-PLATFORM-001 have landed.
- Sprint 1's fixed resource-array probe passes, or `Select.Any` waits for the
  owner it names (exit conditions).

## Milestones and technical design

### M1. Time and control ([machinery §16, §7](../../std/runtime-machinery.md#16-timers-deadlines-and-blocking-jobs))

1. **Timer node.** Each task has one embedded indexed heap node in its home
   lane's heap. It tracks the task's minimum unsettled deadline source: lexical
   `WithDeadline` sources and explicit Until waits. Each source has a settled
   bit in stable frame or task storage.
2. **Expiry.**
   - The lane settles every due source.
   - A lexical or inherited deadline source latches
     `CancellationReason.DeadlineElapsed` into the task's first-wins
     cancellation cell (Sprint 3), so a request that already holds the cell
     keeps its reason.
   - An explicit source is marked due and its consumer notified. The consumer
     checks or claims its source under the owning gate before choosing timeout,
     so a committed grant or message wins.
   - A settled source never rearms. Removing a wait or leaving a scope removes
     its contribution, and a task's timer node leaves the heap, before the frame
     or region that holds it can be reused.
3. **Clocks.**
   - The time sources are QueryUnbiasedInterruptTimePrecise on Windows and
     CLOCK_MONOTONIC on Linux.
   - Durations convert with overflow checks, and native relative waits round
     up.
   - A native timed wait rechecks the semantic clock when it returns, so a
     deadline is never early.
   - FakeMonotonic drives the same heap.
4. **WithDeadline.**
   - It combines matching-domain deadlines by the earliest value.
   - It checks time at entry, at each real suspension boundary and at exit, and
     invokes its committed action once, even when the deadline is already due.
   - `outcomeDischarge` owns R or E when cancellation wins at exit.
   - Children inherit the effective deadline value, never a frame pointer.
5. **Shield.**
   - `suspends always`.
   - It masks cancellation observation, never budget, yielding or FrameBudget.
   - Requests latch, and only the outermost exit observes them; inner Until
     timeouts still return `DeadlineElapsed`.
   - `outcomeDischarge` owns R or E when cancellation wins at exit.
6. **Entry plans.** The compiler's authenticated control plans:
   - establish Shield's mask before any observation;
   - enter a committed root or deadline action before its first cancellable
     boundary;
   - forbid a caller-side poll that would skip either.

   They are verified source-free and never recognized by the function's name.
7. **Root and Checkpoint.**
   - Root cancellation maps to `RuntimeRunError.Cancelled(reason)` after drain;
     FrameBudget keeps its Capacity mapping.
   - Checkpoint's deadline-settlement step and Shield mask attach to the hooks
     Sprint 2 left.

### M2. Synchronization ([machinery §9–§10](../../std/runtime-machinery.md#9-synchronization-and-channels))

1. **Mutex.** `Mutex[T,C]` with `Create` (`RuntimeMutexCreate`, which returns
   the value on failure), `IntoInner` and `Release`.
2. **Mutex callbacks** (AT4). `WithLock`, `WithLockUntil` and `Repair` take a
   `func take` action registered for ordinary cleanup at entry. The action's
   type is `must_drop func take ...` (decision CE7,
   [CALLABLE-ENV-DROP-001](CALLABLE-ENV-DROP-001.md)), so a resource-owning
   closure is admitted and an unmarked closure widens.
   - The gate protects the held and poison state and the FIFO waiter list.
   - Release hands ownership to the oldest waiter (the grant), then notifies
     outside the gate.
   - Cancellation or the deadline is observed only before the grant commits; the
     uninvoked action's cleanup then runs outside every gate.
   - After the grant of a healthy mutex, the action runs exactly once and its
     outcome is delivered.
   - A grant of a poisoned mutex never invokes the WithLock or WithLockUntil
     action: the waiter releases the lock, runs the action's cleanup outside
     every gate, then Panics. Repair invokes on poisoned state.
   - Typed failure does not poison. Panic poisons, releases, then publishes.
3. **Semaphore.** `Create` reports its four `SyncError` cases.
   - `Acquire`, `AcquireUntil` and `BeginAcquire` are grant-kind.
   - `Permit` is suspension-safe, and its cleanup returns capacity Directly.
   - A return grants at most one successor under the gate.
4. **ManualResetSignal.** Immutable cohorts, a cursor-batched `Set`, `Reset`,
   and `Wait`, `WaitUntil` and `BeginWait` (grant-kind).
   - The cohort pool is bounded by `totalRegions + operationCapacity`.
   - Concurrent setters each detach their cohort once.
   - A member's source right is withdrawn under the signal gate when it observes
     or cancels.
   - Last-waiter reclamation follows the three-step order under the signal gate.
   - Reset never revokes a grant.
   - A grant is one source-gate transition: an operation handed to another task,
     a Direct Abandon (which returns a permit in the same transition) and
     selection classification each see it granted or ungranted, never half.

### M3. Channels

1. `Channel.Create[T,C](capacity:, runtime:, in:, discharge:)`, with the no-op
   discharge only for obligation-free T.
2. **Sender.** `Retain` is the only multi-producer claim. It also has `Send`,
   `SendUntil` (which returns T on `DeadlineElapsed`), `TrySend`
   (Sent/Full/Closed returning T), `SendBlocking` (Blocking, only off runtime
   lanes) and `Close`.
3. **Receiver.** `Receive` returns None only when the channel is closed and
   drained. It also has `ReceiveUntil`, `BeginReceive` (claim-kind), `Drain`
   with a no-panic consumer, `Finish` and `Abandon`.
4. **Waiters.** The FIFO waiter head owns the next claim opportunity. A
   cancelled head wakes its successor, and `TryReceive` never bypasses admitted
   receivers.
5. **Payload ownership.** A pending send owns its payload until commit, a
   returned failure or a drained containment transfer. Queued MustDrop payloads
   are settled exactly once at the last sender's close and at receiver Finish.
   Consumer and discharge callbacks run outside the gate.

### M4. Selection ([machinery §11](../../std/runtime-machinery.md#11-selection-preserves-losers))

1. `Select.Two` and `TwoAndDrain` take heterogeneous inputs. `Select.Any` takes a
   positive static `[Operation[T]; N]`; N = 0 is rejected at compile time.
   Both take `start: usize = 0`. This sprint adds the Foundation declaration of
   `Select.Any`, with its winner and drain types, and its `check` case.
2. **Scan.** It is cyclic from `start % N`, with overflow-free indices and
   results in source positions. A deadline is chosen only after a full scan
   finds nothing.
3. **Classification** happens under each input's settlement gate:
   - completion losers are cancel-requested and retained;
   - an unclaimed claim or ungranted grant returns live, keeping its FIFO
     position and source membership;
   - a terminal loser returns its outcome;
   - a linked waiter's key is retargeted while its source may publish; a hint
     copied before the retarget is harmless, and the new consumer rechecks.
4. **DrainSet.**
   - It owns every losing outcome or live operation.
   - `Finish` returns the `LoserOutcome`s without discharging them.
   - `DeferTo` and `DeferToRuntime` move them to containment under the captured
     policies, which still dispose of each owned input of an unclaimed loser
     once.
   - There is no allocation and no `AllocationRejected`.
   - `Select.Any` consumes its input array element by element. A Panic part way
     through registration leaves every input owned exactly once.
5. **Inputs exercised:** channel `BeginReceive`, semaphore `BeginAcquire`, signal
   `BeginWait`, Scope and ChildSet `BeginNext`, and ExternalCompletion operations
   completed by the test through their `ExternalCompleter`.

## Out of scope

- Multiple lanes and cross-lane wake-ups: Sprint 5 reruns these suites across
  lanes.
- Native IO operations as Select inputs (Sprints 6–7).
- A Runtime Once.

## Acceptance

1. A due timer marks the source due. A grant or message committed before the
   consumer's check wins over timeout, with both orders under hooks.
2. A settled source never rearms, and a shielded expiry is settled once, with
   no repeated wakes.
3. WithDeadline combines nested deadlines by the earliest value.
   - An already-due deadline still invokes the action once.
   - `outcomeDischarge` owns the outcome when cancellation wins at exit.
   - A child inherits the deadline value.
4. Shield:
   - an already-cancelled caller entering Shield still invokes the action;
   - nested masks keep the first reason;
   - inner Until timeouts return data;
   - FrameBudget is never masked.
5. The entry plans are verified source-free. A forged plan, or a caller-side
   poll before entry, is rejected.
6. Root cancellation returns `RuntimeRunError.Cancelled(reason)` after drain;
   FrameBudget returns Capacity.
7. A deadline is never early on either platform's clock, and a wrong domain is
   rejected at compile time.
8. Checkpoint settles a due deadline before observing; under Shield it does not
   observe, but it still charges and yields.
9. Mutex WithLock:
   - cancellation or deadline before the grant cleans up the action once and
     never invokes it;
   - after the grant, the action runs once and its outcome is delivered without
     another observation;
   - a consuming capture and a mutating capture both work.
10. Mutex poison: typed failure does not poison, Panic poisons, Repair clears on
    success, and IntoInner reports Healthy or Poisoned.
11. FIFO handoff has no bypass. Cancelling the waiter at the head passes the
    grant to its successor.
12. Semaphore grants exactly one permit per return. A cancel before the grant
    unlinks; a cancel after it returns the permit once; a Permit held across
    await is released once.
13. Signal: Set grants every registered waiter, and Reset cannot revoke. A
    delayed waiter, a paused cursor, last-waiter reclamation and cohort reuse by
    another signal are all safe.
14. Channel:
    - capacity is enforced;
    - each TrySend case returns the payload;
    - SendUntil returns T on timeout;
    - Receive returns None only after close and drain;
    - claim semantics hold: losing or cancelling before the claim consumes
      nothing.
15. Channel MustDrop payloads are settled exactly once across pending send,
    queue, cancel-after-claim, Drain, the last sender's close and Finish.
16. Select:
    - both inputs ready before the scan;
    - readiness after an input was visited;
    - deadline ties;
    - an untouched losing channel message;
    - an ungranted FIFO position kept;
    - a nonterminating loser that does not delay the winner;
    - rotation with start ≥ N and with N = 1;
    - Any with N = 0 rejected.
17. DrainSet Finish returns each `LoserOutcome` without discharge. DeferTo moves
    them to containment, and exactly-once disposition holds on Panic and
    cancellation exits.
18. Every operation in this sprint keeps its storage and region retained until
    drain.
19. The ready path stays free of parks and queueing for ready claims and grants
    (structural counters). A pending cancellation is observed before the
    attempt; a claim or grant that the attempt commits is delivered, and a
    request that arrives during it is observed at the next suspension point.
20. Source-free parity holds for every new public declaration and entry plan.
21. Recursive retries, poll loops, duplicate mutex algorithms, Select allocation,
    `AllocationRejected` and silent loser discharge are removed, with callers
    migrated.
22. A grant of a poisoned mutex releases the lock, cleans up the action once
    without invoking it, then Panics; Repair invokes on poisoned state.
23. A timer node leaves its heap before the frame or region that holds it is
    reused.
24. Concurrent setters on one signal each grant their cohort once. Membership
    rights are withdrawn under the signal gate.
25. A grant is one source-gate transition: an operation handed to another task,
    a Direct Abandon returning the permit, and selection classification never
    see a half-delivered unit.
26. Selection retargets a linked signal, semaphore or channel waiter while the
    source publishes, with no lost wake.
27. DrainSet abandonment disposes of each owned input of an unclaimed loser
    once.
28. `Select.Any`: all inputs ready, none ready, a Panic during the array
    transfer, and no allocation beyond its inline storage. Its Foundation
    declaration has a `check` case.
29. A child's deadline expiry racing `Child.Cancel` in a FailFast scope keeps
    the first reason. When the deadline wins, the child reports
    `Cancelled(DeadlineElapsed)` and FailFast triggers; when `Child.Cancel`
    wins, it reports `Cancelled(Requested)` and the scope stays open.

## Test plan

| ID | Type | Scenario | Expected | Lanes |
| --- | --- | --- | --- | --- |
| T1 | DRT | due timer against a committed grant, both orders under hooks | grant wins | both |
| T2 | DRT | shielded expiry followed by many turns (FakeMonotonic) | settled once; no rearm | both |
| T3 | COR | WithDeadline nesting, already due, outcome at exit, child inheritance | as specified | both |
| T4 | DRT | Shield entry when already cancelled, nested masks, inner Until, FrameBudget inside Shield | as specified | both |
| T5 | UNIT | forged entry plan; caller-side poll before Shield entry | CodegenReady rejects | both |
| T6 | DRT | root cancelled against FrameBudget | Cancelled against Capacity | both |
| T7 | NAT | native clock rounding and lateness recheck | never early | Windows, Linux (`Platform` per OS) |
| T8 | COR fail | Deadline from another domain | domain diagnostic | both |
| T9 | DRT | Checkpoint with a due deadline; Checkpoint under Shield | order as specified | both |
| T10 | DRT | WithLock cancellation and deadline racing the grant, with consuming captures | cleanup once before grant; outcome after | both |
| T11 | COR | WithLock with consuming and mutating captures; await inside callback (fail) | run; rejection | both |
| T12 | DRT | poison, Repair, IntoInner | as specified | both |
| T13 | DRT | FIFO handoff, head cancel, no bypass | as specified | both |
| T14 | DRT | semaphore grant, cancel before and after grant, Permit across await | exactly-once counts | both |
| T15 | DRT | signal cohorts: delayed waiter, paused cursor, reclamation, cross-signal reuse | invariants hold | both |
| T16 | COR | channel API matrix with obligation-free and MustDrop payloads | as specified; cleanup counts exact | both |
| T17 | DRT | channel claim races and cancel-successor wake | nothing consumed by a loser | both |
| T18 | DRT | Select matrix from acceptance 16 | as specified | both |
| T19 | COR fail | `Select.Any` with N = 0 | diagnostic | both |
| T20 | DRT | DrainSet Finish, DeferTo, Panic and cancel exits | exactly-once disposition | both |
| T21 | FI | backing retention for pending waits and selections at cancel | no early free | both |
| T22 | STR | ready claims and grants | no park or enqueue | both |
| T23 | SF | source-free consumers of every new declaration | parity | both |
| T24 | MEAS | signal broadcast of 10,000 waiters; channel throughput | recorded | Windows, Linux |
| T25 | DRT | poisoned grant to WithLock and WithLockUntil; Repair | released, cleaned once, Panic; Repair invoked | both |
| T26 | DRT | ready claim with a pending cancellation; cancellation arriving during a committing attempt (hooks) | observed before; committed value delivered | both |
| T27 | DRT | timer removal before frame and region reuse (hooks) | node gone first | both |
| T28 | DRT | concurrent setters; membership withdrawal on observe and cancel | one grant per cohort; rights withdrawn | both |
| T29 | DRT | grant as one transition against handoff, Direct Abandon and classification (hooks) | never half-delivered | both |
| T30 | DRT | retarget of a linked waiter racing publication (hooks) | no lost wake | both |
| T31 | DRT | DrainSet abandonment with owned inputs | each disposed once | both |
| T32 | DRT and STR | `Select.Any` all ready, none ready, Panic in the transfer, allocation counters | as specified; no extra allocation | both |
| T33 | COR | `check/async/select-any.buk` | parses and binds | both |
| T34 | DRT | child deadline expiry racing `Child.Cancel` under FailFast, both orders (FakeMonotonic and hooks) | first reason kept; FailFast only when the deadline won | both |

## Review surfaces

1. **Time and control.** Timer settlement, WithDeadline, Shield, entry plans,
   Checkpoint integration and clocks.
2. **Waitable, channel and selection protocols.** Grant and claim
   classification, cohorts, payload ownership and rotation.
3. **Evidence.** Determinism with fake time, matrix completeness, source-free
   parity and removal of the old routes.

## Greenfield

- **Adds:** timers, WithDeadline, Shield, runtime Mutex, Semaphore, Signal,
  Channel and selection.
- **Deletes:** recursive retries and poll loops, duplicate runtime mutex
  algorithms, Select allocation, `AllocationRejected` and silent loser discharge,
  with every caller migrated.
- **Keeps:** the `DeadlineOutcome` and `SendUntil` ownership shapes.

## Evidence

May add evidence to `std.async-core` and `std.bounded-n-way-selection`. The
selection row may reach `implemented` only after the native input rows of
Sprints 6–7.

## Exit and stop conditions

- **Landable boundaries.** After M1 (time and control), after M2
  (synchronization replaces the duplicate mutex algorithms) and after M3
  (channels). M4 completes the sprint.
- A P5–P7 counterexample, or a contradiction found under fake time, stops the
  sprint until the machinery contract is repaired.
- If fixed resource-array ownership is unavailable, `Select.Any` waits for its
  owner. The rest of the sprint still lands, and Any is recorded as a follow-up
  with its blocker.
