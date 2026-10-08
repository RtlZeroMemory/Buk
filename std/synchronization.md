# Synchronization

This document owns blocking `Std.Sync` locks, guards, Once, atomics, poison,
and lock ordering. Suspending synchronization is owned by
[Runtime](runtime-async.md); memory-model law is in
[concurrency](../language/concurrency.md).

## Mutex and RwLock

Std.Sync.Mutex[T] and RwLock[T] are MoveOnly/MustDrop owners created by taking T.
They are Direct blocking primitives and project Blocking plus Thread use. Local
construction does not require T to cross. Mutex derives cross-context
Send/Share/Sync only when T: Send and the selected lock plan permits movement/
shared synchronization; RwLock additionally requires T: Share for concurrent
reads. Neither wrapper erases payload affinity, backing, provenance, or cleanup.
IntoInner consumes the lock and returns `InnerState.Healthy(T)` or
`InnerState.Poisoned(T)`; extraction never silently bypasses repair. Canonical
Release invokes the captured Discharge[T] exactly once, then reclaims stable
backing; IntoInner transfers the payload without invoking that policy.

Construction uses the following canonical outcomes (designed contracts;
implementation and source-free evidence are tracked separately):

```buk
export union LockCreateError { Allocation(AllocError), Native(i32) }
export struct MutexStartFailure[T] { Value: T; Error: LockCreateError; }
export union MutexCreate[T]
{
    Created(Mutex[T]),
    NotCreated(MutexStartFailure[T]),
}
export struct RwLockStartFailure[T] { Value: T; Error: LockCreateError; }
export union RwLockCreate[T]
{
    Created(RwLock[T]),
    NotCreated(RwLockStartFailure[T]),
}
```

Mutex.Create and RwLock.Create take T, `using Discharge[T] payloadDischarge`,
and `in storage: Allocator`, returning their respective construction outcome.
Once.Create takes the same policy/storage without an initial T and returns
`Once[T] fails LockCreateError`. Construction rejection returns the original T
without discharging it and destroys every partial native/backing allocation.
Stable owner and native user-memory backing use the selected allocator; OS
kernel resource acquisition is an explicit native operation, not permission
for malloc/HeapAlloc fallback. Captured provider lifetime/crossing contributes
to the lock contract.

Acquisition and callback APIs use Look self. Protected mutation is authenticated
inside the lock, not exclusive borrowing of the shared lock owner. Captured
no-op eligibility follows the stable-slot rule in [ownership](../language/ownership.md):
an initial capture-free callable does not prove future replacements harmless.
Once captures policy before initialization, including failed attempts/retries.

Paved APIs are callback-scoped:

```buk
mutex.WithLock(|change state: State| { state.Count += 1; });
mutex.WithLock(|change queue: Jobs| queue.Push(take job));
lock.WithRead(|state: State| Observe(state));
lock.WithWrite(|change state: State| Update(change state));
```

The declaration-shaped callback parameter is scoped and nonescaping by default;
its `[nonblocking]` ceiling also requires Direct execution. Every lock callback,
and Once's initializer, is invoked at most once, so it is a one-shot
`must_drop func take` parameter: it may consume and mutate captured caller
state, resource-owning captures included, and an unmarked closure widens into it. The
callee registers it for ordinary cleanup at entry (`use pending = take action;`),
before acquisition, and invocation consumes it. When ordinary access to a
poisoned lock panics before the callback runs, Panic cleanup releases the guard
first and then runs the callback's verified cleanup. Repair invokes its action
on poisoned state by design. When a Once is already Ready, GetOrInit runs its
initializer's cleanup without invoking it. None of these APIs takes a
Discharge parameter for the uninvoked callback. Success, typed
failure, and controlled exit release normally; typed failure does not poison.
Panic during exclusive mutation sets poison while exclusive ownership is held,
then runs the guard's static release/unlock cleanup, then publishes the
containment outcome. Read-only RwLock Panic does not poison solely
for observation. Trap is fatal to its declared domain and has no release or
in-process recovery promise.

