# 5. Error handling

**Decision.** An error is an ordinary typed value that travels on a separate
control edge declared in the signature (`fails E`). Zaken has four rules:
- **Every propagation is marked.** `try` appears on every call that can pass a
  failure on.
- **Every handling site is exhaustive.** `catch` must cover the error set.
- **Bugs are not errors.** `panic` aborts the process and runs no cleanup.
- **Cancellation is an error.** It is the typed failure `Cancelled`, and it
  cannot be swallowed by accident.

This is the Midori error model (Joe Duffy, *The Error Model*, 2016) with three
additions:
- typed failure sets, from Swift 6 typed throws and Buk;
- error-return traces, from Zig;
- Buk's separation of infallible cleanup from fallible finalization.

Status: Zaken proposal. Research basis: [research/05-ext-errors-async.md](research/05-ext-errors-async.md) §1.
This chapter departs from that report in several places; §5.17 lists them.
The analyses that enforce these rules are specified in
[design/07-analyses](design/07-analyses.md), which wins where this chapter is
shorter (D-101).

## 5.1 Why this model

| System | Error lives in | Propagation | Precision | Bugs vs failures | What goes wrong |
| --- | --- | --- | --- | --- | --- |
| Rust | `Result<T, E>` data | postfix `?` | exact enum, or erased `anyhow` | `panic!` vs `Result` | Wrapper enums plus `From` impls per layer; `Ok(...)` wrapping; erased errors lose types |
| Zig | error union `E!T` | prefix `try` | inferred global sets of small integers, **no payloads** | safety panics vs errors | Context must travel out of band |
| Go | `error` interface value | by hand: `if err != nil { return err }` | dynamic only | `panic`/`recover` | Easy to ignore; the Go team stopped pursuing new error syntax in June 2025 after three proposals failed |
| Swift 6 | thrown control edge | prefix `try` | `throws(E)` typed, or `any Error` | traps vs throws | `any Error` allocates |
| C# / Java | exceptions | none | weak | mixed together | Invisible control flow; Duffy's critique |
| Midori | `throws` control edge | mandatory `try` | untyped at first, typed later | abandonment for bugs, about 10:1 over recoverable errors | — (the model Zaken follows) |
| Buk | `fails E` edge | prefix `try` | failure sets `A \| B` | Panic (with cleanup) vs Trap | Five disposition proofs on failure edges; borrowed failure payloads; bare private `fails` inference |

Every recent clean-slate design (Midori, Swift 6, Zig, Hare, Buk) marks every
propagation site with a keyword. Go marks it by hand, with a `return err` that
the compiler does not require, and C# and Java do not mark it at all; those
are the communities that still argue about it. Every serious design separates
bugs from expected failures. Zaken takes both lessons and adds typed payloads
without wrapper boilerplate.

## 5.2 The model

### Three ways out of a function

| Exit | Meaning | What runs | Who can stop it |
| --- | --- | --- | --- |
| `return` | Success | Drops of local values | — |
| `fail e` / a propagated `try` | An expected, typed failure listed in the signature | Drops of local values, `defer` blocks | `catch`, `attempt` in the caller |
| `panic` | A bug: bounds, overflow, `assert`, unwrapping `none`, unreachable code | **Nothing.** The process prints the message and stack trace, runs the one `OnPanic` hook, then exits with code 101 (§5.15). | Nothing |

There is no fourth mechanism. Cancellation is a failure (§5.8). Out-of-memory
on the default heap is a panic-class abort (§5.7). Drops, `defer` blocks and
must-finish obligations therefore run on **every non-panic exit**: return,
failure, cancellation, `break`, `continue` and scope end.

**Why panic runs nothing.** Running cleanup on panic needs stack unwinding. In
practice that means unwind tables, landing pads at every call and "panic during
unwind" rules: compiler and binary cost that serves only buggy programs. Midori
"abandoned" the failing process and found that approach the most successful
part of its error model. The operating system reclaims memory, handles,
sockets and OS file locks. What is lost is user-level state whose existence is
a file (sentinel lock files, temporary files, partial outputs) and unflushed
buffers; §5.15 states exactly what a panic guarantees and how Std keeps that
loss harmless. Std offers one process-wide `OnPanic` hook for flushing logs;
it is not unwinding. In-process recovery from bugs (Go's `recover`,
Erlang-style supervision of tasks) is not available. Isolation is by process:
Std's `os.Supervisor` restarts child processes (D-Q7 in
[17-open-questions](17-open-questions.md)). This inverts research report 05
§1.2, which proposed that a panic run infallible cleanup (§5.17, D-136).

