# Zaken engineering design: the task runtime (RT)

Status: design for review. Nothing here is implemented, and no number in this
document is a measurement. Every budget is a target, and the runtime prototype
of M1 exists to falsify it.

The proposal chapter is [../07-concurrency.md](../07-concurrency.md). The
semantics it commits to are fixed: no colour, structured `scope`, typed and
level-triggered cancellation, `local` instead of `Send`/`Sync`. This document
specifies the **first runtime** that implements those semantics: stackful
tasks on an M:N work-stealing scheduler, written in Zaken in `std/task`, over
a handful of compiler intrinsics. It also fixes the **pre-decided fallback**, so that
an abandonment at M1 changes no program.

## 1. Purpose and scope

The runtime owns:
- the M:N scheduler: slots, worker threads, run queues, stealing;
- task stacks: reservation, commit on demand, guard zones, pooling;
- the context switch contract with CG;
- one I/O poller per slot (IOCP, epoll, kqueue; io_uring later);
- timers;
- `task.Blocking`, the blocked-worker monitor, `PinToThread`, task-local
  storage;
- the cancellation mechanics: the flag, its checks, `Shield`, masking during
  drops, the drain of pending kernel I/O;
- the lowering contracts of `scope`, `spawn`, `Wait` and scope handles with
  the compiler;
- freestanding and single-thread modes;
- the M1 prototype, its measurements and its written abandonment criteria.

**Non-goals:**
- **No preemption in 1.0.** A CPU-bound task keeps its worker until it blocks
  or calls `task.Yield()`. Other workers steal the remaining queue. The monitor
  reports long-running tasks; it does not interrupt them.
- **No stackless lowering in 1.0** (07 §7.10). The language permits it later.
- **No million-task target.** The target is 100,000 tasks on 16 GB (07 §7.8).
- **No detached tasks** and no unstructured `go`.
- **No thread-local storage for users.** Task-local storage only.
- **No in-process panic recovery.** A panic in any task aborts the process.
- **No runtime on WebAssembly or MMU-less targets** (`--runtime none`).

## 2. Owner

| Path | Content |
| --- | --- |
| `std/task/rt/sched.zk`, `slot.zk`, `worker.zk` | Slots, workers, run queues, stealing, idle protocol |
| `std/task/rt/stack.zk`, `stack_windows.zk`, `stack_posix.zk` | Reservation, commit, guards, pools, overflow handlers |
| `std/task/rt/context.zk` | Contexts for `StackStart`/`StackSwitch`; Windows TEB values for new stacks |
| `std/task/rt/park.zk` | `Waiter`, `Park`, `Wake` |
| `std/task/rt/poll_iocp.zk`, `poll_epoll.zk`, `poll_kqueue.zk`, (M6) `poll_uring.zk` | Per-slot pollers |
| `std/task/rt/timer.zk` | Hierarchical timer wheel per slot |
| `std/task/rt/blocking.zk`, `monitor.zk` | Blocking pool; blocked-worker monitor |
| `std/task/rt/entry.zk` | `Start` (lang item L20), start-up, shutdown |
| `std/task/scope.zk` | `Scope` (lang item L18), `Task[T, E]`, failure claim |
| `std/task/cancel.zk` | `CancelMask` (lang item L19), `Check`, `Shield`, `Within` |
| `std/task/local.zk`, `pin.zk` | Task-local storage; `PinToThread` |

The intrinsics I19–I21 ([12-std](12-std.md) §3.3) are lowered by CG
([09-codegen](09-codegen.md)); their contracts are fixed here. The MIR shape of
`scope` and `spawn` is owned by [05-mir](05-mir.md), and the scope borrow
region and `Shareable` checks by [06-borrowck](06-borrowck.md) and
[07-analyses](07-analyses.md); this document owns the call sequence they lower
to.

**Review tier:** all of `std/task` and every change to the contracts in §3.3
are Tier 3 (00 §10). One writer edits `std/task/rt` per wave.

## 3. Interfaces

### 3.1 Public API (`std/task`, Zaken signatures)

```zaken
// Zaken proposal (Std)
export enum Cancelled { @cancellation Cancelled }            // the error of Check and of Task.Wait on a cancelled child
extend Cancelled: Error, Display

export func Check() fails Cancelled                          // CPU loops (05 §5.8)
export func Yield()                                          // lets other tasks of this worker run
export func Shield[T, E: Owned](f: () => T fails E): T fails E
export func Within[T, E: Error](limit: time.Duration, f: () => T fails E): ?T fails E
export func WithinOrFail[T, E: Error](limit: time.Duration, f: () => T fails E): T fails E | Timeout
export func Blocking[T: Owned + Shareable, E: Owned + Shareable](f: () => T fails E): T fails E | Cancelled
export func PinToThread()
export func Unpin()
export func Workers(): int

export struct Task[T, E: Owned] {                            // a move-only view of its scope (07 §7.2)
    export func Wait(take self): T fails E | Cancelled
    export func Cancel(self)                                 // does not fail the scope
    export func IsDone(self): bool
}
@lang(.Scope) export struct Scope { … }                      // see §3.3
extend Scope {
    export func Spawn(self, f: take () => void)              // `fails Never` lambdas only (07 §7.2)
    export func SpawnWith(self, options: SpawnOptions, f: take () => void)
}
export struct SpawnOptions { export stackReserve: int }      // bytes; default 256 KiB

export struct Local[T: Owned] {                              // task-local storage (§7.11)
    export func Declare(name: str): Local[T]                 // evaluated in a `const`
    export func Get(self): ?view T
    export func Set(self, take v: T)
    export func Remove(self): ?T
}
@lang(.CancelMask) export struct CancelMask {               // brackets emitted around cleanup runs only (C7)
    export func Enter()
    export func Exit()
}
export enum EntryKind { Main
    Test }
@lang(.RuntimeStart) export func Start[E: Error](kind: EntryKind, name: str, body: (args: []str, in alloc) => int fails E): int
```

`Mutex`, `RwLock`, `Channel`, `Select` and `WaitGroup` are public Std types
([12-std](12-std.md) §4.4) built on `Park`/`Wake` (§7.5).

### 3.2 Internal API (`std/task/rt`)

