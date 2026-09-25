# Standard Library Runtime and Async

This document owns public Runtime APIs. Language semantics are in
[async execution](../language/async-execution.md).
[Runtime machinery](runtime-machinery.md) owns accepted internal protocols and
[Foundation](foundation-api.md) the declaration inventory. AT1 accepts the target
design; capability ledgers retain the actual implementation/evidence status.

Foundation contains Scope[E], Child[T,E], Operation[T], ExternalCompleter[T],
Supervisor, ServiceHandle[E], IoBuffer, bounded Channel with Sender/Receiver,
Semaphore, ManualResetSignal, domain-typed monotonic deadlines,
BlockingExecutor, and deterministic select. There is no universal
Task/Future/Poll/Pin.

`RuntimeHost.Run` is the production generative containment boundary. It takes
explicit RuntimeConfig, bounded task/frame and provider capacity, storage, and a
nonescaping one-shot callback; owned server state may transfer in, while no
Runtime[C] or domain-bearing value escapes. Operation, Executor and IoAuthority
retain this host relation even without C in their nominal type spelling;
aggregates, closure captures and result/error wrappers do not erase it.
Executable `Main` must be Direct after specialization. It calls RuntimeHost to
run genuinely suspending work; process startup never supplies an implicit host,
frame pool, queue, or storage policy.
RuntimeHost entry is non-reentrant: code executing in a RuntimeHost resume
context cannot enter another host, even through a Direct helper.
The host captures `Discharge[RuntimeHostBody[C,R,E]]`: startup failure before invocation uses it, while invocation
commits the callable owner. The no-op is inferred only for an
obligation-free environment.
The declaration-shaped body parameter uses the expected callable contract;
pre-entry rejection calls the selected Discharge method directly. The repeated
`RuntimeHostBody` alias names that same policy payload and does not hide a relay.

The currently admitted `Scope.Spawn` closed-work path accepts concrete struct
capture environments with Direct execution. That work completes synchronously
inside Spawn; its later Child Join observes the completed result. Borrowed and
consumed captures retain ordinary lifetime and retirement checks. This bounded
path does not establish the planned suspending Scope/Child scheduler or complete
Runtime ownership/outcome support.
The current bounded single-worker continuation and Direct Spawn path are
implementation evidence limits, not the final scheduled-child design. The
owning frame/scope slices replace those routes and migrate callers together.

RuntimeConfig has positive workers/frameCapacity/frameBytes; extra workers
require explicit workerStackBytes. Operation and registration capacities may
be zero to disable those capabilities. Blocking worker/stack/job counts must
be consistently disabled or valid. Explicit fileProvider selects Disabled,
Blocking, WindowsOverlapped or LinuxIoUring. Windows file submission requires
the configured BlockingExecutor; LinuxIoUring has one dedicated host-owned
pump with uringTickets/uringStackBytes. No provider is an ambient fallback.
queueCapacity is removed: one intrusive ready link per task gives the bound.
All size, alignment and target-limit arithmetic is checked before startup.

Host startup preallocates backing and creates all threads/drivers transactionally.
Failure discharges the uninvoked body and rolls back acquired resources.
RuntimeRunError separates Start(RuntimeStartError), Body(E), Cancelled(reason),
cleanup-complete Capacity and Panicked. Start distinguishes Allocation, Platform and Unsupported.
Trap is fatal. No user body runs on a partially initialized host.

