# 7. Async and concurrency

**Decision.** Zaken commits to two things.
- **Semantics: colourless, structured concurrency.** There is no `async` and no
  `await`. Any function may block. Concurrent work exists only inside a
  `scope`, which outlives all of its tasks and collects every child's outcome.
- **First runtime: stackful lightweight tasks** on an M:N work-stealing
  scheduler in Std, with an I/O poller underneath.

Cancellation is a typed, level-triggered failure. One type property,
`local` (declared on exported types, computed for private ones), replaces Rust's `Send` and `Sync` and Buk's six crossing facts.

The source language has no colour, so a later compiler can lower provably
bounded tasks to stackless state machines without changing any program
(§7.10).

Status: Zaken proposal. The runtime is specified in
[design/10-runtime](design/10-runtime.md), which wins where this chapter is
shorter (D-101). Research basis:
[research/05-ext-errors-async.md](research/05-ext-errors-async.md) §2–3. That
report recommended the opposite runtime: stackless frames with compiler-inferred
execution classes and explicit `await`. §7.9 records the disagreement and the
reasons.

## 7.1 Why colourless and structured

| System | Model | Colour | Structured | Cancellation | Data-race freedom | Per-task memory |
| --- | --- | --- | --- | --- | --- | --- |
| Go | stackful, copied stacks (GC needed) | none | no (`go` is unstructured) | `context` convention | none static | ≈2 KiB + growth |
| Rust | stackless futures, `Pin` | `async fn` | no (executor libraries) | by dropping a future | `Send`/`Sync` + borrow checker | exact frame |
| Zig 0.16 | `Io` interface parameter; threaded backend complete; evented (stackful) experimental | by parameter | `Group` | `error.Canceled` | none | thread, or stack |
| Java Loom | virtual threads, heap stack chunks (GC) | none | `StructuredTaskScope` | interrupt | none (JMM) | small |
| Swift | stackless async | `async` | task groups | cooperative flag | actors, `Sendable`, regions | frame |
| Kotlin | stackless (CPS) | `suspend` | yes | non-failure exception | none | small |
| Buk | stackless frames, inferred Direct/Suspending/Selectable | inferred, `await` at suspension | Scope, ChildSet, Supervisor | drain-before-release, not catchable | six crossing facts | frame |
| **Zaken** | **stackful, reserved stacks** | **none** | **`scope` only, collect-all** | **typed, level-triggered** | **borrows + `local`** | **≈ 8 KiB committed (E) + 2 MiB reserved** |

Two lessons decide the semantics. Go shows that "no colour" is what makes
concurrency easy to use. Trio, Kotlin and Java's JEP 505 show that structure
(no task outlives its scope) is what makes it correct. Zaken takes both. The
borrow checker adds what Go lacks: no data races.

## 7.2 The model

```zaken
// corpus: accept
// Two children; the scope's value is the pair. Each Wait consumes its child's outcome.
func LoadProfile(id: UserId, in alloc): (User, List[Post]) fails net.HttpError {
    return try scope {
        let u = spawn FetchUser(id)          // a child task; FetchUser runs concurrently
        let p = spawn FetchPosts(id)
        (try u.Wait(), try p.Wait())         // the scope block's value
    }
}
```

- **`scope { … }`** is an expression that waits for all of its children before
  producing its value. It **collects every outcome** (D-130): a child's failure
  does not cancel its siblings or the body. The failure stays in the child's
  task until the body consumes it with `Wait`, or until the scope ends (§7.4).
- **`spawn Call(args)`** evaluates the arguments in the parent, left to right
  (D-290), starts `Call` in a new task and returns a `Task[T, E]` handle.
  `spawn () => { … }` starts a block. `spawn` is legal only lexically inside a
  `scope`.
- **`t.Wait()`** takes the handle (`Wait(take self)`), blocks until the child
  finishes, and returns its value or fails with its error, exactly the child's
  set `E`. Waiting consumes the outcome. If the waiting task is cancelled while
  it waits, `Wait` cancels the child and returns what the child ends with
  (D-131).