### Syntax and rules

```zaken
// corpus: accept
export enum ParseError {
    UnexpectedEnd
    BadToken(line: int, text: String)
}

export enum ConfigError {
    MissingKey(key: String)
    Invalid(key: String, cause: ParseError)        // context plus cause, stored inline
}

export func LoadConfig(path: str, in alloc): Config fails ConfigError | io.IoError {
    let text = try fs.ReadText(path)                               // R2: propagate unchanged
    let port = ParsePort(text) catch e => fail .Invalid(key: "port", cause: e)  // R4: add context
    let name = Lookup(text, "name") ?? fail .MissingKey(key: "name")
    return Config{port: port, name: String.From(name)}
}
```

**R1. Signatures declare the set.** `fails E` names every failure a function
can produce:
- `E` is an error type, a set `A | B | C` of error types, or `Never` (the
  default when `fails` is absent).
- Sets are flattened, deduplicated and unordered.
- A type alias can name a set: `type DbFailure = io.IoError | SqlError`.
- `fails E` admits only owned types (`E: Owned`); an error never holds a view.
- **Nothing is inferred.** Buk inferred the sets of private functions with a
  bare `fails`, which is the boundary-inference pattern Zaken removes
  ([02-philosophy](02-philosophy.md) P3). An agent or reviewer reads the set
  from the signature. Report 05 recommended keeping the private inference;
  this is a departure (§5.17).

**R2. `try` propagates unchanged.** `try call` passes a failure from `call` to
the caller. Each member of the callee's set must be a member of the caller's
set. There is no implicit conversion: no `From`, no `Into` and no chains. A
missing `try` is an error with a machine-applicable fix (§5.9). Report 05
recommended one-step `From` conversion; this is a departure (§5.17).

**R3. `catch` handles and must be exhaustive.** `call catch { arms }` matches
the failure value:
- An arm may match a case (`.MissingKey(k)`), a member type (`e: io.IoError`)
  or anything (`e`).
- Arms produce a value of the call's type, or leave the block with `return`,
  `fail`, `break` or `continue`.
- **Partial catch narrows.** Members not matched keep propagating, so the
  expression still needs `try`: `try (Load(p) catch { .MissingKey(_) =>
  Config.Default() })`.
- `call catch e => expr` is the one-arm form.
- A wildcard or member-type arm that can receive a `Cancelled` case must not
  swallow it (§5.8).

**R4. Context is a constructor.** Wrapping an error with context is `catch e =>
fail .Variant(…, cause: e)`. The inner error is moved into the new value inline,
with no allocation. A recursive error type holds its cause in a `Box`, like any
recursive type. Report 05 proposed a separate `try … wrap .Variant(…)` form;
Zaken keeps one mechanism, `catch` (§5.17). Wrapping a value that may be a
cancellation is the one wrap the compiler checks (§5.8).

**R5. `attempt` makes data.** `attempt call` turns the outcome into
`Result[T, E]`, which can be stored, sent or collected. `try result` turns it
back into control. A cancellation turned into data must still be handled
(§5.8).

**R6. `fail value` raises.** `cond ?? fail e` and `opt.OrFail(e)` turn absence
into failure explicitly. `none` is never silently a failure.

**R7. Discards are explicit.** A call result that is not `void` must be used or
discarded with `_ = call`. Zaken has no warnings, so this is the only way an
ignored value is visible.

## 5.3 Multiple error types without boilerplate

Rust programs grow an error enum per layer, with a `From` impl per variant, or
they erase types with `anyhow`. Zaken sets compose structurally, so the common
case needs no new type:

```zaken
// corpus: accept
func Sync(src: str, dst: Url, in alloc): Report fails io.IoError | net.HttpError | ParseError {
    let data = try fs.ReadAll(src)
    let doc = try ParseManifest(data)
    try http.Put(dst, doc.Bytes())
    return Report.Ok()
}

func SyncOrOffline(src: str, dst: Url, in alloc): Report fails io.IoError | net.HttpError | ParseError {
    return Sync(src, dst) catch {
        net.HttpError.Cancelled => fail net.HttpError.Cancelled   // a cancellation is re-raised, not reported offline
        e: net.HttpError => Report.Offline(e)                      // handled
        e => fail e                                                // re-raise the rest explicitly
    }
}
```

```rust
// Rust, for comparison
#[derive(Debug, thiserror::Error)]
enum SyncError {
    #[error(transparent)] Io(#[from] std::io::Error),
    #[error(transparent)] Http(#[from] reqwest::Error),
    #[error(transparent)] Parse(#[from] ParseError),
}
fn sync(src: &Path, dst: &Url) -> Result<Report, SyncError> {
    let data = std::fs::read(src)?;
    let doc = parse_manifest(&data)?;
    put(dst, doc.bytes())?;
    Ok(Report::ok())
}
```

```zig
// Zig, for comparison: concise, but the error carries no payload
fn sync(src: []const u8, dst: Url) !Report {
    const data = try readAll(src);
    const doc = try parseManifest(data);
    try put(dst, doc.bytes());
    return Report.ok();
}
```

An application that wants one named error type still defines one enum and
converts at its boundary. The language does not force that layer.

## 5.4 Recovering from one case

```zaken
// corpus: accept
// The guard cannot be true for a cancellation, but the compiler does not read guards, so the
// Cancelled case is named first (ZK0419)
func LoadOrDefault(path: str, in alloc): Config fails ConfigError | io.IoError {
    return LoadConfig(path) catch {
        .Cancelled => fail .Cancelled
        e: io.IoError if e.Kind() == .NotFound => Config.Default()
        e => fail e
    }
}
```

## 5.5 Higher-order functions

Failure is a type parameter, `Never` when nothing can fail:

```zaken
// corpus: accept
export func MapEach[T, U, E](items: T[], f: (T) => U fails E, in alloc): List[U] fails E {
    var out = List[U].WithCapacity(items.Len())
    for x in items { out.Push(try f(x)) }
    return out
}

func Measure(names: str[], lines: str[], in alloc): (List[int], List[int]) fails ParseError {
    let lengths = MapEach(names, (s) => s.Len())                // E = Never: no try needed
    let numbers = try MapEach(lines, (s) => try ParseInt(s))    // E = ParseError
    return (lengths, numbers)
}
```

A lambda's error set is inferred from its body. This is not a boundary
inference: the lambda is part of the enclosing body. A generic body is checked
once as possibly failing with `E`. Monomorphisation with `E = Never` removes the
failure edge entirely. This is the generic form of Swift's SE-0413 `throws(E)`,
and it replaces `rethrows`.

## 5.6 Iterators

`Next` returns `none` at the end. A fallible iterator declares its error type;
the `Iterator` interface has `type Error = Never` by default. The loop marks the
propagation:

```zaken
// corpus: accept
func SumLines(change file: fs.File, in alloc): int fails io.IoError | ParseError {
    var total = 0
    try for line in file.Lines() {        // `try` covers Next's io.IoError
        total += try ParseInt(line)        // the body marks its own propagation
    }
    return total
}
```

Adapters compose failure sets: `lines.Map(Parse)` fails with `io.IoError |
ParseError`.

## 5.7 Allocation failure

The policy belongs to the allocator, as in Sutter's P0709 §4.3. P0709 notes
that LEWG voted 20-11-0-0-0 for `bad_alloc` to terminate by default, and
Midori found recoverable allocation "rarely used".
- **The allocator's `Failure` type decides (D-211).** Every allocating API is
  declared once, `fails A.Failure`, with `A` the container's or the `in` slot's
  allocator type. There are no `Try…` twins.
- **Abort class.** `Heap`, `GeneralPurpose` and arenas over them have
  `Failure = Never`: exhaustion aborts inside the allocator
  (`PanicKind.OutOfMemory`), the substituted set is empty, and callers write no
  `try`. An untyped `in alloc` is always of this class (D-210), so most programs
  never write `try` for allocation. bsum's `fails ConsoleError | AllocError`
  becomes `fails ConsoleError`. A `spawn` that cannot reserve its task stack
  also aborts ([design/10-runtime](design/10-runtime.md) §7.3).
