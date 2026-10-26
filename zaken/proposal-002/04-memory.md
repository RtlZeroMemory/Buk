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
prototype that must pass before any production compiler code is written. The
rule table R1–R27 in [design/06-borrowck](design/06-borrowck.md) §4.1 is
normative (D-Q1, D-101); this chapter explains it, and where the two differ,
the table governs.

## 4.1 The model in one page

| Concept | Rule | Static or dynamic |
| --- | --- | --- |
| Ownership | Every value has one owner: a variable, a field, an element or a task. Owners drop their values on every non-panic exit. | static |
| Modes | Parameters are look (default), `change` or `take`. The call site writes `change` and `take`. | static |
| Moves | A named non-Copy value moves only with `take`, except in `return`. Use after move is an error. | static |
| Views | `T[]`, `str`, `view struct`s, lambdas that borrow, and generic instances that hold any of these, including containers over a borrowed allocator. Views refer to storage owned elsewhere. | static |
| View boundaries | A returned view depends on parameters chosen by a signature-only default, or on an explicit `from(...)` or `like(self)` | static, signature-local |
| View bodies | Each view value carries the set of places it borrows. Conflicting access while it lives is rejected. | static, flow-sensitive, per function |
| Containment | Views live only in locals, parameters, other views, `Cell`/`RefCell` and scope children. They never live in owned structs, globals, owned (`take`) lambdas, `T: Owned` positions (including `mem.AnyAlloc`) or tasks outside a `scope`. Static views (`static str`) count as owned. | static |
| Bounds, overflow | Checked on every access and every operation | dynamic (trap) |
| Allocators | One `in` mechanism for every allocator. Static handles cost nothing; borrowed handles are checked at compile time; counted handles abort on a reset or drop while containers use them (§4.6) | static, or dynamic (abort) for counted handles |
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
inserts drops for every owned value on every non-panic exit: falling off the end,
`return`, a propagated failure and cancellation. Drops run in reverse
declaration order, and a drop cannot fail. Drops and `defer` expressions run
in one reverse order, with cancellation masked. This replaces Buk's StorageReclaim,
the `use` registration, `@cleanup` and the five failure dispositions with the
rule C++ and Rust programmers already know. It also removes Buk's per-edge
disposition proof (`language/ownership.md:173-194`). The compiler needs no proof
because every non-panic exit runs the same destructors. A panic runs no cleanup
at all ([05-errors](05-errors.md) §5.15).

**Must-finish types.** Some resources have a meaningful close that can fail: a
buffered writer's flush, a transaction's commit, a child process's exit status.
Buk handled them with `@cleanup` plus a fallible `Finish`. Zaken keeps the idea
with one attribute:

```zaken
// corpus: accept
// Zaken proposal
@must_finish
export struct FileWriter {
    file: os.File                        // a temporary file beside the destination
    tempPath: String
    destPath: String
    buffer: List[byte]

    // The meaningful, fallible close. Callers must reach it on the success path.
    export func Finish(take self) fails io.IoError {
        try self.file.WriteAll(self.buffer.AsSlice())
        try self.file.Sync()
        try fs.Rename(self.tempPath, self.destPath)      // the commit: the destination changes only here
    }
}

// Abandonment: runs on error exits and cancellation. Cannot fail. Masked, so ZK0419 does not apply (07-analyses §7.4).
extend FileWriter: Drop {
    func Drop(take self) { _ = attempt fs.Remove(self.tempPath) }   // the destination was never touched
}

func Save(path: str, data: byte[], in alloc) fails io.IoError {
    var w = try FileWriter.Create(path)
    try w.WriteAll(data)                // on failure here, Drop runs: no flush, and the destination is untouched (the safe class, 05 §5.16)
    try w.Finish()                      // success path: required
}
```

The rule: **a `@must_finish` value that reaches the end of its scope on a normal
path, without being moved or passed to a `take self` method declared in its
type's own module, is a compile error.** On early exits (failure, cancellation)
its `Drop` runs. The check is local to one function body; it is the same flow
analysis that finds use after move. It makes a forgotten flush (Rust's silent
`BufWriter` drop) a compile error, without Buk's disposition vocabulary. Std's
real type is `fs.AtomicFile` (D-139). A
`take self` method declared outside the type's module, in an `extend` block of
another module, runs `Drop` at its end and discharges nothing (D-117), so no
outside code can skip a flush or an unlock.

## 4.3 Kinds, Copy-ness and the boundary rules

The first draft of this section had eight holes. The adversarial semantics
reviews found them, and later more, by building programs that the draft rules
would accept but that left views dangling or aliased
([review-notes.md](review-notes.md), [reviews/round3-semantics.md](reviews/round3-semantics.md)).
Each hole is closed by an amendment to one rule row, never by a new rule: the
table still has 27 of its 30 rows. This is why the Phase 1 generator and oracle
(§4.13) come before any compiler: a paper model of borrowing is not
trustworthy until a machine has attacked it.

### Kinds are declared

| Kind | Types | Copy? |
| --- | --- | --- |
| **scalar** | integers, floats, `bool`, `rune`, enums without payloads | Copy |
| **owned** | Structs and enums without `view`; `String`, `Box[T, A]`; containers whose type arguments are owned; owned function types `take (A) => R` | Move, unless the type declares `@derive(Copy)` |
| **view** | `str`, `T[]`, `view T`; `change T`; declared `view struct` and `view enum`; borrowing lambdas; function types `(A) => R` and `change (A) => R` (the lambda mutates a capture); generic instances with a view-kind argument (`List[str]`, `?str`, `List[int, mem.Borrowed[mem.FixedBuffer]]`); `view any I` (dispatches only look methods) and `change any I` (dispatches every method) | `str`, `T[]`, `view T` and `view any I` are Copy. A declared type is Copy **only if** it declares `@derive(Copy)`, which is rejected unless every field is Copy, every view is shared and the type has no `Drop` (D-118). A function value is Copy only if every capture is Copy and none is a `change` view. A generic instance is Copy only if the generic is declared Copy and every argument is Copy, so `List[str]` is move-only (D-48). Anything containing a `change` view or a `change` function is move-only. |

A fixed array `T[N]` has the kind of `T`.