- A `spawn` statement whose task value is unused is allowed (no `_ =`, R7): the
  scope owns the task and joins it.
- **`Task[T, E]` is a view of its scope.** It cannot escape the scope, and it is
  `local`: only the scope's own task waits on it (D-132).
- **Borrowing.** A child spawned lexically inside a scope may borrow, with
  `look` or `change` access, only places whose owner is declared outside the
  `scope` expression; everything else must be moved in. The borrow checker
  treats the scope as one region: a `change` borrow given to one child excludes
  all other access until the scope ends.
- **Order of exits (D-135).** The scope's own locals drop first, in reverse
  order; then the scope joins its children; then the places declared outside
  it may drop. No owner a child borrows can die first, and a lock guard or a
  `defer` inside the scope body runs before the scope waits.
- A `spawn` inside a lambda refers to the scope that encloses that lambda. In a
  lambda that is itself spawned, that would hand the scope state to the child,
  which is rejected (ZK0143, D-132): the child opens its own `scope`.
- **Scope handles.** `scope s { Serve(s, listener) }` names the scope; its type
  is `Scope`. A function that receives `s: Scope` can call `s.Spawn(f)`, but `f`
  must be a `take` lambda (it owns its captures) that fails with `Never`: the
  child handles its own errors. `s.SpawnWith(options, f)` also sets the child's
  stack and scratch reserves (D-140).
  The helper cannot prove that a local of its own outlives the scope. Rust's
  scoped threads make this precise with two lifetime parameters, and Zaken has
  no lifetime parameters. This is the one place where Zaken is less convenient
  than Go, where any function can `go` a closure over its locals. The trade
  keeps the language free of lifetimes.

Two Buk mechanisms are replaced:
- **Detached tasks.** There are none. A server's long-lived background work runs
  in a scope created by `Main`.
- **Supervision** (restart on failure) is a Std library over `scope` and
  `attempt`. It is not a language feature. §7.4 shows it.

## 7.3 The eight patterns

Each pattern is a corpus case.

```zaken
// corpus: accept
// 1. Fan-out / fan-in. WaitAll observes completion order: the first failure ends the body at once,
//    and leaving the scope by failure cancels the remaining children.
func FetchAll(urls: Url[], in alloc): List[Page] fails net.HttpError {
    return try scope {
        var tasks = List[Task[Page, net.HttpError]].New()
        for u in urls { tasks.Push(spawn http.Get(u)) }
        try task.WaitAll(take tasks)
    }
}
```

```zaken
// corpus: accept
// 2. Timeout: a deadline frame on the current task, no child task (D-76, D-131); none means "timed out"
func FetchQuickly(u: Url, in alloc): ?Page fails net.HttpError {
    return try task.Within(2.Seconds(), () => try http.Get(u))
}
```

```zaken
// corpus: accept
// 3. Cancelling our own child does not fail the scope: its cancellation case is not claimed (D-130)
func CrawlUntilStopped(site: Url, in alloc) fails io.IoError {
    try scope {
        let crawler = spawn Crawl(site)
        try WaitForStopSignal()
        crawler.Cancel()                  // level-triggered: Crawl's next blocking call fails with .Cancelled
    }                                     // a real IoError from Crawl before the Cancel would still fail the scope
}
```

```zaken
// corpus: accept
// 4. Server accept loop: each connection is a `take` lambda that handles its own errors (D-33)
func Serve(listener: net.Listener, in alloc) fails io.IoError {
    try scope s {
        for {
            let conn = try listener.Accept()
            s.Spawn(take () => Handle(take conn) catch {
                .Cancelled => {}
                e => log.Warn($"connection: {e}")
            })
        }
    }
}
```

```zaken
// corpus: accept
// 5. CPU-parallel map over a slice: the children borrow `data` from the caller; nothing can fail
func ChecksumAll(data: u8[], in alloc): List[u64] {
    return scope {
        var parts = List[Task[u64, Never]].New()
        for c in data.Chunks(64 * 1024) { parts.Push(spawn Checksum(c)) }
        task.WaitAll(take parts)
    }
}
```