- **Reporting class.** Code that must survive exhaustion (servers with budgets,
  embedded) chooses an allocator whose `Failure` is `mem.OutOfMemory` (a struct
  with `requested` and `align`): `FixedBuffer`, `FallibleHeap` or `Failing`. The
  same APIs then report it, and the signature that propagates it names
  `A.Failure`. Fallibility is visible exactly where the program chose it
  ([design/16-memory-control](design/16-memory-control.md) §3.2).

## 5.8 Cancellation is a failure

Tasks are stackful ([07-concurrency](07-concurrency.md)), and a panic runs no
cleanup. A failure is therefore the **only** early exit that runs destructors,
so cancellation must use it.

**The rules:**
- Every blocking Std operation can fail with cancellation. Each blocking
  error type has a `Cancelled` case: `io.IoError.Cancelled`,
  `SendError.Cancelled`, `LockError.Cancelled`, `task.Cancelled`, and so on.
  Signatures therefore do not grow an extra member: `fails io.IoError` already
  covers it.
- Every Std error type conforms to the `Error` interface, which has
  `IsCancelled()`.
- Cancellation is **level-triggered**: once a task is cancelled, every later
  blocking call fails again. A task that swallows a cancellation therefore
  stops at its next checkpoint, unless it never reaches one.
- **The compiler rejects swallowing (ZK0419).** A wildcard or member-type
  `catch` arm (`e =>`, `e: io.IoError =>`) that can receive a `Cancelled` case
  must name the case in an earlier arm, re-raise the value unchanged,
  propagate another failure or diverge. The fix adds an explicit `.Cancelled =>
  fail e` arm.
- **Wrapping a cancellation is a swallow** (R3-5, D-138). `e => fail
  .Read(cause: e)` hides the `Cancelled` case inside a value whose own case is
  not a cancellation, so every outer handler, and a scope's claim (07 §7.4),
  sees an ordinary failure. An arm that **names** the case may map it to
  anything, for example to the outer type's own `@cancellation` case: naming
  is the deliberate act.
- **An `attempt` result that holds a cancellation must not be dropped** (R3-2,
  D-138). It must be re-raised (`try r`), matched by an arm that names
  `Cancelled` or re-raises, or moved somewhere as data (a list of outcomes).
  Otherwise a retry loop never ends: each retry fails at once with
  `Cancelled`. [design/07-analyses](design/07-analyses.md) §7.4 has the
  rejected `FetchForever` and the accepted `FetchWithRetry`.

```zaken
// corpus: reject ZK0419
// The wildcard arm wraps a possible io.IoError.Cancelled into SettingsError.Read: the cancellation is laundered
export enum SettingsError {
    Read(path: String, cause: io.IoError)
}

func ReadSettings(path: str, in alloc): String fails SettingsError {
    return fs.ReadText(path) catch e => fail .Read(path: String.From(path), cause: e)
}
```

```zaken
// corpus: accept
// The cancellation is named and mapped to SettingsError's own @cancellation case; everything else is wrapped
export enum SettingsError {
    Read(path: String, cause: io.IoError)
    @cancellation Cancelled
}

func ReadSettings(path: str, in alloc): String fails SettingsError {
    return fs.ReadText(path) catch {
        .Cancelled => fail .Cancelled
        e => fail .Read(path: String.From(path), cause: e)
    }
}
```

**CPU work admits the colour (OD-1, D-97).** There is no preemption and there
are no back-edge polls, so pure code that never blocks is not cancellable
mid-computation. Long CPU work that should observe cancellation, `Within`
deadlines included, says so in its signature with `fails task.Cancelled` and
calls `task.Check()` at a chosen interval (07 §7.5 has `Primes`). The
alternatives, and why they lose:
- back-edge polls in every loop: an invisible per-loop tax, and a second
  cancellation semantics for code that never declared it;
- a `@cancellable` marker: the same colour under another name.

**Timeouts are data at the boundary that asked for them.**
`try task.Within(2.Seconds(), () => try Fetch(u))` returns `?T` (`none` on
timeout) and fails with the lambda's error set; `WithinOrFail` fails with
`Timeout` instead. A deadline is cooperative: it takes effect at the next
blocking call or `Check()`, and it waits for masked cleanup to finish (07
§7.5).