Tasks reserve their whole specialized frame demand before starting, including a
typed root envelope even for Direct spawned work. Completed unobserved results
retain one root slot and credit. Cyclic/open dispatch needs SpawnBudgeted or an
explicit host rootFrames budget. Overrun drains and cancels only that task with
FrameBudget; bounded tasks cannot exhaust frames in nested calls. Root admission
or overrun becomes host Capacity: `FrameSlotsExhausted` when root admission
cannot reserve its demand, `FrameTooLarge` when a slot or dynamically
dispatched frame exceeds frameBytes, and `RootFrameBudget` when a budgeted root
exceeds rootFrames. Zero, above-host-capacity or below-known-finite-demand
budgets reject before admission commitment. Spawn/Start return Work; Run
discharges its taken uninvoked body with bodyDischarge. There is no hidden heap or hostwide nested capacity failure. [Machinery](runtime-machinery.md#2-bounded-storage-and-admission)
owns the demand/layout and reservation equations.

```rust
// Buk design example. Serve and the error type belong to the application.
func RunServer(in storage: Allocator) fails ServerRunError
{
    const ConnectionLimit: usize = 1024;
    const FrameLimit: usize = 4096;
    const FrameStride: usize = 4096;
    let config = RuntimeConfig.Create(
        workers: 1, frameCapacity: FrameLimit, frameBytes: FrameStride,
        handleCapacity: ConnectionLimit,
    ) catch { error => fail .Config(error), };
    return RuntimeHost.Run(config, |runtime| try await Serve(runtime), in: storage)
        catch { error => fail .Runtime(error), };
}
```

`Scope[E]` shares only the child failure type. Each generic `Spawn[T]` admits a
different result T and returns `Child[T,E]`; the scope stores a bounded erased
child record whose concrete completion and generic `Discharge[T]` thunks are fixed
at spawn. This is a compiler-emitted closed slot plan, not a public `erased`
object, hidden heap allocation, reflection, or user-authored result union. It
preallocates named capacity/storage, captures a scope-event
discharge policy, and uses a named fail-fast or collect-all policy. Child is
MoveOnly, scope-tied, nonescaping, and consumed once by Join or DeferToScope.
Terminal outcomes distinguish Completed, Failed, Cancelled(reason), and
Panicked. Trap is fatal to the declared trap domain and is never materialized as
a resumable child outcome.

Child.Join consumes one ChildOutcome. Scope capacity bounds live slots:
Join frees its slot; DeferToScope transfers observation to a deferred event.
Success T is discharged on a legal lane, while E/status is retained in the
scope. Next/TryNext/BeginNext consume events in completion-publication order
and free their slots. There is no duplicate Observed event for joined children.
Indices are reusable positions, not permanent task identities. Next returns
None when no deferred child's event is pending or undelivered. Live joinable
children do not keep it waiting, because their events exist only after a
later DeferToScope. It does not close a reusable scope.

Finish closes spawning, drains and returns only still-undelivered events in
queue order. FailFast closes admission on the first non-completed outcome and
requests sibling cancellation; CollectAll lets siblings continue. Both retain
secondary failures. Spawn returns unstarted Work on Capacity (Slots, Frames,
FrameBytes) or Closed. SpawnBudgeted states the task's depth ceiling. A
committed child or service body is always invoked on its home lane, even when
cancellation arrives before its first turn. Cancellation is observed at its
first suspension point, so its captures leave through ordinary body cleanup.
Child.Index reports the child's slot index until Join/DeferToScope, matching
its deferred event's Index.
Scope captures Discharge[ScopeEvent[E]] and each child Discharge[T]; no-op
synthesis is restricted to obligation-free payloads. Scoped captures retain
ordinary borrowing, crossing and disjointness proofs until drain.

Scope's stable control backing and child observation records have projected
retained-backing/access relations. A Child does not keep a whole-scope Change
loan alive and prevent later Spawn/Defer. One active event consumer retains the
event partition; a second BeginNext fails DirectionBusy. Finish/Abandon requires
all external Child/event-consumer handles to have been settled or transferred
first. ScopeOutcome owns the backing of the events it returns through iteration
and discharge; consuming Scope does not leave a dangling iterator.

Cancellation is structured control, observed at await, and complete only after
terminal drain. Runtime.WithDeadline(deadline, action) supplies the previously
implicit lexical deadline boundary. It invokes the committed one-shot action
once, combines matching-domain deadlines by earliest value, and checks time at
entry, real suspension boundaries and exit. Expiry requests structured
CancellationReason.DeadlineElapsed. Children/services capture the effective
deadline value at admission. Leaving the boundary removes its timer contribution
but does not clear cancellation that already latched.

Shield invokes its action once and masks task cancellation observation while
active. Requests still latch, including a WithDeadline nested inside Shield.
Only the outermost shield exit observes a pending request; explicit Until
timeouts inside it can still return typed DeadlineElapsed. Both boundaries
are suspends always, including for a Direct action, but cannot preempt a Direct
loop. FrameBudget still forces drain; shielding cannot suppress resource
exhaustion. Their authenticated entry plans prevent a caller-side poll from
skipping the promised mask/action entry. When cancellation wins at their unmasked exit, the captured
outcomeDischarge owns R/E before propagation. A host root cancellation returns
RuntimeRunError.Cancelled after drain (FrameBudget retains its Capacity case).
DeadlineOutcome.DeadlineElapsed is timeout data, distinct from this control,
typed failure and trap. Timer expiry marks an Until wait due; its consumer
checks ready/committed work before choosing timeout, so a timer callback cannot
revoke an already-granted permit or reverse Select's ordered scan.

Operation/ExternalCompleter provide one-shot split completion. Completion may
be inline/later. Duplicate completion is misuse; cancellation is request-only;
storage/loans live to terminal state. Domain failure uses
Operation[Result[T,E]] data and adapters may try it.

`Operation[Result[T,E]]` is permanent public semantics, not temporary async
lowering. Operation completion is data and Result is outcome data. Only
`try completion` deliberately converts it to typed failure control and owns any
required Result consumption;
changing this public surface to failure control is an API break.

Operation is MoveOnly/MustDrop. Await and CancelAndDrain are consuming terminal
paths. Direct infallible Abandon transfers completion responsibility and every
pending loan to the Runtime containment owner; it never treats request as drain
or releases backing early.

Supervisor owns bounded long-lived services. Start/StartBudgeted return
Started or unstarted Work on Capacity/Closed. Each service has its concrete E
and Discharge[ServiceEvent[E]], without universal error boxing. ServiceHandle
cannot outlive its supervisor. Stop consumes it, cancels/drains, and returns
the typed ServiceEvent[E]. Unobserved events use the captured policy; Finish
drains every service. There is no automatic restart or safe detach. Panic is
contained after cleanup; Trap is fatal. Direct cleanup transfers containment.

Movable IO Operations own their IoBuffer. Start rejection returns that buffer;
terminal completion returns it with Result/status even after cancellation or
partial completion. Byte-count requests use IoTransferError[E] with Cause and
Progress: Some(n) is an exact documented prefix, None means unknown progress.
Returning a buffer does not promise that a failed write transmitted zero bytes.
IoBuffer's public extent is initialized memory; only documented receive progress
identifies fresh data. Registered means stable backing, not OS page pinning.
Paved suspending IO may borrow registered backing, with a request core embedded
in its stable callee frame and a retained caller loan through native drain.
It cannot escape as a movable Operation borrowing a temporary. Conflicting
access, reset/rewind, movement and cleanup remain forbidden until drain.

Select.Two consumes heterogeneous Operations and returns SelectResult[A,B]
with Outcome and DrainSet[A,B]. Inputs are checked in source order (or explicit
rotation); a successful ready observation/claim wins before an elapsed deadline
at that scan. This is not a global atomic snapshot. Only in-flight completion
losers are cancel-requested. Unclaimed claim/grant losers return live, preserving
queue position. Terminal losing values are retained rather than silently lost.

DrainSet.Finish returns `(Option[LoserOutcome[A]], Option[LoserOutcome[B]])`;
the winning side is None, both sides exist on deadline. LoserOutcome is
Completed(T), Unclaimed(Operation[T]), Cancelled(reason) or Panicked.
Finish waits for native completion where necessary. TwoAndDrain returns winner
and losers after that wait. A nonterminating loser can delay Finish but not
winner observation. DeferTo/cleanup transfers records, loans and policies into
authenticated containment. Discharge applies to that relinquished observation,
cancellation/failure exits and shutdown, not ordinary Finish.

Two and positive static-N Any reuse existing records plus inline loser storage.
There is no extra allocator argument or AllocationRejected variant. Input
operation admission failures remain explicit at their own start boundary.

```rust
// Buk design fragment; handlers own application-specific result disposition.
let selected = await Select.Two(take first, take second, deadline,
    runtime: runtime, firstDischarge: disposeFirst, secondDischarge: disposeSecond);
ConsumeWinner(take selected.Outcome);
let (firstLoser, secondLoser) = await selected.Draining.Finish();
HandleFirstLoser(take firstLoser);
HandleSecondLoser(take secondLoser);
```

Channels are bounded and create one explicit domain-typed Sender/Receiver
endpoint model using a Runtime[C]. Creation captures a reviewed generic
`Discharge[T]` that is Direct/infallible/noalloc/no-panic/no-trap; it is the legal
terminal disposition for an uncommitted/dequeued MustDrop payload when
cancellation diverges from the caller. Direct await sugar is admitted only
when that policy is available. The compiler supplies the implicit no-op
discharge for T with no MustDrop/resource obligation, preserving the paved
`Channel.Create[T,C](capacity:, runtime: runtime, in: storage)` call.
Obligation-bearing T adds an explicit reviewed `discharge:` argument.
Send moves ownership; SendError[T] owns T on every non-commit failure.
TrySend returns Sent, Full(T), or Closed(T). Receive returns None only
closed-and-drained. SendBlocking is explicitly Blocking and never uses a hidden
pool. Retain is the one explicit multi-producer endpoint claim; last-sender
close and receiver Finish are visible.

For MustDrop T, channel cleanup may close transport state but cannot abandon
queued items. `Drain(change self, consumer)` or receiver completion transfers all
items under a reviewed Direct infallible panic-free/trap-free policy before Finish;
otherwise consuming close is rejected. A pending send owns T until enqueue
commit, returned failure, or terminal drained transfer to runtime containment.
Receive is claim-kind: it dequeues only when its consumer/selector commits.
Cancellation before claim leaves the queue unchanged; after claim the chosen
result owner retains the message, or explicit abandonment discharges it. `Drain` requires a scoped no-panic/no-trap consumer so remaining ownership cannot
be stranded.

SendUntil returns the message in its DeadlineElapsed variant; WithLockUntil,
ReceiveUntil, AcquireUntil, and WaitUntil likewise accept only their owning
Runtime[C]'s Deadline[C]. Timeout remains typed policy data, never cancellation.

The shared result is `DeadlineOutcome[T] { Completed(T), DeadlineElapsed }`.
WithLockUntil returns `DeadlineOutcome[R] fails E`; ReceiveUntil returns
`DeadlineOutcome[Option[T]] fails ReceiveError`; AcquireUntil returns
`DeadlineOutcome[Permit[C]]`; WaitUntil returns `DeadlineOutcome[Unit]`.
SendUntil returns `SendUntil[T] { Sent, DeadlineElapsed(T) } fails SendError[T]`
because deadline expiry before commit must return T. Deadline failure wrappers
are not alternate APIs. Untimed operations and split-phase
`Operation[Result[Option[T],ReceiveError]]` retain their separate meaning.

```rust
match sender.TrySend(take message)
{
    .Sent => { }
    .Full(message) => RetryLater(take message),
    .Closed(message) => HandleClosed(take message),
}
```

```rust
await mutex.WithLock(|change state: State| { state.Count += 1; });
```

Std.Runtime.Mutex[T,C] is a MoveOnly/MustDrop payload owner. Local construction
does not require T: Send; crossing derives conditionally from payload/runtime
facts. It has explicit Create, poison-tagged IntoInner, Release, and
successful-only Repair.
Create takes T, `using Runtime[C] runtime`, `using Discharge[T] payloadDischarge`
and `in storage: Allocator`, returning RuntimeMutexCreate[T,C]. Created owns
Mutex[T,C]; NotCreated owns RuntimeMutexStartFailure[T] with Value:T and
Error:Std.Sync.LockCreateError. It shares the stable backing, rejected ownership
and captured-policy law of [synchronization](synchronization.md). IntoInner
returns Std.Sync.InnerState[T]. These are target contracts, not current support
claims.
Waiting may suspend, but its acquired callback is signature-level scoped
nonblocking, Direct, nonescaping, and cannot await. Cancellation is observed
before acquisition or after the critical section. If acquisition wins the
cancellation race, the runtime releases or enters the callback according to the
terminal state; no lock/waiter remains abandoned. Typed failure does not poison;
Panic during exclusive mutation sets poison while exclusive ownership is held,
then releases/unlocks, then publishes containment. Trap
makes no in-process recovery promise. Blocking Std.Sync locks are owned by
[synchronization](synchronization.md) and never selected ambiently.

Semaphore Permit is MoveOnly/MustDrop and suspension-safe. It may cross await
when runtime/crossing facts permit; Direct infallible noalloc cleanup releases
capacity. ManualResetSignal.Set grants all currently registered waiters; Reset never
revokes that earlier grant. Retained immutable cohorts implement this without
wrapping epochs. Signal carries no message ownership. Raw condition variables and an auto-reset duplicate are
absent from the paved surface.

```rust
await mutex.WithLock(
    |change state: State|
    {
        state.Apply(update);
    },
);

// rejected: the critical callback must be Direct
await mutex.WithLock(|change state: State| { await SlowOperation(); });

use permit = await semaphore.Acquire();
await Process();
```

Semaphore[C].Create states initial/maximum capacity; Acquire is untimed and
AcquireUntil accepts only Deadline[C]. ManualResetSignal[C].Create states its
initial set state and Wait/WaitUntil share that same domain.

Both constructors name `in storage: Allocator` for stable owner/waiter backing.
Semaphore.Create fails SyncError with cases ZeroMaximum, InitialAboveMaximum,
Allocation(AllocError), and Native(i32); Native reports only an actual failed
native initialization. ManualResetSignal.Create fails AllocError. Runtime[C]
does not provide an ambient allocator.

An unavailable permit, full/empty channel or unset signal remains pending
across arbitrarily many logical scheduler turns with a fixed admitted waiter/
frame bound. Recursive retries, accumulated continuations and native worker
blocking do not implement suspension. Cancel request retains all backing until
terminal drain; uninterruptible external activity remains an owned obligation.
Select may reveal a winner while DrainSet still retains a nonterminal loser.

NoSend means a value cannot relocate to another execution context; it does not
by itself imply native-thread affinity. ThreadLocal means actual OS-thread
affinity and may cross suspension only when the runtime guarantees resume on
that same native thread. A NoSend value may survive local suspension when its
execution context is preserved. Explicit cross-context spawn requires Send.
Worker topology is configuration. Local preserves context/native thread; Workers
may cross before invocation and then fixes the home lane. BlockingExecutor has
its own configured job storage/threads. Run does not allocate; it captures both
uninvoked Work and result/error discharge and returns Submitted or unstarted
Work on Capacity/Disabled. Queued cancellation can prevent invocation; running
work must return before storage releases.
Arbitrary blocking work is never force-interrupted: cancellation requests and
then drains through captured `Discharge[Result[R,E]]`. Native async never falls back; an explicitly selected audited provider pump
may isolate potentially blocking native submission, not arbitrary user work.

No async destructor/defer await. Finish/Stop is explicit consuming behavior.
Runtime producers implement the one language Iterator protocol. `await for`
maintains at most one pending Next and cancel-drains it on early exit; Direct
producers use the same protocol without scheduler machinery.

Shared immutable state uses retained Shared claims. Shared mutation composes
`Shared[Std.Runtime.Mutex[T,C]]` or a Service owner; Shared itself never locks. Refcount
overflow panics before wrap. Control-block allocation occurs only through
`Shared.Create(..., in: storage)`.

```rust
use scope = Scope[AppError].Create(
    runtime.Workers(), .FailFast, capacity: 3, in: arena,
);
use profile = match scope.Spawn(|| GetProfile())
{
    .Started(child) => child,
    .Capacity { Work, Limit } => fail StartRejected(take Work, Limit),
    .Closed { Work } => fail StartClosed(take Work),
};
use activity = match scope.Spawn(|| GetActivity())
{
    .Started(child) => child,
    .Capacity { Work, Limit } => fail StartRejected(take Work, Limit),
    .Closed { Work } => fail StartClosed(take Work),
};
use permissions = RequireStarted(scope.Spawn(|| GetPermissions()));
let profileOutcome: ChildOutcome[Profile,AppError] = await profile.Join();
let activityOutcome: ChildOutcome[Activity,AppError] = await activity.Join();
let permissionsOutcome: ChildOutcome[Permissions,AppError] =
    await permissions.Join();
for event in (await scope.Finish()).IntoEvents() { Observe(event); }
```

Collect-all can defer observation into the bounded completion-order stream:

```rust
use scope = Scope[AppError].Create(
    runtime.Workers(), .CollectAll, capacity: 2, in: arena,
);
use first = RequireStarted(scope.Spawn(|| First()));
use second = RequireStarted(scope.Spawn(|| Second()));
first.DeferToScope();
second.DeferToScope();
for event in (await scope.Finish()).IntoEvents()
{
    match event
    {
        .DeferredCompleted { Index } => ConfirmCompleted(Index),
        .DeferredFailed { Index, Error } => Report(Index, take Error),
        .DeferredCancelled { Index, Reason } => ReportCancel(Index, Reason),
        .DeferredPanicked { Index, Report } => ContainPanic(Index, Report),
    }
}
```

Scope owns spawned work; a Child is a one-use scope-tied observation handle.
Finish consumes and drains Scope[E]. `Channel.Create[T,C](capacity:,
runtime: runtime, in: storage)` for ordinary payloads, with explicit
`discharge:` for obligation-bearing payloads, deterministic Select,
domain-typed monotonic Deadline, Supervisor.Start, and BlockingExecutor.Run are the single
bounded server surfaces and inherit the ownership/cancellation rules above.

Foreign one-shot completion uses Operation/ExternalCompleter; terminal drain
releases retained buffer/context loans. Synchronous non-retained callbacks are
noalloc scoped calls. Retained callbacks own stable `in:` storage and a
Registration. Foreign-thread entry uses ordinary crossing/affinity checks.
Blocking/unknown Direct calls require explicit BlockingExecutor or selected
audited native-provider pump policy where worker blocking is banned.
The runtime ties each ExternalCompleter to one Operation owner and verifies one
Complete or post-terminal-drain Abandon transition. Registration failure,
cancellation races, duplicate callbacks, and a callback that never fires cannot
silently drop producer authority or release backing early.

Synchronous logging may consume FormatExpr before capture loans end. Queued or
async logging accepts an owned record/String or independently owned capture
packet; a borrowed formatting expression cannot cross await.

Every runtime mutex, channel, semaphore, signal, select, and operation timeout
uses the Runtime's MonotonicClock domain. Duration overloads capture a deadline
at operation start. Synchronization never consults SystemClock or a local zone.

## Bounded N-way selection

STD-SELECT-N-001 accepts Any over homogeneous `[Operation[T]; N]`, N positive.
Two remains the heterogeneous surface; no Three/Four family or Operation.Map.
Any evaluates the array once and owns each input. Static inline subscriptions
and `[Option[LoserOutcome[T]]; N]` results preserve source-index order with no
extra allocation or input-array admission failure. Zero N diagnoses. Lowest
source index wins an identical ready scan; explicit rotation changes the start.
Only pending completion losers cancel; unclaimed inputs return live. Captured
payload discharge is retained for DeferTo/abandonment, never silently used by
Finish. Native/source-free evidence includes one/zero N, ready/deadline ties,
resource-array partial transfer, cancellation/Panic and exactly-once disposition.

[The implementation plan](../roadmap/async-threading-machinery-proposal-plan.md)
places this after real operations and containment. Existing bounded compiler
tests are not production-runtime or platform qualification. Each implementation
slice replaces its old owner, migrates callers, and records actual behavioral,
negative, boundary, race, cleanup and source-free evidence before export.
