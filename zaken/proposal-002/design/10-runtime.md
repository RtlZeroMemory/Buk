# Zaken engineering design: the task runtime (RT)

Status: design for review. Nothing here is implemented, and no number in this
document is a measurement. Every budget is a target, labelled **D** (derived),
**E** (estimated) or **U** (unanchored) as in
[../12-performance.md](../12-performance.md), and the runtime prototype of M1
exists to falsify it.

The proposal chapter is [../07-concurrency.md](../07-concurrency.md). The
semantics it commits to are fixed: no colour, structured `scope`, typed and
level-triggered cancellation, `local` instead of `Send`/`Sync`, and collect-all
scopes (D-130). This document specifies the **first runtime** that implements
those semantics: stackful tasks on an M:N work-stealing scheduler, written in
Zaken in `std/task`, over a handful of compiler intrinsics. It also fixes the
**pre-decided fallback**, so that an abandonment at M1 changes no program.

## 1. Purpose and scope

The runtime owns:
- the M:N scheduler: slots, worker threads, run queues, stealing, lazy start;
- task stacks and task scratch regions: reservation, commit on demand, guard
  zones, pooling (§7.3, §7.17);
- the context switch contract with CG;
- one I/O poller per slot (IOCP, epoll, kqueue; io_uring later);
- timers;
- `task.Blocking`, `task.WithStack`, slotless tasks, the blocked-worker
  monitor, `PinToThread`, task-local storage, foreign callbacks (C10);
- the cancellation mechanics: the flag and its sources, its checks, deadline
  frames, `Shield`, masking during drops, the drain of pending kernel I/O;
- the normative semantics of channels and `Select` (§7.5);
- the lowering contracts of `scope`, `spawn`, `Wait` and scope handles with
  the compiler, including the collect-all claim (§7.12);
- the abort protocol of a panic (§7.16);
- freestanding and single-thread modes;
- the cost model, the M1 prototype, its measurements and its written
  abandonment criteria (§7.14, §7.15).

**Non-goals:**
- **No preemption in 1.0.** A CPU-bound task keeps its worker until it blocks
  or calls `task.Yield()`. Other workers steal the remaining queue. The monitor
  reports long-running tasks; it does not interrupt them.
- **No stackless lowering in 1.0** (07 §7.10). The language permits it later.
- **No million-task target.** The target is 100,000 tasks on 16 GB (07 §7.8).
- **No detached tasks** and no unstructured `go`.
- **No thread-local storage for users.** Task-local storage only.
- **No in-process panic recovery.** A panic in any task aborts the process
  without running cleanup (§7.16, D-136).
- **No runtime on WebAssembly or MMU-less targets** (`--runtime none`).

## 2. Owner

| Path | Content |
| --- | --- |
| `std/task/rt/sched.zk`, `slot.zk`, `worker.zk` | Slots, workers, run queues, stealing, idle protocol, lazy start |
| `std/task/rt/stack.zk`, `stack_windows.zk`, `stack_posix.zk` | Reservation, commit, guards, pools, overflow handlers |
| `std/task/rt/scratch.zk` | Task scratch regions and `ScratchFrame` (§7.17) |
| `std/task/rt/context.zk` | Contexts for `StackStart`/`StackSwitch`; Windows TEB values for new stacks |
| `std/task/rt/park.zk` | `Waiter`, `Park`, `Wake` |
| `std/task/rt/poll_iocp.zk`, `poll_epoll.zk`, `poll_kqueue.zk`, (M6) `poll_uring.zk` | Per-slot pollers |
| `std/task/rt/timer.zk` | Hierarchical timer wheel per slot |
| `std/task/rt/blocking.zk`, `monitor.zk`, `slotless.zk` | Blocking pool; blocked-worker monitor; slotless tasks (§7.9) |
| `std/task/rt/trace.zk` | `TraceRing`, the layout of contract C9 |
| `std/task/rt/abort.zk` | The abort protocol of a panic (§7.16) |
| `std/task/rt/entry.zk` | `Start` (lang item L20), start-up, shutdown |
| `std/task/scope.zk` | `Scope` (lang item L18), `Task[T, E]`, `WaitAll`, the claim (§7.12) |
| `std/task/cancel.zk` | `CancelMask` (lang item L19), `Check`, `Shield`, `Within` |
| `std/task/chan.zk`, `select.zk` | `Channel`, `Sender`, `Receiver`, `Select` (§7.5) |
| `std/task/local.zk`, `pin.zk`, `enter.zk` | Task-local storage; `PinToThread`; `task.Enter` (C10) |

The intrinsics I19–I21 ([12-std](12-std.md) §3.3) are lowered by CG
([09-codegen](09-codegen.md)); their contracts are fixed here. The MIR shape of
`scope` and `spawn` is owned by [05-mir](05-mir.md), and the scope borrow
region and `Shareable` checks by [06-borrowck](06-borrowck.md) and
[07-analyses](07-analyses.md); this document owns the call sequence they lower
to.

**Review tier:** all of `std/task` and every change to the contracts C1–C11 in
§3.3 are Tier 3 (00 §10). One writer edits `std/task/rt` per wave.

## 3. Interfaces

### 3.1 Public API (`std/task`, Zaken signatures)

```zaken
// corpus: parse
// Zaken proposal (Std): std/task
export enum Cancelled { @cancellation Cancelled }            // the error of Check, Sleep and task-level blocking calls
extend Cancelled: Error, Display

export func Check() fails Cancelled                          // long CPU work that declares `fails Cancelled` (D-97)
export func Yield()                                          // lets other tasks of this worker run
export func Shield(): ShieldGuard                            // masks cancellation until the guard drops (D-143)
export func Within[T, E: Error](limit: time.Duration, f: change () => T fails E): ?T fails E          // D-168
export func WithinOrFail[T, E: Error](limit: time.Duration, f: change () => T fails E): T fails E | Timeout
export func Blocking[T: Shareable, E: Owned + Shareable](f: () => T fails E): T fails E | Cancelled
export func WithStack[T: Shareable, E: Owned + Shareable](options: SpawnOptions, f: () => T fails E): T fails E
export func WaitAll[T: Shareable, E: Owned + Shareable, A: mem.Allocator](take tasks: List[Task[T, E], A]): List[T, A] fails E
export func Scratch(): ScratchFrame                          // a frame of this task's scratch region (§7.17)
export func Enter[T](f: () => T): T                          // runs `f` as a task on a foreign thread (C10)
export func PinToThread()
export func Unpin()
export func Workers(): int

@local export struct Task[T: Shareable, E: Owned + Shareable] {   // a move-only view of its scope (07 §7.2; D-132)
    export func Wait(take self): T fails E                   // consumes the outcome (§7.12.3)
    export func Cancel(self)                                 // does not fail the scope
    export func IsDone(self): bool
}
@lang(.Scope) @local export struct Scope { … }               // see §3.3, C6
extend Scope {
    export func Spawn(self, f: take () => void)              // `fails Never` lambdas only (D-33)
    export func SpawnWith(self, options: SpawnOptions, f: take () => void)
}
export struct SpawnOptions {                                 // targets of §7.3 (D-140)
    export stackReserve: int                                 // usable stack bytes; default 1 MiB
    export scratchReserve: int                               // scratch bytes; default 1 MiB
}
@local export struct ShieldGuard { … }
extend ShieldGuard: Drop                                     // CancelMask.Exit()
@local export struct ScratchFrame { … }                      // a borrowed allocator handle (D-104): `in: frame`
extend ScratchFrame: mem.Allocator, Drop                     // Drop resets the region to the frame's mark

export struct Local[T: Owned] {                              // task-local storage (§7.11)
    export func Declare(name: str): Local[T]                 // evaluated in a `const`
    export func Get(self): ?view T
    export func Set(self, take v: T, in alloc)               // static or counted handles only (D-104)
    export func Remove(self): ?T
}
@lang(.CancelMask) struct CancelMask {                      // brackets around cleanup runs (C7); not exported
    func Enter()
    func Exit()
}
export enum EntryKind {
    Main
    Test
}
@lang(.RuntimeStart) export func Start[E: Error, R: mem.Allocator](kind: EntryKind, name: str, take root: R, body: (str[], view R) => int fails E): int   // D-214
```

`Mutex`, `RwLock` and `WaitGroup` are public Std types
([12-std](12-std.md) §4.4) built on `Park`/`Wake`. `Channel`, `Sender`,
`Receiver` and `Select` are specified normatively in §7.5; their Std page
lists them ([12-std](12-std.md) §4.4, row 2).

**Bounds and crossing (D-132, D-133).**
- `Task` and `Scope` are `@local`: both are views of a scope state that absorbs
  the children's loans, so no child may hold one. A child that needs its own
  children opens a nested `scope`.
- `T` of a task is `Shareable` and `E` is `Owned + Shareable`: the child
  produces the value on its task, and the waiter consumes it on another.
- `Blocking` and `WithStack` run `f` elsewhere while the caller is parked. Their
  parameter's written function type is non-`local`, so a lambda that captures
  a `local` value, or a view of one, is rejected at the call (R24, ZK0132). That
  is the same crossing rule `spawn` applies through ZK0143. It is a fact of the
  Std signature, checked by S4, and it needs no catalog row, so the intrinsic
  and lang-item budgets are unchanged.

### 3.2 Internal API (`std/task/rt`)

```zaken
// corpus: parse
// Zaken proposal (Std, internal)
export enum WakeReason {
    Ready
    Cancelled
    TimedOut
}
export enum ParkMode {
    Cancellable
    Uncancellable
}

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
export func CancelPending(): bool                           // (cancelled or expiredFrames > 0) and maskDepth == 0
export func CurrentTask(): *TaskHeader
export func RegisterIo(handle: os.RawHandle): IoBinding     // binds to the current slot's poller
```

### 3.3 Contracts with the compiler