**The disagreement with the research.** The research report recommends the
Kotlin and Trio approach, in which cancellation is a separate control effect
that `catch` cannot stop. That requires compiler-known suspension points, which
stackless async has and stackful tasks do not. Zig 0.16 made the same choice as
Zaken (`error.Canceled`). The cost is that handlers in blocking code must treat
the `Cancelled` cases deliberately, which ZK0419 enforces, and that CPU-bound
code which wants to be cancellable declares it.

## 5.9 Diagnostics

```text
error[ZK0416]: failure of `fs.ReadText` is not handled
  --> src/config.zk:7:16
   |
 7 |     let text = fs.ReadText(path)
   |                ^^^^^^^^^^^^^^^^^ can fail with `io.IoError`
   |
   = note: `LoadConfig` declares `fails ConfigError | io.IoError`
   = fix (machine-applicable): propagate:  let text = try fs.ReadText(path)
   = alternatives: handle with `catch`, keep as data with `attempt`
```

Other required diagnostics, each with a fix where one exists:

| Code | Situation |
| --- | --- |
| ZK0417 | A `catch` arm can never match. Example: "`ReadText` cannot fail with `HttpError`". |
| ZK0418 | A propagated member is not in the caller's set. Fixes: add it to `fails`, or wrap it in `catch`. |
| ZK0419 | A `Cancelled` case is swallowed: by a wildcard or member-type arm that does not re-raise it, by an arm that wraps it in a new error, or by dropping an `attempt` result that may hold it. |
| ZK0420 | A `@must_finish` value reaches the end of its scope on a success path, or is overwritten (also through a view or an index) without `Finish`. Fix: insert `try v.Finish()`, or `mem.Replace` and then `Finish`. |
| ZK0421 | A non-`void` result is discarded implicitly. Fix: `_ =`. |

## 5.10 Error-return traces

In debug and test builds, each `fail` and each propagating `try` writes its
return address into a fixed ring of 32 entries in the task's header, whose
layout is a compiler contract ([design/10-runtime](design/10-runtime.md) C9).
This is Zig's mechanism, which costs one memory write in the first non-failing
caller when no error occurs. A child's error consumed by `Wait` brings its
entries with it. The trace needs no heap and is printed when a failure leaves
`Main`:

```text
error: ConfigError.Invalid(key: "port", cause: ParseError.BadToken(line: 3, text: "80x"))
trace (most recent first):
  config.zk:9   LoadConfig  catch e => fail .Invalid(…)
  parse.zk:41   ParsePort   fail .BadToken(…)
  main.zk:6     Main        try LoadConfig(…)
```

Release builds turn traces off by default; a package option turns them on.
Zig keeps them on in both Debug and ReleaseSafe; Zaken's release profile is
optimization-first (D-94), so the trace is opt-in there.

## 5.11 `Main` and exit codes

`export func Main(args: str[], in alloc): int fails E`. If a failure leaves
`Main`, the runtime:
1. prints the error's `Display` and, in debug builds, its trace;
2. exits with `e.ExitCode()` if `E` conforms to `ExitCode`, otherwise 1.

A panic exits with 101.

## 5.12 Interactions

- **Ownership.** A value passed with `take` belongs to the callee even if the
  callee fails, and the callee's drops release it. An operation that must give
  a value back on failure says so in its error type. For example,
  `tx.Send(take msg) fails SendError[T]`, where both `SendError.Closed` and
  `SendError.Cancelled` carry the unsent message.
- **Views.** Error values are owned. They never hold views. This drops Buk's
  borrowed failure payloads (FR1) and the second copy of the result-fact
  machinery they required.
- **Cleanup.** Drops cannot fail. A fallible close is a `@must_finish` type's
  `Finish` ([04-memory](04-memory.md) §4.2), so a double fault cannot occur.
  A `defer` expression must have an empty error set (`fails Never`). Drops and
  defers run in one reverse order, with cancellation masked (as under a
  `task.Shield()` guard), so cleanup that blocks is not cut short.
- **Concurrency.** A scope collects every child's outcome (07 §7.4, D-130). A
  child's failure is consumed by `Wait`; one that nobody consumed fails the
  scope at its join, the first in spawn order winning, and later ones are
  counted in the trace. To collect every outcome, use `attempt` on each child's
  `Wait`.
