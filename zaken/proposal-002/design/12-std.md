# Zaken engineering design: the standard library (STD)

Status: design for review. Nothing here is implemented, and no number in this
document is a measurement. Rule zero of [00-architecture](00-architecture.md)
applies: a Std change names the `STD` IDs it delivers or touches.

This document owns:
- the architecture and layers of Std;
- **the complete intrinsic list** (25 of the budget of 25) and **the complete
  lang-item list** (20 of the budget of 20), each with its reason, reconciled
  with the subsystem documents that reference them (§3.3, §3.4, §12);
- the layer-1 API outline, as Zaken signatures;
- the layer-2 and layer-3 module lists;
- the performance baselines of the hot paths;
- the co-evolution rules that make 00 §11 concrete;
- which Std modules land at which milestone, alongside which flagship program.

The proposal chapter is [../10-stdlib.md](../10-stdlib.md). The runtime half of
`std/task` is specified in [10-runtime](10-runtime.md).

## 1. Purpose and scope

Std gives a command-line tool, a service, a data job or a compiler tool its
basics without a third-party package. It is Zaken source shipped with the
toolchain, precompiled into the cache, and written against frozen language
features only. The compiler knows Std only through the two lists in §3.

**Non-goals:**
- No Std type is known to the compiler by its spelling (INV-X-10).
- No catch-all error type, no `DynError` (D-Q8).
- No global mutable state visible to users. Process-wide state (stdout buffer,
  scheduler) lives behind runtime-owned handles.
- No Std code written against a language feature that is not yet frozen
  (§7.6).
- The extended packages (`sqlite`, `postgres`, `gpu`, `image`, `audio`,
  `protobuf`, `grpc`) are outside the toolchain and outside this document.
- No in-process panic recovery (05 §5.2).
- No generators (`yield`) in 1.0 (D-Q14).

## 2. Owner

| Path | Owner subsystem | Writers |
| --- | --- | --- |
| `std/core`, `std/mem`, `std/collections`, `std/text`, `std/fmt`, `std/io`, `std/fs`, `std/os`, `std/test` | STD (this document) | One writer per module per wave ([14-process](14-process.md) §7.3) |
| `std/task`, `std/time` (timer wheel) | RT ([10-runtime](10-runtime.md)) for the scheduler, stacks, poller and timers; STD for the public API surface | One writer for `std/task/rt`, one for the rest |
| `std/meta`, `std/build` | INT ([08-interp-meta](08-interp-meta.md)) for semantics; STD for naming and layout | One writer |
| Layer-2 and layer-3 modules (§4.4) | STD | One writer per module |
| `std/BUDGET.toml` (the machine-readable intrinsic and lang-item lists) | STD; amendments need CG and RES review | One writer, Tier 3 review |
| `zaken_mir/catalog.toml` rows for intrinsics | MIR ([05-mir](05-mir.md)); the row's *existence* is governed here | — |

**Review tier.** Any Std module containing an `unsafe` block, and the whole of
`std/task`, is Tier 3 (three reviewers, 00 §10). Other Std modules are Tier 1.

## 3. Interfaces

### 3.1 How the compiler meets Std

Std declares intrinsics and lang items by attribute. The compiler resolves them
by declared identity during S3 ([00](00-architecture.md) §3), never by name.

```zaken
// Zaken proposal (Std)
@intrinsic(.ArithOverflow)
export func ArithOverflow[T: Integer](const op: ArithOp, a: T, b: T): (T, bool)   // body-less; the catalog row is the semantics

@lang(.Option)
export enum Option[T] {
    Some(value: T)
    None
}
```

Rust-level contract (the sketches name the owner modules; RES and MIR own the
code):

```rust
// zaken_sema::lang (owner: RES). Generated from std/BUDGET.toml.
#[derive(Copy, Clone, Eq, PartialEq, Hash, Debug)]
#[repr(u8)]
pub enum LangItem {
    Drop, Copy, Option, Result, Iterator, Cursor, Eq, Ordered,
    Additive, Multiplicative, Index, FormatText, ListLiteral, Box,
    Allocator, Interior, Panic, Scope, CancelMask, RuntimeStart,
}
impl LangItem { pub const COUNT: usize = 20; }

pub struct LangItemTable { decl: [Option<DeclId>; LangItem::COUNT] }  // a fact of S3 sig
impl LangItemTable {
    pub fn get(&self, item: LangItem) -> Option<DeclId>;                // None under --runtime none for runtime items
}

// zaken_mir::catalog (owner: MIR). Generated from catalog.toml; one row per identity.
#[derive(Copy, Clone, Eq, PartialEq, Hash, Debug)]
#[repr(u8)]
pub enum IntrinsicId {
    ArithOverflow, BitOp, FloatOp, Trap,
    AtomicLoad, AtomicStore, AtomicRmw, AtomicCmpXchg, Fence,
    MemCopy, Volatile, RawMove, HeapOp,
    SimdLanewise, SimdShuffle, SimdMemory, SimdReduce,
    TypeQuery, StackStart, StackSwitch, ThreadSlot, CpuHas,
    MetaQuery, MetaEmit, BuildDeclare,
}
impl IntrinsicId { pub const COUNT: usize = 25; }
```

**Facts read by Std's compilation:** none beyond ordinary module compilation.
**Facts Std contributes to the compiler:** the `LangItemTable` (through S3 of
`std/core`, `std/mem`, `std/fmt`, `std/task`) and the declaration IDs of the
25 intrinsic functions.

### 3.2 The counting rule

- **One identity is one entry.** Each `@intrinsic(.Name)` and each `@lang(.Name)`
  counts once.
- **A compile-time selector does not create new entries** (05-mir §4.8.4). A
  selector is allowed when every member has the same operand shape and the
  same may-fail, may-panic and may-block columns; members may differ in
  whether they read or write the pointed-to place, as `SimdMemory` (Load,
  Store) already does in the MIR catalog. An operation that may block, may
  call user code or has another shape gets its own identity.
- **A type the compiler reaches only through the declared signature of a
  lang item is not a lang item.** `Display` is reached through the parameter
  type of `fmt.Text.FromPlan`; `Task[T, E]` through the result type of
  `Scope.Spawn`. The compiler never resolves them on their own.
- **A lang item may have several members** when they serve one compiler
  feature: `fmt.Text` with its constructor and plan type, `Scope` with `Enter`,
  `Spawn`, `Join` and its `Drop`, `CancelMask` with `Enter` and `Exit`.
- **Language-defined things are not lang items.** Builtin types (scalars, `str`,
  `[]T`, `[N]T`, `view T`, `change T`, `*T`, tuples, function types, `Range[T]`
  built by `..`/`..=`, and the compile-time handles `meta.Type`, `meta.Decl`,
  `meta.Code`), builtin bounds (`Owned`, `Shareable`, `NoDrop`), predeclared
  functions (`panic`, `assert`, `embed`) and language attributes
  (`@must_finish`, `@local`, `@shareable`, `@interior`, `@may_dangle`,
  `@derive`, `@deriver`, `@repr`, `@budget`, `@cancellation`, `@intrinsic`,
  `@lang`, `@bench`) are owned by the language reference. Std may add methods to
  builtin types (`extend int { … }`, `extend[T: Integer] Range[T]: Iterator` in
  `std/core`), as Go and Zig libraries do.
- **Codegen contracts are not lang items.** The platform entry symbol (which
  calls `RuntimeStart`), the test table symbol `zaken_test_table`, stack
  probes, the FFI counter bracket around extern calls, the error-return trace
  write, and the `captures errno`/`captures LastError` read after an extern call
  are obligations of CG ([09-codegen](09-codegen.md)) that Std relies on
  ([10-runtime](10-runtime.md) §3.3). None of them names a Std item. The test
  binary's `Main` is a source file generated by the driver
  (`.zaken/gen/testmain.zk`, as Go generates `_testmain.go`), which imports
  `std/test` by ordinary name resolution.

### 3.3 The intrinsic list (25 of 25)

Every intrinsic is body-less in Std and has one row in `catalog.toml`.
"Irreducible" means it cannot be written in Zaken, even with `unsafe`, at
acceptable cost. Zaken has no inline assembly, so anything that needs a
specific instruction, register or linker feature is an intrinsic. The
semantics columns (reads, writes, block, panic) are owned by
[05-mir](05-mir.md) §4.8.4; this table owns the list, the public signatures
and the reasons. The "05 row" column maps each entry to the MIR table as
committed; §12 lists the amendments that table needs.

