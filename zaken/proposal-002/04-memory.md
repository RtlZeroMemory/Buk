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
| Containment | Views live only in locals, parameters, other views, `Cell`/`RefCell` and scope children. They never live in owned structs, globals, owned (`take`) lambdas, `T: Owned` positions or tasks outside a `scope`. Static views (`static str`) count as owned. | static |
| Bounds, overflow | Checked on every access and every operation | dynamic (trap) |
| Arena-backed containers outliving their arena | Counted handle on the arena | dynamic (abort) |
| Graphs, caches, parent links | `Pool[T]` + generational `Handle[T]`, `Shared[T]`, `Weak[T]` | dynamic (checked) |
| Interior mutability | `Cell[T]` (copy in and out), `RefCell[T]` (dynamically checked guards), `Mutex[T]` (guard view; `T: Owned`) | dynamic |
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
declaration order, and a drop cannot fail. Drops and `defer` expressions run
in one reverse order, with cancellation masked. This replaces Buk's StorageReclaim,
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
    export func Finish(take self) fails io.IoError {
        try self.file.WriteAll(self.buffer.Items())
        try self.file.Sync()
    }                                   // fields drop here: the file handle closes
}

// Abandonment: runs on error exits and cancellation. Cannot fail.
extend FileWriter: Drop {
    func Drop(take self) { }            // the file field closes itself
}

func Save(path: str, data: []byte, in alloc) fails io.IoError {
    var w = try FileWriter.Create(path)
    try w.WriteAll(data)                // on failure here, Drop runs: no flush, no partial commit
    try w.Finish()                      // success path: required
}
```

The rule: **a `@must_finish` value that reaches the end of its scope on a normal
path, without being moved or passed to a `take self` method, is a compile
error.** On early exits (failure, cancellation) its `Drop` runs. The check is
local to one function body; it is the same flow analysis that finds use after
move. It makes a forgotten flush (Rust's silent `BufWriter` drop) a compile
error, without Buk's disposition vocabulary.

## 4.3 Kinds, Copy-ness and the boundary rules

The first draft of this section had eight holes. The adversarial semantics
review found them by building programs that the draft rules would accept but
that left views dangling or aliased ([review-notes.md](review-notes.md)). The
rules below close each hole with one stated rule. This is why the Phase 1
generator and oracle (§4.13) come before any compiler: a paper model of
borrowing is not trustworthy until a machine has attacked it. The numbered
rule table R1–R27 in [design/06-borrowck](design/06-borrowck.md) §4.1 restates
these rules and is normative where wording differs.

### Kinds are declared

| Kind | Types | Copy? |
| --- | --- | --- |
| **scalar** | integers, floats, `bool`, `rune`, enums without payloads, and `@derive(Copy)` structs of scalars | Copy |
| **owned** | Structs and enums without `view`; `String`, `Box[T]`; containers whose type arguments are owned; owned function types `take (A) => R` | Move, unless `@derive(Copy)` |
| **view** | `str`, `[]T`, `view T` (Copy); `change T` (move-only); declared `view struct` and `view enum`; borrowing lambdas; function types `(A) => R` (Copy) and `change (A) => R` (move-only: the lambda mutates a capture); generic instances with a view-kind argument (`List[str]`, `?str`); `view any I` (Copy, dispatches only look methods) and `change any I` (move-only, dispatches every method) | Copy, unless the type contains a `change` view, a `change` function or an owned non-Copy field, which makes it move-only. A generic instance is Copy only if the generic is declared Copy and every argument is Copy, so `List[str]` is move-only (D-48). |

A fixed array `[N]T` has the kind of `T`.

**Static views.** A view whose dependency set is exactly *static* (`from()`) may be typed `static str`, `static []T` or `static view T`. Only string literals, `const` items and `embed(...)` results are static; nothing converts into a static view. A static view is Copy and counts as **owned** for containment, so an owned struct may hold one. This is Rust's `&'static str` field, which the census found common in real code ([19-borrowing-impact](19-borrowing-impact.md)).

Kind is part of a type's declaration, never inferred:
- A struct or enum that is not marked `view` may not contain a view-kind field
  or payload.
- `@derive(Copy)` on a type that contains a `change` view, a `change` function
  or an owned non-Copy field is rejected.
