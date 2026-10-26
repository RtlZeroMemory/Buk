# Zaken engineering design: memory control (MEM)

Status: design for review. Nothing here is implemented, and no number in this document is a measurement. Every
performance figure is labelled **D** (derived from a cited measurement), **E** (estimated) or **U** (unanchored), and
is a target. Rule zero of [00-architecture](00-architecture.md) applies: a change to allocation, allocators, the `in`
slot or the stack-first containers names the `MEM` IDs it delivers or touches.

This document is the normative home of allocation and stack-first memory control (D-93, D-96, D-104, D-105). It
owns:
- the `mem.Allocator` interface: allocation, aligned allocation, in-place resize, release, zero-size rules and
  failure (§3.1);
- the `in` slot: typing, forwarding, elision and adaptation (§3.2);
- the handle classes of D-104, as each allocator declares them (§3.3);
- the allocator parameter of containers (D-105) and its inference (§3.4);
- erasure through `mem.AnyAlloc` (§3.5);
- the root allocator and the no-ambient-heap rule (§3.6);
- the declared facts `@noalloc` and `@no_panic` (D-99, §3.7);
- the Std allocator roster for 1.0 (§4.2);
- the alignment, resize and zero-size table (§4.3);
- the stack-first containers and formatting into fixed buffers (§4.4);
- the zero-heap audit (§7.7);
- the worked zero-heap program and the three acceptance programs (§7.8, §7.9).

The Std architecture, intrinsics and lang items are in [12-std](12-std.md), and the chapter summary is
[../10-stdlib.md](../10-stdlib.md) §10.8. The view rules that this document relies on are
[06-borrowck](06-borrowck.md) R1, R4, R5, R7 and R26. The runtime mechanics of the per-task scratch region are in
[10-runtime](10-runtime.md).

## 1. Purpose and scope

Zaken's memory control must be **total, zero-cost by default and easier than Zig's** (D-93):
- Anything that conforms to `mem.Allocator` can be the `in` allocator, with identical call-site syntax.
- Allocation in generic and Std code is monomorphized on the allocator type, so a bump allocation in a loop compiles
  to an add and a compare (§7.1).
- There is no hidden global heap. A program can run with no heap allocator reachable, and a tool proves it (§7.7).
- **Stack first** (D-96): a program with no heap allocation is fully functional and high-performance. Std gives it
  inline containers, fixed-buffer formatting, parsers that never allocate, and scratch storage.

Where Zaken's form costs less work than Zig's, the reason is this:

| Task | Zig 0.14 | Zaken |
| --- | --- | --- |
| Pass an allocator down a call chain | An explicit `allocator` argument at every call | Declared once per signature (`in alloc`) and forwarded with no syntax |
| Change the allocator of a subsystem | Change the argument at the root | Change the `in:` argument at the root, the same |
| Containers | Unmanaged containers take the allocator on every mutating call | A container keeps its handle (zero bytes for static allocators) |
| Dispatch | `std.mem.Allocator` is a pointer and vtable pair; an indirect call per allocation unless LLVM devirtualizes | Monomorphized and inlinable; erasure (`AnyAlloc`) is opt-in and priced |
| Out of memory | `try` on every allocating call | No `try` with an abort-class allocator; `try` only where the allocator reports (D-211) |
| Proving "no allocation" | Pass a failing allocator and test | Declared `@noalloc`, checked at compile time; whole-program audit |

**Non-goals:**
- No garbage collector, no tracing, and no reference counting that the program does not write (`Shared`,
  `AtomicShared`).
- No implicit heap allocation anywhere in the language (D-96). A construct that needs storage names an allocator.
- No variable-length arrays and no `alloca` in 1.0. The per-task scratch region replaces them, at the price stated
  in §6.2.
- No allocator selected by a global setting at run time. The one build option that changes an allocator's behavior
  is `GeneralPurpose`'s checked mode, which keeps the type.
- No static proof that a counted handle is the last one at `Reset`. That check is dynamic (an abort), as in 04 §4.6.
- No higher-kinded abstraction over allocators (D-100). Each container takes its allocator as an ordinary type
  parameter.

## 2. Owner

| Path or mechanism | Owner | Implements | Review tier |
| --- | --- | --- | --- |
| `std/mem` (the interface, the roster, `AnyAlloc`, `OutOfMemory`) | MEM (this document) | Std writers | 3 (every module contains `unsafe`) |
| `std/collections/inline`, `std/text/inline`, `fmt.To` | MEM (this document) for semantics; STD ([12-std](12-std.md)) for naming and layout | Std writers | 1, or 3 where a module contains `unsafe` |
| The `in`-slot typing, elision and adaptation; the `@noalloc`/`@no_panic` check | MEM (rules); TYP ([04-types-hir](04-types-hir.md)) | TYP writer | 3 |
| The allocator rows of the view rules (R5, R26) | BCK ([06-borrowck](06-borrowck.md)) | BCK writer | 3 |
| Passing an `in` argument; the fresh-allocation facts; the bump fast path | CG ([09-codegen](09-codegen.md)) | CG writer | 3 |
| The per-task scratch region (`task.Scratch()`, `task.ScratchFrame`, D-141) and the runtime's own storage | RT ([10-runtime](10-runtime.md)) | RT writer | 3 |
| `zaken audit memory`, `zaken query alloc-sites` | MEM (semantics); DIAG ([11-diagnostics-tooling](11-diagnostics-tooling.md)) | DIAG writer | 1 |

## 3. Interfaces

### 3.1 The allocator interface

```zaken
// corpus: parse
// std/mem: Zaken proposal (Std). L15 is the lang item; its members are Allocator, Stored, Failure and Aborting.
@lang(.Allocator) export interface Allocator {
    type Stored: Allocator                       // what a container keeps (§3.3); Stored.Stored == Stored
    type Failure: Error = Never                  // Never: exhaustion aborts inside the allocator; OutOfMemory: reported

    func Allocate(self, size: int, align: int): *u8 fails Failure      // size > 0; align a power of two ≤ 4096
    func Resize(self, p: *u8, oldSize: int, newSize: int, align: int): bool   // in place only; false: the caller moves
    func Remap(self, p: *u8, oldSize: int, newSize: int, align: int): ?*u8 fails Failure { return none }  // may move
    func Release(self, p: *u8, size: int, align: int)                   // size and align as allocated
    func Retain(self): Stored                    // static: a copy; counted: count + 1; borrowed: a view of self
    func OrAbort(self): Aborting[Stored] { return Aborting[Stored]{ inner: self.Retain() } }
}
export struct OutOfMemory { export requested: int
    export align: int }
extend OutOfMemory: Error, Display
export func Dangling(align: int): *u8            // a non-null, aligned address for zero-size storage; never dereferenced
```

The contract of a conformance, which every conforming type asserts with `@trusted("reason")` on its `extend` (item
7):
1. `Allocate` returns a block of at least `size` bytes, aligned to `align`, that no other live block overlaps. The
   block stays valid until it is passed to `Release` or the allocator's own reset, whichever comes first.
2. `Allocate` is never called with `size == 0`. Containers use `Dangling(align)` for empty and zero-size storage.
   `Debug` and `Test` abort on a zero-size request; other allocators may return `Dangling(align)` (§4.3).
3. With `Failure == Never`, exhaustion calls `Panic(.OutOfMemory, …)` inside `Allocate`. No other failure exists.
4. `Release` and `Resize` receive the size and alignment that the block has at that moment. A mismatch is undefined
   behavior in release builds. `Debug` and `Test` detect it and abort.
5. All methods take `self` by look. State changes go through `mem.Interior` (L16), so an allocator is used through
   shared views. `local` and `Shareable` are declared on the type, as everywhere (04 §4.8).
6. **Stored types.** `Stored.Stored == Stored`. Every allocator type that appears as a type argument (`List[T, A]`,
   `Arena[P]`) or as the type of an `in` slot is a stored type, meaning `A.Stored == A`:
   - the static allocators;
   - the counted allocators, whose value is the counted handle;
   - `mem.Borrowed[X]` for an allocator object `X` (`FixedBuffer`, `Scratch[N, P]`, `Bump`, `task.ScratchFrame`), whose `Stored` is
     `Borrowed[X]`.

   A non-stored type in one of these positions is ZK0177, with a fix-it to `mem.Borrowed[X]`. Users rarely write it,
   because the `in` argument infers it (IN-5).
7. **Conforming is an unsafe assertion.** Containers trust the block's size, alignment and freedom from overlap in
   their `unsafe` code, so a wrong allocator breaks memory safety without any `unsafe` block of its own. Conforming
   to `mem.Allocator` therefore carries `@trusted("reason")`, an extension of U7 in
   [15-ffi-unsafe](15-ffi-unsafe.md) §7.13. `zaken audit unsafe` lists it.

**What the compiler reads** (lang item L15, [12-std](12-std.md) §3.4):

```rust
// zaken_sema::lang (owner: RES). The members of L15 that TYP reads.
pub struct AllocatorItem {
    pub iface: DeclId,      // `mem.Allocator`: the bound of every `in` slot
    pub stored: AssocId,    // `Stored`: result elision (IN-4), the class of a handle (§3.3), D-222's check
    pub failure: AssocId,   // `Failure`: the abort-class constraint of an untyped slot (IN-1)
    pub aborting: DeclId,   // `mem.Aborting[A]`: the adaptation of IN-3
}

// zaken_sema::sig (owner: RES). One per signature.
pub enum InSlot {
    None,
    Untyped { param: TypeParamId },     // the implicit S of IN-1, with S.Failure == Never
    Typed { ty: TypeId },               // IN-2: a declared type parameter or a concrete allocator type
}
```