```zaken
// corpus: accept
// 6. Shared state with a mutex (task-aware: a blocked Lock parks the task, not the thread)
func CountToEight(in alloc): u64 fails LockError {
    let counter = Mutex[Count].New(Count{n: 0})
    try scope {
        for _ in 0..8 { spawn () => { var g = try counter.Lock(); g.ValueMut().n += 1 } }
    }
    let g = try counter.Lock()
    return g.Value().n                           // a guard exposes accessors, not fields (D-116)
}
struct Count { n: u64 }
```

```zaken
// corpus: accept
// 7. Channel pipeline: Send moves ownership; the reader's loop ends when the channel closes (D-134)
func PrintLines(change file: fs.File, in alloc) fails io.IoError | SendError[String] | task.Cancelled {
    let (tx, rx) = Channel[String].Bounded(64)
    try scope {
        spawn () => {
            try for line in file.Lines() { try tx.Send(String.From(line)) }
            tx.Close()
        }
        try for line in rx { io.Print($"{line}\n") }
    }
}
```

```zaken
// corpus: accept
// 8. A long foreign call on the blocking pool; the task parks (D-133). Short foreign calls run inline.
func Digest(buf: u8[]): Hash fails task.Cancelled {
    return try task.Blocking(() => unsafe "buf is a live slice for the whole call" { sodium_hash(buf.Ptr(), buf.Len()) })
}
```

Waiting through a view is rejected, because `Wait` takes the handle
(round-3 F12):

```zaken
// corpus: reject ZK0151
func FetchAllByView(urls: Url[], in alloc): List[Page] fails net.HttpError {
    return try scope {
        var tasks = List[Task[Page, net.HttpError]].New()
        for u in urls { tasks.Push(spawn http.Get(u)) }
        var pages = List[Page].New()
        for t in tasks.Items() { pages.Push(try t.Wait()) }    // ZK0151: Wait(take self) moves out through a view
        pages
    }
}
```

The same fan-out in other languages, for comparison:

```go
// Go: no colour, but no structure and no typed errors; errgroup is a library
g, ctx := errgroup.WithContext(ctx)
pages := make([]Page, len(urls))
for i, u := range urls {
    i, u := i, u
    g.Go(func() error { p, err := get(ctx, u); pages[i] = p; return err })
}
if err := g.Wait(); err != nil { return nil, err }
```

```rust
// Rust + tokio: coloured, 'static bounds unless a scoped executor is used
let pages = futures::future::try_join_all(urls.iter().map(|u| get(u))).await?;
```

```buk
// Buk — cemented design (language/syntax.md:428-455); Scope.Spawn is a primitive whose Buk body is `trap;` today
use scope = Scope[AppError].Create(runtime.Workers(), .FailFast, capacity: 2, in: storage)
    catch { error => fail .Allocation(error), };
use profile = match scope.Spawn(|| GetProfile())
{
    .Started(child) => child,
    .Capacity { Work } => { PresentProfile(take (await Work())); fail .ScopeCapacity; },
};
```

## 7.4 Errors across task boundaries: collect-all

The rules (D-130; the mechanism is [design/10-runtime](design/10-runtime.md)
§7.12):
- A scope's error set is the union of its body's set and its children's sets.
  The compiler computes it from the `spawn` sites in the block. This is local
  to the block, not a boundary inference.
- **A child's failure is data in its task until someone consumes it.** It does
  not cancel the siblings or the body.
- **`Wait` consumes.** `try t.Wait()` propagates the child's error from the
  body; `attempt t.Wait()` turns it into a `Result`.
- **The join claims what nobody consumed.** When the scope ends without a
  failure of its own (its body ends, or `return`, `break` or `continue` leaves
  it), the first unconsumed child failure **in spawn order** becomes the
  scope's failure. Later unconsumed failures are dropped and counted in the
  error-return trace ("+2 failures after the first"). The choice never
  depends on timing.