- `take v`, where `v: change T`, moves the view, not the value it refers to.

Exported types also declare `@local` when they contain a non-thread-safe part
([07-concurrency](07-concurrency.md) §7.6). The compiler checks the declaration
against the fields. Needs-drop and must-finish are computed from the type's
structure and hashed into the type's `api` entry
([09-modules-build](09-modules-build.md) §9.4). Generic code states what it
relies on with two bounds:
- `T: Owned` (not a view kind), required wherever a value may escape;
- `T: Shareable` (not `local`), required wherever a value may cross tasks.

### What a result depends on

A function's view result has a **dependency set**, and each member has a
**mode**:
- **Borrow**: the result borrows the parameter's place, shared if the parameter
  is look and exclusive if it is `change`. The place stays frozen while the
  result lives.
- **Inherit**: the result carries the sources the argument already holds, but
  does not borrow the argument itself.

**Which parameters can be sources.** These can:
- view-kind parameters;
- owned parameters passed by look or `change`;
- function-typed parameters.

These cannot:
- scalars;
- the `in` allocator, because results that keep allocator memory hold counted
  handles (§4.6);
- `take` parameters as borrows. A `take` parameter of view kind is a source in
  inherit mode.

**Which source, from the signature alone:**

| Rule | Applies when | Dependency |
| --- | --- | --- |
| E1 | The function is a method | `self` |
| E2 | The result is a changeable view and exactly one parameter is `change` | that parameter |
| E3 | The result is a read-only view and exactly one parameter can be a source | that parameter |
| E4 | Otherwise | `from(a, b)` is required. The compiler offers the exact set it computed from the body as a machine-applicable fix. `from()` (empty) means static storage, such as a string literal. |
| G | The result's type mentions a type parameter `T` | It also inherits the sources of every argument whose type mentions `T`. This is Rust's "lifetimes inside `T`" without names. |
| F | A call through a function value | Depends on every source-capable argument, each in its own mode (an owned look argument is borrowed and passed by reference), inherits the function value's captures, **and borrows the function value itself** (shared for `(A) => R` and `take (A) => R`, exclusive for `change (A) => R`), so a view of an owned capture cannot outlive the lambda (D-49) |

When rule G applies to a result whose type mentions only type parameters, no `from` is needed.

**Which mode:**
- A dependency is *inherit* only when one of these holds:
  - the source's type is a shared view (`str`, `[]T`, `view T`, `view any I`,
    or a view struct or enum whose view fields are all shared and which owns
    no non-Copy field), and the result contains no `change` view;
  - the source is a view-kind `take` parameter;
  - rule G or F applies.
- In every other case the dependency is *borrow*. That includes anything derived
  through a `change` view, which is a reborrow, and anything derived from an
  owned value, including `List[str]` and an owned field of a view struct.
- In a view struct that owns non-Copy fields, `from(self)` therefore defaults
  to borrow. A method that returns only views of the struct's view fields
  writes `like(self)` to inherit, and its body is checked against it (D-47).
- So `tokens.Next()` on a view struct over `str` yields tokens that outlive the
  step. `list.Get(0)` on a `List[str]` borrows the list, so `list.Clear()` while
  the element is live is rejected.

`like(self)` spells inherit-only in interface declarations (§4.5). An owned
type that implements `Iterator` writes it on its `Next` too.

**Passing follows the signature.** A look parameter that is a borrow-mode
dependency, or a borrow-mode W1 flow, is passed by reference. An inherit-mode
source does not refer to the parameter's own storage, so a `str` is still
passed by value. Every other look parameter is passed by value or by reference
according to its size and Copy-ness, never according to the body (D-49). A receiver of scalar kind whose method returns a view of it counts as a borrow-mode source, so it is never copied into the callee's frame.

### Writes into `change` parameters

A callee can store a view into a `change` parameter: `list.Push(w)` where the
list is a `List[str]`. Two review rounds showed that untyped write-back is
either unsound or over-constrains ordinary I/O. The rule is therefore
**type-directed**, which keeps it signature-local:

- **W1, in the callee.** A view may flow into a `change` parameter only if that
  parameter's declared type mentions the view's type, or mentions a type
  parameter that the view's type instantiates.
  - `List[T].Push(change self, take x: T)` lets `x` flow into `self`.
  - `Write(change self, buf: []byte)` on a `File` lets nothing flow, so `buf` is
    free again when `Write` returns.
  - At every exit, a `change` parameter may hold loans only from its entry
    sources and from the arguments allowed to flow into it.
- **W2, at the caller.** After the call, **the places behind** each `change`
  argument absorb the sources of the arguments allowed to flow into it.
  - The rule acts on the borrowed place, not on a temporary reborrow:
    `Fill(change arr[..], tmp.AsStr())` makes `arr` depend on `tmp`.
  - An owned argument passed by look contributes a borrow of its place.
- **W3, interior mutability.** Only the single-task cells `Cell` and `RefCell` (both `local`) may hold
  a view-kind `T`. Each store (`Set`, `Replace`, a write through a guard) checks,
  in the caller's body, that each of the stored view's loans is covered by a
  loan of the container on the same or an enclosing place, with the same or a
  stronger kind (D-50). That is invariance as a local check. Each arena node is
  its own loan on the arena, so `Cell[?view Node]` passes. `Mutex`, `RwLock`, `Shared`, `AtomicShared` and `Channel` require `T: Owned`, so a task can never leave a view of its own frame in a cross-task container.

### Examples

```zaken
// Zaken proposal
export func Longer(a: str, b: str): str from(a, b) {        // E4: two candidates
    return if a.Len() >= b.Len() { a } else { b }
}

export struct Index {
    words: List[String]
    export func Get(self, i: int): ?str {                   // E1, borrow: Index stays frozen
        return if i < self.words.Len() { self.words[i].AsStr() } else { none }
    }
}

export func Trim(s: str): str { … }                         // E3, inherit (shared view source)
export func FirstWordMut(change buf: []byte): change []byte { … }   // E2, borrow (exclusive)
export func Name(k: Kind): str from() { … }                 // static: returns literals only
export func ToList[I: Iterator](take it: I, in alloc): List[I.Item] { … }  // G: inherits its sources
```

**Why declared, not inferred.** Under these rules a body edit can never change
what a caller may do. If `Index.Get` were rewritten to return a view of a
parameter it does not name, the body check would reject it inside `Get`, and
the fix would be a visible signature change. Every body is checked in parallel
against signatures alone (research/04 §3.2). Rust, Swift, Mojo, Cyclone and
Safe C++ all made this choice. Cyclone said function prototypes are "never
inferred" because that "permits separate compilation".

**Rejected: a union default** for E4. It is sound and needs no annotation, but
it over-constrains callers silently and reports the problem at the call site,
far from its cause.

## 4.4 Views inside a body

Inside a function the compiler tracks, for every value of view kind, the set of
**loans** it holds. A loan is a place (a variable, a field path or an element
range) plus an access kind (shared or exclusive).

**Rules:**
- A loan is created by a look or `change` access to a place. That includes
  argument passing, slicing, calling a method with a borrow dependency, and
  closure capture.
- **Two-phase `change` arguments.** The exclusive loan of a `change` argument
  is reserved while the other arguments are evaluated and activates when the
  call starts, so `list.Push(list.Len())` is accepted (D-52). Before
  activation the reserved loan permits only shared access.
- A view built from other views takes their loans.
- **Loans are transitive.** A loan on place `p` includes the loans held by
  `p`'s value. Borrowing `xs: List[str]` keeps the text the strings view frozen
  as well.
- **Access through a view** to what it refers to is an access to every place in
  the view's loan set, and also a use of the view. It conflicts with live loans
  other than those the view itself holds.
- A loan is live while some live value holds it. Liveness is flow-sensitive and
  non-lexical.
- An access conflicts with a live loan on an overlapping place when either side
  is exclusive, or when the access moves or drops the place.
- **Exclusive views are move-only.** Passing one to a call reborrows it for the
  duration of the call, and nothing can duplicate it. A safe body therefore
  cannot construct two conflicting exclusive results. Only Std code, inside
  `unsafe` with a stated reason, can return several disjoint exclusive views
  from one call (`SplitAt`, `GetDisjointMut`). Callers trust that signature.
- **Look downgrades.** A `change` view reached through look access is
  read-only.