### 3.2 The `in` slot

These rules are D-210. TYP implements them in [04-types-hir](04-types-hir.md), and SYN adds the typed form to the
grammar (`AllocParam = "in" Ident [ ":" Type ]`).

| Rule | Statement |
| --- | --- |
| IN-1 | **The untyped slot.** `in alloc` declares an implicit type parameter `S: mem.Allocator`, a stored type (`S.Stored == S`, §3.1 item 6) with `S.Failure == Never`. It also declares a last parameter `alloc: view S`. The body writes no `try` for allocation through `alloc`. |
| IN-2 | **The typed slot.** `in alloc: A`, where `A` is a stored type (a declared type parameter bounded by `Allocator`, the type's own allocator parameter, or a concrete allocator type), admits every allocator. It declares `alloc: view A` and adds nothing to the failure set. The signature writes `fails … \| A.Failure` where the failure propagates. Std's allocating APIs use this form. |
| IN-3 | **Arguments.** `in: x`, with `x` of allocator type `X`, passes a view of `x` when `X` is a stored type. Otherwise it passes a view of the temporary `x.Retain()`, a borrowed handle. A call that needs an allocator and has no `in:` argument forwards the caller's `alloc`. If no `in` allocator is in scope, the call is rejected (ZK0173). An argument whose `Failure` is not `Never`, passed to an untyped slot, is adapted to `mem.Aborting[…]` at zero cost, and `zaken lint` notes it. `.OrAbort()` makes the adaptation explicit and silences the note. |
| IN-4 | **Elision.** In the result type of a signature that declares a slot, an omitted trailing allocator argument is the slot's type (`S` or `A`). In a parameter or field type, an omitted allocator argument is the D-105 default `mem.Heap`. |
| IN-5 | **Construction.** In expression position (`List[int].New()`), an omitted allocator argument is inferred from the `in` argument, explicit or forwarded, and never defaulted. A container's constructors use the typed slot with the container's own parameter (`extend[T, A: Allocator] List[T, A] { static func New(in alloc: A): Self }`), so `List[int].New(in: fixed)` builds `List[int, mem.Borrowed[mem.FixedBuffer]]`. |
| IN-6 | **Dependency.** The `in` argument is a dependency source of a result only through R7: when the result type mentions the slot's type and the instance is a view kind (a borrowed handle). Static and counted handles carry no loan. |
| IN-7 | **Function values.** A function type has no `in` slot. A function item with a slot, used as a value, has the function type with a trailing `view S` parameter, and `S` is fixed by the expected type (as `Main` is in §3.6). |

```zaken
// corpus: accept
import std/mem
import std/text

// Untyped slot (IN-1): abort class, no `try`. Called with Heap, an arena or task scratch.
func Words(s: str, in alloc): List[str] {               // IN-4: the result is List[str, S]
    var out = List[str].New()                           // IN-5: the allocator comes from the forwarded `alloc`
    for w in text.Words(s) { out.Push(w) }              // Push fails S.Failure, which is Never
    return out
}

// Typed slot (IN-2): every allocator, and the failure is declared.
func WordsChecked[A: mem.Allocator](s: str, in alloc: A): List[str] fails A.Failure {
    var out = List[str].New()
    for w in text.Words(s) { try out.Push(w) }          // generic code writes `try`; it substitutes away for Heap
    return out
}

func Caller(s: str, in alloc): int {
    let a = Words(s)                                    // forwarded; no `try`
    let b = WordsChecked(s)                             // forwarded abort-class allocator: A.Failure is Never, no `try`
    return a.Len() + b.Len()
}
```

```zaken
// corpus: reject ZK0173
func NoAllocator(s: str): int {
    let xs = List[str].New()                            // ZK0173: needs an `in` allocator, and none is in scope
    return xs.Len()
}
```

### 3.3 Handle classes (D-104)

A handle's class is the kind of the allocator's `Stored` type (D-212). It is declared by the type, never inferred
from a body.

| Class | `Stored` is | Representation in a container | Cost (E) | Can escape the allocator's frame | Examples |
| --- | --- | --- | --- | --- | --- |
| Static | A zero-size owned Copy type | 0 bytes | None | Yes | `Heap`, `FallibleHeap`, `GeneralPurpose`, `Page`, `Never`, `Empty` |
| Counted, `local` | An owned non-Copy type | 1 word (the state pointer) | One non-atomic increment at container creation and one decrement at its drop | Yes; a `Reset` or drop of the allocator while others are live aborts | `Arena[P]`, `Slab`, `Debug[A]` over a `local` A, `Test` |
| Counted, `Shareable` | An owned non-Copy `Shareable` type | 1 word | One atomic increment and decrement per container lifetime; contention cost in §6.2 | Yes, across tasks | `SharedArena[P]` |
| Borrowed | A view kind (`mem.Borrowed[S]`) | 1 word (a view of the allocator object) | None | No: the container is a view kind (R1) holding the `in` argument's loan (IN-6) | `FixedBuffer`, `Scratch[N]`, `Bump`, `task.Scratch()` |

A wrapper (`Debug[A]`, `Counting[A]`, `Logging[A]`, `Failing[A]`) keeps state, so it is counted. It is `Shareable`
only when `A` is. `Aborting[A]` and `Borrowed[S]` keep no state of their own and have the class of what they wrap.

The in-slot argument is a view, so passing `in:` never touches a count. Only `Retain`, at container creation,
does (INV-MEM-3).

### 3.4 Containers take their allocator as a type parameter (D-105)

Every Std type that owns heap storage takes its allocator last, with the default `mem.Heap`:

| Type | Parameters | Notes |
| --- | --- | --- |
| `List` | `[T, A: Allocator = mem.Heap]` | |
| `String` | `[A: Allocator = mem.Heap]` | |
| `Map`, `Set` | `[K, V, A: Allocator = mem.Heap, H: BuildHasher = hash.Fold]`, `[T, A, H]` | `A` before `H`, because the allocator is chosen far more often than the hasher |
| `Deque`, `PriorityQueue`, `OrderedMap` | `[…, A: Allocator = mem.Heap]` | |
| `Pool` | `[T, A: Allocator = mem.Heap]` | `Handle[T]` does not mention `A` |
| `Box`, `Shared`, `AtomicShared` | `[T, A: Allocator = mem.Heap]` | `AtomicShared` requires `A: Shareable`; `Box[any I, A]` requires an owned `A.Stored` (R4) |
| `SmallList`, `SmallString` | `[T, const N: int, A: Allocator = mem.Heap]`, `[const N: int, A]` | Inline up to N, then they spill to `A` |
| `io.BufReader`, `io.BufWriter` | `[R, A: Allocator = mem.Heap]`, `[W, A]` | |
| `task.Channel` | `[T, A: Allocator = mem.Heap]` | `A: Shareable` (10-runtime) |

- `A` is a stored type (§3.1 item 6), and the container keeps one `A`: zero bytes for a static allocator, one word
  otherwise.
- A container's allocating methods are declared `fails A.Failure`. Methods that do not allocate (`Pop`, `Get`,
  `Clear`, `Truncate`, `Len`) are `@noalloc` and fail with nothing.
- The default appears in type positions only (IN-4). In expression position, inference from `in` decides (IN-5).
- **Freestanding and Std layers 0–1** (D-105, D-223): `mem.Heap` does not exist under `--runtime none`. An omitted
  allocator argument there is ZK0174, with a fix-it that names `A` or a concrete allocator.
- **The cost of a separate type per allocator** (D-105) is catalogued in [../04-memory.md](../04-memory.md) §4.6.
  A parameter `change List[int]` rejects `List[int, Arena]` (ZK0177). The fix is an `[A: Allocator]` parameter or a
  slice view `change int[]`. Each allocator type makes a separate instance, and the instance-size report breaks
  them down per allocator (12-performance R9-5).

```zaken
// corpus: reject ZK0177
import std/mem

func Total(xs: List[int]): int { return xs.Len() }       // List[int] is List[int, mem.Heap] (IN-4)

func Use(arena: view mem.Arena) {
    var xs = List[int].New(in: arena)                    // List[int, mem.Arena]
    xs.Push(1)
    _ = Total(xs)                                        // ZK0177: fix: `Total[A: mem.Allocator](xs: List[int, A])` or `xs.AsSlice()`
}
```

### 3.5 Erasure: `mem.AnyAlloc`

`AnyAlloc` is an owned pair of words, the handle and a vtable. Its `Failure` is `Never`, and it adapts a reporting
source with `Aborting`.
- `AnyAlloc.From[H: Allocator + Owned](take h: H): AnyAlloc`. Only static and counted handles can be erased, because
  erasing a borrowed handle would put a view into an owned value, which R4 forbids (D-104). The rejection is ZK0113,
  R4's code.
- Every `Allocate`, `Resize` and `Release` through it is an indirect call (§6.2). Use it at plugin boundaries,
  inside boxed closure environments (D-222) and for heterogeneous collections of allocators.

```zaken
// corpus: reject ZK0113
import std/mem

func Erase(change buf: u8[]): mem.AnyAlloc {
    let fixed = mem.FixedBuffer.Over(change buf)
    return mem.AnyAlloc.From(fixed.Retain())             // ZK0113: Borrowed[FixedBuffer] is a view; AnyAlloc is owned
}
```