| Contract | Compiler side (owner) | Runtime side | Checked by |
| --- | --- | --- | --- |
| **C1 Context switch** | I19 `StackStart(ctx, stackTop, entry, arg)` writes a new task's initial context; I20 `StackSwitch(from, to)` saves the callee-saved set of §7.4, the stack pointer and, on Windows, the TEB's `StackBase`, `StackLimit` and `DeallocationStack` into `*from` and restores them from `*to`. Both are shipped assembly routines ([09-codegen](09-codegen.md) §7.8) | Std passes the stack top, the generic entry `rt.TaskMain` and the `*TaskRecord` | `runtime/context` corpus family; a per-target context test |
| **C2 Thread slot** | I21 `ThreadSlot` accesses three native TLS words per OS thread in the runtime object: the worker pointer (`GetWorker`/`SetWorker`), the FFI counter (`FfiCounter` returns its address) and the trace-ring pointer (`GetTraceRing`/`SetTraceRing`) | Each worker stores its `Worker` address at start and registers its counter address; the scheduler sets the trace-ring word to the running task's `TraceRing` on every switch | `runtime/ffi-monitor` and `runtime/trace` cases |
| **C3 FFI bracket** | Around every `extern` call, CG increments the calling thread's FFI counter with a release store before the call and after it (odd = inside a foreign call) | The monitor hands a slot away when the counter stays odd across two ticks while the slot has work (§7.9) | as C2 |
| **C4 Error capture** | For `captures errno` / `captures LastError`, CG reads `errno` (`__errno_location`, `__error`, `_errno`) or `GetLastError()` immediately after the call, in the same machine basic block (INV-MIR-11, INV-CG-9) | Tasks migrate only at park points (INV-RT-1), so the read happens on the calling thread | `ffi/errno` cases that clobber `errno` between two extern calls |
| **C5 Stack probes** | Every function whose frame exceeds the target's probe interval (4 KiB) probes each page in order (inline probes; `__chkstk` on Windows); C code compiled by `build.CompileC` gets `-fstack-clash-protection` | Guard zone ≥ 64 KiB below every stack (§7.3); the runtime checks at start-up that the zone is at least the probe interval, read as the compile-time target constant `build.Target.StackProbeInterval()` | `runtime/stack` overflow cases with 100 KiB frames |
| **C6 Scope lowering** | MIR lowers `scope`, `spawn` and scope handles as in [05-mir](05-mir.md) §7.9 with the collect-all shape of §7.12: `Scope.Enter`; `Spawn`/`SpawnOwned` catalog operations; `Scope.Join(take _s, &_ff)` on the normal end, `Scope.Leave(take _s, &_ff)` on `return`/`break`/`continue` edges, the cancelling `Drop` of `_s` on failure edges; `_s` in reverse declaration order (D-135); per-spawn-site glue (§7.12.1) | `Scope` (L18) implements enter, spawn, join, leave and the claim; the cancelling `Drop` | `concurrency/` corpus family; lattice TEST-L4 and TEST-L5 |
| **C7 Drop masking** | Every cleanup run that still contains a drop or `defer` after elaboration is bracketed by `CancelMask.Enter()`/`CancelMask.Exit()` (L19; INV-ANL-4). Drop glue reached outside a cleanup run (an explicit drop of a value) brackets itself, so every `Drop.Drop` body and every `defer` runs masked; ANL relies on this to exempt them from ZK0419 | `Enter`/`Exit` adjust the task's `maskDepth`; `CancelPending` reads it | lattice TEST-L5 (a drop that locks a `Mutex` while cancelled) |
| **C8 Entry** | CG emits the platform entry (`main`, `wmain`) that calls the driver-generated entry thunk `.zaken/gen/entry.zk` (D-214). The thunk builds the root allocator, `mem.Heap.Over(mem.Page.Os())` for a `Main` with an `in` slot and `mem.Never{}` for one without, and calls `task.Start(.Main, "main", root, (args, r) => Main(args, in: r))` or `(args, r) => Main(args)` (L20). Each `test` block becomes a thunk calling `task.Start(.Test, name, root, body)` with a fresh `mem.Test` root ([16-memory-control](16-memory-control.md) §7.5), listed in the CG data symbol `zaken_test_table`; the test binary's `Main` is the driver-generated `.zaken/gen/testmain.zk` | `Start` starts the runtime (once, lazily, §7.18), runs the body as the first task on the process's main thread, prints a failure, returns the exit code (05 §5.11) | `runtime/entry` cases for exit codes 0, 1, `ExitCode`, 101 |
| **C9 Error-return traces** | In debug and test builds, each `fail` and propagating `try` (05-mir `TraceRecord`) runs, against the layout of `rt.TraceRing` version 1 (§4): `p = GetTraceRing()`; `c = load u32 [p + 0]`; `store u64 [p + 8 + 8·c] = return address`; `store u32 [p + 0] = (c + 1) & 31`. CG emits the data symbol `zaken_trace_ring_version` = 1 | The ring lives in the `TaskHeader` (05 §5.10); `Start` checks the version symbol in debug and test builds and aborts on a mismatch; it prints the ring when a failure leaves `Main`. `Wait` appends a consumed child error's ring entries to the waiter's ring. Under `--runtime none`, the freestanding `Start` points the word at one static ring before calling the body, so a debug freestanding build never writes through null | `runtime/trace` cases, including a freestanding one; INV-RT-15 |
| **C10 Foreign callbacks** | Every Zaken `extern "C"` function body gets a prologue and an epilogue. If the thread slot's worker word is set: the prologue increments the FFI counter (it becomes even) and the task's `callbackDepth`; the epilogue decrements `callbackDepth` and increments the counter again (INV-FFI-11). If the worker word is null (a foreign thread), they do nothing ([15-ffi-unsafe](15-ffi-unsafe.md) §7.10) | A park while `callbackDepth > 0` hands the slot to a spare and resumes the task on the same OS thread (a pinned park, §7.10), so C frames, locks and TLS stay on their thread. On a foreign thread, a park, `scope`, `task.Local` or `CurrentTask` outside `task.Enter` aborts with "blocking operation outside a task: wrap the callback body in task.Enter". `task.Enter` runs `f` as a slotless task (§7.9) whose header and record live in `Enter`'s own frame on the foreign thread's stack; it starts the runtime once if needed (the `staticlib`/`dylib` case). Its cost is one registration and one deregistration per call (U); a thread that enters often enters once around its loop. Retained-callback trampolines keep their state in `std/ffi` (the box or the lease table), not in the thread slot, so C10 needs no new thread-slot word | `ffi/callback/park-in-callback` with a thread-id check under `--sched-seed` (INV-FFI-12); foreign-thread entry cases |
| **C11 Slotless tasks** | None: `Blocking`, `WithStack` and `Enter` are ordinary Std calls; their crossing check is the signature's (§3.1) | A slotless task is a `TaskHeader` on an OS thread that is not a worker. Its parks block that thread on the header's futex, it is never stolen, its timers go to slot 0's wheel, and it is registered as a child of an internal scope of the task that created it, so the cancellation walk reaches it (§7.9) | `runtime/blocking` cases with `scope`, `Within`, `Check` and `Channel.Recv` inside `f` |

**Facts:** the runtime produces no compiler fact and reads none. Task
crossing (`Shareable`) and the scope region are checked statically by TYP, ANL
and BCK before any of this code runs.

## 4. Data structures

```zaken
// corpus: parse
// Zaken proposal (Std, internal). Field order is not a compiler contract, except TraceRing's (C9, D-144).
@repr(C) export struct TraceRing {               // layout version 1: offsets 0, 4, 8; size 264, alignment 8
    cursor: u32                                  // index of the next entry, 0..31
    version: u32                                 // TraceRingVersion = 1
    entries: u64[32]                             // return addresses; most recent at cursor − 1
}
export struct TaskHeader {                       // at the top of the task's stack, below its scratch region (§7.3)
    state: Atomic[u32]                           // Runnable, Running, Parking, Parked, Notified, Done
    cancelled: Atomic[bool]                      // sticky (INV-RT-6)
    expiredFrames: u32                           // open deadline frames that have expired (§7.7)
    maskDepth: u32                               // written only by the task itself
    callbackDepth: u32                           // Zaken callbacks on this stack above a foreign frame (C10)
    pinned: ?*PinnedThread
    stack: StackRegion
    scratch: ScratchState                        // bump pointer, limit, depth (§7.17)
    context: Context                             // saved SP (and Windows TEB values)
    frames: ?*ScopeFrame                         // innermost open scope or deadline frame (a stack through `outer`)
    traceRing: TraceRing                         // error-return trace (05 §5.10, C9)
    record: *TaskRecord
    locals: ?*LocalTable                         // task-local storage, created on first Set
}
export struct TaskRecord {                       // runtime slab (§7.18); lives until its scope ends
    header: *TaskHeader
    scope: *ScopeState
    siblings: ListLinks                          // intrusive list of the scope's children, in spawn order
    waiter: ?*Waiter                             // the parent's Wait
    outcome: Atomic[u8]                          // Pending, Value, Error, Consumed
    cancelSource: Atomic[u8]                     // None, Explicit, ScopeExit, Inherited, Deadline (§7.12.2)
    slot: RawSlot                                // T or E, sized per spawn site
    argsBlock: RawSlot                           // the moved argument tuple
    entry: *u8                                   // compiler-generated thunk __spawn_j
    glue: *u8                                    // compiler-generated glue __glue_j: claim, drop, is-cancel-case
}
export enum ScopeFrame {                         // one link of a task's frame stack
    Scope(*ScopeState)
    Deadline(*DeadlineFrame)
}
export struct ScopeState {                       // L18 `Scope`; lives in the parent's frame
    owner: *TaskHeader
    outer: ?ScopeFrame
    live: Atomic[u32]                            // unfinished children
    flags: Atomic[u32]                           // Cancelled, Joining
    children: ListHead
    joinWaiter: ?*Waiter
    done: MpscList                               // finished children, in completion order (WaitAll)
    lateFailures: u32                            // dropped non-cancellation failures (07 §7.4)
    lock: SpinLock                               // guards `children` only
}
export struct DeadlineFrame {                    // `Within`'s frame; lives in Within's own frame
    outer: ?ScopeFrame
    deadline: time.Instant
    expired: Atomic[bool]
    timer: TimerEntry
}
export struct Slot {                             // Go's "P": one per configured worker
    deque: ChaseLevDeque[*TaskHeader, 256]
    next: Atomic[?*TaskHeader]                   // LIFO slot for the task just woken
    poller: Poller
    timers: TimerWheel
    stackPool: StackPool                         // up to 64 cached stacks
    tick: u32
}
export struct Worker {                           // one per OS thread running tasks
    slot: ?*Slot
    ffiCounter: *Atomic[u64]                     // registered address of the C2 counter
    lastSeen: u64                                // the monitor's previous observation
    parkFutex: Atomic[u32]
    role: WorkerRole                             // Active, Spare, Pinned, Blocking, Foreign
}
export struct Scheduler {                        // one per process, created by Start
    slots: Slot[]
    injector: MpmcQueue[*TaskHeader]
    searching: Atomic[u32]                       // workers looking for work (anti-thundering-herd)
    spares: SpareList
    blockingPool: BlockingPool
    monitor: MonitorState
    globalStacks: StackPool                      // up to 1,024 cached stacks
    aborting: Atomic[u32]                        // set once by the first panic (§7.16)
}
```