```zaken
// Zaken proposal (Std, internal)
export enum WakeReason { Ready
    Cancelled
    TimedOut }
export enum ParkMode { Cancellable
    Uncancellable }

export struct Waiter {                                       // lives in the parked task's frame (INV-RT-2)
    task: *TaskHeader
    next: ?*Waiter
    prev: ?*Waiter
    reason: WakeReason
    timer: ?TimerEntry                                       // intrusive timer node
    payload: int                                             // bytes transferred, readiness bits
}
export func Park(change w: Waiter, mode: ParkMode): WakeReason
export func Wake(w: *Waiter, reason: WakeReason)            // callable from any thread
export func CancelPending(): bool                           // cancelled and maskDepth == 0
export func CurrentTask(): *TaskHeader
export func RegisterIo(handle: os.RawHandle): IoBinding     // binds to the current slot's poller
```

### 3.3 Contracts with the compiler

| Contract | Compiler side (owner) | Runtime side | Checked by |
| --- | --- | --- | --- |
| **C1 Context switch** | I19 `StackStart(ctx, stackTop, entry, arg)` writes a new task's initial context; I20 `StackSwitch(from, to)` saves the callee-saved set of §7.4, the stack pointer and, on Windows, the TEB's `StackBase`, `StackLimit` and `DeallocationStack` into `*from` and restores them from `*to`. Both are shipped assembly routines ([09-codegen](09-codegen.md) §7.8) | Std passes the stack top, the generic entry `rt.TaskMain` and the `*TaskRecord` | `runtime/context` corpus family; a per-target context test |
| **C2 Thread slot** | I21 `ThreadSlot` accesses three native TLS words per OS thread in the runtime object: the worker pointer (`GetWorker`/`SetWorker`), the FFI counter (`FfiCounter` returns its address) and the trace-ring pointer (`GetTraceRing`/`SetTraceRing`) | Each worker stores its `Worker` address at start and registers its counter address; the scheduler sets the trace-ring word to the running task's ring on every switch | `runtime/ffi-monitor` and `runtime/trace` cases |
| **C3 FFI bracket** | Around every `extern` call, CG increments the calling thread's FFI counter with a release store before the call and after it (odd = inside a foreign call) | The monitor hands a slot away when the counter stays odd across two ticks while the slot has work (§7.9) | as C2; see open item O-4 |
| **C4 Error capture** | For `captures errno` / `captures LastError`, CG reads `errno` (`__errno_location`, `__error`, `_errno`) or `GetLastError()` immediately after the call, in the same machine basic block (INV-MIR-11, INV-CG-9) | Tasks migrate only at park points (INV-RT-1), so the read happens on the calling thread | `ffi/errno` cases that clobber `errno` between two extern calls |
| **C5 Stack probes** | Every function whose frame exceeds the target's probe interval (4 KiB) probes each page in order (inline probes; `__chkstk` on Windows); C code compiled by `build.CompileC` gets `-fstack-clash-protection` | Guard zone ≥ 64 KiB below every stack (§7.3); the runtime checks at start-up that the zone is at least the probe interval, read as the compile-time target constant `build.Target.StackProbeInterval()` | `runtime/stack` overflow cases with 100 KiB frames |
| **C6 Scope lowering** | MIR lowers `scope`, `spawn` and scope handles as in [05-mir](05-mir.md) §7.9 (`Scope.Enter`; `Spawn`/`SpawnOwned` catalog operations; `Scope.Join` on the normal exit; the cancelling `Drop` of the scope state on every other exit, before the scope's own locals), plus the first-failure slot of §7.12 | `Scope` (L18) implements enter, spawn, claim, cancel and join | `concurrency/` corpus family; lattice TEST-L4 and TEST-L5; see open item O-5 |
| **C7 Drop masking** | Every cleanup run that still contains a drop or `defer` after elaboration is bracketed by `CancelMask.Enter()`/`CancelMask.Exit()` (L19; INV-ANL-4) | `Enter`/`Exit` adjust the task's `maskDepth`; `CancelPending` reads it | lattice TEST-L5 (a drop that locks a `Mutex` while cancelled) |
| **C8 Entry** | CG emits the platform entry (`main`, `wmain`) that calls `task.Start(.Main, "main", Main)` (L20). Each `test` block becomes a thunk calling `task.Start(.Test, name, body)`, listed in the CG data symbol `zaken_test_table`; the test binary's `Main` is the driver-generated `.zaken/gen/testmain.zk` | `Start` starts the runtime (once), runs the body as the first task on the process's main thread, prints a failure, returns the exit code (05 §5.11) | `runtime/entry` cases for exit codes 0, 1, `ExitCode`, 101 |
| **C9 Error-return traces** | In debug and test builds, each `fail` and propagating `try` (05-mir `TraceRecord`) stores its return address into the ring addressed by the trace-ring word: load the word, store at the ring's cursor, advance the cursor modulo 32 | The ring lives in the `TaskHeader` (05 §5.10); `Start` prints it when a failure leaves `Main`. Under `--runtime none`, the freestanding `Start` points the word at one static ring before calling the body, so a debug freestanding build never writes through null | `runtime/trace` cases, including a freestanding one |

**Facts:** the runtime produces no compiler fact and reads none. Task
crossing (`Shareable`) and the scope region are checked statically by ANL and
BCK before any of this code runs.

## 4. Data structures

```zaken
// Zaken proposal (Std, internal). Field order is not a compiler contract.
export struct TaskHeader {                       // at the top of the task's stack region
    state: AtomicValue[u32]                      // Runnable, Running, Parking, Parked, Notified, Done
    cancelled: AtomicValue[bool]                 // sticky (INV-RT-6)
    maskDepth: u32                               // written only by the task itself
    pinned: ?*PinnedThread
    stack: StackRegion
    context: Context                             // saved SP (and Windows TEB values)
    scopes: ?*ScopeState                         // innermost open scope of this task (a stack through `outer`)
    traceRing: TraceRing                         // error-return trace (05 §5.10): 32 return addresses and a cursor (C9)
    record: *TaskRecord
    locals: ?*LocalTable                         // task-local storage, allocated on first Set
}
export struct TaskRecord {                       // runtime slab; lives until its scope ends
    header: *TaskHeader
    scope: *ScopeState
    siblings: ListLinks                          // intrusive list of the scope's children
    waiter: ?*Waiter                             // the parent's Wait
    outcome: AtomicValue[u8]                     // Pending, Value, Error, ErrorClaimed, Cancelled
    slot: RawSlot                                // T or E, sized per spawn site
    argsBlock: RawSlot                           // the moved argument tuple
    entry: *u8                                   // compiler-generated thunk
}
export struct ScopeState {                       // L18 `Scope`; lives in the parent's frame
    owner: *TaskHeader
    outer: ?*ScopeState
    live: AtomicValue[u32]                       // unfinished children
    flags: AtomicValue[u32]                      // Failing, Cancelled, Joining
    children: ListHead
    joinWaiter: ?*Waiter
    lateFailures: AtomicValue[u32]               // failures after the first (07 §7.4)
    lock: SpinLock                               // guards `children` only
}
export struct Slot {                             // Go's "P": one per configured worker
    deque: ChaseLevDeque[*TaskHeader, 256]
    next: AtomicValue[?*TaskHeader]              // LIFO slot for the task just woken
    poller: Poller
    timers: TimerWheel
    stackPool: StackPool                         // up to 64 cached stacks
    tick: u32
}
export struct Worker {                           // one per OS thread running tasks
    slot: ?*Slot
    ffiCounter: *AtomicValue[u64]                // registered address of the C2 counter
    lastSeen: u64                                // the monitor's previous observation
    parkFutex: AtomicValue[u32]
    role: WorkerRole                             // Active, Spare, Pinned, Blocking
}
export struct Scheduler {                        // one per process, created by Start
    slots: []Slot
    injector: MpmcQueue[*TaskHeader]
    searching: AtomicValue[u32]                  // workers looking for work (anti-thundering-herd)
    spares: SpareList
    blockingPool: BlockingPool
    monitor: MonitorState
    globalStacks: StackPool                      // up to 1,024 cached stacks
}
```

The `TaskHeader` lives at the top of the stack region, so an idle task costs
its touched stack pages and nothing else; the `TaskRecord` (≈ 96 bytes plus
the result and argument slots) is a slab allocation freed at scope end, so a
result can be read after the child's stack has been pooled.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-RT-1 | A task runs on at most one worker at a time and changes worker only at a park point, never inside an extern call or between an extern call and its error capture | `runtime/migration` stress cases with `--sched-seed`; an assertion in `Park` that the FFI counter is even |
| INV-RT-2 | Stacks never move. A parked task's frame, and everything in it (waiters, timer entries, `OVERLAPPED`, borrowed buffers), stays valid until the task resumes | Oracle runs of the interpreter model; native ASan-style poison of pooled stacks in the stress build |
| INV-RT-3 | Every task stack has an inaccessible guard zone of at least 64 KiB of address space below its usable region; an overflow aborts with "stack overflow in task" and the task's spawn site, never corrupts memory | `runtime/stack` overflow cases on every host target |
| INV-RT-4 | No machine code compiled by Zaken skips the guard zone (contract C5) | A CG test over the object files: frames > 4 KiB without probes fail |
| INV-RT-5 | A `scope` expression does not complete, by any exit, while one of its children is unfinished; the join precedes the block's own drops | Lattice TEST-L4 exit axis (return, failure, cancellation, scope end) under the oracle |
| INV-RT-6 | Cancellation is sticky and level-triggered: once a task's flag is set it stays set, and it reaches every descendant, including children spawned after it was set | `concurrency/cancel-*` cases; lattice TEST-L5 |
| INV-RT-7 | While `maskDepth > 0`, no blocking operation fails with a cancellation case; every drop and `defer` sequence that calls user code runs masked (C7) | TEST-L5 drop and `Shield` cells |
| INV-RT-8 | An operation that issued a kernel request referencing task memory does not return, by any path, until the kernel has completed it or acknowledged its cancellation | IOCP and io_uring cancellation cases that poison the buffer after return |
| INV-RT-9 | The first failure of a scope is claimed exactly once; later failures are counted and dropped | `concurrency/first-failure` cases with many failing children |
| INV-RT-10 | Park, wake, mutex and channel fast paths allocate nothing | The leak-checking allocator's count over the runtime microbenchmarks |
| INV-RT-11 | With `--runtime single --sched-seed s`, a program's interleaving is a function of `s` | Double-run test on the `concurrency/` corpus |
| INV-RT-12 | When `Main` returns, exactly one task (Main's) exists; the runtime never tears down a live task | Assertion in `Start`; `runtime/entry` cases |
| INV-RT-13 | A wake is never lost: a `Wake` racing with `Park` either prevents the park or resumes the task | Seeded stress over `Park`/`Wake` pairs (10⁸ iterations at milestone exits) |

## 6. Requirements

All budgets are targets. "Gate" names the milestone whose exit requires it.

| ID | Requirement | Measure | Gate |
| --- | --- | --- | --- |
| REQ-RT-1 | **Idle task ≤ 16 KiB committed** | Commit charge (Windows) or resident set (Linux, macOS) of 100K tasks parked in `Channel.Recv`, minus the baseline, divided by 100K. Expected about 8 KiB on 4 KiB-page targets; one 16 KiB page on macOS arm64 | M1 (prototype), M4 (Zaken runtime) |
| REQ-RT-2 | **Switch ≤ 1 µs** (the abandonment criterion), target ≤ 100 ns | The switch is defined as: task A parks on a waiter, the worker selects task B from its own run queue, and B resumes. Measured as the per-round-trip time of two tasks ping-ponging over a channel on one worker, divided by two. The raw `StackSwitch` alone is reported separately (target ≤ 20 ns on x86-64 SysV, ≤ 40 ns on Windows x64 with the TEB update) | M1, M4 |
| REQ-RT-3 | Cross-worker wake latency ≤ 10 µs p99 on an idle machine | Ping-pong between tasks pinned to two slots | M4 (reported), M6 (gated) |
| REQ-RT-4 | **100K tasks on a 16 GB machine** | A 100,000-connection accept-and-echo server on Windows and Linux, each connection one task, total commit ≤ 2 GB, no failure | M1 (prototype), M5 (Zaken runtime with `net`) |
| REQ-RT-5 | Foreign-call overhead ≤ 5 ns per call (C3 bracket); a blocked foreign call loses its slot within 100 µs | Microbenchmark of an empty `extern` call; a `sleep(1)` foreign call with queued work measures the handoff delay | M1, M4 |
| REQ-RT-6 | Spawn plus join of an empty task ≤ 500 ns with a pooled stack | 10⁶ spawns into one scope, then join | M4 |
| REQ-RT-7 | Timer insert and cancel O(1); `Sleep(1 ms)` wakes within 2 ms p99 on an idle machine | Microbenchmark | M5 |
| REQ-RT-8 | CPU fan-out scales: 10⁶ tasks of ≈ 10 µs of work on 8 workers run ≥ 6× faster than on 1 | Benchmark | M4 (reported), M6 (gated) |
| REQ-RT-9 | Pollers give the same observable behaviour on IOCP, epoll and kqueue for TCP, UDP, pipes and files | The `net/` and `fs/` families pass on all hosts | M5 |
| REQ-RT-10 | `--runtime none` binaries contain no scheduler code | Symbol check on a freestanding hello-world | M4 |
| REQ-RT-11 | `--runtime single` runs every `concurrency/` case with one worker and no stealing | Corpus run | M4 |
| REQ-RT-12 | Process start of `Start` to the first instruction of `Main` ≤ 1 ms | Measurement on the three hosts | M4 |

## 7. Algorithms

### 7.1 Scheduler: slots, workers, stealing

- **Model.** Go's M:N structure. A *slot* (Go's P) owns a run queue, a poller,
  a timer wheel and a stack pool. There is one slot per configured worker
  (default: logical cores; `ZAKEN_WORKERS` overrides). A *worker* is an OS
  thread attached to at most one slot. Spare threads wait for a slot.
- **Run queues.** Each slot has a bounded Chase–Lev deque of 256 entries and a
  one-entry LIFO `next` slot. A task woken by the running task goes to `next`,
  which keeps message ping-pong on one core (tokio's rule). An overflowing deque
  moves half its entries to the global injector.
- **Spawn is help-first.** The child is pushed to the current slot; the parent
  continues. Fan-out loops therefore spawn all children before any parent
  `Wait`, and idle workers steal them.
- **Selection order per tick:** `next`; every 61st tick the injector first
  (fairness, as Go does); the local deque; the injector; stealing; the poller.
- **Stealing.** A worker with nothing to run increments `searching` (at most
  half the workers search at once), picks a random start slot, and steals half
  of the first non-empty deque. Failing that, it polls its own poller with a
  timeout equal to its next timer deadline, then parks its thread on its futex.
- **Waking idle workers.** Making work runnable while no worker is searching
  wakes one parked worker (eventfd, `PostQueuedCompletionStatus`,
  `EVFILT_USER`).
- **Complexity.** Push and pop O(1); steal O(1) amortized per stolen task.
- **Rejected:**
  - a single global queue (contention at 8+ workers);
  - child-first (work-first) spawning, which serializes fan-out loops;
  - thread-per-core without stealing (imbalance with uneven task sizes);
  - preemption by signals (Go 1.14), which needs safe points and signal-safe
    runtime state; reconsidered after 1.0 if the monitor's reports show starvation.

### 7.2 Task states and the parking protocol

States: `Runnable → Running → Parking → Parked → Runnable → … → Done`.
`Park(w)` sets `Parking`, re-checks the wake condition (and, for a cancellable
park, `CancelPending`), then switches away; the scheduler sets `Parked` after
the switch. `Wake` CASes `Parked → Runnable` and enqueues, or `Parking →
Notified`, in which case the parking task does not sleep (INV-RT-13).

### 7.3 Stacks

| Target | Reservation | Commit on demand | Guard zone | Overflow detection |
| --- | --- | --- | --- | --- |
| Windows x64 | `VirtualAlloc(MEM_RESERVE)` of guard + usable | Commit the top page (header plus first frames) and mark the page below it `PAGE_GUARD`. The kernel's stack-growth path extends the stack on a guard fault, which requires the TEB's `StackBase`, `StackLimit` and `DeallocationStack` to describe the running task's stack: Std updates them on every switch (§7.4) | 64 KiB reserved, never committed | Vectored exception handler on `STATUS_STACK_OVERFLOW` and on access violations inside a guard zone; `SetThreadStackGuarantee` on every worker leaves room for the handler |
| Linux x86_64, aarch64 | `mmap(PROT_NONE)` of guard + usable, then `mprotect` the usable part `PROT_READ \| PROT_WRITE` with `MAP_NORESERVE` semantics | The kernel commits pages on first touch | 64 KiB `PROT_NONE` | `SIGSEGV` handler on a per-worker `sigaltstack`; the fault address is checked against the current task's guard zone |
| Linux with `vm.overcommit_memory = 2` | as above, but the usable part stays `PROT_NONE` | The `SIGSEGV` handler grows the usable part by 16 KiB steps (Windows-style), so commit charge tracks use | 64 KiB | as above |
| macOS aarch64 | `mmap(PROT_NONE)` then `mprotect` | First touch | 64 KiB (four 16 KiB pages) | Mach exception or `SIGBUS`/`SIGSEGV` on `sigaltstack` |

- **Defaults.** Usable reservation 256 KiB; `SpawnOptions.stackReserve`
  overrides per spawn (minimum 64 KiB, maximum 1 GiB). `Main` gets 8 MiB.
- **Why a 64 KiB guard zone.** Guard address space costs nothing to commit.
  It catches frames up to 64 KiB in foreign code compiled without stack-clash
  protection, which contract C5 cannot reach.
- **Pooling.** A finished task returns its stack to the slot pool (LIFO, up to
  64) or the global pool (up to 1,024). Before pooling, pages beyond the top
  two are released when more than 32 KiB were committed (`madvise(MADV_DONTNEED)`
  on Linux, `MADV_FREE_REUSABLE` on macOS, `VirtualFree(MEM_DECOMMIT)` plus
  re-arming `PAGE_GUARD` on Windows). The monitor unmaps pooled stacks idle for
  more than 10 s.
- **Costs.** A pooled spawn costs no system call; a fresh one costs one
  `mmap`/`mprotect` pair or two `VirtualAlloc` calls.
- **Rejected:** segmented stacks (hot-split cliffs, Go abandoned them); copied
  stacks (need precise pointer maps, which a non-GC language with raw pointers
  cannot provide); Windows fibers as the primary mechanism (they switch more
  state and are slower; they are the M1 fallback for Windows if TEB maintenance
  proves unreliable, DEL-RT-M1-3).

### 7.4 Context switch and initial contexts

I20 `StackSwitch` saves only callee-saved state, because the switch is an
ordinary call from the compiler's point of view (everything caller-saved is
already spilled). I19 `StackStart` writes the context a new task starts from.
Both are shipped assembly routines ([09-codegen](09-codegen.md) §7.8); this
table is the contract they implement.

| Target ABI | Saved and restored by `StackSwitch` | Initial context written by `StackStart` |
| --- | --- | --- |
| x86-64 SysV (Linux) | `rbx rbp r12 r13 r14 r15`, `rsp`, MXCSR, x87 control word | Stack top 16-byte aligned; resume address = the routine's start trampoline; `r12` = `arg` (the `*TaskRecord`); `r13` = `entry` (`rt.TaskMain`); other slots zero |
| x86-64 Windows | `rbx rbp rdi rsi r12–r15`, `xmm6–xmm15`, `rsp`, MXCSR, x87 control word, and the TEB's `StackBase`, `StackLimit`, `DeallocationStack` | As SysV plus 32 bytes of shadow space; the TEB values describe the new stack's reservation and committed top |
| AArch64 (Linux, macOS) | `x19–x28`, `x29`, `x30`, `sp`, `d8–d15`; `x18` untouched on macOS | Resume address = trampoline; `x19` = `arg`; `x20` = `entry`; `sp` 16-byte aligned |

The trampoline moves `arg` into the first argument register, calls `entry`,
and traps if that returns. It names no Std item: `entry` comes from Std. A
per-target test starts a context, switches into it, and checks the argument,
the alignment and, on Windows, that a guard-page fault in the new task grows
its stack.

### 7.5 Waiters, mutexes, channels

All blocking Std types use intrusive `Waiter` nodes in the waiting task's frame
(INV-RT-2), so blocking allocates nothing (INV-RT-10).
- `Mutex[T]`: one word holding a locked bit and a queue-lock bit, with an
  intrusive FIFO of waiters (the `parking_lot` design). An uncontended lock is
  one CAS; an unlock with waiters hands off to the first waiter after a short
  spin (eventual fairness after 0.5 ms of barging, as `parking_lot` does).
- `Channel[T]`: a bounded ring buffer with two waiter queues; `Send(take v)`
  fails with `SendError[T]` that carries `v` back (05 §5.12).
- `Select`: registers one waiter node per arm in the frame; the first wake wins
  by CAS on a shared selection word; the others are unlinked before return.

### 7.6 Per-slot I/O pollers

| Backend | Model | Registration | Operations |
| --- | --- | --- | --- |
| IOCP (Windows) | Completion | A handle is associated with the completion port of the slot that first uses it (permanent, as Windows requires); `FILE_SKIP_COMPLETION_PORT_ON_SUCCESS` avoids packets on synchronous success | Sockets (`WSARecv`, `WSASend`, `AcceptEx`, `ConnectEx`) and overlapped files; the `OVERLAPPED` lives in the waiter. Console and non-overlapped handles go to the blocking pool |
| epoll (Linux) | Readiness, edge-triggered | One `epoll_ctl(ADD)` per descriptor, `EPOLLIN \| EPOLLOUT \| EPOLLRDHUP \| EPOLLET`; per-object reader and writer waiter slots | Non-blocking syscall first; on `EAGAIN`, park on readiness. Regular files go to the blocking pool (epoll cannot wait on them) until io_uring |
| kqueue (macOS) | Readiness, `EV_CLEAR` | One `kevent` registration per filter | As epoll |
| io_uring (Linux, M6, optional) | Completion | Per-slot ring | Files and sockets; chosen at start-up by feature detection, if the M6 measurement shows a gain |

- **Binding and locality.** An I/O object binds to the slot of its first use.
  Its readiness or completion wakes enqueue the task on that slot; stealing
  redistributes.
- **Polling.** A worker polls its own slot's poller without blocking every
  61st tick and whenever its queues are empty, and blocks in it, with the next
  timer deadline as the timeout, when it has nothing else to do.
- **Rejected:** one global poller thread (an extra hop per wake); readiness on
  Windows through AFD polling (undocumented interfaces; completion I/O is the
  supported model).

### 7.7 Cancellation mechanics

1. **The flag.** `t.Cancel()` and scope failure set `cancelled` on the target
   and then walk its open scopes' children with an explicit work list (no
   recursion). Each task found parked in a cancellable wait is woken with
   `Cancelled`. A child spawned into a scope whose owner is cancelled starts
   cancelled (INV-RT-6).