### 3.6 The root allocator: no ambient heap (D-93, D-214)

- `mem.Heap` is a zero-size type. It has no public constant and no public default constructor.
- A heap is reachable in exactly three ways:
  1. through `Main`'s untyped `in` slot, which receives `mem.Heap`;
  2. by explicit construction over the page allocator: `mem.Heap.Over(page)`, `mem.FallibleHeap.Over(page)` or
     `mem.GeneralPurpose.Over(page)`;
  3. not at all in compile-time evaluation, which allocates through `meta.Arena`, an allocator value of the
     compile-time-only type `meta.EvalArena` (D-170), passed with `in:` like any allocator. Its class is static (a
     zero-size handle naming the running evaluation's arena), and its `Failure` is `Never`: exhaustion is the
     evaluation budget's error. Its memory is interned into the result or discarded when the evaluation ends.
- `mem.Page.Os(): mem.Page` is the one root constructor. It exists only on hosted targets (a target file of
  `std/mem`), and compile-time evaluation refuses it (ZK0620).
- **Two `Main` signatures** are admitted:

  | `Main` | The entry thunk builds | Heap reachable |
  | --- | --- | --- |
  | `func Main(args: str[], in alloc): int [fails E]` | `mem.Heap.Over(mem.Page.Os())` | Yes |
  | `func Main(args: str[]): int [fails E]` | `mem.Never{}`, and the thunk is `(args, _) => Main(args)` | Only if the program constructs one |

  The driver writes the thunk as visible source, `.zaken/gen/entry.zk`, as it writes `testmain.zk`. It calls
  `task.Start[E, R](kind, name, take root: R, body: (str[], view R) => int fails E)`, which is L20, the lang item
  `RuntimeStart` ([12-std](12-std.md) §3.4, [10-runtime](10-runtime.md)).
- The runtime's own storage (task stacks, task records, poller tables, task-local tables) comes from `Page`
  reservations and from runtime-owned arenas over `Page`, never from `mem.Heap` ([10-runtime](10-runtime.md) §7.18). The audit lists them
  separately (§7.7).

### 3.7 Declared facts: `@noalloc` and `@no_panic` (D-99, D-215)

Both are language attributes on a `func` declaration or an interface member. They are declared, checked and never
inferred, and they are neither keywords nor lang items. The check is the types writer's D-164, owned by TYP
([04-types-hir](04-types-hir.md) §7.10). This section fixes what the facts mean for allocation and for Std
(D-215 refines D-164 without changing its rules).

| Fact | Meaning | A body with the fact | Rejected |
| --- | --- | --- | --- |
| `@noalloc` | No execution of the function obtains memory from an allocator: no call of `Allocate`, `Resize` or `Remap`. Freeing is permitted (`Allocator.Release` is `@noalloc`). | Declares no `in` slot (ZK0263); passes no `in:` argument; makes no C5 array-to-container conversion, no boxed lambda environment and no `spawn`; calls only functions and interface members declared `@noalloc`; drops only `drop_noalloc` types (D-164) | Any other call or construct (ZK0171); a call through a function value (ZK0171, a 1.0 limit) |
| `@no_panic` | No execution reaches an explicit panic source: `panic`, `assert`, `!` on `none`, or a callee that may panic, such as an abort-class allocator's exhaustion | Calls only functions and members declared `@no_panic`. Traps (overflow, bounds, stack overflow) are not excluded, which is Buk's `no_panic`/`no_trap` split (`F:\Buk\language\callables.md:306-308`); 1.0 has no `no_trap` (D-164) | Any other call or panic source (ZK0172) |

- **Conformances inherit.** A conformance member is checked against its interface member's declared facts (ZK0116,
  as for modes, D-90).
- **Std layer 0 declares `@noalloc`** on `Eq.Equals`, `PartialOrdered.PartialCompare`,
  `Ordered.Compare`, `Hash.Hash`, `Hasher.Write`, `Hasher.Finish`, `Display.Format`, `Debug.FormatDebug`, the
  members of `Additive`, `Multiplicative` and `Index`, and `Allocator.Release`. No `core` or `fmt` function obtains memory except through an `in` slot it declares (`Clone`, `ToList`, `FromArray`); every function without a slot or a function-value parameter is `@noalloc`.
  - A user's `Display` or `Hash` therefore cannot allocate. Without an ambient heap it could do so only by
    constructing a root, and their only callees are `Formatter` and `Hasher` methods.
  - `Drop.Drop` is **not** `@noalloc`: `BufWriter`, `Child`, `Scope` and `TempDir` drops call I/O and runtime
    functions. Container drop glue calls only `Allocator.Release` (`@noalloc`), so containers of `drop_noalloc`
    elements are `drop_noalloc` under D-164's type property; a user type is `drop_noalloc` when its `Drop` is
    declared `@noalloc`.
- **Generic code.** In a `@noalloc` generic body, calls are checked against the bound's declared members. An
  instance is `@noalloc` because every call in the generic body was checked against a `@noalloc` member, so no
  instance-time check exists.
- **Scope** (D-99): the facts are required on `std/core`, `std/fmt`, the inline containers and freestanding entry
  points. Elsewhere they are optional.

```zaken
// corpus: reject ZK0171
@noalloc
func Sum(xs: int[]): int {
    var t = 0
    for x in xs { t += x }
    return t
}

@noalloc
func Collect(xs: int[], change out: List[int]) {
    for x in xs { out.Push(x) }                          // ZK0171: List.Push may allocate (not @noalloc)
}
```

```zaken
// corpus: reject ZK0172
@no_panic
func Mid(xs: int[]): int {
    let m = xs.Get(xs.Len() / 2)
    return m!                                            // ZK0172: `!` on none panics; write `m ?? 0` (a bounds trap would be allowed)
}
```

### 3.8 Facts produced and read

| Fact | Producer | Readers |
| --- | --- | --- |
| `InSlot` per signature (§3.1), and the declared `@noalloc`/`@no_panic` bits | S3 `sig` | S4, `.zki` `api`, tools |
| The adaptation of an `in` argument (`AllocArg::Adapted`) | S4 `check` | S5 lowering (it builds `Aborting`), `zaken lint` |
| Allocation sites per instance: (site, allocator type, operation) | S8 `mono` over instantiated MIR (request: a 00 §5 row from the compiler writer) | `zaken audit memory`, `zaken query alloc-sites` |

## 4. Data structures

### 4.1 The `std/mem` API outline

The outline fixes names, modes, classes and failure. It replaces the `std/mem` block that 12 §4.3 used to carry.

