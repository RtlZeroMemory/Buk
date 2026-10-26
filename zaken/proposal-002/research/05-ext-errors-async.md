# Zaken decision report 05: error handling and async/concurrency

> **Errata (2026-10-27).** From the fix-cycle full read ([reviews/fix-cycle/reader-b-research-and-buk-facts.md](../reviews/fix-cycle/reader-b-research-and-buk-facts.md)).
> This report is not rewritten; these corrections take precedence (D-101).
> - **NEW-RS05-1.** Zaken does **not** adopt §1.2's exit table: a panic runs no cleanup and aborts (D-136,
>   05 §5.15), departing from this report's "infallible cleanup, then terminate"; `Scope.Isolate()` is not adopted
>   (D-Q7). 18 §18.4 row G3 records the loss.
> - **NEW-RS05-2.** D-Q4 (stackful tasks) contradicts §2.3. Its two open arguments are now answered in the design:
>   the mandatory runtime's cost (lazy start, single-thread and freestanding modes, design/10) and foreign stack
>   depth, which the M1 prototype measures for sqlite3, zlib and libcurl (DEL-RT-M1-6).
> - **NEW-RS05-3.** The inferred private `fails`, one-step `From` and `wrap` recommended here are departures that
>   chapter 05 rejects under P3.
> - **NEW-RS05-4 (recalled facts).** Zig's error-return traces are on in Debug **and** ReleaseSafe; `errdefer |err|`
>   exists; Java Loom's `synchronized` pinning was removed by JEP 491 (JDK 24); "cgo ≈ 160 ns" is from a 2018
>   paper and modern cgo is several times cheaper; Go's `return err` is a propagation marker; the WebAssembly
>   stack-switching status is probably outdated.
> - **NEW-RS05-5.** Experiments 4.6 (`await` versus stackful usability) and 4.7 (deterministic scheduler
>   reproducibility) are not in 07 §7.11; the seeded single-thread runtime (`sched-seed`, design/13) covers 4.7.
> - The Zaken code blocks below are this report's candidate designs, not current Zaken: arrays use the old prefix
>   spelling, and none is a corpus case.

Date: 2026-10-26. Author: research agent (Opus 5.5) for the Zaken coordinator.
Scope: (1) a first-class error model, (2) Go-easy concurrency that keeps systems control.

**How to read the evidence tags.** Every external claim cites a URL opened in this session (list in §6). A claim taken only from a search-result snippet says so. Anything from memory is marked **[recalled, unverified]**. *Interpretation* and *Speculation* are labelled where they matter. Buk facts come from `F:\Buk\language\failure.md`, `async-execution.md`, `concurrency.md`, `F:\Buk\roadmap\async-sprint-plan.md` and `F:\Buk\std\runtime-async.md` (read only).

Zaken code uses Buk's surface: name-first declarations, `func F(x: T): R fails E`, `use`, `defer`, visible `change`/`take`.

---

## 0. Bottom line

**Errors.** Keep Buk's core: a typed failure *control edge* (`fails E`) separate from `Result` data, a prefix `try` at every propagating call, failure sets `A | B`, and one-step `From` conversion. Cut it down to three exits: `fail` (expected), `panic` (bug, runs infallible cleanup, terminates by default) and `abort` (fatal, no cleanup). Add four things Buk lacks or only half has. First, a `wrap` form that attaches context without allocating. Second, Zig-style error-return traces (no heap). Third, error polymorphism through a generic failure parameter that is `Never` when the closure cannot fail. Fourth, one rule: cleanup cannot fail. That rule makes the double-fault problem impossible.

This is not a copy of Rust, Zig or Go. Its closest ancestor is Midori (Duffy), plus Swift's typed throws. The coordinator should say so openly. The design is about ten years old and it worked.

**Concurrency.** Recommend candidate **(C), simplified Buk inferred execution**. The compiler infers whether each function is Direct or Suspending, `await` is written only where a call can suspend, frames are stackless, and spawning is structured through `Scope`, with cancel-and-drain. It is the only candidate of the three that:

- lets borrows cross suspension safely with no lifetime syntax;
- costs nothing in Direct code and needs no runtime on embedded or WASM targets;
- gives each task tens to hundreds of bytes, not kilobytes.

It is less easy than Go in exactly one way: the `await` token. The report argues that this token is what pays for safe cancellation and lock discipline. Ship a thread-backed runtime first (the Zig 0.16 lesson), then an evented one.

Cut from Buk's design:
- the third execution class (Selectable) as a published contract;
- Supervisor, ChildSet, DrainSet/DeferTo/TwoAndDrain;
- RuntimeHost provider configuration.

---

## 1. Errors

### 1.1 Comparison matrix

| System | Where the error lives | Propagation marker | Error type precision | Conversion | Bugs vs expected | Context / traces | Source |
|---|---|---|---|---|---|---|---|
| **Zig** | error union `E!T`; error sets are global small integers | prefix `try` (`= catch \|e\| return e`) | exact sets, `\|\|` merge, inferred `!T`; inferred sets make the function generic and fail with recursion | subset coerces to superset; `anyerror` global set | `unreachable`/safety panics vs errors | **error return traces**: a hidden `StackTrace*` parameter; each error `return` records an address; cost is one memory write in the first non-failable caller; on by default only in debug | ziglang.org/documentation/master |
| **Rust** | `Result<T,E>` data | postfix `?` | exact enum or erased `Box<dyn Error>`/`anyhow::Error` | `?` calls `From::from` | `panic!` (unwind or abort) vs `Result`; `catch_unwind` "not recommended" for try/catch | `anyhow::Context`, backtrace capture (heap) | Rust book ch09-02; docs.rs/anyhow; std catch_unwind |
| **Go** | `error` interface value, second return | none (`if err != nil`) | dynamic only | wrap with `%w`; `errors.Is/As` walk the chain; "wrapping an error makes that error part of your API" | `panic`/`recover` | string context through `fmt.Errorf` (heap) | go.dev/blog/go1.13-errors |
| **Go syntax (2025)** | n/a | the team stopped pursuing new syntax on 3 June 2025 after `check/handle`, `try` and `?` all failed to reach consensus | | | | | go.dev/blog/error-syntax |
| **Swift typed throws** (SE-0413, Swift 6) | thrown control edge | `try` prefix | `throws(E)`; `throws(Never)` = non-throwing; generic `throws(E)` subsumes most `rethrows` | none built in | `fatalError`/traps | `any Error` existential "incurs some" overhead (allocation) | SE-0413 |
| **Midori** (Duffy) | `throws` control edge | mandatory `try` at call sites | at first one untyped `throws` bit for 2–3 years, typed later | n/a | **abandonment** for bugs, OOM, contract failure; ~10:1 abandonment vs recoverable | frozen cached exception objects; traces kept in diagnostics, not in the error model | joeduffyblog.com/2016/02/07/the-error-model |
| **C++ P0709** (Sutter) | `throws` returning a small `std::error` by value | proposed | one erased error type | from dynamic exceptions | "Programs bugs are not recoverable run-time errors"; allocation failure handled separately, per allocator | n/a | p0709r4.pdf |
| **C# / Java** | unchecked (C#) or checked (Java) exceptions | none at call sites | weak | n/a | mixed together (Duffy's critique) | stack trace on throw (costly) | Duffy [C# details recalled, unverified] |
| **Koka / Effekt / OCaml 5** | effect in the type (Koka, Effekt) or untyped (OCaml) | none: handlers | row-polymorphic (Koka [recalled]); capability-based "lightweight effect polymorphism" (Effekt) | handler | n/a | n/a | Effekt OOPSLA'20 page; OCaml manual 5.3 effects |
| **Roc** | `Try`/Result with **structural tag unions** | postfix `?` | error tags "neatly combine into a tag union of all the possible errors" | none needed (structural) | `crash` is not error handling | n/a | Roc mini-tutorial |
| **Odin** | multiple returns; error enums/unions | `or_return`, `or_else`, `or_break`, `or_continue` | nominal enums; `#shared_nil` unions | manual | `panic` | n/a | odin-lang.org/docs/overview |
| **Hare** | tagged union with `!`-marked error types | postfix `?`; `!` asserts "cannot fail" | exact unions | none | `abort` | `strerror` per module; allocation returns `nomem` | harelang.org tutorial |
| **Austral** | Option/Either data | none | nominal | none | crash on any contract violation; "Linear types are incompatible with exception handling" | n/a | austral-lang.org/spec |
| **Buk** | `fails E` control edge, separate from `Result` data | prefix `try` on every propagating expression (SEM416 + machine fix CAN019) | failure sets `A\|B`, bare `fails` inferred only on private bodies | exactly one direct, pure, noalloc, no-panic `From`; no chains | Panic (cleanup, containable) / Trap (no cleanup) | bounded `FaultContext` with one `Wrap`; propagation never allocates | failure.md |