2. **Checks in blocking operations.** Every blocking Std operation follows one
   pattern:

   ```zaken
   // Zaken proposal (Std, internal)
   export func Recv(change self): T fails RecvError {
       if rt.CancelPending() { fail .Cancelled }                  // entry check
       if self.TryRecvFast() is .Some(v) { return v }
       var w = rt.Waiter.New()
       self.receivers.PushBack(change w)
       let reason = rt.Park(change w, .Cancellable)
       match reason {
           .Ready => return self.TakeHandedOff(change w)
           .Cancelled => { self.receivers.Unlink(change w); fail .Cancelled }
           .TimedOut => { self.receivers.Unlink(change w); fail .TimedOut }
       }
   }
   ```

   `CancelPending()` is `cancelled and maskDepth == 0`. A cancellable `Park`
   returns `Cancelled` at once if it is pending.
3. **`Shield(f)`** is `CancelMask.Enter()`, `f()`, `CancelMask.Exit()` on every exit.
4. **Masking during drops** (contract C7). `maskDepth` is task-private, so the
   mask costs one load of the current task and one non-atomic add. Drops and
   `defer`s that block (a `Mutex.Lock` in a `Drop`, a channel send that returns
   a pooled object) therefore complete instead of failing.
5. **Drain of pending kernel I/O** (INV-RT-8):
   - IOCP: `CancelIoEx(handle, &waiter.overlapped)`, then an uncancellable park
     until the completion packet arrives. A packet that reports success means
     the operation completed: its result is returned, and the level-triggered
     flag fails the next blocking call. `ERROR_OPERATION_ABORTED` fails with
     `Cancelled`.
   - io_uring: `IORING_OP_ASYNC_CANCEL`, then wait for both completions; the
     same success rule.
   - epoll and kqueue: no kernel request outlives the syscall; cancellation
     unlinks the waiter.
