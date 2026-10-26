# 4. Memory safety and borrow checking

**Decision.** Zaken combines three elements:
- **value semantics with Buk's three passing modes**;
- **non-escaping views whose dependencies are declared or defaulted from the
  signature**;
- **runtime-checked handles in the standard library** for what the static rules
  cannot express.

The compiler infers everything inside a function body. It infers nothing across
a function boundary. This is model M-B with M-C as the escape hatch in
[research/04-ext-memory.md](research/04-ext-memory.md). That model was chosen
over a Buk-like model with inferred boundary facts (M-A) for one reason: where
a function's borrow contract comes from.

Status: Zaken proposal. No soundness is claimed; §4.13 states the basis and the
prototype that must pass before any production compiler code is written.

## 4.1 The model in one page

| Concept | Rule | Static or dynamic |
| --- | --- | --- |
| Ownership | Every value has one owner: a variable, a field, an element or a task. Owners drop their values on every exit. | static |
| Modes | Parameters are look (default), `change` or `take`. The call site writes `change` and `take`. | static |
| Moves | A named non-Copy value moves only with `take`, except in `return`. Use after move is an error. | static |
| Views | `[]T`, `str`, `view struct`s, lambdas that borrow, and generic instances that hold any of these. Views refer to storage owned elsewhere. | static |
| View boundaries | A returned view depends on parameters chosen by a signature-only default, or on an explicit `from(...)` | static, signature-local |
| View bodies | Each view value carries the set of places it borrows. Conflicting access while it lives is rejected. | static, flow-sensitive, per function |
| Containment | Views live only in locals, parameters and other views. They never live in owned structs, globals, escaping lambdas or tasks outside a `scope`. | static |
| Bounds, overflow | Checked on every access and every operation | dynamic (trap) |
| Arena-backed containers outliving their arena | Counted handle on the arena | dynamic (abort) |
| Graphs, caches, parent links | `Pool[T]` + generational `Handle[T]`, `Shared[T]`, `Weak[T]` | dynamic (checked) |
| Interior mutability | `Cell[T]` (copy in and out), `Mutex[T]` (guard view); `RefCell`-style dynamic borrows | dynamic |
| Data races | Exclusive `change` access plus the `local` type property at task boundaries | static |
| Unsafety | `unsafe "reason" { }`, raw pointers `*T`, `extern` declarations | unchecked, reasoned |

## 4.2 Ownership, modes and drops

Buk's three modes survive unchanged in meaning ([03-language](03-language.md) §3.5). Four Buk rules change:

| Buk rule | Zaken rule | Why |
| --- | --- | --- |
| A bare Copy value passed to Take stays live; an explicit `take` "retires" it (`language/ownership.md:57-59`) | A Copy value is always copied. `take` on a Copy value is allowed and means the same as no marker. | One meaning for `take` |
| Storing a named value in a field moves it silently, except MustDrop values, which need `take` (`ownership.md:60-63`) | Moving any named non-Copy value needs `take`, except in `return` | One rule, always visible |
| Look arguments are lent by reference or copied depending on the callee's inferred relations (`ownership.md:21-36`) | How an argument is passed depends only on its declared mode. The compiler chooses by-value or by-reference for a look argument from its *type* (size, Copy), never from the callee's body. | No hidden dependence on another body |
| Write tokens: Look on a `MutView` lends exclusive authority (`ownership.md:9-12`) | No write tokens. A changeable view is a `change` view, and reaching it through look access makes it read-only. | Mode words keep one meaning |

**Drops.** A type may conform to `Drop` (`func Drop(take self)`). The compiler
inserts drops for every owned value on every exit: falling off the end,
`return`, a propagated failure and cancellation. Drops run in reverse
declaration order, and a drop cannot fail. This replaces Buk's StorageReclaim,
the `use` registration, `@cleanup` and the five failure dispositions with the
rule C++ and Rust programmers already know. It also removes Buk's per-edge
disposition proof (`language/ownership.md:173-194`). The compiler needs no proof
because every exit runs the same destructors.