```zaken
// corpus: parse
// std/mem: Zaken proposal (Std)
export struct Page { … }                                 // static
extend Page { export func Os(): Page }                   // hosted targets only; refused at compile time (ZK0620)
extend Page: Allocator                                   // Stored = Page, Failure = Never; whole pages

export struct Heap { … }                                 // static: the platform C heap (D-213)
extend Heap { export func Over(page: Page): Heap }       // the capability gate of D-93
extend Heap: Allocator                                   // Failure = Never
export struct FallibleHeap { … }                         // static: the same heap, exhaustion reported
extend FallibleHeap { export func Over(page: Page): FallibleHeap }
extend FallibleHeap: Allocator                           // Failure = OutOfMemory
export struct GeneralPurpose { … }                       // static: Std's size-class heap over Page (§7.4)
extend GeneralPurpose { export func Over(page: Page): GeneralPurpose }
extend GeneralPurpose: Allocator                         // Failure = Never

@local export struct Arena[P: Allocator = Heap] {        // counted; chunks from P; state in the first chunk
    export func WithCapacity(bytes: int, in alloc: P): Arena[P] fails P.Failure   // the constructor (04 §4.6)
    export func New[T: NoDrop](self, take v: T): view T fails P.Failure   // H23; `New` places, as in 04 §4.6
    export func Reset(change self)                       // aborts while other handles are live
    export func Len(self): int                           // bytes in use
}
extend[P: Allocator] Arena[P]: Allocator                 // Stored = Arena[P], Failure = P.Failure
export struct SharedArena[P: Allocator + Shareable = Heap] { … }   // counted, Shareable (§7.3)
extend[P: Allocator + Shareable] SharedArena[P]: Allocator         // Stored = SharedArena[P], Failure = P.Failure

export view struct FixedBuffer {                         // borrowed; bump over a caller buffer
    export func Over(change buf: u8[]): FixedBuffer from(buf)
    export func Reset(change self)
    export func Used(self): int
}
extend FixedBuffer: Allocator                            // Stored = Borrowed[FixedBuffer], Failure = OutOfMemory
export struct Scratch[const N: int, P: Allocator = Empty] {   // borrowed; inline u8[N], then spill to P
    export func New(): Scratch[N, Empty]
    export func Spill(in alloc: P): Scratch[N, P]
    export func Reset(change self)
}
extend[const N: int, P: Allocator] Scratch[N, P]: Allocator   // Stored = Borrowed[Scratch[N, P]], Failure = P.Failure
export view struct Bump { … }                            // borrowed; monotonic; over a caller buffer or a reserved range
extend Bump { export func Over(change buf: u8[]): Bump from(buf)     // freestanding too (D-141)
    export func Reserve(bytes: int, page: Page): Bump      // hosted: a virtual range committed on demand
    export func Reset(change self) }
extend Bump: Allocator                                   // Stored = Borrowed[Bump], Failure = OutOfMemory

@local export struct Slab[P: Allocator = Heap] {         // counted; one block size; free-list reuse
    export func For[T](in alloc: P): Slab[P]             // block size and alignment of T
    export func New(blockSize: int, blockAlign: int, in alloc: P): Slab[P]
}
extend[P: Allocator] Slab[P]: Allocator                  // other sizes go to P; Failure = P.Failure

export view struct Borrowed[S: Allocator] { … }          // a view of an allocator object; the borrowed class
export struct Aborting[A: Allocator] { inner: A }        // Failure = Never; panics with .OutOfMemory on inner failure
export struct Never { }                                  // static; every Allocate aborts ("allocation through mem.Never")
export struct Empty { }                                  // static; every Allocate reports OutOfMemory
export struct Debug[A: Allocator] { … }                  // counted wrapper: misuse checks and a leak report (§7.5)
export struct Counting[A: Allocator] { … }               // counted wrapper: counts, bytes, peak
export struct Logging[A: Allocator] { … }                // counted wrapper: one record per call to a Formatter sink
export struct Failing[A: Allocator] { … }                // counted wrapper: fails on a schedule; Failure = OutOfMemory
export struct Test { … }                                 // counted: each test's root (Debug over Heap, leak check at the end)
export struct AnyAlloc { … }                             // owned erased handle (§3.5)

export struct Handle[T] { … }                            // Copy; 32-bit index, 32-bit generation
export struct Pool[T: Owned, A: Allocator = Heap] {
    export func New(in alloc: A): Pool[T, A]
    export func Insert(change self, take v: T): Handle[T] fails A.Failure
    export func Get(self, h: Handle[T]): ?view T
    export func GetMut(change self, h: Handle[T]): ?change T
    export func Remove(change self, h: Handle[T]): ?T
    export func Has(self, h: Handle[T]): bool
    export func Len(self): int
    export func Items(self): PoolItems[T]
}
@lang(.Interior) export struct Interior[T] { … }         // the UnsafeCell analog (D-60)
export struct StaticCell[T: Owned] {                     // once-initialized; hands out one change T (D-37)
    export func New(): StaticCell[T]
    export func Init(self, take v: T): ?change T
}
@lang(.Box) export struct Box[T, A: Allocator = Heap] {
    export func New(take v: T, in alloc: A): Box[T, A] fails A.Failure
    export func Value(self): view T
    export func ValueMut(change self): change T
    export func Unbox(take self): T
}
@local export struct Shared[T: Owned, A: Allocator = Heap] {   // non-atomic counts (04 §4.8)
    export func New(take v: T, in alloc: A): Shared[T, A] fails A.Failure
    export func Clone(self): Shared[T, A]
    export func Value(self): view T
    export func Downgrade(self): Weak[T, A]
    export func Count(self): int
}
@local export struct Weak[T: Owned, A: Allocator = Heap] { export func Upgrade(self): ?Shared[T, A] }
export struct AtomicShared[T: Owned + Shareable, A: Allocator + Shareable = Heap] {   // D-71
    export func New(take v: T, in alloc: A): AtomicShared[T, A] fails A.Failure
    export func Clone(self): AtomicShared[T, A]
    export func Value(self): view T
}
export struct Atomic[T: AtomicScalar] { … }              // an atomic scalar cell (D-71); unchanged
@local export struct Cell[T] { … }                       // unchanged (12 §4.3 history; N5)
@local export struct RefCell[T] {                        // unchanged; guards per D-116
    export func Borrow(self): RefView[T]                 // panics while a RefChange lives
    export func BorrowChange(self): RefChange[T]         // panics while any guard lives
}
// Guards (D-116): view structs with a user Drop; private view fields; no member is like(self), so every view
// taken through a guard borrows the guard place. MutexGuard, ReadGuard and WriteGuard (12 §4.4) have the same shape.
export view struct RefView[T] { … }
extend[T] RefView[T] { export func Value(self): view T }
extend[T] RefView[T]: Drop
export view struct RefChange[T] { … }
extend[T] RefChange[T] {
    export func Value(self): view T
    export func ValueMut(change self): change T
}
extend[T] RefChange[T]: Drop
export func Copy(dst: *u8, src: *u8, n: int)             // unsafe to call; wraps MemCopy
export func Fill(dst: *u8, value: u8, n: int)
```

`Arena` keeps 04 §4.6's names: `WithCapacity` constructs and `New(v)` places a value (there is no overloading).

### 4.2 The allocator roster for 1.0

Each line estimate is **E**, in lines of Zaken. Thread safety is `local` (one task) or `Shareable`. "Failure" is the
declared `Failure` type.

| Entry | Semantics | Class | Thread safety | Reset and free model | Alignment | Failure | Use domain | Lines |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `Page` | OS pages: `mmap`/`munmap` on Linux and macOS, `VirtualAlloc`/`VirtualFree` on Windows; reserve and commit | static | Shareable | Per block | Page size (4 KiB, or 16 KiB on aarch64 macOS); larger alignments by over-reserving | `Never` (abort) | The root; arenas' and `GeneralPurpose`'s chunk source | 250 |
| `Heap` | The platform C heap: `malloc`, `realloc`, `free` and the aligned forms, through I13 `HeapOp`. Blocks may be passed to C's `free` (`_aligned_free` for over-aligned blocks on Windows) | static | Shareable | Per block | Any power of two ≤ 4096 | `Never` | The default (D-105); C interop; `Main` | 150 |
| `FallibleHeap` | The same heap, reporting exhaustion | static | Shareable | Per block | As `Heap` | `OutOfMemory` | Servers that shed load on exhaustion | 40 |
| `GeneralPurpose` | Std's heap: size classes with per-worker caches over `Page`; a **checked** mode (build option `gpa-checks`, on by default in the debug profile) poisons freed memory, detects double and mismatched frees, and reports leaks at exit | static | Shareable | Per block; whole segments return to `Page` | Any power of two ≤ 4096 | `Never` | Allocation-heavy services; checked debugging of whole programs | 2,500 |
| `Arena[P]` | Growing bump allocation in chunks from `P` (4 KiB first chunk, doubling to 1 MiB); `New` returns views (H23) | counted | `local` | `Release` rolls back only the last block; `Reset` (aborts if other handles are live); chunks go back to `P` at drop | Any power of two ≤ the chunk size | `P.Failure` | Compiler-style passes, request scopes, graphs of views | 450 |
| `SharedArena[P]` | Bump allocation shared across tasks: an atomic add on the current chunk's cursor, and one compare-and-swap per new chunk | counted | Shareable | As `Arena`; `Reset` needs `change self` | As `Arena` | `P.Failure` | Parallel builders that produce one region; the local alternative is `Arena.WithCapacity(n, in: shared)` (§7.3) | 400 |
| `Bump` | Monotonic allocation, with no per-block release, over a caller's buffer (`Over`, available freestanding) or over one reserved virtual range committed in 64 KiB steps (`Reserve`, hosted); addresses never move | borrowed | `local` | `Reset` only (a reserved range may decommit) | Any power of two ≤ 4096 | `OutOfMemory` (buffer or reserve exhausted) | Frame allocators, freestanding storage, parsers with a known upper bound, large builds that need stable addresses | 250 |
| `FixedBuffer` | Bump allocation over a caller's buffer (stack, static or sub-slice) | borrowed | `local` | `Release` and `Resize` of the last block; `Reset` | Any power of two (padding taken from the buffer) | `OutOfMemory` | Stack-first code, embedded, freestanding | 200 |
| `Scratch[N, P]` | `FixedBuffer` over its own inline `u8[N]`, with an optional spill to `P` | borrowed | `local` | As `FixedBuffer`; spilled blocks are released to `P` at drop | As `FixedBuffer` | `P.Failure` (`OutOfMemory` with the default `Empty`) | Temporary storage in one frame; Buk's `scratch` | 150 |
| `Slab[P]` | Fixed-size blocks with free-list reuse, carved from `P` in 64 KiB slabs; other sizes go to `P` | counted | `local` | Per block, recycled; slabs go back to `P` at drop | The block alignment | `P.Failure` | Same-size churn: nodes, connections, timers | 300 |
| `Pool[T, A]` + `Handle[T]` | A typed container of generational slots, not an `Allocator` | (container) | `local` | `Remove` by handle; a stale handle gives `none` | `T`'s | `A.Failure` on `Insert` | Graphs, ECS, parent links (04 §4.8) | 450 |
| `Debug[A]` | A wrapper: records every live block (size, alignment, caller frames), checks `Release`/`Resize` arguments, catches double frees, poisons freed memory (`0xDD`), keeps 16-byte canaries, reports leaks at drop | counted | As `A` (a lock when Shareable) | `A`'s | `A`'s | `A.Failure` | Debugging one subsystem | 600 |
| `Test` | Each test's root: `Debug` over `Heap`, and a leak is a test failure | counted | `local` | Per block; leak check at test end | Any power of two ≤ 4096 | `Never` | `zaken test` (12 §4.3 `std/test`) | 250 |
| `Failing[A]` | A wrapper that reports `OutOfMemory` on a schedule: the *k*-th allocation, every allocation after *k*, or seeded random; drives `test.EachFailure` (§7.5) | counted | `local` | `A`'s | `A`'s | `OutOfMemory` | Fail injection, mandatory in Std's tests (INV-MEM-8) | 250 |
| `Counting[A]`, `Logging[A]` | Wrappers: counters (calls, bytes, live, peak, failures); or one record per call to a `Formatter` sink, allocation-free | counted | As `A` | `A`'s | `A`'s | `A.Failure` | Profiling and budgets | 250 |
| `Never`, `Empty` | Every `Allocate` aborts (`Never`) or reports `OutOfMemory` (`Empty`) | static | Shareable | — | — | `Never` / `OutOfMemory` | Proof by construction that a path does not allocate (with `@noalloc` as the static proof); the root of a `Main` without `in` | 60 |
| `Aborting[A]`, `Borrowed[S]` | Adapters: abort on inner failure; a view of an allocator object | as wrapped | As wrapped | Wrapped | Wrapped | `Never` / `S.Failure` | The untyped slot (IN-3); borrowed handles | 120 |
| `AnyAlloc` | An erased owned handle: data word plus vtable | owned (static or counted inside) | As the source | Source's | Source's | `Never` | Plugin boundaries, boxed closures (D-222) | 200 |
| `task.ScratchFrame` | `task.Scratch(): ScratchFrame` opens a frame at the task's scratch bump pointer (D-141, [10-runtime](10-runtime.md) §7.17, owned by RT). LIFO frames over the task's scratch region: dropping a frame resets the region to its mark. An allocation through a frame that is not the innermost open one goes to a spill chunk owned by that frame (page allocator); out-of-order frame drops abort | borrowed (`Stored = Borrowed[ScratchFrame]`) | `@local`, one task | `Release` is a no-op except for the most recent block; the frame's drop resets | Any power of two ≤ 4096 | `Never`: past the reserve (1 MiB per task, `SpawnOptions.scratchReserve`; 64 MiB for `Main`, D-140) growth aborts. No `TryAlloc` (D-211) | Per-task temporaries; replaces `alloca` and VLAs (D-96). Not under `--runtime none`, where `Bump.Over` and `FixedBuffer` serve | RT |