6. **`Blocking(f)`** waits for `f` even when cancelled, because `f` may borrow
   the caller's frame. If `f` completed, its result is returned; otherwise the
   next blocking call observes the flag.
7. **`Within(limit, f)`** is a deadline *cancel scope* on the current task: it
   pushes a deadline frame on the task's scope stack and arms a timer; on
   expiry the frame is marked cancelled and the task is woken as if cancelled.
   When `f` fails with a cancellation case caused by that frame (the frame is
   expired and no outer cancellation is set), `Within` returns `none`;
   otherwise the failure propagates. The flag is scoped to the frame, so it does
   not outlive `Within`. This runs `f` inline with no task and no stack; see
   open item O-2.

### 7.8 Timers

A hierarchical timing wheel per slot (Varghese and Lauck): six levels of 64
buckets with a 1 ms tick, covering about 2.2 years. Entries are intrusive nodes
in waiters, so arming allocates nothing. Insert and cancel are O(1); expiry is
O(1) amortized per entry, with cascading. A task woken by another cause
unlinks its entry under the wheel's lock (contended only when the task has
moved to another slot). Rejected: a binary heap (O(log n) cancel, which is the
common case for timeouts); a single global wheel (contention).

### 7.9 Blocking pool and the blocked-worker monitor

- **Blocking pool.** `Blocking(f)` enqueues a job holding `f` and the caller's
  waiter, and parks the caller. Pool threads start on demand, up to 512 by
  default, and exit after 10 s idle. Their thread slots hold no worker, so C3
  brackets on them are ignored.