- **The body's failure wins.** When the body fails, the scope cancels its
  unfinished children, waits for them, drops their unconsumed outcomes and
  fails with the body's error.
- **Children are cancelled only** when the scope is left early (by failure,
  `return`, `break` or `continue`), by a `Within` deadline around the scope, by
  `t.Cancel()`, or when the parent itself is cancelled.
- Cancelling a child of your own scope (`crawler.Cancel()`), or the
  cancellation an early exit causes, never fails the scope: that child's
  cancellation case is not claimed. A cancellation the scope did not ask for
  (a deadline, an outer cancellation) is claimed, so a scope cut short does
  not return a partial value.
- A child that panics aborts the process ([05-errors](05-errors.md) §5.15).

**The trade-off, against first-failure-cancels.** Trio's nurseries, Kotlin's
`coroutineScope` and Go's `errgroup` cancel every sibling as soon as one child
fails. Zaken's default does not, for three reasons. First, `attempt t.Wait()`
then really collects every outcome; under first-failure-cancels, one failure
turns the others into `Cancelled` before the body can look at them. Second, the
scope's error is deterministic: spawn order, not which child lost a race.
Third, no child writes into its parent's frame, so the lowering has no
cross-task write to verify. The cost is failure latency. A failed child is
noticed only when its handle is waited on, or at the end, and a slow sibling
keeps running meanwhile. `task.WaitAll` recovers fail-fast for a list of
children: it observes completion order and fails at the first failure, so the
early exit cancels the rest (pattern 1). For two children of different types
there is no fail-fast helper; wait on the likelier failure first.

**Supervision**, as Std writes it. The lowering is traced step by step in
[design/10-runtime](design/10-runtime.md) §7.12.4:

```zaken
// corpus: accept
// Restart a worker until it succeeds or the supervisor is cancelled. Each failure is consumed by
// `attempt worker.Wait()`, so the join has nothing to claim at run time. The scope's set still
// includes WorkerError, because the set is computed from the spawn sites, not from the waits.
func Supervise(name: str, in alloc) fails task.Cancelled | WorkerError {
    try scope {
        for {
            let worker = spawn RunWorker(name)          // Task[void, WorkerError]
            match attempt worker.Wait() {
                .Ok(_) => break
                .Err(.Cancelled) => fail task.Cancelled.Cancelled   // the supervisor itself is being cancelled
                .Err(e) => log.Warn($"{name} failed: {e}; restarting")
            }
            try time.Sleep(1.Seconds())
        }
    }
}
```

An unconsumed failure fails the scope even though the body ended normally:

```zaken
// corpus: accept
// The scope's value is computed, but the backup's failure was never consumed: at the join it is
// claimed, so Archive fails with BackupFailed and `report` is never returned.
func Archive(data: u8[], in alloc): Report fails io.IoError | BackupError {
    return try scope {
        spawn WriteBackup(data)                         // fails with BackupError.BackupFailed; nobody waits
        try Summarize(data)                             // the body's own work succeeds
    }
}
```

## 7.5 Cancellation

- **Sources.** `t.Cancel()`, an early scope exit, an outer cancellation and a
  `Within` deadline set a sticky cancelled flag on the task and its
  descendants. A sibling's failure does not (D-130).
- Every blocking Std operation checks the flag on entry and while parked. If it
  is set, the operation fails with its error type's `Cancelled` case.