**Static views.** A view whose dependency set is exactly *static* (`from()`) may be typed `static str`, `static T[]` or `static view T`. Only string literals, `const` items and `embed(...)` results are static; nothing converts into a static view. A static view is Copy and counts as **owned** for containment, so an owned struct may hold one. This is Rust's `&'static str` field, which the census found common in metadata tables ([19-borrowing-impact](19-borrowing-impact.md)).

**Constants.** A `const` item is one place in static memory, never a fresh copy
per use, and its type must be `Shareable` (ZK0117, D-113). So
`const C = Cell[int].New(0)` is rejected: `Cell` is `local`, and any task could
name it. `StaticCell`, `Atomic` and `Mutex` constants are allowed. A `const`
with an `@interior` part lives in writable static memory; every other `const`
is read-only. A `const` whose type needs drop is rejected (D-55).

Kind is part of a type's declaration, never inferred:
- A struct or enum that is not marked `view` may not contain a view-kind field
  or payload.
- `@derive(Copy)` on a type that contains a `change` view, a `change` function,
  a non-Copy field or a `Drop` is rejected.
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
- function-typed parameters;
- an `in` allocator of the **borrowed** class, such as a fixed buffer or a
  scratch region (D-292, §4.6). It is always a shared borrow: a list built in a
  caller's buffer borrows that buffer.

These cannot:
- scalars (except a scalar receiver whose method returns a view of it);
- an `in` allocator of the static or counted class, because its containers
  carry no loan (§4.6);
- `take` parameters as borrows. A `take` parameter of view kind is a source in
  inherit mode.

**Which source, from the signature alone.** Rules E1–E4 apply only when the
result is a view kind for every choice of the function's type arguments. A
result that is a view kind only through type parameters, such as `T`, `?T` or
`List[R]`, gets rule G alone, so `Pop(change self): ?T` moves an element out
without borrowing the list.

| Rule | Applies when | Dependency |
| --- | --- | --- |
| E1 | The function is a method | `self` |
| E2 | The result is a changeable view and exactly one parameter is `change` | that parameter |
| E3 | The result is a read-only view and exactly one parameter can be a source | that parameter |
| E4 | Otherwise | `from(a, b)` is required. The compiler offers the exact set it computed from the body as a machine-applicable fix. `from()` (empty) means static storage, such as a string literal. |
| G | The result's type mentions a type parameter `T` | It also inherits the sources of every argument whose type mentions `T`. The set is closed over function types: if `f: (T) => R` and the result mentions `R`, then `T` counts too, so `MapEach(items, f)` depends on `items` and `f` without a `from` (D-112). G only adds inherit members; it never weakens a borrow that E1–E3 chose, so `List[String].Get(0)` borrows the list. This is Rust's "lifetimes inside `T`" without names. |
| F | A call through a function value | Depends on every source-capable argument, each in its own mode (an owned look argument is borrowed and passed by reference), and inherits the function value's captures. It does **not** borrow the function value: a lambda may never return a view of its own environment (D-110), so the result may outlive the lambda. The write-back rules W1 and W2 below apply as at a named call, with the flows read from the function type. |

**Which mode:**
- A dependency is *inherit* only when one of these holds:
  - the source's type is a builtin shared view (`str`, `T[]`, `view T`,
    `view any I`, a static view, a non-`change` function type, or `?`, a tuple
    or an array of these), and the result contains no `change` view;
  - the source is a view-kind `take` parameter;
  - rule G or F gives it;
  - the method declares `like(self)`.
- In every other case the dependency is *borrow*. That includes every user
  `view struct` or `view enum`, whatever fields it has (D-111), anything reached
  through a `change` field (a reborrow), and anything derived from an owned
  value, including `List[str]`.
- An explicit `from(self)` is borrow. `like(self)` declares inherit, and the
  body is checked against it: only views copied out of the struct's shared view
  fields satisfy it.
- So `tokens.Next()` on a view struct over `str` yields tokens that outlive the
  step, because `Iterator.Next` declares `like(self)`. `list.Get(0)` on a
  `List[str]` borrows the list, so `list.Clear()` while the element is live is
  rejected.

This is Rust's elision rule. `fn peek(&self) -> &str` borrows `self`, and a
method that returns the input's lifetime writes `-> &'a str`; Zaken writes
`like(self)` there. The default never depends on a struct's fields, so adding a
private owned field to a view struct changes no caller (D-111 replaced the
earlier structural default, which did).

```zaken
// corpus: reject ZK0120
// R2-5: the same lexer with and without `like(self)`
view struct Lexer {
    text: str
    pos: int

    func Peek(self): ?str {                        // default: the token borrows the lexer
        return if self.pos < self.text.Len() { self.text[self.pos..self.text.Len()] } else { none }
    }
    func PeekText(self): ?str like(self) {         // inherit: the token views `text` only
        return if self.pos < self.text.Len() { self.text[self.pos..self.text.Len()] } else { none }
    }
    func Advance(change self) { self.pos += 1 }
}

func Demo(change lx: Lexer) {
    let kept = lx.PeekText()!                      // survives Advance: it holds `text`'s loans
    let tied = lx.Peek()!                          // borrows `lx`
    lx.Advance()                                   // ZK0120: `tied` still borrows `lx`
    Use(kept, tied)
}
func Use(a: str, b: str) {}                        // a sink: each argument is a use
```

**Passing follows the signature.** A look parameter that is a borrow-mode
dependency, or a borrow-mode W1 flow, is passed by reference. An inherit-mode
source does not refer to the parameter's own storage, so a `str` is still
passed by value. Every other look parameter is passed by value or by reference
according to its size and Copy-ness, never according to the body (D-49). A
receiver of scalar kind whose method returns a view of it counts as a
borrow-mode source, so it is never copied into the callee's frame.

### Writes into `change` parameters

A callee can store a view into a `change` parameter: `list.Push(w)` where the
list is a `List[str]`. Two review rounds showed that untyped write-back is
either unsound or over-constrains ordinary I/O. The rule is therefore
**type-directed**, which keeps it signature-local. It rests on one definition
(D-112): a type **mentions** another when the other is the type itself or one
of its components, transitively. The components are generic arguments, element
types of arrays, slices and pointers, the targets of `view T` and `change T`, the
payload of `?T`, the parameter and result types of function types, and the
field types of a `view struct` or `view enum`.

