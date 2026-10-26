# 15. Edge cases, failure analysis and risks

This chapter collects the cases most likely to break the design, the
semantic ambiguities found while writing it, and the architectural risks.
Memory hard cases H1–H24 are in [04-memory](04-memory.md) §4.11, and the full
borrow corpus is [design/06](design/06-borrowck.md) §10.1; they are not repeated
here. Every Zaken block below is a corpus case; its first line is its verdict.

## 15.1 Difficult programs

### Mutating a map while holding a value from it

```zaken
// corpus: reject ZK0120
// Zaken proposal
func Demo(change prices: Map[String, int], in alloc) {
    let price = prices.Get("apple")!          // a view of a map value: borrows `prices`
    prices.Insert(String.From("pear"), 3)     // ZK0120: exclusive access while `price` is live
    Use(price)
}
func Use(p: view int) {}                      // a sink: the argument is a use
```

**Verdict: rejected.** This is the same class as iterator invalidation: a map
insert can rehash and move values. Possible fixes:
- copy the value (`let price = prices.Get("apple")!.Clone()`);
- reorder the code;
- for `Copy` values, `prices.GetCopy("apple")`, whose `?V` result takes rule G
  alone and so does not borrow the map (R6, R7; `GetCopy` is declared in [design/12-std](design/12-std.md) §4.3).

### Returning a view from a function that also allocates

```zaken
// corpus: parse
// Zaken proposal
export func Normalize(text: str, in alloc): str { … }
```