- The flag is **level-triggered**: it stays set, so a swallowed cancellation
  fails again at the next blocking call (Trio's design).
- The failure travels the ordinary error path, so destructors and `defer`
  blocks run, and the task ends. A `defer` expression must have an empty error
  set (`fails Never`). Drops and defers run in one reverse order with
  cancellation masked.
- **CPU work admits the colour (D-97).** Code that never blocks is not
  cancellable mid-computation: there are no back-edge polls. Long CPU work that
  should stop early declares `fails task.Cancelled` and calls `task.Check()`:

  ```zaken
  // corpus: accept
  // Check observes Cancel, an early scope exit and Within deadlines (D-97)
  func Primes(limit: int, in alloc): List[int] fails task.Cancelled {
      var out = List[int].New()
      for n in 2..limit {
          if n % 4096 == 0 { try task.Check() }
          if IsPrime(n) { out.Push(n) }
      }
      return out
  }
  ```

- **`task.Shield()`** returns a guard that masks cancellation until it is
  dropped (D-143). It is for critical sections such as flushing a journal, and
  it can cover a must-finish `Finish`, which a lambda could not move out of
  its capture.
- **`task.Within(d, () => …)`** is a deadline on the **current** task: it
  spawns no child (D-76). When the deadline passes, the current task's
  blocking calls inside the block fail with `Cancelled`, the children of every
  scope opened inside the block are cancelled, even while the block waits in a
  scope's join, and `Within` returns `none` (D-131). `Within` and
  `WithinOrFail` take `f: change () => T fails E`, so a lambda that changes
  its captures fits, and a non-mutating one coerces (D-168). Deadlines are
  cooperative: pure code without `Check` and masked cleanup run to completion.
  [design/10-runtime](design/10-runtime.md) §7.7 has the timing diagram.
- **A deadline during masked cleanup (M-7).** The mask wins: a drop, a `defer`
  or a shielded `Finish` completes, and the deadline takes effect at the next
  unmasked blocking call. A masked operation that never returns cannot be
  interrupted; that is by design.

  ```zaken
  // corpus: accept
  // An expiry during WriteAll abandons the writer (its Drop removes the temporary file) and Within
  // returns none. An expiry during the shielded Finish waits for it, and Within returns .Some(true).
  func SaveWithin(path: str, data: u8[], in alloc): bool fails io.IoError {
      let saved = try task.Within(5.Seconds(), () => {
          var w = try fs.AtomicFile.Create(path)          // the safe abandonment class (05 §5.16)
          try w.WriteAll(data)
          let shield = task.Shield()
          try w.Finish()
          true
      })
      return saved ?? false
  }
  ```

- Pending kernel I/O with a borrowed buffer (io_uring, IOCP) is cancelled and
  **drained** before the operation returns. The task's stack frame, and so the
  buffer, stays alive until the kernel has released it. Stackful tasks make
  this simple: the frame cannot disappear while the call is blocked in it.
  Rust's drop-cancellation, by contrast, cannot guarantee this ("the kernel must
  own the buffer").

## 7.6 Data-race freedom

Two rules give data-race freedom without `Send` and `Sync`:
1. **Borrows are exclusive or shared.** A child task holding a `change` borrow
   excludes every other access to that place for the scope's duration. Shared
   `look` borrows across tasks are read-only.
2. **`local` types never cross a task boundary.** A type is `local` if it
   contains a non-atomic shared-mutable component: `Shared[T]`, `Cell[T]`,
   `RefCell[T]`, raw pointers, or another `local` type. The property is never
   computed from function bodies. **Exported types declare it** (`@local`), and
   the compiler checks the declaration against the fields; for private types it
   is computed from field types, as Rust computes auto traits. The declaration
   is recorded in `.zki` ([09-modules-build](09-modules-build.md) §9.4). The
   bounds `T: Shareable` (not `local`) and `T: Owned` (not a view kind) name
   the requirements: `spawn` arguments and captures, the function given to
   `task.Blocking` or `task.WithStack`, and channel payloads need `Shareable`;
   `Mutex[T]` needs `T: Owned + Shareable`. `@shareable` asserts shareability
   for an `unsafe` wrapper, and the assertion carries a reason.

**Generic types (D-132).** An instance is `local` if the type's own fields
make it so, or if any type argument is `local`. `@shareable("reason")`
overrides only the first part. `List` declares `@shareable` for its raw buffer
pointer, so `List[int]` is `Shareable`, while `List[Cell[int]]` is `local`
because its argument `Cell[int]` is. (Request R-T1 puts this rule in
[design/03](design/03-resolve-interfaces.md) §4.4.)

| Type | Crosses into a task? | Bound |
| --- | --- | --- |
| `Task[T, E]`, `Scope` | no (`@local`: views of the scope state) | `T: Shareable`, `E: Owned + Shareable` |
| `Sender[T]`, `Receiver[T]` | yes | `T: Owned + Shareable` |
| `Mutex[T]`, `RwLock[T]`, `AtomicShared[T]` | yes | `T: Owned + Shareable` |
| `Atomic[T]` | yes | an atomic scalar |
| `Shared[T]`, `Cell[T]`, `RefCell[T]`, `ScratchFrame`, `ShieldGuard` | no | — |
| `List[T]`, `Map[K, V]`, `?T`, tuples | iff every argument does | — |

`T` of a task is `Shareable` because the child produces the value on its task
and the parent consumes it on another.

```zaken
// corpus: reject ZK0132
// The blocking pool runs f on another OS thread: a lambda that captures a local Cell cannot go there (D-133)
func BumpInPool(c: Cell[int]) fails task.Cancelled {
    try task.Blocking(() => c.Set(c.Get() + 1))
}
```

One property suffices where Rust has two because Zaken never shares a
reference to a non-thread-safe type across tasks. A look borrow across tasks
requires the type to be non-`local`, which is the job `Sync` does in Rust.
Moving a value into a task requires the same, which is the job `Send` does.
The loss: a `Cell[int]` moved wholesale into another task is rejected, though it
would be safe. The workaround is to move the `int`.

Synchronization types in Std are `Mutex[T]` and `RwLock[T]` (guards are
views), `Atomic[T]` (an atomic scalar), `AtomicShared[T]` (atomically counted
shared ownership), channels with `Select` (their normative table is
[design/10-runtime](design/10-runtime.md) §7.5), and `WaitGroup`. All of them
are task-aware: they park the task, not the OS thread.

## 7.7 The runtime

The runtime is ordinary Std code, written in Zaken over three compiler
intrinsics (stack start, stack switch and the thread slot) and the stack-probe
contract C5, which is a code-generation rule with a target constant, not an
intrinsic.

| Component | Design |
| --- | --- |
| Scheduler | M:N, one worker per core, work-stealing deques; a task runs on one worker at a time and may migrate only at blocking points. Workers beyond the first, the monitor and the blocking pool start at the first `spawn`, so a program without concurrency runs on one OS thread (D-142) |
| Stacks | Each task reserves address space in one range: a 64 KiB guard, a 1 MiB stack and a 1 MiB scratch region, committed on demand (targets; `SpawnOptions` changes them per spawn, D-140). Stacks never move, because views point into them. Finished stacks are pooled; long-idle stacks are returned to the OS. |
| Task scratch | `task.Scratch()` opens a frame of the task's scratch region: bump allocation, reset when the frame drops. Containers over it are views of the frame and cannot outlive it (D-141). It replaces `alloca` and VLAs |
| I/O | A poller per worker: epoll on Linux, kqueue on macOS, IOCP on Windows. An io_uring backend follows. Std's blocking I/O APIs park the task. |
| Timers | A hierarchical timer wheel per worker |
| FFI | A foreign call runs inline on the task's stack. The 1 MiB reserve matches the Windows default thread stack. While inside a foreign call the worker is marked "in FFI". A monitor thread lends the scheduler a fresh worker if the call blocks longer than about 20 µs, as Go's sysmon does. `task.Blocking(f)` moves known-long calls to a blocking pool with 8 MiB OS stacks, and foreign code that needs a deep stack goes there too |
| Thread-local state | Zaken has task-local storage, not thread-local storage. `errno` and `GetLastError` are captured inside the `extern` call before any switch ([04-memory](04-memory.md) §4.10). `task.PinToThread()` keeps a task on one OS thread for C libraries with thread affinity, as Go's `LockOSThread` does. A task called back from C stays on its thread while C frames are on its stack |
| Entry | `Main` runs as the first task of a runtime that Std starts on the process's main thread |
| Panic | Aborts the process: scheduling stops, no cleanup runs in any task, the `OnPanic` hook runs once, and the exit code is 101 ([05-errors](05-errors.md) §5.15) |

## 7.8 Costs, and the objections to stackful tasks

The C++ committee's paper P1364 ("fibers under the magnifying glass")
concludes "DO NOT USE FIBERS!". Its objections apply to a language without a
GC, so each needs an answer. The full cost model, with every number labelled,
is [design/10-runtime](design/10-runtime.md) §7.15.

| Objection | Answer in Zaken |
| --- | --- |
| Stacks cannot grow by copying without a precise GC | They don't need to. Each task reserves address space and commits on demand; a 64-bit address space makes 2 MiB × 100,000 tasks (≈ 206 GiB of the 128 TiB user space) affordable. On Linux each task costs two kernel mappings, so 100,000 tasks need `vm.max_map_count` ≥ 262,144 |
| Memory per task: at least 8 KiB virtual and 4 KiB committed, against tens of bytes for a stackless frame | Accepted. **The target is 100,000 concurrent tasks on a 16 GB machine**, about 0.5–1 GB of committed stacks (E). A million-connection server is not a target; it would need a stackless design. |
| FFI on small stacks; Go pays a stack switch per cgo call (≈ 160 ns in a 2018 measurement; recalled, and modern cgo is several times cheaper) | The reservation is 1 MiB, the Windows default thread stack, so foreign calls run inline with no switch. The cost is two stores to mark the worker "in FFI". Deeper foreign code goes through `task.Blocking` |
| Thread-local storage corrupted by migration | Tasks migrate only at Std blocking points, never during a foreign call or with C frames on the stack. `errno` is captured inside the call. `PinToThread` covers thread-affine libraries. |
| Blocking calls stall the scheduler | Worker compensation, as Go does, plus `task.Blocking` |
| Guard pages on Windows for non-thread stacks | **Not assumed; verified in the runtime prototype.** Windows fibers do this today, so it is feasible. |
| WebAssembly and MMU-less microcontrollers lack stack switching or guard pages | Those targets run Zaken without the task runtime (§7.10). |
| Every program pays for a scheduler | A program that never spawns runs on one OS thread, starts `Main` within 1 ms and carries the runtime's code, at most 200 KiB in a release binary (targets, E and U). `--runtime single` and `--runtime none` remove the rest (D-142) |

What Zaken gives up compared with the stackless alternative:
- **Tens-of-bytes tasks.** Very high fan-out costs more memory.
- **A zero-runtime async story for embedded targets.** They get blocking code only.
- **Compiler-visible suspension points.** No static check can reject "lock held
  across a suspension". Zaken's mutexes park the task, which avoids the
  deadlock that check prevents in Rust, but a long critical section can still
  hurt latency.

The runtime-checked alternatives that the view model falls back on (D-Q1:
`RefCell`, `Pool` handles, indices, `Mutex`, `AtomicShared`) are priced in
the same cost model: each costs from one compare to one atomic operation per
access.

## 7.9 Why not the research report's recommendation

[research/05-ext-errors-async.md](research/05-ext-errors-async.md) §2.3
recommended model C: Buk's inferred Direct/Suspending classes, simplified, with
stackless frames and explicit `await`. The proposal declines it for three
reasons:

1. **It is boundary inference.** The execution class is inferred from bodies
   and changes callers' lowering. That is Buk's root cause in a new place
   ([01-buk-assessment](01-buk-assessment.md) §1.4, [02-philosophy](02-philosophy.md) P3).
   Making it declared instead would be function colouring, which the brief
   rules out.
2. **It leaks into the memory model.**
   - Stackless frames need an immovable-frame rule before borrows across
     `await` are sound (research/04 H5).
   - Buk's execution rules already leaked into ownership: every suspension is a
     cancellation exit (EI-CANCEL-MUSTDROP, SEM170, SEM349).
   - Buk verified that `await` leaked into synchronous generic code (SEM230,
     September analysis §2.7).

   Stackful tasks need none of these rules.
3. **It is the most expensive option for the compiler.** It needs a coroutine
   transform, frame layout, and generic code that is suspending or not
   depending on instantiation. Buk's own plan for it was eight sprints.

The report's two strongest arguments against stackful tasks get these
answers. **The mandatory runtime:** it starts lazily and costs a program
without concurrency one thread and one reservation (§7.8). **Foreign calls on
reserved stacks:** the reserve is now 1 MiB, the top of the report's realistic
64 KiB–1 MiB range, and the M1 prototype measures the stack depth real C
libraries need (§7.11).

The stackless model's real advantages are memory per task and embedded
async. They are recorded in §7.8 as quantities Zaken gives up. They are not
principles Zaken violates.

## 7.10 Embedded, freestanding and later optimizations

- **Freestanding mode** (`zaken build --runtime none`) has no scheduler.
  `scope` and `spawn` are unavailable, and the compiler says so. Blocking I/O
  calls the platform directly. There is no task scratch; code uses `mem.Bump`
  over a stack buffer. This is the model for microcontrollers, kernels and
  WebAssembly until the WebAssembly stack-switching proposal ships in the
  engines Zaken targets (its status is recalled, not verified; it is
  re-checked when a WebAssembly target is planned).
- **A single-threaded runtime** (`--runtime single`: one worker, no stealing)
  suits small devices with an MMU.
- **Later: stackless lowering as an optimization.** The language has no colour,
  so the compiler may lower a task to a state machine when it can prove the
  task's call graph is finite and free of foreign calls. The source does not
  change. Nothing in 1.0 depends on this.

## 7.11 The experiment that validates the choice

The runtime prototype is part of [16-roadmap](16-roadmap.md) Phase 1. It
measures:
- committed memory per idle task;
- context-switch latency;
- the cost of a foreign call;
- the stack depth that sqlite3, zlib and libcurl use when called on a default
  task stack, and an overflow inside a foreign call;
- the kernel mappings per task on Linux;
- a 100,000-task accept-and-echo loop on Windows and Linux;
- guard-page handling on Windows.

**Abandonment criteria**, written down in advance:
- If idle tasks commit more than 16 KiB each, or a switch costs more than 1 µs,
  or Windows guard pages cannot be made reliable (including an overflow inside
  a foreign call), the semantics stay (no colour, structured collect-all
  scopes, typed cancellation). The runtime then becomes an
  OS-thread-per-task runtime with identical semantics (D-Q4).
- A C library that needs more stack than the default is not an abandonment: the
  default reserve is raised, or that library is routed through `task.Blocking`.
- Programs do not change either way. That is the point of committing to the
  semantics first.

**The degraded contract** if the fallback is taken
([design/10-runtime](design/10-runtime.md) §7.15): about 20–40 KiB per idle
task, 10–20 µs per spawn, an OS context switch per park, and 10,000 tasks
instead of 100,000 (all E). Programs stay correct; they should use fewer,
larger tasks: fan out by chunks rather than per item, batch channel messages,
and keep one task per connection only below about 10,000 connections.

**Report 05's experiments.**
- **4.7 (reproducibility) is adopted.** Given the children's outcomes, the
  scope's error is chosen in spawn order, whatever the interleaving; `WaitAll`'s completion order
  is fixed once the scheduler seed is fixed. DEL-RT-M3-2 runs 1,000 seeds and
  checks both.
- **4.6 (an `await` versus stackful usability study) is rejected.** It needs a
  prototype of model C, which Zaken does not build. Agent usability of Zaken's
  own concurrency is measured by the concurrency tasks of the agent benchmark
  ([13-agent-tooling](13-agent-tooling.md)).