- **W1, in the callee.** A view may flow into a `change` parameter only if that
  parameter's declared type mentions the view's type, or mentions a type
  parameter that the view's type mentions.
  - `List[T].Push(change self, take x: T)` lets `x` flow into `self`.
  - `view struct Lexer { toks: List[str] }` mentions `str` through its field,
    so `Emit(change self, t: str)` may push `t`.
  - `Write(change self, buf: byte[])` on a `File` lets nothing flow, so `buf` is
    free again when `Write` returns. A sink that holds `out: change byte[]` does
    not mention `byte[]` either: `change byte[]` mentions `byte`.
  - At every exit, a `change` parameter may hold loans only from its entry
    sources and from the arguments allowed to flow into it.
  - The same flows exist into a look parameter whose type has an interior cell
    that may hold a view (`n: view Node` with `next: Cell[?view Node]`), so a
    helper `Link(n, m)` can link arena nodes. Such a flow is checked at the
    caller by W3 instead of being absorbed.
- **W2, at the caller.** After the call, **the places behind** each `change`
  argument absorb the sources of the arguments allowed to flow into it. This
  holds for named calls and for calls through function values.
  - The rule acts on the borrowed place, not on a temporary reborrow:
    `Fill(change arr[..], tmp.AsStr())` makes `arr` depend on `tmp`.
  - An owned argument passed by look contributes a borrow of its place.
- **W3, interior mutability.** Only the single-task cells `Cell` and `RefCell`
  (both `local`) may hold a view-kind `T`. Each store (`Set`, `Replace`, a write
  through a guard, a flow into an interior look parameter) checks, in the
  caller's body, that each of the stored view's loans is covered by a loan of
  the container on the same or an enclosing place, with the same or a stronger
  kind (D-50). That is invariance as a local check. Each arena node is its own
  loan on the arena, so `Cell[?view Node]` passes. The store also adds its loans
  to the container's owner, so moving the owner conflicts. `Mutex`, `RwLock`,
  `Shared`, `AtomicShared` and `Channel` require `T: Owned`, so a task can never
  leave a view of its own frame in a cross-task container.
- **Guards** (D-116). `RefCell.Borrow`, `RefCell.BorrowChange`, `Mutex.Lock` and
  `RwLock.Read`/`Write` return guard values: view structs with a `Drop` that
  releases the flag or the lock. A guard borrows its container, and every view
  taken through it (`g.Value()`, `g.ValueMut()`) borrows the **guard**, by the
  borrow default above. No view of the protected value outlives the guard, so
  none survives the unlock.

### Examples

```zaken
// corpus: accept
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

export func Trim(s: str): str { return s }                  // E3, inherit (shared view source)
export func FirstWordMut(change buf: byte[]): change byte[] { return change buf[0..1] }   // E2, borrow (exclusive)
export func Name(k: Kind): str from() { return "kind" }     // static: returns literals only
export func ToList[I: Iterator](take it: I, in alloc): List[I.Item] {   // G: inherits its sources
    var out = List[I.Item].New()
    for x in take it { out.Push(take x) }
    return out
}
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
- **Evaluation order** is left to right, receiver first (D-290). Every example
  in this chapter holds under it.
- **Two-phase `change` arguments.** The exclusive loan of a `change` argument
  is reserved while the other arguments are evaluated and activates when the
  call starts, so `list.Push(list.Len())` is accepted (D-52). Before
  activation the reserved loan permits only shared access.
- **Every argument stays live through the call.** At activation, the loans the
  other arguments hold are live, so `AppendAll(change xs, xs.AsSlice())` and
  `list.RetainWhere((x) => list.Len() > 0)` are rejected: the callee would
  mutate the list while the argument reads it. Two `change` arguments on
  overlapping places conflict (`Swap(change x, change x)`), while disjoint
  fields do not (`Swap(change p.a, change p.b)`).
- A view built from other views takes their loans.
- **Loans are transitive.** A loan on place `p` includes the loans held by
  `p`'s value. Borrowing `xs: List[str]` keeps the text the strings view frozen
  as well.
- **Access through a view** to what it refers to is an access to every place in
  the view's loan set, and also a use of the view. It conflicts with live loans
  other than those the view itself holds. That exclusion applies only behind
  the view's pointer: a view struct's own inline fields are checked against
  every loan, so `s.v = s.own.AsStr(); s.own.Clear(); Print(s.v)` is rejected.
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
// corpus: accept
// Zaken proposal — NLL problem case #3 (H1b)
func GetOrInsert(change m: Map[String, int], key: str, in alloc): change int {
    if m.GetMut(key) is .Some(v) { return v }    // the loan is held only on this path
    m.Insert(String.From(key), 0)
    return m.GetMut(key)!
}
```

**Drops and views.**
- All drops and `defer` blocks run in one reverse order of declaration.
- Dropping a value whose drop glue reads views is a use of those views at the
  end of the scope. This holds at any depth: a struct with no `Drop` of its own
  that contains a guard whose `Drop` reads a view is drop-live, as is a list of
  such structs (`drop_uses_loans`, R23). Std containers declare, as a stated
  `unsafe` obligation, that their own `Drop` reads no views (`@may_dangle`). That
  exempts only element types whose drop glue reads no views. This is Rust's
  `may_dangle`, kept inside Std.
- A `take self` method declared in the type's own module ends by dropping the
  remaining fields, and `Drop` does not run. A `take self` method declared
  elsewhere runs `Drop` at its end (D-117).
- Partial moves out of a type that has `Drop` are forbidden, with one
  exception: a `take self` method may destructure `self`
  (`let {a, b} = take self`). That does not run `Drop`, and it is the one
  permitted way to move fields out of a `Drop` type (D-64).
- Destructuring moves each field in declaration order. A view field that views
  a sibling owned field (a self-loan) conflicts with that field's move.

## 4.5 View structs, containers, lambdas and iteration