Wrappers compose: any allocator wraps any other (`Counting[Debug[Arena[Page]]]`), because every wrapper is generic
over `A: Allocator` and conforms itself. The roster totals ≈ 7,000 lines (E), sized into layer 1 in 12 §9.

### 4.3 Alignment, resize and zero size (R11-9e)

| Case | Contract | Debug and Test | Other allocators |
| --- | --- | --- | --- |
| `Allocate(size, align)` with `size > 0`, `align` a power of two ≤ 4096 | A fresh block of ≥ `size` bytes aligned to `align` | Canaries, record | As specified |
| `align` not a power of two, or > 4096 | Precondition violation | Abort with the call site | `Page` honors up to 64 KiB by over-reserving; others are undefined behavior |
| `size == 0` | Never called by Std (containers use `Dangling(align)`) | Abort | May return `Dangling(align)`; `Release` of it is a no-op |
| `Release(p, size, align)` with the current size and alignment | Frees the block | Checks the record, poisons, detects double frees | As specified |
| `Release` with another size or alignment | Undefined behavior | Abort with both sites | Undefined behavior |
| `Resize(p, old, new, align)`, `new > old` | Grows in place or returns `false`; the caller then allocates, copies and releases | Records the new size | `FixedBuffer`/`Bump`/`Scratch`/`Arena`: in place only for the last block; `Heap`: `false` unless the block has room; `GeneralPurpose`: within the size class |
| `Resize`, `new < old` | Shrinks in place, or returns `false` and keeps the block | Poisons the tail | Bump allocators: `true` for the last block, otherwise `true` with the tail kept; heaps: `true` |
| `Remap(p, old, new, align)` | May move; `none` means unsupported, and the caller moves | Always `none` (moves are made visible) | `Heap`: `realloc` when `align` ≤ the platform's `malloc` alignment; `Page`: `mremap` on Linux; others `none` |
| `TypeQuery(.SizeOf) == 0` (a zero-size `T`) | Containers never allocate for it; pointers are `Dangling(align)` | — | — |

### 4.4 Stack-first types (D-96)

Every type here keeps its storage inline, in the value itself, so it lives wherever the value lives: in a frame, a
`static` buffer, a task stack or inside another value. None takes an allocator unless it spills.

| Type | Module | Storage | Operations and failure | `@noalloc` |
| --- | --- | --- | --- | --- |
| `InlineList[T, const N: int]` | `collections` | `len: int` and N slots of `T` | `Push`, `Insert` fail `mem.OutOfMemory` when full; `Pop`, `Get`, `GetMut`, `Remove`, `SwapRemove`, `Clear`, `AsSlice`, `AsSliceMut`, `Items` | All |
| `SmallList[T, const N: int, A]` | `collections` | Inline up to N, then a `List[T, A]` | `Push` fails `A.Failure`; same surface as `List` | The non-growing ones |
| `InlineString[const N: int]` | `text` | Up to N UTF-8 bytes | `Append`, `AppendRune`, `AppendFormat` fail `mem.OutOfMemory`; `AsStr`; `Eq`, `Hash`, `Ordered`, `Display` | All |
| `SmallString[const N: int, A]` | `text` | Inline up to N bytes, then a `String[A]` | As `String`, with `fails A.Failure` | The non-growing ones |
| `InlineMap[K: Eq, V, const N: int]` | `collections` | N `(K, V)` slots in insertion order, linear search | `Insert` fails `mem.OutOfMemory` when full; `Get`, `GetMut`, `Remove`, `Items`. Intended for N ≤ 32 | All |
| `Ring[T, const N: int]` | `collections` | N slots, head and length | `Push` fails `mem.OutOfMemory` when full; `PushOverwrite` drops the oldest (a different operation, not a twin); `Pop`, `PopFront`, `Items` | All |
| `InlineBitSet[const N: int]` | `collections` | `u64[(N + 63) / 64]` | `Set`, `Unset`, `Has`, `Count`, `Items` | All |
| `T[N]` | language | Inline | Literals `u8[4096]{}`, indexing, slicing (D-103) | — |

Formatting and text without allocation:
- `fmt.To(change buf: u8[], text: fmt.Text): str fails mem.OutOfMemory from(buf)` writes `text` into `buf` and returns
  the written prefix. `fmt.To(change buf, $"x={x}")` is `$"…"` into a buffer (D-39 types the literal as
  `fmt.Text`).
- `InlineString[N].AppendFormat($"…")` and `Formatter` sinks over buffers (`fmt.BufferSink`) format without
  allocation. `Display` never allocates (§3.7).
- **Parsers and iterators that never allocate** (`@noalloc`): `int.Parse`, `ParseRadix`, `fmt.ParseFloat`,
  `str.FromBytes` (UTF-8 validation), `str.Split`, `text.Words`, `text.Lines`, the slice iterators, the
  `encoding/json` streaming `Reader` over a caller buffer (layer 2), `encoding/csv.Reader` over a caller buffer, and
  `base64`/`hex` encoding into caller buffers (layer 3).

**Which layer 0–1 packages are allocation-free** (R11-6, D-223):

| Package | Allocation-free | Under `--runtime none` |
| --- | --- | --- |
| `core` | Everything except the functions with an `in` slot (`Clone`, `ToList`, `FromArray`) and those taking function values | Available |
| `fmt` | Everything (no `fmt` function has an `in` slot) | Available |
| `mem` | The interface, `FixedBuffer`, `Scratch`, `Bump` (`Over`; `Reserve` is hosted), `Never`, `Empty`, the wrappers | `Page`, `Heap`, `FallibleHeap` and `GeneralPurpose` are absent |
| `collections` | The inline types of this section, `sort.Sort`, `BinarySearch` | Available; `List`/`Map` need an explicit allocator (ZK0174) |
| `text` | `Words`, `Lines`, `Split`, `InlineString`, `EqualFold`, UTF-8 and UTF-16 validation | Available (D-223 lists `text` as hosted-optional; its allocation-free part has no OS dependency) |
| `io`, `fs`, `os`, `test` | No | Absent |

### 4.5 Layouts