**What the matrix says.** *Interpretation.*
1. Every recent design that started fresh (Midori, Swift 6, Zig, Hare, Buk) puts a **visible prefix or postfix marker on every propagation site**. The two that did not, Go and C#/Java, are the ones whose communities still argue about it (go.dev/blog/error-syntax).
2. Every design separates **bugs from expected failures** (Midori, P0709, Austral, Roc `crash`, Rust `panic`). Mixing them is the error that Duffy and Sutter both name.
3. Precision splits three ways:
   - nominal exact types (Rust `thiserror`, Buk, Swift typed throws);
   - structural unions (Roc, Hare, Zig sets);
   - erased (Go, `anyhow`, Swift `any Error`).

   SE-0413 itself warns against typing every throw ("Resist the temptation to use typed throws because there is only a single kind of error"). Midori ran on an untyped `throws` for 2–3 years. Precision has a real evolution cost.
4. **Context without allocation** is solved by nobody except Zig's return trace (the location side) and Buk's bounded `FaultContext`. Go, `anyhow` and Swift existentials all allocate.

### 1.2 The recommended Zaken error model

**Lineage, stated plainly.** Zaken's model is Midori's (`throws` in the signature, `try` at the site, abandonment for bugs) with Swift-6/Buk typed failure sets and Zig's error-return traces. It differs from Rust in three ways: failure is a control edge, not a returned enum, so there is no `Ok(...)` wrapping; the marker is a prefix `try`; and there is no chained `From`. It differs from Zig in two ways: errors carry typed payloads, and there is no global `anyerror`. It differs from Go in that failure is checked statically and never ignored silently.

#### Three exits, no more

| Exit | Meaning | Cleanup | Interceptable by |
|---|---|---|---|
| `fail e` | expected, typed failure in the signature | `defer`, `use` cleanup and `errdefer` run | `catch`, `attempt`, `try` |
| `panic` | a bug (bounds, overflow, failed `assert`, unwrapping `None`, contract) | infallible cleanup runs (so linear resources and locks are released), then the **process** terminates | nothing in-process by default. Exception: a `Scope` created with `.Isolate()` reports `Panicked` (servers) |
| `abort` | violated unsafe contract or corrupted runtime; explicit fatal | none | nothing |

Buk's Trap becomes `abort`. Buk's "containment boundary everywhere" shrinks to one opt-in (`Isolate`). Cancellation is none of the three (§3.2).

*Why Panic runs cleanup when Midori abandonment runs no user code:* Midori could tear down a lightweight process. A native Zaken process with linear resources (locks, files, temp dirs) is better served if cleanup runs once on the way out. Austral concedes that crashing without cleanup "can leak resources such as lock files" (austral-lang.org/spec). Cleanup is infallible (rule C below), so this is safe.

#### Syntax and semantics

```zaken-draft
// Errors are ordinary nominal enums or structs. A derive gives Display, Eq and an exit code.
@derive(Error, From)
enum ConfigError {
    Open(path: Path, cause: IoError),
    Parse(line: u32, cause: ParseError),   // `cause` = the wrapped lower error, stored inline
    Io(cause: IoError),
}

export func LoadConfig(path: Path, in storage: Allocator): Config fails ConfigError | AllocError
{
    use file = try OpenFile(path) wrap .Open(path: path);     // context; `cause` filled by the moved IoError; no allocation
    let text = try file.ReadAll(in: storage);                 // IoError -> ConfigError by derived From
    return try Parse(text) wrap .Parse(line: it.line);        // `it` is the inner failure
}
```

Rules:

- **E1. Signature.** `fails E` names the failure edge, and `E` may be a set `A | B`. Sets are flattened, `Never` is dropped, duplicates are removed and the order is canonical, exactly as in Buk failure.md. Public and exported functions spell `E`. Private bodies and closures may write bare `fails`, which infers the set (Buk IT4, Zig `!T`). Zig's caveats are recorded: inferred sets make the function generic and break recursion. So a recursive private function must spell its set.
- **E2. Marker.** Every expression whose failure can leave the current body carries the prefix `try`. One `try` covers every failing call in its operand. A missing `try` is a compile error with a machine-applicable fix (§1.6).
- **E3. Conversion.** A failure `X` propagates into `E` when it has the same identity, is a member of the set `E`, or has exactly one direct `From[X]` on `E` that is pure, noalloc and cannot panic. Nothing chains, and there is no `Into` search (Buk rule; a Rust `?`-via-`From` with the transitive surprises removed).
- **E4. `wrap` (new).** `try expr wrap Variant(fields…)` builds the enclosing error from the inner failure. A field named `cause` (or the implicit `it` in field expressions) receives the moved inner value. The wrap is a pure constructor and allocates nothing. Payloads are stored inline, so error types are sized values. A recursive error type must hold its cause behind an owned pointer, which needs an allocator, so a type can say `cause: Box[IoError]` only if it accepts `AllocError`. A `wrap` target with no `cause` field *drops* the inner failure (Go's `%v` as opposed to `%w`, now visible in the type) and draws a lint unless written `wrap discard .Variant(...)`. *Interpretation:* this is Go's `%w` with static types and no heap, and the "makes that error part of your API" warning (go.dev/blog/go1.13-errors) becomes visible in the type.
- **E5. Handling.** `expr catch { pattern => value, … }` handles exactly its left operand. Arms match over the failure value with ordinary exhaustiveness. A *partial* `catch` narrows the set, so the unhandled members keep propagating and still need `try` (Buk rule). `attempt expr` turns the edge into `Result[T, E]` data, and `try result` turns it back into control.
- **E6. `errdefer`.** `errdefer stmt` runs only when the scope exits by `fail` (Zig). `errdefer |e|` capture exists in Zig [recalled, unverified: not found in the doc chunks read]. Zaken leaves it out at first; a `catch` arm covers that need.
- **E7. Traces.** In debug and test builds, every failing function receives a hidden trace-buffer pointer, and every `fail` or propagating `try` records its return address into a fixed ring (default 32 entries) in the task's frame. This is Zig's mechanism: "a single memory write in the first non-failable function" when no error occurs, and "a couple of math operations" per error return (ziglang.org/documentation/master). In release builds it is off by default and enabled per package. It needs no heap. Zig 0.16 extended the traces to inline callers (0.16 release notes).

### 1.3 The hard cases, with code

**H1. Several distinct error types from one function.**

```zaken-draft
func Sync(src: Path, dst: Url): Report fails IoError | NetError | ParseError
{
    let data = try ReadAll(src);          // fails IoError
    let doc  = try ParseManifest(data);   // fails ParseError
    try Upload(dst, doc);                 // fails NetError
    return Report.Ok();
}
// The caller may match on members:
let r = Sync(a, b) catch {
    e: NetError => Report.Offline(e),     // partial: IoError | ParseError keep propagating, so `try` is still needed
};
```

Rejected alternative: structural tag unions (Roc). They are elegant, but they cannot be stated on a source-free `.bki` boundary without a canonical normal form, and tag-name collisions across packages are a real risk. Sets of *nominal* members give the same ergonomics with stable identity (Buk IT1–IT3).

**H2. Converting or wrapping with context.** See `wrap` in §1.2. The derived `From` covers the no-context case:

```zaken-draft
@derive(Error, From)           // one From per payload-carrying variant whose only field is `cause`
enum AppError { Config(cause: ConfigError), Db(cause: DbError) }
```

**H3. Recovering from one specific case.**

```zaken-draft
let cfg = LoadConfig(p, in: heap) catch {
    .Open(cause: .NotFound, ..) => Config.Default(),   // recovered: only "file missing"
    e                           => fail e,             // everything else is re-raised explicitly
};
// A shorter equivalent: a partial catch whose remaining members propagate
let cfg = try (LoadConfig(p, in: heap) catch { .Open(cause: .NotFound, ..) => Config.Default() });
```

**H4. Higher-order functions (error polymorphism).**

```zaken-draft
export func Map[T, U, E](items: Slice[T], f: func(T): U fails E, in storage: Allocator)
    : List[U] fails E | AllocError
{
    var out = try List[U].WithCapacity(items.len, in: storage);
    for x in items { out.Push(try f(x)); }   // capacity already reserved, so Push cannot fail
    return out;
}
let lens = Map(names, |s| s.len, in: heap);          // E = Never; this call can still fail with AllocError
let nums = try Map(lines, |s| try ParseInt(s), in: heap); // E = ParseError
```

This is SE-0413's generic `throws(E)`, where a non-throwing closure gives `E = Never`, and it replaces `rethrows`. Midori had the same thing as an `effect E` parameter (Duffy). The research alternative is row-polymorphic effects (Koka [recalled]) or Effekt's capability-based "lightweight effect polymorphism" (Effekt OOPSLA'20 page). Zaken should not adopt general algebraic effects (§1.4). One generic failure parameter covers the practical cases. SE-0413 shipped closure failure-type *inference* only as a future direction; Zaken should infer `E` for closures from the start, because Buk's bare `fails` already infers sets for closures.

**H5. Iterators.** Exhaustion is `None`, never failure. A failing `Next` needs `try for`:

```zaken-draft
try for line in file.Lines() {            // `try` covers only Next's IoError
    let n = try ParseInt(line);            // the body needs its own marker
    total += n;
}
```

**H6. Failure during cleanup while already failing (double fault).** **Rule C: cleanup cannot fail.** `@cleanup`/`drop` is checked `fails Never`. Operations that can fail on close (flush, fsync, commit) live in a consuming `Finish(take self): T fails E` that the programmer calls on the success path. On a failure, panic or cancellation path only the infallible cleanup runs. For a file, that means closing the handle without reporting flush errors, and the trace records "Finish skipped".

```zaken-draft
func Save(path: Path, data: Bytes): void fails IoError
{
    use f = try File.Create(path);   // cleanup: close the handle (infallible)
    try f.Write(data);               // if this fails: cleanup closes, nothing else can fail
    try f.Finish();                  // flush + fsync + close; consumes `f`, so the cleanup is disarmed
}
```

Consequences:
- A double fault cannot happen in Zaken by construction.
- C++ destructor-throw semantics are unnecessary.
- Rust's abort on panic-during-unwind is not needed.
- Austral's "double throw" objection to exceptions (austral-lang.org/spec) does not arise.

(On Rust: a panic during unwinding aborts the process [recalled, unverified]. The cited part of the catch_unwind docs is only their warning that dropping a panic payload can itself panic.)

The cost is that `MustFinish` types must be finished explicitly. The compiler rejects a success path that reaches scope end with an unfinished `@must_finish` value. This is Buk's split of `@cleanup` from fallible `Finish`, promoted to a headline rule.

**H7. Errors across task boundaries.** See §3.1. In short, each child has a typed `Child[T, E]`. The scope fails fast on the first child failure, cancels and drains the siblings, and the parent sees that one typed failure. The other failures are counted in the trace ("+2 suppressed"), not kept as values. To collect every outcome, use `attempt` per child.

**H8. Cancellation.** Cancellation is not an error (§3.2). Kotlin ("CancellationException is not a failure"), Trio (`Cancelled` is a `BaseException` that should not be swallowed) and Buk agree. Zig 0.16 disagrees and returns `error.Canceled` (0.16 release notes). A timeout, however, *is* reported as typed data at the boundary that asked for it.

```zaken-draft
let page: Option[Page] = await Fetch(u).Within(2.seconds);        // None = timed out; the child is drained
let page = try await Fetch(u).WithinOrFail(2.seconds);             // fails Timeout (typed, catchable)
Shield { try await journal.Flush(); }                              // outer cancellation is deferred until the block ends
for block in blocks { Checkpoint(); Compress(block); }             // CPU loop: an explicit cancellation exit
```

**H9. OOM and allocation failure.** The policy belongs to the allocator. This is P0709 §4.3 ("each allocator decides whether to fail-fast or to report an error"); Rapperswil LEWG voted 20-11-0-0-0 to make `bad_alloc` terminate by default (p0709r4.pdf). Midori abandoned on OOM and found the opt-in recoverable form "rarely used" (Duffy). Sutter also notes that overcommit makes heap OOM reports unreliable on Linux in any case.

```zaken-draft
interface Allocator { type Failure; func Allocate(…): Block fails Failure; }
// Heap.Failure = Never   -> OOM aborts and allocation calls need no `try`
// Bounded.Failure = AllocError -> fixed buffers and arenas in servers/embedded report it
func Build(in storage: A): Tree fails A.Failure   // generic failure flows from the allocator
```

The common program (heap allocator) never writes `try` for allocation. Embedded code and servers that use bounded arenas get a typed `AllocError`. Hare's `nomem` is the same idea fixed at a single policy.

**H10. FFI (errno, HRESULT).** The foreign call and the capture of its error are one boundary operation, so nothing can clobber `errno` in between (Buk failure.md). Declare the mapping in the `extern`:

```zaken-draft
extern "C" func open(path: CStr, flags: c_int): c_int
    fails OsError when result < 0 from errno;           // capture is atomic with the call
extern "system" func CoCreateInstance(…): HRESULT
    fails ComError when result < 0 from result;         // HRESULT as payload
```

No unwinding crosses the boundary in either direction, and a `panic` that reaches an `extern "C"` callback aborts (Rust takes the same stance, std catch_unwind docs).

**H11. Programmer errors vs expected failures.** Bounds, overflow (`+` panics on overflow, with explicit `wrapping_add` and `checked_add`), division by zero, `assert`, `.Unwrap()` and contract violations all `panic`. Midori treated "unintended arithmetic over/underflow" as a bug with an `unchecked` escape (Duffy). P0709: bugs "should never be reported to the calling code as errors". Fallible variants are opt-in API (`list.Get(i): Option[T]`).

```zaken-draft
let s = a + b;                        // u32 overflow: panic (a bug), not a failure
let s = a.CheckedAdd(b);              // Option[u32]: an expected case, handled as data
let w = a.WrappingAdd(b);             // modular arithmetic, written out
let x = list[i];                      // out of bounds: panic
let x = list.Get(i).Or(0);            // Option[T]: absence handled as data
```

**H12. `main` and exit codes.**

```zaken-draft
func Main(args: Args): void fails AppError     // any E with an `ExitStatus` conformance (derive gives 1)
// Uncaught failure: print Display(e) plus the error-return trace (debug), exit ExitStatus(e).
// Panic: print message + location + trace, exit 101. Abort: platform abort.
```

This is Rust's `Termination` (Rust book ch09-02) without `Box<dyn Error>`.

**H13. Error-return traces.** E7 above. A sample debug output:

```
error: ConfigError.Parse(line: 12, cause: ParseError.UnexpectedToken)
trace (most recent first):
  config.zk:41  LoadConfig   try Parse(text) wrap .Parse
  parse.zk:88   Parse        fail .UnexpectedToken
  main.zk:9     Main         try LoadConfig(...)
```

**H14. What an AI agent sees when it forgets to handle an error.** Diagnostics are a product (§1.6).

### 1.4 Deliberately left out

| Left out | Why (source) |
|---|---|
| A catch-all `anyerror`/`Box<dyn Error>`/`any Error` in signatures | Zig advises avoiding `anyerror` because it hides possible errors; Swift's `any Error` costs an allocation and is unusable in Embedded Swift (SE-0413). Applications can define one `AppError` enum. *Open question 4.1 asks whether an opt-in `DynError` should exist for prototypes.* |
| Unwinding `try/catch` for bugs | Duffy: "most languages wrongly lump these together"; `catch_unwind` is "not recommended" for try/catch (Rust docs). |
| Exception groups as the default for concurrent failure | PEP 654 needed `except*`, `split` and `subgroup` machinery; Zaken keeps typed per-child outcomes instead (§3.1). |
| Chained `From`/`Into` search | Buk rule: one visible step keeps the selected conversion explainable. |
| `rethrows` as a keyword | Generic `fails E` subsumes it (SE-0413). |
| General algebraic effects and handlers | Untyped in OCaml 5; one-shot continuations need heap fibers (OCaml manual). Typed versions (Koka, Effekt) are still research-grade for systems code. *Speculation:* Zaken could add them later as a separate feature. |
| Postfix `?` | Prefix `try` reads left-to-right as "this may leave" and matches Midori, Swift and Zig. Go's 2019 `try` was rejected because it "hid control flow in … deeply nested expressions" (go.dev/blog/error-syntax), so Zaken lints a `try` nested deeper than one call argument and suggests a `let`. |
| Option joining failure | `None` is absence, never failure (Buk). `opt.OrFail(e)` converts explicitly. |
| Ignoring a result silently | A `@must_use` value dropped unused is an error; `ignore expr` writes the discard out (Midori, per Duffy, used an explicit `ignore`). |
| Buk's `FaultContext` | `wrap` with inline `cause` plus traces covers its use; one fewer mechanism. |

### 1.5 Interactions

- **Ownership on error paths.** A value moved *into* a call stays the callee's property even if the call fails. The callee drops it by its infallible cleanup, unless the error type *returns* it: `fails SendError[T]` carries the unsent `T` back (Buk: "Retry returns ownership explicitly"). The borrow checker treats each `try` as a CFG edge to the function exit, so a value moved before the `try` is dead on both edges. A value conditionally moved is dropped by flags only on the edge where it is still owned. `errdefer` closures may observe locals but may not move from them.
- **Cleanup.** Rule C. `defer` and `use` run LIFO on `fail`, `panic` and cancellation. `errdefer` runs on `fail` only. Whether it also runs on cancellation is open question 4.2; the recommendation is no, because cancellation is not failure.
- **Async.** `await` and `try` stay separate: `try await op` awaits first and then propagates. Kristoff recommends keeping `await` apart from `try` so that "futures must be awaited or canceled" and are not leaked (kristoff.it). Buk's `Operation[Result[T,E]]` makes the same choice. A suspended frame holds its trace ring.
- **Generics.** A failure parameter `E` is an ordinary type parameter with `Never` as the bottom. Monomorphisation erases the failure edge entirely when `E = Never`. A generic body is checked as potentially failing (Buk rule), so an instantiation never adds a redundant-`try` warning.

### 1.6 Diagnostics an agent sees

Model these on Buk SEM416/CAN019: one primary span, the callee's contract, every way out, and a machine-applicable fix.

```
error[Z0416]: failure of `OpenFile` is not handled
  --> src/config.zk:7:16
   |
 7 |     use file = OpenFile(path);
   |                ^^^^^^^^^^^^^^ can fail with `IoError`
   |
   = note: `LoadConfig` declares `fails ConfigError | AllocError`;
           `IoError -> ConfigError` via derived `From` (ConfigError.Io)
   = fix (machine-applicable): propagate
         use file = try OpenFile(path);
   = alternatives: handle with `catch { ... }`, keep as data with `attempt`
```

Other required diagnostics:
- Z0417, unreachable `catch` arm ("`OpenFile` cannot fail with `NetError`"; Midori flagged catches of exceptions a callee could not throw, per Duffy).
- Z0418, a set member not convertible, with a fix that adds the `From` variant.
- Z0420, a `@must_finish` value reaching scope end, with a fix that inserts `try v.Finish()`.
- A redundant-`try` warning.

Every diagnostic carries a stable code, a fix-it, and a JSON form (`zaken check --format json`). An agent should never need to read prose to apply the fix.

---

## 2. Concurrency

### 2.1 Comparison matrix

| System | Task representation | Coloring | Structured? | Cancellation | Data-race freedom | Per-task memory | Blocking / FFI | Source |
|---|---|---|---|---|---|---|---|---|
| **Go** | stackful, growable by **copying** (start 2048 B since Go 1.4) | none | no: `go` is unstructured; errgroup is a library | `context` convention | none statically; races on multiword values "can lead to arbitrary memory corruption" | ~2 KiB + growth | cgo switches to a system stack (~160 ns per call, P1364 citing GoOverhead) | go.dev/doc/go1.4; contigstacks doc; go.dev/ref/mem |
| **Go leaks** | | | | | | | goroutine leak profile is an experiment in Go 1.26, "aim to enable … by default in Go 1.27" | tip.golang.org/doc/go1.26 |
| **Rust async** | stackless state machines, `Pin` | yes (`async fn`) | no in std; library executors | **by drop** (futures stop being polled) | `Send`/`Sync` + borrowck | exact frame size | executor-specific `spawn_blocking` (tokio) [recalled, unverified]; io_uring conflicts with drop-cancellation: "the kernel must own the buffer" | without.boats/blog/io-uring; let-futures-be-futures |
| **Rust async closures** | | | | | | | stable in 1.85 (`AsyncFn*`) | blog.rust-lang.org 1.85 |
| **Zig 0.16 `std.Io`** | interface passed as a parameter; `io.async` (may run inline), `io.concurrent` (must be concurrent; can fail `ConcurrencyUnavailable`); `Future.await/cancel`; `Group`; `select` | "colorless" by parameter; commenters say an `Io` parameter is a color (LWN) | `Group` | `cancel` gives `error.Canceled`; `recancel`, `swapCancelProtection`, `checkCancel`; Threaded cancels by signal/EINTR | none | Threaded: OS thread; Evented: stackful | Threaded "feature-complete"; Evented "experimental", stack-switching M:N, no networking; Uring/Kqueue proof of concept; stackless "reintroduce … as a lower level primitive" (proposal) | ziglang.org 0.16 notes; Zig docs master; kristoff.it; LWN 1046084 |
| **Java Loom** | virtual threads; stacks as heap "stack chunk" objects | none | `StructuredTaskScope` (JEP 505, fifth preview, JDK 25; JEP 525 sixth) | interrupt; scope cancels on failure | none (JMM) | small, GC-managed | **pinned** in `synchronized` and native frames | openjdk JEP 444, 505 |
| **Swift** | stackless async functions; `await` marks suspension | yes | task groups; children must finish before the scope exits | cooperative flag; `checkCancellation()` throws `CancellationError`; a group rethrows after cancelling the rest | actors + `Sendable`; SE-0414 regions allow transfer of a disconnected non-Sendable value | frame | n/a | SE-0304; SE-0414 |
| **Kotlin** | stackless (CPS) | `suspend` | yes, by default | `CancellationException` is not failure; a child failure cancels parent and siblings; later failures are *suppressed* | none | small | dispatchers | kotlinlang exception-handling |
| **Trio** | Python coroutines | `async` | **nurseries** ("go statement considered harmful") | cancel scopes, `move_on_after`/`fail_after`, shield, level-triggered | GIL | n/a | threads | vorpus.org; trio docs |
| **OCaml 5 / Eio** | effect-based fibers; heap-allocated growable stack segments | none (direct style) | `Switch` | `Cancelled` at the next switch point; `Cancel.protect` | none | fiber segment | io_uring / posix backends | OCaml manual effects; github eio |
| **Erlang/OTP** | processes with isolated heaps | none | supervision trees | links/exits | no shared memory | small heap | n/a | erlang.org sup_princ |
| **Pony** | actors | none | none | n/a | **reference capabilities** (`iso`/`val`/`tag` are sendable) | small | n/a | tutorial.ponylang.io |
| **Midori** | linked stacks starting at 128 B, growing to 8 KiB chunks | async in types; "await was free" | yes | message-based | isolation | 128 B+ | sync code on pooled stacks | joeduffyblog 2015 asynchronous-everything |
| **Buk** | stackless frames; inferred **Direct/Suspending/Selectable** | colorless *by inference*, explicit `await` at suspension sites (elided when Direct) | Scope/Child, ChildSet, Supervisor; no detached work | structured, diverging, **drain-before-release**; not catchable | Send/Share/Sync/ThreadLocal/NoSuspend/NoSend, derived structurally; scoped relational crossing for borrows | frame | BlockingExecutor; IoBuffer ownership for IOCP/io_uring | async-execution.md; concurrency.md |

#### The constraint that decides the stackful question

Go's contiguous stacks work because "escape analysis must guarantee that pointers to stack data are only passed down the call tree" and the copier uses "a pointer map from the precise GC" (Go contiguous-stacks design doc). P1364 says pointer adjustment is "unfeasible in more traditional languages where it is not possible to freely move objects" (p1364r0.pdf). Zaken has raw pointers, FFI and no GC. **So a stackful Zaken cannot have Go's growable copied stacks.** The options are:

- **Reserved VM plus a guard page.** P1364: "The smallest fiber would consume 8k of virtual memory with only 4k needed to be committed". In practice a task needs a reservation large enough for the deepest call it makes. "If they happen to call a function that requires 500k of stack," the fiber must have it, whereas a stackless frame holds only the locals that live across a suspension, often under 64 bytes.
- **Segmented stacks.** These suffer the hot-split problem (5.4 s vs 1.3 s in Go's test, per the contigstacks doc) and were dropped by Go and Rust.

Other stackful costs from P1364:
- TLS address caching across fiber migration under M:N causes use-after-free;
- "any blocking call completely stops progress" under 1:N;
- the paper's overall recommendation is "DO NOT USE FIBERS!", and SQL Server's abandoned fiber mode is one of its case histories.

Zig's own Evented backend is stackful, and it is still experimental without networking (0.16 notes).

### 2.2 Candidate models

The three candidates differ on two axes. Continuation storage is either stackful (reserved) or stackless (compiler-lowered). The runtime is reached either ambiently, through an explicit parameter, or through inferred execution facts.

| | Storage | How the runtime is reached | `await` |
|---|---|---|---|
| **(A) Stackful tasks** | stackful, reserved VM + guard page, M:N | ambient (a thread-local scheduler) | none (Go-like) |
| **(B) Io-parameter** | stackless lowering of `io` calls, plus a Threaded fallback | explicit `io: Io` parameter (Zig) | method call `f.Await(io)` |
| **(C) Inferred execution, simplified Buk** | stackless frames | inferred Direct/Suspending, entry via `Runtime.Run` | explicit `await` at suspension sites only |

Zig-as-shipped is (stackful or threaded, explicit parameter). (B) here is the stackless variant that Zig has *not* shipped. That is aspirational, and the report says so.

Shared vocabulary for all three:
- `Scope` (a nursery);
- `Child[T, E]`;
- `Channel[T]` (bounded; send moves ownership);
- `Mutex[T]` (owns its data; the guard is a borrow);
- `Send`/`Share` crossing facts derived structurally (Buk concurrency.md).

#### (A) Colorless stackful tasks with structured scopes

Semantics:
- `spawn` inside a `scope` block creates a task with its own reserved stack (default 256 KiB reserved, 8 KiB committed, guard page).
- Blocking-looking calls (`Read`, `Recv`, `Lock`, `Sleep`) park the task on the M:N scheduler, with a netpoller (epoll, kqueue, IOCP) underneath.
- No `await` anywhere.
- Cancellation is delivered at park points. It runs only cleanup and is not catchable.
- Borrowing: stacks never move, so a pointer into a task's stack stays valid across a park. Scoped children may borrow from the parent's frame because the scope joins before it returns (Rust scoped-threads style).

```zaken-draft
// fan-out / fan-in
func FetchAll(urls: Slice[Url]): List[Page] fails NetError
{
    return try scope s {
        let kids = urls.Map(|u| s.spawn(|| try Fetch(u)));   // a child borrows `u` from the parent: allowed
        kids.Map(|k| try k.Join())                           // the first failure cancels the siblings (§3.1)
    };
}
// timeout
let page = Fetch(u) within 2.seconds;        // returns Option[Page] (None = timed out); the child is cancelled and drained
// cancellation
scope s { let h = s.spawn(|| Crawl(site)); WaitForStop(); h.Cancel(); }   // the scope drains h before exiting
// server accept loop
func Serve(l: Listener): void fails NetError
{
    scope s { loop { let c = try l.Accept(); s.spawn(|| Handle(take c) catch { e => Log(e) }); } }
}
// CPU-parallel map
let hashes = scope s { chunks.Map(|c| s.spawnOn(Pool.Cpu, || Hash(c))).Map(|k| k.Join()) };
// shared state with a mutex
let counter = Mutex[u64].New(0);
scope s { for _ in 0..8 { s.spawn(|| { counter.Lock().value += 1; }); } }  // guard dropped at the block end
// channel pipeline
let (tx, rx) = Channel[Line].Bounded(64);
scope s { s.spawn(|| { for l in Read(f) { tx.Send(take l); } tx.Close(); }); for l in rx { Print(l); } }
// blocking FFI call
let digest = Blocking.Run(|| libsodium_hash(buf));  // runs on a big-stack OS thread; the task parks
```

Costs:
- *Runtime size:* scheduler, netpoller, stack allocator and timer wheel. Guess for Go-like scope: 50–150 KB **[Speculation]**.
- *Per task:* at least 8 KiB of virtual memory and 4 KiB committed (P1364). A realistic reservation to survive FFI and deep recursion is 64 KiB–1 MiB of VM.
- *FFI:* every foreign call must either switch to a system stack (Go pays ~160 ns, per P1364) or trust that the reserve is big enough. TLS used by C libraries breaks under migration (P1364).
- *Embedded/WASM:* WASM has no stack switching unless the stack-switching proposal lands [recalled, unverified]. Kristoff notes green threads exclude WASM. Small MCUs lack an MMU for guard pages.
- *Compiler complexity:* lowest of the three. Ordinary codegen, plus stack probes and safe-point metadata for cancellation.
- *Ease:* highest, the Go experience. Java chose the same model, but pins on native frames (JEP 444).

#### (B) Io-parameter colorless design with stackless lowering

Semantics:
- Any function that does IO or waits takes `io: Io`, an interface value as Zig's `Allocator` is.
- `io.Async(f)` returns a `Future[T, E]`. `fut.Await(io)` and `fut.Cancel(io)` are idempotent.
- `io.Concurrent(f)` demands true concurrency and `fails ConcurrencyUnavailable` (Zig 0.16).
- Implementations: `Io.Threaded` (OS threads; Async may run inline) and `Io.Evented` (stackless). For Evented, the compiler *specializes* every function reachable with an evented `Io` into a state machine. This is the design Zig plans but has not shipped.
- Cancellation surfaces as a typed `Canceled` failure, which is Zig's choice. (A Zaken variant could make it diverging instead.)

```zaken-draft
// fan-out / fan-in
func FetchAll(io: Io, urls: Slice[Url]): List[Page] fails NetError | Canceled
{
    var g = io.Group();
    defer g.CancelAll(io);
    let futs = urls.Map(|u| g.Async(io, || try Fetch(io, u)));
    return futs.Map(|f| try f.Await(io));
}
// timeout
let page = try io.WithTimeout(2.seconds, || try Fetch(io, u));   // fails Timeout
// cancellation
let f = io.Async(|| try Crawl(io, site)); defer f.Cancel(io) catch {};   // Kristoff's idiom
// server accept loop (needs io.Concurrent, or the accept loop starves)
loop { let c = try l.Accept(io); _ = try io.Concurrent(|| Handle(io, take c)); }
// CPU-parallel map
let hs = chunks.Map(|c| try io.Concurrent(|| Hash(c))).Map(|f| f.Await(io));
// shared state
let m = Mutex[u64].New(0); m.Lock(io).value += 1;                // the lock takes io: it may suspend
// channel pipeline
let q = io.Queue[Line](64); _ = io.Concurrent(|| Produce(io, q)); try for l in q.Drain(io) { Print(l); }
// blocking FFI call
let d = try io.Concurrent(|| libsodium_hash(buf)).Await(io);     // Threaded: a thread. Evented: needs a pool
```

Costs:
- *Runtime:* none mandatory. `Io.Threaded` is a thin layer over OS threads.
- *Per task:* Threaded uses an OS thread. Evented-stackless needs only the frame.
- *Ergonomics:* the `io` parameter threads through every call chain. LWN calls the style "a bit more verbose", and commenters say the parameter is itself a color. Choosing `Async` where `Concurrent` is needed "is a bug the design doesn't catch" (LWN; Kristoff's server/client example).
- *Compiler complexity for the stackless lowering:* high and unproven. Every function that receives an `Io` must be compiled twice or behind a vtable, and frame sizes must be computed across indirect calls. Zig requires a special calling convention and plans this as "a lower level primitive" (Zig docs master). Zig's vtable `Io` also relies on guaranteed devirtualization when only one implementation exists (kristoff.it).
- *Embedded:* excellent. Pass `Io.Blocking`, or a custom `Io` for an RTOS.
- *Data-race safety:* not provided by the design. Zaken would add Send/Share checks on `Async`/`Concurrent` closures.

#### (C) Inferred execution, simplified Buk

Semantics:
- **Two** execution classes, Direct and Suspending, inferred bottom-up (drop Selectable).
- `await` is required at each call that can suspend and is elided where the callee is Direct for these type arguments (Buk D2).
- Frames are stackless. The compiler computes each Suspending frame and allocates it in the parent frame, or in the scope's region for spawned children.
- `Main` is Direct. `Runtime.Run(storage, || …)` enters the suspending world.
- Function-pointer types carry `suspends`. This is the one honest place where "color" remains visible.
- **Generic templates.** Inside a generic body, a call whose class depends on a type parameter (for example `f(x)` with `f: func(T): U fails E`) is unresolved until specialization. That state is what Buk calls Selectable. Zaken does not keep it as a third published class. Such calls are written with `await`, and a specialization in which the callee turns out Direct erases the `await` and its frame at no cost (Buk: "A Direct specialization erases await"). No redundancy warning is given in templates. `await` is elided only where the class is known in the template itself. So Selectable survives as an internal compiler state, not as a contract or source keyword.
- Cancellation is diverging, uncatchable, and exits at suspension points. Requests are followed by drain (Buk).
- Kept from Buk: `Scope`/`Child`, cancel-and-drain, two-way `Select` and `Operation`/IoBuffer ownership for completion IO.
- Cut from Buk: Selectable as a published class (it stays an internal template state), Supervisor, ChildSet, DrainSet/DeferTo/TwoAndDrain, `Any` N-way select (a channel replaces it), RuntimeHost provider configuration, ThreadLocal-across-suspension guarantees.

```zaken-draft
// fan-out / fan-in
func FetchAll(urls: Slice[Url]): List[Page] fails NetError
{
    return try await Scope.Run(|s| {
        let kids = urls.Map(|u| s.Spawn(|| try await Fetch(u)));
        kids.Map(|k| try await k.Join())
    });
}
// timeout
let page: Option[Page] = await Fetch(u).Within(2.seconds);   // a timed-out child is cancelled and drained
// cancellation
await Scope.Run(|s| { let h = s.Spawn(|| await Crawl(site)); await stop.Wait(); h.Cancel(); });
// server accept loop
func Serve(l: Listener): void fails NetError
{
    await Scope.Run(|s| loop {
        let c = try await l.Accept();
        s.Spawn(|| await Handle(take c) catch { e => Log(e) });
    });
}
// CPU-parallel map (Direct work placed on worker lanes)
let hs = await Scope.Run(|s| chunks.Map(|c| s.SpawnOn(Lane.Cpu, || Hash(c))).Map(|k| await k.Join()));
// shared state with a mutex
let m = Mutex[u64].New(0);
{ let g = m.Lock(); g.value += 1; }           // default Mutex: Direct lock with a short critical section; its guard is NoSuspend,
                                              // so holding it across any `await` is a compile error (fix: end the block, or use AsyncMutex)
{ let g = await am.Lock(); await Log(g.value); }  // AsyncMutex: a suspending lock whose guard may cross `await`
// channel pipeline
let (tx, rx) = Channel[Line].Bounded(64);
await Scope.Run(|s| { s.Spawn(|| await Produce(take tx)); await for l in rx { Print(l); } });
// blocking FFI call
let d = try await Blocking.Run(|| libsodium_hash(buf));   // BlockingExecutor; the result is data
```

Costs:
- *Runtime:* optional. Direct code erases all frame and scheduler machinery (Buk). Embedded code can run Suspending code with a single-threaded `Runtime.Run` over a fixed region.
- *Per task:* the exact frame size, typically tens to hundreds of bytes (P1364's <64 B observation for stackless frames).
- *FFI:* calls run on the real thread stack, with no switching and no TLS hazard (P1364: "This problem does not occur in stackless coroutines").
- *Borrowing:* the compiler knows every suspension point. That makes it possible to prove that a borrow live across an `await` points into stable frame or region storage, and to reject lock guards and `NoSuspend` values across `await`. Rust needs `Pin` for this; Buk does it with frame-slot facts and no user syntax.
- *Compiler complexity:* the highest.
  - Execution inference over generics: a call's class depends on type arguments.
  - Frame layout for recursion: a recursive Suspending call needs an explicit boxed frame.
  - Separate compilation: `.bki` must publish execution facts.
  - Debugger and trace support for frames.

  Buk's sprint plan shows the scale: eight sprints from a verification foundation to an integration dogfood (async-sprint-plan.md §2), about 18,750 words of Std runtime design (runtime-async.md + runtime-machinery.md). The cuts above should remove roughly half **[Interpretation]**.
- *Ease:* below (A) because of the `await` token, comparable to Swift and Kotlin, and above (B) because there is no `io` threading.

### 2.3 Recommendation

**Choose (C), simplified, and stage the runtime as Zig did.**

Why (C) beats (A) for Zaken, in decreasing weight:
1. **Raw pointers and FFI.** Zaken cannot copy stacks (contigstacks; P1364), so (A) pays for reserved stacks on every task and for a stack switch, or a gamble, on every FFI call. Rust removed green threads for the same reason (without.boats; P1364 [RustNoGreen]).
2. **No mandatory runtime.** Embedded and WASM are first-class for (C) and impossible or degraded for (A).
3. **Visible suspension pays for itself.** It makes cancellation exits, lock-across-await and `NoSuspend` checkable statically. Boats: blocking functions being "indistinguishable from normal functions" is the real hazard. Midori: "Async could cost something, but await was free."
4. **Memory per task.** Frames are hundreds of bytes; stackful tasks need at least 8 KiB.

Why (C) beats (B):
- no `io` parameter threading;
- no Async/Concurrent misuse class (in (C) `Spawn` always means concurrent);
- data-race checks attach to `Spawn`.

(B)'s great virtue, an implementation chosen by the caller, is kept as a *runtime interface* behind `Runtime.Run(storage, impl)`, not as a parameter on every function.

**How (C) gets close to Go-easy:**
- No coloring in signatures. Execution is inferred, and only function-pointer types say `suspends`.
- `await` is elided wherever the callee is Direct.
- A one-line `Scope.Run`. Spawn always takes a closure.
- Bounded channels by default.
- `Within(duration)` for timeouts.
- Blocking FFI is explicit (`Blocking.Run`) and diagnosed. A direct call to an `extern` marked `@blocking` from Suspending code is a warning with a fix.
- The diagnostic for a forgotten `await` says exactly where suspension happens.

**Staging.**
- Runtime 1: `Runtime.Threaded`. Each spawned child gets an OS-thread-pool worker, IO is blocking syscalls and cancellation uses EINTR, mirroring Zig `Io.Threaded`, the only Zig backend called "feature-complete". The compiler-lowered frames are still produced, so the language semantics are final from day one.
- Runtime 2: `Runtime.Evented` over IOCP/io_uring with IoBuffer ownership (boats: "the kernel must own the buffer"). Buk's Operation design already does this.

**Cost summary**

| | (A) stackful | (B) Io-param stackless | (C) inferred, simplified |
|---|---|---|---|
| Runtime size | mandatory scheduler + netpoller (~50–150 KB, speculative) | none mandatory | none mandatory; Threaded runtime is small |
| Per-task memory | ≥ 8 KiB VM / 4 KiB committed; realistic 64 KiB–1 MiB VM reserve | frame (Evented) or OS thread (Threaded) | frame (tens–hundreds of bytes) |
| FFI | stack switch (~160 ns in Go) or overflow risk; TLS hazards | native stack | native stack |
| Compiler complexity | low | high and unproven (Zig has not shipped it) | highest; Buk's design exists, minus the cuts |
| Embedded / WASM | poor / blocked | excellent | excellent |
| Source ergonomics | best (no await) | worst (`io` everywhere; async/concurrent trap) | good (await at suspension points only) |
| Static race and lock safety at suspension | weak (parks are invisible) | weak | strong |

---

## 3. How errors and concurrency compose

### 3.1 Error propagation out of scopes

Policy options, with sources:

| Policy | Who uses it |
|---|---|
| First failure wins, siblings cancelled | JEP 505 `open()`; errgroup `WithContext` + `Wait` returns the first non-nil error; Swift task groups rethrow after cancelling the rest (SE-0304) |
| First failure + later failures *suppressed* | Kotlin |
| Group of all failures | Trio `strict_exception_groups=True` by default; PEP 654 |
| Typed per-child outcome | Buk `Child[T,E]` |
| One-way supervision | Kotlin `supervisorScope`; OTP restart strategies |

**Zaken rule:**
- **S1.** `Scope.Run(body)` has failure type `E_body | E_children`. The children's failure types join as a set, so typed precision is kept.
- **S2.** The first failure to *complete* (by time) is the scope's failure. The scope cancels the remaining children and drains them, and only then does `Run` propagate. Later failures are counted on the trace ring ("+n suppressed"), not kept as values, so no allocation is needed.
- **S3.** To keep every outcome, use `attempt` per child: `s.Spawn(|| attempt Fetch(u))` returns `Child[Result[Page, NetError], Never]`, and the scope never fails.
- **S4.** Supervision (restart) is a library over S3, not a language construct.
- **S5.** A child `panic` terminates the process. Under `Scope.Isolate()` (servers) it becomes `Panicked(report)` data on that child instead.

Exception groups are rejected. They erase typing, and PEP 654 had to invent `except*`.

```zaken-draft
func Mirror(a: Url, b: Url): (Page, Page) fails NetError | DiskError
{
    return try await Scope.Run(|s| {
        let x = s.Spawn(|| try await Fetch(a));      // fails NetError
        let y = s.Spawn(|| try await Load(b));       // fails DiskError
        (try await x.Join(), try await y.Join())     // the first failure cancels the other and drains, then propagates
    });
}
```

### 3.2 Cancellation vs failure

There are two coherent positions:

| | Cancellation as diverging control (Buk, Kotlin, Trio, recommended) | Cancellation as an error value (Zig 0.16) |
|---|---|---|
| Catchable? | no; only cleanup runs | yes, `error.Canceled` in the set |
| Risk | none of swallowing it | code catches `Canceled` and continues; needs `recancel` |
| Signature noise | none | `Canceled` appears in every set |
| Protection | `Shield` block (Trio `shield=True`; Eio `Cancel.protect`) | `swapCancelProtection` |
| CPU loops | `Checkpoint()` (Trio checkpoints; Zig `checkCancel`) | `io.checkCancel` |

**Zaken:** diverging and level-triggered (Trio). Once a scope is cancelled, every later suspension inside it exits again. Timeouts turn the cancellation into *data* at the boundary that requested it: `Within(d)` returns `Option[T]`, and `WithinOrFail(d)` fails with a typed `Timeout`. Inside the body, a timeout is indistinguishable from any other cancellation.

### 3.3 Cleanup on cancellation

- On cancellation, `defer` and `use` cleanup run LIFO. `errdefer` does not run (cancellation is not failure). `Finish` is never called implicitly (Rule C).
- **Drain before release** (Buk). A pending IO operation that owns a buffer is cancel-requested and *waited for* before its frame and buffer are released. This is the io_uring/IOCP soundness condition (without.boats/blog/io-uring). A scope exit therefore always blocks until its children have drained, so cancellation latency is bounded by the drain time.
- A value that must not be dropped silently (`@must_finish`) and is live at a suspension point must be registered for cancellation cleanup, or the compiler rejects it (Buk EI-CANCEL-MUSTDROP). This is where explicit `await` earns its keep.
- Failure during cleanup on cancellation is impossible (Rule C).

---

## 4. Open questions and the experiments that settle them

| # | Question | Recommended default | Experiment that settles it |
|---|---|---|---|
| 4.1 | Should apps get an erased `DynError` (one pointer, allocator-backed) for prototyping? | No at first; revisit after the flagship | Port two mid-size CLI tools (Rust originals that use `anyhow`) to Zaken with nominal `AppError` + `wrap`. Count lines of error plumbing per 1 kLOC against the Rust originals; adopt `DynError` if the excess is above ~30%. |
| 4.2 | Does `errdefer` run on cancellation? | No | Corpus of 20 resource-acquisition patterns (temp files, partial writes, transactions). Check which need cleanup on cancel that is not already plain `defer`. |
| 4.3 | Trace ring size and release default | 32 entries; off in release | Measure code size and runtime on a compiler-sized program with traces on vs off. Zig claims near-zero; verify on LLVM codegen. |
| 4.4 | Does `wrap` with inline `cause` blow up error sizes? | Inline; lint above 128 B | Census error-type sizes in a 50 kLOC port. Flag chains over 128 B and test `Box` cause variants. |
| 4.5 | Can (C)'s execution inference stay fast and incremental with generics? | Yes, as with Buk's query architecture | Prototype inference on Buk's existing MIR. Measure re-inference cost after a one-body edit on a 100 kLOC corpus. |
| 4.6 | Is explicit `await` an adoption barrier vs Go? | Keep | A/B usability study with 10 developers and with agents. Same tasks (fan-out, pipeline, server) in (C) and in an (A) prototype on the Threaded runtime. Measure completion time, defects, and the agent's first-compile success rate. |
| 4.7 | Is first-completed-failure fair enough, or do users need deterministic "first spawned" order? | First completed | Reproducibility test under a deterministic-scheduler runtime (`runtime-test`): run 1,000 seeds and check that failure reports are stable once the seed is fixed. |
| 4.8 | Recursive Suspending functions: require explicit `Box` frames, or auto-box with a warning? | Explicit, with a fix-it | Count recursive async functions in a real server port (e.g. Beacon). |
| 4.9 | Blocking-call detection: which externs are `@blocking`? | Treaty annotation + lint | Instrument Runtime.Threaded vs Evented on the Beacon dogfood. Find calls that stall a lane for over 1 ms. |
| 4.10 | Does Swift-style region transfer (SE-0414) beat Buk's structural Send for channel sends of non-Send graphs? | Start with structural Send + moves | Port three producer/consumer programs; count the forced copies that region analysis would have avoided. |

---

## 5. Key distinctions (fact / interpretation / speculation)

- **Fact.** Go stopped pursuing error syntax changes (3 June 2025). Zig 0.16's Evented Io is experimental and stackful, and stackless is still a proposal. JEP 505 is a fifth preview in JDK 25, followed by JEP 525. Go 1.26's leak profile is an experiment. P1364 recommends against fibers. P0709 records LEWG votes for fail-fast OOM.
- **Interpretation.** Zaken's error model is Midori lineage. (C) removes about half of Buk's async surface. The `await` token is the price of static cancellation safety.
- **Speculation.** Runtime size figures for (A). The usability gap of `await` (experiment 4.6 tests it).

## 6. Sources opened this session

1. Joe Duffy, The Error Model — https://joeduffyblog.com/2016/02/07/the-error-model/
2. Joe Duffy, Asynchronous Everything — https://joeduffyblog.com/2015/11/19/asynchronous-everything/
3. Go blog, error syntax (2025) — https://go.dev/blog/error-syntax
4. Go blog, Go 1.13 errors — https://go.dev/blog/go1.13-errors
5. Go memory model — https://go.dev/ref/mem
6. Go 1.4 release notes — https://go.dev/doc/go1.4
7. Go contiguous stacks design — https://docs.google.com/document/d/1wAaf1rYoM4S4gtnPh0zOlGzWtrZFQ5suE8qr2sD8uWQ/pub
8. Go 1.26 release notes — https://tip.golang.org/doc/go1.26
9. errgroup — https://pkg.go.dev/golang.org/x/sync/errgroup
10. Zig language reference (master) — https://ziglang.org/documentation/master/
11. Zig 0.16.0 release notes — https://ziglang.org/download/0.16.0/release-notes.html
12. Loris Cro, Zig's new async I/O — https://kristoff.it/blog/zig-new-async-io/
13. LWN, Zig's new async I/O (Dec 2025) — https://lwn.net/Articles/1046084
14. Rust book ch09-02 — https://doc.rust-lang.org/book/ch09-02-recoverable-errors-with-result.html
15. Rust `catch_unwind` — https://doc.rust-lang.org/std/panic/fn.catch_unwind.html
16. Rust try blocks (unstable book) — https://doc.rust-lang.org/beta/unstable-book/language-features/try-blocks.html
17. anyhow — https://docs.rs/anyhow/latest/anyhow/
18. Rust 1.85 (async closures) — https://blog.rust-lang.org/2025/02/20/Rust-1.85.0/
19. without.boats, Let futures be futures — https://without.boats/blog/let-futures-be-futures/
20. without.boats, io_uring — https://without.boats/blog/io-uring/
21. SE-0413 typed throws — https://github.com/swiftlang/swift-evolution/blob/main/proposals/0413-typed-throws.md
22. SE-0304 structured concurrency — https://github.com/swiftlang/swift-evolution/blob/main/proposals/0304-structured-concurrency.md
23. SE-0414 region-based isolation — https://github.com/swiftlang/swift-evolution/blob/main/proposals/0414-region-based-isolation.md
24. Herb Sutter, P0709R4 — https://www.open-std.org/jtc1/sc22/wg21/docs/papers/2019/p0709r4.pdf
25. Gor Nishanov, P1364R0 Fibers under the magnifying glass — https://www.open-std.org/jtc1/sc22/wg21/docs/papers/2018/p1364r0.pdf
26. N. J. Smith, Notes on structured concurrency — https://vorpus.org/blog/notes-on-structured-concurrency-or-go-statement-considered-harmful/
27. Trio core reference — https://trio.readthedocs.io/en/stable/reference-core.html
28. PEP 654 exception groups — https://peps.python.org/pep-0654/
29. JEP 444 virtual threads — https://openjdk.org/jeps/444
30. JEP 505 structured concurrency — https://openjdk.org/jeps/505
31. Kotlin coroutine exceptions — https://kotlinlang.org/docs/exception-handling.html
32. OCaml 5.3 effects — https://ocaml.org/manual/5.3/effects.html
33. Eio — https://github.com/ocaml-multicore/eio
34. Effekt tour (effects) — https://effekt-lang.org/tour/effects
35. Effects as Capabilities (OOPSLA'20) — https://pl.cs.uni-tuebingen.de/publications/brachthaeuser20effects/
36. Roc mini-tutorial — https://github.com/roc-lang/roc/blob/main/docs/mini-tutorial-new-compiler.md
37. Odin overview — https://odin-lang.org/docs/overview/
38. Hare introduction — https://harelang.org/tutorials/introduction
39. Austral spec — https://austral-lang.org/spec/spec.html
40. Erlang supervisor principles — https://www.erlang.org/doc/system/sup_princ.html
41. Pony reference capabilities — https://tutorial.ponylang.io/reference-capabilities/reference-capabilities.html
42. Nystrom, What color is your function — https://journal.stuffwithstuff.com/2015/02/01/what-color-is-your-function/

Not verified: Koka effect-row signatures (book fetch unreadable) [recalled]; C#/Java exception details [recalled]; Zig `errdefer |err|` [recalled]; SE-0430 `sending` (search snippets only); the Zig 0.16 release date (14 April 2026, secondary source only); WASM stack-switching status [recalled].