**Must-finish types.** Some resources have a meaningful close that can fail: a
buffered writer's flush, a transaction's commit, a child process's exit status.
Buk handled them with `@cleanup` plus a fallible `Finish`. Zaken keeps the idea
with one attribute:

```zaken
// Zaken proposal
@must_finish
export struct FileWriter {
    file: os.File
    buffer: List[byte]

    // The meaningful, fallible close. Callers must reach it on the success path.
    export func Finish(take self) fails IoError {
        try self.file.WriteAll(self.buffer.Items())
        try self.file.Sync()
    }                                   // fields drop here: the file handle closes

    // Abandonment: runs on error exits and cancellation. Cannot fail.
    func Drop(take self) { }            // the file field closes itself
}

func Save(path: str, data: []byte, in alloc) fails IoError {
    var w = try FileWriter.Create(path)
    try w.Write(data)                   // on failure here, Drop runs: no flush, no partial commit
    try w.Finish()                      // success path: required
}
```

The rule: **a `@must_finish` value that reaches the end of its scope on a normal
path, without being moved or passed to a `take self` method, is a compile
error.** On early exits (failure, cancellation) its `Drop` runs. The check is
local to one function body; it is the same flow analysis that finds use after
move. It makes a forgotten flush (Rust's silent `BufWriter` drop) a compile
error, without Buk's disposition vocabulary.

## 4.3 Views at function boundaries

A function may return a view. The view's **dependency set** is read from the
signature, by the first rule that applies:

| Rule | Applies when | Dependency |
| --- | --- | --- |
| E1 | The function is a method | `self` |
| E2 | The result is a changeable view, and exactly one parameter is `change` | that parameter |
| E3 | The result is a read-only view, and exactly one parameter can hold storage (its type is view-kind or owned, not a plain scalar) | that parameter |
| E4 | None of the above | `from(...)` is required. The compiler offers the exact set it computed from the body as a machine-applicable fix. |
| E5 | Always | A `take` parameter is never a dependency |

**What a dependency means depends on the parameter's kind**, which is declared
in the parameter's type, never inferred from a body:
- **A view-kind parameter** (`str`, `[]T`, a view struct): the result inherits
  what the parameter views. `Scan(src: str): Tokens` gives `Tokens` the same
  source as `src`, so the tokens outlive any particular `src` variable.
- **An owned or scalar-containing parameter** (`List[T]`, a struct): the result
  borrows the parameter. `list.First()` borrows `list`, which cannot change
  while the result lives.

**Interfaces** need one extra spelling, because `Self` is abstract there.
`like(self)` declares that a result inherits what `self` views and never borrows
`self`'s own storage. It appears in interface declarations, chiefly the Std
`Iterator`, never in ordinary code. Ordinary code has one spelling, `from(...)`,
and usually writes nothing.

```zaken
// Zaken proposal
export func Longer(a: str, b: str): str from(a, b) {        // E4: two candidates
    return if a.Len() >= b.Len() { a } else { b }
}

export struct Index {
    words: List[String]
    export func Get(self, i: int): ?str {                   // E1: borrows self
        return if i < self.words.Len() { self.words[i].AsStr() } else { none }
    }
    export func Find(self, key: str): ?str {                // E1: borrows self, not key
        for w in self.words { if w == key { return w.AsStr() } }
        return none
    }
}

export func Trim(s: str): str { … }                         // E3: inherits s's source
export func FirstWordMut(change buf: []byte): []byte { … }  // E2: changeable view of buf
```

**Why declared, not inferred.** Under these rules a body edit can never change
what a caller may do. If `Index.Find` were rewritten to return a view of `key`,
the body check would reject it inside `Find`, with a fix suggesting
`from(self, key)`. That fix is a visible signature change that every caller
sees. Every body is checked in parallel against signatures alone, and an
interface file changes only when a signature does
([research/04-ext-memory.md](research/04-ext-memory.md) §3.2). Rust, Swift,
Mojo, Cyclone and Safe C++ all made this choice. Cyclone's paper says function
prototypes are "never inferred" because that "permits separate compilation".

**Rejected alternative: a union default.** "If E1–E3 do not apply, the result
depends on every borrowed parameter" is sound and needs no annotation. It was
rejected because it over-constrains callers silently and reports the problem at
the call site, far from its cause. Required `from(...)` with an exact fix-it is
more honest and costs one edit in the rare multi-source function.

## 4.4 Views inside a body

Inside a function the compiler tracks, for every view value, the set of
**loans** it holds. A loan is a pair: a place (a variable, a field path or an
element range) and an access kind (shared or exclusive). The check works as
follows:
- A loan is created by a look or change access to a place: argument passing,
  slicing, calling a method that returns a view, or taking a closure capture.
- A view built from other views takes their loans as well (a union).
- A loan is live while some live value holds it. Liveness is flow-sensitive and
  non-lexical.
- An access conflicts with a live loan on an overlapping place when:
  - either side is exclusive, or
  - the access moves or drops the place.
- At a `return`, the result's loans must be covered by the declared or
  defaulted dependency.

This is the Oxide/Polonius formulation, with loans as sets carried by values
([research/04-ext-memory.md](research/04-ext-memory.md) §2, rule 6). It has no
region variables, no outlives constraints and no variance. Because nothing
forces a region to extend across branches, the case NLL rejects is accepted:

```zaken
// Zaken proposal — NLL problem case #3 (H1b), accepted
func GetOrInsert(change m: Map[String, int], key: str, in alloc): change int {
    if m.GetMut(key) is .Some(v) { return v }    // loan held only on this path
    m.Insert(String.From(key), 0)
    return m.GetMut(key)!                         // `!` unwraps or panics
}
```

**Places are field-sensitive.** `change p.x` and `change p.y` are disjoint. A
method that takes `change self` borrows all of `self`; splitting accessors such
as `SplitXY` or direct field access are the workaround ([research/04](research/04-ext-memory.md) H8).

**One call, disjoint results.** When a single call returns several views
(`(left, right) = s.SplitAt(mid)`, `GetDisjointMut(i, j)`), the results hold
loans on parts of the source. They are disjoint from each other by contract and
conflict only with the source. Library functions establish the disjointness
inside `unsafe` with a stated reason (the RustBelt-style obligation). The
checker trusts the signature. Buk needed `Disjoint` atoms here and never
finished them (research/01 §1.2).

**Look downgrades.** Accessing a `change` view through a look access, for
example `self.out` where `self` is look and `out: change []byte`, yields a
read-only view. Writing through it is rejected. This is the exact point where
Buk's "Look lends exclusive" write tokens produced defects (audit findings
OD2b, D-22, D-23). Zaken has one rule and no exception.