The untyped `in alloc` is a dependency source only when the result's type
mentions its allocator type (R5, D-292, 16-memory-control IN-6), and `str` does
not. So by E3 the result depends on `text` alone. If the body returns a view of
a `String` it built in `alloc`, the body check fails (ZK0126): the result is not
a view of `text`. The fix is to return the string, `func Normalize(text: str,
in alloc): String`, whose type is `String[S]` for the slot's allocator type
(IN-4, D-105). The signature then says the truth: borrowed or owned, never
"maybe". Functions that want copy-on-write return `Cow[str]`, a Std view enum
with a borrowed and an owned case. E3 already picks `text`, so it needs no
`from`. Because `Cow[str]` owns a `String` in one case, it is not a builtin
shared view, and a caller that takes a view out of it borrows it (R9). Text that is either static or owned,
Rust's `Cow<'static, str>`, is Std's `text.StaticOrString`: an owned enum of
`static str` or `String`, which an owned struct may hold (D-38, D-72).

### A struct that wants to borrow two unrelated things

```zaken
// corpus: accept
// Zaken proposal — one dependency set per view value
view struct Renderer {
    out: change byte[]          // borrowed from the frame buffer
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
// corpus: reject ZK0130
// Zaken proposal (E15-1)
@local
export struct Bus {                          // `local`: its handlers may capture `Shared` values
    handlers: List[local take (Event) => void]
    export func On(change self, take h: local take (Event) => void) { self.handlers.Push(take h) }
}
func Register(change bus: Bus, in alloc) {
    var count = 0
    bus.On((e) => { count += 1 })            // ZK0130: the closure borrows `count`
    let shared = Shared.New(Cell.New(0))     // `Shared.New` allocates in the forwarded `alloc`
    let mine = shared.Clone()
    bus.On(take (e) => mine.Value().Set(mine.Value().Get() + 1))   // accepted: owns `mine`
}
```

```zaken
// corpus: accept
// Zaken proposal (E15-1, across tasks): a non-`local` bus needs Shareable captures
export struct SharedBus {
    handlers: List[take (Event) => void]
    export func On(change self, take h: take (Event) => void) { self.handlers.Push(take h) }
}
func Register(change bus: SharedBus, in alloc) {
    let hits = AtomicShared.New(Atomic[int].New(0))
    let mine = hits.Clone()
    bus.On(take (e) => { _ = mine.Value().Add(1, .Relaxed) })
}
```

**Verdict: owned captures only.** This is the most common place where Rust
programmers reach for `Rc<RefCell<…>>`, and Zaken asks for the same answer:
`Shared[Cell[T]]` in a `local` registry, or `AtomicShared[Atomic[T]]` across
tasks. `AtomicShared[Cell[T]]` is rejected, because `Cell` is `local` and
`AtomicShared` requires `Shareable`. A `Shared` capture makes the lambda's
function type `local` (R24), which never coerces to `take (Event) => void`
(ZK0132), so the `local` registry spells its field type
`local take (Event) => void`, the `FuncType` spelling of
[design/02](design/02-syntax.md) §4.4. The diagnostic names both options.

### Recursive data with sharing (a DOM-like tree with parent pointers)

`Pool[Node]` with `Handle[Node]` for parent and child links. A traversal that
mutates while reading uses two passes, or `GetDisjointMut` on handles. The cost
is a handle check per access.

### Long-lived borrow inside a task loop

```zaken
// corpus: reject ZK0140
// Zaken proposal (`msg.id` and `msg.count` are `int`s)
scope {
    spawn () => { for msg in inbox { cache.Insert(msg.id, msg.count) } }    // change-borrows cache
    spawn () => { for q in queries { Answer(cache.Get(q.key)) } }          // ZK0140: cache is change-borrowed
}
```

**Verdict: rejected**, correctly, because it is a data race. Use `Mutex[Cache]`
or `RwLock[Cache]`, or send queries to the owner task over a channel.

### An `extern` callback that re-enters Zaken

C calls a Zaken function pointer, perhaps from another OS thread. Rules
(D-83, [design/15](design/15-ffi-unsafe.md)):
- A C function pointer has the type `extern "C" (A) => R`, with plain, non-view
  parameter types. An `extern "C" func` converts to it, and a Zaken `take`
  lambda becomes one through `ffi.Callback`, a trampoline plus a context
  pointer.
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
| S1 | Does `from(self)` mean "borrows self" or "inherits what self views"? | It borrows, and so does the default for every receiver, view struct or owned (D-111). `like(self)` declares inherit; it covers only views copied out of shared view fields, and anything reached through a `change` field is a reborrow of `self`. | No |
| S2 | What is the default dependency when several parameters could back a view? | No default; `from(…)` is required, with an exact fix-it | No |
| S3 | Does a `change` view reached through a look access allow writes? | No: look downgrades | No |
| S4 | Are two results of one call in conflict? | Shared results never conflict with each other. Exclusive results of one call are mutually disjoint, and conflict only with their source (R19) | No |
| S5 | How are owned containers of views (`List[str]`) classified? | Generic instances that hold views are view kinds, inheriting from their type arguments; their methods borrow like any view kind's | No |
| S6 | Can a `scope` handle be stored in a struct? | It is a view of the scope, so only in a `view struct` that lives inside the scope | No |
| S7 | Do `const if` arms that name another target's declarations type-check? | Every arm is checked against the interfaces of every target the package declares (D-Q11, D-46) | No |
| S8 | Is `Cancelled` catchable? | Yes, but a wildcard arm that swallows it is an error, and cancellation re-fails at the next blocking call | No |
| S9 | What happens to a `@must_finish` value captured by a task that is cancelled? | Its `Drop` runs on the failure path, like any other value | No |
| S10 | Can a closure's error set be inferred? | Yes, inside its enclosing body only. A closure stored in an owned field must have a declared function type, which includes its error set. | No |
| S11 | What may a callee write into a `change` parameter of a view kind? | Rules W1–W3 ([04-memory](04-memory.md) §4.3) | No |
| S12 | What region does a `scope` borrow cover? | The whole scope: children may borrow only owners declared outside the `scope` expression, and the join runs before the block's own drops | No |
| S13 | Can a `Task` handle outlive its scope? | No: `Task[T, E]` is a view of its scope | No |
| S14 | May a `view struct` own fields, and what does `from(self)` mean then? | Yes (D-36): its owned fields drop with it, and views of them borrow the struct. `from(self)` borrows whatever the fields are, so adding a field changes no caller; a method returning only views of the view fields writes `like(self)` (D-111) | No |
| S15 | Does `list.Push(list.Len())` conflict, since `Push` takes `change self`? | No: two-phase `change` arguments. The exclusive loan activates when the call starts (D-52), and the other arguments' loans are live then, so `AppendAll(change xs, xs.AsSlice())` does conflict | No |
| S16 | In what order are operands evaluated? | Left to right, receiver first; a `change` argument activates after all of them (D-290) | No |
| S17 | How do array suffixes compose with `?`, `change` and `static`? | Postfix suffixes bind tighter than prefix operators: `?T[N]` is an optional array, `(change T)[K]` an array of exclusive views (D-103) | No |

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
| R1 | The view model rejects too many real programs: authors keep hitting "owned structs never hide a borrow" | low–medium | high | Partly measured: the census ([19](19-borrowing-impact.md)) counted Rust type declarations only. About 17 of 7,600 (0.2%; bevy is 4,291 of them) need more than a keyword after D-29 and D-36. Bodies, call sites, placement, GUI, graphs and caches are unmeasured (D-120). Std handles; diagnostics; the restructuring catalogue of 04 §4.9 | The parsed census audit before M2 (research/09 §6); ZAB family 1; flagship friction logs |
| R2 | The borrow checker is unsound in a corner (view structs, closures, scopes) | medium | very high | Phase 1 gate: semantics table, generated lattice, dynamic oracle, then a mechanized calculus ([04](04-memory.md) §4.13) | The oracle on every accepted program |
| R3 | Stackful tasks cost too much memory or behave badly on Windows | low–medium | medium | Phase 1 runtime prototype with written abandonment criteria; semantics independent of the runtime | The prototype measurements |
| R4 | Rust's own build times slow compiler development | medium | medium | Coarse crates, data-oriented IR, loop budgets; the 50K-line `cargo check` measurement at M0 | `cargo check` time as a gate |
| R5 | Zaken recreates Buk's process overhead | medium | high | Process rules in [11](11-compiler.md) §11.10: evidence out of git, risk-sized review, budgets as gates, generated context files | Monthly measurement of the share of docs-only commits and review rounds per change |
| R6 | Agents write worse Zaken than Rust or Go, because of no training data | high at first | medium | Compact reference (AF-L1), structured diagnostics, ZAB gates | ZAB |
| R7 | Type construction and collectors (D-95, D-106) cost more build time than the targets allow, on clean builds or on the edit that registers an item | medium | medium | Constructed types are checked once at their definition; collector sections are hashed separately, so a registration re-runs only the collector and its consumers; compile-time budgets per package (M-8). D-Q13 stays: no staging in 1.0 | M5 collector invalidation scenario; clean-build targets with type construction in the E-suite |
| R8 | The language grows feature by feature until it is Buk again | medium | very high | Complexity budgets ([02](02-philosophy.md) §2.4) enforced by checks; the ten-question admission test | The budgets fail the build |