| Type | Layout | Size by class (x86_64) |
| --- | --- | --- |
| `List[T, A]` | `{ptr: *T, len: int, cap: int, alloc: A}` | 24 bytes (static), 32 (counted or borrowed) |
| `String[A]` | as `List[u8, A]` | as `List` |
| `Map[K, V, A, H]` | 12 §4.5, with `A` once, in the entries list | +0 or +8 bytes |
| `Arena[P]` | one pointer to the state in the first chunk: `{count, chunks, cursor, end, parent: P}` | 8 bytes |
| `FixedBuffer` | `{buf: change u8[], used: Interior[int]}` | 24 bytes |
| `Borrowed[X]` | `{target: view X}` | 8 bytes |
| `Scratch[N, P]` | `{bytes: u8[N], used: Interior[int], spill: P, spilled: ?*SpillList}` | N + 16, or N + 24 |
| `InlineList[T, N]` | `{len: int, slots: mem.Slot[T][N]}` (`Slot` is uninitialized storage) | 8 + N·size(T) |
| `AnyAlloc` | `{data: *u8, vtable: *AllocVtable}` | 16 bytes |

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-MEM-1 | **No ambient heap.** `mem.Heap`, `FallibleHeap` and `GeneralPurpose` values are built only by the entry thunk or by `Over(page)`; `Page` values only by `Page.Os()` (§3.6), which compile-time evaluation refuses (ZK0620), so compile-time code reaches no heap (D-214) | Std lint over `std/mem` (no public constant or default constructor of these types); the audit (§7.7) |
| INV-MEM-2 | **One mechanism.** No compiler rule names a particular allocator type. The compiler reaches allocators only through L15's four members | Architecture test (INV-X-10); a review checklist item for 04 and 06 |
| INV-MEM-3 | **Counts move only at container creation and drop.** Passing `in:`, forwarding and calling an allocator method never change a count | The counting allocator's `retain` counter over the M4 microbenchmarks equals the containers created |
| INV-MEM-4 | **Monomorphized by default.** A call through a statically known allocator type is a direct call, inlinable; an indirect call to an allocator happens only through `AnyAlloc` or `any Allocator` | A codegen golden test (§7.1); `zaken query instances` shows one instance per allocator type |
| INV-MEM-5 | **Failure is in the type.** An allocating Std API exists once and is declared `fails A.Failure` (or aborts with an untyped slot); no exported Std name starts with `Try` and allocates | `zaken lint --naming std` (the "no Try twins" rule, D-211); `.zki` scan in the repository check |
| INV-MEM-6 | **Borrowed handles never escape.** A container built from a borrowed handle is a view kind and holds the `in` argument's loan | BCK corpus `mem/borrowed-escape/` (R1, R4, R7) |
| INV-MEM-7 | **`@noalloc` and `@no_panic` are checked, never inferred.** A body with the fact contains no call or operation outside §3.7's admitted set | TYP corpus `noalloc/`, `nopanic/`; a body edit never changes another item's facts (E2) |
| INV-MEM-8 | **Every allocating exported Std function survives every allocation failure**: under `test.EachFailure` it either succeeds or reports `OutOfMemory`, and leaks nothing | Std's test suite (TEST-O1 run); `zaken test --doc std` coverage report |
| INV-MEM-9 | **The interpreter sees every block.** In compile-time evaluation, `meta.EvalArena` (and `Heap` reached in oracle runs of Std tests) allocates per call from the emulated heap, so provenance holds per block; bump allocators carve inside chunks and are checked at chunk granularity | Oracle corpus `oracle/mem/` ([13-testing](13-testing.md) TEST-O1) |
| INV-MEM-10 | **Every allocation site names its allocator.** `zaken query alloc-sites` lists every site of every instance with its allocator type, including closure boxing (D-222), channel buffers and runtime internals | Completeness test: every `HeapOp` and `Page` call in the M4 runtime appears in the report |

## 6. Requirements

### 6.1 Functional

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-MEM-1 | Every roster entry of §4.2 ships in Std at M4, except `SharedArena` and `Logging` (M5) | DEL-MEM-M4-1, DEL-MEM-M5-1 |
| REQ-MEM-2 | The three acceptance programs of §7.9 compile and run, changing only the `in:` argument and the `OutOfMemory` arm | Corpus `mem/acceptance/` at M5 (they use `encoding/json`) |
| REQ-MEM-3 | The zero-heap flagship (§7.8) passes `zaken audit memory --level static-memory` on all four host targets | M4 flagship gate |
| REQ-MEM-4 | A freestanding program (`--runtime none`) built from `core`, `fmt`, `mem` and `collections` links with no C library and no OS import | M4 freestanding flagship gate (D-223) |
| REQ-MEM-5 | Each misuse in §4.3's Debug column aborts with a diagnostic naming both sites, under `Debug` and `Test` | Corpus `mem/misuse/` (one case per row) |

### 6.2 Performance and pricing

| ID | Path | Target (label) | Baseline | Gate |
| --- | --- | --- | --- | --- |
| REQ-MEM-20 | Bump allocation of a 16-byte `NoDrop` value in a loop (`Arena`, `FixedBuffer`, `Scratch`) | add + compare + store of the cursor, ≤ 1 ns per allocation (**E**); no call on the fast path | Zig `ArenaAllocator` and `FixedBufferAllocator` (release-fast); Rust `bumpalo` | M4 microbenchmark; the codegen golden of §7.1 at M2 |
| REQ-MEM-21 | `List[int].Push` of 10⁷ items with `Heap`, `Arena` and `FixedBuffer` | within 5% of REQ-STD-20's `Heap` figure for each allocator (**E**) | Rust `Vec::push`; Zig `ArrayList.append` | M4 |
| REQ-MEM-22 | `GeneralPurpose` versus `Heap` on a mixed-size allocation benchmark (the mimalloc-bench `larson` and `cfrac` shapes), 1 and 8 threads | within 10% of mimalloc 2.x (**U**); if missed, `Heap` stays the default and the gap is written here | mimalloc; the platform `malloc` | M6 |
| REQ-MEM-23 | Allocation through `AnyAlloc` | one indirect call per operation, ≈ 1–3 ns (**E**); reported beside REQ-MEM-20 | — | M4 |
| REQ-MEM-24 | `SharedArena` under contention, 1, 4 and 16 tasks allocating 32-byte blocks | uncontended ≈ 20 cycles per allocation (one `lock xadd`, **E**); contended, the cache-line transfer dominates, ≈ 50–200 ns at 16 tasks (**U**); `Arena.WithCapacity(n, in: shared)` (one CAS per chunk, then local bumps) within 10% of REQ-MEM-20 (**E**) | Rust `bumpalo-herd`; Zig `ThreadSafeAllocator` over an arena | M5 |

**The price list** that 12-performance's accepted-cost table carries ([12-performance](../12-performance.md) §12.7):

| Mechanism | Cost (label) | Elided when |
| --- | --- | --- |
| Static handle | 0 bytes, 0 instructions (**D**: zero-size type) | Always |
| Counted `local` handle | +8 bytes per container; one non-atomic increment and one decrement-and-branch per container lifetime (**D**) | Never; the count is the safety check |
| Counted `Shareable` handle | As above, but atomic: ≈ 20 cycles uncontended per operation (**E**) | Never |
| Borrowed handle | +8 bytes; no instructions (**D**) | Always (static check) |
| `AnyAlloc` | +16 bytes; one indirect call per allocator operation (**E**) | When LLVM devirtualizes a known vtable |
| Untyped-slot adaptation (`Aborting`) | 0 bytes; one branch on the inner failure, which was already there (**D**) | Always |
| `in` argument | 0 words for a zero-size allocator, 1 word otherwise (**D**, [09-codegen](09-codegen.md) §7.3) | — |
| Task scratch instead of `alloca` | A bump, a limit compare and a depth compare, ≤ 8 instructions (**D**, D-141), versus a stack-pointer subtraction | — |

## 7. Algorithms

### 7.1 Monomorphized allocation: the bump loop

```zaken
// corpus: accept
import std/mem

struct Particle { x: f32, y: f32, vx: f32, vy: f32 }   // 16 bytes, NoDrop

func Emit(arena: view mem.Arena, n: int): f32 {
    var sum = 0.0
    for i in 0..n {
        let p = arena.New(Particle{ x: 0.0, y: 0.0, vx: 1.0, vy: 2.0 })
        sum += p.vy
    }
    return sum
}
```

`arena.New` is a thin generic shell (INV-STD-6) whose fast path is inlined:
1. The arena keeps `cursor` aligned to 8. `New` rounds sizes up to 8, so `align_up` folds away for any `T` with
   alignment ≤ 8.
2. The fast path is `next = cursor + 16; if next > end { slow() }; cursor = next`. The slow path (a new chunk from
   `P`) is outlined and `cold` (R9-9).
3. The returned pointer is fresh (contract item 1, §3.1). CG emits `!alias.scope`/`!noalias` between the block and
   the arena state, so LLVM keeps `cursor` in a register across the loop (request to 09 §7.x, R9-8's
   fresh-allocation row).

The expected release IR of the loop body (a golden test). [09-codegen](09-codegen.md) §7.9 owns the companion
example, `Squares` pushing into a `List[int]` over `mem.Bump`:

```text
loop:                                            ; %cur in a register; %end loop-invariant
  %next = getelementptr inbounds i8, ptr %cur, i64 16
  %full = icmp ugt ptr %next, %end
  br i1 %full, label %slow, label %fast, !prof !unlikely
fast:
  store <4 x float> <float 0.0, float 0.0, float 1.0, float 2.0>, ptr %cur, align 8, !noalias !arena.state
  %vy = ...                                      ; folded: the stored constant
  %cur.next = phi ...                            ; %cur <- %next
```

That is one add, one compare and one branch per allocation, plus the stores of the value itself. With `FixedBuffer`
and `Scratch` the code is identical, with `end` taken from the buffer. Without the fresh-allocation metadata, each
iteration adds one load and one store of `cursor` (**D**: the Interior field is not `noalias`, D-60), which REQ-MEM-20
would report.

### 7.2 Failure without twins (D-211)

- An allocator states its exhaustion policy once, in `Failure`. An API states that it allocates once, with
  `fails A.Failure`, or with an untyped slot (abort).
- A caller with an abort-class allocator writes nothing. A caller with a reporting allocator writes `try`, and the
  compiler shows every site where exhaustion can now happen (ZK0416), so switching `Heap` to `FixedBuffer` is a
  checked change.
- A `try` on a call whose substituted set is empty is accepted. `zaken lint` notes it, so code can switch back from
  a reporting allocator without a burst of errors.

**Why the untyped slot is abort-class (the evidence for D-210).** If an untyped slot admitted every allocator, its
type parameter would have an abstract `Failure`, and every allocating call in every `in alloc` body would need
`try`. That is Zig's cost, on the most common shape of code:

```zaken
// corpus: reject ZK0416
// The rejected alternative: an untyped slot over an abstract Failure. Under D-210 this signature is spelled with a
// typed slot, so the program below is what every `in alloc` body would look like without the abort-class rule.
import std/mem

func Words[A: mem.Allocator](s: str, in alloc: A): List[str] fails A.Failure {
    var out = List[str].New()
    for w in s.Split(" ") { out.Push(w) }               // ZK0416: missing `try`: Push fails A.Failure
    return out
}
```