## 4.5 View structs, containers and closures

**View structs** hold views and Copy data only, so they never own storage. All
their view fields share one dependency set. A view struct can be returned with
a dependency, stored in another view struct, or held in a local. It can never be
stored in an owned struct, a global or an escaping closure.

**Generic containers inherit the kind of their arguments.** `List[str]` is a
view kind: an owned list whose elements are views of something else, such as
Rust's `Vec<&str>`. It has one dependency set, the union of its elements'
sources. A function can build and return one:

```zaken
// Zaken proposal — collect views of `text` into a list (H2/H10)
export func Words(text: str, in alloc): List[str] {          // E3: depends on text
    var out = List[str].New()
    for w in text.Split(" ") { if w.Len() > 0 { out.Push(w) } }
    return out
}
```

`Words` takes `text` as a look view and `in alloc` as its allocator. By E3 only
`text` holds storage, since the allocator is a handle (§4.6), so the result
inherits `text`'s source.

**Owned types never hide a borrow.** Declaring a view-kind field in a non-view
struct is an error:

```
error[ZK0110]: `Compiler` is an owned struct but field `parser` has view type `Parser`
  --> src/compiler.zk:12:5
   |
12 |     parser: Parser
   |     ^^^^^^ `Parser` views the token list it was created from
   = help: make `Compiler` a `view struct` (it then cannot outlive its tokens), or
           store the tokens: `tokens: List[Token]` and `pos: int`, and create the `Parser` where it is used
```

