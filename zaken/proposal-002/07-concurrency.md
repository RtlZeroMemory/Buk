# 7. Async and concurrency

**Decision.** Zaken commits to two things.
- **Semantics: colourless, structured concurrency.** There is no `async` and no
  `await`. Any function may block. Concurrent work exists only inside a
  `scope`, which outlives all of its tasks.
- **First runtime: stackful lightweight tasks** on an M:N work-stealing
  scheduler in Std, with an I/O poller underneath.

Cancellation is a typed, level-triggered failure. One type property,
`local` (declared on exported types, computed for private ones), replaces Rust's `Send` and `Sync` and Buk's six crossing facts.

The source language has no colour, so a later compiler can lower provably
bounded tasks to stackless state machines without changing any program
(§7.10).

Status: Zaken proposal. Research basis:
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
| **Zaken** | **stackful, reserved stacks** | **none** | **`scope` only** | **typed, level-triggered** | **borrows + `local`** | **≥ 4 KiB committed + reserve** |

Two lessons decide the semantics. Go shows that "no colour" is what makes
concurrency easy to use. Trio, Kotlin and Java's JEP 505 show that structure
(no task outlives its scope) is what makes it correct. Zaken takes both. The
borrow checker adds what Go lacks: no data races.

## 7.2 The model

```zaken
// Zaken proposal
let (user, posts) = try scope {
    let u = spawn FetchUser(id)          // a child task; FetchUser runs concurrently
    let p = spawn FetchPosts(id)
    (try u.Wait(), try p.Wait())         // the scope block's value
}
```

- **`scope { … }`** is an expression that waits for all of its children before
  producing its value. If the body or any child fails, the scope cancels the
  remaining children, waits for them, and fails with the first failure.
- **`spawn Call(args)`** evaluates the arguments in the parent, starts `Call` in
  a new task and returns a `Task[T, E]` handle. `spawn () => { … }` starts a
  block. `spawn` is legal only lexically inside a `scope`.
- **`task.Wait()`** blocks until the child finishes and returns its value, or
  fails with its error (the set includes `Cancelled` cases).
- A `spawn` statement whose task value is unused is allowed (no `_ =`, R7): the
  scope owns the task and joins it.
- **`Task[T, E]` is a view of its scope.** It cannot escape the scope.
- **Borrowing.** A child spawned lexically inside a scope may borrow, with
  `look` or `change` access, only places whose owner is declared outside the
  `scope` expression; everything else must be moved in. The join happens before
  the block's own drops on every exit, so no borrowed owner can die first. The
  borrow checker treats the scope as one region: a `change` borrow given to one
  child excludes all other access until the scope ends.
- A `spawn` inside a lambda refers to the scope that encloses that lambda.
- **Scope handles.** `scope s { Serve(s, listener) }` names the scope; its type
  is `Scope`. A function that receives `s: Scope` can call `s.Spawn(f)`, but `f`
  must be a `take` lambda (it owns its captures) that fails with `Never`: the
  child handles its own errors.
  The helper cannot prove that a local of its own outlives the scope. Rust's
  scoped threads make this precise with two lifetime parameters, and Zaken has
  no lifetime parameters. This is the one place where Zaken is less convenient
  than Go, where any function can `go` a closure over its locals. The trade
  keeps the language free of lifetimes.

Two Buk mechanisms are replaced:
- **Detached tasks.** There are none. A server's long-lived background work runs
  in a scope created by `Main`.
- **Supervision** (restart on failure) is a Std library over `scope` and
  `attempt`. It is not a language feature.

## 7.3 The eight patterns

