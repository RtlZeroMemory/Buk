# STD-SYSTEM-001: Sprint 3, OS substrate and native concurrency

| Field | Value |
| --- | --- |
| Lane | S (lane C compiler owners coordinated; lane M's `lib/Std.Runtime` call sites under SR28) |
| Sprint | 3 of 8 in the [Std rewrite plan](../stdlib-rewrite-plan.md) |
| Minimum review tier | C |
| Pre-review | required after M1 |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001), plan §4; STD-MEMORY-001 (it brings RAWCELL-001, OWNER-FACTS-001 and GENERIC-SEND-BOUND-001); FFI-VARIADIC-001 and TEST-POINTS-001 (M1); VIEW-PLACES-001 and CLOSURE-ASSIGN-001 (M3: guard tokens, `count += 1` through them, and `\|count\| count += 1` bodies); ASYNC-PROTOCOL-001 M2–M5, or ASYNC-PROTOCOL-002 after its planned split, and EXIT-CLEANUP-001 (M3); DEFAULT-PARAM-001 (M4: `stackBytes` and `name` defaults) |
| Unblocks | STD-PLATFORM-002 (with STD-TEXT-001); ASYNC-FRAMES-001 (needs M1–M2); ASYNC-WAITABLES-001 (needs M3); ASYNC-WORKERS-001 (needs M4); STD-QUALIFY-001 |
| Decisions | SR1, SR3, SR5, SR6, SR18, SR20, SR21, SR24, SR26, SR28, SR29, SR33, SR34; SB3, SB4, SB6, SB6a, SB8, SB15; SK2; AT4 as CE7 amends it (one-shot callbacks are `must_drop func take`; CE2); BF-G3; MD2; D5; P3; W4 |
| Profile | advanced-concurrency |
| Status | proposed |

## Goal

Native threads, waiting, clocks and blocking locks sit on one Sys layer, and
the Std packages above it are production Buk.
- `Std.Sys` gains the modules Threads, Wait, Clock, NativeLock and System over
  the ABI base (SR6). Every extern states its error channel.
- `Buk.Std.Time` owns every core temporal value, clock and monotonic domain
  (SR5). Platform owns no clock. Runtime keeps no temporal duplicate.
- `Std.Sync` locks are inline, infallible and allocation-free over
  `Std.Sys.Wait` (SR20). Condition and `Mutex.TryLock` are added. AT4 one-shot
  callbacks are in place.
- `Std.Thread` runs on `Std.Sys.Threads`, with Send bounds, a documented
  minimum stack, names and a `NativeErrorCode` start failure.
- The sprint deletes the five Sys packages Scheduling, Sync.Mutex, Sync.RwLock,
  Threading and Time (44 of the 94 exported externs at `4972dbcc`), the seven
  bootstrap-temporary lock roles, Platform's and Runtime's temporal duplicates
  and the SB6a `BlockingExecutor` export.

It absorbs STD-SYS-001 (threads, sync, time, scheduling), STD-TIME-001 and
STD-PLATFORM-001 (Sync, Thread, AT4, the BlockingExecutor export). Their
acceptance is input here and is never lowered. CELL-001 belongs to RAWCELL-001.

The async sprints take: Sys Threads, Wait, Clock and NativeLock with the Time
core (M1–M2) for ASYNC-FRAMES-001; qualified Std.Sync with AT4 (M3) for
ASYNC-WAITABLES-001; native Thread evidence (M4) for ASYNC-WORKERS-001.

## Entry criteria

**Predecessors.**
- STD-MEMORY-001 has landed. It provides:
  - the ABI base `Buk.Std.Sys.Win32` and `Buk.Std.Sys.Posix`, with one
    declaration per symbol and the SR6 error-channel statement per extern;
  - `Buk.Std.Sys` with Memory, Entropy and Errors (the capture rule);
  - `IoError`, `IoErrorKind` and `NativeErrorCode` in Std.IO (SR21);
  - the Std List, System, CountingAllocator and FailingAllocator;
  - the readiness rows it consumed: RAWCELL-001 (RawCell, address-sensitive
    passing, `synchronized-owner`), OWNER-FACTS-001 (conditional `@cleanup`),
    GENERIC-SEND-BOUND-001, ALLOC-PROTOCOL-001, ABI-INTEXT-001 and
    FFI-SYMBOL-LINK-001.
- STD-CORE-001 has landed: Kernel atomics with `FetchSub` and `SpinHint()`
  (SR4), Kernel `Min`, Debug, interface default members, PANIC-REPORT-001's
  static Panic reasons, Std.Testing and Std lint.
- The E2 idiom is available: default parameter values and named payloads.

**Readiness rows by milestone** (plan §4). If a row is late, the sprint lands
its finished milestones at the previous boundary (W4).

| Milestone | Row | Gives |
| --- | --- | --- |
| M1 | FFI-VARIADIC-001 | exact `syscall(number: C.Long, ...): C.Long` for futex |
| M1 | TEST-POINTS-001 | test points, the `runtime-test` build option, pause/resume, counters and result injection at a seam |
| M3 | ASYNC-PROTOCOL-001 M2–M5 | the model explorer, its relaxed (RC11) mode and the AT4 probe |
| M3 | EXIT-CLEANUP-001 | a `@cleanup` body observes the compiler-supplied `CleanupExit`; an explicit call is the Normal edge |
| M3 | VIEW-PLACES-001 | guard tokens as places: `count += 1` through a write token |
| M3 | CLOSURE-ASSIGN-001 | assignment as a closure expression body: `WithLock(\|count\| count += 1)` |
| M4 | DEFAULT-PARAM-001 | the `stackBytes` and `name` defaults of `Spawn` and `ThreadScope.Spawn` |

**Entry probes.** Each runs on the base before the milestone's production
edits. A failing probe stops its milestone and names its owner.