- **Generics.** `E` is an ordinary type parameter whose bottom is `Never`.
- **Metaprogramming.** A compile-time function that fails produces a compile
  error at the call site, carrying the failure value
  ([08-metaprogramming](08-metaprogramming.md)).

## 5.13 Deliberately left out

| Left out | Reason |
| --- | --- |
| Inferred error sets | Boundary inference (P3); agents read sets from signatures |
| `From` / `Into` conversion on propagation | Structural sets remove most of the need; conversion is an explicit `catch` that shows what happens |
| A catch-all error type (`anyerror`, `Box<dyn Error>`) in signatures | Hides what can fail; Swift's `any Error` allocates. Applications define one enum where they want a single type. Decided by D-Q8 ([17-open-questions](17-open-questions.md)): no catch-all type in signatures. |
| `errdefer` | Destructors plus guard types (a `TempFile` that deletes itself unless `Keep()` is called) cover it with one mechanism |
| Unwinding, `recover`, exceptions for bugs, cleanup on panic | §5.2, §5.15 |
| Postfix `?` | Prefix `try` reads as "this may leave" before the reader reaches the call |
| Buk's `FaultContext`, five dispositions and borrowed payloads | Covered by R4, by drops on every non-panic exit and by owned errors |
| General algebraic effects | Research-grade for systems code; one generic failure parameter covers the practical cases |

## 5.14 Before and after: Buk to Zaken

```buk
// Buk — compiles today (dogfood/bsum/src/main.buk:95-103, 112-120)
func Run(in storage: Allocator): i32 fails ConsoleError | AllocError
{
    let arguments = Args.Current();
    return match Parse(arguments)
    {
        .Help => try Help(),
        .Usage(problem) => try Usage(problem, arguments),
        .Summarize(mode) => try Summarize(arguments, mode),
    };
}

export func Main(in storage: Allocator): i32
{
    return Run() catch
    {
        error: ConsoleError => OperationalFailure("bsum: cannot write output\n"),
        error: AllocError => OperationalFailure("bsum: out of memory\n"),
    };
}
```

```zaken
// corpus: accept
func Run(args: str[], in alloc): int fails io.ConsoleError {
    return match Parse(args) {
        .Help => try Help()
        .Usage(problem) => try Usage(problem, args)
        .Summarize(mode) => try Summarize(args, mode)
    }
}

export func Main(args: str[], in alloc): int {
    return Run(args) catch {
        .Cancelled => 130
        _ => OperationalFailure("bsum: cannot write output\n")
    }
}
```

The Zaken version has three differences:
- `AllocError` is gone: `mem.OutOfMemory` appears only where the program
  chooses a reporting allocator (D-211).
- Semicolons, trailing commas and Allman braces are gone.
- Cancellation is named before the wildcard arm (ZK0419) and exits with 130.
  Otherwise the meaning is unchanged.

## 5.15 What a panic guarantees (D-136)

This section is normative. The mechanism is
[design/10-runtime](design/10-runtime.md) §7.16.

- **One panic wins.** The first panic in the process stops it; a panic on
  another thread at the same time, or later, prints nothing and stops its
  thread.
- **Scheduling stops.** No task is started or resumed after the panic. A task
  that is running on another worker at that moment keeps running until its
  next blocking point or until the process exits, whichever is first: there is
  no preemption.
- **No cleanup runs, in any task.** No drop, `defer`, `Finish`, scope join,
  task-local `Drop` or kernel-I/O drain. This includes the panicking task:
  task-local `defer`s are not run either, because running them would need the
  unwinding §5.2 rejects. Sibling tasks are not joined or cancelled; their
  frames vanish with the process.
- **Shared state is left as it is.** A `Mutex` the panicking task held stays
  locked, and nothing is poisoned, because no task that could observe it runs
  again. `Shared` and `AtomicShared` counts are not decremented.
- **What does run:** the message, the stack trace, the error-return trace in
  debug builds, and the process-wide `OnPanic` hook, once, on the panicking
  thread. Tasks still running elsewhere run concurrently with the hook, so the
  hook must not block or take a lock a task may hold, and must not read
  program state other tasks may be changing. It writes through handles it
  opened in advance (a log file, stderr). A blocking call or a panic inside it
  ends the process at once.