- **The monitor** is one OS thread. Its period starts at 20 µs and doubles to
  10 ms while nothing changes (Go's sysmon schedule). Each tick, for each slot:
  - if the worker's FFI counter is odd and equal to the last observation, and
    the slot has runnable tasks or a due timer, the monitor detaches the slot
    and hands it to a spare thread (creating one if needed, up to 10,000
    threads);
  - when the foreign call returns, its worker finds its slot gone, pushes the
    current task to the injector and becomes a spare;
  - a task that has run for more than 10 ms without parking is reported as a
    trace event (no preemption).
- **Rejected:** marking only `@blocking` extern calls (the knowledge is not in
  signatures; P3 forbids inferring it); a fixed extra worker pool (wastes cores).

### 7.10 `PinToThread`

`PinToThread()` hands the current worker's slot to a spare thread and makes the
current OS thread a dedicated thread for this task, as Go's `LockOSThread`
does. Wakes of a pinned task go to its thread's futex; I/O objects stay bound to
slot pollers. `Unpin()` and task end return the thread to the spare list. `Main`
starts on the process's main thread, so a `Main` that pins itself before its
first park stays on it (needed by GUI and some C libraries).

### 7.11 Task-local storage

`task.Local[T]` keys are constants: `const RequestId = task.Local[u64].Declare("acme.dev/server.RequestId")`.
The key's identity is a 64-bit hash of the name computed at compile time; a
debug build checks at first use that no two keys with the same hash have
different types. The per-task table is a small vector of `(key, Box)` pairs
allocated from `mem.Heap` on first `Set`, searched linearly (tasks hold few
keys), and dropped at task end with cancellation masked. Children do not
inherit values. Rejected: thread-local storage (wrong under migration);
inherited contexts (hidden data flow; the parent passes values explicitly).

### 7.12 Lowering contract of `scope`, `spawn`, `Wait` (C6)

The MIR shape is [05-mir](05-mir.md) §7.9: `_s = Scope.Enter()`; spawns are
`Spawn`/`SpawnOwned` catalog operations; the normal exit calls
`Scope.Join(take _s)`; every other exit drops `_s`, and `Scope`'s `Drop`
cancels and joins; both come before the drops of the scope's own locals
(SCOPE-ORDER, INV-MIR-10). The runtime adds one element to that shape: the
**first-failure slot**, which makes the scope fail with the *first* failure
(07 §7.4) rather than with whichever error the body happens to propagate.

For `let v = try scope { body }` whose spawn sites fail with `E1 … En`, S4
computes `Es = Ebody | E1 | … | En` (07 §7.4), and lowering adds:

```
// pseudo-MIR over 05-mir §7.9
_s:  task.Scope = Scope.Enter()            // ScopeState in the parent's frame; linked into the task's scope stack
_ff: ?Es = none                            // compiler-typed first-failure slot, in the parent's frame
<body>
normal end:      Scope.Join(take _s)       // masked; waits for every child
                 if _ff is .Some(e) { fail e }   // a child failed first; drops of the scope's locals follow
                 value
failure edge e leaving the Task scope (body failure, including a Cancelled caused by a child's failure):
                 if Scope.ClaimFailure(_s) { _ff = widen(e) } else { drop e; Scope.CountLateFailure(_s) }
                 Drop(_s)                  // cancels the children, joins them (masked)
                 drops of the scope's locals, then: fail take _ff!
return / break edges leaving the Task scope:
                 Drop(_s)                  // cancels and joins; the scope's value is not produced
```

For `spawn F(a1, …, ak)`:
1. The arguments are evaluated in the parent by their declared modes into an
   environment tuple (05 §7.9). BCK has checked the borrowed ones against the
   scope region.
2. The compiler emits a thunk `__spawn_j(rec: *TaskRecord)`. It takes the
   environment from `rec.argsBlock` and calls `attempt F(args…)`.
   - `.Ok(v)` is stored in `rec.slot`.
   - For `.Err(e)`, it calls `Scope.ClaimFailure`. If the claim wins, it writes
     `widen(e)` into the parent's `_ff` through a pointer stored in the record,
     marks the outcome `ErrorClaimed`, and cancels the siblings and the
     parent's body (level-triggered, so the body's next blocking call fails and
     takes the failure edge above). Otherwise it stores `e` in `rec.slot` and
     counts a late failure.
   - A cancellation case (an `@cancellation` case, `TypeProps.cancel_case`,
     D-59) from a child that was explicitly cancelled with `Task.Cancel()`
     never claims and stays in the record (07 §7.4).

   The thunk is compiler-generated glue below the borrow checker; its single
   unsynchronized write to `_ff` is ordered by the claim's compare-and-swap, and
   the oracle runs it (TEST-O1).