**View structs** hold views, Copy data **and owned values** (decision D-36, supported by the census in [19-borrowing-impact](19-borrowing-impact.md)). All their view fields share one dependency set; their owned fields are dropped with them. A view of an owned field borrows the struct, so owning fields adds no new soundness question. A view struct is Copy only when it declares `@derive(Copy)`, which needs every field Copy and every view shared; one with a `change` view or an owned non-Copy field is move-only. This lets a compiler pass context hold its borrowed input and its owned scratch state in one struct, as Rust's `struct Ctx<'a> { input: &'a [T], scratch: Vec<U> }` does.

Every method of a view struct that returns a view **borrows the struct by
default**, whatever the fields (D-111). A method that returns only views copied
out of the struct's shared view fields writes `like(self)` to inherit, and its
body is checked against it. Anything reached through a `change` field reborrows
`self`.

**Generic containers instantiated with views are view kinds.** `List[str]` is
an owned list whose elements view something else, like Rust's `Vec<&str>`.
Its methods follow the ordinary rules: `Get` borrows the list. A function can
build and return one:

```zaken
// corpus: accept
// Zaken proposal
export func Words(text: str, in alloc): List[str] {   // E3: text is the only source; inherit
    var out = List[str].New()
    for w in text.Split(" ") { if w.Len() > 0 { out.Push(w) } }   // W1: out takes text's sources
    return out
}
```

**Owned types never hide a borrow.** A view-kind field in a non-view struct is
an error:

```text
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
- Capture is inferred from use. A Copy value is copied, unless the body
  mutates it or takes a view of it, in which case it is captured by `change` or
  by look. `() => b.Bytes()` therefore views `b`, not a copy.
- **A lambda never returns a view of its own environment** (D-110). Its result
  may view its parameters and what its look captures view. A view of a
  moved-in or copied capture, or of anything reached through a `change`
  capture, is rejected (ZK0126). Rust's closures have the same rule. Because of
  it, a call through a function value never borrows the function value, and a
  lazy adapter such as `Map` can conform to `Iterator`.
- The function type `(A) => R` is a view kind; it may hold borrows. A lambda that
  mutates a capture has type `change (A) => R`, which is move-only and needs
  `change` access to call (Rust's `FnMut`). A lambda that captures a `local`
  value has a `local` function type, and the compiler rejects coercing it to a
  non-`local` one (ZK0132). The spelling of such a type is `local (A) => R`, as
  in `List[local take (Event) => void]` ([design/02](design/02-syntax.md) §4.4 `FuncType`).
- `take (A) => R` is the owned function type. Only lambdas whose captures are
  all owned fit it. In 1.0 an owned lambda may not mutate its captures;
  mutable owned state goes through `Cell` (D-51).
- **No lambda allocates silently** (D-96). A borrowing lambda's environment
  stays in the frame that created it and is never boxed. A `take (A) => R`
  value stores up to 4 words of captures inline (D-61). A larger environment is
  boxed only in an `in` allocator of the static or counted class whose
  `Failure` is `Never`. Without one in scope, the lambda is rejected (ZK0133).
  The fix-its are to capture one view struct of at most four words, or to box
  the state explicitly with `Box.New(state, in: …)` (D-222).
- Storing a callback in an owned struct, a `List` or a task needs
  `take (A) => R`.
- A parameter of type `(A) => R` accepts every non-mutating lambda. A
  mutating lambda needs a `change (A) => R` parameter, so a Copy function value
  can never duplicate mutable captures (D-51). A `change (A) => R` parameter
  also accepts a non-mutating lambda (D-168), which is why `task.Within` takes
  `f: change () => T fails E`.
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
// corpus: parse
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
  a generic `ToList` must keep items past the next call. Their lambdas take the
  item by `take`, because the item is a local of `Next`
  ([design/06](design/06-borrowck.md) §10.5).
- A `Cursor` has a smaller set (`ForEach`, `Count`, `Find`) and a
  `ToOwnedList`, which copies.
- A slice iterator is a view struct and an `Iterator`. A line reader that owns
  its buffer is a `Cursor`.

**Must-finish values** may be held in locals, in parameters and in fields of
other `@must_finish` types, which must finish them in their own `Finish`. They
may not be type arguments of other generics, so `List[FileWriter]` is rejected.
`?T` and `Result[T, E]` propagate must-finish structurally instead, and an
exhaustive `match take` discharges it, so `attempt FileWriter.Create(p)` works.
A container would drop them silently on its normal path. This is the price of
dropping Buk's MustDrop permission bounds; Std provides `WriterSet` for the
rare case that needs many.

## 4.6 Allocation, arenas and the stack

This section is the user-facing summary of four owner and design decisions:
allocator totality (D-93), the handle classes (D-104), allocator type
parameters (D-105) and the stack as a first-class home (D-96). The Std
mechanics are D-210–D-214 and D-222, and the borrow rule for borrowed
allocators is D-292. The normative Std design is
[design/16-memory-control](design/16-memory-control.md); the borrow rules are
R5, R24 and R26 of [design/06](design/06-borrowck.md).

**One mechanism for every allocator.** A function that allocates declares one
allocator parameter, `in alloc`. Callers forward theirs automatically, or pass
one explicitly with `in: arena`. This is Buk's `in storage` destination, kept
because it makes allocation visible in signatures and nearly invisible at call
sites (`dogfood/bsum/src/main.buk:22-24,95-113`).
- Anything that conforms to `mem.Allocator` fits the slot: an arena, scratch,
  bump, pool, slab, fixed buffer, page, general-purpose or debugging allocator,
  or a user's own. There is no privileged arena path.
- An untyped `in alloc` is an implicit allocator type parameter whose
  exhaustion aborts, so its body writes no `try` for allocation. A typed
  `in alloc: A` admits every allocator, and its signature declares
  `fails A.Failure`. Failure is part of the allocator's type, so there are no
  `Try…` twins (D-210, D-211).
- Allocation calls monomorphize on the allocator type, so an allocation is a
  direct, inlinable call (16 §7.1).
- Containers take their allocator as a type parameter with a default:
  `List[T, A: Allocator = mem.Heap]`. `List[int]` in a parameter type means
  `List[int, mem.Heap]`; in a constructor the allocator is inferred from the
  `in` argument (D-105). The costs of that choice are in §4.9.

**No ambient heap.** `mem.Heap` has no public constant. A heap is reachable only
through `Main`'s `in` slot, or by explicit construction over the page
allocator. A `Main` declared without `in` reaches no heap at all, and a call
that needs an allocator where none is in scope is rejected (ZK0173, D-214).

**Handle classes.** A container keeps a handle of its allocator. The handle's
class is declared by the allocator's type (its `Stored` type), never inferred
(D-104, D-212):

| Class | Examples | What a container keeps | Price (E) | Borrow rule (R26) |
| --- | --- | --- | --- | --- |
| Static | `Heap`, `Page`, `GeneralPurpose`, `FallibleHeap` | nothing: a zero-size handle | none | none: the container is owned and may go anywhere |
| Counted, `local` | `Arena`, `Slab` | one word, the allocator's state | one non-atomic increment when a container is created and one decrement when it is dropped (≈ 1 ns each, E) | a `Reset` or drop of the allocator while a container lives **aborts** |
| Counted, `Shareable` | `SharedArena` | one word | one **atomic** increment and decrement per container lifetime: about 5–20 ns each uncontended on x86-64 and AArch64, more when tasks contend for one cache line (E; the cost row of 12 is requested from the compiler writer) | the same abort, across tasks |
| Borrowed | `FixedBuffer`, `Scratch[N]`, `Bump`, `task.Scratch()` | one word: a view of the allocator (`mem.Borrowed[X]`) | none | the `in` argument is a borrow-mode source (D-292), so the container is a view kind: it cannot escape the allocator's frame or enter an owned value, and a reset or drop while it lives is a **compile-time** error |

The counted handle's count is atomic exactly when the allocator is `Shareable`,
and non-atomic when it is `local`. The price is paid per container lifetime,
never per allocation. Passing `in:` never touches a count; only creating a
container does (16 §3.3). The erased handle `mem.AnyAlloc` may hold static and
counted handles only, because erasing a borrowed handle would put a view into an
owned value (R4, ZK0113).

**A borrowed allocator is checked at compile time:**

```zaken
// corpus: reject ZK0180
// A1 and A4 (D-292): a list built in the caller's buffer and returned; then a reset while it lives
import std/mem

func Words(text: str, in alloc): List[str] {          // with a borrowed `in`, the result borrows the allocator
    var out = List[str].New()
    for w in text.Split(" ") { if w.Len() > 0 { out.Push(w) } }
    return out
}

func Count(text: str): int {                          // no `in` slot: this function reaches no heap
    var storage = u8[4096]{}                          // zeroed, in this frame
    var fixed = mem.FixedBuffer.Over(change storage[..])
    let words = Words(text, in: fixed)                // S = mem.Aborting[mem.Borrowed[mem.FixedBuffer]] (16 IN-3): depends on `text`, borrows `fixed`
    let n = words.Len()                               // accepted so far (A1)
    fixed.Reset()                                     // ZK0180: `words` still borrows `fixed` (A4)
    return n + words.Len()
}
```

Storing `words` in an owned struct is ZK0110, and returning it from `Count` is
ZK0126, because it borrows a local. Every one of these is found by the compiler,
at no run-time cost.

**Arena views.** `arena.New(take v)` takes `look self` and returns a `view T`
that borrows the arena:
- Many allocations coexist.
- `T` may not have drop glue: `Arena.New` requires the bound `T: NoDrop`
  (D-54). Arena memory is released wholesale, and a destructor that read its
  neighbours through `Cell` views could read freed nodes.
- A graph of arena nodes mutates through `Cell` fields, which is the Rust
  `&'arena` plus `Cell` pattern.
- `arena.Reset()` takes `change self`, so a reset while any arena view is live
  is a compile-time error:

  ```text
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

**The stack is first-class** (D-96). A program that never touches a heap is
fully functional and fast:
- **Fixed arrays are values.** `u8[4096]{}` is zeroed, `u8[_]{1, 2, 3}` infers
  its length, and `u8[2][3]{{…}, {…}}` nests (D-103). A `T[N]` lives inline
  wherever its owner lives: a frame, a field, a static. It is Copy when `T` is.
  Slicing it (`buf[..]`) gives a view that borrows the array.
- **No implicit heap allocation anywhere in the language.** No builtin
  operation allocates. Every allocation goes through an `in` allocator that a
  signature names. A closure environment is boxed only as stated above, and
  never silently.
- **Recursive types need explicit indirection.** `struct Node { next: ?Node }`
  is a type error with a fix ([06-types](06-types.md)). The indirection names
  its allocator: `Box[Node, A]` built with `Box.New(take n, in alloc)`, a
  `Pool` handle, or an index into a `T[N]` or an inline list.
- **Result placement is guaranteed.** A call's result is constructed directly
  in the place that receives it: a `let` or `var` binding, a field of a struct
  literal, an element of an array literal, a `take` argument, or the caller's
  own result when the call is the operand of `return`. No intermediate copy is
  made, in every build profile, so returning a `u8[65536]` copies nothing. The
  codegen rule behind this guarantee is the result-destination (`SRet`) rule of
  [design/09-codegen](design/09-codegen.md) §7.3, stated normatively as RP-1–RP-8
  in [design/05-mir](design/05-mir.md) §7.13 (D-195). A view result is two words and needs no
  placement.
- **Large frames are safe.** Frames get stack probes, and
  `zaken query frame-size` reports them. Task stacks are reserved virtual
  ranges, committed lazily, that never move, because views point into them
  (D-140). There is no VLA or `alloca` in 1.0. The per-task scratch region
  (`task.Scratch()`, a borrowed allocator reset when its frame drops, D-141)
  replaces them at a stated price.
- **Std's stack-first types** keep their storage inline: `InlineList[T, N]`,
  `InlineString[N]`, `InlineMap[K, V, N]`, `Ring[T, N]`, the spilling
  `SmallList` and `SmallString`, and `fmt.To(change buf, $"…")`, which formats
  into a caller's buffer. Their exhaustion is a reported `mem.OutOfMemory`
  (16 §4.4).

**A zero-heap program.** `Main` has no `in` slot, so no heap is reachable, and
`zaken audit memory --level heap-free` proves it over the whole program
(D-216). Every buffer is a `T[N]` value, a list lives in a stack buffer, a
recursive structure uses indices, and a borrowing lambda allocates nothing. A
longer version, a log tally with its audit report, is
[design/16](design/16-memory-control.md) §7.8.

```zaken
// corpus: accept
// S1 (D-96, D-214, D-216): no heap is reachable from this program
import std/io
import std/mem
import std/fmt
import std/collections

struct Edge {
    to: int                                           // an index, not a view: recursion without a Box
    next: int                                         // -1 ends a node's edge list
}

export func Main(args: str[]): int fails io.IoError | mem.OutOfMemory {
    var heads = int[64]{}                             // T[N] values in Main's frame
    var edges = collections.InlineList[Edge, 256].New()
    var storage = u8[8192]{}
    var fixed = mem.FixedBuffer.Over(change storage[..])
    var names = List[str].New(in: fixed)              // List[str, mem.Borrowed[mem.FixedBuffer]]
    try names.Push("root")
    try edges.Push(Edge{to: 1, next: -1})
    heads[0] = 0
    let target = (i: int) => edges.Get(i)!.to         // a borrowing lambda: its environment stays here
    var out = u8[128]{}
    let line = try fmt.To(change out[..], $"{names.Len()} names; edge 0 goes to {target(heads[0])}\n")
    try io.Out.WriteAll(line.Bytes())
    return 0
}
```

**Exhaustion.** Failure is part of the allocator's type (D-211). `mem.Heap`
aborts on exhaustion, as Go, Rust's default and most C++ programs do. A
reporting allocator (`FallibleHeap`, `FixedBuffer`, `Scratch` without spill)
makes every allocating call fail with `mem.OutOfMemory` through
`fails A.Failure` ([05-errors](05-errors.md) §5.7).

**The residual, stated plainly.** In Buk, a container outliving its arena was
to be a compile-time error carried by `backed_by` facts. In Zaken:
- it is a compile-time error for arena views and for every container over a
  borrowed allocator (a scratch region, a fixed buffer, a bump region, task
  scratch);
- it is a deterministic abort only for a container over a **counted**
  allocator (an arena or slab object) that is reset or dropped while the
  container lives (D-114, narrowing D-Q19).

That is a P2 trade ([02-philosophy](02-philosophy.md)). The abort is loud,
never undefined behaviour, and the first test that exercises the path finds it.
A program that wants the static check uses a borrowed allocator instead.

## 4.7 Runtime checks Zaken adds, and their costs

All costs are estimates (E) until the M2 benchmarks measure them.

| Check | Where | Cost | On failure |
| --- | --- | --- | --- |
| Bounds | Every index and slice | Compare and branch; often hoisted by LLVM | panic (abort) |
| Integer overflow | `+ - *` on fixed-width integers, every build | Branch on the overflow flag | panic (abort) |
| Counted allocator handle | Container creation and drop over an `Arena`, `SharedArena` or `Slab` | One increment and one decrement per container lifetime: non-atomic for a `local` allocator, atomic for a `Shareable` one (§4.6) | abort at a `Reset` or drop of the allocator with a nonzero count |
| Generational handle | `pool[handle]` | Load and compare, ≈ 4–6 instructions | `?T` or panic, by API choice |
| Dynamic borrow (`RefCell`-style) | `cell.Borrow()` and `BorrowChange()` | Flag check | panic |
| `GetDisjointMut(i, j)` | Distinct indices | One compare | `none` |
| Stack overflow | Guard page on every thread and task stack | None until hit | abort |

Borrowed and static allocator handles have no runtime check.

## 4.8 Shared ownership, interior mutability, graphs

Std supplies these types:

| Need | Type | Notes |
| --- | --- | --- |
| Shared ownership in one task | `Shared[T]`, `Weak[T]` | Non-atomic counts; the type is `local` |
| Shared ownership across tasks | `AtomicShared[T]` (an atomic count; `Shareable`, D-71) | Thread-safe; the contents must be immutable or synchronized |
| Mutation of shared data | `Cell[T]` (Copy values in and out), `RefCell[T]` (dynamically checked guard views), `Mutex[T]`, `RwLock[T]`, `Atomic[T]` | Guards are views that borrow the guard place (D-116), so they cannot be stored in owned structs |
| Graphs, parent links, ECS | `Pool[T]` with 64-bit generational `Handle[T]`; `SecondaryMap[K, V]` | Handles are Copy and escapable; a stale access is detected |
| Region graphs | `Arena` plus shared views (`view Node`) whose links are `Cell[?view Node]` fields | All nodes share one dependency, the arena |

```zaken
// corpus: accept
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

## 4.9 What programmers lose: the restructuring catalogue

Each entry is a rejected program, an accepted rewrite and its cost. Every one is
a mechanical rewrite that a diagnostic names, and none is a soundness gap. The
census ([19-borrowing-impact](19-borrowing-impact.md)) counted how often the
*type declarations* behind them occur in Rust code. It did not measure how
often programs hit them; the parsed audit of
[research/09](research/09-borrow-impact-census.md) §6 and the flagship friction
logs will.

| Lost capability (vs Rust or Buk) | Why it is gone | Replacement | Cost | Corpus |
| --- | --- | --- | --- | --- |
| References stored in ordinary structs | They need lifetime parameters, as in Rust, or inferred boundary facts, as in Buk | `view struct` (scoped), indices, `Handle[T]`, owned copies | one keyword, or an index | H2 |
| Several independent dependencies in one value | One dependency set per view value | Pass the second thing as a parameter, or store an index | one parameter per call | C1 |
| Disjoint field borrows through methods | Methods borrow all of `self` | Direct field access, or a splitting method | one method | C2, H8b |
| Keeping an element of `List[str]` past a mutation of the list | `Get` borrows the list | A copying accessor whose result is a view only through `T` (rule G alone) | one copy of two words | C3, P17 |
| Two exclusive views into one slice by index | Index projections always overlap | `SplitAt`, `GetDisjointMut` | one runtime compare | C4, H8c |
| Self-referential values | A view of oneself moves with the value | A range plus an accessor | a re-slice per access | C5, H7 |
| Observer graphs whose observers view the subject | Owned structs never hide a borrow | `Pool` handles and events | a handle check per access | C6 |
| Caches keyed by borrowed text | Map keys are owned (`K: Owned`) | Owned keys, looked up by `str` through `HashKey.View` | one allocation per inserted key | C7 |
| Stored long-lived callbacks capturing borrows | Owned structs never hide a borrow | `take` lambdas over `Shared[Cell[T]]` in a `local` registry, or `AtomicShared[Atomic[T]]` | a count per handler | C8, H4b, E15-1 |
| A `change List[int]` parameter given another allocator's list | Each allocator type is a separate type (D-105) | An `[A: Allocator]` parameter, or a slice view | one type parameter; one instance per allocator type, shown by the mono size report | C9, A6 |
| A lambda handing out views of its own captured state | A lambda never returns a view of its environment (D-110) | A struct with an E1 method | a named type | C10, N4 |
| An accessor returning a view of the input, by default | View structs borrow by default (D-111) | `like(self)` on the accessor | one clause, where Rust writes `'a` | C11, NR1 |
| Arena-backed containers outliving a counted arena, checked statically | Removed `backed_by` facts | Deterministic abort; a borrowed allocator for the static check | the count (§4.6) | F7b, A4 |
| Some cases Polonius accepts (linked-list cursor reborrowing) | Restricted view model | Handles | a handle check | — |
| Borrowed failure payloads (Buk FR1) | Errors are owned values | Copy the needed context into the error | one copy on the failure path | — |
| Separate dependencies for the parts of a tuple result | A tuple result has one dependency set | Return a `view struct`, or split the call | one type | — |
| Storing a lazy adapter over a borrowing lambda | It is a view kind; an owned struct cannot hold it | Collect the results, or capture with `take` | one collection | — |
| Must-finish values as generic type arguments | A generic body cannot prove it reaches `Finish` | A concrete wrapper type, or `Finish` before storing | one type | — |

```zaken
// corpus: reject ZK0120
// C1: one dependency set; the renderer borrows the frame and the cache together
view struct Renderer {
    out: change byte[]
    glyphs: view GlyphCache
}
func Rejected(change frame: byte[], change cache: GlyphCache) {
    let r = Renderer{out: change frame, glyphs: view cache}
    cache.Warm()                                   // ZK0120: `r` still borrows `cache`
    r.Draw("x")
}
func Accepted(change frame: byte[], change cache: GlyphCache) {
    cache.Warm()
    DrawText(change frame, cache, "x")             // the cache is a parameter of each call instead
}
```

```zaken
// corpus: reject ZK0120
// C2 (H8b): methods borrow all of `self`; fields or a splitting method do not
struct Point {
    x: int
    y: int
    func XMut(change self): change int { return change self.x }
    func YMut(change self): change int { return change self.y }
    func SplitXY(change self): (change int, change int) { return (change self.x, change self.y) }
}
func Rejected(change p: Point) {
    let a = p.XMut()
    let b = p.YMut()                               // ZK0120: `a` still borrows all of `p`
    a += b
}
func Accepted(change p: Point) {
    let (a, b) = p.SplitXY()                       // one call, disjoint results
    a += b
}
```

`SplitXY` needs no `unsafe`: the two views are of disjoint fields, so its body
passes the return check. Only splits by index (`SplitAt`) need Std's `unsafe`.
Direct field access (`let a = change p.x; let b = change p.y`, H8a) needs no
method at all.

```zaken
// corpus: reject ZK0120
// C3 (P17): `Get` borrows the list; a copying accessor whose result mentions only `T` does not
func Rejected(change words: List[str]) {
    let first = words.Get(0)!                      // borrows `words` (E1)
    words.Clear()                                  // ZK0120
    Use(first)
}
func Accepted(change words: List[str]) {
    let first = words.GetCopy(0)!                  // `?T`: rule G alone; the copy inherits the text's loans
    words.Clear()
    Use(first)
}
func Use(s: str) {}                                // a sink: the argument is a use
```

```zaken
// corpus: reject ZK0120
// C4 (H8c): index projections overlap; `GetDisjointMut` checks `i != j` once
func Rejected(change v: int[], i: int, j: int) {
    let a = change v[i]
    let b = change v[j]                            // ZK0120
    a += b
}
func Accepted(change v: int[], i: int, j: int) {
    if v.GetDisjointMut(int[2]{i, j}) is .Some(pair) { pair[0] += pair[1] }
}
```

```zaken
// corpus: reject ZK0110
// C5 (H7): a value cannot view itself; store a range and re-slice on access
struct Doc {
    text: String
    title: str                                     // ZK0110: a view field in an owned struct
}
struct DocFixed {
    text: String
    title: Range[int]
    func Title(self): str { return self.text.AsStr()[self.title] }   // E1: borrows self
}
```

```zaken
// corpus: reject ZK0110
// C6: observers that view their subject cannot live in it; handles and events can
view struct Watcher { subject: view Subject }
struct Subject {
    watchers: List[Watcher]                        // ZK0110: `Watcher` is a view kind
}
struct SubjectFixed {
    pool: Pool[WatcherState]                       // owned watcher state, addressed by handles
    ids: List[Handle[WatcherState]]
    func Notify(change self, e: Event) {
        for h in self.ids.Items() { if self.pool.GetMut(h) is .Some(w) { w.Seen(e) } }   // disjoint fields
    }
}
```

```zaken
// corpus: reject ZK0113
// C7: map keys are owned; look them up by `str` through `HashKey.View`
func Rejected(text: str, in alloc): int {
    var seen = Map[str, int].New()                 // ZK0113: `Map` requires `K: Owned`
    return seen.Len()
}
func Accepted(text: str, in alloc): int {
    var seen = Map[String, int].New()
    for w in text.Split(" ") {
        if !seen.Has(w) { seen.Insert(String.From(w), 1) }   // lookup by `str`; one allocation per new key
    }
    return seen.Len()
}
```

```zaken
// corpus: reject ZK0130
// C8 (H4b, 15 §15.1): a stored callback owns its captures
@local
export struct Bus {
    handlers: List[local take (Event) => void]     // `local`: handlers may capture `Shared` (spelling requested)
    export func On(change self, take h: local take (Event) => void) { self.handlers.Push(take h) }
}
func Rejected(change bus: Bus) {
    var count = 0
    bus.On((e) => { count += 1 })                  // ZK0130: the lambda borrows `count`
}
func Accepted(change bus: Bus, in alloc) {
    let shared = Shared.New(Cell.New(0))
    let mine = shared.Clone()
    bus.On(take (e) => mine.Value().Set(mine.Value().Get() + 1))
}
```

```zaken
// corpus: reject ZK0177
// C9 (A6, D-105): a parameter type names one allocator; an `[A]` parameter or a slice accepts every one
import std/mem
func Total(xs: List[int]): int { return xs.Len() }       // List[int, mem.Heap]
func TotalAny[A: mem.Allocator](xs: List[int, A]): int { return xs.Len() }
func TotalSlice(xs: int[]): int { return xs.Len() }
func Demo(arena: view mem.Arena) {
    var xs = List[int].New(in: arena)                    // List[int, mem.Arena]
    xs.Push(1)
    _ = TotalAny(xs)                                     // accepted: its own instance for mem.Arena
    _ = TotalSlice(xs.AsSlice())                         // accepted: no instance per allocator
    _ = Total(xs)                                        // ZK0177
}
```

```zaken
// corpus: reject ZK0126
// C10 (N4, D-110): a lambda cannot hand out a view of its own state; a struct method can
func Rejected(in alloc): take () => str {
    let s = String.From("x")
    return take () => s.AsStr()                    // ZK0126: `s` lives in the lambda's environment
}
struct Name {
    s: String
    func View(self): str { return self.s.AsStr() } // E1: the view borrows the `Name`
}
```

C11 is the `Lexer` example in §4.3.

## 4.10 Unsafe code and FFI

```zaken
// corpus: accept
// Zaken proposal (the pointer forms of D-79, spelled per D-103; design/15 is the authority)
extern "C" func strlen(s: u8[*:0]): usize
extern "C" func read(fd: c_int, buf: ?*change ffi.Void, n: usize): isize captures errno

export func ReadInto(fd: os.Fd, change buf: u8[]): int fails io.IoError {
    let n = unsafe "buf is exclusively borrowed and valid for buf.Len() bytes" {
        read(fd.raw, buf.Ptr(), usize(buf.Len()))
    }
    if n < 0 { fail io.IoError.FromErrno(errno) }   // errno captured inside the call
    return int(n)
}

export func CStrView(p: u8[*:0], owner: ffi.CBytes): str from(owner) {
    return unsafe "p points into owner's NUL-terminated allocation, valid while owner lives" {
        str.FromCStrIn(p, owner)                     // debug builds check the sentinel inside the block
    }
}
```

- Raw pointers (`*T`, `*change T`, `?*T`, the many-item `T[*]` and the
  sentinel-terminated `u8[*:0]`) can be created and cast in safe code but
  dereferenced only in `unsafe` ([20-ffi-unsafe](20-ffi-unsafe.md), D-91).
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
until the Phase-1 prototype checks them ([16-roadmap](16-roadmap.md)). The full
M1 input list, with every reviewer counterexample, is
[design/06](design/06-borrowck.md) §10.1 and §10.5.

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
| H7 | Self-referential value | reject; accept as a range plus an accessor | §4.9 C5 |
| H8a | Two `change` borrows of different fields in one body | accept | Field-sensitive places |
| H8b | Same, through two `change self` methods | reject; accept with direct fields | Methods borrow all of `self` |
| H8c | `SplitAt` / `GetDisjointMut(i, j)` | accept | One call, disjoint results; runtime `i != j` |
| H9 | Arena view used after `Reset` | reject | `Reset` needs `change self` |
| H9b | List over a `Scratch[N]` escaping the scratch's frame | **reject at compile time** (it was a runtime abort) | Borrowed class (§4.6, D-213) |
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
| H18 | `Stash2(change list, tmp.AsStr())`, then `tmp` dropped | reject | W2 (§4.3) |
| H19 | `Wrap[T](take x: T): Box[T]` with `T = str` | accept | Inherits by rule G (§4.3) |
| H20 | Copy receiver returning a view of itself | accept | The receiver is passed by reference |
| H21 | Child task borrowing a local declared inside the `scope` block | reject | Only owners declared outside the `scope` may be borrowed |
| H22 | User `Drop` on a view kind, with the source dropped first | reject | The drop uses the view after its source |
| H23 | Arena node graph mutated through `Cell` fields | accept | Shared views of arena storage; `Cell` copies in and out |
| H24 | A view struct that owns `rows: List[Row]`, its `Row(i)` result used after the struct drops | reject; a `like(self)` view of its input survives | Borrow by default (D-36, D-111) |

## 4.12 Before and after: one Buk function

```buk
// Buk — compiles today (lib/Std.Kernel/src/kernel.buk:50)
export func GetDisjointMut[T, const K: usize](change span: MutableSpan[T], indices: [usize; K])
    : [MutView[T]; K] fails DisjointIndexError [borrows(result, span), backed_by(result, span)]
```

```zaken
// corpus: parse
// Zaken proposal (Std)
export func GetDisjointMut[T, const K: int](change span: T[], indices: int[K]): ?(change T)[K]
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
- **No aborts.** Bounds, overflow, exhausted aborting allocators, stack
  overflow and the counted-handle check all abort.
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
   a dependency set, `from` and `like`, view structs, closures, scopes and the
   three allocator classes. Its rules are written as one table per construct.
   That is the in-body semantics table Buk never had (audit RC6).
2. **A prototype checker** over a toy IR. It must give the expected verdict on
   every case of [design/06](design/06-borrowck.md) §10.1 and §10.5, plus a
   **generated lattice** over the fourteen axes of design/06 §10.2: backing,
   producer, holder, route, conflict-op, timing, exit, passing, scope, drop,
   interior, dynamic, static and allocator class.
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
- its `from` set or `like(self)`, or the default rule that applies;
- the allocator class of its `in` parameter (D-292);
- its error set.

For each exported type it carries the kind, `@local`, needs-drop,
`drop_uses_loans` and must-finish, declared or computed from the type's
definition.

Every entry is a function of signature or type-definition text. The borrow part
of an exported signature fits in a few bytes, and the interface hash changes
only when a signature or a type definition changes.