- **No moving out through a borrow.** Moving out of a place reached through a
  `change` or look access is an error. Use `Replace`, `Swap` or `opt.Take()`.
  Typed failure and cancellation can never leave a caller holding a moved-out
  place.
- At a `return`, the result's loans must be covered by the declared or
  defaulted dependency, in the right mode (W1 applies to `change` parameters).

This is the Oxide/Polonius formulation, with loans carried as sets by values
(research/04 §2, rule 6). It has no region variables, no outlives constraints
and no variance. NLL's problem case #3 is accepted, because nothing forces a
region to extend across branches:

```zaken
// Zaken proposal — NLL problem case #3 (H1b), accepted
func GetOrInsert(change m: Map[String, int], key: str, in alloc): change int {
    if m.GetMut(key) is .Some(v) { return v }    // the loan is held only on this path
    m.Insert(String.From(key), 0)
    return m.GetMut(key)!
}
```

**Drops and views.**
- All drops and `defer` blocks run in one reverse order of declaration.
- A user-written `Drop` on a view-kind type counts as a use of its views at the
  end of the scope. Std containers declare, as a stated `unsafe` obligation,
  that their `Drop` reads no views. This is Rust's `may_dangle`, kept inside
  Std.
- A `take self` method ends by dropping the remaining fields; `Drop` does not
  run again.
- Partial moves out of a type that has `Drop` are forbidden, with one
  exception: a `take self` method may destructure `self`
  (`let {a, b} = take self`). That does not run `Drop`, and it is the one
  permitted way to move fields out of a `Drop` type (D-64).

## 4.5 View structs, containers, lambdas and iteration