The `TaskHeader` lives at the top of the stack region, so an idle task costs
its touched stack pages and nothing else; the `TaskRecord` (≈ 104 bytes plus
the result and argument slots, **E**) is a runtime-slab allocation freed at
scope end, so a result can be read after the child's stack has been pooled.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-RT-1 | A task runs on at most one worker at a time. It changes OS thread only at a park point, and never inside an extern call, between an extern call and its error capture, or while its stack holds foreign frames (`callbackDepth > 0`, C10), where a park resumes on the same thread | `runtime/migration` stress cases with `--sched-seed`; an assertion in `Park` that the FFI counter is even; `ffi/callback/park-in-callback` |
| INV-RT-2 | Stacks never move. A parked task's frame, and everything in it (waiters, timer entries, `OVERLAPPED`, borrowed buffers, scratch allocations), stays valid until the task resumes | Oracle runs of the interpreter model; native ASan-style poison of pooled stacks in the stress build |
| INV-RT-3 | Every task stack has an inaccessible guard zone of at least 64 KiB of address space below its usable region; an overflow aborts with "stack overflow in task" and the task's spawn site, never corrupts memory | `runtime/stack` overflow cases on every target |
| INV-RT-4 | No machine code compiled by Zaken skips the guard zone (contract C5) | A CG test over the object files: frames > 4 KiB without probes fail |
| INV-RT-5 | A `scope` expression does not complete, by any exit, while one of its children is unfinished; the join precedes the drops of every place declared outside the scope expression (D-135) | Lattice TEST-L4 exit axis (normal, return, failure, cancellation) under the oracle |
| INV-RT-6 | Cancellation is sticky and level-triggered: once a task's flag is set it stays set, and it reaches every descendant, including children spawned after it was set and slotless tasks it created | `concurrency/cancel-*` cases; lattice TEST-L5 |
| INV-RT-7 | While `maskDepth > 0`, no blocking operation fails with a cancellation case; every drop and `defer` sequence that calls user code runs masked (C7) | TEST-L5 drop and `Shield` cells |
| INV-RT-8 | An operation that issued a kernel request referencing task memory does not return, by any path except a process abort (§7.16), until the kernel has completed it or acknowledged its cancellation | IOCP and io_uring cancellation cases that poison the buffer after return |
| INV-RT-9 | **Collect-all (D-130).** A child's failure never cancels a sibling or the body. At the join of a non-failure exit, the first unconsumed claim candidate in spawn order becomes the scope's failure; every other unconsumed outcome, value or error, is dropped exactly once; a failure exit drops all of them. Given the children's outcomes, the choice depends only on spawn order. (Which outcome a child ends with can depend on timing, for example whether it failed before or after a `Leave` cancelled it.) | `concurrency/collect-all` cases with many failing children, built so that each child's outcome is fixed, under three seeds and natively: the scope's error is the same in every run |
| INV-RT-10 | Park, wake, mutex and bounded-channel fast paths allocate nothing; an unbounded channel allocates one segment per 32 sends at most | The leak-checking allocator's count over the runtime microbenchmarks |
| INV-RT-11 | With `--runtime single --sched-seed s`, a program's interleaving is a function of `s` | Double-run test on the `concurrency/` corpus |
| INV-RT-12 | When `Main` returns, exactly one task (Main's) exists; the runtime never tears down a live task | Assertion in `Start`; `runtime/entry` cases |
| INV-RT-13 | A wake is never lost: a `Wake` racing with `Park` either prevents the park or resumes the task | Seeded stress over `Park`/`Wake` pairs (10⁸ iterations at milestone exits) |
| INV-RT-14 | **No message lost or duplicated.** A cancelled or closed channel operation either completes (the value was handed off) or returns the value to the sender through its error; every value sent is received once or dropped once with the channel | Seeded stress of `Send`/`Recv`/`Select` under random cancellation, counting values |
| INV-RT-15 | CG's C9 store offsets equal the layout function's offsets for `rt.TraceRing`, and the emitted version equals `rt.TraceRingVersion` | A CG test that compiles C9 against `zaken_sema::layout`; the debug start-up check |
| INV-RT-16 | **Scratch safety.** No scratch allocation is reused while a view of it can be live: a frame resets only to its own mark, only when it is the innermost open frame, and an allocation through a frame that is not innermost goes to that frame's spill chunk | `runtime/scratch` cases under the oracle: interleaved frames, frames moved across calls, out-of-order drops (abort) |

## 6. Requirements

All budgets are targets. "Gate" names the milestone whose exit requires it.

| ID | Requirement | Measure | Gate |
| --- | --- | --- | --- |
| REQ-RT-1 | **Idle task ≤ 16 KiB committed** (**E**: about 8 KiB on 4 KiB-page targets, one 16 KiB page on macOS arm64) | Commit charge (Windows) or resident set (Linux, macOS) of 100K tasks parked in `Receiver.Recv`, minus the baseline, divided by 100K | M1 (prototype), M4 (Zaken runtime) |
| REQ-RT-2 | **Switch ≤ 1 µs** (the abandonment criterion), target ≤ 100 ns (**E**) | Task A parks on a waiter, the worker selects task B from its own run queue, and B resumes. Measured as the per-round-trip time of two tasks ping-ponging over a channel on one worker, divided by two. The raw `StackSwitch` alone is reported separately (target ≤ 20 ns on x86-64 SysV, ≤ 40 ns on Windows x64 with the TEB update, **E**) | M1, M4 |
| REQ-RT-3 | Cross-worker wake latency ≤ 10 µs p99 on an idle machine (**U**) | Ping-pong between tasks pinned to two slots | M4 (reported), M6 (gated) |
| REQ-RT-4 | **100K tasks on a 16 GB machine** | A 100,000-connection accept-and-echo server on Windows and Linux, each connection one task, total commit ≤ 2 GB, no failure. On Linux the host has `vm.max_map_count` ≥ 262,144 (§7.3) | M1 (prototype), M5 (Zaken runtime with `net`) |
| REQ-RT-5 | Foreign-call overhead ≤ 5 ns per call (C3 bracket, **E**); a blocked foreign call loses its slot within 100 µs | Microbenchmark of an empty `extern` call; a `sleep(1)` foreign call with queued work measures the handoff delay | M1, M4 |
| REQ-RT-6 | Spawn plus join of an empty task ≤ 500 ns with a pooled stack (**E**) | 10⁶ spawns into one scope, then join | M4 |
| REQ-RT-7 | Timer insert and cancel O(1); `Sleep(1 ms)` wakes within 2 ms p99 on an idle machine | Microbenchmark | M5 |
| REQ-RT-8 | CPU fan-out scales: 10⁶ tasks of ≈ 10 µs of work on 8 workers run ≥ 6× faster than on 1 (**E**) | Benchmark | M4 (reported), M6 (gated) |
| REQ-RT-9 | Pollers give the same observable behaviour on IOCP, epoll and kqueue for TCP, UDP, pipes and files | The `net/` and `fs/` families pass on all four targets | M5 |
| REQ-RT-10 | `--runtime none` binaries contain no scheduler code | Symbol check on a freestanding hello-world | M4 |
| REQ-RT-11 | `--runtime single` runs every `concurrency/` case with one worker and no stealing | Corpus run | M4 |
| REQ-RT-12 | Process start of `Start` to the first instruction of `Main` ≤ 1 ms (**E**) | Measurement on the four targets | M4 |
| REQ-RT-13 | The runtime's code in a release hello-world binary ≤ 200 KiB (**U**), and ≤ 60 KiB under `--runtime single` (**U**) | Section sizes of `std/task` symbols in the linked binary, per target | M4 (reported), M6 (gated) |
| REQ-RT-14 | A scratch allocation is ≤ 8 instructions on the fast path, and opening plus closing a frame ≤ 5 ns (**D** for the instruction count from §7.17, **E** for the time) | Disassembly of the inlined fast path; microbenchmark | M4 |
| REQ-RT-15 | A program that never spawns runs with one OS thread and allocates nothing through the general-purpose heap | Thread count and allocator counters of a hello-world and of the single-task flagship | M4 |

## 7. Algorithms

### 7.1 Scheduler: slots, workers, stealing

- **Model.** Go's M:N structure. A *slot* (Go's P) owns a run queue, a poller,
  a timer wheel and a stack pool. There is one slot per configured worker
  (default: logical cores; `ZAKEN_WORKERS` overrides). A *worker* is an OS
  thread attached to at most one slot. Spare threads wait for a slot.