Under D-210 the untyped form of §3.2 compiles with no `try`, and a `FixedBuffer` passed to it is adapted (IN-3).

### 7.3 Arenas and contention (R9-3)

- `Arena[P]` is `local`. Its count and cursor are plain fields behind `Interior`: a bump is an add and a compare, and a
  `Retain` is a plain increment. It cannot cross a `spawn` (R27, `Shareable`).
- `SharedArena[P]` is `Shareable`:
  - an allocation is `fetch_add` on the current chunk's cursor;
  - a chunk that overflows is retired with one compare-and-swap that installs a new chunk from `P`;
  - `Retain` and drop are atomic.

  Under N contending tasks the cursor's cache line moves between cores on every allocation. REQ-MEM-24 prices it.
- **The local alternative is composition, not a new type:** `let local = mem.Arena.WithCapacity(64 * 1024, in: shared)` in each task.
  The task-local arena takes chunks from the shared arena (one atomic operation per chunk) and bumps locally.
  `SharedArena.Release` is a no-op, so chunks stay until the shared arena drops, and views into a local arena's
  chunks remain valid for the shared arena's lifetime.
- `Reset` on either form needs `change self`, so it conflicts statically with live views (R18). Live counted handles
  abort it (F7b).

### 7.4 `GeneralPurpose`

- **Size classes.** 8 to 32 KiB in steps of 12.5% (≈ 48 classes); larger blocks come directly from `Page`.
- **Per-worker caches.** Reached through I21 `ThreadSlot(.GetWorker)`, which holds per-class free lists; refills and
  flushes take 64 blocks at a time.
- **Segments.** 4 MiB segments from `Page`, with 64 KiB pages per size class. A free from another worker goes on the
  page's atomic remote list (mimalloc's design), which the owning worker collects.
- **Checked mode** (`gpa-checks`):
  - freed blocks are filled with `0xDD` and quarantined for 256 frees;
  - a per-page bitmap detects double frees;
  - size-class and alignment mismatches abort;
  - a registry of live blocks with their caller frames is reported at exit.

  The type is the same, so turning it on changes no instance.
- **Rejected:** making `GeneralPurpose` the D-105 default. Its performance is unmeasured (REQ-MEM-22, **U**), and C
  interop needs the C heap. If REQ-MEM-22 is met at M6, a later decision may change the default type of `Main`'s
  slot; the container default `mem.Heap` stays.

### 7.5 `Debug`, `Test` and fail injection

- `Debug[A]` wraps any allocator. The checks are those of §4.3's Debug column. Leaks are reported at the wrapper's
  drop, with the allocation's caller frames (captured with the platform's frame walker, 12 §3.3).