**Lambdas.** A lambda that borrows a capture is a view, with one dependency set
holding the captured places. A function-typed parameter accepts views, so the
common case, passing a lambda that captures locals, needs nothing. A stored
callback must own its captures. This follows Swift's rule (non-escaping in
parameter position, escaping elsewhere), applied through Zaken's kinds
([03-language](03-language.md) §3.9).

**Two iteration protocols.** Buk unified owned, lending, fallible and
suspending iteration in one protocol with six relation presets
(`language/iteration.md:42-76`). Zaken has two plain protocols:

```zaken
// Zaken proposal (Std)
export interface Iterator {          // items never borrow the iterator itself
    type Item
    func Next(change self): ?Item like(self)
}
export interface Cursor {            // lending: an item is valid until the next call
    type Item
    func Next(change self): ?Item    // E1: borrows self
}
```

`for` accepts both. Generic adapters (`Map`, `Filter`, `ToList`) are defined on
`Iterator`, because a generic `ToList` must keep items past the next call. A
`Cursor` gets a smaller set (`ForEach`, `Count`, `Find`) and `ToOwnedList`,
which copies. A slice iterator is a view struct, so it is an `Iterator` and its
items outlive the iteration step. A line reader that owns its buffer is a
`Cursor`. Failure travels through the item type (`?Result[T, E]`) or through
`try for`, as described in [05-errors](05-errors.md) §5.6. Suspension is not a
protocol property, because there is no async colour.

## 4.6 Allocation and arenas

**Allocators.** A function that allocates declares one allocator parameter,
`in alloc`. Callers forward theirs automatically or pass one explicitly with
`in: arena`. This is Buk's `in storage` destination, kept because it makes
allocation visible in signatures and nearly invisible at call sites
(`dogfood/bsum/src/main.buk:22-24,95-113`). An `Allocator` is a small copyable
handle: a pointer to the allocator state plus a function table. Containers
store the handle they were created with.

The question Buk answered with the `backed_by` relation and generation facts is
what keeps an arena alive while things allocated in it are in use. Zaken
answers it in two parts:

1. **Direct arena allocations are views.** `arena.New(value)` returns a `change
   T` view that depends on the arena (E1). `arena.Reset()` takes `change self`,
   so resetting while any such view is live is a compile-time conflict:

   ```
   error[ZK0180]: `arena.Reset()` needs exclusive access to `arena`
     --> src/build.zk:40:5
   38 |     let node = arena.New(Node{…})
      |                ----- `node` borrows `arena` here
   40 |     arena.Reset()
      |     ^^^^^^^^^^^^^ `arena` is reset while `node` is still in use
   41 |     Visit(node)
      |           ---- `node` is used here
      = help: finish using `node` before the reset, or copy it out with `node.ToOwned()`
   ```

