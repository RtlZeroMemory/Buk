# 15. Edge cases, failure analysis and risks

This chapter collects the cases most likely to break the design, the
semantic ambiguities found while writing it, and the architectural risks.
Memory hard cases H1–H23 are in [04-memory](04-memory.md) §4.11, and they are
not repeated here.

## 15.1 Difficult programs

### Mutating a map while holding a value from it

```zaken
// Zaken proposal
let price = prices.Get("apple")!          // a view of a map value: borrows `prices`
prices.Insert("pear", 3)                  // ZK0120: exclusive access while `price` is live
Use(price)
```

**Verdict: rejected.** This is the same class as iterator invalidation: a map
insert can rehash and move values. Possible fixes:
- copy the value (`let price = prices.Get("apple")!.Clone()`);
- reorder the code;
- for `Copy` values, `prices.GetCopy("apple")`.

### Returning a view from a function that also allocates

```zaken
// Zaken proposal
export func Normalize(text: str, in alloc): str { … }
```

`text` is the only parameter that can hold storage, because the allocator is a
handle, not storage ([04](04-memory.md) §4.6). So by E3 the result depends on
`text`. If the body returns a new `String` it built in `alloc`, the body check
fails: the result is not a view of `text`. The fix is to return `String`. The
signature then says the truth: borrowed or owned, never "maybe". Functions that
want copy-on-write return `Cow[str]`, a Std view enum with a borrowed and an
owned case, with an explicit `from(text)`. Text that is either static or owned,
Rust's `Cow<'static, str>`, is Std's `text.StaticOrString`: an owned enum of
`static str` or `String`, which an owned struct may hold (D-38, D-72).

### A struct that wants to borrow two unrelated things

```zaken
// Zaken proposal — one dependency set per view value
view struct Renderer {
    out: change []byte          // borrowed from the frame buffer
    glyphs: view GlyphCache     // borrowed from the cache
}
```

**Verdict: accepted.** Both borrows are in the one dependency set. Because it
contains a `change` view, `Renderer` is move-only. The cost is
precision. While the renderer lives, the frame buffer and the cache are both
borrowed, even where a caller only cared about one. When that matters, pass
the cache as a parameter to each `Render` call instead of storing it.

### A callback registry (an event bus)

```zaken
// Zaken proposal
export struct Bus {
    handlers: List[take (Event) => void]     // owned closures only
}
var count = 0
bus.On((e) => { count += 1 })               // ZK0130: the closure borrows `count`
let shared = Shared.New(Cell.New(0))
let mine = shared.Clone()
bus.On(take (e) => mine.Update((n) => n + 1))   // `take` lambda: owns its captures
```

**Verdict: owned captures only.** This is the most common place where Rust
programmers reach for `Rc<RefCell<…>>`, and Zaken asks for the same answer:
`Shared[Cell[T]]`, or `AtomicShared` across tasks. The diagnostic names both
options.

### Recursive data with sharing (a DOM-like tree with parent pointers)

`Pool[Node]` with `Handle[Node]` for parent and child links. A traversal that
mutates while reading uses two passes, or `GetDisjointMut` on handles. The cost
is a handle check per access.

### Long-lived borrow inside a task loop

```zaken
// Zaken proposal
scope {
    spawn () => { for msg in inbox { cache.Insert(msg.key, msg.value) } }   // change-borrows cache
    spawn () => { for q in queries { Answer(cache.Get(q.key)) } }          // ZK0140: cache is change-borrowed
}
```

**Verdict: rejected**, correctly, because it is a data race. Use `Mutex[Cache]`
or `RwLock[Cache]`, or send queries to the owner task over a channel.

### An `extern` callback that re-enters Zaken

C calls a Zaken function pointer, perhaps from another OS thread. Rules:
- Callbacks are `extern "C" func` declarations with plain, non-view parameter
  types.
- They run on whatever thread C chose, outside any task unless the callback
  enters the runtime explicitly with `task.Enter`.
- A panic in a callback aborts. Nothing unwinds into C.

### Panic inside `Drop`

A panic aborts, so a destructor that panics ends the process. Drops cannot fail
by type (`Drop(take self)` returns `void` with no `fails` clause), so this
happens only for bugs.

### Compile-time evaluation that does not terminate

The step budget turns it into a compile error that names the evaluation and
its call path. Budgets are rechecked on cached results, so tightening a budget
cannot be masked by a warm cache.

## 15.2 Semantic ambiguities found while writing this proposal

| # | Ambiguity | Current resolution | Still open? |
| --- | --- | --- | --- |
| S1 | Does `from(self)` mean "borrows self" or "inherits what self views"? | Decided by the declared kind of `self`'s type: a view struct inherits, an owned type borrows. Inheritance applies only to shared views taken from shared fields or parameters; anything reached through `change` is a reborrow of `self`. Interfaces spell `like(self)` for inherit-only. A view struct that owns non-Copy fields borrows (S14). | No |
| S2 | What is the default dependency when several parameters could back a view? | No default; `from(…)` is required, with an exact fix-it | No |
| S3 | Does a `change` view reached through a look access allow writes? | No: look downgrades | No |
| S4 | Are two results of one call in conflict? | No: they are mutually disjoint and conflict only with their sources | No |
| S5 | How are owned containers of views (`List[str]`) classified? | Generic instances that hold views are view kinds, inheriting from their type arguments; their methods borrow like any view kind's | No |
| S6 | Can a `scope` handle be stored in a struct? | It is a view of the scope, so only in a `view struct` that lives inside the scope | No |
| S7 | Do `const if` arms that name another target's declarations type-check? | Every arm is checked against the interfaces of every target the package declares (D-Q11, D-46) | No |
| S8 | Is `Cancelled` catchable? | Yes, but a wildcard arm that swallows it is an error, and cancellation re-fails at the next blocking call | No |
| S9 | What happens to a `@must_finish` value captured by a task that is cancelled? | Its `Drop` runs on the failure path, like any other value | No |
| S10 | Can a closure's error set be inferred? | Yes, inside its enclosing body only. A closure stored in an owned field must have a declared function type, which includes its error set. | No |
| S11 | What may a callee write into a `change` parameter of a view kind? | Rules W1–W3 ([04-memory](04-memory.md) §4.3) | No |
| S12 | What region does a `scope` borrow cover? | The whole scope: children may borrow only owners declared outside the `scope` expression, and the join runs before the block's own drops | No |
| S13 | Can a `Task` handle outlive its scope? | No: `Task[T, E]` is a view of its scope | No |
| S14 | May a `view struct` own fields, and what does `from(self)` mean then? | Yes (D-36): its owned fields drop with it, and views of them borrow the struct. With owned non-Copy fields, `from(self)` defaults to borrow; a method returning only views of the view fields writes `like(self)` (D-47) | No |
| S15 | Does `list.Push(list.Len())` conflict, since `Push` takes `change self`? | No: two-phase `change` arguments. The exclusive loan activates when the call starts (D-52) | No |

## 15.3 Security considerations

- **Supply chain.**
  - Content-hash locks with a transparency log.
  - `[unsafe] allow` lists, so a dependency that gains `unsafe` code fails the
    build until the root allows it.
  - Build programs cannot reach the network and read only declared inputs.
  - There are no compiled build scripts and no procedural macros
    ([09](09-modules-build.md) §9.6).
- **Compile-time code is hermetic and budgeted**, so a malicious generator
  cannot exfiltrate data or hang the build.
- **Memory safety covers safe code only.** `unsafe` blocks carry reasons that
  `zaken audit` lists. Fuzzing harnesses in Std target parsers and decoders.
- **Denial of service.** The default hasher (foldhash) is fast but not
  DoS-resistant on its own, so `Map` uses a random per-process hash seed and
  iterates in insertion order, which keeps programs deterministic
  (D-Q16). `Map.WithHasher(SipHash)` is documented for untrusted keys.

## 15.4 Performance pitfalls

| Pitfall | Mitigation |
| --- | --- |
| Overflow checks in hot loops | LLVM range analysis; `+%` and `+\|`; `std/core/unchecked` in `unsafe` for audited loops (D-Q9) |
| Bounds checks | Iterators and slices avoid most of them; `GetUnchecked` in `unsafe` |
| Stack reservation per task with very high fan-out | Configurable reservation; a task budget per scope; a stackless optimization later ([07](07-concurrency.md) §7.10) |
| Monomorphization blow-up | Thin generic shells; build-wide deduplication; size reports from `zaken query instances` |
| Generational handle checks in graph-heavy code | Arena views where the static rules fit; batch operations in `Pool` |
| Mutex contention | `RwLock`, sharded maps and channels in Std; contention metrics in `std/log` |

## 15.5 Architectural risks, ranked

| # | Risk | Likelihood | Impact | Mitigation | Detection |
| --- | --- | --- | --- | --- | --- |
| R1 | The view model rejects too many real programs: authors keep hitting "owned structs never hide a borrow" | low–medium | high | Done: the census ([19](19-borrowing-impact.md)) found about 1–2% of types need a rewrite relative to Rust once static views (D-29) and view structs that own fields (D-36) are adopted, and an annotation burden matching Rust's; Std handles; good diagnostics | ZAB family 1; flagship friction logs |
| R2 | The borrow checker is unsound in a corner (view structs, closures, scopes) | medium | very high | Phase 1 gate: semantics table, generated lattice, dynamic oracle, then a mechanized calculus ([04](04-memory.md) §4.13) | The oracle on every accepted program |
| R3 | Stackful tasks cost too much memory or behave badly on Windows | low–medium | medium | Phase 1 runtime prototype with written abandonment criteria; semantics independent of the runtime | The prototype measurements |
| R4 | Rust's own build times slow compiler development | medium | medium | Coarse crates, data-oriented IR, loop budgets; the 50K-line `cargo check` measurement at M0 | `cargo check` time as a gate |
| R5 | Zaken recreates Buk's process overhead | medium | high | Process rules in [11](11-compiler.md) §11.10: evidence out of git, risk-sized review, budgets as gates, generated context files | Monthly measurement of the share of docs-only commits and review rounds per change |
| R6 | Agents write worse Zaken than Rust or Go, because of no training data | high at first | medium | Compact reference (AF-L1), structured diagnostics, ZAB gates | ZAB |
| R7 | Metaprogramming Model B proves too weak, so pressure builds to add staging | low–medium | medium | Census rule: add restricted staging only if more than 2 of about 20 real cases need it (D-Q13: no staging in 1.0) | The census |
| R8 | The language grows feature by feature until it is Buk again | medium | very high | Complexity budgets ([02](02-philosophy.md) §2.4) enforced by checks; the ten-question admission test | The budgets fail the build |
| R9 | Two proposals compete (this one and PR #87), and the owner's decision stalls | — | medium | [14-comparison](14-comparison.md) §14.5 lists the differences that need a decision | — |
