# 5. Error handling

**Decision.** An error is an ordinary typed value that travels on a separate
control edge declared in the signature (`fails E`). Zaken has four rules:
- **Every propagation is marked.** `try` appears on every call that can pass a
  failure on.
- **Every handling site is exhaustive.** `catch` must cover the error set.
- **Bugs are not errors.** `panic` aborts the process.
- **Cancellation is an error.** It is the typed failure `Cancelled`.

This is the Midori error model (Joe Duffy, *The Error Model*, 2016) with three
additions:
- typed failure sets, from Swift 6 typed throws and Buk;
- error-return traces, from Zig;
- Buk's separation of infallible cleanup from fallible finalization.

Status: Zaken proposal. Research basis: [research/05-ext-errors-async.md](research/05-ext-errors-async.md) §1.

## 5.1 Why this model

| System | Error lives in | Propagation | Precision | Bugs vs failures | What goes wrong |
| --- | --- | --- | --- | --- | --- |
| Rust | `Result<T, E>` data | postfix `?` | exact enum, or erased `anyhow` | `panic!` vs `Result` | Wrapper enums plus `From` impls per layer; `Ok(...)` wrapping; erased errors lose types |
| Zig | error union `E!T` | prefix `try` | inferred global sets of small integers, **no payloads** | safety panics vs errors | Context must travel out of band |
| Go | `error` interface value | none: `if err != nil` | dynamic only | `panic`/`recover` | Easy to ignore; the Go team stopped pursuing new error syntax in June 2025 after three proposals failed |
| Swift 6 | thrown control edge | prefix `try` | `throws(E)` typed, or `any Error` | traps vs throws | `any Error` allocates |
| C# / Java | exceptions | none | weak | mixed together | Invisible control flow; Duffy's critique |
| Midori | `throws` control edge | mandatory `try` | untyped at first, typed later | abandonment for bugs, about 10:1 over recoverable errors | — (the model Zaken follows) |
| Buk | `fails E` edge | prefix `try` | failure sets `A \| B` | Panic (with cleanup) vs Trap | Five disposition proofs on failure edges; borrowed failure payloads; bare private `fails` inference |

Every recent clean-slate design (Midori, Swift 6, Zig, Hare, Buk) marks every
propagation site. The two that do not, Go and C#/Java, are the ones whose
communities still argue about it. Every serious design separates bugs from
expected failures. Zaken takes both lessons and adds typed payloads without
wrapper boilerplate.

## 5.2 The model

### Three ways out of a function

| Exit | Meaning | What runs | Who can stop it |
| --- | --- | --- | --- |
| `return` | Success | Drops of local values | — |
| `fail e` / a propagated `try` | An expected, typed failure listed in the signature | Drops of local values, `defer` blocks | `catch`, `attempt` in the caller |
| `panic` | A bug: bounds, overflow, `assert`, unwrapping `none`, unreachable code | **Nothing.** The process prints the message and stack trace, then exits with code 101. | Nothing |

There is no fourth mechanism. Cancellation is a failure (§5.8). Out-of-memory
on the default heap is a panic-class abort (§5.7).

**Why panic runs nothing.** Running cleanup on panic needs stack unwinding. In
practice that means unwind tables, landing pads at every call and "panic during
unwind" rules: compiler and binary cost that serves only buggy programs. Midori
"abandoned" the failing process and found that approach the most successful
part of its error model. The operating system reclaims memory, handles and
locks. What is lost is user-level cleanup such as deleting temporary files or
flushing logs. Std offers one process-wide `OnPanic` hook for flushing logs; it
is not unwinding. In-process recovery from bugs (Go's `recover`, Erlang-style
supervision of tasks) is not available. Isolation is by process: Std's
`os.Supervisor` restarts child processes (D-Q7 in
[17-open-questions](17-open-questions.md)).

### Syntax and rules