3. The `Spawn` operation calls `Scope.Spawn[A, T, E](_s, take env, __spawn_j, &_ff)`,
   a thin generic shell over a non-generic `SpawnRaw` (sizes and alignments of
   the record's slots, entry, options), which returns `Task[T, E]`.

`Task.Wait(take self)` parks until the child is done, then moves the value out
of the slot, fails with `E` from the slot, or fails with `Cancelled` when the
error was claimed by the scope or the child never started. A scope handle
(`scope s { … }`) gives `s` as a view of `_s`; `s.Spawn(f)` is `SpawnOwned`
with a `take () => void` lambda that fails with `Never`, so it has no failure
path.

### 7.13 Modes

| Mode | Selected by | Scheduler | `scope`/`spawn` | Blocking I/O |
| --- | --- | --- | --- | --- |
| Multi-thread (default) | — | §7.1 | yes | parks the task |
| Single-thread | `--runtime single` | one slot, one worker, no stealing, no monitor handoff (foreign calls simply block) | yes | parks the task |
| Seeded | `--runtime single --sched-seed s` (tests) | as single, with seeded selection and injected yields at park points | yes | parks the task |
| Freestanding | `--runtime none` | none; L18 and L19 absent | rejected with a diagnostic | calls the platform directly |

### 7.14 The M1 prototype and its abandonment criteria

**What the prototype is.** A disposable runtime in the Phase 0 language (Rust,
16 §16.2): context switch in `global_asm!`, stacks and guards as in §7.3, the
scheduler of §7.1, IOCP and epoll pollers, the timer wheel, the monitor, and an
accept-and-echo server. It runs on Windows x64 and Linux x86-64.

**What it measures** (07 §7.11): REQ-RT-1, REQ-RT-2, REQ-RT-5, REQ-RT-4 (100K
connections) and the Windows guard behaviour (DEL-RT-M1-3).

**Abandonment criteria, written in advance:**
1. idle tasks commit more than 16 KiB each (REQ-RT-1) on Windows or Linux;
2. the switch of REQ-RT-2 costs more than 1 µs;
3. Windows guard pages cannot be made reliable: any DEL-RT-M1-3 case corrupts
   memory or hangs instead of aborting cleanly, with both the TEB approach and
   the fiber fallback.

**The pre-decided fallback, stage F1: an OS thread per task**, with identical
semantics. Each task is an OS thread with the same reservation, so the guard
comes from the OS. `Park` and `Wake` become a per-task futex. One poller thread
serves all I/O. `scope`, `spawn`, `Wait`, cancellation, masking, `Shield`,
`Within` and the lowering contract C6 are unchanged, so **no program and no
language rule changes**. The costs are accepted and written into REQ-RT-1..6:
about 20–40 KiB per task, microseconds per spawn, and a target of 10,000 rather
than 100,000 tasks. **Stage F2**, a stackless lowering of provably bounded
tasks (07 §7.10), is a later compiler optimization and is re-planned only if
F1's costs block a flagship. See open item O-1.

**What carries forward from the prototype.** The measured numbers (one summary
line in the decision log; the data in the evidence store), the frame-image
tables of §7.4, the guard procedure of §7.3, and the test programs, which are
re-written in Zaken for the `runtime/` corpus at M4. The Rust code does not
carry forward.

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-RT-1 | wrong code | A lost wakeup leaves a task parked forever (hang) | INV-RT-13 stress; the corpus runner's per-case timeout | Fix the protocol; add the interleaving to the seeded suite |
| FAIL-RT-2 | wrong code | A task resumes twice, or on a pooled stack (memory corruption) | Stress build poisons pooled stacks and asserts state transitions | Fix; a second defect of this class triggers a protocol redesign (00 §10) |
| FAIL-RT-3 | wrong code | A kernel operation writes into a stack after the task returned (missing drain) | IOCP/io_uring cancellation cases with poisoned buffers | Fix; INV-RT-8 test added for the operation |
| FAIL-RT-4 | wrong code | `errno`/`LastError` read on another thread or after another call | `ffi/errno` clobbering cases | CG fix (contract C4) |
| FAIL-RT-5 | wrong code | Stale TEB fields on Windows: guard growth fails or SEH misbehaves | DEL-RT-M1-3 cases, rerun at every milestone exit | Fiber fallback on Windows |
| FAIL-RT-6 | wrong code | A frame larger than the guard zone in foreign code skips the guard | Cannot be detected for third-party binaries | 64 KiB zone; `CompileC` adds stack-clash protection; documented residual for prebuilt libraries |
| FAIL-RT-7 | performance cliff | A foreign call blocks a slot with queued work | Monitor trace events | Handoff (§7.9); `task.Blocking` for known-long calls |
| FAIL-RT-8 | performance cliff | Windows commit charge: 100K × 256 KiB would be 25 GiB if committed eagerly | REQ-RT-1 measurement | Reserve-only plus guard-page growth; never `MEM_COMMIT` the whole stack |
| FAIL-RT-9 | performance cliff | Linux strict overcommit charges the whole RW mapping | Start-up reads `/proc/sys/vm/overcommit_memory` | Grow-on-fault mode of §7.3 |
| FAIL-RT-10 | performance cliff | macOS arm64's 16 KiB pages put an idle task at the 16 KiB limit | REQ-RT-1 on macOS | Accepted: the 07 criterion names Windows and Linux; macOS reports its figure |
| FAIL-RT-11 | performance cliff | A CPU-bound task starves its slot's other tasks | Monitor's long-running report | Other workers steal; `task.Yield()`; preemption reconsidered after 1.0 |
| FAIL-RT-12 | performance cliff | Thundering herd on wakes | `searching` counter metrics | At most half the workers search |
| FAIL-RT-13 | false rejection | `scope` in a freestanding build | Diagnostic from TYP naming `--runtime none` | By design |
| FAIL-RT-14 | internal error | The runtime panics on an internal inconsistency | Abort message with the runtime state | Treated as wrong code: fix plus regression |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-RT-M0-1 | M0 | Runtime microbenchmark definitions (REQ-RT-1, -2, -4, -5, -6) registered in the benchmark harness skeleton | The harness lists them and fails "not implemented" rather than passing |
| DEL-RT-M1-1 | M1 | The prototype of §7.14 on Windows x64 and Linux x86-64 | Builds and runs the accept-and-echo server with 100K connections |
| DEL-RT-M1-2 | M1 | Measurements against REQ-RT-1, -2, -4, -5 | One summary line per requirement in the decision log; raw data in the evidence store |
| DEL-RT-M1-3 | M1 | Windows guard verification: deep recursion in a task aborts cleanly; growth across 1,000 pages; growth after stack reuse from the pool; overflow inside a foreign call; vectored and SEH handlers present; TEB approach, and the fiber fallback if needed | Every case passes or the criterion 3 failure is recorded |
| DEL-RT-M1-4 | M1 | The decision: stackful runtime, or fallback F1 | A one-line ruling in the decision log; this document amended if F1 |
| DEL-RT-M1-5 | M1 | Contracts C1–C9 frozen, signed off by MIR, ANL and CG | The table of §3.3 has no open cell |
| DEL-RT-M2-1 | M2 | The reference semantics of `scope`, `spawn`, `Wait`, `Cancel`, `Shield`, `Within` and masking, as executable rules for the interpreter's seeded task model (INT) | `concurrency/` corpus green under `run --interp` with three seeds |
| DEL-RT-M3-1 | M3 | Cancellation and masking verified on real MIR by lattice family TEST-L5 under the oracle | Zero oracle violations; expected verdicts met |
| DEL-RT-M3-2 | M3 | First-failure, late-failure and explicit-cancel semantics cases | INV-RT-9 cases green under the interpreter |
| DEL-RT-M4-1 | M4 | The runtime in Zaken on Windows x64 and Linux x86-64: scheduler, stacks and guards, I19–I21 with CG, parking, `Mutex`, blocking pool, monitor, IOCP and epoll for pipes, console and files, internal timers | `runtime/` and `concurrency/` families green natively and under `--runtime single` |
| DEL-RT-M4-2 | M4 | Native lowering contracts C1–C9 live | Interpreter and native outputs agree on `concurrency/` |
| DEL-RT-M4-3 | M4 | Freestanding and single-thread modes | REQ-RT-10, REQ-RT-11 |
| DEL-RT-M4-4 | M4 | Budgets on the Zaken runtime | REQ-RT-1, -2, -5, -6, -12 met (gate); REQ-RT-3, -8 reported |
| DEL-RT-M5-1 | M5 | Network I/O on all pollers (TCP, UDP, accept, connect) and kqueue on macOS; Linux aarch64 and macOS aarch64 stacks and switch | REQ-RT-9; flagship 2 serves 10K connections |
| DEL-RT-M5-2 | M5 | Public timers: `time.Sleep`, `Within`, `WithinOrFail`, deadlines in `Select` | REQ-RT-7 |
| DEL-RT-M5-3 | M5 | `PinToThread`, `Unpin`, task-local storage | `runtime/pin` and `runtime/local` cases |
| DEL-RT-M5-4 | M5 | 100K-task accept-and-echo on the Zaken runtime, Windows and Linux | REQ-RT-4 |
| DEL-RT-M6-1 | M6 | io_uring backend, adopted only if it beats epoll by ≥ 10% on the file and echo benchmarks | Measured decision recorded |
| DEL-RT-M6-2 | M6 | Gates REQ-RT-3, REQ-RT-8 and the runtime rows of [12-std](12-std.md) §6.2 (REQ-STD-33..36) | Met or written exception |
| DEL-RT-M6-3 | M6 | The stress suite: seeded chaos, 10⁸ park/wake pairs, cancellation storms | Green at the milestone exit |
| DEL-RT-M7-1 | M7 | Public `std/task` API frozen; runtime documentation generated | `api diff` reviewed |

## 10. Tests

- **Corpus families** ([13-testing](13-testing.md) §7.2): `concurrency/`
  (language-level scope, spawn, Wait, Cancel, Shield, Within, first failure),
  `runtime/` (stacks, overflow, context images, entry and exit codes, pinning,
  task-local storage, monitor handoff), `ffi/errno`, `net/`, `fs/`.
- **Directives:** `// runtime: single | multi | none`, `// sched-seed: N`.
- **Lattice families:** TEST-L4 (task crossing and the scope region; exit axis
  includes cancellation and scope end) and TEST-L5 (cancellation: blocking
  operation × catch shape × mask context × exit).
- **Oracle:** the interpreter's seeded task model runs every accepted
  concurrency program (TEST-O1); native and interpreter outputs are compared
  (TEST-D1) with output independent of interleaving by construction of the
  cases.
- **Benchmarks:** runtime microbenchmarks R1–R6 (REQ-RT-1..6) and the Std rows
  REQ-STD-33..36. Scenarios E0–E13 do not exercise the runtime, apart from E0
  and E2 on the flagship programs (the runtime is precompiled Std).

## 11. Review checklist

1. Can any path let a task change worker between an extern call and its error
   capture, or while inside a foreign call (INV-RT-1)?
2. Does the change store a pointer to stack memory anywhere that can outlive the
   park (INV-RT-2)?
3. Is every new blocking operation's entry check and wake handling present, and
   does its error type have an `@cancellation` case?
4. Does every kernel request with a task-memory buffer have a drain path
   (INV-RT-8)?
5. Is the park/wake protocol free of lost wakeups (INV-RT-13)? Is there a seeded
   stress case for the new interleaving?
6. Do fast paths allocate (INV-RT-10)?
7. Does the change alter contracts C1–C9? Then it is an amendment, signed off by
   MIR, ANL and CG.
8. Are per-target differences (page size, TEB, `x18`) handled on all three
   hosts?
9. Are the budgets of §6 re-measured when a hot path changes?

## 12. Open items

| ID | Item | Decision needed |
| --- | --- | --- |
| O-1 | **Fallback wording.** Decision D-Q4 fixes the fallback as "an OS-thread-per-task runtime with identical semantics", which this design implements as F1. 07 §7.11 still says "threads plus a stackless lowering, and that compiler cost is re-planned" | 07 §7.11 is updated to D-Q4's wording, with the stackless lowering as the later optimization F2 |
| O-2 | **`Within` without a child task.** 07 §7.3 describes `Within` as cancelling and joining a child. This design implements it as a deadline cancel scope on the current task (no task, no stack, `f` may borrow freely). The observable results (value, `none`, error set, level-triggering inside `f`) are the same | Owner confirms that 07's wording describes semantics, not mechanism |
| O-3 | **Stack-probe "metadata".** 00 §2 lists "stack-probe metadata" among the intrinsics, and 05 §4.8.4 has a `StackProbeInterval` intrinsic. In this design probes are contract C5 and the interval is a compile-time target constant read through `MetaQuery` ([12-std](12-std.md) §3.3) | 00 §2 wording amended to "stack probes (a codegen contract)"; 05 row 22 removed |
| O-4 | **Who marks foreign calls.** [09-codegen](09-codegen.md) §7.11 says the "in FFI" marker is a store Std performs in its own wrappers. Then user `extern` calls (in packages allowed by `[unsafe] allow`) would never be seen by the monitor, against 07 §7.7, which promises handoff for any foreign call that blocks. This design makes the bracket a CG obligation on every extern call (C3), at about one store before and after | CG amends §7.11 to contract C3 |
| O-5 | **First failure versus the propagated error.** [05-mir](05-mir.md) §7.9 propagates the body's own error on a failure exit of a task scope. When a child fails first, the body is cancelled and its error is a `Cancelled` case, so the scope would fail with `Cancelled` instead of the child's error, against 07 §7.4. §7.12 adds the first-failure slot `_ff` and routes failure exits through it | MIR amends §7.9 with the `_ff` slot and the claim on failure edges |