| # | Milestone | Probe passes when | Owner if it fails |
| --- | --- | --- | --- |
| P1 | M1 | `syscall(SYS_futex, word, FUTEX_WAKE_PRIVATE, 1)` with `C.Long` and pointer tail arguments returns 0 on a word without waiters (Linux lane) | FFI-VARIADIC-001 |
| P2 | M1 | a test point in a Std.Sys module calls the fixture hook under `runtime-test`, can replace an extern's result, and leaves no symbol in a production build | TEST-POINTS-001 |
| P3 | M1, M3 | an `Atomic[u32]` inside a struct passed as a Look receiver is passed by address: a compare-exchange in the callee is visible to the caller; a RawCell write through a Look receiver is visible to the caller | RAWCELL-001 |
| P4 | M1, M3 | `synchronized-owner` can be granted to a type in Buk.Std.Sys and in Buk.Std.Sync | RAWCELL-001 (grant schema) |
| P5 | M3 | a generic owner `{ State: Atomic[u32]; Value: RawCell[T] }` with `@cleanup` needs no `use` for `T = i32` and is MustDrop for a MustDrop `T` | OWNER-FACTS-001 |
| P6 | M3 | `use pending = take action;` on a generic `must_drop func take` parameter inside a Std package compiles and runs its cleanup on a skipping exit | ASYNC-PROTOCOL-001 M5 probe (AT4) |
| P7 | M3 | a `@cleanup` body sees `Panic` on a Panic edge and `Normal` on a typed-failure edge and on an explicit call (EXIT-CLEANUP-001's recommended {Normal, Panic}); projection shows `Release(take self)` | EXIT-CLEANUP-001 |
| P8 | M3 | the explorer runs a two-thread model over one `u32` futex word in relaxed mode | ASYNC-PROTOCOL-001 M2 |
| P9 | M4 | a generic function with `requires T: Send + MustDrop` forwards a `must_drop func take` work to a spawn-shaped callee | GENERIC-SEND-BOUND-001 |
| P10 | M4 | a native child's Panic reaches `ThreadOutcome.Panicked` with its static reason | PANIC-REPORT-001 |

**Baseline records** (recorded, not pass/fail): the seven lock roles in
`status/compiler-primitives.json`; the 44 exported externs of the five
packages; Platform's and Runtime's temporal declarations; the
`facts concurrency` output of the lock-order cases (the M3 DIF baseline); the
projected crossing facts of every Std.Runtime export (the M1 SF baseline).

**Borrow outcomes** (plan §4, borrow-programme dependencies). E0 lands every
borrow sprint before this sprint starts. A row can still be missing at E0: a
member its sprint ejected, an owner-only decision not ratified, or a facility
outside the qualified scope. A milestone that meets a missing row follows its
rule and records it. This sprint uses them in: `WithLock` and the other token-taking lock members (BO3).

| ID | Borrow outcome | Owning borrow sprint | If it is missing at E0 |
| --- | --- | --- | --- |
| BO3 | Write-token retention at calls: each MutView argument's referent conservatively retains every other argument | BORROW-CORE-001 (its C33 work, SCRATCH-CLAIM-CONTAINER-ESCAPE-001) | The rule is conservative and sound: a scratch-backed value is never written through a token into longer-lived storage. `slot.Replace(take next)` with heap values stays valid. |
| BO11 | The qualified scope: place lending, views as places, owner indexing, generic iterator item relations, relation facts in source | BORROW-QUALIFY-001 (its assessment) | A facility outside it is built by its readiness slice under that slice's own Tier-C gate. |
| BO12 | The census of false rejections (`roadmap/assessments/borrow-baseline-001/census.json`) | BORROW-BASELINE-001, kept live by every sprint | Before designing around a rejection, cite its census row or add one. |

## Milestones and technical design

Every milestone's first deliverable is its signature table (SR33). All four
tables are reviewed at the pre-review after M1.

**Frozen predecessors.** A package that a later milestone deletes is frozen
from the first milestone of this sprint: no new importer in `lib/`, `dogfood/`
or `tests/`, and no new export. Each milestone's "Landable" item lists the
remaining importers. A structural test (T17) refuses any other importer. So at
every boundary each consumer has exactly one route, and the old route keeps
only named consumers that its deleting milestone replaces.

### M1. Sys core concurrency: Threads, Wait, Clock, NativeLock, System

Owners: `lib/Std.Sys.Win32`, `lib/Std.Sys.Posix`, `lib/Std.Sys` (new modules,
each a shared front plus a per-target `.Native` module), `lib/Std.Runtime`
(call sites only, SR28), `tests/Buk.Tests` (Sys native tests).

**Signature table.**

```buk
// module Std.Sys.Threads. The per-target module Std.Sys.Threads.Native declares
//   @move_only export opaque NativeThread   (an owned joinable HANDLE or pthread_t; never Copy)
//   export type NativeThreadEntry =
//       Windows: extern("winapi") unsafe func(NullableMutPtr[C.Void]): u32
//       Linux:   extern("c") unsafe func(NullableMutPtr[C.Void]): NullableMutPtr[C.Void]
export unsafe func Start(
    entry: NativeThreadEntry,
    context: NullableMutPtr[C.Void],
    stackBytes: usize,
    name: StringView,
): NativeThread fails NativeErrorCode [uses(Thread)];
export unsafe func Join(take thread: NativeThread) [uses(Thread), Blocking];
export func CurrentThreadId(): u64 [uses(Thread)];
export func YieldThread() [uses(Thread)];

// module Std.Sys.Wait
export enum WaitResult { Woken, TimedOut }
export func Wait(word: Atomic[u32], expected: u32, deadlineNanoseconds: Option[u64]): WaitResult
    [uses(Thread), Blocking];
export func WakeOne(word: Atomic[u32]): bool [uses(Thread)];
export func WakeAll(word: Atomic[u32]) [uses(Thread)];

// module Std.Sys.Clock
export struct UnixTime { Seconds: i64; Nanoseconds: u32; }   // Copy; 0 <= Nanoseconds < 10^9
export func MonotonicNanoseconds(): u64 [uses(MonotonicClockRead)];
export func WallClock(): UnixTime [uses(WallClockRead)];
export func SleepFor(nanoseconds: u64) [uses(Thread), Blocking];
export func SleepUntil(deadlineNanoseconds: u64) [uses(Thread), Blocking];

// module Std.Sys.NativeLock
@move_only export opaque NativeLock     // carries synchronized-owner: Send, Share and Sync
{
    export func Create(): NativeLock;
    export unsafe func Lock(self) [uses(Thread), Blocking];
    export unsafe func TryLock(self): bool [uses(Thread)];
    export unsafe func Unlock(self) [uses(Thread)];
}

// module Std.Sys.System
export func AvailableParallelism(): usize [uses(Thread)];
export func PageSize(): usize;
```

`word: Atomic[u32]` is a Look parameter. RAWCELL-001 passes it by address, so
the callee waits on the caller's word. `SleepFor`, `SleepUntil` and `Wait`
read the clock internally but publish only Thread and Blocking: they return no
time value (an audited semantic effect under effects-capabilities.md).

**ABI base additions.** One declaration per symbol; an existing declaration is
reused. Each states its error channel.

| Symbol | Target | Error channel | Link input | Used by |
| --- | --- | --- | --- | --- |
| `CreateThread` | Windows | NULL + last-error | kernel32 | Threads |
| `WaitForSingleObject` | Windows | `WAIT_FAILED` + last-error | kernel32 | Threads, Clock |
| `CloseHandle` | Windows | FALSE + last-error | kernel32 | Threads, Clock |
| `GetCurrentThreadId` | Windows | none | kernel32 | Threads |
| `SetThreadDescription` | Windows | returned HRESULT | kernel32 | Threads |
| `SwitchToThread` | Windows | none (its result says whether another thread ran; ignored) | kernel32 | Threads |
| `WaitOnAddress` | Windows | FALSE + last-error (`ERROR_TIMEOUT`) | synchronization | Wait |
| `WakeByAddressSingle`, `WakeByAddressAll` | Windows | none | synchronization | Wait |
| `QueryUnbiasedInterruptTimePrecise` | Windows 10+ | none | `mincore` ordered after `kernel32` (absent from `kernel32.lib`; only symbols missing from `kernel32.lib` bind to API-set names), or a one-symbol import library for `api-ms-win-core-realtime-l1-1-1.dll` | Clock |
| `GetSystemTimePreciseAsFileTime` | Windows | none | kernel32 | Clock |
| `CreateWaitableTimerExW`, `SetWaitableTimer` | Windows | NULL or FALSE + last-error | kernel32 | Clock |
| `Sleep` | Windows | none | kernel32 | Clock (fallback only) |
| `AcquireSRWLockExclusive`, `ReleaseSRWLockExclusive`, `TryAcquireSRWLockExclusive` | Windows | none (`BOOLEAN` result for Try) | kernel32 | NativeLock |
| `GetActiveProcessorCount` | Windows | 0 + last-error | kernel32 | System |
| `GetSystemInfo` | Windows | none | kernel32 | System |
| `pthread_create`, `pthread_join`, `pthread_attr_init`, `pthread_attr_setstacksize`, `pthread_attr_destroy` | Linux | returned errno | c | Threads |
| `pthread_setname_np` | Linux | returned errno (`ERANGE` beyond 16 bytes with the NUL) | c | Threads |
| `sched_yield` | Linux | −1 + errno (does not fail on Linux) | c | Threads |
| `syscall` (variadic) | Linux | −1 + errno | c | Wait (`SYS_futex`) |
| `gettid` | Linux | none (cannot fail) | c | Threads |
| `clock_gettime` | Linux | −1 + errno | c | Clock |
| `clock_nanosleep` | Linux | returned errno (errno is not set) | c | Clock |
| `pthread_mutex_lock`, `pthread_mutex_trylock`, `pthread_mutex_unlock` | Linux | returned errno (`EBUSY` from trylock) | c | NativeLock |
| `sched_getaffinity` | Linux | −1 + errno (glibc wrapper) | c | System |
| `sysconf` | Linux | −1, with errno only for an invalid name | c | System, Threads |
| `openat` (variadic), `read`, `close` | Linux | −1 + errno; `close` is never retried | c | System (cgroup files) |

SR24's floors cover every symbol, so all are static imports: Windows 10 1809
admits `WaitOnAddress` (Windows 8), `SetThreadDescription` (1607), the
high-resolution timer flag (1803) and `QueryUnbiasedInterruptTimePrecise`
(Windows 10); glibc 2.34 admits everything above, the `gettid` wrapper (2.30)
included.

Per-target layout and constant files carry: `SRWLOCK` (8 bytes, alignment 8,
`SRWLOCK_INIT` is zero), `FILETIME`, `LARGE_INTEGER`, `SYSTEM_INFO`;
`timespec` (two `C.Long`), `pthread_mutex_t` (40 bytes, alignment 8,
`PTHREAD_MUTEX_INITIALIZER` is all zero on x86_64 glibc), `pthread_attr_t`
(56 bytes), `cpu_set_t` (1,024 bits), `pthread_t` (`C.ULong`); and the
constants `SYS_futex` (202), `FUTEX_WAIT_BITSET`,
`FUTEX_WAKE`, `FUTEX_PRIVATE_FLAG`, `FUTEX_BITSET_MATCH_ANY`, `CLOCK_REALTIME`,
`CLOCK_MONOTONIC`, `TIMER_ABSTIME`, `CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`
(0x2), `STACK_SIZE_PARAM_IS_A_RESERVATION`, `ALL_PROCESSOR_GROUPS` (0xFFFF),
`_SC_PAGESIZE`, `_SC_NPROCESSORS_ONLN`, `_SC_THREAD_STACK_MIN` and the FILETIME
Unix offset 116,444,736,000,000,000 ticks. Every one is a named constant (D5).

**Design.**
1. **Error capture** (tech #10). Last-error and errno are read immediately
   after the failing call, before any other call, through `Std.Sys.Errors`.
   Functions that return their error are read from the result: `pthread_*` and
   `clock_nanosleep` return an errno value, and `SetThreadDescription` returns
   an HRESULT. `NativeErrorCode` keeps the domain tag of SR21.
2. **Threads.**
   - `Start` rounds `stackBytes` up to a multiple of `PageSize()` and to at
     least the platform floor. Rounding saturates, and the OS reports a size it
     cannot reserve. The floor is `sysconf(_SC_THREAD_STACK_MIN)` on Linux
     (16 KiB when it reports −1, so `pthread_attr_setstacksize` never sees a
     size below `PTHREAD_STACK_MIN`) and 64 KiB on Windows, the allocation
     granularity.
   - Windows: `CreateThread` with `STACK_SIZE_PARAM_IS_A_RESERVATION`. Linux:
     `pthread_attr_setstacksize` then `pthread_create`; the attribute is
     destroyed on every path.
   - A non-empty `name` is cut to at most 15 bytes (an internal named
     constant) at a UTF-8 boundary on every target; an interior NUL ends it.
     The creating thread applies it right after creation:
     `pthread_setname_np(thread, name)` on Linux (it fails `ERANGE` beyond 16
     bytes with the NUL); `SetThreadDescription(handle, name)` on Windows, with
     the name as UTF-16 in a 16-unit stack buffer. The child's first
     instructions may run under the inherited name. Naming is best-effort: a
     failing HRESULT or errno is recorded by a test point and not reported.
   - `Join` waits (`WaitForSingleObject(INFINITE)` then `CloseHandle`;
     `pthread_join`). A failure of either on an owned joinable handle is a
     violated platform invariant and traps.
   - `CurrentThreadId` is `GetCurrentThreadId` on Windows and `gettid` on
     Linux. It is nonzero and unique among live threads.
   - `YieldThread` calls `SwitchToThread` or `sched_yield` and returns nothing
     on both targets (the SB4 parity fix for today's `bool`).
3. **Wait** (tech #42). `Wait` returns `TimedOut` only when
   `MonotonicNanoseconds()` has reached the deadline at return; every other
   return is `Woken`, including spurious ones. Callers recheck their state.
   - Linux: `syscall(SYS_futex, word, FUTEX_WAIT_BITSET | FUTEX_PRIVATE_FLAG,
     expected, deadline, null, FUTEX_BITSET_MATCH_ANY)` with the absolute
     `CLOCK_MONOTONIC` deadline (null for none). Every tail argument is a
     `C.Long` or a pointer. `ETIMEDOUT` is `TimedOut`; `EINTR` and `EAGAIN` are
     `Woken`; any other errno traps.
   - Windows: a deadline already reached returns `TimedOut` without a call.
     Otherwise `WaitOnAddress(address of word, address of a local copy of expected, 4, ms)` with the remaining time
     rounded up to whole milliseconds and capped at 0xFFFFFFFE (0xFFFFFFFF is
     INFINITE). An `ERROR_TIMEOUT` before the deadline (a capped or early
     wait) returns `Woken`.
   - `WakeOne` returns true only when the platform confirms a woken waiter:
     the futex count on Linux; Windows always reports false. Callers treat false
     as "unknown".
   - Darwin's mapping, `os_sync_wait_on_address` (macOS 14.4 or later), is
     named; nothing is admitted.
4. **Clock.**
   - `MonotonicNanoseconds` excludes machine suspend on both targets:
     `QueryUnbiasedInterruptTimePrecise` × 100 on Windows, `CLOCK_MONOTONIC` on
     Linux. A failing `clock_gettime` traps.
   - `WallClock` returns Unix seconds and normalized nanoseconds on both
     targets. Windows rebases FILETIME by subtracting the Unix offset, then
     floor division and floor remainder by 10^7, so times before 1970 keep
     `0 <= Nanoseconds < 10^9`. This fixes today's epoch and unit parity break.
     The conversion is a pure internal function tested exhaustively on its
     boundary set.
   - **Sleep** (tech #18). `SleepUntil` waits until the clock reaches the
     deadline; `SleepFor` computes a saturating deadline first. Linux:
     `clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, deadline)`, retried with
     the same deadline after `EINTR`. Windows: one high-resolution waitable
     timer per call, with a relative due time rounded up to 100 ns and re-armed
     for any remainder the clock still shows. If `CreateWaitableTimerExW`
     rejects the high-resolution flag, a timer without it is used; if no timer
     can be created, the loop uses `Sleep` with milliseconds rounded up. Every
     path rechecks the clock, so a sleep never returns early.
   - Darwin mappings are named only: `mach_absolute_time` with
     `mach_timebase_info`, `CLOCK_REALTIME`, and a `nanosleep` loop.
5. **NativeLock** (runtime-machinery §5; plan §6). An SRW exclusive lock on
   Windows and a default nonrecursive `pthread_mutex_t` on Linux, held in place
   in a `RawCell` of the target layout.
   - `Create` writes the static initializer: no call and no failure.
   - The unsafe contract of `Lock`, `TryLock` and `Unlock`: the locking thread
     unlocks; no recursive lock; the lock does not move while locked or waited
     on; a holder neither suspends nor exits without unlocking. ASYNC-FRAMES-001's
     LeafLock region verifier discharges the last item for the runtime.
   - Target fact, recorded in each layout file and tested (T7): an unlocked
     NativeLock without waiters holds no self-reference and may move (SRWLOCK
     is the zero word; glibc's default mutex keeps no pointer to itself). It
     holds no OS resource, so it needs no destroy call and is not MustDrop
     (SR18). A target without this fact pins its storage in its `.Native`
     module (Darwin: decided at admission).
   - A failing `pthread_mutex_*` call other than `EBUSY` from trylock traps.
   - NativeLock is the substrate of the runtime's LeafLock. Std.Sync never uses
     it, and LeafLock never uses Std.Sync (plan §6).
6. **System** (tech #63).
   - Linux `AvailableParallelism` is the `sched_getaffinity` count (fallback
     `sysconf(_SC_NPROCESSORS_ONLN)`), limited by the cgroup v2 `cpu.max` quota
     as Rust's `available_parallelism` does: read `/proc/self/cgroup`, take the
     `0::<path>` line, find the cgroup2 mount point in `/proc/self/mountinfo`,
     then walk `<mount>/<path>` up to the mount root and use
     the minimum `⌊quota / period⌋` of the levels whose `cpu.max` is not `max`.
     Reads use fixed stack buffers of named sizes and no allocation. A read or
     parse failure, or a path longer than the buffer, applies no limit at that
     level. More than 1,024 CPUs make `sched_getaffinity` fail, and the
     `sysconf` count is used.
   - Windows: `GetActiveProcessorCount(ALL_PROCESSOR_GROUPS)`.
   - The result is at least 1 on both targets.
   - `PageSize` is `GetSystemInfo().dwPageSize` or `sysconf(_SC_PAGESIZE)`.
7. **Test points** (TEST-POINTS-001; the names below are illustrative, and
   TEST-POINTS-001 fixes their spelling).

   | Seam | Fixture may | Rows |
   | --- | --- | --- |
   | `Sys.Wait` (before the futex or WaitOnAddress call) | pause; replace the result with `EINTR`, `EAGAIN` or `ETIMEDOUT`, or an early `ERROR_TIMEOUT`; count | FI, STR, interleavings |
   | `Sys.Wake` (before a wake call) | pause; count | STR, interleavings |
   | `Sys.Threads.Create` | replace the result with a failure code | FI |
   | `Sys.Threads.Name` | replace the result with a failure code | FI |
   | `Sys.Clock.Sleep` (each wait of the loop) | inject `EINTR` or early completion; reject the high-resolution flag; count | FI, STR |
   | `Sys.System.Affinity`, `Sys.System.Cgroup` | replace the result with a failure | FI |
   | `Sys.NativeLock` (before the native call) | pause; count | interleavings |

   Every other extern call of these modules (Join, YieldThread, the clock
   reads) has a counting point, so STR rows can count each syscall class. A
   production build contains no hook or counter symbol, and its `.bki` facts
   equal the `runtime-test` build's.
8. **Unsafe modules** (SR26): every M1 module of `Buk.Std.Sys` and its `.Native`
   module, with the invariant families FFI, raw pointer and lock contract.

**Compiler work.** None planned. If RAWCELL-001's grant schema admits
`synchronized-owner` only for Kernel and Std.Sync declarations (P4), M1 adds
Buk.Std.Sys to the admitted set through the same schema. The Windows inputs
`synchronization` and `mincore` are ordinary package native inputs; T1 proves
the `/nodefaultlib` link resolves them.

**Std use: Runtime call sites** (plan §6, without behavior change).
- Every `Std.Sys.Sync.Mutex.NativeMutex` use in Std.Runtime moves to
  `Std.Sys.NativeLock`: the runtime Mutex storage, the Semaphore and Channel
  control blocks and the two acquire helpers. Locks are used in place; no code
  copies a lock value any more.
- `Create` cannot fail, so the unreachable `trap` arms on Semaphore and
  Channel creation go. The runtime Mutex's `NotCreated` case becomes
  unreachable; it stays until ASYNC-WAITABLES-001 gives it `AllocError`
  (SR20; adoption list).
- Windows kernel-mutex abandonment (`NativeMutexAcquire.Abandoned`) has no SRW
  counterpart. The runtime never reached it: a Panic releases its lock through
  cleanup, and no task ends a native thread while holding a runtime lock.
- Private runtime structs that held a raw-pointer NativeMutex were NoSend.
  Each gains `@no_send` where needed, so every projected crossing fact of
  Std.Runtime stays equal (T9).
- Runtime's manifest replaces its dependencies on Std.Sys.Sync.Mutex,
  Std.Sys.Threading and Std.Sys.Scheduling (the last two are unused) with one on
  Buk.Std.Sys. Std.Sys.Time stays until M2.

**Deletes.** No package: Std.Sys.Sync.Mutex keeps Std.Sync as its last
consumer until M3. Runtime's NativeMutex imports and helpers are rewritten.

**Migration.** The Runtime edits are hand edits of about a dozen call sites,
reviewed line by line; no corpus file changes. New Sys native tests replace
nothing yet.

**Landable:** yes. Frozen predecessors and their remaining importers (each
also named by the F# tests and authority lists that exercise it):
- Std.Sys.Sync.Mutex: Std.Sync (M3);
- Std.Sys.Sync.RwLock: Std.Sync (M3);
- Std.Sys.Threading: Std.Sync's Once (M3) and Std.Thread's trampoline roles (M4);
- Std.Sys.Scheduling: the thread test fixtures (M4);
- Std.Sys.Time: Std.Platform and Std.Runtime (M2).

### M2. Std.Time core

Owners: new `lib/Std.Time` (package `Buk.Std.Time`, root module `Std.Time`;
it depends on Kernel and Std.Sys), `lib/Std.Platform` (both target files),
`lib/Std.Runtime` (call sites), deleted `lib/Std.Sys.Time`, the affected
corpus case and F# tests, `std/temporal.md`.

**Signature table.**

```buk
module Std.Time;

export enum TimeError { OutOfRange, InvalidComponent }

export opaque Duration       // signed seconds (i64) and normalized nanoseconds (u32 < 10^9); Copy
{
    export const Zero: Duration;
    export func Seconds(value: i64): Duration;
    export func Milliseconds(value: i64): Duration;
    export func Microseconds(value: i64): Duration;
    export func Nanoseconds(value: i64): Duration;
    export func Minutes(value: i64): Duration;            // panics on overflow (D3)
    export func Hours(value: i64): Duration;              // panics on overflow (D3)
    export func WholeSeconds(self): i64;                  // floor
    export func SubsecondNanoseconds(self): u32;
    export func IsNegative(self): bool;
    export func Add(self, other: Duration): Duration;           // panics on overflow
    export func Subtract(self, other: Duration): Duration;      // panics on overflow
    export func Multiply(self, factor: i64): Duration;          // panics on overflow
    export func Divide(self, divisor: i64): Duration;           // truncates toward zero; panics on zero or overflow
}

export opaque Instant        // Unix seconds (i64) and nanoseconds (u32 < 10^9); no leap seconds; Copy
{
    export const UnixEpoch: Instant;
    export func FromUnix(seconds: i64, nanoseconds: u32): Instant fails TimeError;   // InvalidComponent at >= 10^9
    export func UnixSeconds(self): i64;
    export func SubsecondNanoseconds(self): u32;
    export func Add(self, duration: Duration): Instant fails TimeError;        // OutOfRange
    export func Subtract(self, duration: Duration): Instant fails TimeError;   // OutOfRange
    export func Since(self, earlier: Instant): Duration fails TimeError;      // OutOfRange
}

export interface Clock { func Now(self): Instant [uses(WallClockRead)]; }
export opaque SystemClock { export func Create(): SystemClock; }          // zero-sized, Copy
export conform SystemClock to Clock;

export opaque SystemDomain;      // the nominal domain of the system monotonic clock
export interface MonotonicClock
{
    type Domain;
    func Now(self): MonotonicInstant[Self.Domain] [uses(MonotonicClockRead)];
    func After(self, duration: Duration): Deadline[Self.Domain] [uses(MonotonicClockRead)]
    {
        return Deadline[Self.Domain].At(self.Now().SaturatingAdd(duration));
    }
}
export opaque SystemMonotonicClock { export func Create(): SystemMonotonicClock; }   // zero-sized, Copy
export conform SystemMonotonicClock to MonotonicClock { type Domain = SystemDomain; }

export opaque MonotonicInstant[C]     // u64 nanoseconds from the domain's origin; Copy
{
    export unsafe func FromClockNanoseconds(nanoseconds: u64): MonotonicInstant[C];
    export func ClockNanoseconds(self): u64;
    export func Since(self, earlier: MonotonicInstant[C]): Duration;   // cannot fail (design 1)
    export func SaturatingAdd(self, duration: Duration): MonotonicInstant[C];
}

export opaque Deadline[C]             // Copy
{
    export func At(instant: MonotonicInstant[C]): Deadline[C];
    export func ExpiresAt(self): MonotonicInstant[C];
    export func HasElapsed(self, now: MonotonicInstant[C]): bool;
    export func Remaining(self, now: MonotonicInstant[C]): Duration;   // Zero once elapsed
}

// Duration, Instant, MonotonicInstant[C] and Deadline[C] each conform to Eq, Hash,
// Ord and Debug (derived where DERIVE-001 or DERIVE-002 applies); TimeError derives Eq and Debug.

export union DeadlineOutcome[T] requires T: MustDrop { Completed(T), DeadlineElapsed }

@move_only export opaque FakeClock
{
    export func Create(start: Instant): FakeClock;
    export func Set(change self, now: Instant);
    export func Advance(change self, duration: Duration) fails TimeError;   // either sign; OutOfRange
}
export conform FakeClock to Clock;

@move_only export opaque FakeMonotonicClock[C]
{
    export unsafe func Create(): FakeMonotonicClock[C];                     // starts at 0
    export func Advance(change self, duration: Duration) fails TimeError;  // negative panics; OutOfRange past u64
}
export conform[C] FakeMonotonicClock[C] to MonotonicClock { type Domain = C; }
```

`MonotonicInstant.Since` drops Foundation's `fails TimeError`: the difference
of two u64 nanosecond counts always fits a Duration, and a failure that cannot
happen would be a lying API (SB6).

Std.Runtime gains the Foundation declarations that replace its duplicates:
`export view struct RuntimeMonotonicClock[C]`, its MonotonicClock conformance
with `Domain = C`, and `Runtime[C].Monotonic(): RuntimeMonotonicClock[C]`.

**Design.**
1. **Representation.** Duration and Instant are (seconds, nanoseconds) with
   `0 <= nanoseconds < 10^9` and floor normalization, so negative values order
   correctly and Ord is lexicographic. Instant covers every i64 second
   (temporal.md). MonotonicInstant is a u64 nanosecond count, which spans 584
   years; `Since` between two of them always fits a Duration and cannot fail.
2. **Arithmetic** (D3). Duration constructors from milliseconds, microseconds
   and nanoseconds are total. `Minutes` and `Hours` panic at the first input
   whose seconds overflow i64, with a static reason. `Add`, `Subtract` and
   `Multiply` panic on overflow, like integer arithmetic. `Multiply` is exact:
   the factor is split at 10^9 so every partial product of the nanosecond part
   fits u64. `Divide` truncates the 96-bit signed nanosecond total toward zero:
   the seconds are divided first, and the remainder times 10^9 plus the
   nanoseconds is divided by a non-generic 128-by-64-bit core over
   `MultiplyWide`. Divide panics on zero and when the quotient does not fit
   (for example `i64.Min` seconds divided by −1). Instant arithmetic is checked
   data arithmetic and fails
   `TimeError.OutOfRange` exactly at the i64 second bounds.
3. **Clocks.** `SystemClock.Now` converts `Std.Sys.Clock.WallClock`.
   `SystemMonotonicClock.Now` mints `MonotonicInstant[SystemDomain]` from
   `Std.Sys.Clock.MonotonicNanoseconds`. `After` saturates at the domain
   maximum; a zero or negative duration gives a deadline that has already
   elapsed. Clocks are zero-sized values that any code may create; a read is
   visible as the `WallClockRead` or `MonotonicClockRead` effect.
4. **Minting** (sceptic #36). No safe code creates a `MonotonicInstant[C]` from
   a number. `unsafe MonotonicInstant[C].FromClockNanoseconds` is the one mint.
   Its contract: the caller is the only clock of domain C, and its readings
   never decrease. The first-party minters are:
   - SystemMonotonicClock, for SystemDomain;
   - FakeMonotonicClock[C], whose `unsafe Create` carries the same contract;
   - Std.Runtime's RuntimeMonotonicClock[C], which reads
     `Std.Sys.Clock.MonotonicNanoseconds` and exists only through
     `Runtime[C].Monotonic()` inside RuntimeHost.Run's generative scope, so C
     has exactly one clock.

   FakeMonotonic.Run (the async sprints; its deadline driving is async Sprint
   4) creates the one fake clock of its fresh C through the unsafe constructor
   and is the paved fake-time entry. Reading
   `ClockNanoseconds` is safe; Std.Sync and the runtime use it for native
   timed waits.
5. **Deadlines.** Deadline is Ord, so `a.Min(b)` (an Ord member) replaces
   `Deadline.Earliest` (SR34). `HasElapsed(now)` is `now >= ExpiresAt()`.
   `DeadlineOutcome` moves here from Std.Runtime unchanged.
6. **Fakes.** FakeClock may move either way, because wall clocks jump.
   FakeMonotonicClock never moves backward: a negative `Advance` panics.
   Neither reads a system clock or sleeps.
7. **Clock-read rule** (STD-TIME-001's acceptance; D8 scopes it above Sys). A
   Std lint rule checks effect facts: an exported function in a package above
   Sys whose effects include `WallClockRead` or `MonotonicClockRead` is a
   member of a Clock or MonotonicClock conformance, or takes a clock value or a
   `Deadline` parameter (the `*Until` form of temporal.md). Duration timeouts
   such as `Std.Thread.Sleep` capture their deadline in Sys and publish no
   clock read.
8. **Unsafe modules**: `Std.Time` (invariant family: domain minting).
9. LocalDate, LocalTime, Offset, Period, Interval, `ParseIso`, ISO display and
   the `iso` specifier are STD-DATA-001 M3. It extends TimeError with its civil
   cases before the package's first stable release and states LocalDate's year
   range (tech #21).

**Std use: Platform and Runtime.**
- Std.Platform deletes `Instant`, `MonotonicInstant`, `Duration`, `Now`,
  `MonotonicNow`, `MonotonicTicksPerSecond`, `Since`, their constants and its
  Std.Sys.Time dependency. Platform owns no clock (SR5).
- Std.Runtime deletes its `MonotonicInstant[C]`, `Deadline[C]` and
  `DeadlineOutcome[T]` declarations and uses Std.Time's. It deletes
  `MonotonicNow[C]()`, `MonotonicRate()` and `Runtime[C].Deadline(ticks)`, the
  ambient and raw-tick mints. `Runtime[C].DeadlineReached(deadline)` becomes
  `deadline.HasElapsed(runtime.Monotonic().Now())`. The Until loops read
  RuntimeMonotonicClock[C] through a Runtime-internal constructor. Scheduling
  behavior is unchanged; the clock source becomes the accepted
  `QueryUnbiasedInterruptTimePrecise` on Windows instead of
  `QueryPerformanceCounter`. Runtime's manifest gains Buk.Std.Time and drops
  Std.Sys.Time.

**Compiler work.** None. The domain check that rejects a mismatched C is the
existing generic type check (SEM019).

**Deletes.** `Std.Sys.Time` (`WallClockTicks`, `MonotonicTicks`,
`MonotonicFrequency` and its 4 exported externs); the Platform and Runtime
declarations above.

**Migration.** The few uses outside Std change by hand, not in bulk:
- `run/modules-dependency-same-name` tested same-named imports through
  Platform's and Runtime's `MonotonicNow`. It is rewritten over the same-named
  types `Std.Sync.Mutex` and `Std.Runtime.Mutex`, each named in a signature;
  its purpose (import binding) is kept.
- The `buk-sys` native test moves to SystemMonotonicClock.
- The runtime deadline-domain test moves to Std.Time:
  `deadline.HasElapsed(now)` with `Deadline[B]` and `MonotonicInstant[A]` is
  SEM019.
- Grant lists, the S03 package list and bsum's README grant command drop
  Std.Sys.Time; bsum and fixtures relock (`locks -Apply`).

**Landable:** yes. One clock owner remains: Std.Sys.Clock under Std.Time.
Frozen predecessors: as after M1, without Std.Sys.Time.

### M3. Std.Sync: inline locks, Condition and AT4

Owners: `lib/Std.Sync` (root `Std.Sync`; internal non-generic
`Std.Sync.Protocol`), `lib/Std.Runtime` (mutex call sites),
`tests/Buk.Tests/AsyncModels` (the Std lock models), compiler
`src/Buk.Semantics` (`Ffi.fs`, `SemanticModel.fs`,
`Binding/FunctionSignatures.fs`, `Binding/DeclarationContracts.fs`,
`Hir/HirAuthority.fs`, `Concurrency.fs`, `Builtins.fs`,
`Projection/ProjectionEncoding.fs`, `Projection/ProjectionIndexVerify.fs`),
`status/compiler-primitives.json`, deleted `lib/Std.Sys.Sync.Mutex` and
`lib/Std.Sys.Sync.RwLock`, `std/synchronization.md`.

**Signature table.**

```buk
module Std.Sync;
// Mutex, RwLock, Once and the guards declare `requires T: MustDrop` at type level
// (OPAQUE-BOUNDS-001), so every member admits obligation-carrying payloads.

export union InnerState[T] requires T: MustDrop { Healthy(T), Poisoned(T) }

// synchronized-owner: Send, Share and Sync exactly when T: Send.
// MustDrop exactly when T carries an obligation (SR18, OWNER-FACTS-001).
@move_only export opaque Mutex[T] requires T: MustDrop
{
    export func Create[D](take value: T, using discharge: D): Mutex[T] [backed_by(result, value)]
        requires D: Discharge[T];
    export func WithLock[R, E](self, must_drop func take action(change T): R fails E [nonblocking]): R fails E
        [uses(Thread), Blocking] requires R: MustDrop, E: MustDrop;
    export func Lock(self): MutexGuard[T] [uses(Thread), Blocking, backed_by(result, self)];
    export func TryLock(self): Option[MutexGuard[T]] [uses(Thread), backed_by(result, self)];
    export func Repair[R, E](self, must_drop func take action(change T): R fails E [nonblocking]): R fails E
        [uses(Thread), Blocking] requires R: MustDrop, E: MustDrop;
    export func IntoInner(take self): InnerState[T];
    @cleanup export func Release(take self);          // discharges the payload once
}

@move_only @must_drop @no_send @no_suspend export opaque MutexGuard[T] requires T: MustDrop
{
    export func Get(self): View[T] [backed_by(result, self)];
    export func GetMut(change self): MutView[T] [backed_by(result, self)];
    @cleanup export func Release(take self);          // a Panic edge poisons, then unlocks
}

// synchronized-owner: Send when T: Send; Share and Sync when T: Send + Share.
@move_only export opaque RwLock[T] requires T: MustDrop
{
    export func Create[D](take value: T, using discharge: D): RwLock[T] [backed_by(result, value)]
        requires D: Discharge[T];
    export func WithRead[R, E](self, must_drop func take action(T): R fails E [nonblocking]): R fails E
        [uses(Thread), Blocking] requires R: MustDrop, E: MustDrop;
    export func WithWrite[R, E](self, must_drop func take action(change T): R fails E [nonblocking]): R fails E
        [uses(Thread), Blocking] requires R: MustDrop, E: MustDrop;
    export func ReadLock(self): ReadGuard[T] [uses(Thread), Blocking, backed_by(result, self)];
    export func WriteLock(self): WriteGuard[T] [uses(Thread), Blocking, backed_by(result, self)];
    export func TryReadLock(self): Option[ReadGuard[T]] [uses(Thread), backed_by(result, self)];    // SR39: Mutex's TryLock pair
    export func TryWriteLock(self): Option[WriteGuard[T]] [uses(Thread), backed_by(result, self)];
    export func Repair[R, E](self, must_drop func take action(change T): R fails E [nonblocking]): R fails E
        [uses(Thread), Blocking] requires R: MustDrop, E: MustDrop;
    export func IntoInner(take self): InnerState[T];
    @cleanup export func Release(take self);
}
@move_only @must_drop @no_send @no_suspend export opaque ReadGuard[T] requires T: MustDrop
{
    export func Get(self): View[T] [backed_by(result, self)];
    @cleanup export func Release(take self);          // never poisons
}
@move_only @must_drop @no_send @no_suspend export opaque WriteGuard[T] requires T: MustDrop
{
    export func Get(self): View[T] [backed_by(result, self)];
    export func GetMut(change self): MutView[T] [backed_by(result, self)];
    @cleanup export func Release(take self);          // a Panic edge poisons, then unlocks
}

// synchronized-owner: Send when T: Send; Share and Sync when T: Send + Share.
@move_only export opaque Once[T] requires T: MustDrop
{
    export func Create[D](using discharge: D): Once[T] requires D: Discharge[T];
    export func GetOrInit[E](self, must_drop func take init(): T fails E): View[T] fails E
        [uses(Thread), Blocking, backed_by(result, self)] requires E: MustDrop;
    @cleanup export func Release(take self);          // discharges Ready(T) once, nothing when Empty
}

// synchronized-owner: Send, Share and Sync; storage only, never MustDrop.
@move_only export opaque Condition
{
    export func Create(): Condition;
    export func Wait[T](self, change guard: MutexGuard[T]) [uses(Thread), Blocking];
    export func WaitUntil[T](
        self,
        change guard: MutexGuard[T],
        deadline: Deadline[SystemDomain],
    ): DeadlineOutcome[Unit] [uses(Thread), Blocking];
    export func NotifyOne(self) [uses(Thread)];
    export func NotifyAll(self) [uses(Thread)];
}
```

The guard `Release` bodies observe the edge's `CleanupExit` through the
EXIT-CLEANUP-001 form. It is not part of the call surface: callers write
`guard.Release()`, which is the Normal edge, and projection shows
`Release(take self)` (SR29).

Paved call sites (SR26):

```buk
let hits = Mutex.Create(0);                      // obligation-free payload: no `use`
hits.WithLock(|count| count += 1);               // a Change parameter is a place (E2: assignment body)

use guard = queue.Lock();
while guard.Get().IsEmpty() { ready.Wait(change guard); }
let job = guard.GetMut().Pop();

use totals = stats.Lock();
let seen = totals.GetMut();                      // MutView[Stats]
seen.Requests += 1;                              // through the token (VIEW-PLACES-001)

let config = try settings.GetOrInit(|| try Load(path));
```

**Design.** State words live in the owner. RAWCELL-001 passes Atomic and
RawCell aggregates by address in Look position and never bit-copies them, and a
live guard or callback borrows the lock, so an unlocked lock may move and a
locked one cannot (SR20). The protocols are written once as non-generic cores
in `Std.Sync.Protocol` over `Atomic[u32]` and `Std.Sys.Wait`; the generic
members are thin shells (SB15). Every constant below is named (D5).
1. **Mutex** (Drepper, "Futexes Are Tricky", mutex 3; Rust's futex mutex; tech
   #61). The state is 0 unlocked, 1 locked, 2 contended.
   - Lock: `CompareExchange(0, 1, Acquire, Relaxed)`. On failure, spin at most
     `MutexSpinLimit` (100) rounds with `SpinHint()` while the state reads 1
     (Relaxed). If the spin ends with the state at 0, try `0 → 1` again before
     marking the lock contended. Then loop: unless the state already reads 2,
     `Exchange(2, Acquire)`, returning if the previous value was 0; then
     `Wait(state, 2)` and spin again.
   - Unlock: `Exchange(0, Release)`, then `WakeOne(state)` only when the
     previous value was 2.
   - TryLock: `CompareExchange(0, 1, Acquire, Relaxed)`; it never waits.
   - An uncontended Lock and Unlock make no Sys call.
2. **RwLock** (Rust's futex RwLock; tech #44). One state word holds a 30-bit
   reader count (`ReaderMask`), the write sentinel `WriteLocked = ReaderMask`,
   `ReadersWaiting` (bit 30) and `WritersWaiting` (bit 31); a second word,
   `WriterNotify`, carries writer wake-ups.
   - Writer-preferring: a read lock is taken only while the count is below
     `MaxReaders` and neither waiting bit is set, so new readers wait while a
     writer waits.
   - A writer sets `WritersWaiting`, reads `WriterNotify` (Acquire) before
     rechecking the state, and waits on `WriterNotify`. Readers set
     `ReadersWaiting` and wait on the state word.
   - The last reader leaving with writers waiting, and a write unlock with any
     waiter, run the wake routine: wake one writer when only writers wait;
     clear only `WritersWaiting` and wake one writer when both wait, falling
     back to the readers when the platform cannot confirm a woken writer; wake
     all readers when only readers wait.
   - Orders follow Rust's implementation: Acquire on every successful lock,
     Release on every unlock, Release on the `WriterNotify` increment.
   - Reentrant read locking is unsupported and documented: a thread that holds
     a read lock and reads again can deadlock behind a waiting writer. There is
     no upgrade. Reaching `MaxReaders` panics with a static reason.
3. **Once** (tech #20, sceptic #37). The state is Empty, Running,
   RunningWithWaiters or Ready. The payload lives in `RawCell[Uninit[T]]`, and
   the owner id is an `Atomic[u64]`.
   - `GetOrInit` registers `init` for cleanup at entry (AT4). A Ready state
     (Acquire load) returns the view at once, and `init` is cleaned up without
     being invoked.
   - Empty: `CompareExchange(Empty, Running, Acquire, Acquire)`. The winner
     stores its `CurrentThreadId` (Relaxed) and arms a disarmable
     initialization guard. On success it writes the payload, clears the owner
     id, publishes `Exchange(Ready, Release)` and disarms the guard. On a
     typed-failure or Panic edge the guard clears the owner id, publishes
     `Exchange(Empty, Release)` and wakes waiters, so a later call may retry.
   - Running or RunningWithWaiters (Acquire load): a thread whose own id
     equals the owner id panics ("Once initialization re-entered"). The owner id
     is cleared before `Running → Empty` is published, so no stale id can match
     after another thread wins. Otherwise the thread sets RunningWithWaiters
     (`CompareExchange(Running, RunningWithWaiters, Relaxed, Acquire)`) and
     waits on the state word.
   - Completion and restore call `WakeAll` only when the previous state was
     RunningWithWaiters, so an uncontended initialization makes no wake call.
   - Release discharges Ready(T) exactly once and does nothing for Empty. No
     other state is possible for an owned Once.
4. **Condition** (Rust's futex condition variable). A `u32` sequence word.
   - Wait: read the sequence (Relaxed) while holding the mutex, unlock the
     mutex through the guard, `Wait(sequence, read value)`, then relock. A
     mutex poisoned in the meantime panics with "lock poisoned" after the
     relock; the caller's guard releases it on the Panic edge.
   - WaitUntil passes `deadline.ExpiresAt().ClockNanoseconds()` to `Wait` and
     returns `DeadlineElapsed` only when the system monotonic clock reached the
     deadline. Spurious returns are allowed, so callers loop on their predicate.
   - NotifyOne and NotifyAll increment the sequence (wrapping, Relaxed) and
     call `WakeOne` or `WakeAll`: exactly one wake call each, with or without
     waiters (Rust's design; its cost is a MEAS row).
5. **Poison and Repair.**
   - A guard's cleanup on a Panic edge sets the poison flag while exclusive
     ownership is held, then unlocks. Every other edge (typed failure and
     cancellation pass Normal) unlocks without poisoning. Typed failure does not poison; read-only Panic
     does not poison.
   - Ordinary access to a poisoned lock (`Lock`, a `TryLock` that acquires,
     `WithLock`, `ReadLock`, `WriteLock`, `WithRead`, `WithWrite`) releases the
     lock, then panics with "lock poisoned". The registered action's cleanup
     then runs, after the lock release (AT4 order).
   - `Repair` acquires regardless of poison, invokes its action and clears the
     poison only on success. `IntoInner` returns Healthy or Poisoned without
     discharging the payload.
   - WithLock is Lock plus invocation of the registered action: the guard's
     exit-aware cleanup gives the poison rule, so no flag is pre-set.
6. **Payload ownership.** `Create` takes the value and captures
   `discharge` as a stored callable; the synthesized no-op serves an
   obligation-free payload. `Release` invokes it exactly once. No API takes
   storage or fails at construction, and `in storage` parameters are gone
   (SR20).
7. **Crossing.** Mutex, RwLock, Once and Condition carry the
   `synchronized-owner` role with the rules in the signature table. Guards are
   NoSend and NoSuspend. A guard or a protected view live across `await` is
   rejected (SEM349). Locks are Direct and Blocking (`[uses(Thread),
   Blocking]`); callbacks keep their `[nonblocking]` ceiling.
8. **Models** (sceptic #29). M3 adds four models to the explorer
   (ASYNC-PROTOCOL-001 M2), each encoding this protocol text with spurious
   wakes allowed. They run in SC and in relaxed mode at two and three threads:

   | Model | Invariants |
   | --- | --- |
   | S1 Mutex | mutual exclusion; no lost wake-up under fairness; the protected payload write is visible to the next holder |
   | S2 RwLock | no writer beside any holder; readers share; a waiting writer eventually acquires under continuous reader arrival (fairness) |
   | S3 Once | at most one initializer runs; a reader never sees the payload before Ready; failure and Panic permit a retry; no waiter sleeps forever; no false recursion report |
   | S4 Condition | a waiter that read the sequence before a notify is woken or never sleeps; no lost notification |

   | # | Mutation | Model |
   | --- | --- | --- |
   | 1 | Unlock with Relaxed instead of Release | S1 (relaxed mode) |
   | 2 | Unlock skips WakeOne when the previous state was 2 | S1 |
   | 3 | The contended path swaps 1 instead of 2 | S1 |
   | 4 | The post-spin retry swaps instead of compare-exchanging | S1 |
   | 5 | The last reader does not wake a waiting writer | S2 |
   | 6 | Read-lockable ignores WritersWaiting | S2 |
   | 7 | The writer reads WriterNotify after rechecking the state | S2 |
   | 8 | Restore to Empty skips WakeAll with waiters present | S3 |
   | 9 | The owner id is cleared after Empty is published | S3 |
   | 10 | Ready is published with Relaxed | S3 (relaxed mode) |
   | 11 | Condition reads the sequence after unlocking the mutex | S4 |
   | 12 | Notify does not increment the sequence | S4 |

9. **Unsafe modules**: `Std.Sync` (the RawCell payload and the Once `Uninit`
   payload; invariant families aliasing and initialization).
   `Std.Sync.Protocol` holds no unsafe code.

**Std use: Runtime mutex** (plan §6, without behavior change).
- `Std.Runtime.Mutex[T,C]`'s `WithLock`, `WithLockUntil` and `Repair` take a
  `must_drop func take` action with a Look `self` receiver, as Foundation declares (AT4 as CE7 amends it).
  The action is registered for cleanup at entry. Its storage keeps the
  NativeLock and holds the payload and the poison flag in RawCells. Polling,
  poison and FIFO behavior are unchanged; ASYNC-WAITABLES-001 replaces the
  algorithm.
- `RuntimeMutexInner[T]` duplicates `Std.Sync.InnerState[T]`; Runtime's
  `IntoInner` returns InnerState as Foundation declares, and the duplicate is
  deleted.
- `lib/Std.Runtime` references no Std.Sync creation type: its
  `RuntimeMutexStartFailure[T]` carries `Error: i32` and stays until
  ASYNC-WAITABLES-001 gives it `AllocError` (SR20). LockCreateError exists
  only in documents.

**Compiler work.**
1. **Delete the seven roles** `mutex-acquire`, `mutex-scoped-acquire`,
   `rwlock-read-acquire`, `rwlock-write-acquire`,
   `rwlock-scoped-read-acquire`, `rwlock-scoped-write-acquire` and
   `lock-guard-release`, by symbol:
   - their `Ffi.TrustedPrimitive` cases and `TrustedPrimitive.all` rows;
   - their `SemanticModel.ConcurrencyPrimitive` cases and the
     `FunctionSignatures` mapping;
   - their arms in `DeclarationContracts.trustedContract`;
   - their checks in `HirAuthority`;
   - their spellings in `ProjectionEncoding.encodeConcurrencyPrimitive` and
     `decodeConcurrencyPrimitive`, and their `ProjectionIndexVerify` arms;
   - `Concurrency.primitiveAcquires`, `scopedAcquire` and the
     `LockGuardRelease` release arm.

   The projection cohort advances, so an artifact that names a deleted role is
   rejected (BKI156).
2. **Re-key lock order** (F16). `Concurrency.analyze` keys on three
   authenticated Std.Sync type identities in the Std.Sync root (SK2):
   `MutexGuard` and `WriteGuard` (exclusive) and `ReadGuard` (shared).
   - A call whose result is a guard, or an Option of one, acquires the call's
     receiver place: its `backed_by` source.
   - The guard's explicit `Release`, its last use or its cleanup releases it.
   - TryLock contributes a held lock but no wait edge, because it never
     blocks.
   - `WithLock`, `WithRead`, `WithWrite` and `Repair` need no key: their
     summaries come from their bodies.

   `Builtins.fs` authenticates the three identities like other Std support
   types; they select no lowering. `LockOrderSummary`, `encodeLockOrder` and
   `decodeLockOrder` and the `facts concurrency` report shape are unchanged.
3. **Grants.** `synchronized-owner` is granted to Mutex, RwLock, Once and
   Condition, and the lock-order identities join Buk.Std.Sync's semantic-role
   set.

**Deletes.** `Std.Sys.Sync.Mutex` and `Std.Sys.Sync.RwLock` (27 exported
externs at `4972dbcc`). In Std.Sync: `MutexCreate`, `MutexStartFailure`,
`RwLockCreate`, `RwLockStartFailure`, `MutexStorage`, `RwLockStorage`,
`OnceState`, `OnceStorage`, `OnceReady`, `ResetOnceError`, `ExtractMutex`,
`ExtractRwLock`, `AcquireNativeMutex`, `AcquirePoisonableMutex`, the public
guard fields `Native` and `Protected` and the guard `Value` members, and the
imports of Std.Sys.Sync.* and Std.Sys.Threading. In Std.Runtime:
`RuntimeMutexInner`. The seven roles with their inventory rows, grants and
tests. The documents' `LockCreateError`.

**Migration.** A checked-in script under `tools/migrations/` rewrites the six
corpus files and the F# fixtures that use Std.Sync locks: `Create` matches over
`Created`/`NotCreated` become direct bindings, and guard `Value()` becomes
`Get()` or `GetMut()` by guard kind. Reviewers rerun it. The SEM349
guard-across-await cases keep their diagnostics. A relation case whose expected
diagnostic changes because `Lock` now borrows the lock shared, not exclusively,
is updated with a reviewed reason; its intent is kept.

**Landable:** yes. Std.Sync has one implementation. Frozen predecessors:
Std.Sys.Threading (Std.Thread's trampoline roles, M4) and Std.Sys.Scheduling
(thread test fixtures, M4).

### M4. Std.Thread

Owners: `lib/Std.Thread`, `lib/Std.Sys` (the thread roles move to
`Std.Sys.Threads`), `lib/Std.Runtime` (the BlockingExecutor export), compiler
`src/Buk.Semantics/Binding/DeclarationContracts.fs`,
`src/Buk.Semantics/Hir/HirAuthority.fs`, `src/Buk.Codegen/NativeThreadPlan.fs`,
`src/Buk.Backend.Llvm/LlvmConcurrency.fs`, the projection files,
`status/compiler-primitives.json`, deleted `lib/Std.Sys.Threading` and
`lib/Std.Sys.Scheduling`, `dogfood/bsum`, `std/native-threading.md`.

**Signature table.**

```buk
module Std.Thread;

export const DefaultStackBytes: usize = 2097152;
export const MinimumStackBytes: usize = 65536;
export const MaximumThreadNameBytes: usize = 15;

export union ThreadOutcome[T, E] requires T: MustDrop, E: MustDrop { Completed(T), Failed(E), Panicked(PanicReport) }
export union ThreadStartError { Allocation(AllocError), Platform(NativeErrorCode) }

@move_only @must_drop export opaque ThreadHandle[T, E] requires T: MustDrop, E: MustDrop
{
    @trusted(retained-callback-finish)
    export func Join(take self): ThreadOutcome[T, E] [uses(Thread), Blocking, noalloc, no_panic, no_trap];
}
@move_only @must_drop @no_suspend
export struct ThreadStartFailure[T, E] requires T: MustDrop, E: MustDrop { Work: scoped must_drop func take(): T fails E; Error: ThreadStartError; }
@move_only @must_drop @no_suspend
export union ThreadSpawn[T, E] requires T: MustDrop, E: MustDrop { Started(ThreadHandle[T, E]), NotStarted(ThreadStartFailure[T, E]) }

@trusted(retained-callback-start)
export func Spawn[T, E](
    must_drop func take work(): T fails E,
    stackBytes: usize = DefaultStackBytes,
    name: StringView = "",
    in storage: Allocator,
): ThreadSpawn[T, E] [uses(Thread), backed_by(result, work)]
    requires T: Send + MustDrop, E: Send + MustDrop;

@trusted(structured-callback-scope)
export func Scope[E](
    capacity: usize,
    must_drop func take body(change ThreadScope[E]) fails E,
    in storage: Allocator,
    using discharge: Discharge[scoped must_drop func take(change ThreadScope[E]) fails E],
): ThreadScopeOutcome[E] fails AllocError [uses(Thread), Blocking]
    requires E: Send + MustDrop;

export opaque ThreadScope[E]       // hidden view representation; no public field
{
    @trusted(structured-child-start)
    export func Spawn(change self, must_drop func take work() fails E,
        stackBytes: usize = DefaultStackBytes, name: StringView = ""): ScopedSpawn[E];
}
// Unchanged apart from ThreadStartError: ScopedStartFailure, ScopedCapacityFailure,
// ScopedSpawn, ThreadScopeEvent, ThreadScopeChildEvent, ThreadScopeStartRejected,
// and ThreadScopeOutcome[E] over the Std List (STD-MEMORY-001) with IntoEvents.

export opaque ThreadId { export func Value(self): u64; }   // Copy; Eq, Hash and Debug
export func CurrentThreadId(): ThreadId [uses(Thread)];
export func YieldThread() [uses(Thread)];
export func Sleep(duration: Duration) [uses(Thread), Blocking];
export func SleepUntil(deadline: Deadline[SystemDomain]) [uses(Thread), Blocking];
export func AvailableParallelism(): usize [uses(Thread)];
```

The names `CurrentThreadId` and `YieldThread` are the existing ones (D6; SR34
lists no rename). `Scope`'s parameter order follows SR33: positional, then
`in storage`, then `using`.

**Design.**
1. **Start.** Spawn and Scope stay compiler-implemented on the irreducible
   `retained-foreign-callbacks` roles. Their runtime links move from
   `Std.Sys.Threading.StartThread`/`JoinThread` to `Std.Sys.Threads.Start`
   and `Join`. The start record (the closure environment, the result slot, the
   containment state, the stack size and the name) is allocated once from
   `in storage`.
2. **Start failure** (A15). An allocation failure returns `NotStarted` whose
   `Error` is `Allocation(error)`; a Sys start failure returns `NotStarted`
   whose `Error` is `Platform(code)`, the exact NativeErrorCode. Both return
   Work in `ThreadStartFailure` and leak nothing.
3. **Stack** (sceptic #21). `stackBytes` below `MinimumStackBytes` panics with
   the static reason `StackBelowTargetMinimum` before anything is allocated;
   the Panic edge cleans up the taken Work. The minimum is 64 KiB on every
   admitted target: above the Linux `PTHREAD_STACK_MIN` and equal to the
   Windows allocation granularity. Std's own deepest scratch (SR23's 4 KiB path
   buffer) fits. Sys then rounds the size as M1 states. RuntimeConfig's worker
   and blocking stacks adopt the same minimum in ASYNC-WORKERS-001 (adoption
   list).
4. **Names.** A name longer than 15 bytes is cut at a UTF-8 boundary on every
   target. Naming is best-effort and never fails a spawn.
5. **Join and Panic.** Join is Direct and Blocking and consumes the handle. A
   child Panic is contained at the thread root after the frame's cleanup and
   becomes `Panicked(report)` with its static reason (PANIC-REPORT-001). Trap
   stays fatal. `JoinValue` waits for `PanicReport.Resume` (ASYNC-SCOPES-001).
6. **Scope.** Capacity is reserved before the body runs. Every child is joined
   on every exit of the body, including typed failure and Panic. The ordered
   events cover the body, every child and every start rejection; a capacity
   rejection returns Work through `ScopedSpawn.Capacity`. `ThreadScope` is
   opaque (SB6); its representation is a private view struct, so it stays
   nonescaping.
7. **Send** (GENERIC-SEND-BOUND-001). T and E cross back to the joiner and
   must be Send. The work closure's captures are checked at construction
   (SEM297), and an unsatisfied bound is SEM095 at the call.
8. **Utilities.** `Sleep` calls `Std.Sys.Clock.SleepFor` (a zero or negative
   duration returns at once); `SleepUntil` passes the deadline's clock
   nanoseconds to `SleepUntil`. Neither returns early. `CurrentThreadId`,
   `YieldThread` and `AvailableParallelism` wrap Sys. ThreadId is the OS thread
   id: unique among live threads and possibly reused after a thread ends.
9. **Unsafe modules**: none. Std.Thread declares types and bodyless trusted
   functions; the compiler owns the start record.

**Compiler work** (F14).
1. `DeclarationContracts.runtimeLinkShape` and
   `HirAuthority.invalidRuntimeLinkShape`: the start role is an `unsafe` Direct
   function with four Look parameters (entry, context, stack size, name) that
   returns NativeThread and fails NativeErrorCode; the join role takes the
   thread and returns Unit.
2. `DeclarationContracts.trustedContract` and the HIR checks for
   `retained-callback-start`, `retained-callback-finish`,
   `structured-callback-scope` and `structured-child-start`: the new
   parameters, the SR33 order and the Send bounds.
3. `NativeThreadPlan`: the link-contract match (unsafe start, failure type,
   Unit join); the spawn plan's start-error union `[Allocation(AllocError);
   Platform(NativeErrorCode)]`; the handle storage's native field type; the
   structured scope plan over the opaque ThreadScope. The ABI digest strings
   advance, so stale artifacts reject.
4. `LlvmConcurrency.startNativeThread`, `joinNativeThread` and `emit`: pass
   the stack size and name; route Start's failure edge into
   `Platform(code)`; emit the `StackBelowTargetMinimum` Panic; join returns
   Unit.
5. The projection encoders and verifiers carry the new shapes.
6. Grants: the two foreign-thread roles move from Buk.Std.Sys.Threading to
   Buk.Std.Sys; Buk.Std.Thread's roles are re-granted.

**Std use: Runtime** (plan §6). The SB6a placeholder export goes:
`BlockingExecutor[C]`, `BlockingSubmit[R,E]`, `Runtime[C].Blocking()` and
`NoBlockingCapacity`. No first-party code uses them. ASYNC-WORKERS-001
implements BlockingExecutor.

**Deletes.** `Std.Sys.Threading` (`StartThread`, `JoinThread`,
`CurrentThreadId`, `NativeThreadHandle`, `NativeThreadStart`; 8 exported
externs) and `Std.Sys.Scheduling` (`YieldThread`, `SleepMilliseconds`; 5
exported externs); `ThreadStartError.Platform(i32)`; ThreadScope's public
fields; the old runtime-link shapes and their tests; the BlockingExecutor
exports.

**Migration.** The thread test fixtures (`RuntimeSupport`, the native thread
tests and the authority package lists in `TestHelpers`) move from
Std.Sys.Scheduling and Std.Sys.Threading to Std.Thread's utilities and the
Std.Sys grants, through the checked-in M4 script. No corpus file names
ThreadStartError's payload or ThreadScope's fields; positional Scope calls are
unchanged.

**Landable:** yes, and it completes the sprint. No Sys package of the old
layout serving threads, sync, time or scheduling remains.

## Out of scope

- **Async-owned work.** LeafLock, its region verifier and inventory entry
  (ASYNC-FRAMES-001); doorbells (CreateEventW, eventfd), IOCP, epoll and
  io_uring declarations (the async backends, plan §6); runtime grant and FIFO
  semantics, timers and the runtime mutex's `AllocError` (ASYNC-WAITABLES-001);
  `FakeMonotonic.Run` (async Sprints 2 and 4); `ThreadHandle.JoinValue`
  (ASYNC-SCOPES-001).
- **Other sprints.** Entropy, Errors and Memory in Sys (STD-MEMORY-001); civil
  time, ISO text, the `iso` specifier and Std.Random (STD-DATA-001);
  Std.Sys.Host, files, process, console and sockets with their
  `Deadline[SystemDomain]` waits (STD-PLATFORM-002).
- **Not in this design.** RwLock upgrade, downgrade, TryRead and TryWrite;
  reentrant reads; a native Semaphore, Barrier or channel; thread-local
  storage; safe detach; thread priority and affinity setting; cgroup v1
  quotas; Windows job-object CPU limits.
- **Later decisions.** A safe generative fake monotonic domain for native-thread
  tests; clocks minted at startup like System (SR12).
- **Targets.** Darwin and ARM64 (mappings are named, nothing is admitted); time
  zones and globalization (plan §12).

## Acceptance

1. **[M1]** Every new extern is declared once in the ABI base with its error
   channel and matches its C prototype and layout (T1). No exported extern is
   added outside the ABI base.
2. **[M1]** `Wait` returns at once on a value mismatch, and `TimedOut` only
   once `MonotonicNanoseconds` reached the deadline. Injected `EINTR` and
   `EAGAIN`, and an early or capped `ERROR_TIMEOUT`, give `Woken`. `WakeOne`
   wakes at most one waiter and `WakeAll` every waiter (T2, T3).
3. **[M1]** `MonotonicNanoseconds` never decreases across threads. `WallClock`
   agrees in epoch and unit on both targets with the host's independent UTC
   reading, to within a stated tolerance of seconds; the parity break it fixes
   is 369 years of epoch and a factor of 100 in unit. FILETIME conversion is
   exact on its boundary set, including times before 1970 (T4).
4. **[M1]** `SleepFor` and `SleepUntil` never return early by the monotonic
   clock, including after injected `EINTR`, an early timer completion and a
   rejected high-resolution flag (T5).
5. **[M1]** `Start` honors and rounds stack sizes, applies names cut to 15
   bytes at a UTF-8 boundary, and returns the injected NativeErrorCode on a
   creation failure; a naming failure is ignored; `Join` returns after the
   entry completes; `CurrentThreadId` is distinct among live threads;
   `YieldThread` returns nothing on both targets (T6).
6. **[M1]** NativeLock keeps mutual exclusion under two-to-eight-thread stress
   with recorded seeds; `TryLock` fails while the lock is held; an unlocked lock
   moved after use still works; `Create` makes no call (T7).
7. **[M1]** `AvailableParallelism` is at least 1, at most the affinity count,
   and equals the cgroup v2 quota rule where one applies; the injected
   affinity and cgroup failures fall back as specified; `PageSize` is 4096 on
   both admitted targets (T8).
8. **[M1]** Std.Runtime imports nothing from Std.Sys.Sync.Mutex, its runtime
   suites pass unchanged, and every projected crossing fact of its exports is
   unchanged (T9).
9. **[M1]** A production build of Std.Sys contains no test-point symbol, and
   its `.bki` facts equal the `runtime-test` build's (T10).
10. **[M2]** Duration constructors and arithmetic are exact. `Minutes`,
    `Hours`, `Add`, `Multiply` and `Divide` panic exactly at their first
    overflowing input and on a zero divisor, with static reasons. Divide
    truncates toward zero. Eq, Hash and Ord agree with the timeline (T11, T12).
11. **[M2]** `Instant.FromUnix` rejects nanoseconds of 10^9 or more with
    `InvalidComponent`; `Add`, `Subtract` and `Since` fail `OutOfRange` exactly
    at the i64 second bounds; pre-epoch values round-trip (T13).
12. **[M2]** Instants and deadlines of different domains do not mix (SEM019).
    Safe code cannot call `FromClockNanoseconds` or `FakeMonotonicClock.Create`.
    `After` saturates and is elapsed for a non-positive duration. `Min` picks
    the earlier deadline. `HasElapsed` and `Remaining` are exact (T14, T15).
13. **[M2]** Fake clocks advance as specified, a negative monotonic advance
    panics, and fake-clock tests reach no Sys sleep seam (T15).
14. **[M2]** Platform and Runtime declare no temporal type. Runtime's Until
    operations behave as before, `RuntimeMonotonicClock[C]` is reachable only
    through `Runtime[C].Monotonic()`, and the migrated corpus and deadline-domain
    cases pass (T14, T16, T18).
15. **[M2]** The clock-read lint rule holds over all Std packages above Sys and
    refuses a seeded violation (T17).
16. **[M2]** `Std.Sys.Time` and its 4 exported externs are gone; bsum relocks,
    builds and passes its goldens (T41, T42).
17. **[M3]** Models S1–S4 satisfy their invariants in SC and relaxed mode at
    the stated bounds, and all 12 mutations are detected with replayable
    counterexamples (T19, T20).
18. **[M3]** Mutex and RwLock keep mutual exclusion and reader sharing under
    two-to-eight-thread stress with recorded seeds. Under continuous reader
    arrival every writer iteration completes; the reader acquisitions between a
    writer's wait and its acquisition are recorded, and S2's liveness property
    is the proof of progress. No wake-up is lost when a test point pauses a
    thread at each protocol window: an unlock between spin and swap; a wake
    between a sequence read and its wait (T21, T22).
19. **[M3]** A Panic in an exclusive section poisons once; typed failure and a
    read-only Panic do not. Poisoned access releases the lock, then panics with
    "lock poisoned". Repair runs on poisoned state and clears the poison only on
    success. `IntoInner` reports Healthy or Poisoned (T23).
20. **[M3]** AT4: a consuming and a mutating capture both work. On a poisoned
    access the trace shows the lock released before the action's single
    cleanup. A Ready Once cleans up its initializer without invoking it. A Take
    capture without canonical cleanup is rejected. Source-free consumers behave
    the same on both lanes (T24, T40).
21. **[M3]** Once runs one initializer, retries after typed failure and Panic,
    panics on recursion, never reports false recursion in the tech #20 window,
    wakes its waiters, and makes no wake call when uncontended (T22, T25).
22. **[M3]** Condition: Wait releases and reacquires; NotifyOne and NotifyAll
    wake as specified; WaitUntil returns `DeadlineElapsed` only after the
    deadline; a mutex poisoned during the wait panics after the relock (T26).
23. **[M3]** `TryLock` returns None while held and Some when free, and never
    reaches the Wait seam (T27).
24. **[M3]** Lock construction takes no allocator and makes no allocation or Sys
    call. Uncontended Mutex, RwLock read and write, TryLock and the Once Ready
    path make no Wait or Wake call. Each Notify makes exactly one wake call. The
    uncontended `Mutex[i32].WithLock` has the STR IR shape (T27).
25. **[M3]** Crossing and ownership: the `synchronized-owner` rules hold;
    guards are NoSend and NoSuspend; a guard across `await` is SEM349; a lock
    over an obligation-free payload needs no `use`; a lock over a MustDrop
    payload is MustDrop and discharges it exactly once (T28).
26. **[M3]** The seven roles are gone from the inventory, the role table, the
    projection encoding and the grants. `facts concurrency` reports, for the
    migrated lock-order cases, the same findings as the recorded baseline. A
    user type named MutexGuard is not treated as a guard (T29, T30).
27. **[M3]** `Std.Sys.Sync.Mutex`, `Std.Sys.Sync.RwLock` and the Std.Sync
    creation types are gone. The runtime Mutex's callbacks are `must_drop func take` with
    a Look `self`, Runtime's `IntoInner` returns InnerState, and the runtime
    suites pass unchanged (T31).
28. **[M4]** Join outcomes are exact, and a child Panic reports its static
    reason. A requested stack is honored and names are applied (T32).
29. **[M4]** An injected Sys start failure returns Work with
    `Platform(NativeErrorCode)`; a start-record allocation failure returns
    `Allocation(Exhausted)`; nothing leaks (T33).
30. **[M4]** A stack below `MinimumStackBytes` panics with
    `StackBelowTargetMinimum` before allocating (T34).
31. **[M4]** A non-Send T, E or capture is rejected at the call; a generic
    helper with `requires T: Send + MustDrop` spawns (T35).
32. **[M4]** Scope joins every child on every body exit and on a child Panic,
    with an exact ordered event stream; a capacity rejection returns Work;
    ThreadScope exposes no field (T36, T37).
33. **[M4]** `Sleep` and `SleepUntil` never return early; `CurrentThreadId`,
    `YieldThread` and `AvailableParallelism` match Sys (T38).
34. **[M4]** The thread roles are bound to `Std.Sys.Threads.Start` and `Join`
    with the new shapes; each forged or old shape is rejected; source-free
    spawn, join and scope keep parity (T39, T40).
35. **[M4]** BlockingExecutor, BlockingSubmit and `Runtime.Blocking` are not
    exported, and no first-party code uses them (T41).
36. **[M4]** The five old packages are gone. The only exported externs outside
    the ABI base belong to the five packages STD-PLATFORM-002 replaces: 50 at
    `4972dbcc`, less any that STD-MEMORY-001 moved into the base. Each foreign
    function has one declaration (T41).
37. **[M4]** bsum's `--jobs` output equals its sequential output byte for byte,
    from source and source-free (T42).
38. **[all]** Every new export has a doc comment with a doc-tested example.
    Numeric policy passes, and unsafe code sits only in the listed modules
    (T43).

## Test plan

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | DIF + UNIT | each new extern against bindgen output from the target headers (the toolchain's Windows SDK; glibc in the digest-pinned Linux image); a C fixture asserting every layout's size, alignment, offsets and initializer; the Windows link of `synchronization` and `mincore` | both |
| T2 | NAT | Wait mismatch, WakeOne and WakeAll counts, timed waits, the Windows round-up and cap | both |
| T3 | FI | the `Sys.Wait` seam: injected `EINTR`, `EAGAIN`, `ETIMEDOUT` and early `ERROR_TIMEOUT` | both |
| T4 | NAT + EXH | wall-clock parity against the host UTC; monotonic order across threads; FILETIME conversion over its boundary set (S3 sample; full sweep is a recorded qualification run) | both |
| T5 | FI + NAT | sleeps never early, with injected `EINTR`, early completion and a rejected high-resolution flag | both |
| T6 | NAT + FI | thread start, join, stack depth probe, name readback through a fixture, injected creation and naming failures, id distinctness, YieldThread | both |
| T7 | NAT | NativeLock stress with two to eight threads and recorded seeds (S3 sample; full sweep is a recorded qualification run); TryLock while held; move after unlock | both |
| T8 | UNIT + NAT + FI | the `cpu.max` parser matrix (`max`, quotas below, at and above one period, malformed); affinity and sysconf fallbacks; the Windows group count; PageSize | both |
| T9 | SF + NAT | Runtime after the NativeLock migration: runtime suites; projected crossing facts equal to the baseline | both |
| T10 | STR | production Std.Sys has no hook symbol and the same `.bki` facts as the `runtime-test` build | both |
| T11 | UNIT + PROP | Duration constructors, normalization, Add, Subtract, Multiply, Divide; Eq, Hash and Ord against a model (recorded seeds) | both |
| T12 | ISO | Duration overflow and zero-divisor Panics and their reasons | both |
| T13 | UNIT | Instant bounds, pre-epoch round trips, FromUnix rejection | both |
| T14 | COR fail | domain mismatch (SEM019); safe calls to the unsafe mints; Platform's deleted temporal names | both |
| T15 | UNIT | After saturation, HasElapsed, Remaining, Min, DeadlineOutcome; fake clocks (no Sys sleep seam reached) | both |
| T16 | NAT | SystemClock against Sys WallClock; SystemMonotonicClock order; RuntimeMonotonicClock through `Runtime.Monotonic()` | both |
| T17 | LINT + HAR | the clock-read rule and the frozen-predecessor importer rule, each refusing a seeded violation | Windows |
| T18 | COR run | the rewritten same-name case; Runtime Until operations | both |
| T19 | MOD | S1–S4 in SC and relaxed mode at the stated bounds | both |
| T20 | MOD | mutations 1–12, each found and replayed | both |
| T21 | NAT | Mutex and RwLock stress: exclusion and reader sharing as counted invariants; writer iterations complete under continuous readers, with the reader counts recorded (S3 sample; full sweep is a recorded qualification run) | both |
| T22 | FI + NAT | interleavings paused at the Wait, Wake and NativeLock seams: unlock between spin and swap; wake between sequence read and wait; the Once owner-id window | both |
| T23 | UNIT + COR + ISO | poison, Repair, typed failure, read-only Panic, the "lock poisoned" Panic text, IntoInner | both |
| T24 | COR + FI | AT4 consuming and mutating captures; the poisoned-access cleanup order by trace; Once Ready cleanup; a Take capture without canonical cleanup (fail) | both |
| T25 | NAT + ISO | Once: single initializer, retry after failure and Panic, recursion Panic, waiter wake | both |
| T26 | NAT | Condition: Wait and Notify, NotifyAll, WaitUntil deadline, poisoned mutex after wake | both |
| T27 | STR | uncontended lock IR shape; zero Wait and Wake calls on uncontended paths and TryLock; one wake per Notify; no allocation or Sys call at construction | both |
| T28 | COR run + fail | crossing rules; guards NoSend and NoSuspend; the migrated SEM349 cases; no `use` for an obligation-free payload; once-only discharge of a MustDrop payload | both |
| T29 | DIF + UNIT | `facts concurrency` on the lock-order cases against the baseline; a lookalike MutexGuard type; forged lock-order projection paths still rejected | both |
| T30 | UNIT | the seven roles absent from the inventory, the role table and the encoding; a forged role spelling rejected (BKI156) | both |
| T31 | NAT + COR | Runtime mutex AT4 signatures with Look `self`; InnerState; runtime suites | both |
| T32 | NAT | Spawn and Join outcomes, including the Panicked reason; requested stack depth; names | both |
| T33 | FI | start failure at `Sys.Threads.Create` with CountingAllocator balance; start-record failure with FailingAllocator | both |
| T34 | ISO | `StackBelowTargetMinimum` Panic | both |
| T35 | COR fail + run | Send bounds (SEM095, SEM297); a generic helper that spawns | both |
| T36 | NAT | Scope joins on every body exit and child Panic; exact ordered events; capacity rejection; stack and name options | both |
| T37 | COR fail | ThreadScope field access; a `ThreadStartError.Platform` match on an `i32` payload | both |
| T38 | NAT | Std.Thread utilities against Sys | both |
| T39 | UNIT | thread-role shape negatives: the old two-parameter start, a Bool join, forged roles; every required hostile-evidence dimension | both |
| T40 | SF | Std.Time, Std.Sync, Std.Thread and the new Std.Sys modules through `.bki`; lock-order summaries and crossing facts projected; spawn, join and scope parity; AT4 parity | both |
| T41 | UNIT | export-extern audit: deleted packages absent; one declaration per symbol; only the STD-PLATFORM-002 packages export externs outside the base; no first-party BlockingExecutor use | Windows |
| T42 | NAT | bsum goldens with `--jobs 1`, `--jobs 4` and the default, from source and source-free | both |
| T43 | DOC + LINT | doc-tested examples of every new export; numeric policy; unsafe-module placement | both |
| T44 | MEAS | the rows of Performance evidence | Windows, Linux |

Each new F# test file (for example the Sys and Sync native suites and the
Std lock models) gets its `development/test-affinity.json` rule.

## Review surfaces

1. **Sys substrate and compiler contracts.** The ABI base against C prototypes,
   layouts, constants, error channels and link inputs; Wait, Clock, Sleep,
   Threads, NativeLock and System semantics and target parity; test-point
   seams and their absence from production; the thread-role contract change
   (DeclarationContracts, HirAuthority, NativeThreadPlan, LlvmConcurrency,
   projection) and its grants; the deletion of the seven roles and the
   lock-order re-key; the identity delta. It checks spec alignment, strategic
   maintainability and test adequacy within this surface.
2. **Concurrency protocols and ownership.** Mutex, RwLock, Once and Condition
   under RC11 (models, mutations, memory orders); poison and Repair; AT4
   cleanup order; exit-aware guards; conditional MustDrop and payload
   discharge; crossing through `synchronized-owner`; Thread start, join,
   rollback and Scope containment; Send bounds and the stack minimum;
   NativeLock's unsafe contract and its fitness for LeafLock; the Runtime
   migrations without behavior change. Same three checks within the surface.
3. **Time, API and evidence.** Std.Time values, arithmetic boundaries, clock
   domains and minting, fake clocks, and the Platform and Runtime temporal
   migration; the signature tables against SR20, SR33, SR34 and Foundation;
   the source profile (named constants, unsafe lists, docs); test adequacy
   against this plan; the STR and MEAS rows; the flagship; the greenfield
   searches; documents and ledgers. Same three checks within the surface.

## Greenfield

- **Adds:**
  - `Std.Sys` modules Threads, Wait, Clock, NativeLock and System, with their
    ABI-base declarations and test points;
  - `Buk.Std.Time`; RuntimeMonotonicClock and `Runtime.Monotonic()`;
  - inline Std.Sync locks, Condition and TryLock; the Std lock models;
  - the lock-order guard identities; Std.Thread's stack, name and utility
    surface.
- **Deletes:**
  - packages: Std.Sys.Scheduling, Std.Sys.Sync.Mutex, Std.Sys.Sync.RwLock,
    Std.Sys.Threading and Std.Sys.Time (44 exported externs at `4972dbcc`);
  - Std.Sync's old implementation, creation types and guard fields;
  - Platform's and Runtime's temporal declarations, `MonotonicNow`,
    `MonotonicRate` and `Runtime.Deadline(ticks)`;
  - `RuntimeMutexInner`; the BlockingExecutor exports;
  - compiler: the seven roles by symbol (M3), the old runtime-link shapes and
    the `i32` start-error plan (M4), with their tests.
- **Callers:** every user in `lib/` (including Std.Runtime), `dogfood/` and
  `tests/` migrates in the milestone that deletes its route.
- **Stale references that reach zero** (in `lib/`, `src/`, `tests/`,
  `dogfood/`, `std/`, `language/` and `status/`; the decision log keeps
  history):
  - `Std.Sys.Scheduling`, `Std.Sys.Threading`, `Std.Sys.Time`,
    `Std.Sys.Sync.Mutex`, `Std.Sys.Sync.RwLock`;
  - `NativeMutex`, `NativeRwLock`, `NativeThreadHandle`, `NativeThreadStart`,
    `StartThread`, `JoinThread`, `SleepMilliseconds`;
  - `MutexCreate`, `RwLockCreate`, `MutexStartFailure`, `RwLockStartFailure`,
    `LockCreateError`, `RuntimeMutexInner`;
  - `mutex-acquire`, `mutex-scoped-acquire`, `rwlock-read-acquire`,
    `rwlock-write-acquire`, `rwlock-scoped-read-acquire`,
    `rwlock-scoped-write-acquire`, `lock-guard-release`, `MutexAcquire`,
    `MutexScopedAcquire`, `RwLockReadAcquire`, `RwLockWriteAcquire`,
    `RwLockScopedReadAcquire`, `RwLockScopedWriteAcquire`, `LockGuardRelease`;
  - `MonotonicNow`, `MonotonicRate`, `MonotonicTicksPerSecond`,
    `WallClockTicks`, `MonotonicTicks`, `MonotonicFrequency`,
    `DeadlineReached`, `Deadline.Earliest`;
  - `BlockingExecutor` and `BlockingSubmit` in `lib/`, `tests/` and
    `dogfood/` (the design text of runtime-async.md stays for
    ASYNC-WORKERS-001).

## Identity and ledger delta

| Item | Change | Milestone |
| --- | --- | --- |
| `buk.trusted/mutex-acquire`, `mutex-scoped-acquire`, `rwlock-read-acquire`, `rwlock-write-acquire`, `rwlock-scoped-read-acquire`, `rwlock-scoped-write-acquire`, `lock-guard-release` | deleted from `trusted-runtime-bridges`. Their deShim disposition moves from STD-RUNTIME-001 to this sprint. The family keeps `runtime-scope-spawn` for ASYNC-SCOPES-001, and its hostile-evidence representatives move to that identity. | M3 |
| `Buk.Std.Sync/Std.Sync/type/MutexGuard`, `ReadGuard`, `WriteGuard` | added: authenticated support identities keyed only by the lock-order analysis; no lowering; evidence: ordinary-lookalike, HIR, MIR and projection forgery denial, registry governance | M3 |
| `synchronized-owner` grants | added for NativeLock (Buk.Std.Sys) and for Mutex, RwLock, Once and Condition (Buk.Std.Sync) | M1, M3 |
| `buk.trusted/foreign-thread-start-support`, `foreign-thread-join-support` | re-keyed from `Buk.Std.Sys.Threading` StartThread and JoinThread to `Buk.Std.Sys` `Std.Sys.Threads.Start` and `Join`; shapes change; signature-shape and forgery evidence rerun | M4 |
| `retained-callback-start`, `retained-callback-finish`, `structured-callback-scope`, `structured-child-start` | same declarations with new shapes; evidence rerun | M4 |
| Test points | instances of TEST-POINTS-001's inventory entry; no new primitive | M1 |
| NativeLock and Wait | not compiler primitives: ordinary Buk over ABI-base externs, inventoried in the ABI-base extern list with their error channels. ASYNC-FRAMES-001's LeafLock entry names NativeLock as its substrate. | M1 |
| Authority grants | issued for Buk.Std.Sys (new modules and roles), Buk.Std.Time, Buk.Std.Sync and Buk.Std.Thread; removed for the five deleted packages; the test authority package lists follow | each |
| `status/stdlib-capabilities.json` `std.temporal` | new row split from `std.temporal-globalization`, which keeps zones, TZDB and globalization (Era 4). `std.temporal` becomes `implementation-active` with T11–T16 and T40 as evidence; STD-DATA-001 M3 completes it. | M2 |
| `std.advanced-concurrency` | evidence that names tests of the deleted packages is re-pointed to T19–T38; the state stays `implementation-active` (its async and Beacon blockers remain) | M3, M4 |
| `status/language-capabilities.json` `lang.advanced-concurrency` | `ADVCONC001.lock-order` re-pointed to T29; no state change | M3 |
| `status/compiler-architecture.json` | updated only if a compiler file is added | M3, M4 |

## Performance evidence

**STR gates** (deterministic; SR3):
- uncontended `Mutex[i32].WithLock` at O2: one acquire `cmpxchg`, the
  inlined action, one release `xchg` and a branch to an out-of-line wake path,
  with no call on the uncontended path (T27);
- zero Wait and Wake calls for uncontended Mutex, RwLock read and write,
  TryLock, the Once Ready path and an uncontended Once initialization (T27);
- exactly one wake call per Notify (T27);
- no allocation and no Sys call when a lock, Once or Condition is created
  (T27);
- one allocation, from `in storage`, per Spawn, released after Join (T33);
- one `clock_nanosleep` per uninterrupted Linux sleep and one waitable timer
  per Windows `SleepUntil` (T5);
- `NativeLock.Lock` and `Unlock` lower to direct calls of the native functions
  (T7).

**MEAS rows** (recorded against STD-HARNESS-001's pinned baselines, never
gates; T44):

| Row | Baseline |
| --- | --- |
| uncontended Mutex lock and unlock | Rust `std::sync::Mutex` |
| contended Mutex with 2, 4 and 8 threads | Rust `std::sync::Mutex` |
| RwLock with 8 readers and 1 writer | Rust `std::sync::RwLock` |
| Once Ready path | Rust `std::sync::OnceLock` |
| Condition ping-pong | Rust `std::sync::Condvar` |
| NativeLock uncontended | C SRWLOCK and `pthread_mutex_t` |
| thread spawn and join | Rust `std::thread::spawn` |
| 1 ms sleep lateness distribution | Rust `std::thread::sleep` |
| `MonotonicNanoseconds` read | Rust `Instant::now` |

The sprint also records, before and after each milestone: bsum warm compile
time, Std cold compile time, suite time and the numeric-policy session imports
(SB15; above 85% of the limit stops the sprint).

**`mirWork` gate** (plan §7.5; performance plan risk K5, decision MW1).
Each landing runs the strict numeric policy three times, and `mirWork` must
be equal in all three. The per-package own and replayed `mirWork` table is a
landing artifact, recorded beside the receipt with its change against the
sprint's base. A landing above 85% of `MaxMirWork` stops the sprint until the
owner decides; the budget is never raised to pass.

## Flagship use

bsum summarizes its file inputs in parallel with `Std.Thread.Scope` (lands
with M4). M1–M3 land no flagship change; each records an SR1 exception
naming M4 as the landing that carries the use (P3).
- New option `--jobs <n>`: a positive integer; the default is
  `AvailableParallelism()`, and `--jobs 1` is sequential. A malformed or zero
  count is a usage error (exit 2).
- Files are split into at most `n` contiguous groups. Each Scope child
  summarizes one group into its own disjoint part of a preallocated result
  table (`SplitAtMut`).
- Standard-input inputs (`-`) are summarized on the main thread in argument
  order, so SI4's read-where-the-last-stopped rule holds.
- Rows and error messages print in argument order, and exit statuses are
  unchanged.
- The black-box golden test runs `--jobs 1`, `--jobs 4` and the default, from
  source and source-free, and requires byte-identical output (T42).
- README and PAIN-POINTS record the option and any friction.

## Adoption list

Stand-ins this sprint creates (SB8):

| Stand-in | Owner that removes it |
| --- | --- |
| The runtime Mutex's `NotCreated` case is unreachable after M1 | ASYNC-WAITABLES-001 (`AllocError`, SR20) |
| Runtime's Until operations poll RuntimeMonotonicClock | ASYNC-WAITABLES-001 (timers) |
| Native-thread tests mint fake monotonic time through `unsafe FakeMonotonicClock.Create` | a later owner decision on a safe generative fake domain (Out of scope) |
| RuntimeConfig's worker and blocking stacks do not yet check `MinimumStackBytes` | ASYNC-WORKERS-001 (StackBelowTargetMinimum) |

Stand-ins this sprint removes: Std.Runtime's `MonotonicInstant`, `Deadline`
and `MonotonicNow` (STD-TIME-001's list); ThreadScope's public fields and the
BlockingExecutor export (STD-PLATFORM-001's list); repeatable `func action`
lock callbacks and `func init` (AT4); the seven bootstrap-temporary lock roles.

## Exit and stop conditions

- **Landable boundaries:** after M1, M2, M3 and M4. Each deletes exactly the
  old packages whose last consumer it replaced; the frozen predecessors and
  their importers are listed per milestone.
- **W4:** a milestone that is not clear after two review rounds or twelve
  hours is split, and the finished milestones land at the previous boundary.
- **Stop rules:**
  - a failing entry probe stops its milestone before production edits and
    records the owner;
  - a counterexample in an unmutated lock model, or a mutual-exclusion
    violation or lost wake-up on either lane, stops the sprint until the
    protocol is repaired; a watchdog success is never proof;
  - without exit-aware cleanup (P7), M3 stops: no trusted role stays beside a
    Buk lock, and no pre-set poison flag stands in for it;
  - without exact variadic calls (P1), the Linux Wait stops: no fixed-arity
    `syscall` declaration is added;
  - if the thread-role contract cannot be made source-free sound, M4 stops and
    records the projection blocker;
  - test hooks never ship in a production build;
  - a platform contradiction becomes a typed failure plus a decision entry,
    never a silent difference (SB4).
- **`mirWork`.** A landing whose `mirWork` (strict numeric policy, three equal
  runs) exceeds 85% of `MaxMirWork` stops the sprint until the owner decides;
  the budget is never raised (plan §7.5, MW1).

## Documents and ledgers to update

- **Std owners:**
  - `std/synchronization.md`: SR20 construction, Condition, TryLock, opaque
    guards with Get and GetMut, the protocols, conditional MustDrop, the
    lock-order key; the atomics section points to Kernel (SR4);
  - `std/native-threading.md`: NativeErrorCode, the stack minimum, names, Send
    bounds, opaque ThreadScope, the utilities and the Sys substrate;
  - `std/temporal.md`: Std.Time as owner, Duration rules (D3), minting,
    SystemDomain, fake clocks, DeadlineOutcome, `Min` for deadlines;
  - `std/platform-io.md`: time leaves Platform;
  - `std/package-architecture.md`: Std.Time, the Sys modules, the deleted
    packages and the migration table;
  - `std/foundation-api.md`: the Std.Time, Std.Sync, Std.Thread and Runtime
    mutex blocks; the Runtime start-failure line becomes `AllocError` (SR20).
- **Runtime text:** none. STD-REWRITE-OWNERS-001 applied SR20's sentence to
  runtime-async.md, and ASYNC-WAITABLES-001 implements the `AllocError` start
  failure.
- **Language owners:** `language/concurrency.md` (lock-order analysis keys on
  the Std.Sync guard identities).
- **Decision log** (`proposed` entries): the lock-order key (F16); the
  monotonic minting rule (sceptic #36); the 15-byte name limit on every target;
  NativeLock's movable-when-unlocked target fact; the stack constants.
- **Status:** `status/compiler-primitives.json`, `status/stdlib-capabilities.json`,
  `status/language-capabilities.json` and, if needed,
  `status/compiler-architecture.json`, as the delta table states.
- **Development:** `development/test-affinity.json` (new test files).
- **Flagship:** `dogfood/bsum/README.md` and `PAIN-POINTS.md`.