- **Lazy start (D-142).** `Start` creates slot 0 on the main thread. The other
  slots' worker threads, the monitor and the blocking pool start at the first
  `spawn`, `Blocking` or `WithStack`.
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
Notified`, in which case the parking task does not sleep (INV-RT-13). Every
switch point also reads `Scheduler.aborting` (§7.16).

### 7.3 Stacks

**Reservation layout (D-140).** One reservation per task, from low to high
addresses:

```text
| guard zone (64 KiB, no access) | usable stack (grows down) | TaskHeader | scratch region (grows up) |
```

The scratch region needs no guard: every scratch allocation checks its limit
in software (§7.17). The stack and the scratch region are one read-write
range.

| Target | Reservation | Commit on demand | Guard zone | Overflow detection |
| --- | --- | --- | --- | --- |
| Windows x64 | `VirtualAlloc(MEM_RESERVE)` of the whole reservation | Commit the header page and mark the page below it `PAGE_GUARD`. The kernel's stack-growth path extends the stack on a guard fault, which requires the TEB's `StackBase`, `StackLimit` and `DeallocationStack` to describe the running task's stack: Std updates them on every switch (§7.4). The scratch region is committed in 64 KiB steps by the allocation slow path | 64 KiB reserved, never committed | Vectored exception handler on `STATUS_STACK_OVERFLOW` and on access violations inside a guard zone; `SetThreadStackGuarantee` on every worker leaves room for the handler |
| Linux x86_64, aarch64 | `mmap(PROT_NONE)` of the whole reservation, then `mprotect` the stack and scratch range `PROT_READ \| PROT_WRITE` with `MAP_NORESERVE` semantics | The kernel commits pages on first touch | 64 KiB `PROT_NONE` | `SIGSEGV` handler on a per-worker `sigaltstack`; the fault address is checked against the current task's guard zone |
| Linux with `vm.overcommit_memory = 2` | as above, but the range stays `PROT_NONE` | The `SIGSEGV` handler grows the stack by 16 KiB steps (Windows-style), and the scratch slow path `mprotect`s 64 KiB steps, so commit charge tracks use | 64 KiB | as above |
| macOS aarch64 | `mmap(PROT_NONE)` then `mprotect` | First touch | 64 KiB (four 16 KiB pages) | Mach exception or `SIGBUS`/`SIGSEGV` on `sigaltstack` |

- **Defaults (targets, E).** Usable stack 1 MiB, the Windows default thread
  stack, because foreign code on a task stack expects it (NEW-RS05-2b) and a
  view into a stack forbids moving it, so a stack can never be grown by
  copying. Scratch 1 MiB. `Main` gets 8 MiB of stack and 64 MiB of scratch.
  `SpawnOptions` overrides both per spawn (stack from 64 KiB to 1 GiB). A
  reservation costs address space only: 100,000 default tasks reserve about
  206 GiB of the 128 TiB user address space (**D**).
- **Per-spawn options** go through Std, not a keyword: `s.SpawnWith(options, f)`
  on a scope handle, and `task.WithStack(options, f)`, which runs one fallible
  `f` on a new task with those reserves and waits for it (§7.9). Foreign code
  that needs more than a task stack runs through `task.Blocking`, whose pool
  threads have 8 MiB OS stacks.
- **Mappings.** Each task costs two kernel mappings on Linux: the guard and the
  read-write range. Adjacent tasks never merge. The default
  `vm.max_map_count` of 65,530 therefore caps a process near 32,000 tasks
  (**D**). Several current distributions raise the default to 1,048,576
  (recalled, verified at M1). `Start` reads the value and reports the capacity
  in `zaken run --runtime-info`; REQ-RT-4 requires at least 262,144.
- **Exhaustion.** A spawn that cannot reserve or commit its stack aborts with
  "cannot reserve a task stack" and names the limit: address space, commit
  limit or `vm.max_map_count`. `spawn` has no failure edge, like growth
  through `in` (05 §5.7).
- **Why a 64 KiB guard zone.** Guard address space costs nothing to commit.
  It catches frames up to 64 KiB in foreign code compiled without stack-clash
  protection, which contract C5 cannot reach.
- **Pooling.** A finished task returns its reservation to the slot pool (LIFO,
  up to 64) or the global pool (up to 1,024). Before pooling, stack pages
  beyond the top two and scratch pages beyond the first 64 KiB are released
  when more than 32 KiB were committed (`madvise(MADV_DONTNEED)` on Linux,
  `MADV_FREE_REUSABLE` on macOS, `VirtualFree(MEM_DECOMMIT)` plus re-arming
  `PAGE_GUARD` on Windows). The monitor unmaps pooled reservations idle for
  more than 10 s.
- **Costs.** A pooled spawn costs no system call; a fresh one costs one
  `mmap`/`mprotect` pair or two `VirtualAlloc` calls (§7.15).
- **Rejected:** segmented stacks (hot-split cliffs, Go abandoned them); copied
  stacks (need precise pointer maps, which a non-GC language with raw pointers
  cannot provide, and views point into stacks); a guard-free layout with
  software stack checks in every prologue (Go's), which foreign code does not
  perform; Windows fibers as the primary mechanism (they switch more state
  and are slower; they are the M1 fallback for Windows if TEB maintenance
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

### 7.5 Waiters, mutexes, channels and `Select`

All blocking Std types use intrusive `Waiter` nodes in the waiting task's frame
(INV-RT-2), so blocking allocates nothing (INV-RT-10).
- `Mutex[T: Owned + Shareable]`: one word holding a locked bit and a queue-lock
  bit, with an intrusive FIFO of waiters (the `parking_lot` design). An
  uncontended lock is one CAS; an unlock with waiters hands off to the first
  waiter after a short spin (eventual fairness after 0.5 ms of barging, as
  `parking_lot` does).

**Channels (D-134).** Signatures:

```zaken
// corpus: parse
// Zaken proposal (Std): std/task channels
export struct Channel[T: Owned + Shareable, A: mem.Allocator + Shareable = mem.Heap] {   // the buffer names its allocator (D-321)
    export func Bounded(capacity: int, in alloc: A): (Sender[T, A], Receiver[T, A]) fails A.Failure   // capacity ≥ 1; one buffer allocation
    export func Rendezvous(): (Sender[T, A], Receiver[T, A])                 // capacity 0; no allocation; A is written or the slot's (D-210)
    export func Unbounded(in alloc: A): (Sender[T, A], Receiver[T, A])       // 32-slot segments from the allocator
}
export struct Sender[T: Owned + Shareable, A: mem.Allocator + Shareable = mem.Heap] {                                 // Shareable; Clone counts senders
    export func Send(self, take v: T) fails SendError[T]
    export func Offer(self, take v: T) fails OfferError[T]                   // never parks; no Try twin (12 §4.2, D-211, D-321)
    export func Close(self)                                                  // idempotent
}
export struct Receiver[T: Owned + Shareable, A: mem.Allocator + Shareable = mem.Heap] {                               // Shareable; Clone counts receivers
    export func Recv(self): ?T fails Cancelled                               // none: closed and drained
    export func Poll(self): ?T                                               // never parks
}
extend[T: Owned + Shareable, A: mem.Allocator + Shareable] Sender[T, A]: Clone, Drop
extend[T: Owned + Shareable, A: mem.Allocator + Shareable] Receiver[T, A]: Clone, Drop, Iterator              // Item = T, Error = Cancelled
export enum SendError[T] {
    Closed(value: T)
    OutOfMemory(value: T)                                                     // Unbounded over a reporting allocator only
    @cancellation Cancelled(value: T)
}
export enum OfferError[T] {
    Closed(value: T)
    Full(value: T)
    OutOfMemory(value: T)                                                     // Unbounded over a reporting allocator only
}
```

| Case | Bounded(n), n ≥ 1 | Rendezvous | Unbounded |
| --- | --- | --- | --- |
| Buffer | One ring of n slots, allocated at creation from `in alloc` | None: the value stays in the sender's waiter, in its frame (INV-RT-2) | 32-slot segments from the channel's allocator `A`, freed when drained. Exhaustion follows `A.Failure` (D-211): an abort-class allocator aborts (05 §5.7); a reporting one makes `Send` and `Offer` fail with `OutOfMemory(v)`, returning `v` |
| `Send` when there is room | Stores the value; wakes the first parked receiver | Parks until a receiver takes the value from the sender's frame | Stores the value; never parks |
| `Send` when full | Parks in FIFO order among senders | — | — |
| `Recv` when a value is available | Returns the oldest value; wakes the first parked sender | Takes the value from the first parked sender and wakes it | Returns the oldest value |
| `Recv` when empty | Parks in FIFO order among receivers | as Bounded | as Bounded |
| Ordering | FIFO per channel: values are received in the order their sends completed; one sender's values keep their order | as Bounded | as Bounded |
| `Close()` by any sender | Idempotent. Later sends fail with `SendError.Closed(v)`, returning `v`; parked senders wake and fail the same way. Receivers drain the buffered values, then `Recv` returns `none` | as Bounded (no buffer) | as Bounded |
| Last `Sender` dropped | Closes the channel, as `Close()` | as Bounded | as Bounded |
| Last `Receiver` dropped | Later and parked sends fail with `Closed(v)`; buffered values are dropped, masked, when the shared state is freed | as Bounded | as Bounded |
| Send on a closed channel | Fails with `Closed(v)`; **never panics** (Go panics) | as Bounded | as Bounded |
| Cancellation of a parked `Send` | If a receiver took the value before the cancellation, `Send` succeeds and the flag fails the next blocking call; otherwise it unlinks and fails with `SendError.Cancelled(v)`, returning `v` | as Bounded | — (never parks) |
| Cancellation of a parked `Recv` | If a value was handed off before the cancellation, `Recv` returns it (the flag fails the next blocking call); otherwise it unlinks and fails with `Cancelled` | as Bounded | as Bounded |
| Entry check | A pending cancellation fails `Send`/`Recv` before any state change, so the value comes back in `Cancelled(v)` | as Bounded | `Send` does not check (it cannot park) |
| Inside masked cleanup | Parks uncancellably (INV-RT-7) | as Bounded | as Bounded |
| Payload | `T: Owned + Shareable`, a bound of the type checked by S4: a channel of `Cell[int]` or of a view is rejected where it is named | as Bounded | as Bounded |
| Fast path | A Vyukov-style MPMC ring with per-slot sequence numbers; waiter queues under a spin lock taken only to park or wake; no allocation | Waiter queue only | Ring of segments; one allocation per 32 sends at most |

**`Select`** waits on several operations and completes exactly one:

```zaken
// corpus: parse
// Zaken proposal (Std): std/task Select; a view kind that borrows the handles of its arms
export struct Select {
    export func New(): Select
    export func Recv[T: Owned + Shareable](change self, rx: view Receiver[T]): SelectArm
    export func Send[T: Owned + Shareable](change self, tx: view Sender[T], take v: T): SelectArm
    export func Deadline(change self, at: time.Instant): SelectArm
    export func Wait(take self): SelectResult fails Cancelled          // one arm completed; the others did nothing
}
```

| Rule | Semantics |
| --- | --- |
| Registration | One `Waiter` per arm, in `Select`'s frame. The first wake wins by CAS on a shared selection word; the other arms are unlinked before `Wait` returns. Unsent values of `Send` arms that did not complete come back in `SelectResult` |
| Fairness | When several arms are ready at `Wait`, the scan starts at a rotating index from the slot's random generator, so no ready arm is starved. Under `--sched-seed s` the generator is seeded from `s`, so the choice is reproducible (INV-RT-11). Written order is not a priority |
| Closed channel | A `Recv` arm on a closed, drained channel completes with `none`; a `Send` arm on a closed channel completes with `Closed(v)`. Both count as ready |
| Deadline | A `Deadline` arm completes when the time passes, through the slot's timer wheel |
| Cancellation | A pending cancellation before registration fails `Wait` with `Cancelled`; during the park, if an arm completed first, that arm's result is returned (no value is lost); otherwise every arm is unlinked and `Wait` fails with `Cancelled`, returning the unsent values in the error's payload through `SelectResult` |
| Masked | Inside masked cleanup, `Wait` parks uncancellably |

**Rejected:** unbounded channels as the default (memory grows without
backpressure; `Unbounded` is explicit and allocator-charged); Go's panic on
send-on-closed (a race between `Close` and `Send` becomes a crash); first-arm
priority in `Select` (starvation; Go also randomizes).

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

1. **The flag and its sources.** A task's sticky `cancelled` flag is set by:
   - `t.Cancel()` (source `Explicit` in the child's record);
   - a scope exit other than the normal end: `Scope.Leave` and the cancelling
     `Drop` of `_s` cancel every unfinished child (source `ScopeExit`);
   - inheritance: setting the flag walks the task's open scopes' children,
     including slotless tasks, with an explicit work list (no recursion)
     (source `Inherited`);
   - a deadline frame's expiry, for the children of scopes opened inside it
     (source `Deadline`, item 7).

   A child's failure is **not** a source (D-130). Each task found parked in a
   cancellable wait is woken with `Cancelled`. A child spawned into a scope
   whose owner is cancelled starts cancelled (INV-RT-6) and runs: its first
   blocking call fails, and a child with no blocking call completes.
2. **Checks in blocking operations.** Every blocking Std operation follows one
   pattern:

   ```zaken
   // corpus: parse
   // Zaken proposal (Std, internal): Receiver[T].Recv over the internal waiter API
   export func Recv(self): ?T fails Cancelled {
       if rt.CancelPending() { fail .Cancelled }                  // entry check
       if self.PollFast() is .Some(v) { return v }
       if self.IsClosedAndDrained() { return none }
       var w = rt.Waiter.New()
       self.receivers.PushBack(change w)
       let reason = rt.Park(change w, .Cancellable)
       match reason {
           .Ready => return self.TakeHandedOff(change w)          // a value or the close signal
           .Cancelled => {
               if self.Unlink(change w) is .HandedOff(v) { return v }   // the hand-off won the race
               fail .Cancelled
           }
           .TimedOut => unreachable
       }
   }
   ```

   `CancelPending()` is `(cancelled or expiredFrames > 0) and maskDepth == 0`.
   A cancellable `Park` returns `Cancelled` at once if it is pending.
3. **`Shield()`** calls `CancelMask.Enter()` and returns a `ShieldGuard` whose
   `Drop` calls `CancelMask.Exit()` (D-143). The mask is a counter, so guards
   need no nesting order. A guard is `@local`; a leaked guard leaves its task
   uncancellable (a liveness fault, never a memory fault).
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
6. **`Blocking(f)`** enqueues a job and parks cancellably until a pool thread
   starts it. If the caller is cancelled before that, the job is removed and
   `Blocking` fails with `task.Cancelled`. Once the job has started, the caller
   parks uncancellably until `f` returns, because `f` may borrow the caller's
   frame. The job runs as a slotless task that descends from the caller, so
   the caller's cancellation reaches the job: blocking Std calls inside `f`
   fail, and a foreign call inside `f` runs to completion. `Blocking` returns
   `f`'s outcome.
7. **Deadline frames (D-131).** `Within(limit, f)` pushes a `DeadlineFrame` on
   the task's frame stack (in `Within`'s own frame) and arms a timer on the
   current slot. Scopes that `f` opens link above the frame. On expiry, on the
   slot's thread:
   - the frame's `expired` is set, and the owner's `expiredFrames` is
     incremented;
   - every `ScopeState` above the frame on the owner's frame stack has its
     unfinished children cancelled (source `Deadline`), with their
     descendants. This also happens while the owner is in a masked
     `Scope.Join`: the join is not interrupted, but its children are;
   - the owner is woken with `Cancelled` if it is parked cancellably.

   `CancelPending` is then true in the owner while the frame stays open, so
   its next unmasked blocking call or `Check()` fails. When `f` ends, `Within`
   pops the frame, cancels the timer if it has not fired, and decrements
   `expiredFrames` if the frame had expired. It returns `none` exactly when its
   own frame expired, the task's sticky flag is clear, and `f` failed with a
   cancellation case (`IsCancelled()`). Otherwise `f`'s value is returned as
   `.Some(v)` (`f` completed, even after the deadline) or its failure
   propagates. A nested inner `Within` with a later deadline sees the outer
   frame's expiry as a cancellation it did not cause and propagates it; the
   outer `Within` returns `none`.
   - **Cooperative.** Expiry takes effect only at a blocking call or a
     `Check()`. Pure code without `Check` runs to completion (D-97), and masked
     cleanup completes first (D-143).
   - **The children's cancellation cases are claimed** at the inner scope's
     join (source `Deadline` is a claim candidate, §7.12.2), so a scope cut
     short by a deadline fails instead of returning a partial value.
8. **`Wait` under cancellation (D-131).** `Task.Wait` parks cancellably. When
   the waiter's cancellation becomes pending, `Wait` cancels the awaited task
   (source `Explicit`) and parks again, masked, until the task is done; then it
   returns the task's outcome. For an inherited cancellation the child was
   already cancelled (INV-RT-6), so the rule matters only for a deadline frame
   opened after the spawn. `Wait` therefore fails exactly with the child's set
   `E`.

**Timing of a deadline across a masked join** (07 §7.5 has the program):

```text
t = 0 ms    Within(100 ms) pushes frame F; f opens scope S above F
            S spawns A (parks in Receiver.Recv) and B (CPU loop, Check() every 10 ms)