```zaken
// Zaken proposal

// 1. Fan-out / fan-in
func FetchAll(urls: []Url, in alloc): List[Page] fails net.HttpError {
    return try scope {
        var tasks = List[Task[Page, net.HttpError]].New()
        for u in urls { tasks.Push(spawn http.Get(u)) }
        var pages = List[Page].New()
        for t in tasks { pages.Push(try t.Wait()) }
        pages
    }
}

// 2. Timeout: a deadline cancel scope on the current task, no child task (D-76); none means "timed out"
let page: ?Page = try task.Within(2.Seconds(), () => http.Get(u))   // fails with Get's errors

// 3. Cancellation of a sibling
try scope s {
    let crawler = spawn Crawl(site)
    try WaitForStopSignal()
    crawler.Cancel()                  // level-triggered: Crawl's next blocking call fails with .Cancelled
}                                     // cancelling our own child does not fail the scope; crawler.Wait() would fail with Cancelled

// 4. Server accept loop
func Serve(listener: net.Listener, in alloc) fails io.IoError {
    try scope s {
        for {
            let conn = try listener.Accept()
            s.Spawn(() => Handle(take conn) catch {
                .Cancelled => {}
                e => log.Warn($"connection: {e}")
            })
        }
    }
}

// 5. CPU-parallel map over a slice (children borrow `chunks` from the parent)
let sums = try scope {
    var parts = List[Task[u64, Never]].New()
    for c in data.Chunks(64 * 1024) { parts.Push(spawn Checksum(c)) }
    try parts.Map((t) => try t.Wait()).ToList()
}

// 6. Shared state with a mutex (task-aware: a blocked Lock parks the task, not the thread)
let counter = Mutex[u64].New(0)
try scope {
    for _ in 0..8 { spawn () => { var g = try counter.Lock(); g.value += 1 } }
}

// 7. Channel pipeline (Send moves ownership; channels are bounded)
let (tx, rx) = Channel[Line].Bounded(64)
try scope {
    spawn () => { try for line in file.Lines() { try tx.Send(take line) }; tx.Close() }
    for line in rx { io.Print($"{line}\n") }
}

// 8. Blocking FFI call
let digest = try task.Blocking(() => unsafe "valid buffer" { sodium_hash(buf.Ptr(), buf.Len()) })
// Runs on the blocking pool; the task parks. Short FFI calls run inline on the task's stack.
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

## 7.4 Errors across task boundaries

- A scope's error set is the union of its body's set and its children's sets.
  The compiler computes it from the `spawn` sites in the block. This is local
  to the block, not a boundary inference.
- The first failure wins. The others are cancelled and drained, as in Kotlin,
  JEP 505 and Go's errgroup. Later failures are counted in the error-return
  trace ("+2 failures after the first") and not kept as values.
- To collect every outcome, wait with `attempt t.Wait()`. That turns each
  child's result into data.
- Explicitly cancelling a child of your own scope (`crawler.Cancel()`) does not
  fail the scope. That child's `Wait` fails with `Cancelled`.
- A child that panics aborts the process ([05-errors](05-errors.md) §5.2).

## 7.5 Cancellation

- `t.Cancel()` and scope failure set a sticky cancelled flag on the task and its
  descendants.
- Every blocking Std operation checks the flag on entry and while parked. If it
  is set, the operation fails with its error type's `Cancelled` case.
- The flag is **level-triggered**: it stays set, so a swallowed cancellation
  fails again at the next blocking call (Trio's design).
- The failure travels the ordinary error path, so destructors and `defer`
  blocks run, and the task ends. A `defer` expression must have an empty error
  set (`fails Never`). Drops and defers run in one reverse order with
  cancellation masked, as inside `task.Shield`.
- CPU-bound loops call `task.Check()`.
- `task.Shield(() => …)` defers cancellation until the block ends. It is for
  critical sections such as flushing a journal.
- `task.Within(d, () => …)` is a deadline cancel scope on the **current** task:
  it spawns no child. When the deadline passes, the current task's blocking
  calls inside the block fail with `Cancelled`, and `Within` returns `none`
  (D-76).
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
   the requirements: `spawn` arguments and captures and `Channel.Send` need
   `Shareable`; `Mutex[T]` needs `T: Owned + Shareable`. `@shareable` asserts
   shareability for an `unsafe` wrapper, and the assertion carries a reason.

One property suffices where Rust has two because Zaken never shares a
reference to a non-thread-safe type across tasks. A look borrow across tasks
requires the type to be non-`local`, which is the job `Sync` does in Rust.
Moving a value into a task requires the same, which is the job `Send` does.
The loss: a `Cell[int]` moved wholesale into another task is rejected, though it
would be safe. The workaround is to move the `int`.

Synchronization types in Std are `Mutex[T]` and `RwLock[T]` (guards are
views), `Atomic[T]` (an atomic scalar), `AtomicShared[T]` (atomically counted
shared ownership), channels and `WaitGroup`. All of them are task-aware: they
park the task, not the OS thread.

## 7.7 The runtime

The runtime is ordinary Std code, written in Zaken over a few compiler
intrinsics: stack switch, stack-probe metadata and a thread-local scheduler
pointer.

| Component | Design |
| --- | --- |
| Scheduler | M:N, one worker per core, work-stealing deques; a task runs on one worker at a time and may migrate only at blocking points |
| Stacks | Each task reserves address space (default 256 KiB, configurable per `spawn`) with a guard page. It commits one page at the start and more on demand. Stacks never move. Finished stacks are pooled; long-idle stacks are returned to the OS. |
| I/O | A poller per worker: epoll on Linux, kqueue on macOS, IOCP on Windows. An io_uring backend follows. Std's blocking I/O APIs park the task. |
| Timers | A hierarchical timer wheel per worker |
| FFI | A foreign call runs inline on the task's stack, which the large reservation makes safe. While inside a foreign call the worker is marked "in FFI". A monitor thread lends the scheduler a fresh worker if the call blocks longer than about 20 µs, as Go's sysmon does. `task.Blocking(f)` moves known-long calls to a blocking pool. |
| Thread-local state | Zaken has task-local storage, not thread-local storage. `errno` and `GetLastError` are captured inside the `extern` call before any switch ([04-memory](04-memory.md) §4.10). `task.PinToThread()` keeps a task on one OS thread for C libraries with thread affinity, as Go's `LockOSThread` does. |
| Entry | `Main` runs as the first task of a runtime that Std starts, with one worker per core unless configured otherwise |

## 7.8 Costs, and the objections to stackful tasks

The C++ committee's paper P1364 ("fibers under the magnifying glass")
concludes "DO NOT USE FIBERS!". Its objections apply to a language without a
GC, so each needs an answer:

| Objection | Answer in Zaken |
| --- | --- |
| Stacks cannot grow by copying without a precise GC | They don't need to. Each task reserves address space and commits on demand; a 64-bit address space makes 256 KiB × 100,000 tasks (≈25 GB virtual) affordable. |
| Memory per task: at least 8 KiB virtual and 4 KiB committed, against tens of bytes for a stackless frame | Accepted. **The target is 100,000 concurrent tasks on a 16 GB machine**, about 0.5–1 GB of committed stacks. A million-connection server is not a target; it would need a stackless design. |
| FFI on small stacks; Go pays ≈160 ns per cgo call to switch stacks | The reservation is large, so foreign calls run inline with no switch. The cost is one store to mark the worker "in FFI". |
| Thread-local storage corrupted by migration | Tasks migrate only at Std blocking points, never during a foreign call. `errno` is captured inside the call. `PinToThread` covers thread-affine libraries. |
| Blocking calls stall the scheduler | Worker compensation, as Go does, plus `task.Blocking` |
| Guard pages on Windows for non-thread stacks | **Not assumed; verified in the runtime prototype.** Windows fibers do this today, so it is feasible. |
| WebAssembly and MMU-less microcontrollers lack stack switching or guard pages | Those targets run Zaken without the task runtime (§7.9). |

What Zaken gives up compared with the stackless alternative:
- **Tens-of-bytes tasks.** Very high fan-out costs more memory.
- **A zero-runtime async story for embedded targets.** They get blocking code only.
- **Compiler-visible suspension points.** No static check can reject "lock held
  across a suspension". Zaken's mutexes park the task, which avoids the
  deadlock that check prevents in Rust, but a long critical section can still
  hurt latency.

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

The stackless model's real advantages are memory per task and embedded
async. They are recorded in §7.8 as quantities Zaken gives up. They are not
principles Zaken violates.

## 7.10 Embedded, freestanding and later optimizations

- **Freestanding mode** (`zaken build --runtime none`) has no scheduler.
  `scope` and `spawn` are unavailable, and the compiler says so. Blocking I/O
  calls the platform directly. This is the model for microcontrollers, kernels
  and WebAssembly until WebAssembly stack switching is available.
- **A single-threaded runtime** (one worker, no stealing) suits small devices
  with an MMU.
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
- a 100,000-task accept-and-echo loop on Windows and Linux;
- guard-page handling on Windows.

**Abandonment criteria**, written down in advance:
- If idle tasks commit more than 16 KiB each, or a switch costs more than 1 µs,
  or Windows guard pages cannot be made reliable, the semantics stay (no colour,
  structured scopes, typed cancellation). The runtime then becomes an
  OS-thread-per-task runtime with identical semantics (D-Q4).
- Programs do not change either way. That is the point of committing to the
  semantics first.