**View structs** hold views, Copy data **and owned values** (decision D-36, supported by the census in [19-borrowing-impact](19-borrowing-impact.md)). All their view fields share one dependency set; their owned fields are dropped with them. A view of an owned field borrows the struct (the mode rule of §4.3), so owning fields adds no new soundness question. A view struct is Copy only when every field is Copy and every view is shared; one with a `change` view or an owned non-Copy field is move-only. This lets a compiler pass context hold its borrowed input and its owned scratch state in one struct, as Rust's `struct Ctx<'a> { input: &'a [T], scratch: Vec<U> }` does. Through a view
struct, `from(self)` inherits only for shared views taken out of a struct
whose view fields are all shared and which owns no non-Copy field. If the
struct owns non-Copy fields, `from(self)` borrows, and a method that returns
only views of its view fields writes `like(self)` to inherit (D-47). Anything
reached through a `change` field reborrows `self`.

**Generic containers instantiated with views are view kinds.** `List[str]` is
an owned list whose elements view something else, like Rust's `Vec<&str>`.
Its methods follow the ordinary rules: `Get` borrows the list. A function can
build and return one:

```zaken
// Zaken proposal
export func Words(text: str, in alloc): List[str] {   // E3: text is the only source; inherit
    var out = List[str].New()
    for w in text.Split(" ") { if w.Len() > 0 { out.Push(w) } }   // W1: out takes text's sources
    return out
}
```

**Owned types never hide a borrow.** A view-kind field in a non-view struct is
an error:

```
error[ZK0110]: `Compiler` is an owned struct but field `parser` has view type `Parser`
  --> src/compiler.zk:12:5
   |
12 |     parser: Parser
   |     ^^^^^^ `Parser` views the token list it was created from
   = help: make `Compiler` a `view struct` (it then cannot outlive its tokens), or
           store the tokens: `tokens: List[Token]` and `pos: int`, and create the `Parser` where it is used
```

**Lambdas and function types.**
- A lambda's kind is the union of its captures' kinds, whatever the capture
  mode. A `take` lambda that copies a `str` into itself still holds a view.
- The function type `(A) => R` is a view kind; it may hold borrows. A lambda that
  mutates a capture has type `change (A) => R`, which is move-only and needs
  `change` access to call (Rust's `FnMut`). A lambda that captures a `local`
  value has a `local` function type, and the compiler rejects coercing it to a
  non-`local` one.
- `take (A) => R` is the owned function type. Only lambdas whose captures are
  all owned fit it. In 1.0 an owned lambda may not mutate its captures;
  mutable owned state goes through `Cell` (D-51). A `take (A) => R` value
  stores up to 4 words of captures inline; a larger environment is boxed in
  the forwarded allocator, so creating one needs `in alloc` in scope (D-61).
- Storing a callback in an owned struct, a `List` or a task needs
  `take (A) => R`.
- A parameter of type `(A) => R` accepts every non-mutating lambda. A
  mutating lambda needs a `change (A) => R` parameter, so a Copy function value
  can never duplicate mutable captures (D-51).
- **Lazy adapters over borrowing lambdas are view kinds.**
  `iter.Map((x) => dict.Get(x))` is allowed as a local view. It cannot be
  stored in an owned struct.

**`any I` is a view, in two modes.** `view any I` is Copy and dispatches only
look methods. `change any I` is move-only and dispatches every method. A bare
`any I` means `view any I`, except as the type of a `change` parameter, so
`change out: any Writer` has the second mode (D-53). An owned, boxed
interface value is `Box[any I]`, and it requires an owned concrete type, so a
borrow cannot hide behind erasure.

**Two iteration protocols.** Buk unified owned, lending, fallible and
suspending iteration in one protocol with six relation presets
(`language/iteration.md:42-76`). Zaken has two plain ones:

```zaken
// Zaken proposal (Std)
export interface Iterator {          // items never borrow the iterator itself
    type Item
    type Error = Never
    func Next(change self): ?Item fails Error like(self)
}
export interface Cursor {            // lending: an item is valid until the next call
    type Item
    type Error = Never
    func Next(change self): ?Item fails Error            // E1: borrows self
}
```

- `for` accepts both protocols.
- Generic adapters (`Map`, `Filter`, `ToList`) are defined on `Iterator`, since
  a generic `ToList` must keep items past the next call.
- A `Cursor` has a smaller set (`ForEach`, `Count`, `Find`) and a
  `ToOwnedList`, which copies.
- A slice iterator is a view struct and an `Iterator`. A line reader that owns
  its buffer is a `Cursor`.

**Must-finish values** may be held in locals, in parameters and in fields of
other `@must_finish` types, which must finish them in their own `Finish`. They may not be type arguments of other generics, so `List[FileWriter]` is
rejected. `?T` and `Result[T, E]` propagate must-finish structurally instead,
and an exhaustive `match take` discharges it, so `attempt FileWriter.Create(p)`
works. A
container would drop them silently on its normal path. This is the price of
dropping Buk's MustDrop permission bounds; Std provides `WriterSet` for the
rare case that needs many.

## 4.6 Allocation and arenas

**Allocators.** A function that allocates declares one allocator parameter,
`in alloc`. Callers forward theirs automatically, or pass one explicitly with
`in: arena`. This is Buk's `in storage` destination, kept because it makes
allocation visible in signatures and nearly invisible at call sites
(`dogfood/bsum/src/main.buk:22-24,95-113`).

The `in` parameter carries an allocator *view*:
- **A container stores a counted handle.** When a container is created, it
  converts the view into a counted handle with an atomic count. The arena's
  bookkeeping state lives in the arena's first page and is owned by that count.
  A list created in an arena therefore keeps both the memory and the state it
  pushes into alive.
- **`mem.Heap` is static** and uncounted.
- **Storing an allocator.** A user type that must store an allocator stores
  `mem.AllocHandle`, obtained with `alloc.Retain()`.

**Arena allocations.** `arena.New(take v)` takes `look self` and returns a
`view T` that borrows the arena:
- Many allocations coexist.
- `T` may not have a user-written `Drop`: `Arena.New` requires the bound
  `T: NoDrop` (D-54). Arena memory is released wholesale,
  and a destructor that read its neighbours through `Cell` views could read
  freed nodes.
- A graph of arena nodes mutates through `Cell` fields, which is the Rust
  `&'arena` plus `Cell` pattern.
- `arena.Reset()` takes `change self`, so a reset while any arena view is live
  is a compile-time error:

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

- A `Reset` while containers still hold counted handles **aborts**. A program
  that wants reuse drops the arena and creates a new one; the arena's page pool
  makes that as cheap as a reset.
- A stack scratch arena (`mem.Scratch(4096)`, Buk's `scratch`) whose count is
  not zero at scope exit **aborts**.

**The residual, stated plainly.** In Buk, a container outliving its arena was
to be a compile-time error carried by `backed_by` facts. In Zaken:
- it is a compile-time error for direct arena views;
- it is a deterministic abort for an arena-backed container that outlives a
  scratch scope or meets a `Reset`.

That is a P2 trade ([02-philosophy](02-philosophy.md)). The abort is loud,
never undefined behaviour, and the first test that exercises the path finds it.

**Default heap.** `mem.Heap` is the allocator `Main` receives. Heap exhaustion
aborts, as in Go, Rust's default and most C++ programs. Bounded allocators
report `AllocError` through explicit `Try…` APIs ([05-errors](05-errors.md) §5.7).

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
| Shared ownership across tasks | `AtomicShared[T]` (an atomic count; `Shareable`, D-71) | Thread-safe; the contents must be immutable or synchronized |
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
| Separate dependencies for the parts of a tuple result | A tuple result has one dependency set | Return a `view struct`, or split the call |
| Storing a lazy adapter over a borrowing lambda | It is a view kind; an owned struct cannot hold it | Collect the results, or capture with `take` |
| Must-finish values as generic type arguments | A generic body cannot prove it reaches `Finish` | A concrete wrapper type, or `Finish` before storing |

Every one of these is a mechanical rewrite that a diagnostic can name. None is
a soundness gap. The bet is that they are rare in the programs Zaken targets:
CLIs, servers, compilers, data tools and games. The evidence so far is that
Buk's whole Std of 9,167 lines states only four boundary fact lists, and that
first-party Rust code tends to use owned structs with indices for long-lived
graphs. The census in [19-borrowing-impact](19-borrowing-impact.md) measured
the claim; its result led to static views (D-29) and to view structs that own
fields (D-36).

## 4.10 Unsafe code and FFI

```zaken
// Zaken proposal
extern "C" func strlen(s: *u8): usize
extern "C" func read(fd: i32, buf: *u8, n: usize): isize captures errno

export func ReadInto(fd: os.Fd, change buf: []byte): int fails io.IoError {
    let n = unsafe "buf is exclusively borrowed and valid for buf.Len() bytes" {
        read(fd.raw, buf.Ptr(), usize(buf.Len()))
    }
    if n < 0 { fail io.IoError.FromErrno(errno) }   // errno captured inside the call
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
- An `unsafe` block names its reason. An empty or filler reason is a
  `zaken check` error (ZK0030); the formatter still formats the file, so it
  stays total (D-66). The rule is kept from Buk.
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
| H16 | A `change` field returned twice through a view struct | reject | Reborrow: the second result conflicts with the first |
| H17 | `List[str].Get`, then `Clear` while the result lives | reject | Borrow of the list |
| H18 | `Stash(change list, tmp.AsStr())`, then `tmp` dropped | reject | W2 (§4.3) |
| H19 | `Wrap[T](take x: T): Box[T]` with `T = str` | accept | Inherits by rule G (§4.3) |
| H20 | Copy receiver returning a view of itself | accept | The receiver is passed by reference |
| H21 | Child task borrowing a local declared inside the `scope` block | reject | Only owners declared outside the `scope` may be borrowed |
| H22 | User `Drop` on a view kind, with the source dropped first | reject | The drop uses the view after its source |
| H23 | Arena node graph mutated through `Cell` fields | accept | Shared views of arena storage; `Cell` copies in and out |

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
   H1–H23 above, plus a **generated lattice** of programs over these axes:
   - backing: local, parameter, arena, static;
   - view producer: slice, method, lambda, split, generic instance, view-struct
     method over a `change` field, call through a function value;
   - holder: local, view struct, list, lambda, task, `change` parameter written
     by the callee;
   - route: direct, helper, interface, generic;
   - passing: by-value Copy receiver;
   - scope: locals declared inside the scope block;
   - drop: view kind with a user `Drop`;
   - interior mutability with a view `T`;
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

For each exported type it carries the kind, `@local`, needs-drop and
must-finish, declared or computed from the type's definition.

Every entry is a function of signature or type-definition text. The borrow part of an exported
signature fits in a few bytes, and the interface hash changes only when a
signature changes.