| # | Identity and signature | 05 row | Why irreducible | Main users |
| --- | --- | --- | --- | --- |
| I1 | `ArithOverflow[T: Integer](const op: ArithOp, a: T, b: T): (T, bool)`; Add, Sub, Mul | 1 | The language's `+ - *` trap and have no flag-returning form; without a 128-bit type, a 64-bit overflowing multiply cannot be detected cheaply in source | `CheckedAdd`, `TryAdd`, parsers, big integers |
| I2 | `BitOp[T: Integer](const op: BitOpKind, x: T, n: int): T`; PopCount, LeadingZeros, TrailingZeros, ByteSwap, BitReverse, RotateLeft, RotateRight | 2 | Single instructions; portable loops are an order of magnitude slower and not reliably recognized | `Map` group scan, UTF-8 decoding, Ryu, endian conversion |
| I3 | `FloatOp[T: Float](const op: FloatOpKind, a: T, b: T, c: T): T`; Sqrt, Fma, Floor, Ceil, Trunc, Round, Abs, CopySign, Min, Max (unused operands ignored) | 3 | Exact IEEE results (single-rounding `Fma`, correctly rounded `Sqrt`) in one instruction; no libm in `std/core` | `std/math`, `simd`, formatting |
| I4 | `Trap(): Never` | 4 | Works with corrupted state and without any library; lowers to `ud2`/`brk` | the last step of the `Panic` lang item; `--runtime none` |
| I5 | `AtomicLoad[T: AtomicScalar](p: *T, const order: MemOrder): T` | 5 | The memory model: only the compiler may order or fuse memory accesses | `AtomicValue`, `Atomic`, locks, the scheduler |
| I6 | `AtomicStore[T: AtomicScalar](p: *T, v: T, const order: MemOrder)` | 6 | As I5 | as I5 |
| I7 | `AtomicRmw[T: AtomicScalar](const op: RmwOp, p: *T, v: T, const order: MemOrder): T`; Xchg, Add, Sub, And, Or, Xor, Min, Max | 7 | As I5 | counts, run-queue indices |
| I8 | `AtomicCmpXchg[T: AtomicScalar](p: *T, expected: T, desired: T, const success: MemOrder, const failure: MemOrder, const weak: bool): (T, bool)` | 8 | As I5 | deques, locks, the first-failure claim |
| I9 | `Fence(const order: MemOrder)` | 9 | As I5 | Chase–Lev deque, seqlocks |
| I10 | `MemCopy(dst: *u8, src: *u8, n: int, const overlapping: bool)` | 10 | Lowers to the backend's `memcpy`/`memmove`; a Zaken loop is far slower in debug builds and depends on idiom recognition in release builds | List growth core, `String`, I/O buffers |
| I11 | `Volatile[T: Copy](const op: VolatileOp, p: *T, v: T): T`; Load, Store | 12 and 13, merged | Must not be elided or merged | MMIO, `test.BlackBox` |
| I12 | `RawMove[T](const op: RawMoveOp, p: *T, v: ?T): ?T`; Read (moves the value out of `*p` without dropping anything), Write (moves `v` into `*p` without dropping the old contents) | new | Assignment through a raw place drops the old value (INV-MIR-9), and a move out of raw memory is invisible to the moves analysis. Containers need bitwise moves in and out of uninitialized storage. Dropping an element in place is `RawMove(.Read)` followed by the ordinary drop of the result | `List`, `Deque`, `Map`, `Pool`, `Box` |
| I13 | `HeapOp(const op: HeapOpKind, p: *u8, size: int, align: int, newSize: int): *u8`; Allocate, Release, Resize (null means exhausted) | new | Allocation must behave the same in compile-time evaluation, where `extern` calls are refused (ZK0620), and the interpreter must see allocation boundaries for provenance ([08-interp-meta](08-interp-meta.md) §7.3); natively it lowers to the platform allocator | `mem.Heap`, arenas' page source |
| I14 | `SimdLanewise[V: SimdVector, W: SimdVector](const op: LaneOp, a: V, b: V, c: V): W`; arithmetic (no integer division), bitwise, compare (W is the mask), Select, Fma, conversions | 14 | Vector registers have no Zaken spelling (10 §10.5) | `simd.Vec`, hashing, UTF-8 validation, `Words` |
| I15 | `SimdShuffle[V: SimdVector, const lanes: [N]int](a: V, b: V): V` | 15 | As I14; the lane pattern must be a constant | `simd`, base64, hex |
| I16 | `SimdMemory[V: SimdVector](const op: SimdMemOp, p: *V.Lane, v: V): V`; Load, Store (unaligned) | 16 | As I14 | `simd.Vec.Load`, `Store` |
| I17 | `SimdReduce[V: SimdVector](const op: ReduceOp, a: V): V.Lane`; Sum, Min, Max, And, Or | 17 | Horizontal operations have target-specific lowerings | `Dot`, checksums |
| I18 | `TypeQuery[T](const q: TypeQueryKind): int`; SizeOf, AlignOf, NeedsDrop (0 or 1) | 18 | Layout comes from `zaken_sema::layout` and needs-drop from type properties (decision D-56); generic Std code passes size and alignment to its non-generic cores; folded to a constant at S8 | `List`, `Map`, `Pool`, `Arena` |
| I19 | `StackStart(ctx: *Context, stackTop: *u8, entry: *u8, arg: *u8)` | 19 | Writes a new task's initial register context; needs the target ABI's register conventions | the scheduler only ([10-runtime](10-runtime.md) §7.4) |
| I20 | `StackSwitch(from: *Context, to: *Context)` | 20 | Saves and restores callee-saved registers, the stack pointer and, on Windows, the TEB stack bounds | the scheduler only |
| I21 | `ThreadSlot(const op: SlotOp, v: *u8): *u8`; GetWorker, SetWorker, FfiCounter, GetTraceRing, SetTraceRing | 21, extended | Native TLS models are linker and ABI features (initial-exec TLS on ELF and Mach-O, the TLS directory on PE). `FfiCounter` returns the address of the calling thread's FFI counter word, which CG increments around every extern call; the trace-ring word is where CG writes error-return trace entries ([10-runtime](10-runtime.md) §3.3, C2, C3, C9) | the scheduler, the blocked-worker monitor, error-return traces |
| I22 | `CpuHas(const feature: CpuFeature): bool` | 23 | `CPUID` has no source spelling; at compile time it answers from the target's baseline feature set (05 §4.8.4) | `simd` runtime dispatch, `crypto` |
| I23 | `MetaQuery(const op: MetaOp, handle: meta.Decl, args: []meta.Value): meta.Value` (08's `meta_query`) | 24, renamed | Reflection, target and option queries (`build.Target`, `build.Options`, including the target's stack-probe interval) and `embed` answer from the compiler's tables; compile-time only | `std/meta`, `std/build`, derivers, `embed`, the runtime's guard size |
| I24 | `MetaEmit(code: meta.Code): meta.Code` (08's `meta_emit`) | new (D-58) | Materializes `quote` fragments into typed declarations; only the compiler can produce them | the quote materializer only |
| I25 | `BuildDeclare(action: build.Action): build.ActionOutput` (08's `build_declare`) | new (D-58) | Appends an action to the build graph; available only in `Mode::Build` | `std/build` |

**Removed from the 05 table, and why** (so they are not re-added by accident):
- `MemSet` (05 row 11): zero-initialization is a language operation, and
  `Fill` is a Std loop that LLVM's idiom recognition turns into `memset`.
- `StackProbeInterval` (05 row 22): a target constant, read at compile time
  through `MetaQuery` (`const Guard = build.Target.StackProbeInterval()`).
- `VolatileLoad` and `VolatileStore` (05 rows 12 and 13) are one identity
  (I11), as `SimdMemory` is.

**Not intrinsics, and why:**
- A 64×64→128 multiply (`MulWide`) is Std code over 32-bit halves. If foldhash
  or Ryu then misses its baseline by more than 10% (REQ-STD-21, REQ-STD-28),
  an amendment must free a slot first, for example by merging `AtomicLoad` and
  `AtomicStore` under the counting rule.
- Lossy numeric conversions (`Truncate`, saturating float-to-int, `ToBits`)
  are Std code over the language's checked conversion, masking and an `unsafe`
  `RawMove(.Read)` of a reinterpreted pointer.
- `MemCompare` is Std code over `simd`.
- Backtraces on panic use the platform's unwinder-free APIs through `extern`
  calls (`RtlCaptureStackBackTrace`, frame-pointer walking on ELF and Mach-O,
  where CG keeps frame pointers); no register intrinsic is needed.

**The budget is full.** Adding an intrinsic needs a design amendment that
retires or merges one (§7.6 rule 6).

### 3.4 The lang-item list (20 of 20)

| # | Lang item | Kind, in module | Compiler feature that needs it | Read by | Under `--runtime none` |
| --- | --- | --- | --- | --- | --- |
| L1 | `Drop` | interface, `core` | Drop glue and elaboration on every exit (04 §4.2) | S3 props, S5, S6 | present |
| L2 | `Copy` | marker interface, `core` | Copy versus move; the Copy bound; `with` updates | S3 props, S4, S6 | present |
| L3 | `Option` | enum, `core` | `?T`, `none`, `??`, `?.`, postfix `!`, `?view T` results; must-finish propagation (07-analyses) | S4, S5 | present |
| L4 | `Result` | enum, `core` | `attempt`, `try r` | S4, S5 | present |
| L5 | `Iterator` | interface, `core` | `for`, `try for` | S4 | present |
| L6 | `Cursor` | interface, `core` | `for` over lending cursors (D-Q17) | S4 | present |
| L7 | `Eq` | interface, `core` | `==`, `!=` and literal patterns on non-scalar types | S4 | present |
| L8 | `Ordered` | interface, `core` | `<`, `<=`, `>`, `>=` and range patterns on non-scalar types | S4 | present |
| L9 | `Additive` | interface, `core` (`Add`, `Sub`, `Neg`) | `+`, binary `-`, unary `-`, `+=`, `-=` on non-scalar types (06 §6.3's "`+` to `Add`") | S4 | present |
| L10 | `Multiplicative` | interface, `core` (`Mul`, `Div`, `Rem`) | `*`, `/`, `%` and compound forms on non-scalar types | S4 | present |
| L11 | `Index` | interface, `core` | `a[i]`, `a[i..j]` on non-builtin types | S4 | present |
| L12 | `FormatText` | `fmt.Text` with `FromPlan` and `Plan` | `$"…"` lowers to one call taking a static plan and `[]view any Display` (08 §8.6a); `Display` is reached through that parameter type; string literals typed as `fmt.Text` (D-39) | S4, S5 | present |
| L13 | `ListLiteral` | interface, `core` (`static func FromArray[const N: int](take items: [N]Item, in alloc): Self`) | Conversion C5: an array literal where a container is expected (03 §3.14). `List` conforms; the compiler never names `List` itself | S4 | present |
| L14 | `Box` | struct, `mem` | Conversion C8, `Box[T]` to `Box[any I]` (04-types-hir) | S4, S9 | present |
| L15 | `Allocator` | interface, `mem` | `in alloc` parameters, `in: x` arguments, forwarding (04 §4.6); its own diagnostic help (06-borrowck) | S3, S4 | present |
| L16 | `Interior` | struct, `mem` (`Interior[T]`, the `UnsafeCell` analog) | No `readonly`/`noalias` on pointers to it; writes through look views permitted in the oracle (D-60, INV-CG-12) | S9, the interpreter | present |
| L17 | `Panic` | function, `core` (`func Panic(kind: PanicKind, site: SourceSite, msg: str): Never`) | `panic`, `assert`, bounds, overflow, `!` on `none`, unreachable arms | S5, S9 | present (writes to a platform hook, then `Trap`) |
| L18 | `Scope` | struct, `task` (`Enter`, `Spawn`, `SpawnOwned`, `Join`, `ClaimFailure`, `CountLateFailure`, and its `Drop`, which cancels and joins) | `scope`, `spawn`, scope handles; `Task[T, E]` reached through `Spawn`'s result | S4, S5, S9 | **absent**: `scope` and `spawn` are rejected by S4 |
| L19 | `CancelMask` | struct, `task` (`Enter`, `Exit`) | Cleanup runs execute with cancellation masked (04 §4.2, INV-ANL-4) | S5, S9 | **absent**: the brackets lower to nothing |
| L20 | `RuntimeStart` | function, `task` (`func Start[E: Error](kind: EntryKind, name: str, body: (args: []str, in alloc) => int fails E): int`) | The platform entry calls it with `Main` (`.Main`); each `test` block's compiler-generated thunk calls it with `.Test` and the test's name; it prints a failure and maps exit codes (05 §5.11) | S5, S9 | present, from `std/core/freestanding` (no scheduler; the program supplies the platform entry) |

**The budget is full.** Before a 21st lang item, an amendment must show that
the need cannot be met by a signature-reached type (§3.2) and must retire one.

**Reconciliation with the subsystem documents.** [04-types-hir](04-types-hir.md)
lists `Range`, `Display`, `List` and `Task`, and [05-mir](05-mir.md) lists
`Task` and `ErrorTrace`. In this list `Range` is a builtin type, `Display` and
`Task` are reached through signatures, `List` is reached through `ListLiteral`,
and the error-return trace is a CG write through the `ThreadSlot` trace-ring
word (I21) instead of a call. §12 records the amendments.

**Freestanding mode.** `std/core`, `std/mem` (with `Heap` only where the
platform hook provides pages), `std/fmt` and `std/collections` are available.
L18 and L19 are absent. L17 and L20 come from `std/core/freestanding`, which
needs one platform hook supplied by the program
(`@export func PlatformWrite(bytes: []u8)`), or traps silently.

## 4. Data structures: architecture and APIs

### 4.1 Layers and the module graph

Modules form a DAG checked by the compiler (no cycles between modules, 09). The
layering, lowest first:

```
core ─► fmt ─► mem ─► collections ─► text ─► io ─► os ─► fs ─► test
                 │                                   └─► task ─► time ─► net ─► (layer 3)
                 └─► (freestanding programs stop here, plus collections)
```

- `core` depends on nothing. It never allocates and never calls `extern`
  functions (INV-STD-4). `Display` and the `Formatter` sink interface live
  here, so `fmt` and every type can format without allocation.
- `fmt` owns `Text`, plans, number formatting and parsing; it allocates
  nothing.
- `mem` owns allocation. `collections` and `text` allocate only through
  allocators passed with `in`.
- `io`, `os`, `fs` are hosted only.

**Layers by delivery** (10 §10.7): layer 1 = `core mem collections text fmt
io fs os test`; layer 2 = `task time net(TCP, UDP, DNS) log cli encoding/json`;
layer 3 = `net/tls net/http crypto compress regex math time/zones` plus the
rest of `encoding`, `hash`, `ffi` and `meta` breadth.

### 4.2 Naming grammar (lint, 10 §10.3)

Constructors `New`, `WithCapacity`, `From`. Size `Len`. Access `Get`/`GetMut`
returning `?view T`/`?change T`. Fallible variants `Try…`. Lossy conversions are
verbs (`Truncate`, `Lossy`). Boolean queries `Is…`/`Has…`. Iteration methods
return iterators: `Items`, `Keys`, `Values`. Exported fields are camelCase.
`none` is the absent value. The lint is part of `zaken lint` and is an error in
Std (INV-STD-8).

### 4.3 Layer-1 API outline

The outline fixes names, modes, allocation and failure. Bodies and private
helpers are omitted. Every block is a *Zaken proposal (Std)*.

**`std/core`**

```zaken
@lang(.Option) export enum Option[T] { Some(value: T)
    None }                                                   // `none` is the language's spelling of .None
extend[T] Option[T] {
    export func IsSome(self): bool
    export func IsNone(self): bool
    export func Get(self): ?view T                            // a view of the payload
    export func OrElse(take self, take fallback: T): T
    export func OrFail[E: Owned](take self, take error: E): T fails E
    export func Map[U](take self, f: (T) => U): ?U
    export func Take(change self): ?T                         // leaves none
    export func Replace(change self, take v: T): ?T
}

@lang(.Result) export enum Result[T, E: Owned] { Ok(value: T)
    Err(error: E) }
extend[T, E: Owned] Result[T, E] {
    export func IsOk(self): bool
    export func Value(take self): ?T
    export func Error(take self): ?E
}

export enum Ordering { Less
    Equal
    Greater }

@lang(.Drop) export interface Drop { func Drop(take self) }
@lang(.Copy) export interface Copy { }
export interface Clone { func Clone(self, in alloc): Self }
@lang(.Eq) export interface Eq { func Equals(self, other: Self): bool }
export interface PartialOrdered: Eq { func PartialCompare(self, other: Self): ?Ordering }
@lang(.Ordered) export interface Ordered: Eq {
    func Compare(self, other: Self): Ordering
    func Less(self, other: Self): bool { return self.Compare(other) == .Less }
}
export interface Hasher { func Write(change self, bytes: []u8)
    func Finish(self): u64 }
export interface Hash { func Hash(self, change h: Hasher) }
@lang(.Additive) export interface Additive {
    static func Add(a: Self, b: Self): Self
    static func Sub(a: Self, b: Self): Self
    static func Neg(a: Self): Self
}
@lang(.Multiplicative) export interface Multiplicative {
    static func Mul(a: Self, b: Self): Self
    static func Div(a: Self, b: Self): Self
    static func Rem(a: Self, b: Self): Self
}
export interface Number: Additive + Multiplicative + Ordered {
    static func Zero(): Self
    static func One(): Self
}
@lang(.Index) export interface Index {
    type Item
    func At(self, i: int): view Item                          // panics when out of range
    func AtMut(change self, i: int): change Item
    func Slice(self, r: Range[int]): []Item
}
@lang(.Iterator) export interface Iterator {
    type Item
    type Error = Never
    func Next(change self): ?Item fails Error like(self)
}
@lang(.Cursor) export interface Cursor {
    type Item
    type Error = Never
    func Next(change self): ?Item fails Error from(self)    // items borrow the cursor (H10c)
}
@lang(.ListLiteral) export interface ListLiteral {
    type Item
    static func FromArray[const N: int](take items: [N]Item, in alloc): Self
}
export interface Display { func Format(self, change f: Formatter) }
export interface Debug { func FormatDebug(self, change f: Formatter) }
export view struct Formatter {                                // a sink adaptor; never fails
    export func Write(change self, s: str)
    export func WriteRune(change self, r: rune)
    export func Width(self): ?int
    export func Precision(self): ?int
    export func HasFailed(self): bool                         // the sink recorded an error; writes became no-ops
}
export interface Error: Display {
    func IsCancelled(self): bool { return false }
    func ExitCode(self): int { return 1 }
}
@lang(.Panic) export func Panic(kind: PanicKind, site: SourceSite, msg: str): Never
export enum PanicKind { Explicit
    Assert
    Bounds
    Overflow
    UnwrapNone
    Unreachable
    OutOfMemory }
export struct SourceSite { export file: str
    export line: int
    export col: int }

export interface Integer: Number + Hash + Copy { }            // conformed by every integer scalar
export interface Unsigned: Integer { }
export interface Float: Number + Copy { }
export interface AtomicScalar: Copy { }                       // integers up to 64 bits, bool, *T

extend int {                                                  // and every other integer type
    export func CheckedAdd(self, other: int): ?int            // over ArithOverflow
    export func WrappingAdd(self, other: int): int
    export func Truncate[U: Integer](self): U
    export func Abs(self): int
    export func Pow(self, exp: int): int
    export func LeadingZeros(self): int
    export func Parse(text: str): int fails ParseIntError     // radix 10
    export func ParseRadix(text: str, radix: int): int fails ParseIntError
}
extend f64 { export func Sqrt(self): f64
    export func ToBits(self): u64
    export func FromBits(bits: u64): f64
    export func IsNan(self): bool
    export func TotalCompare(self, other: f64): Ordering }

extend[T] []T {                                               // builtin slices
    export func Len(self): int
    export func IsEmpty(self): bool
    export func Get(self, i: int): ?view T
    export func Items(self): SliceItems[T]
    export func Chunks(self, n: int): SliceChunks[T]
    export func SplitAt(self, i: int): ([]T, []T)
    export func First(self, n: int): []T                       // min(n, Len) items
    export func Ptr(self): *T                                 // safe to obtain; dereference needs unsafe
}
extend[T] change []T {
    export func GetMut(change self, i: int): ?change T
    export func GetDisjointMut[const K: int](change self, indices: [K]int): ?[K]change T
    export func Swap(change self, i: int, j: int)
    export func Fill(change self, v: T) requires T: Copy
}
extend str {
    export func Len(self): int                                // bytes
    export func Bytes(self): []u8
    export func Runes(self): Runes
    export func HasPrefix(self, p: str): bool
    export func HasSuffix(self, s: str): bool
    export func Find(self, needle: str): ?int
    export func Split(self, sep: str): Split
    export func Trim(self): str
    export func FromBytes(bytes: []u8): str fails Utf8Error from(bytes)
}
export func Swap[T](change a: T, change b: T)
export func Replace[T](change dst: T, take v: T): T
export func TakeOut[T](change dst: ?T): ?T                    // rule 9 of 03 §3.6

// std/core/iter: adapters (Map, Filter, Take, Skip, Zip, Chain, Enumerate) as methods of Iterator,
//   ToList(take self, in alloc), Sum, Count, and export func FromFn[S, T](take state: S, next: change (S) => ?T): FromFnIter[S, T]  (D-Q14)
// std/core/unchecked: unsafe unchecked arithmetic for audited hot loops (D-Q9)
// extend[T: Integer] Range[T]: Iterator                          // Range is a builtin type (§3.2)

// std/core/simd
export struct Vec[T: Copy, const N: int] {                    // conforms to Additive, Multiplicative, Eq
    export func Splat(v: T): Self
    export func Load(src: []T): Self                           // panics if src.Len() < N
    export func Store(self, change dst: []T)
    export func MulAdd(self, a: Self, b: Self): Self
    export func ReduceSum(self): T
    export func Select(mask: Mask[T, N], a: Self, b: Self): Self
    export func And(self, other: Self): Self                   // bitwise forms are methods (no operator lang item)
}
```

**`std/mem`**

```zaken
@lang(.Allocator) export interface Allocator {
    func Allocate(self, size: int, align: int): ?*u8           // none: exhausted
    func Release(self, p: *u8, size: int, align: int)
    func Resize(self, p: *u8, oldSize: int, newSize: int, align: int): ?*u8
    func Retain(self): AllocHandle                             // the counted handle a container stores
}
export struct AllocHandle { … }                               // atomic count; Drop releases the count
export enum AllocError { Exhausted(requested: int) }
export const Heap: HeapAllocator                              // static, uncounted; Main receives it
export struct Arena {                                          // state in the first page, owned by the count
    export func WithCapacity(bytes: int, in alloc): Arena      // the constructor; `New` allocates (04 §4.6), no overloading
    export func New[T: Owned + NoDrop](self, take v: T): view T                 // H23; NoDrop per D-54
    export func TryNew[T: Owned + NoDrop](self, take v: T): view T fails AllocError
    export func Reset(change self)                             // aborts while counted handles exist
    export func Len(self): int                                 // bytes in use
}
extend Arena: Allocator
export struct ScratchArena[const N: int] { … }                 // on the caller's stack; aborts at scope exit if counted
export func Scratch[const N: int](): ScratchArena[N]
export struct Handle[T] { … }                                  // Copy; 32-bit index, 32-bit generation
export struct Pool[T: Owned] {
    export func New(in alloc): Pool[T]
    export func Insert(change self, take v: T): Handle[T]
    export func Get(self, h: Handle[T]): ?view T
    export func GetMut(change self, h: Handle[T]): ?change T
    export func Remove(change self, h: Handle[T]): ?T
    export func Has(self, h: Handle[T]): bool
    export func Len(self): int
    export func Items(self): PoolItems[T]
}
@lang(.Interior) export struct Interior[T] { … }              // the UnsafeCell analog (D-60); Cell, RefCell, Mutex and scope state wrap it
export struct StaticCell[T: Owned] {                           // once-initialized; hands out one change T (D-37)
    export func New(): StaticCell[T]
    export func Init(self, take v: T): ?change T                // none if already initialized
}
@lang(.Box) export struct Box[T] {
    export func New(take v: T, in alloc): Box[T]
    export func Value(self): view T
    export func ValueMut(change self): change T
    export func Unbox(take self): T
}
@local export struct Shared[T: Owned] {                        // non-atomic counts (04 §4.8)
    export func New(take v: T, in alloc): Shared[T]
    export func Clone(self): Shared[T]
    export func Value(self): view T
    export func Downgrade(self): Weak[T]
    export func Count(self): int
}
@local export struct Weak[T: Owned] { export func Upgrade(self): ?Shared[T] }
export struct Atomic[T: Owned + Shareable] {                   // atomically counted shared ownership (04 §4.8)
    export func New(take v: T, in alloc): Atomic[T]
    export func Clone(self): Atomic[T]
    export func Value(self): view T
}
export struct AtomicValue[T: AtomicScalar] {                   // an atomic scalar cell
    export func New(v: T): AtomicValue[T]
    export func Load(self, order: MemOrder): T
    export func Store(self, v: T, order: MemOrder)
    export func Add(self, v: T, order: MemOrder): T
    export func CompareSwap(self, expected: T, desired: T, order: MemOrder): (T, bool)
}
@local export struct Cell[T] {                                 // T may be a view kind (N5)
    export func New(take v: T): Cell[T]
    export func Get(self): T requires T: Copy
    export func Set(self, v: T) requires T: Copy
    export func Replace(self, take v: T): T
}
@local export struct RefCell[T] {
    export func New(take v: T): RefCell[T]
    export func Borrow(self): RefView[T]                       // panics on conflict
    export func BorrowChange(self): RefChange[T]
    export func TryBorrow(self): ?RefView[T]
}
export func Copy(dst: *u8, src: *u8, n: int)                  // unsafe to call; wraps MemCopy
export func Fill(dst: *u8, value: u8, n: int)
```

**`std/collections`**

```zaken
export struct List[T] {
    export func New(in alloc): List[T]
    export func WithCapacity(n: int, in alloc): List[T]
    export func From(items: []T, in alloc): List[T] requires T: Copy
    export func Len(self): int
    export func IsEmpty(self): bool
    export func Capacity(self): int
    export func Push(change self, take v: T)
    export func TryPush(change self, take v: T) fails mem.AllocError
    export func Pop(change self): ?T
    export func Insert(change self, i: int, take v: T)
    export func Remove(change self, i: int): T
    export func SwapRemove(change self, i: int): T
    export func Get(self, i: int): ?view T
    export func GetMut(change self, i: int): ?change T
    export func Items(self): ListItems[T]
    export func ItemsMut(change self): ListItemsMut[T]
    export func AsSlice(self): []T
    export func AsSliceMut(change self): change []T
    export func First(self, n: int): []T                       // 03 §3.1 uses `top.Take(10)`; see open item O-3
    export func Clear(change self)
    export func Truncate(change self, n: int)
    export func Extend(change self, take other: List[T])
    export func RetainWhere(change self, keep: (view T) => bool)
    export func SortBy[K: Ordered](change self, key: (view T) => K)
    export func ToOwnedList(self, in alloc): List[T] requires T: Clone
}
extend[T: Ordered] List[T] { export func Sort(change self)
    export func SortStable(change self) }
extend[T] List[T]: Index, ListLiteral, Drop

export interface HashKey: Eq + Hash {
    type View: Eq + Hash = Self                                // String's View is str
    func AsView(self): View like(self)
}
export struct Map[K: HashKey + Owned, V] {                      // insertion-ordered; see §7.2
    export func New(in alloc): Map[K, V]
    export func WithCapacity(n: int, in alloc): Map[K, V]
    export func WithHasher[H: BuildHasher](hasher: H, in alloc): Map[K, V]
    export func Len(self): int
    export func IsEmpty(self): bool
    export func Get(self, key: K.View): ?view V
    export func GetMut(change self, key: K.View): ?change V
    export func Has(self, key: K.View): bool
    export func Insert(change self, take key: K, take v: V): ?V     // returns the replaced value
    export func Update(change self, take key: K, take initial: V, f: (V) => V)
    export func Remove(change self, key: K.View): ?V               // keeps the order of the rest
    export func Items(self): MapItems[K, V]                        // entries with `key` and `value` fields
    export func Keys(self): MapKeys[K, V]
    export func Values(self): MapValues[K, V]
    export func Clear(change self)
}
export struct Set[T: HashKey + Owned] {
    export func New(in alloc): Set[T]
    export func Insert(change self, take v: T): bool
    export func Has(self, v: T.View): bool
    export func Remove(change self, v: T.View): bool
    export func Len(self): int
    export func Items(self): SetItems[T]
}
export struct Deque[T] {
    export func New(in alloc): Deque[T]
    export func PushBack(change self, take v: T)
    export func PushFront(change self, take v: T)
    export func PopBack(change self): ?T
    export func PopFront(change self): ?T
    export func Get(self, i: int): ?view T
    export func Len(self): int
    export func Items(self): DequeItems[T]
}
// collections/sort: export func Sort[T: Ordered](change xs: []T)          // pdqsort
//                   export func SortStable[T: Ordered](change xs: []T, in alloc)   // merge sort with a buffer
//                   export func BinarySearch[T: Ordered](xs: []T, x: T): ?int
```

**`std/text`**

```zaken
export struct String {
    export func New(in alloc): String
    export func WithCapacity(bytes: int, in alloc): String
    export func From[D: Display](value: D, in alloc): String   // thin shell over one non-generic core
    export func Len(self): int
    export func IsEmpty(self): bool
    export func AsStr(self): str
    export func Append(change self, s: str)
    export func AppendRune(change self, r: rune)
    export func AppendFormat(change self, t: fmt.Text)
    export func Clear(change self)
}
extend String: HashKey, Display, Ordered, Clone
export enum Text { Static(s: static str)                          // D-38: owned text that is either static or allocated
    Owned(s: String) }                                          // (see open item O-7 on the name)
export view enum Cow { Borrowed(s: str)
    Owned(s: String) }
export func Words(s: str): Words                                // view struct iterator of str, from(s)
export func Lines(s: str): Lines
export func Lower(s: str, in alloc): String
export func Upper(s: str, in alloc): String
export func EqualFold(a: str, b: str): bool
// text/utf16: export func Encode(s: str, in alloc): List[u16]; export func Decode(u: []u16, in alloc): String fails Utf8Error
```

**`std/fmt`**

```zaken
export struct Plan { … }                                        // static data emitted by the compiler
@lang(.FormatText) export view struct Text {
    export func FromPlan(plan: view Plan, args: []view any Display): Text
}
extend Text: Display
export func Int(change f: Formatter, v: i64, spec: IntSpec)
export func Float(change f: Formatter, v: f64, spec: FloatSpec)   // Ryu, shortest round-trip by default
export func ParseFloat(text: str): f64 fails ParseFloatError       // Eisel–Lemire with a slow-path fallback
export enum ParseIntError { Empty
    InvalidDigit(at: int)
    Overflow }
export enum ParseFloatError { Empty
    Invalid(at: int) }
```

**`std/io`**

```zaken
export enum IoError {                                             // the one I/O error type (03 §3.1)
    @cancellation Cancelled
    TimedOut
    UnexpectedEnd
    InvalidData
    Os(kind: ErrorKind, code: i32)
}
extend IoError: Error, Display
extend IoError { export func Kind(self): ErrorKind }
export enum ErrorKind { NotFound
    PermissionDenied
    AlreadyExists
    BrokenPipe
    ConnectionRefused
    ConnectionReset
    AddressInUse
    Interrupted
    Other }
export interface Reader {
    func Read(change self, change buf: []u8): int fails IoError     // 0 at the end
}
export interface Writer {
    func Write(change self, bytes: []u8): int fails IoError
    func WriteAll(change self, bytes: []u8) fails IoError { … }    // default (03 §3.10)
}
export struct BufReader[R: Reader] {
    export func New(take inner: R, in alloc): BufReader[R]
    export func Lines(change self): LineCursor[R]                 // Cursor: items borrow the reader (H10c)
}
@must_finish export struct BufWriter[W: Writer] {
    export func New(take inner: W, in alloc): BufWriter[W]
    export func Finish(take self): W fails IoError                 // flush, then give the inner writer back
}
extend[W: Writer] BufWriter[W]: Writer, Drop
export const Out: Stdout
export const Err: Stderr
export const In: Stdin
extend Stdout { export func WriteText(self, text: fmt.Text) fails IoError }
export func Print(text: fmt.Text)                                // panics if stdout fails (D-32)
export func PrintErr(text: fmt.Text)                             // a string literal is typed fmt.Text here (D-39)
```

**`std/fs`**

```zaken
export func ReadText(path: str, in alloc): String fails io.IoError
export func ReadAll(path: str, in alloc): List[u8] fails io.IoError
export func WriteAll(path: str, data: []u8) fails io.IoError
export struct File {
    export func Open(path: str): File fails io.IoError
    export func Create(path: str): File fails io.IoError
    export func Lines(change self, in alloc): FileLines            // Cursor of str, fails io.IoError
    export func Sync(change self) fails io.IoError
    export func Metadata(self): Metadata fails io.IoError
}
extend File: io.Reader, io.Writer, Drop
export func ReadDir(path: str, in alloc): DirEntries fails io.IoError   // Iterator, Error = io.IoError
export func CreateDir(path: str) fails io.IoError
export func Remove(path: str) fails io.IoError
export func Rename(from: str, to: str) fails io.IoError
export func TempDir(in alloc): TempDir fails io.IoError         // removed by Drop
// fs/path: Join(a: str, b: str, in alloc): String; Parent(p: str): ?str; FileName(p: str): ?str; Extension(p: str): ?str
```

**`std/os`**

```zaken
export func Env(name: str, in alloc): ?String
export func Exit(code: int): Never                              // runs no drops, like panic
export struct Command {
    export func New(program: str, in alloc): Command
    export func Arg(change self, a: str)
    export func Spawn(change self): Child fails io.IoError
    export func Output(change self, in alloc): Output fails io.IoError
}
@must_finish export struct Child {
    export func Finish(take self): ExitStatus fails io.IoError    // waits (04 §4.2's example class)
}
extend Child: Drop                                               // abandonment kills and reaps
// os/windows, os/linux, os/macos: raw handles and platform-only calls
```

**`std/test`**

```zaken
export func Main(args: []str, in alloc): int                     // called by the driver-generated testmain; runs the table
// Each `test` block's thunk calls task.Start(.Test, name, body) (lang item L20), which records the outcome.
// test/expect: Eq[T: Eq + Debug](a: T, b: T); True(cond: bool); Fails[E](f: () => void fails E)
//   A failed expectation records a failure in the running test and returns; it never panics.
// test/prop:   Check[A: Arbitrary](f: (A) => void); seed printed on failure, rerun with --seed
// test/bench:  struct Bench { export func Run(change self, f: () => void) }
// test/snapshot: Matches(name: str, actual: str)                  // testdata/, --update
// test/leak:   the leak-checking allocator every test receives as `in alloc`
```

### 4.4 Layer-2 and layer-3 modules

| Layer | Module | Content | Milestone |
| --- | --- | --- | --- |
| 2 | `std/task` (public) | `Scope` handles, `Task`, `Check`, `Shield`, `Within`, `WithinOrFail`, `Blocking`, `PinToThread`, `Local`; `Mutex`, `RwLock`, `Channel` (bounded), `Select`, `WaitGroup`; the runtime itself ([10-runtime](10-runtime.md)) | runtime core and `Mutex` M4; the rest M5 |
| 2 | `std/time` | `Instant`, `Duration`, monotonic and wall clocks, `Sleep`, calendar dates (UTC) | M5 |
| 2 | `std/net` | `IpAddr`, `SocketAddr`, `TcpListener`, `TcpStream`, `UdpSocket`, DNS resolution (system resolver through the blocking pool) | M5 |
| 2 | `std/log` | structured records, levels, sinks, spans, counters | M5 |
| 2 | `std/cli` | `@derive(cli.Args)` argument parsing, help text | M5 |
| 2 | `std/encoding/json` | `json.Serialize`/`json.Deserialize` derivers, a streaming reader and writer, `json.Value` | M5 |
| 2 | `std/hash` | foldhash, SipHash-1-3, CRC32 (needed by `Map` and `compress`) | foldhash M4 (inside `collections`), module M5 |
| 2 | `std/meta`, `std/build` | reflection types' methods, `quote` helpers, derive helpers, the build graph, `CImport` front | M5 (INT owns semantics) |
| 3 | `std/net/tls` | TLS 1.3 client and server (no TLS 1.2 in 1.0), certificate verification against the platform store | M6 |
| 3 | `std/net/http` | HTTP/1.1 and HTTP/2 client and server, `url` | M6 |
| 3 | `std/crypto` | SHA-2, SHA-3, BLAKE3, HMAC, HKDF, AES-GCM, ChaCha20-Poly1305, X25519, Ed25519, secure random, constant-time helpers | M6 |
| 3 | `std/compress` | deflate and gzip, zstd (decode and encode) | M6 |
| 3 | `std/regex` | linear-time engine; patterns compiled at compile time or run time (08 §8.6 case 8) | M6 |
| 3 | `std/math` | integer and float math, big integers, rationals, statistics, linear algebra over `simd` | M6 |
| 3 | `std/time/zones` | embedded tzdb, zoned date-times | M6 |
| 3 | `std/encoding` (rest) | csv, toml, base64, hex, varint | M6 |
| 3 | `std/collections` (rest) | `OrderedMap` (B-tree), `PriorityQueue`, `BitSet`, `SecondaryMap` | M6 |
| 3 | `std/text` (rest) | Unicode case mapping, normalization, segmentation | M6 |
| 3 | `std/fs` (rest) | recursive walking, watching, file locking | M6 |
| 3 | `std/ffi` | C types, `CStr`, callbacks, `task.Enter` for foreign threads | core at M4 (needed by the runtime), public module M6 |

### 4.5 Collection internals (data layout)

| Type | Layout | Notes |
| --- | --- | --- |
| `List[T]` | `{ptr: *T, len: int, cap: int, alloc: AllocHandle}`; 32 bytes | Growth by one non-generic `GrowRaw(change raw, elemSize, elemAlign, minCap)` (INV-STD-6) |
| `Map[K, V]` | `entries: List[Entry[K, V]]` (dense, insertion order, tombstones); `index: RawTable[u32]` (SwissTable control bytes plus `u32` entry indices); `seed: u64`; `live: int` | Probing, control-byte groups and resizing are non-generic over `u32` indices; only hashing and key comparison are generic |
| `Pool[T]` | `slots: List[Slot[T]]` with `{gen: u32, value: ?T}`; free list threaded through vacant slots | `Handle` is `(index: u32, gen: u32)` |
| `String` | as `List[u8]` with the UTF-8 invariant | |
| `Deque[T]` | ring buffer, power-of-two capacity | |
| `Arena` | chunked pages; header (count, chunk list, bump pointer) in the first page | |

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-STD-1 | One owner per public name; no re-exports | `zaken lint` duplicate-concept rule over Std's `.zki` |
| INV-STD-2 | The intrinsic set equals the 25 rows of §3.3 and the lang-item set the 20 rows of §3.4; counts ≤ 25 and ≤ 20 | Repository check: `@intrinsic` and `@lang` attributes in `std/` versus `std/BUDGET.toml` versus `catalog.toml` (INV-X-9, INV-X-10) |
| INV-STD-3 | The compiler names Std items only through `LangItem` and `Intrinsic`; never by spelling | Architecture test: no string literal naming a Std path in `zaken_sema`, `zaken_mir`, `zaken_codegen` (INV-X-10) |
| INV-STD-4 | `std/core` and `std/fmt` never allocate and never call `extern` functions | Compiler check on these modules: no `in` parameter, no `extern` import; a test builds them for `--runtime none` |
| INV-STD-5 | The module graph is the DAG of §4.1 | Architecture test over Std's import graph |
| INV-STD-6 | Generic code is a thin shell: each exported generic function of a container either has ≤ 15 lines or delegates its loop to a non-generic core | Lint rule `std-thin-generic`; the Std instance-size report (bytes of code per instance) in the benchmark run |
| INV-STD-7 | Every exported item has a documentation example compiled and run as a test | `zaken test --doc std` fails on a missing or failing example |
| INV-STD-8 | The naming grammar holds with zero violations | `zaken lint --naming std` |
| INV-STD-9 | Every blocking operation's error type has an `@cancellation` case; the operation checks cancellation on entry and when woken | The cancellation lattice family ([13-testing](13-testing.md) TEST-L5) |
| INV-STD-10 | Allocation is explicit: an allocating function has `in alloc`, or allocates through a counted handle stored by a container created with one; `mem.Heap` is named only in `task.Start` and `test` | Lint over Std sources; the leak-checking allocator in tests |
| INV-STD-11 | The exported interface of every module is identical on every supported target; behavioural differences are written in the item's documentation | The compiler's per-target interface check (09 §9.5); a doc lint for `platform:` notes on items with target files |
| INV-STD-12 | Std at milestone *k* uses only language features frozen at *k*−1 or earlier (§7.6) | The compiler's feature ceiling: Std is compiled with `--feature-ceiling M<k-1>` |
| INV-STD-13 | An exported Std item is frozen at the milestone that publishes it; later changes are additive unless an amendment lists the break | `zaken api diff` against the previous milestone's Std `.zki` at every milestone exit |
| INV-STD-14 | Every `unsafe` block in Std carries a non-filler reason, and its module is Tier 3 | Formatter reason check; review routing reads the module's `unsafe` count |
| INV-STD-15 | `Map` and `Set` iterate in insertion order, independent of the hash seed; compile-time evaluation uses a fixed seed | Lattice test: same program, two seeds, identical output; interpreter determinism test (INV-X-1) |
| INV-STD-16 | No friction-log entry is older than two milestones without its resolving item merged | Milestone exit check over `flagship/*/FRICTION.md` ([14-process](14-process.md) §7.8) |
| INV-STD-17 | Each hot path of §6.2 is within 10% of its baseline, or has a written exception in this document | Std benchmark run at M6 exit and later |

## 6. Requirements

### 6.1 Functional

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-STD-1 | Layer 1 suffices to port bsum and wordfreq with no third-party package | Flagship 1 output equals Buk's bsum goldens (16 Phase 3 exit) |
| REQ-STD-2 | Layer 2 suffices for a TCP service with 10K concurrent connections | Flagship 2 gate (16 Phase 4 exit) |
| REQ-STD-3 | Layer 3 suffices for a tool people use: HTTP client and server, TLS 1.3, JSON, compression, regex | Flagship 3 gate (16 Phase 5 exit) |
| REQ-STD-4 | Windows, Linux and macOS behave the same for every layer-1 item | The Std test suite passes on the three host targets |
| REQ-STD-5 | Std precompiles into the toolchain cache; a program never re-checks Std | T14 ≤ 20 ms Std import overhead (12 §12.5), gated at M4; E0 on a program importing every layer-1 module re-checks 0 Std bodies |
| REQ-STD-6 | The Std index fits in ≤ 15K tokens (AF-L1) | Token count in the repository check |
| REQ-STD-7 | `zaken outline` of each Std module is ≤ 1/10 of its source tokens (AF-T7) | Measured on Std at M6 |

### 6.2 Performance baselines (hot paths)

Each row names its algorithm and its baseline. The baseline runs on the same
machine, built with its own release settings. The 10% rule is gated at M6;
rows are measured and reported from the milestone where the module lands.

| ID | Hot path | Algorithm | Baseline | Scenario |
| --- | --- | --- | --- | --- |
| REQ-STD-20 | `List.Push` of `int`, 10⁷ items | geometric growth ×2, non-generic core | Rust `Vec::push` | throughput |
| REQ-STD-21 | `Map` insert and lookup, 10⁶ `int` keys and 10⁶ short `String` keys | insertion-ordered entries plus a SwissTable index of `u32`; foldhash | Rust `indexmap` 2.x with foldhash; Rust `hashbrown` reported for reference | mixed 50/50 |
| REQ-STD-22 | `Map.Remove` then iterate | tombstones, order-preserving compaction | Rust `indexmap::shift_remove` and `swap_remove` reported | 10⁶ keys, 30% removed |
| REQ-STD-23 | Unstable sort, 10⁷ `u64`, random and pre-sorted | pdqsort | Rust `slice::sort_unstable` | |
| REQ-STD-24 | Stable sort, 10⁷ `(u32, u32)` | merge sort with a buffer | Rust `slice::sort` | |
| REQ-STD-25 | UTF-8 validation, 100 MB | SIMD validation over I14 | Rust `std::str::from_utf8` | |
| REQ-STD-26 | `text.Words` plus `Map.Update` over 100 MB (wordfreq) | byte classes over `simd` | the Rust wordfreq port with `split_whitespace` and `indexmap` | flagship 1 |
| REQ-STD-27 | Integer formatting | two-digit table | Rust `itoa` | |
| REQ-STD-28 | Float formatting, shortest round trip | Ryu | Rust `ryu` | |
| REQ-STD-29 | Float parsing | Eisel–Lemire with a slow path | Rust `str::parse::<f64>` | |
| REQ-STD-30 | Buffered file read and line splitting, 1 GB | 64 KiB buffer, SIMD newline search | Rust `BufReader::lines` | bsum |
| REQ-STD-31 | Buffered write of 10⁷ formatted lines | `BufWriter` 64 KiB | Rust `BufWriter` plus `write!` | |
| REQ-STD-32 | foldhash of 8-byte and 64-byte keys | foldhash, with the 64×64→128 multiply in 32-bit halves (O-6) | Rust `foldhash` crate | |
| REQ-STD-33 | Uncontended `Mutex` lock and unlock | futex-style word, task-aware parking | Rust `parking_lot::Mutex` | M5 |
| REQ-STD-34 | Bounded channel, 1 producer and 1 consumer, 10⁷ messages | ring buffer with parked waiters | Rust `crossbeam-channel` (threads) and Go channels (goroutines) | M5 |
| REQ-STD-35 | Spawn and join of an empty task | [10-runtime](10-runtime.md) REQ-RT-6 | Go `go` plus `WaitGroup` | M4 |
| REQ-STD-36 | TCP echo, 10K connections | per-worker poller | Go `net` | M5 |
| REQ-STD-37 | SHA-256 and BLAKE3, 1 GB | SHA-NI / ARMv8 SHA when `CpuHas`; BLAKE3 SIMD | Rust `sha2` (asm feature) and `blake3` crates | M6 |
| REQ-STD-38 | Deflate and zstd decompression | inflate with table decoding; zstd reference algorithm | zlib-ng; libzstd | M6 |
| REQ-STD-39 | Regex search, linear time | lazy DFA over an NFA (RE2 design) | Rust `regex` | M6 |
| REQ-STD-40 | JSON parse and serialize, 100 MB | derive-generated visitors; SIMD scanning of strings | Rust `serde_json` | M5 (reported), M6 (gated) |
| REQ-STD-41 | HTTP/1.1 static file serving | per-connection task, `sendfile`/`TransmitFile` | Go `net/http` | M6 |

A miss is answered by a fix or by a written exception in this table, with the
reason and the measured gap. It is never carried silently (12 §12.5).

## 7. Algorithms

### 7.1 List growth

`Push` checks `len < cap` inline. Growth calls one non-generic routine over raw
bytes: new capacity `max(2·cap, minCap, 4)`, `Resize` on the stored allocator,
`MemCopy` when the allocator cannot resize in place. Element moves use
`RawMove(.Read)`/`RawMove(.Write)`; element drops (a `RawMove(.Read)` followed by
the ordinary drop) run only when `TypeQuery(.NeedsDrop)` is 1, a constant per instance. Complexity: amortized O(1). Rejected: growth
factor 1.5 (more copies in the common short-list case; the measured case for it
is allocator reuse, which a per-container allocator does not need).

### 7.2 Map: insertion order with a SwissTable index

- **Entries** are a dense `List` of `(hash: u32, key, value)` in insertion
  order. Removal writes a tombstone; iteration skips tombstones.
- **The index** is a SwissTable of `u32` entry positions: 16-byte control
  groups with 7-bit hash tags, matched with I14/I2 (SSE2 or NEON), quadratic
  probing over groups, load factor 7/8.
- **Removal** marks the index slot deleted and the entry a tombstone, O(1).
  When tombstones exceed half of the entries, one compaction pass removes them
  in order and rebuilds the index. The remaining order is preserved: this is a
  behavioural contract, tested.
- **Hashing.** foldhash with a per-`Map` seed taken from a per-process random
  value at first use (§7.3). `WithHasher(SipHash13…)` remains for callers that
  want a keyed, DoS-resistant hash.
- **Complexity.** Expected O(1) insert, lookup and removal; iteration O(live +
  tombstones) ≤ O(2·live). Memory: entries plus 5 bytes per index slot.
- **Rejected:** a plain SwissTable (unordered iteration makes outputs depend on
  the seed, which INV-X-1 and 08 §8.2 forbid for compile time and which makes
  tests flaky); a B-tree as the default (ordered by key, not by insertion, and
  2–3× slower lookups); CPython's split-table variant (complexity without a
  measured gain here).

### 7.3 The hash seed

At run time, the process seed comes from the OS random source on first use and
is mixed with a per-`Map` counter. Because iteration follows insertion order,
no output depends on the seed; only timing does. In the interpreter (compile
time) the seed is a fixed constant, so evaluation stays deterministic. This is
decision D-Q16 of [../17-open-questions.md](../17-open-questions.md).

### 7.4 Formatting

`$"…"` lowers (TYP, MIR) to `fmt.Text.FromPlan(&PLAN_k, [a0, a1, …])`, where
`PLAN_k` is static data (literal pieces, hole specs) and the arguments are
`view any Display` values in a caller-frame array. Writing a `Text` walks the
plan and calls each `Format`. The `Formatter` sink never fails: a sink error is
recorded, later writes become no-ops, and the caller that owns the sink
(`io.Out.WriteText`) turns it into `IoError` afterwards. This keeps `Display`
free of an error set. Number formatting: a two-digit table for integers, Ryu
for floats. Parsing: Eisel–Lemire with the big-decimal fallback.

### 7.5 Allocators and handles

- `mem.Heap` allocates through I13 `HeapOp`, which lowers to the platform
  allocator (`malloc`/`HeapAlloc`) in native code and to the emulated heap in
  the interpreter, so a `const` `List` runs the same Std code. A
  Zaken size-class allocator replaces it only if REQ-STD-20/21 miss because of
  it, measured at M6.
- `Arena`: a bump pointer in chunk pages; the header in the first page holds
  the atomic count of `AllocHandle`s (04 §4.6). `Reset` with a non-zero count
  aborts with a message naming the arena's creation site.
- `Pool`: generational slots; a stale handle returns `none`.
- `RefCell`: one `int` borrow flag (−1 exclusive, n shared).

### 7.6 Co-evolution rules (00 §11 made concrete)

1. **Frozen means delivered and gated.** A language feature is *frozen at
   milestone k* when, at k's exit, its rule rows are in the grammar table
   ([02-syntax](02-syntax.md)) and the semantics table
   ([06-borrowck](06-borrowck.md), [07-analyses](07-analyses.md)), its front-end
   checks are merged, and its corpus family is green. A backend may implement a
   frozen feature later: `extern` and `unsafe` rules frozen at M3 are compiled
   natively at M4.
2. **Std at milestone k uses only features frozen at k−1.** The compiler
   enforces it: each feature row in the compiler's feature table carries its
   freeze milestone, and Std is compiled with `--feature-ceiling M<k-1>`
   (INV-STD-12). The Std *seed* written at M2–M3 (the lang items and the parts
   of `core` that front-end tests need) uses only the Zaken-0 core frozen at M1
   and becomes the M4 `core` after review; it is never rewritten.
   **The one recorded exception is basic derive (decision D-57).** The minimal
   reflection and `quote` subset arrives at M4 together with the four basic
   derivers (`Eq`, `Hash`, `Copy`, `Debug`), which are Std code. Layer-1 modules
   may use `@derive` within M4, but only after the INT deliverable for that
   subset and the derivers' corpus family are green; the feature table marks
   the subset `frozen-at: M4 (D-57)`, and no other same-milestone use is
   allowed.
3. **A language change migrates Std in the same change.** A change that alters
   a frozen rule and breaks existing Std or flagship code fixes that code in the
   same change, or it is rejected. Where the change is mechanical, it ships a
   `zaken fix` migration that is used for the Std migration itself.
4. **Flagship friction logs.** Each flagship program keeps `FRICTION.md`
   ([14-process](14-process.md) §7.8). Every entry names the Std or language
   item that resolves it. An entry open for more than two milestones fails the
   milestone exit (INV-STD-16).
5. **API freezing per milestone.** An exported Std item becomes frozen at the
   exit of the milestone that publishes it (INV-STD-13). Before export it passes
   the naming and design review (§11, items 1–4). After freezing, changes are
   additive, or they go through an amendment listing each break, a `zaken fix`
   migration and, after 1.0, the edition policy.
6. **Intrinsic and lang-item additions need a design amendment** to this
   document with an irreducibility argument (§3.2), Tier 3 review, CG and RES
   sign-off, and an updated `std/BUDGET.toml`. At budget, an addition must
   retire an entry.
7. **No throwaway Std.** No module is written to be replaced. A stand-in for an
   unimplemented feature is forbidden; the module waits for the feature (the
   Buk SB8 rule, tightened).
8. **Containers, strings, the scheduler and I/O are library code from the
   first commit.** A compiler change that would special-case a Std type is
   rejected by INV-STD-3.

### 7.7 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| Containers as compiler builtins (Buk) | 72 Buk MIR operators and 136 `GetDisjointMut` references (research/02 §5) |
| An `Error` lang item with compiler-generated failure printing | `RuntimeStart` takes the error generically; `Error` is reached through its bound |
| Separate lang items for the `Main` glue and for test entries | One `RuntimeStart` with an entry-kind selector serves both |
| An `ErrorTrace` lang-item call per `fail` and `try` | A store through the `ThreadSlot` trace-ring word is cheaper than a call and needs no lang item |
| A `Deref` lang item for `Box`/`Shared` | Adds an implicit operation on every access; `Value()`/`ValueMut()` keep it visible |
| Bitwise operator interfaces | One more lang item for SIMD and bit sets; methods suffice |
| A separate `Display` lang item | Reached through `FromPlan`'s parameter type |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-STD-1 | wrong code | An `unsafe` container bug (double drop, uninitialized read) | The dynamic oracle runs Std's tests under the interpreter's provenance heap ([13-testing](13-testing.md) TEST-O1); differential testing | Fix plus a regression in the same change; a second defect of the class in one module triggers a redesign (00 §10) |
| FAIL-STD-2 | wrong code | `Map` order changes after `Remove` or compaction | Order-contract property tests | Fix; the contract is never relaxed |
| FAIL-STD-3 | wrong code | A blocking operation misses its cancellation check, so a cancelled task hangs | Cancellation lattice TEST-L5 | Fix the operation; add its row to the lattice |
| FAIL-STD-4 | internal error | A lang item missing or ill-typed in a Std build makes the compiler panic | Lang-item validation at S3 emits a diagnostic, never a panic (INV-X-7) | Diagnostic names the item and the expected signature |
| FAIL-STD-5 | false rejection | Std code needs a feature above the ceiling | `--feature-ceiling` error | Wait for the freeze, or move the module to the next milestone; never a stand-in |
| FAIL-STD-6 | performance cliff | Monomorphization blow-up from a fat generic | Instance-size report; INV-STD-6 lint | Split into a non-generic core |
| FAIL-STD-7 | performance cliff | Hash flooding against `Map` | Seeded hashing makes precomputed collisions infeasible; SipHash option documented | — |
| FAIL-STD-8 | performance cliff | A hot path misses its baseline | §6.2 benchmark run | Fix or written exception; never carried |
| FAIL-STD-9 | wrong code | Platform divergence (path separators, line endings, error kinds) | The suite on three hosts | Normalize in Std, or document per item |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-STD-M0-1 | M0 | `std/BUDGET.toml` with the 25 intrinsics and 20 lang items of §3, and its repository check | The check fails when a test fixture adds a 26th intrinsic or a 21st lang item |
| DEL-STD-M0-2 | M0 | The naming-grammar lint rules as data (spellings, prefixes) | Lint unit tests over good and bad names |
| DEL-STD-M1-1 | M1 | The lang items L1–L6, L17–L19 expressed in the Zaken-0 toy IR used by the borrow and runtime prototypes | Prototypes run H1–H23 with these declarations; no extra compiler-known type was needed |
| DEL-STD-M2-1 | M2 | Std seed: `core` (L1–L13 and L17, slices, `str` basics, integer methods) checked by the front end and run by the interpreter | Corpus family `std/core` green under `run --interp` |
| DEL-STD-M2-2 | M2 | Lang-item resolution through Std's `.zki` (with RES) | A corpus case renaming a lang item's spelling still compiles; removing `@lang` gives a diagnostic |
| DEL-STD-M3-1 | M3 | `mem` (Heap via an interpreter shim, `Arena`, `Pool`, `Box`, `Shared`, `Cell`, `RefCell`) and `collections` `List`/`Map` running on the interpreter's provenance heap | The dynamic oracle reports no violation on the Std tests; lattice cells using `List[str]` and `Arena` (H15, H17, H23) pass |
| DEL-STD-M4-1 | M4 | Layer 1 complete: `core mem collections text fmt io fs os test` | INV-STD-1..14 green; every exported item has a run example |
| DEL-STD-M4-2 | M4 | Std precompiled and shipped in the toolchain cache | T14 ≤ 20 ms; REQ-STD-5 |
| DEL-STD-M4-3 | M4 | Flagship 1: bsum and wordfreq ported, with `FRICTION.md` | Output identical to Buk's bsum goldens; REQ-STD-26 and REQ-STD-30 measured and reported |
| DEL-STD-M4-4 | M4 | The public `std/task` surface needed by layer 1 (`scope` support, `Mutex`, `Blocking`, `Check`, `Shield`) over the runtime of DEL-RT-M4-* | Concurrency corpus family green natively |
| DEL-STD-M4-5 | M4 | The derivers for `Eq`, `Hash`, `Copy` and `Debug` in Std, over INT's M4 reflection and `quote` subset (D-57) | `derive/` corpus family green; layer-1 types use `@derive` only after it is |
| DEL-STD-M5-1 | M5 | Layer 2: `task` (channels, `Select`, `RwLock`, `WaitGroup`, `Within`), `time` (Instant, Duration, clocks, dates), `net` (TCP, UDP, DNS, IP), `log`, `cli`, `encoding/json` | Flagship 2 serves 10K concurrent connections; JSON round trip through derive |
| DEL-STD-M5-2 | M5 | The `json.Serialize`/`json.Deserialize` and `cli.Args` derivers over the full reflection of M5 | JSON round trip through derive; `cli` corpus family |
| DEL-STD-M5-3 | M5 | Flagship 2 friction log; every M4 entry resolved or carried at most once | INV-STD-16 |
| DEL-STD-M6-1 | M6 | Layer 3: `net/tls` (TLS 1.3), `net/http` (HTTP/1.1, HTTP/2), `crypto`, `compress` (deflate, gzip, zstd), `regex`, `math`, `time/zones` (embedded tzdb), `hash`, `encoding` (csv, toml, base64, hex) | Flagship 3 runs; REQ-STD-37..41 measured |
| DEL-STD-M6-2 | M6 | The 10% baseline gate over §6.2 | INV-STD-17 green or written exceptions |
| DEL-STD-M6-3 | M6 | Std naming and design review of every exported item; `outline` and index token budgets | REQ-STD-6, REQ-STD-7 |
| DEL-STD-M7-1 | M7 | 1.0 freeze of every exported Std item; generated Std documentation | `api diff` against M6 reviewed; AF-D1 |
| DEL-STD-M7-2 | M7 | Extended packages moved to their own repositories, versioned independently | The toolchain contains no extended package |

**Std modules by milestone and flagship:**

| Milestone | Modules | Flagship |
| --- | --- | --- |
| M2–M3 | Std seed: `core`, then `mem` and `collections` on the interpreter | none (interpreter corpus) |
| M4 | Layer 1 plus the runtime core of `task` | Flagship 1: bsum and wordfreq |
| M5 | Layer 2 | Flagship 2: a TCP service (an HTTP/1.1 static server) |
| M6 | Layer 3 | Flagship 3: a tool people use (build tool, static site generator or the Zaken formatter in Zaken) |
| M7 | Freeze; extended packages out of tree | Three flagships in production use |

**Estimated size** (estimates, from Go's and Zig's libraries for similar
coverage, 10 §10.7): layer 1 25–35K lines of Zaken; layer 2 20–30K; layer 3
35–55K; total 80–120K.

## 10. Tests

- **Corpus families:** `std/<module>/` run cases per exported item (beyond doc
  examples); `std/fail/` cases for misuse diagnostics (arena reset while
  borrowed ZK0180, `Map` iteration with mutation H3, H10c).
- **Lattice axes** ([13-testing](13-testing.md) §7.3.1): Std containers are the
  `holder` axis values `list`, `map`, `pool`, `arena`; `Cell`/`RefCell`/`Mutex`
  are the interior-mutability axis; the cancellation family TEST-L5 covers
  every blocking operation.
- **Oracle:** all Std tests run under the interpreter's checking mode
  (TEST-O1) at M3 and every milestone after.
- **Property tests:** `Map` order contract; `Sort` versus a reference sort;
  UTF-8 round trips; `ParseFloat(Format(x)) == x` for all finite `f64` samples.
- **Benchmarks:** §6.2 rows, plus scenarios E0, E2 and E4 on programs importing
  Std (Std edits must re-check only their importers' reading bodies).

## 11. Review checklist

1. Does every new exported name follow the naming grammar and have one owner?
2. Does every allocating function take `in alloc` or use a container's stored
   handle?
3. Does every blocking operation's error type have an `@cancellation` case,
   and is the check on entry and on wake?
4. Is the generic code a thin shell over a non-generic core?
5. Does each `unsafe` block state a reason that a reviewer can check against
   the code, and does the module have Tier 3 review?
6. Does the change use a feature above the ceiling?
7. Does it touch `BUDGET.toml`? Then it is an amendment (§7.6 rule 6).
8. Does it change a frozen export? Then `api diff` output and a migration are
   attached.
9. Do hot-path changes include the baseline run?
10. Are platform differences documented on the item?

## 12. Open items

Decisions D-Q16 (seeded, insertion-ordered `Map`), D-56 (layout in
`zaken_sema::layout`) and D-57 (basic derive at M4) settled the first drafts'
open items on those points. What remains is reconciliation with documents
written in parallel, each with its exact decision:

| ID | Item | Decision needed |
| --- | --- | --- |
| O-1 | **Intrinsic table of [05-mir](05-mir.md) §4.8.4.** It lists 24 identities without `meta_emit` and `build_declare`, which D-58 counts, and without the allocation and raw-move operations that [08-interp-meta](08-interp-meta.md) §7.3 and Std's containers need. §3.3 brings the list to 25 by merging `VolatileLoad`/`VolatileStore`, dropping `MemSet` and `StackProbeInterval`, renaming `ReflectQuery` to `MetaQuery`, adding `RawMove`, `HeapOp`, `MetaEmit` and `BuildDeclare`, and adding three `ThreadSlot` selectors | MIR amends §4.8.4 to the 25 rows of §3.3; CG amends [09-codegen](09-codegen.md) §7.8 to read the probe interval as a target constant |
| O-2 | **Lang items in [04-types-hir](04-types-hir.md) and [05-mir](05-mir.md) §4.8.5.** 04 lists `Range`, `Display`, `List` and `Task`; 05 lists `Task` and `ErrorTrace`; 05's REQ-MIR-10 expects nine items referenced from MIR and codegen. Under §3.2, `Range` is builtin, `Display` and `Task` are signature-reached, `List` is reached through `ListLiteral`, and the error-return trace is a CG store through the `ThreadSlot` trace ring | TYP and MIR amend their tables to §3.4; REQ-MIR-10 counts seven items (`Drop`, `Result`, `Scope`, `CancelMask`, `Panic`, `RuntimeStart`, `Interior`) |
| O-3 | **`top.Take(10)`** in 03 §3.1 conflicts with the naming grammar's `Take` meaning "move out" (`Option.Take`). This design names the method `First(n)` | 03 §3.1 example updated to `top.First(10)` |
| O-4 | **`Atomic[T]` has two meanings in the chapters**: atomically counted shared ownership (04 §4.8) and an atomic scalar (07 §7.6). This design keeps 04's meaning and names the scalar `AtomicValue[T]` | Owner confirms the names |
| O-5 | **`Display` placement.** 10 §10.2 lists `Display` both in `core` and in `fmt`; INV-STD-1 allows one owner. This design puts it in `core` | 10 §10.2 updated |
| O-6 | **`MulWide` is not an intrinsic** (§3.3), so foldhash and Ryu use 32-bit halves | Settled by REQ-STD-21 and REQ-STD-28 at M6: a miss beyond 10% triggers an amendment that frees a slot |
| O-7 | **D-38's `Text`** shares its name with the lang item `fmt.Text`. Both are legal (different modules) but confusing for readers and agents; D-38 also names the view form `Cow[str]`, which this outline spells as the non-generic `text.Cow` | Owner picks a name for D-38's type (suggestion: `text.SharedText`) and confirms the non-generic `Cow` |