```zaken
// Zaken proposal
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
  from the signature.

**R2. `try` propagates unchanged.** `try call` passes a failure from `call` to
the caller. Each member of the callee's set must be a member of the caller's
set. There is no implicit conversion: no `From`, no `Into` and no chains. A
missing `try` is an error with a machine-applicable fix (§5.9).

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

**R4. Context is a constructor.** Wrapping an error with context is `catch e =>
fail .Variant(…, cause: e)`. The inner error is moved into the new value inline,
with no allocation. A recursive error type holds its cause in a `Box`, like any
recursive type.

**R5. `attempt` makes data.** `attempt call` turns the outcome into
`Result[T, E]`, which can be stored, sent or collected. `try result` turns it
back into control.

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
// Zaken proposal
func Sync(src: str, dst: Url, in alloc): Report fails io.IoError | net.HttpError | ParseError {
    let data = try fs.ReadAll(src)
    let doc = try ParseManifest(data)
    try http.Put(dst, doc.Bytes())
    return Report.Ok()
}

let report = Sync(a, b) catch {
    e: net.HttpError => Report.Offline(e)    // handled
    e => fail e                               // re-raise the rest explicitly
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
// Zaken proposal
let config = LoadConfig(path) catch {
    e: io.IoError if e.Kind() == .NotFound => Config.Default()
    e => fail e
}
```

## 5.5 Higher-order functions

Failure is a type parameter, `Never` when nothing can fail:

```zaken
// Zaken proposal (Std)
export func MapEach[T, U, E](items: []T, f: (T) => U fails E, in alloc): List[U] fails E {
    var out = List[U].WithCapacity(items.Len())
    for x in items { out.Push(try f(x)) }
    return out
}

let lengths = MapEach(names, (s) => s.Len())                // E = Never: no try needed
let numbers = try MapEach(lines, (s) => try ParseInt(s))    // E = ParseError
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
// Zaken proposal
try for line in file.Lines() {        // `try` covers Next's io.IoError
    total += try ParseInt(line)        // the body marks its own propagation
}
```

Adapters compose failure sets: `lines.Map(Parse)` fails with `io.IoError |
ParseError`.

## 5.7 Allocation failure

The policy belongs to the allocator, as in Sutter's P0709 §4.3. P0709 notes
that LEWG voted 20-11-0-0-0 for `bad_alloc` to terminate by default, and
Midori found recoverable allocation "rarely used".
- **Growth through `in alloc` aborts on exhaustion**, whatever the allocator.
  Programs therefore never write `try` for allocation, and error sets never fill
  up with `AllocError`. bsum's `fails ConsoleError | AllocError` becomes
  `fails ConsoleError`.
- **Code that must survive exhaustion** (servers with budgets, embedded) uses
  explicit fallible APIs: `list.TryPush(x) fails AllocError` and `arena.TryNew(v)
  fails AllocError`. Fallibility is visible exactly where it is handled.

## 5.8 Cancellation is a failure

Tasks are stackful ([07-concurrency](07-concurrency.md)), and a panic runs no
cleanup. A failure is therefore the **only** early exit that runs destructors,
so cancellation must use it.

**The rules:**
- Every blocking Std operation can fail with cancellation. Each blocking
  error type has a `Cancelled` case: `io.IoError.Cancelled`,
  `RecvError.Cancelled`, `LockError.Cancelled`, `task.Cancelled`, and so on.
  Signatures therefore do not grow an extra member: `fails io.IoError` already
  covers it.
- Every Std error type conforms to the `Error` interface, which has
  `IsCancelled()`.
- `task.Check()` fails with `task.Cancelled` for CPU loops.
- Cancellation is **level-triggered**: once a task is cancelled, every later
  blocking call fails again. A task that swallows a cancellation in a wildcard
  `catch` therefore stops at its next checkpoint.
- The compiler rejects a wildcard or type `catch` arm (`e =>`, `e: io.IoError =>`) that can receive a `Cancelled`
  case but neither re-raises it nor names it. The fix adds an explicit
  `.Cancelled => fail e` arm.