t = 40 ms   f's body ends normally: inner drops, then Scope.Join(S), masked; the owner parks uncancellably
t = 100 ms  timer fires on the slot: F.expired = true; owner.expiredFrames = 1
            walk the frames above F: S -> cancel A and B (source Deadline)
            A is woken in Recv -> fails with Cancelled at once
            the owner is not woken (masked)
t <= 110 ms B's next Check() fails with Cancelled; B ends
            S's live count reaches 0 -> the join returns
            claim: A is first in spawn order, its cancellation case has source Deadline -> S fails with it
            f fails with a cancellation case -> Within pops F: F expired, sticky flag clear -> returns none
```

### 7.8 Timers

A hierarchical timing wheel per slot (Varghese and Lauck): six levels of 64
buckets with a 1 ms tick, covering about 2.2 years. Entries are intrusive nodes
in waiters and deadline frames, so arming allocates nothing. Insert and cancel
are O(1); expiry is O(1) amortized per entry, with cascading. A task woken by
another cause unlinks its entry under the wheel's lock (contended only when the
task has moved to another slot). Slotless tasks arm their timers on slot 0's
wheel. Rejected: a binary heap (O(log n) cancel, which is the common case for
timeouts); a single global wheel (contention).

### 7.9 Blocking pool, slotless tasks and the blocked-worker monitor

- **Blocking pool.** `Blocking(f)` enqueues a job holding `f`, the caller's
  waiter and the caller's header, and parks the caller (§7.7 item 6). Pool
  threads start on demand, up to 512 by default, with 8 MiB OS stacks, and
  exit after 10 s idle. Their thread slots hold no worker, so C3 brackets on
  them are ignored.
- **Slotless tasks (contract C11, D-133).** A pool thread runs each job inside a
  slotless `TaskHeader` in its own frame:
  - it is registered as the only child of an internal `ScopeState` that
    `Blocking` places in the caller's frame and links on the caller's frame
    stack, so the cancellation walks of §7.7 reach it;
  - its trace-ring word points at the caller's ring, and its `locals` at the
    caller's table: the caller is parked, so nothing else touches them;
  - its own `maskDepth` starts at zero;
  - a park blocks the pool thread on the header's futex; it is never stolen;
  - `scope`, `spawn`, `Within`, `Check` and every blocking Std call inside `f`
    behave as in any task. Children of a scope inside `f` are ordinary tasks
    on the scheduler, and the join blocks the pool thread.

  `task.Enter` (C10) builds the same state in its own frame on a foreign
  thread. The fallback F1 (§7.14) runs every task this way.
- **`WithStack(options, f)`** opens an internal scope, spawns `f` with the
  options through the same path as `SpawnWith`, and waits for it. Unlike
  `s.SpawnWith`, it accepts a fallible, borrowing `f`, because it joins before
  it returns.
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
  signatures; P3 forbids inferring it); a fixed extra worker pool (wastes cores);
  making `Blocking` a MIR operation (it would need a twenty-first lang item for
  a check the signature already gives).

### 7.10 `PinToThread` and pinned parks

`PinToThread()` hands the current worker's slot to a spare thread and makes the
current OS thread a dedicated thread for this task, as Go's `LockOSThread`
does. Wakes of a pinned task go to its thread's futex; I/O objects stay bound to
slot pollers. `Unpin()` and task end return the thread to the spare list. `Main`
starts on the process's main thread, so a `Main` that pins itself before its
first park stays on it (needed by GUI and some C libraries). A park inside a
foreign callback (`callbackDepth > 0`, C10) is a **pinned park** for the rest
of that callback: the slot goes to a spare and the task resumes on the same
OS thread. A thread-affine foreign handle (`affinity = "thread"`,
[15-ffi-unsafe](15-ffi-unsafe.md) §7.10) needs a pinned task.

### 7.11 Task-local storage

`task.Local[T]` keys are constants: `const RequestId = task.Local[u64].Declare("acme.dev/server.RequestId")`.
The key's identity is a 64-bit hash of the name computed at compile time; a
debug build checks at first use that no two keys with the same hash have
different types. The per-task table is a small vector of `(key, value)` pairs,
searched linearly (tasks hold few keys). `Set` takes `in alloc`: the value is
stored in a block from that allocator, whose handle the table keeps, so it must
be of the static or counted class (D-104). The table itself comes from the
runtime slab (§7.18). It is dropped at task end with cancellation masked.
Children do not inherit values; slotless tasks share their creator's table.
Rejected: thread-local storage (wrong under migration); inherited contexts
(hidden data flow; the parent passes values explicitly).

### 7.12 Lowering contract of `scope`, `spawn`, `Wait` (C6), collect-all

The MIR shape is [05-mir](05-mir.md) §7.9, amended by request R-C1 to the
collect-all shape below (D-130). `_s` is an ordinary local in reverse
declaration order (D-135): it is declared first in the scope, so its join comes
after the drops of every local declared inside the scope and before the drops
of every place declared outside it.

For `let v = try scope { body }` whose spawn sites fail with `E1 … En`, S4
computes `Es = Ebody | E1 | … | En` (07 §7.4), and lowering produces:

```text
// pseudo-MIR over 05-mir §7.9 (D-130, D-135)
_s:  task.Scope = Scope.Enter()            // ScopeState in the parent's frame; linked on the task's frame stack
_ff: ?Es = none                            // claim slot in the parent's frame; written only inside Join and Leave
<body>                                     // spawns: _t = Spawn(id) with the environment built in the parent
normal end:      value computed into a temporary
                 drops of the scope's inner locals, in reverse order
                 Scope.Join(take _s, &_ff)       // masked; waits for every child; claims (§7.12.2)
                 if _ff is .Some(e) { fail take e }
                 value
return / break / continue edge leaving the scope:
                 drops of the scope's inner locals
                 Scope.Leave(take _s, &_ff)      // cancels unfinished children (ScopeExit), waits masked, claims
                 if _ff is .Some(e) { fail take e }   // a claimed child failure replaces the exit
                 the exit continues