Ordinary poisoned access panics with invariant context rather than adding
PoisonError to every signature. `Repair` is the explicit invariant-restoration
boundary; poison clears only on successful repair and remains on typed failure
or Panic.

```buk
match lock.IntoInner()
{
    .Healthy(value) => Use(take value),
    .Poisoned(value) => RecoverKnownBrokenInvariant(take value),
}
```

Mutex and write ownership are non-reentrant; provable same-lock recursion
diagnoses. RwLock has no implicit read-to-write upgrade: release, acquire write,
and revalidate. No portable fairness promise is made until an implementation
can honor it on every supported platform.

Advanced MutexGuard/ReadGuard/WriteGuard values are MoveOnly, MustDrop, NoSend,
NoSuspend, and backed by the lock. Protected views are backed by the guard and
end at consuming Release. CFG last-use accepts release-before-await and rejects
any live guard/protected view across await.

```buk
use guard = mutex.Lock();
guard.Value().Count += 1;
guard.Release();
await Next();
```

Lock-order analysis records stable typed edges and composes call summaries.
Private locks project to stable public abstract partitions only when downstream
analysis needs them. Definite self-recursion, proven cycles, potential dynamic
cycles, and unknown cases are distinct. Generalized LockSet/rank syntax remains
demand-gated.

`Once[T]` is synchronized one-time initialization. Only successful initialization
publishes Ready(T) to readers; partial T is never published. Typed initializer
failure or controlled Panic restores Empty and clears initializer identity before
unlock, permitting retry. Release invokes the captured Discharge exactly once
for Ready(T), zero times for Empty, including failed or retried attempts.
Recursion panics; Trap makes no recovery promise. MutCell and CacheCell remain
separate single-context primitives.

## Atomics

Atomic[T] is restricted by sealed compiler-owned AtomicValue; FetchAdd is
further restricted to AtomicInteger. Each operation accepts only its
operation-specific order type. CompareExchange strong returns Exchanged or
Mismatch with the observed value; weak additionally returns Spurious. The
compiler verifies the success/failure strength matrix.

AtomicValue and AtomicInteger are sealed/compiler-known; user implementations
are impossible. The initial domain is bool, fixed-width integers, and exact
target-valid usize/isize.

Atomic[T] is compiler-known MoveOnly/non-Copy; ownership transfer preserves atomic identity
and is rejected while any conflicting access/loan exists. For an admitted
AtomicValue, Atomic derives Send/Share/Sync only when the selected target/runtime
plan supports movement and shared atomic access. Raw pointers remain excluded.

```buk
let previous = counter.FetchAdd(1, order: .Relaxed);
ready.Store(true, order: .Release);
if ready.Load(order: .Acquire) { Use(data); }

let value = counter.Load(order: .Acquire);
counter.Store(value + 1, order: .Release);
```

Atomic operations carry Thread/synchronization and conservatively Blocking
effects because a selected non-lock-free plan may use an internal lock. A
verified IsAlwaysLockFree specialization removes Blocking; signal/real-time code
requires that proof. IsAlwaysLockFree is target compile-time truth, not a
universal promise. Safe atomic pointers and public fences are absent. Volatile
remains separate device/observable access.

## Compiler and evidence

HIR/MIR retain blocking acquire, callback boundary, guard/release, poison and
repair transitions, read/write mode, Once publication, atomic operation/order,
and abstract lock identity. CodegenReady verifies native plans and exact LLVM
ordering; LLVM cannot infer synchronization from names or erase it.

Tests cover forgotten/live guards, backed view escape, await liveness,
reentrancy, typed failure, Panic poison/repair, read/write poison distinction,
direct and recursive lock cycles, Once typed-failure/Panic retry, empty cleanup
and recursion, every invalid atomic
order/strength pair, lock-free fallback, raw-pointer rejection, volatile
confusion, and target LLVM mapping.

Shared ownership composes explicitly with synchronization. First match the
MutexCreate outcome: transfer the Created lock into Shared.Create, or handle
NotCreated with its returned payload. Do not wrap the construction outcome
itself as though it were a successfully acquired lock. Shared.Retain creates
another owner only when the application requires shared identity.
