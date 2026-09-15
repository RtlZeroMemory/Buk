# Standard Library Runtime and Async

This document owns public Runtime APIs. Language semantics are in
[async execution](../language/async-execution.md).

Foundation contains Scope[E], Child[T,E], Operation[T], ExternalCompleter[T],
Supervisor, ServiceHandle[E], IoBuffer, bounded Channel with Sender/Receiver,
Semaphore, ManualResetSignal, domain-typed monotonic deadlines,
BlockingExecutor, and deterministic select. There is no universal
Task/Future/Poll/Pin.

`RuntimeHost.Run` is the production generative containment boundary. It takes
explicit RuntimeConfig, bounded frame/queue capacity, storage, and a
nonescaping one-shot callback; owned server state may transfer in, while no
Runtime[C] or domain-bearing value escapes.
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
`RuntimeConfig.Create` rejects zero/unsupported worker, queue, frame, or
per-frame byte capacity. It also rejects queue capacity below frame capacity
and a `frameBytes` stride that is not a multiple of the admitted 16-byte frame
alignment. Slice 4 admits at most 1,048,576 queue entries, frame slots, and
bytes per frame.
It also requires a nonzero continuation `frameCapacity` and `frameBytes`
ceiling. These are distinct from runnable queue capacity: frame capacity bounds
simultaneously live stackless computations, while frame bytes bounds each
compiler-laid-out continuation. Queue capacity must be at least frame capacity,
which makes the one-ready-entry-per-live-frame invariant sufficient to prevent
a lost wakeup. Slice 4 admits exactly one runtime worker; broader worker topology
belongs to Runtime core.
RuntimeRunError keeps pre-callback allocation failure distinct
from Body(E), a cleanup-complete runtime Capacity outcome, and a cleanup-complete
Panicked(i32). The current panic payload is the admitted native report code; a
richer panic-report owner is not part of Slice 4. The
Capacity outcome distinguishes exhausted frame slots from a continuation larger
than `frameBytes`. RuntimeHost requests cancellation, drains all active frames,
and runs their ordinary cleanup before returning it. Trap terminates the fatal
domain instead of becoming RuntimeRunError.

Before invoking the body, RuntimeHost allocates one checked block containing the
entire aligned `frameCapacity * frameBytes` pool followed by
`queueCapacity * pointerBytes` ready-queue storage from the caller-selected
`in:` storage. Size overflow or allocator failure is
`RuntimeRunError.Start(AllocError)`.
The current admitted targets require at most 8-byte retained-value alignment.
The verified RuntimePrimitivePlan carries a 16-byte pool alignment ceiling;
allocation base and every frame stride satisfy it, and CodegenReady rejects a
larger Suspending frame with ABI018 before LLVM.
Suspension never allocates: every state machine occupies one pool slot until it
is terminal, and rescheduling reuses that slot. There is no hidden System
fallback or retained native stack.

```buk
union ServerRunError
{
    Config(RuntimeConfigError),
    Runtime(RuntimeRunError[ServeError]),
}

func RunServer(in storage: Allocator) fails ServerRunError
{
    let config = RuntimeConfig.Create(
        workers: 1,
        queueCapacity: 1024,
        frameCapacity: 1024,
        frameBytes: 2048,
    ) catch { error => fail .Config(error), };
    return RuntimeHost.Run(
        config,
        |runtime| await Serve(runtime),
        in: storage,
    ) catch { error => fail .Runtime(error), };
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

`Child[T,E].Join(take self): ChildOutcome[T,E] suspends` transfers that one
outcome. `DeferToScope` uses that child's concrete success-discharge thunk and
leaves an ordered typed-E status in `ScopeOutcome[E]`; observed slots become
explicit Observed markers, so no value is duplicated. Fail-fast
requests sibling cancellation after the first non-completed outcome and drains;
collect-all lets all children finish. Both publish each outcome exactly once.
Capacity rejection returns the unstarted closure. Scope, Spawn, Channel, Select,
and Deadline APIs always name policy, capacity/storage, and ownership. The
compiler supplies a no-op `Discharge[X]` only when X carries no semantic
obligation; otherwise the caller provides the domain-named policy. Scope uses
`Discharge[ScopeEvent[E]]` and each child uses `Discharge[T]`.

Cancellation is structured control, observed at await, and complete only after
terminal drain. Nested matching-domain deadlines use the earlier value;
shielding is explicit. DeadlineElapsed is distinct from cancellation, typed
operation failure, and trap.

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

Supervisor owns long-lived services. ServiceHandle cannot outlive it. Stop
requests cancellation and drain. No global supervisor.

`ServiceHandle[E]` is MoveOnly and MustDrop. `Stop(take self) fails E suspends`
consumes it, requests cancellation, drains terminal work, and owns failure; its
Direct infallible cleanup performs abandonment-safe containment only. Supervisor
contains child Panic after controlled cleanup. Trap terminates its declared
fatal domain and is not converted into a continuing runtime outcome.

Awaitable byte IO uses registered IoBuffer:

    use buffer = IoBuffer.Register(capacity: 65536, io: runtime.Io(),
        in: arena);
    let raw: Operation[Result[usize, SocketError]] = socket.BeginRead(buffer);
    let completion = await raw;
    let count = try completion;

It holds backing loans and blocks invalid reset/rewind/cleanup/transfer.

Select uses source-order ready priority or explicit rotation. Once a winner is
ready, losers are cancel-requested and every still-undrained loser Operation
plus its retained loans transfers into a MoveOnly/MustDrop `DrainSet`; the
winner is observable immediately. `DrainSet.Finish(take self)` waits for
terminal drain. `DeferTo` or its cleanup transfers the whole obligation to
authenticated Scope/Runtime containment when backing permits. Storage is explicit.
The initial signature-level surface is `Select.Two` over two Operation values;
`Receiver.BeginReceive` adapts a channel receive into that same owned operation
model. It captures one generic reviewed `Discharge[T]` provider per result type;
simultaneously completed losers and both values on deadline expiry drain through
those policies. Compiler no-op synthesis is limited to obligation-free types.
DeadlineElapsed remains a separate outcome. Select storage allocation rejection
returns both unconsumed Operation owners and the AllocError.
`Select.TwoAndDrain` is the optional strict drain-before-return convenience; it
is never the only Select behavior.

```buk
match await Select.Two(take firstFileOperation, take secondFileOperation, deadline,
    runtime: runtime, in: arena,
    firstDischarge: closeFile, secondDischarge: closeFile,
)
{
    .Selected { Outcome: .First(file), Draining } =>
    {
        UseFirst(take file);
        await Draining.Finish();
    },
    .Selected { Outcome: .Second(file), Draining } =>
    {
        UseSecond(take file);
        Draining.DeferTo(change scope);
    },
    .Selected { Outcome: .DeadlineElapsed, Draining } =>
    {
        TimedOut();
        await Draining.Finish();
    },
    .AllocationRejected { First, Second, Error } =>
        RecoverSelect(take First, take Second, Error),
}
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
Receive cancellation before dequeue leaves the queue unchanged; if dequeue
wins, containment delivers the message or invokes the captured discharge
policy. `Drain` requires a scoped no-panic/no-trap consumer so remaining ownership cannot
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