- `Test` is the root of every `test` block (the driver's `testmain.zk` passes a fresh one per test). A leak, a double
  free or a mismatched free fails the test with both sites. Its `Failure` is `Never`, so test code writes no `try`
  for allocation.
- `test.EachFailure(body)` is Zig's `checkAllAllocationFailures`. It runs `body` with `mem.Failing[mem.Test]`, which
  fails the 1st allocation, then the 2nd, and so on, until a run makes no failing allocation. Each run must succeed
  or report `OutOfMemory`, and must leak nothing. Std runs it for every allocating export (INV-MEM-8).

```zaken
// corpus: accept
import std/mem
import std/test
import std/text

test "Lower reports every exhaustion and leaks nothing" {
    test.EachFailure((f: view mem.Failing[mem.Test]) => {
        let r = attempt text.Lower("ÄBC def", in: f)    // fails OutOfMemory on the scheduled allocation
        expect.True(r.IsOk() || r.Error() is .Some(_))
    })
}
```

### 7.6 The `@noalloc` and `@no_panic` check

TYP runs it at S4 over HIR, per body, keyed like every body check (D-164, 04 §7.10). The rule set is §3.7, and here
is what it reads:
1. For each call: the callee's declared facts. For an interface member call: the member's declared facts. For a call
   through a function value: reject.
2. For `@noalloc`, each construct that obtains memory without a call: an `in` slot (ZK0263, RES), an `in:` argument, a
   C5 conversion, a boxed lambda environment (D-222) and `spawn`.
3. For `@no_panic`, each explicit panic source: `panic`, `assert`, `!` on `none`. Overflow and bounds traps are not
   panics for this fact (D-164).
4. Drops: under `@noalloc`, only of `drop_noalloc` types (D-164, §3.7). Under `@no_panic`, a drop is checked against
   `Drop.Drop`'s declared facts. `Drop.Drop` is not `@no_panic`, so a `@no_panic` body drops only values without a
   user `Drop`, or whose `Drop` conformance is declared `@no_panic`.
5. A conformance member is checked against the interface member's facts (ZK0116, D-90).

The check never reads another body (INV-X-5). It reads signatures and the HIR of the body only.

### 7.7 The zero-heap audit (R11-9c, D-216)

`zaken audit memory [--level heap-free | static-memory] [--target T]`:
1. Build the instantiated call graph from the entry thunk (`.zaken/gen/entry.zk`, §3.6), including the runtime.
2. From S8's allocation-site facts (§3.8), mark every instance that constructs or receives a value of `Heap`,
   `FallibleHeap`, `GeneralPurpose` or `Page`, and every `extern` call to a C allocation function (`malloc`,
   `calloc`, `realloc`, `HeapAlloc`, `operator new`), named by the `FnAttrs.malloc` flag that
   `cimport` records per imported function, or by a `bind.toml` `free` fact ([15-ffi-unsafe](15-ffi-unsafe.md) §7.6).
3. `heap-free` passes when no reachable instance constructs a heap value and the root is not a heap. `static-memory`
   also requires that no reachable instance outside the runtime's reservation functions touches `Page`.
4. Report every allocation site with its allocator type, the largest frames (`zaken query frame-size`), and the
   runtime reservations (task stacks with their reserve sizes, task records, poller tables).

The audit is a report and a flagship gate. It never decides whether a program compiles (12-performance §12.4:
whole-program analyses are never used to accept or reject a program). Within one function, `@noalloc` is the
compile-time proof.

### 7.8 Worked zero-heap program: a log tally

A layer-1 program that reads log lines from standard input, counts them per level and reports the longest line,
with no heap reachable. `Main` has no `in` slot, so the entry thunk builds `mem.Never{}` and no heap value exists.

```zaken
// corpus: accept
import std/io
import std/mem
import std/fmt
import std/text
import std/collections

type Level = text.InlineString[16]

struct Tally {
    perLevel: collections.InlineMap[Level, int, 8]      // at most 8 distinct levels
    lines: int
    longest: int
}

export func Main(args: str[]): int fails io.IoError | mem.OutOfMemory | Utf8Error {
    var input = u8[16384]{}                               // the read buffer, on Main's frame
    var line = collections.InlineList[u8, 4096].New()     // the current line, which may span two reads
    var tally = Tally{ perLevel: .New(), lines: 0, longest: 0 }
    for {
        let n = try io.In.Read(change input)
        if n == 0 { break }
        for b in input[0..n] {
            if b != 0x0A { try line.Push(b); continue }
            try Count(change tally, try str.FromBytes(line.AsSlice()))
            line.Clear()
        }
    }
    var out = u8[256]{}
    try io.Out.Write(try fmt.To(change out, $"lines={tally.lines} longest={tally.longest}\n").Bytes())
    for e in tally.perLevel.Items() {
        try io.Out.Write(try fmt.To(change out, $"{e.key}: {e.value}\n").Bytes())
    }
    return 0
}

func Count(change t: Tally, line: str) fails mem.OutOfMemory {
    t.lines += 1
    if line.Len() > t.longest { t.longest = line.Len() }
    var key = Level.New()
    try key.Append(FirstWord(line))                       // ≤ 16 bytes by construction
    try t.perLevel.Update(key, 1, (n) => n + 1)           // fails when a 9th level appears
}

@noalloc
func FirstWord(line: str): str {                          // a view of `line` (E3), or a literal
    let w = line.Split(" ").Next() ?? "-"
    if w.Len() > 16 { return "other" }
    return w
}
```

The audit's expected report (a golden of the M4 flagship; the frame sizes are illustrative, **E**):

```text
$ zaken audit memory --level static-memory
memory audit: logtally (x86_64-pc-windows-msvc)
  root: mem.Never (Main has no `in` slot)
  heap values reachable: 0 (Heap, FallibleHeap, GeneralPurpose)
  Page reachable outside runtime reservations: 0
  allocation sites reachable: 0
  largest frames: Main 21,064 bytes; Count 72 bytes
  runtime reservations: main task stack, 1 MiB reserved (64 KiB committed at start)
  result: static-memory PASS
```

Every buffer is a `T[N]` value in a frame. Every container is inline. Formatting goes to a stack buffer, and every
exhaustion case is a reported `OutOfMemory`, which `Main` returns as a failure (05 §5.11 maps it to an exit code).

### 7.9 The R11-9 acceptance programs

The same Std parser (`encoding/json`, layer 2, D-211) is used with three allocators. Its signature is the typed form:

```zaken
// corpus: parse
export func Parse[A: mem.Allocator](text: str, in alloc: A): Value fails ParseError | A.Failure   // Value = Value[A.Stored] (IN-4)
```

Exactly two things change between the programs: the `in:` argument, and whether an `OutOfMemory` arm is needed.

| Program | `in:` argument | `try` and `catch` | Corpus |
| --- | --- | --- | --- |
| (i) Arena | `in: arena` (`Arena[Heap]`, `Failure = Never`) | `try` for `ParseError` only; no `OutOfMemory` arm | `mem/acceptance/arena.zk` |
| (ii) Fixed buffer | `in: fixed` (`FixedBuffer`, `Failure = OutOfMemory`) | `try` for `ParseError` and `OutOfMemory`; the caller's `catch` gains one arm | `mem/acceptance/fixed.zk` |
| (iii) Fail injection | `in: f` (`Failing[Test]`, `Failure = OutOfMemory`) under `test.EachFailure` | As (ii), and every run either succeeds or reports `OutOfMemory`, leaking nothing | `mem/acceptance/inject.zk` |

```zaken
// corpus: accept
import std/mem
import std/encoding/json
import std/test

func KeysArena(text: str, in alloc): int fails json.ParseError {
    let arena = mem.Arena.WithCapacity(64 * 1024)        // over the forwarded abort-class allocator
    let doc = try json.Parse(text, in: arena)           // fails json.ParseError (A.Failure is Never)
    return doc.Len()
}

func KeysFixed(text: str): int fails json.ParseError | mem.OutOfMemory {
    var buf = u8[65536]{}
    let fixed = mem.FixedBuffer.Over(change buf)
    let doc = try json.Parse(text, in: fixed)           // fails json.ParseError | mem.OutOfMemory
    return doc.Len()
}

test "json.Parse under every allocation failure" {
    test.EachFailure((f: view mem.Failing[mem.Test]) => {
        let r = attempt json.Parse(`{"a": [1, 2, {"b": "c"}]}`, in: f)
        expect.True(r.IsOk() || r.Error() is .Some(_))
    })
}
```

The allocator benchmarks (bump versus `GeneralPurpose` versus C `malloc`) join the R9-7(a) suite as REQ-MEM-20..24.

### 7.10 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| Zig's type-erased `Allocator` (pointer and vtable) as the `in` type | An indirect call per allocation unless LLVM devirtualizes it; R11-9(b) forbids forced dynamic dispatch. `AnyAlloc` keeps it as an opt-in |
| `Try…` twins of every allocating API (D-96's first wording) | Two names per operation, a lint to keep them in step, and Buk's charter law against twins (D-211) |
| An untyped slot over an abstract `Failure` | `try` in every `in alloc` body (§7.2) |
| A prelude alias per allocator (`ArenaList[T]`) | Two names for one type (D-105) |
| Counted handles everywhere, as in the first draft (`AllocHandle` with an atomic count) | Every container pays an atomic count, even with the heap. Scratch escapes were runtime aborts, where a view kind makes them compile-time errors |
| `alloca`/VLAs | Unbounded frames defeat stack probes and the frame-size query; task scratch gives the same speed with a stated bound (D-96) |
| Making `GeneralPurpose` the default | Unmeasured (§7.4) |
| Inferring `noalloc` from bodies (Buk) | Boundary facts inferred from bodies are what broke Buk's incremental build (02 P3); D-99 makes them declared |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-MEM-1 | wrong code | An allocator conformance returns overlapping or misaligned blocks | `@trusted` is audited (`zaken audit unsafe`); `Debug` over it in tests; the oracle's provenance heap (INV-MEM-9) | Fix the allocator; a second defect of this class triggers a redesign (00 §10) |
| FAIL-MEM-2 | wrong code | A container passes the wrong size or alignment to `Release` | `Test` in every Std test (REQ-MEM-5); TEST-O1 | Fix plus regression |
| FAIL-MEM-3 | wrong code | A borrowed-class container outlives its buffer | INV-MEM-6 corpus; if one is accepted, it is a BCK soundness bug | BCK fix with a lattice cell (`backing=allocator class`) |
| FAIL-MEM-4 | false rejection | The abort-class rule rejects a program that wants reporting with an untyped slot | ZK0416 with the typed-slot fix-it | Use the typed slot; if a dogfood flagship logs it as friction, revisit D-210 with the log |
| FAIL-MEM-5 | performance cliff | Allocator-specific instances multiply code size | The instance-size report (R9-5) per allocator type | Make the generic shell thinner over a non-generic core taking `view any Allocator` for cold paths only |
| FAIL-MEM-6 | performance cliff | The bump fast path keeps `cursor` in memory (missing fresh-allocation metadata) | The §7.1 golden; REQ-MEM-20 | CG fix; the golden blocks the regression |
| FAIL-MEM-7 | performance cliff | `SharedArena` contention | REQ-MEM-24 | Document `Arena.WithCapacity(n, in: shared)` per task; a lint suggests it inside `spawn` loops |
| FAIL-MEM-8 | wrong code | A heap becomes reachable through a path the audit does not model (a C library calling `malloc` internally) | The audit names `extern` calls without `alloc` facts as "unknown allocation behaviour" | Mark the binding; `static-memory` fails until it is classified |
| FAIL-MEM-9 | internal error | A missing L15 member in a Std build | Lang-item validation at S3 emits a diagnostic (FAIL-STD-4) | Diagnostic names the member |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-MEM-M1-1 | M1 | The toy-IR declarations of `Allocator` (with `Stored` and `Failure`) and the three handle classes, used by the borrow prototype | Lattice cells `backing=static`, `counted`, `borrowed` (H9, H9b, H23, F7a, F7b) pass in the prototype |
| DEL-MEM-M2-1 | M2 | TYP: the `in` slot rules IN-1..IN-7, default type arguments (D-105), `fails A.Failure` substitution, ZK0173, ZK0174, ZK0177 | Corpus `mem/in-slot/` and every `corpus:` block of §3 green |
| DEL-MEM-M2-2 | M2 | TYP: the `@noalloc`/`@no_panic` check (§7.6), ZK0171, ZK0172 | Corpus `noalloc/`, `nopanic/` green; the §3.7 blocks |
| DEL-MEM-M2-3 | M2 | CG: the bump-loop golden of §7.1 on LLVM (R9-7b) | The golden matches: no call and no cursor load or store in the loop |
| DEL-MEM-M3-1 | M3 | `std/mem` core on the interpreter: the interface, `Heap`, `Page`, `Arena`, `FixedBuffer`, `Scratch`, `Never`, `Empty`, `Aborting`, `Borrowed`, `Test`, `Failing`, `Pool` | INV-MEM-9 oracle corpus; DEL-STD-M3-1 |
| DEL-MEM-M4-1 | M4 | The rest of the roster except `SharedArena` and `Logging`; the stack-first types of §4.4; `fmt.To`; the price list measured | REQ-MEM-1, REQ-MEM-5, REQ-MEM-20, REQ-MEM-21, REQ-MEM-23 measured and reported |
| DEL-MEM-M4-2 | M4 | `zaken audit memory` and `zaken query alloc-sites` | INV-MEM-10 completeness test |
| DEL-MEM-M4-3 | M4 | The zero-heap flagship (§7.8) and the freestanding flagship (D-223) | REQ-MEM-3, REQ-MEM-4 |
| DEL-MEM-M5-1 | M5 | `SharedArena`, `Logging`, the three acceptance programs | REQ-MEM-2, REQ-MEM-24 |
| DEL-MEM-M6-1 | M6 | `GeneralPurpose` measured against mimalloc and the platform heap | REQ-MEM-22 met or a written exception here |

## 10. Tests

- **Corpus families:**
  - `mem/in-slot/`: IN-1..IN-7, positive and negative, including adaptation notes;
  - `mem/classes/`: one case per class for escape, `Reset` and count;
  - `mem/borrowed-escape/`: INV-MEM-6;
  - `mem/misuse/`: REQ-MEM-5;
  - `mem/acceptance/`: §7.9;
  - `noalloc/` and `nopanic/`: §3.7;
  - `stack/`: the inline types at their capacity boundaries (N−1, N, N+1), zero-size `T`, and `N = 0`.
- **Lattice axes** ([13-testing](13-testing.md) §7.3.1): the `backing` axis gains `allocator class` with the values
  `static`, `counted-local`, `counted-shareable` and `borrowed`. The `holder` axis gains `inline` (InlineList,
  InlineMap).
- **Oracle:** every Std test runs under TEST-O1 with `Test` as the root.
- **Fail injection:** `test.EachFailure` over every allocating export (INV-MEM-8).
- **Benchmarks:** REQ-MEM-20..24 in the R9-7(a) suite, with the allocation benchmarks reported beside Zig and Rust.

## 11. Review checklist

1. Does the change add a compiler rule that names an allocator type (INV-MEM-2)?
2. Does every new allocating Std API exist once, declare `fails A.Failure` or use an untyped slot, and avoid the `Try`
   prefix (INV-MEM-5)?
3. Does every new allocator declare its `Stored` class and `Failure` and carry `@trusted("reason")` with a checkable
   reason?
4. Does a new allocator have rows in §4.2 and §4.3, a `Debug` test of each misuse, and a line estimate?
5. Does the change add a hidden allocation (a box, a buffer, a runtime table) without naming its allocator
   (INV-MEM-10)?
6. Are `@noalloc`/`@no_panic` declared where §3.7's scope requires them?
7. Does a fast-path change keep the §7.1 golden?
8. Is every performance number labelled D, E or U?

## 12. Open items

None. The choices of this document are D-210 to D-223 ([../17-open-questions.md](../17-open-questions.md) §17.5).