2. **Containers created in an arena hold a counted handle.**
   `List[int].New(in: arena)` increments the arena's live-handle count; the
   list's drop decrements it. Because the container is an owned value, there is
   no borrow to track and the list can be returned freely. Its memory stays
   valid because the arena's memory is released only when its last handle is
   gone. The count is per container, not per allocation, so bump allocation
   inside the container stays one pointer increment.
   - Heap arenas have no `Reset` while containers hold handles. A program that
     wants reuse drops the arena and creates a new one; the arena's page pool
     makes that as cheap as a reset.
   - Stack scratch arenas (`mem.Scratch(4096)`, Buk's `scratch`) cannot outlive
     their frame. A scratch arena whose count is non-zero at scope exit
     **aborts the program**.

**The residual, stated plainly.** In Buk, a container outliving its arena was
meant to be a compile-time error carried by `backed_by` facts. In Zaken it is a
compile-time error for direct arena views, and a deterministic abort for an
arena-backed container that escapes a stack scratch scope. That is a P2 trade
([02-philosophy](02-philosophy.md)). The abort is loud, never undefined
behavior, and caught by the first test that exercises the path. The common case
of a heap arena, or containers that stay in scope, needs nothing.

**Default heap.** `mem.Heap` is an ordinary exported allocator value that
`Main` receives as its `in alloc`. Heap exhaustion aborts, as in Go, Rust's
default and most C++ programs. Bounded allocators report `AllocError` as a
typed failure ([05-errors](05-errors.md) §5.7).

## 4.7 Runtime checks Zaken adds, and their costs

| Check | Where | Cost | On failure |
| --- | --- | --- | --- |
| Bounds | Every index and slice | Compare and branch; often hoisted by LLVM | panic (abort) |
| Integer overflow | `+ - *` on fixed-width integers, every build | Branch on the overflow flag | panic (abort) |
| Arena handle count | Container create and drop in an arena | Increment and decrement, non-atomic unless shared | abort at scratch scope exit |
| Generational handle | `pool[handle]` | Load and compare, ≈4–6 instructions | `?T` or panic, by API choice |
| Dynamic borrow (`RefCell`-style) | `cell.Borrow()` and `BorrowChange()` | Flag check | panic |
| `GetDisjointMut(i, j)` | Distinct indices | One compare | `none` |
| Stack overflow | Guard page on every thread and task stack | None until hit | abort |

## 4.8 Shared ownership, interior mutability, graphs

Std supplies these types:

| Need | Type | Notes |
| --- | --- | --- |
| Shared ownership in one task | `Shared[T]`, `Weak[T]` | Non-atomic counts; the type is `local` |
| Shared ownership across tasks | `Atomic[T]` (an atomic count) | Thread-safe; the contents must be immutable or synchronized |
| Mutation of shared data | `Cell[T]` (Copy values in and out), `RefCell[T]` (dynamically checked guard views), `Mutex[T]`, `RwLock[T]` | Guards are views, so they cannot be stored in owned structs |
| Graphs, parent links, ECS | `Pool[T]` with 64-bit generational `Handle[T]`; `SecondaryMap[K, V]` | Handles are Copy and escapable; a stale access is detected |
| Region graphs | `Arena` plus views (`change Node`) | All nodes share one dependency, the arena |

```zaken
// Zaken proposal — an AST with parent links (H6)
export struct Ast {
    nodes: Pool[Node]
}
export struct Node {
    kind: NodeKind
    parent: ?Handle[Node]          // a handle, not a view: storable anywhere
    children: List[Handle[Node]]
}
```

## 4.9 What programmers lose, and what replaces it

| Lost capability (vs Rust or Buk) | Why it is gone | Replacement |
| --- | --- | --- |
| References stored in ordinary structs | They need lifetime parameters, as in Rust, or inferred boundary facts, as in Buk | `view struct` (scoped), indices, `Handle[T]`, owned copies |
| Several independent lifetimes in one value (a struct borrowing two unrelated things) | One dependency set per view value | Pass the second thing as a parameter, or store an index |
| Self-referential values (owns a buffer and a view into it) | A view of oneself moves with the value | Store a range; add an accessor method |
| Disjoint field borrows through methods | Methods borrow all of `self` | Direct field access, or a splitting method |
| Stored long-lived callbacks capturing borrows | Owned structs never hide a borrow | Capture with `take`, or share through `Shared[Cell[T]]` |
| Arena-backed containers outliving a scratch arena, checked statically | Removed `backed_by` facts | Deterministic abort; heap arenas are counted |
| Some cases Polonius accepts (linked-list cursor reborrowing) | Restricted view model | Handles |
| Borrowed failure payloads (Buk FR1) | Errors are owned values | Copy the needed context into the error |

Every one of these is a mechanical rewrite that a diagnostic can name. None is
a soundness gap. The bet is that they are rare in the programs Zaken targets:
CLIs, servers, compilers, data tools and games. The evidence so far is that
Buk's whole Std of 9,167 lines states only four boundary fact lists, and that
first-party Rust code tends to use owned structs with indices for long-lived
graphs. The census in [17-open-questions](17-open-questions.md) Q2 measures the
claim before it is committed to.

## 4.10 Unsafe code and FFI

```zaken
// Zaken proposal
extern "C" func strlen(s: *u8): usize
extern "C" func read(fd: i32, buf: *u8, n: usize): isize captures errno

export func ReadInto(fd: os.Fd, change buf: []byte): int fails IoError {
    let n = unsafe "buf is exclusively borrowed and valid for buf.Len() bytes" {
        read(fd.raw, buf.Ptr(), usize(buf.Len()))
    }
    if n < 0 { fail IoError.FromErrno(errno) }   // errno captured inside the call
    return int(n)
}

export func CStrView(p: *u8, owner: CBuffer): str from(owner) {
    return unsafe "p points into owner's allocation, NUL-terminated, valid while owner lives" {
        str.FromRawParts(p, int(strlen(p)))
    }
}
```

- Raw pointers `*T` can be created in safe code but dereferenced only in
  `unsafe`.
- An `unsafe` block names its reason, and the formatter rejects empty or filler
  reasons. This is kept from Buk.
- A view built from a raw pointer must state its dependency with `from(...)`.
  The `unsafe` block is the promise that the stated owner really backs it.
- `extern` functions declare their error-capture convention (`captures errno`,
  `captures LastError`). The value is read atomically with the call, before the
  task can be moved to another thread ([07-concurrency](07-concurrency.md) §7.7).
- There are no authority grants. Which packages may contain `unsafe` or
  `extern` is a manifest fact, shown in lock-file diffs
  ([09-modules-build](09-modules-build.md) §9.6).

## 4.11 Hard cases

Each row was run against the model on paper. The verdicts are design claims
until the Phase-1 prototype checks them ([16-roadmap](16-roadmap.md)).

| # | Case | Zaken verdict | How |
| --- | --- | --- | --- |
| H1a | Return one of two borrowed parameters | accept with `from(a, b)` | E4; the fix-it inserts it |
| H1b | Get-or-insert returning a reference (NLL #3) | accept | Loan sets per path (§4.4) |
| H2 | A struct holding a view, returned from a function | accept as a `view struct`; reject in an owned struct | §4.5; diagnostic ZK0110 |
| H3 | Mutate a collection while iterating it | reject; an index loop or `RetainWhere` is accepted | The iterator holds a shared loan |
| H4a | Lambda passed to `ForEach`, capturing a local | accept | View lambda into a function-typed parameter |
| H4b | Stored callback capturing a local by borrow | reject; accept with `take` captures or `Shared[Cell[T]]` | Owned structs never hide a borrow |
| H5a | Borrow held across a blocking call | accept | Task stacks never move ([07](07-concurrency.md)) |
| H5b | Child task borrowing a parent local | accept inside `scope`; reject through a passed scope handle | Scope joins before the local dies |
| H6 | Graph with parent pointers | reject as views; accept with `Pool` and `Handle`, or arena views | §4.8 |
| H7 | Self-referential value | reject; accept as a range plus an accessor | §4.9 |
| H8a | Two `change` borrows of different fields in one body | accept | Field-sensitive places |
| H8b | Same, through two `change self` methods | reject; accept with `SplitXY` | Methods borrow all of `self` |
| H8c | `SplitAt` / `GetDisjointMut(i, j)` | accept | One call, disjoint results; runtime `i != j` |
| H9 | Arena view used after `Reset` | reject | `Reset` needs `change self` |
| H9b | Arena-backed list escaping a scratch scope | **runtime abort** | Counted handle (§4.6) |
| H10a | `Map.Get`, `List.GetMut`, entry API | accept | E1; entry is an owned-key lookup returning `change V` |
| H10b | Slice iterator items kept after the loop | accept | `Iterator` with `like(self)` |
| H10c | Line-reader items kept after the next call | reject; accept with `ToOwnedList()` | `Cursor` items borrow the reader |
| H11 | Pointer returned by C | accept only in `unsafe` with `from(owner)` | §4.10 |
| H12 | `Shared[Cell[int]]`, `Mutex[T]` guards | accept; `RefCell` conflicts panic | §4.8 |
| H13 | `change` view reached through a look `self` | read-only; a write is rejected | Downgrade rule (§4.4) |
| H14 | Two results of one call used together | accept | Mutual disjointness rule |
| H15 | `List[str]` built from a parameter and returned | accept; the result depends on the parameter | Generic kind inheritance (§4.5) |

## 4.12 Before and after: one Buk function

```buk
// Buk — compiles today (lib/Std.Kernel/src/kernel.buk:50)
export func GetDisjointMut[T, const K: usize](change span: MutableSpan[T], indices: [usize; K])
    : [MutView[T]; K] fails DisjointIndexError [borrows(result, span), backed_by(result, span)]
```

```zaken
// Zaken proposal (Std)
export func GetDisjointMut[T, const K: int](change span: []T, indices: [K]int): ?[K]change T
// E2: the result depends on `span`, the only `change` parameter. The results are
// mutually disjoint by the one-call rule. Out-of-range or duplicate indices give `none`.
```

The Buk signature carries two fact atoms that state what the Zaken rules imply.
The Buk compiler also special-cases `GetDisjointMut` in 136 places across 40
files (research/02 §5). In Zaken it is an ordinary Std function whose body uses
`unsafe` once.

## 4.13 Guarantees, non-guarantees and soundness

**Safe Zaken guarantees.** None of these can occur:
- use after free;
- double free;
- a dangling view;
- a data race;
- a read of uninitialized memory;
- a null dereference;
- an out-of-bounds access;
- integer overflow without a trap;
- iterator invalidation.

**Not guaranteed:**
- **Freedom from leaks.** `Shared` cycles leak; `Weak` breaks them.
- **Deadlock freedom.**
- **Termination.**
- **No aborts.** Bounds, overflow, exhausted heap, stack overflow and the
  arena-count check all abort.
- **Absence of logic errors through `Cell`.**
- **Correctness of `unsafe` blocks.** Their reasons are recorded, not checked.

**Formal basis.** The model is a restriction of Rust's:
- one implicit lifetime per view value;
- no named lifetimes;
- signature-only elision;
- flow-sensitive loan sets in bodies.

Its body rules correspond to Oxide's provenance-based judgment, and its
parameter borrows to second-class values (Osvald and Rompf). Unsafe library
code must meet RustBelt-style obligations (research/04 §4). **None of this is a
proof for Zaken.**

**The Phase-1 gate**, required before any production compiler code exists:
1. **Zaken-0**, a core calculus of owned values, three modes, one view type with
   a dependency set, `from` and `like`, view structs, closures and scopes. Its
   rules are written as one table per construct. That is the in-body semantics
   table Buk never had (audit RC6).
2. **A prototype checker** over a toy IR. It must give the expected verdict on
   H1–H15 above, plus a **generated lattice** of programs over these axes:
   - backing: local, parameter, arena, static;
   - view producer: slice, method, lambda, split, generic instance;
   - holder: local, view struct, list, lambda, task;
   - route: direct, helper, interface, generic;
   - exit: return, failure, cancellation, scope end.
3. **A dynamic oracle.** The prototype's reference interpreter tracks every
   loan at run time, in the manner of Miri. Every accepted generated program
   runs under it. Any dynamic violation of an accepted program is a soundness
   bug in the checker. This is the independence Buk's verifiers lacked (audit
   RC4): the oracle uses a different algorithm and shares no code with the
   checker.
4. **A mechanized proof** of progress and preservation for Zaken-0, in Lean or
   Rocq, run in parallel with the compiler. It is not a precondition for the
   compiler, but it is required before 1.0.

## 4.14 Relation to `.bki`

Buk's `.bki` carries ten kinds of borrow relation plus access summaries,
inferred from bodies (research/03 §2). Zaken's interface file (`.zki`,
[09-modules-build](09-modules-build.md) §9.4) carries, for each exported
function:
- its parameter modes;
- its result type and kind;
- its `from` set, or the default rule that applies;
- its error set.

Every entry is a function of signature text. The borrow part of an exported
signature fits in a few bytes, and the interface hash changes only when a
signature changes.
