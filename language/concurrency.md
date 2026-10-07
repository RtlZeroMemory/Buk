# Concurrency and Memory Model

This document owns crossing facts, safe data-race law, happens-before,
structured native-thread rules, synchronization boundaries, atomics, and
honest nonclaims. Concrete APIs are in [native threading](../std/native-threading.md),
[synchronization](../std/synchronization.md), and
[Runtime](../std/runtime-async.md).

Safe Buk prevents conflicting non-atomic concurrent access, unsynchronized
mutable aliasing, cross-context use-after-free, affine ownership loss, escaped
lock guards, and hidden detached work. It does not promise freedom from logical
races, arbitrary deadlocks, starvation, livelock, priority inversion,
distributed races, unsafe/foreign races, or incorrect application invariants.

## Crossing facts

- Send: an ownership claim may transfer to another execution context.
- Share: immutable observation may coexist across contexts.
- Sync: a type provides safe synchronized shared mutation; Sync implies Share.
- ThreadLocal: a value has actual native OS-thread affinity and may cross a
  suspension only under a same-thread-resume guarantee.
- NoSuspend: a value cannot remain live across a suspension point, independent
  of Send/NoSend.
- NoSend: independent relocation to another execution context is forbidden;
  local suspension remains possible when that context is preserved.

Send and Share are independent. Crossing derives structurally from fields,
ownership and cleanup, backing/provenance, generics, captures, resources,
pending operations, capabilities, FFI treaties, and trusted primitives. Names
prove nothing. Ordinary code cannot write unsafe conformance Send/Share/Sync; facts
that require trust live behind authenticated platform/FFI boundaries.

Scoped crossing is relational. A borrowed value may enter a scoped child when
its backing owner outlives the child, invalidation is blocked, access modes are
compatible, and join/drain precedes conflicting parent use. Arena-backed reads
need no Shared allocation. Split mutable views require authenticated
disjointness. No user lifetime glyphs are introduced.

Mutex/RwLock order access but never erase backing, provenance, cleanup, or
affinity. Mutex[ThreadLocal T] is not thereby transferable. Shared[T] is
multiple ownership only, not mutation or synchronization; cross-context
observation requires T: Share and movement/final cleanup requires the relevant
Send/provider facts. MutCell and CacheCell remain single-context.

Foreign handles/callbacks derive crossing only from treaties. Raw pointers are
not Send/Share by representation. Any-thread callbacks require compatible
captures and declared invocation concurrency.

Public crossing, affinity, NoSuspend, Blocking, callback-thread, channel
transfer, and relevant abstract lock-order facts project into `.bki` and are
API-diff relevant.

## Safe memory model

Conflicting ordinary accesses are admitted only through disjointness,
immutable sharing, synchronization, or atomic semantics. A non-atomic data
race constructed through unsafe/trusted/foreign code is outside the safe
guarantee and may be undefined behavior under the backend/native model; Buk
does not claim runtime detection.

Happens-before is transitive and includes:

- initialization before native spawn -> child start;
- worker completion -> successful Join observation;
- Mutex/RwLock release -> subsequent successful acquisition;
- channel send commit -> corresponding receive;
- Once initialization completion -> observing readers;
- Release atomic publication observed by an applicable Acquire;
- runtime terminal completion publication -> waiter observation.

Synchronization does not prove storage immortality or logical transaction
correctness. Optimization may consume verifier-owned disjointness, crossing,
lock, atomic, and happens-before facts but never manufacture them.

## Atomics

Buk uses one `Atomic[T]` family with sealed compiler-owned AtomicValue and
AtomicInteger domains. Initial safe values are bool, fixed-width integers, and
target-valid usize/isize. Floats, aggregates, and pointers are absent. Users
cannot broaden the domains.

Orders are operation-specific and have no default:

- LoadOrder: Relaxed, Acquire, SeqCst.
- StoreOrder: Relaxed, Release, SeqCst.
- RmwOrder: Relaxed, Acquire, Release, AcqRel, SeqCst.
- CompareFailureOrder: Relaxed, Acquire, SeqCst.

Load Release, Store Acquire, and failure Release/AcqRel are unrepresentable.
Compare-exchange also verifies failure is no stronger than success: Relaxed
allows Relaxed; Acquire allows Relaxed/Acquire; Release allows Relaxed; AcqRel
allows Relaxed/Acquire; SeqCst allows Relaxed/Acquire/SeqCst. Strong mismatch
and weak mismatch/spurious failure are ordinary result data, not typed failure.

Relaxed provides atomicity and modification order, not publication of unrelated
memory. SeqCst participates in one required total order compatible with
happens-before. Atomic operations carry Thread/synchronization effects and may
not be folded or reordered as ordinary memory.

Atomic does not imply lock-free. `IsAlwaysLockFree` is target compile-time
truth; non-lock-free targets may use a verified runtime mechanism. Code that
requires signal/real-time lock freedom states that requirement. Safe
Atomic[Ptr[T]] is absent until provenance, reclamation, ABA, lifetime, and
ownership transfer have a complete story.

Volatile is separate observable/device access. It supplies neither atomicity
nor happens-before, and atomics do not imply MMIO volatility.

Atomic[T] is MoveOnly/non-Copy. For an admitted AtomicValue it derives
Send/Share/Sync only when the selected target/runtime AtomicPlan permits
movement and shared atomic access; target-sensitive restrictions project.
Operations conservatively carry Blocking for a possible locked fallback, which
a verified IsAlwaysLockFree specialization may remove.

## Structured synchronization law

Thread.Scope joins children before exit. Unscoped native threads accept only
owned independently crossing captures and return/failure values. A Thread
handle is an obligation: join or transfer it to a structured surviving owner.
Disappearance never detaches and ordinary safe detach does not exist.

Blocking Std.Sync and suspending Std.Runtime synchronization are distinct.
Neither changes mode from ambient context. Lock callbacks are one-shot
(`func take`), Direct, nonblocking, scoped, and nonescaping. Guards are MoveOnly, MustDrop, NoSend,
NoSuspend, and back protected views. NoSuspend is CFG last-use liveness, not a
lexical declaration rule.

Channels transfer ownership. Pending send owns the payload until exactly one
commit, returned failure, or terminal drained containment transfer followed by
the channel's captured no-panic/no-trap discharge policy. Receive,
mutex, and semaphore cancellation races settle exactly once; cancellation
request alone ends no loan or obligation. Semaphore Permit is deliberately
suspension-safe and releases capacity Directly/infallibly/noalloc.

Lock-order summaries compose by stable typed identity across calls/packages.
Tooling distinguishes definite recursion, proven cycles, potential
dynamic-identity cycles, and unknown cases. Proven cycles may be policy errors;
potential cases are warnings/explanations. There is no universal deadlock
proof.

## Compiler ownership

The existing typed least-fixed-point solver owns scope child lifetime/capture,
crossing, shared observation, disjoint access, synchronized capability, lock
acquire/release, guard backing, NoSuspend liveness, channel/permit transfers,
arena invalidation, pending acquisition, child join, and lock-order edges. No
second thread/race checker exists.

HIR/MIR retain spawn/join, lock/guard, callback critical section, channel
commit, semaphore permit, atomic order, runtime wait, deadline, and public
abstract lock partition until verified primitive lowering. CodegenReady checks
atomic target plans/orders, crossing generations, guard release, terminal
acquisition resolution, and deadline domain.

`buk explain concurrency <function>` and `buk concurrency-map [--json]` consume
the same query records as diagnostics/LSP, reporting crossing witnesses, active
locks/order paths, blocking, suspension hazards, pending ownership, and
definite/potential classification.
