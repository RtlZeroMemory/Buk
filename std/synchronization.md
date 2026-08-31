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
Release discharges the admitted payload cleanup.

Paved APIs are callback-scoped:

```buk
mutex.WithLock(|change State state| { state.Count += 1; });
lock.WithRead(|State state| Observe(state));
lock.WithWrite(|change State state| Update(change state));
```

The declaration-shaped callback parameter is scoped and nonescaping by default;
its `[nonblocking]` ceiling also requires Direct execution. Success, typed
failure, and controlled exit release normally; typed failure does not poison.
Panic during exclusive
mutation runs the guard's static release cleanup and poisons before the
containment outcome is published. Read-only RwLock Panic does not poison solely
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

`Once[T]` is synchronized one-time initialization. Successful initialization
publishes to readers; typed initializer failure leaves it uninitialized for
retry; recursion panics. MutCell and CacheCell remain separate single-context
primitives.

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
direct and recursive lock cycles, Once retry/recursion, every invalid atomic
order/strength pair, lock-free fallback, raw-pointer rejection, volatile
confusion, and target LLVM mapping.

Shared ownership composes explicitly with synchronization:

```buk
use shared = Shared.Create(
    Mutex.Create(State { ... }),
    in: System,
);
use other = shared.Retain();
```