- **Exit code 101,** through `_exit` (`TerminateProcess` on Windows): no
  `atexit` handler, C++ static destructor or C stdio flush runs.
- **What the operating system cleans up:** memory, handles, sockets, pending
  kernel I/O and OS file locks (`flock`/`fcntl`, `LockFileEx`). Std's file
  locks are OS locks, so a panic never leaves a lock behind.
- **What it does not clean up:** files whose existence is the state, such as
  sentinel lock files, temporary files and partial outputs. Std's safe
  must-finish writers (§5.16) never touch the destination before `Finish`, so
  a panic leaves at most a temporary file, which a later `Create` in the same
  directory removes. Austral's lock-file leak, which report 05 cited for
  cleanup on panic, is the sentinel-file pattern Std does not use.

## 5.16 Must-finish abandonment classes (D-139)

A `@must_finish` value that is abandoned (dropped on a failure or cancellation
path, or lost to a panic) runs its `Drop`, or nothing at all. What that leaves
behind depends on the type, so each Std must-finish type documents one class:

| Class | What abandonment leaves | Std examples |
| --- | --- | --- |
| **Safe** | External state exactly as it was before the value was created | `fs.AtomicFile`: writes a temporary file beside `path`; `Finish` syncs it and renames it over `path`; `Drop` removes the temporary file (request R-S3). A database transaction whose `Drop` rolls back |
| **Lossy** | Earlier committed state intact; only what the value buffered or was doing is lost | `io.BufWriter` (the unflushed bytes); `os.Child` (killed and reaped); an append-only log writer (the unflushed tail) |
| **Destructive** | External state damaged | A writer that truncated its destination when it was created and is abandoned half-written: the old contents are gone and the new ones are partial |

- Std's constructors that write to a named file are **safe** by default. A
  destructive constructor says so in its name (for example
  `CreateTruncating`) and in its documentation.
- The `FileWriter` of [04-memory](04-memory.md) §4.2 is **destructive** as
  written: its `Create` truncates the destination, so "no partial commit" on
  abandonment is not true of the file. It becomes the safe pattern, writing a
  temporary file and renaming it in `Finish` ([04-memory](04-memory.md) §4.2).
- A panic is abandonment without even `Drop` (§5.15). The safe class still
  holds for the destination; only the temporary file is left behind.

## 5.17 Departures from research report 05

The research basis of this chapter,
[research/05-ext-errors-async.md](research/05-ext-errors-async.md), recommended
several mechanisms that Zaken does not adopt. Each departure, with its
reason:

| Report 05 recommended | Zaken | Reason |
| --- | --- | --- |
| `panic` runs infallible cleanup, then terminates (§1.2) | `panic` runs nothing (§5.2, §5.15; D-136) | Cleanup needs unwinding, with landing pads in every function that holds a droppable value (against D-94). Cleanup for the panicking task alone still kills its siblings without cleanup. The OS reclaims process resources, including OS locks |
| Three exits: `fail`, `panic` (with cleanup) and `abort` (without) | Two failure exits: `fail`, and `panic`, which is the report's `abort` | With no cleanup on panic, the report's `panic` and `abort` coincide |
| `Scope.Isolate()`, which turns a child's panic into data for servers | Not adopted (D-Q7) | Isolation is by process: `os.Supervisor` |
| Inferred sets for private functions (bare `fails`) | Every set declared (R1) | Boundary inference (P3) |
| One-step `From` conversion on propagation (E3) | No implicit conversion (R2) | Structural sets cover most cases, and an explicit `catch` shows the conversion |
| `try … wrap .Variant(…)` with an implicit `it` (E4) | `catch e => fail .Variant(…, cause: e)` (R4) | One mechanism instead of two, and wrapping a cancellation is checked (ZK0419) |
| Cancellation as a separate, uncatchable control effect (§3.2) | A typed failure that `catch` sees and ZK0419 guards (§5.8) | An uncatchable effect needs compiler-known suspension points, which stackful tasks do not have |
| Stackless tasks with inferred execution classes and explicit `await` (§2.3) | Stackful, colourless tasks ([07-concurrency](07-concurrency.md) §7.9) | Boundary inference, and the memory-model leaks of stackless frames |