failure edge e leaving the scope (from the body, including a consumed child error):
                 drops of the scope's inner locals (failure cause)
                 Drop(_s)                        // cancels (ScopeExit), waits masked, drops every unconsumed outcome
                 fail e                          // the body's error wins
```

#### 7.12.1 Spawn and the per-site glue

For `spawn F(a1, …, ak)`:
1. The arguments are evaluated in the parent, left to right in written order
   (D-290), by their declared modes, into an environment tuple (05 §7.9). BCK
   has checked the borrowed ones against the scope region.
2. The compiler emits a thunk `__spawn_j(rec: *TaskRecord)`. It takes the
   environment from `rec.argsBlock`, calls `attempt F(args…)`, stores `.Ok(v)`
   or `.Err(e)` in `rec.slot`, sets `outcome` to `Value` or `Error`, pushes
   the record on the scope's `done` list, and wakes the record's waiter or the
   scope's join waiter. It never claims and never cancels anything.
3. The compiler emits one glue function per spawn site, `__glue_j(rec, op,
   ff)`, which knows `E_j` and `Es`:
   - `Claim`: move `E_j` out of `rec.slot`, widen it to `Es`, and write it into
     `*ff`;
   - `Drop`: drop the outcome stored in the slot, value or error;
   - `IsCancelCase`: whether the stored error is the `@cancellation` case of
     its member type (`TypeProps.cancel_case`, D-59).

   The glue runs only on the parent's own thread, inside `Join`, `Leave` or
   `Drop(_s)`. So the parent's frame is written only by the parent, and the
   oracle runs the glue like any other code (TEST-O1).
4. The `Spawn` operation calls `Scope.Spawn[A, T, E](_s, take env, __spawn_j,
   __glue_j)`, a thin generic shell over a non-generic `SpawnRaw` (sizes and
   alignments of the record's slots, entry, glue, options), which returns
   `Task[T, E]`.

#### 7.12.2 The claim

`Scope.Join` waits, masked, until `live == 0`. `Scope.Leave` first sets the
`cancelled` flag of every unfinished child with source `ScopeExit` (and their
descendants), then does the same as `Join`. Both then walk the children **in
spawn order**:
- a record whose outcome is `Consumed` is skipped;
- a record with an unconsumed `Error` is a **claim candidate** unless its
  error is a cancellation case (`IsCancelCase`) and its `cancelSource` is
  `Explicit` or `ScopeExit`: the parent asked for that cancellation;
- the first candidate is claimed into `_ff`; every later candidate is dropped,
  and those that are not cancellation cases are counted in `lateFailures`;
- every other unconsumed outcome (a value never waited for, an excluded
  cancellation case) is dropped.

`Drop(_s)` on a failure edge does the same cancellation and wait, claims
nothing, drops every unconsumed outcome, and counts the non-cancellation
failures. The count is printed with the trace ("+2 failures after the
first"). Records are then freed. The choice depends only on spawn order and
outcomes, never on timing (INV-RT-9). An inherited cancellation (source
`Inherited`) or a deadline (source `Deadline`) is a candidate: the scope did
not finish its work, so it does not succeed.

#### 7.12.3 `Wait` and `WaitAll`

`Task.Wait(take self)` parks on `rec.waiter` until the outcome is not
`Pending`, with the cancellation rule of §7.7 item 8. It then moves the value
out of the slot, or fails with the error, which it moves out; a consumed error
also appends the child's trace-ring entries to the waiter's ring (C9). The
outcome becomes `Consumed`, so the join never sees it. A scope handle (`scope s
{ … }`) gives `s` as a view of `_s`; `s.Spawn(f)` is `SpawnOwned` with a `take
() => void` lambda that fails with `Never`, so it has no failure path.

`task.WaitAll(take tasks)` waits on the scope's `done` list, so it observes the
children in completion order. On the first failure among `tasks` it fails with
that error, consuming it. It drops its other handles, leaving their outcomes
unconsumed: a `try` then takes the scope's failure edge, which cancels them.
When all succeed, it returns their values in the list's order, in a list from
the tasks list's own allocator. It is the Std form of first-failure-cancels
(errgroup) over the collect-all primitive; completion order under
`--sched-seed s` is a function of `s` (INV-RT-11).

#### 7.12.4 The supervision example, step by step

07 §7.4 shows `Supervise`, which restarts a worker that fails. One iteration
of its loop, where `RunWorker` fails with `WorkerError.Crashed`:
1. `scope` entry: `_s = Scope.Enter()` links `ScopeState` on the supervisor's
   frame stack; `_ff = none` (here `Es = task.Cancelled | WorkerError`, the
   union of the body's set and the child's).
2. `spawn RunWorker(name)`: `name` is evaluated in the parent and borrowed
   (look); `Spawn` absorbs the loan into `_s`, creates `TaskRecord r1`
   (outcome `Pending`) and returns `worker: Task[void, WorkerError]`.
3. `attempt worker.Wait()`: the supervisor parks on `r1.waiter`.
4. The child fails: `__spawn_j` stores `.Crashed` in `r1.slot`, sets `outcome =
   Error` and wakes the waiter. No sibling and no body is cancelled.
5. `Wait` resumes, moves `.Crashed` out (`outcome = Consumed`), and appends the
   child's trace; `attempt` turns it into `.Err(.Crashed)`.
6. The `.Err(e)` arm logs and continues the loop; `try time.Sleep(…)` parks.
   The next iteration spawns `r2`.
7. If the supervisor is cancelled from outside while parked in `Wait` on `r2`
   (step 3): the cancellation walk has already cancelled `r2`'s task
   (`Inherited`); `Wait` cancels it again (no effect), parks masked, and
   receives `.Cancelled` from `RunWorker`. The arm `.Err(.Cancelled)` fails the
   body, so the failure edge leaves the scope.
8. Failure edge: inner drops, then `Drop(_s)`: no unfinished child, no
   unconsumed outcome (`r1` and `r2` are `Consumed`); the records are freed;
   `fail e`.
9. Had the loop ended by `break` with an unconsumed failed child in the scope,
   step 8 would have been `Scope.Leave`, and that failure would have been
   claimed into `_ff` and raised instead of the `break` completing the scope.

### 7.13 Modes

| Mode | Selected by | Scheduler | `scope`/`spawn` | Blocking I/O |
| --- | --- | --- | --- | --- |
| Multi-thread (default) | — | §7.1; workers, monitor and pool start lazily | yes | parks the task |
| Single-thread | `--runtime single` | one slot, one worker, no stealing, no monitor handoff (foreign calls simply block) | yes | parks the task |
| Seeded | `--runtime single --sched-seed s` (tests) | as single, with seeded selection, seeded `Select` rotation and injected yields at park points | yes | parks the task |
| Freestanding | `--runtime none` | none; L18 and L19 absent; no task scratch | rejected with a diagnostic | calls the platform directly |

### 7.14 The M1 prototype and its abandonment criteria

**What the prototype is.** A disposable runtime in the Phase 0 language (Rust,
16 §16.2): context switch in `global_asm!`, stacks and guards as in §7.3, the
scheduler of §7.1, IOCP and epoll pollers, the timer wheel, the monitor, and an
accept-and-echo server. It runs on Windows x64 and Linux x86-64.

**What it measures** (07 §7.11): REQ-RT-1, REQ-RT-2, REQ-RT-5, REQ-RT-4 (100K
connections), the Windows guard behaviour (DEL-RT-M1-3), the stack depth of
foreign code on a default task stack (DEL-RT-M1-6), and the Linux mapping
count per task (§7.3).

**Abandonment criteria, written in advance:**
1. idle tasks commit more than 16 KiB each (REQ-RT-1) on Windows or Linux;
2. the switch of REQ-RT-2 costs more than 1 µs;
3. Windows guard pages cannot be made reliable: any DEL-RT-M1-3 case corrupts
   memory or hangs instead of aborting cleanly, with both the TEB approach and
   the fiber fallback. The cases include an overflow inside a foreign call at
   depth.

A foreign call chain that needs more than the 1 MiB default is not an
abandonment: it raises the default or routes the library through `Blocking`
(DEL-RT-M1-6 records which).

**The pre-decided fallback, stage F1: an OS thread per task**, with identical
semantics. Each task is a slotless task on its own OS thread with the same
reservation, so the guard comes from the OS. `Park` and `Wake` become a per-task
futex. One poller thread serves all I/O. `scope`, `spawn`, `Wait`, collect-all,
cancellation, masking, `Shield`, `Within` and the lowering contract C6 are
unchanged, so **no program and no language rule changes**. The degraded
contract is in §7.15. **Stage F2**, a stackless lowering of provably bounded
tasks (07 §7.10), is a later compiler optimization and is re-planned only if
F1's costs block a flagship.

**What carries forward from the prototype.** The measured numbers (one summary
line in the decision log; the data in the evidence store), the frame-image
tables of §7.4, the guard procedure of §7.3, and the test programs, which are
re-written in Zaken for the `runtime/` corpus at M4. The Rust code does not
carry forward.

### 7.15 Cost model (R9-6)

Every cost a program pays for stackful tasks, with its class and target. The
M1 prototype and the M4 runtime measure the rows marked with a requirement.

| Cost | Class | Target | Label | Measured by |
| --- | --- | --- | --- | --- |
| Address space per task | stack + guard + scratch reservation | 2.06 MiB (1 MiB + 64 KiB + 1 MiB) | D | §7.3 |
| Kernel mappings per task (Linux) | 2 | caps ≈ 32,000 tasks at the default `vm.max_map_count` | D | DEL-RT-M1-2 |
| Committed memory of an idle task | header page + the touched stack pages | ≈ 8 KiB (4 KiB pages), 16 KiB (macOS) | E | REQ-RT-1 |
| Spawn with a pooled reservation | record from the slab, `StackStart`, one deque push | ≤ 500 ns with join | E | REQ-RT-6 |
| Spawn with a fresh reservation | + `mmap` and `mprotect` (two `VirtualAlloc` calls on Windows) | + 2–5 µs | U | DEL-RT-M1-2 |
| Context switch, raw | callee-saved registers + SP (+ three TEB words on Windows) | ≤ 20 ns SysV, ≤ 40 ns Windows | E | REQ-RT-2 |
| Park-to-resume on one worker | switch + queue operations | ≤ 100 ns (abandonment at 1 µs) | E | REQ-RT-2 |
| Stack probe | one touch per 4 KiB page, only in frames larger than 4 KiB; zero instructions in smaller frames | ≈ 1 ns per committed page | D (count), E (time) | INV-RT-4 test |
| First touch of a stack page (commit on demand) | one page fault (Linux, macOS) or guard-page fault plus re-arm (Windows) | ≈ 1 µs (Linux), 2–5 µs (Windows) | U | DEL-RT-M1-2 |
| FFI bracket (C3) | two release stores of a thread-local counter | ≤ 5 ns per call | E | REQ-RT-5 |
| Callback prologue and epilogue (C10) | two counter increments, two depth updates | ≤ 10 ns per callback, within REQ-FFI-6 | E | REQ-FFI-6 |
| Task scratch allocation | bump, limit compare, depth compare | ≤ 8 instructions | D | REQ-RT-14 |
| Cancellation mask (C7) | one load of the current task, one non-atomic add per bracket | ≈ 1 ns | E | TEST-L5 benchmarks |
| Start-up of a program without concurrency | one reservation for `Main`, one switch; no other thread | ≤ 1 ms to `Main` | E | REQ-RT-12, REQ-RT-15 |

**Runtime-checked view alternatives** (D-Q1's fallback, R9-6). When a pattern
is rejected and its program moves to a checked Std alternative, it pays:

| Alternative | Cost per access | Class | Label |
| --- | --- | --- | --- |
| `RefCell[T].Borrow` / `BorrowChange` | one load, one compare and branch, a non-atomic increment, and the decrement when the guard drops; panics on conflict | ≈ 1–2 ns, no allocation | D (count), E (time) |
| `Pool[T]` with `Handle[T]` | an index bounds check and a generation compare (one load) | ≈ 1 ns | D (count), E (time) |
| Index into a `List` instead of a view | one bounds check, elided when proved in range (D-Q9) | ≤ 1 ns | D |
| `Mutex[T]`, uncontended | one CAS to lock, one release store to unlock | ≈ 15–25 ns | E |
| `AtomicShared[T]` clone and drop | one atomic read-modify-write each; under contention a cache-line transfer | ≈ 5 ns uncontended, 50–100 ns contended | E (uncontended), U (contended) |
| Counted allocator handle (D-104) | one read-modify-write per container lifetime, atomic iff the allocator is `Shareable` | per container, not per allocation | D |

**The degraded contract if M1 misses (fallback F1).** Programs are unchanged.
The targets become: idle task ≈ 20–40 KiB committed (**E**); spawn ≈ 10–20 µs
(**E**); park-to-resume ≈ 1–5 µs, an OS context switch (**E**); 10,000 tasks
rather than 100,000. Programs written for the stackful targets keep working
but should use fewer, larger tasks: fan out by chunks rather than per item,
batch channel messages, and keep one task per connection only below about
10,000 connections. 07 §7.11 restates this contract.

### 7.16 Panic and process abort (R4-8, M-4, D-136)

A `panic` anywhere (a bounds or overflow check, `assert`, unwrapping `none`,
the runtime's own consistency checks, a panic inside a foreign callback)
calls the `Panic` lang item, which calls `rt.Abort(message)` while the runtime
runs:
1. **One winner.** The first caller sets `Scheduler.aborting` by CAS. Any other
   thread that panics later, or at the same time, parks its OS thread forever
   with no output.
2. **Scheduling stops.** Every worker reads `aborting` at its next switch
   point (§7.2) and parks its OS thread forever instead of resuming a task.
   The monitor stops. No task is started or resumed after the flag is set.
3. **Output.** The winner prints the message, the panicking task's spawn site,
   its error-return trace (debug and test builds) and the stack trace.
4. **The hook.** It runs the process-wide `OnPanic` hook once, on its own
   thread. Tasks that were running on other workers when the flag was set may
   still be running, because there is no preemption (§1), so the hook runs
   concurrently with them. The hook must therefore not park and must not lock
   anything a task may hold: a park inside it ends the process at once. It
   receives the message and writes through handles it opened in advance (a
   log file, stderr). A panic inside the hook ends the process at once.
5. **Exit.** The winner ends the process with exit code 101 (`_exit(101)`;
   `TerminateProcess(GetCurrentProcess(), 101)` on Windows). No `atexit`
   handler, C++ static destructor or C stdio flush runs.

**What a panic guarantees, and what it does not.**
- Runs: the message, the traces and `OnPanic`.
- Never runs, in any task: a drop, a `defer`, a `Finish`, a scope join, a
  task-local `Drop`, a kernel-I/O drain (INV-RT-8 yields to the process
  exit: the kernel releases pending operations with the process).
- Siblings: never resumed after the flag; one that is mid-run keeps running
  until its next switch point or until the process exits, whichever is first.
- Scopes: no join, no claim, no late-failure count.
- `Shared`, `Mutex` and other shared state: left as they are. A `Mutex` the
  panicking task held stays locked; there is no poisoning, because no task
  that could observe it runs again.
- The operating system reclaims memory, handles, sockets and OS advisory file
  locks (`flock`/`fcntl`, `LockFileEx`). It does not reclaim state whose
  existence is a file: sentinel lock files, temporary files, partial outputs.
  Std uses OS locks for file locking, and its safe must-finish writers never
  damage the destination ([05-errors](../05-errors.md) §5.16).

**Without the runtime** (`--runtime none`), `Panic` prints, runs `OnPanic`
and exits with 101 directly.

### 7.17 Task scratch (D-141)

Each task has a scratch region above its `TaskHeader` (§7.3): a bump allocator
with a per-task `ScratchState { ptr, limit, end, depth }`.

```zaken
// corpus: accept
// Zaken proposal: a per-call temporary buffer from the task's scratch region (D-96, D-141)
func Render(rows: Row[], change out: io.Writer) fails io.IoError {
    let scratch = task.Scratch()                 // a frame at the task's bump pointer
    var line = String.New(in: scratch)           // a view kind of `scratch` (D-104 borrowed handle)
    for r in rows {
        line.Clear()
        r.FormatInto(change line)
        try out.Write(line.Bytes())
    }
}                                                // `line` drops, then `scratch`: the region resets to its mark
```

- **Open.** `task.Scratch()` reads the current task (two loads through the C2
  worker word) and returns a frame holding the state's address, `mark = ptr`
  and `depth = ++state.depth`.
- **Allocate.** `in: frame` passes the frame's borrowed handle (D-104), a view
  of the frame, so a container that uses it is a view kind of the frame (R1)
  and BCK keeps it from outliving the frame. The fast path, inlined, is:
  align `ptr`; compare `ptr + size` with `limit`; compare `frame.depth` with
  `state.depth`; store the new `ptr` (≤ 8 instructions, **D**). Freeing is a
  no-op, except that freeing or growing the most recent allocation adjusts
  `ptr` in place.
- **Slow paths.** Past `limit`, the allocator commits the next 64 KiB step (up
  to `end`, the reservation's end). Past `end`, growth aborts: the frame's `Failure` is
  `Never` (D-211, 05 §5.7). If the frame is not the innermost
  open frame (`frame.depth != state.depth`, for example a list of an outer
  frame that grows inside a callee's frame), the allocation goes to a spill
  chunk of at least 64 KiB from the page allocator, owned by that frame, and
  never above an inner frame's mark (INV-RT-16).
- **Close.** Dropping the frame frees its spill chunks and, if it is the
  innermost frame, sets `ptr = mark` and `depth -= 1`. Dropping frames out of
  order (possible only by moving frames into containers) aborts with "scratch
  frames dropped out of order" (FAIL-RT-16).
- **Crossing.** A frame is `@local`, and so is every container type over its
  handle, so neither crosses into a child. A child may still read a slice
  `T[]` of scratch memory: a slice's type does not mention the allocator, and
  the frame, declared outside the scope, outlives the join.
- **Task end.** The region resets; pooling releases its pages beyond the first
  64 KiB (§7.3).
- **Freestanding.** There is no task scratch under `--runtime none`; code uses
  `mem.Bump` over a caller buffer such as a `u8[4096]` local
  ([16-memory-control](16-memory-control.md)).
- **Rejected:** `alloca` and VLAs (D-96: task scratch replaces them at a stated
  price); a scratch reset by an explicit `Reset()` call (a view of reset
  memory would need a runtime count, as the counted class pays); per-frame
  separate reservations (one system call per frame).

### 7.18 Runtime start-up, allocation sources and what a single-task program pays

- **Start-up (D-142).** `Start` reserves `Main`'s stack and scratch, creates
  slot 0 and its poller lazily (on the first I/O registration), and switches
  to `Main` on the process's main thread. Workers 2..N, the monitor and the
  blocking pool start at the first `spawn`, `Blocking` or `WithStack`. A program
  that never spawns has one OS thread (REQ-RT-15), pays one reservation and
  one switch at start (REQ-RT-12), and carries the runtime's code
  (REQ-RT-13).
- **Allocation sources (D-93).** Every runtime allocation names its source:

| Allocation | Source |
| --- | --- |
| Task reservations (stack, scratch, guard) and pooled reservations | Page allocator (`mmap`, `VirtualAlloc`) |
| `TaskRecord`, `LocalTable`, scheduler and slot structures | The runtime slab, over the page allocator |
| Task-local values | The `in alloc` of `Local.Set` |
| Channel buffers and segments | The channel's `in alloc` |
| Waiters, deadline frames, slotless task headers | The frame of the task that waits, `Within`'s frame, the pool thread's or `Enter`'s frame |
| Scratch spill chunks | Page allocator, owned by the frame |

  No runtime allocation reaches the general-purpose heap, so a program with
  no heap allocator reachable still runs tasks.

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
| FAIL-RT-8 | performance cliff | Windows commit charge: 100K × 1 MiB would be 100 GiB if committed eagerly | REQ-RT-1 measurement | Reserve-only plus guard-page growth; never `MEM_COMMIT` the whole stack |
| FAIL-RT-9 | performance cliff | Linux strict overcommit charges the whole read-write range | Start-up reads `/proc/sys/vm/overcommit_memory` | Grow-on-fault mode of §7.3 |
| FAIL-RT-10 | performance cliff | macOS arm64's 16 KiB pages put an idle task at the 16 KiB limit | REQ-RT-1 on macOS | Accepted: the 07 criterion names Windows and Linux; macOS reports its figure |
| FAIL-RT-11 | performance cliff | A CPU-bound task starves its slot's other tasks | Monitor's long-running report | Other workers steal; `task.Yield()`; preemption reconsidered after 1.0 |
| FAIL-RT-12 | performance cliff | Thundering herd on wakes | `searching` counter metrics | At most half the workers search |
| FAIL-RT-13 | false rejection | `scope` in a freestanding build | Diagnostic from TYP naming `--runtime none` | By design |
| FAIL-RT-14 | internal error | The runtime panics on an internal inconsistency | Abort message with the runtime state | Treated as wrong code: fix plus regression |
| FAIL-RT-15 | capacity | Linux `vm.max_map_count` caps the task count (two mappings per task) | Start-up reads the value; a spawn beyond the cap aborts naming the sysctl | Documented deployment requirement for REQ-RT-4; reported by `--runtime-info` |
| FAIL-RT-16 | internal error (by design) | Scratch frames dropped out of order | Abort with "scratch frames dropped out of order" | By design: the program moved frames into containers; INV-RT-16 cases |
| FAIL-RT-17 | liveness | A masked drop, `defer` or shielded `Finish` blocks forever, so neither cancellation nor a deadline can end it | The monitor's long-park report names masked parks | By design (D-143): cleanup is uninterruptible; Std's `Drop`s never wait on another task |
| FAIL-RT-18 | wrong code | Foreign code overflows a task stack below the guard's reach | DEL-RT-M1-6 depth measurements; `runtime/stack` foreign-overflow cases | Raise the reserve or route through `Blocking` (8 MiB OS stacks) |
| FAIL-RT-19 | liveness | `OnPanic` parks or locks something a task holds | A park inside the hook ends the process with 101 | By design (§7.16); the hook's documentation |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-RT-M0-1 | M0 | Runtime microbenchmark definitions (REQ-RT-1, -2, -4, -5, -6) registered in the benchmark harness skeleton | The harness lists them and fails "not implemented" rather than passing |
| DEL-RT-M1-1 | M1 | The prototype of §7.14 on Windows x64 and Linux x86-64 | Builds and runs the accept-and-echo server with 100K connections |
| DEL-RT-M1-2 | M1 | Measurements against REQ-RT-1, -2, -4, -5, the fresh-spawn and first-touch rows of §7.15, and the Linux mappings per task | One summary line per requirement in the decision log; raw data in the evidence store |
| DEL-RT-M1-3 | M1 | Windows guard verification: deep recursion in a task aborts cleanly; growth across 1,000 pages; growth after stack reuse from the pool; overflow inside a foreign call; vectored and SEH handlers present; TEB approach, and the fiber fallback if needed | Every case passes or the criterion 3 failure is recorded |
| DEL-RT-M1-4 | M1 | The decision: stackful runtime, or fallback F1 | A one-line ruling in the decision log; this document amended if F1 |
| DEL-RT-M1-5 | M1 | Contracts C1–C11 frozen, signed off by MIR, ANL, CG and FFI | The table of §3.3 has no open cell |
| DEL-RT-M1-6 | M1 | Foreign stack depth: the high-water stack use of sqlite3 (a complex query), zlib (inflate) and one libcurl transfer, called on a default task stack on both hosts, and an overflow inside a foreign call | The default reserve covers each with 2× headroom, or the decision log records the raised default or the `Blocking` route |
| DEL-RT-M2-1 | M2 | The reference semantics of `scope`, `spawn`, `Wait`, `WaitAll`, `Cancel`, `Shield`, `Within`, collect-all and masking, as executable rules for the interpreter's seeded task model (INT) | `concurrency/` corpus green under `run --interp` with three seeds |
| DEL-RT-M3-1 | M3 | Cancellation and masking verified on real MIR by lattice family TEST-L5 under the oracle | Zero oracle violations; expected verdicts of `lattice/expect-cancel.toml` met |
| DEL-RT-M3-2 | M3 | Collect-all, late-failure and explicit-cancel semantics cases; the reproducibility test of report 05 experiment 4.7: 1,000 seeds over a program with failing children | INV-RT-9 cases green under the interpreter; the scope's error identical across all seeds; `WaitAll`'s error stable per seed |
| DEL-RT-M4-1 | M4 | The runtime in Zaken on Windows x64 and Linux x86-64: scheduler, stacks and guards, I19–I21 with CG, parking, `Mutex`, blocking pool and slotless tasks, monitor, IOCP and epoll for pipes, console and files, internal timers | `runtime/` and `concurrency/` families green natively and under `--runtime single` |
| DEL-RT-M4-2 | M4 | Native lowering contracts C1–C9 and C11 live | Interpreter and native outputs agree on `concurrency/` |
| DEL-RT-M4-3 | M4 | Freestanding and single-thread modes; lazy start | REQ-RT-10, REQ-RT-11, REQ-RT-15 |
| DEL-RT-M4-4 | M4 | Budgets on the Zaken runtime | REQ-RT-1, -2, -5, -6, -12, -14 met (gate); REQ-RT-3, -8, -13 reported |
| DEL-RT-M4-5 | M4 | Task scratch and `ShieldGuard`; the panic abort protocol | `runtime/scratch` (INV-RT-16) and `runtime/panic` cases green |
| DEL-RT-M4-6 | M4 | Contract C10 with `task.Enter` and the pinned park for foreign frames (D-293), so the FFI safe-generator gate (DEL-FFI-M4-3, fixture F2) can run at M4 | `ffi/callback/` cases, including foreign-thread entry |
| DEL-RT-M5-1 | M5 | Network I/O on all pollers (TCP, UDP, accept, connect) and kqueue on macOS; Linux aarch64 and macOS aarch64 stacks and switch | REQ-RT-9 on the four targets; flagship 2 serves 10K connections |
| DEL-RT-M5-2 | M5 | Public timers: `time.Sleep`, `Within`, `WithinOrFail`, deadlines in `Select` | REQ-RT-7; the deadline cells of TEST-L5 |
| DEL-RT-M5-3 | M5 | `PinToThread`, `Unpin`, task-local storage | `runtime/pin` and `runtime/local` cases |
| DEL-RT-M5-4 | M5 | 100K-task accept-and-echo on the Zaken runtime, Windows and Linux | REQ-RT-4 |
| DEL-RT-M5-5 | M5 | Channels (`Bounded`, `Rendezvous`, `Unbounded`) and `Select` per the table of §7.5 | One corpus case per table row; INV-RT-14 stress |
| DEL-RT-M6-1 | M6 | io_uring backend, adopted only if it beats epoll by ≥ 10% on the file and echo benchmarks | Measured decision recorded |
| DEL-RT-M6-2 | M6 | Gates REQ-RT-3, REQ-RT-8, REQ-RT-13 and the runtime rows of [12-std](12-std.md) §6.2 (REQ-STD-33..36) | Met or written exception |
| DEL-RT-M6-3 | M6 | The stress suite: seeded chaos, 10⁸ park/wake pairs, cancellation storms | Green at the milestone exit |
| DEL-RT-M7-1 | M7 | Public `std/task` API frozen; runtime documentation generated | `api diff` reviewed |

## 10. Tests

- **Corpus families** ([13-testing](13-testing.md) §7.2): `concurrency/`
  (scope, spawn, `Wait`, `WaitAll`, `Cancel`, `Shield`, `Within`, collect-all,
  channels and `Select`, one case per row of the §7.5 tables), `runtime/`
  (stacks, overflow, context images, entry and exit codes, pinning, task-local
  storage, monitor handoff, scratch, panic, blocking and slotless tasks),
  `ffi/errno`, `ffi/callback`, `net/`, `fs/`.
- **Directives:** `// runtime: single | multi | none`, `// sched-seed: N`.
- **Lattice family TEST-L5 (cancellation).** Its expectation table is
  **`lattice/expect-cancel.toml`**, owned by RT with ANL (for ZK0419). The
  axes, accepted from 13-testing §5:
  - operation: `Recv`, `Send`, `Select`, `Lock`, `Read`, `Sleep`, `Wait`,
    `WaitAll`, `Blocking`, `Check`;
  - catch shape: propagate, explicit `.Cancelled`, wildcard, member-type arm,
    `attempt` (D-138);
  - mask context: none, `Shield` guard, `Drop`, `defer`;
  - trigger: cancelled before entry, during the park, **scope failure exit**,
    `Leave` by `return`/`break`, `Within` deadline (including a deadline over a
    masked join), explicit `Cancel` of the waited task. The trigger "sibling
    failure" of 13 §5 is **rejected**: under collect-all a sibling's failure
    is not a cancellation (D-130). Request R-X1 replaces it;
  - exit.

  Each row of the table gives the expected outcome (value, the cancellation
  case, `none` from `Within`) and the expected mask state.