```buk
match sender.TrySend(take message)
{
    .Sent => { }
    .Full(message) => RetryLater(take message),
    .Closed(message) => HandleClosed(take message),
}
```

```buk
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
capacity. ManualResetSignal owns explicit Set/Reset/Wait semantics and carries
no message ownership. Raw condition variables and an auto-reset duplicate are
absent from the paved surface.

```buk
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
Worker topology is configuration. BlockingExecutor uses the RuntimeConfig queue storage
preallocated before the runtime callback; Run itself does not allocate. It
returns Submitted Operation data or the unstarted closure on capacity rejection.
Arbitrary blocking work is never force-interrupted: cancellation requests and
then drains through captured `Discharge[Result[R,E]]`. Native async never
falls back.

No async destructor/defer await. Finish/Stop is explicit consuming behavior.
Runtime producers implement the one language Iterator protocol. `await for`
maintains at most one pending Next and cancel-drains it on early exit; Direct
producers use the same protocol without scheduler machinery.

Shared immutable state uses retained Shared claims. Shared mutation composes
`Shared[Std.Runtime.Mutex[T,C]]` or a Service owner; Shared itself never locks. Refcount
overflow panics before wrap. Control-block allocation occurs only through
`Shared.Create(..., in: storage)`.

```buk
use scope = Scope[AppError].Create(
    runtime.Workers(), .FailFast, capacity: 3, in: arena,
);
use profile = match scope.Spawn(|| GetProfile())
{
    .Started(child) => child,
    .Capacity { Work } => fail StartRejected(take Work),
};
use activity = match scope.Spawn(|| GetActivity())
{
    .Started(child) => child,
    .Capacity { Work } => fail StartRejected(take Work),
};
use permissions = RequireStarted(scope.Spawn(|| GetPermissions()));
let profileOutcome: ChildOutcome[Profile,AppError] = await profile.Join();
let activityOutcome: ChildOutcome[Activity,AppError] = await activity.Join();
let permissionsOutcome: ChildOutcome[Permissions,AppError] =
    await permissions.Join();
for event in (await scope.Finish()).IntoEvents() { Observe(event); }
```

Collect-all can defer observation into the preallocated ordered stream:

```buk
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
        .Observed { Index } => ConfirmObserved(Index),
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
Blocking/unknown Direct calls require explicit BlockingExecutor policy where
worker blocking is banned.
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

STD-SELECT-N-001 accepts a future Select.Any over a homogeneous owned
[Operation[T]; N]. The same Select owner retains Two for independently typed
heterogeneous inputs; no Three/Four arity catalogue is added. Operation.Map
remains excluded. Producers may explicitly model one event sum; ordinary
suspending APIs still return semantic values and only split-phase APIs yield
Operations. All APIs retain the concrete Runtime[C] domain and current explicit
StorageDestination/captured Discharge contract.

Any evaluates its input array once and uses bounded admitted storage. On
call entry it owns every input; successful registration/commit is a later boundary. Lowest source index wins among ready
operations; ready completion is checked before deadline at that decision point.
A zero-length input diagnoses when statically known (N must be positive).
The outcome carries winner index/value or deadline, plus one DrainSet owning
every loser and its payload-disposal policy. Cancellation requests loser
cancellation; surviving containment drains before backing can close.

Before successful registration/commit, allocation/admission rejection returns the intact operation array
in typed rejection data. The callee must return those owners on a pre-commit rejection edge. No
AllocError-only failure may strand or silently cancel consumed inputs. Resource array transfer and partial failure require
ordinary ownership proof. DrainSet is not itself a default Discharge[T];
it retains the selected payload policy. Finish/DeferTo use the existing drain
contract and cannot be replaced by an unproved generic Drain method.

Deliver after real Operation/ExternalCompleter and Scope containment, before
the first N-source Beacon case. Acceptance covers simultaneous readiness,
source priority, deadline ties, N=one, N=zero rejection, allocation rejection,
typed result payloads, cancellation/Panic and exactly-once loser disposition on
supported native targets and source-free consumers.