**Timeouts are data at the boundary that asked for them.**
`try task.Within(2.Seconds(), () => Fetch(u))` returns `?T` (`none` on
timeout) and fails with the lambda's error set; `WithinOrFail` fails with
`Timeout` instead.

**The disagreement with the research.** The research report recommends the
Kotlin and Trio approach, in which cancellation is a separate control effect
that `catch` cannot stop. That requires compiler-known suspension points, which
stackless async has and stackful tasks do not. Zig 0.16 made the same choice as
Zaken (`error.Canceled`). The cost is that handlers in blocking code must treat
the `Cancelled` cases deliberately. Pure code never blocks and never sees them.

## 5.9 Diagnostics

```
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
| ZK0419 | A wildcard `catch` swallows `Cancelled`. |
| ZK0420 | A `@must_finish` value reaches the end of its scope on a success path. Fix: insert `try v.Finish()`. |
| ZK0421 | A non-`void` result is discarded implicitly. Fix: `_ =`. |

## 5.10 Error-return traces

In debug and test builds, each `fail` and each propagating `try` writes its
return address into a fixed ring of 32 entries in the task's frame. This is
Zig's mechanism, which costs one memory write in the first non-failing caller
when no error occurs. The trace needs no heap and is printed when a failure
leaves `Main`:

```
error: ConfigError.Invalid(key: "port", cause: ParseError.BadToken(line: 3, text: "80x"))
trace (most recent first):
  config.zk:9   LoadConfig  catch e => fail .Invalid(…)
  parse.zk:41   ParsePort   fail .BadToken(…)
  main.zk:6     Main        try LoadConfig(…)
```

Release builds turn traces off by default; a package option turns them on.

## 5.11 `Main` and exit codes

`export func Main(args: []str, in alloc): int fails E`. If a failure leaves
`Main`, the runtime:
1. prints the error's `Display` and, in debug builds, its trace;
2. exits with `e.ExitCode()` if `E` conforms to `ExitCode`, otherwise 1.

A panic exits with 101.

## 5.12 Interactions

- **Ownership.** A value passed with `take` belongs to the callee even if the
  callee fails, and the callee's drops release it. An operation that must give
  a value back on failure says so in its error type. For example,
  `channel.Send(take msg) fails SendError[T]`, where `SendError` carries the
  unsent message.
- **Views.** Error values are owned. They never hold views. This drops Buk's
  borrowed failure payloads (FR1) and the second copy of the result-fact
  machinery they required.
- **Cleanup.** Drops cannot fail. A fallible close is a `@must_finish` type's
  `Finish` ([04-memory](04-memory.md) §4.2), so a double fault cannot occur.
  A `defer` expression must have an empty error set (`fails Never`). Drops and
  defers run in one reverse order, with cancellation masked (as in
  `task.Shield`), so cleanup that blocks is not cut short.
- **Concurrency.** A scope fails with the first child failure after cancelling
  and joining the others. Later failures are counted in the trace, not kept.
  To collect all outcomes, use `attempt` on each child
  ([07-concurrency](07-concurrency.md) §7.4).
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
| Unwinding, `recover`, exceptions for bugs | §5.2 |
| Postfix `?` | Prefix `try` reads as "this may leave" before the reader reaches the call |
| Buk's `FaultContext`, five dispositions and borrowed payloads | Covered by R4, by drops on every exit and by owned errors |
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
// Zaken proposal
func Run(args: []str, in alloc): int fails io.ConsoleError {
    return match Parse(args) {
        .Help => try Help()
        .Usage(problem) => try Usage(problem, args)
        .Summarize(mode) => try Summarize(args, mode)
    }
}

export func Main(args: []str, in alloc): int {
    return Run(args) catch {
        .Cancelled => 130
        _ => OperationalFailure("bsum: cannot write output\n")
    }
}
```

The Zaken version has three differences:
- `AllocError` is gone, because heap exhaustion aborts.
- Semicolons, trailing commas and Allman braces are gone.
- Cancellation is named before the wildcard arm (ZK0419) and exits with 130.
  Otherwise the meaning is unchanged.