- **TEST-L4** (task crossing and the scope region) is owned by ANL and BCK
  (07-analyses §10); this document adds the exit values of the claim (normal,
  `return`, failure, deadline) to its exit axis.
- **Oracle:** the interpreter's seeded task model runs every accepted
  concurrency program (TEST-O1); native and interpreter outputs are compared
  (TEST-D1) with output independent of interleaving by construction of the
  cases.
- **Benchmarks:** runtime microbenchmarks R1–R6 (REQ-RT-1..6), REQ-RT-13..15
  and the Std rows REQ-STD-33..36. Scenarios E0–E13 do not exercise the
  runtime, apart from E0 and E2 on the flagship programs (the runtime is
  precompiled Std).

## 11. Review checklist

1. Can any path let a task change OS thread between an extern call and its
   error capture, inside a foreign call, or with foreign frames on its stack
   (INV-RT-1)?
2. Does the change store a pointer to stack or scratch memory anywhere that can
   outlive the park or the frame (INV-RT-2, INV-RT-16)?
3. Is every new blocking operation's entry check and wake handling present, and
   does its error type have an `@cancellation` case?
4. Does every kernel request with a task-memory buffer have a drain path
   (INV-RT-8)?
5. Is the park/wake protocol free of lost wakeups (INV-RT-13)? Is there a seeded
   stress case for the new interleaving?
6. Do fast paths allocate (INV-RT-10)? Does any allocation reach the
   general-purpose heap (§7.18)?
7. Does the change alter contracts C1–C11? Then it is an amendment, signed off by
   MIR, ANL, CG and FFI.
8. Are per-target differences (page size, TEB, `x18`, mapping limits) handled
   on all four targets?
9. Are the budgets of §6 and the rows of §7.15 re-measured when a hot path
   changes?
10. Can a child's failure, or the timing of children, change which error a
    scope reports (INV-RT-9)?

## 12. Open items

None. The items of the previous revision are closed:
- **O-1 (fallback wording)**: closed; 07 §7.11 states D-Q4's fallback, with the
  stackless lowering as the later F2 (§7.14).
- **O-2 (`Within` without a child task)**: closed by D-76 and D-131.
- **O-3 (stack-probe "metadata")**: closed; probes are contract C5 and the
  interval is a target constant (07 §7.7 now says so).
- **O-4 (who marks foreign calls)**: closed; C3 is a CG obligation on every
  extern call ([09-codegen](09-codegen.md) §7.11).
- **O-5 (first failure versus the propagated error)**: superseded by
  collect-all (D-130): the parent alone claims, at the join (§7.12, request
  R-C1).
