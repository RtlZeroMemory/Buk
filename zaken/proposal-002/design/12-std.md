# Zaken engineering design: the standard library (STD)

Status: design for review. Nothing here is implemented, and no number in this document is a measurement. Every
performance or size figure is labelled **D** (derived), **E** (estimated) or **U** (unanchored). Rule zero of
[00-architecture](00-architecture.md) applies: a Std change names the `STD` IDs it delivers or touches.

This document owns:
- the architecture and layers of Std;
- **the complete intrinsic list** (25 of the budget of 25, with 139 selectors) and **the complete lang-item list**
  (20 of the budget of 20, with 59 members), each with its reason and its counting unit (§3.2–§3.5);
- the layer-1 API outline, as Zaken signatures;
- the layer-2 and layer-3 module lists, the 1.0 scope and its size (§4.4, §9);
- the performance baselines of the hot paths;
- the numeric edge semantics (§7.8);
- the co-evolution rules that make 00 §11 concrete;
- which Std modules land at which milestone, alongside which flagship program.

**Allocation and stack-first memory control** are specified in
[16-memory-control](16-memory-control.md) (MEM): the `mem.Allocator` interface, the `in` slot, handle classes, the
allocator roster, the inline containers, `fmt.To` and the zero-heap audit. This document keeps their place in the
layers and their sizes. The proposal chapter is [../10-stdlib.md](../10-stdlib.md). The runtime half of `std/task` is
specified in [10-runtime](10-runtime.md).

## 1. Purpose and scope

Std gives a command-line tool, a service, a data job or a compiler tool its basics without a third-party package. It
is Zaken source shipped with the toolchain, precompiled into the cache, and written against frozen language features
only. The compiler knows Std only through the two lists in §3.

**Non-goals:**
- No Std type is known to the compiler by its spelling (INV-X-10).
- No catch-all error type, no `DynError` (D-Q8).
- No global mutable state visible to users. Process-wide state (stdout buffer, scheduler) lives behind
  runtime-owned handles.
- No ambient heap: no Std constant or default constructor yields a heap allocator (D-93, MEM INV-MEM-1).
- No `Try…` twin of any API (D-211). An allocation's failure is the allocator's `Failure` type.
- No Std code written against a language feature that is not yet frozen (§7.6).
- The extended packages are outside the toolchain and outside this document: `sqlite`, `postgres`, `gpu`, `image`,
  `audio`, `protobuf`, `grpc`, and the post-1.0 packages of D-218 (`tls`, `http2`, `zstd` encoding, Unicode
  normalization).
- No in-process panic recovery (05 §5.2).
- No generators (`yield`) in 1.0 (D-Q14).

## 2. Owner

| Path | Owner subsystem | Writers |
| --- | --- | --- |
| `std/core`, `std/collections`, `std/text`, `std/fmt`, `std/io`, `std/fs`, `std/os`, `std/test` | STD (this document) | One writer per module per wave ([14-process](14-process.md) §7.3) |
| `std/mem`, the inline containers, `fmt.To` | MEM ([16-memory-control](16-memory-control.md)) for semantics; STD for naming and layout | One writer for `std/mem`, one for the inline containers |
| `std/task`, `std/time` (timer wheel) | RT ([10-runtime](10-runtime.md)) for the scheduler, stacks, poller and timers; STD for the public API surface | One writer for `std/task/rt`, one for the rest |
| `std/meta`, `std/build` | INT ([08-interp-meta](08-interp-meta.md)) for semantics; STD for naming and layout | One writer |
| `std/ffi`, the generated `std/os/*` | FFI ([15-ffi-unsafe](15-ffi-unsafe.md)) for semantics and generation; STD for naming and layers | One writer |
| Layer-2 and layer-3 modules (§4.4) | STD | One writer per module |
| `std/BUDGET.toml` (the machine-readable intrinsic and lang-item lists) | STD; amendments need CG and RES review | One writer, Tier 3 review |
| `zaken_mir/catalog.toml` rows for intrinsics | MIR ([05-mir](05-mir.md)); the row's *existence* is governed here | — |

**Review tier.** Any Std module containing an `unsafe` block, the whole of `std/mem` and `std/task`, and every
`@trusted` allocator conformance are Tier 3 (three reviewers, 00 §10). Other Std modules are Tier 1.

## 3. Interfaces

### 3.1 How the compiler meets Std

Std declares intrinsics and lang items by attribute. The compiler resolves them by declared identity during S3
([00](00-architecture.md) §3), never by name.

```zaken
// corpus: parse
// Zaken proposal (Std)
@intrinsic(.ArithOverflow)
export func ArithOverflow[T: Integer](const op: ArithOp, a: T, b: T): (T, bool)   // body-less; the catalog row is the semantics

@lang(.Option)
export enum Option[T] {
    Some(value: T)
    None
}
```

Std also uses the **language attributes** listed in §3.2 (owned by the language reference, [02-syntax](02-syntax.md)),
including the FFI representation and linkage attributes of [15-ffi-unsafe](15-ffi-unsafe.md) (A14):
`@repr(C)`, `@repr(packed)` and `@repr(packed(n))`, `@repr(union)`, `@repr(transparent)`, `@repr(opaque)`,
`@align(n)`, `@c_layout(target:, size:, align:, offsets:)` (written by `cimport`, checked by the layout function),
`@link_name("…")` and `@oracle_shim("symbol")`. None of them is a lang item or an intrinsic.

Rust-level contract (the sketches name the owner modules; RES and MIR own the code):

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

**Facts read by Std's compilation:** none beyond ordinary module compilation. **Facts Std contributes to the
compiler:** the `LangItemTable` (through S3 of `std/core`, `std/mem`, `std/fmt`, `std/task`) and the declaration IDs
of the 25 intrinsic functions.

### 3.2 The counting rule

- **One identity is one entry.** Each `@intrinsic(.Name)` and each `@lang(.Name)` counts once against its budget.
- **A compile-time selector does not create new entries** (05-mir §4.8.4).
  - A selector is allowed when every member has the same operand shape and the same may-fail, may-panic and
    may-block columns. Members may differ in whether they read or write the pointed-to place, as `SimdMemory` (Load,
    Store) does.
  - An operation that may block, may call user code or has another shape gets its own identity.
- **Selectors and members are counted and published** (D-221, R11-2), so that the budget cannot hide growth:
  - an intrinsic's **selector count** is the number of values of its operation-selecting constant parameters (`op`,
    `overlapping`, `weak`). Memory orderings, lane counts, feature names and type arguments never multiply it;
  - a lang item's **member count** is the number of its declarations and enum cases that the compiler names (for
    `Panic`: the function, the six `PanicKind` cases the compiler emits, and the three `SourceSite` fields).

  The `Sel.` and `Mem.` columns of §3.3 and §3.4 carry the per-row counts, and §3.5 carries the totals.
- **A type the compiler reaches only through the declared signature of a lang item is not a lang item.** `Display`
  is reached through the parameter type of `fmt.Text.FromPlan`, and `Task[T, E]` through the result type of
  `Scope.Spawn`. The compiler never resolves them on their own. When the compiler *names* a case or field of such a
  type (`PanicKind.Bounds`), that case is counted as a member of the lang item that reaches it.
- **A lang item may have several members** when they serve one compiler feature: `fmt.Text` with its constructor and
  plan type; `Scope` with `Enter`, `Spawn`, `Join` and `Leave`; `CancelMask` with `Enter` and `Exit`;
  `Allocator` with `Stored`, `Failure` and `Aborting` (MEM §3.1).
- **Language-defined things are not lang items.**
  - Builtin types: scalars, `str`, `T[]`, `T[N]`, `T[*]`, `view T`, `change T`, `*T`, tuples, function types,
    `Range[T]` built by `..`/`..=`, and the compile-time-only types of D-170: `meta.Type`, `meta.Decl`, `meta.Code`,
    `meta.Expr[T]`, `meta.TypeOf[B]`, `meta.FieldOf[B]`, `meta.Name`, `meta.Entry[R]`, `meta.Site`, `meta.Self` and
    `meta.EvalArena`.
  - Builtin bounds: `Owned`, `Shareable`, `NoDrop`.
  - Predeclared functions: `panic`, `assert`, `embed`.
  - Language attributes: `@must_finish`, `@local`, `@shareable`, `@interior`, `@may_dangle`, `@derive`, `@deriver`,
    `@repr` (all forms of §3.1), `@align`, `@c_layout`, `@link_name`, `@oracle_shim`, `@register`, `@deriver(F, skip:
    A)`, `@budget`, `@cancellation`,
    `@intrinsic`, `@lang`, `@bench`, `@noalloc`, `@no_panic` (D-215) and `@trusted` (D-212).

  These are owned by the language reference. Std may add methods to builtin types (`extend int { … }`,
  `extend[T: Integer] Range[T]: Iterator` in `std/core`), as Go and Zig libraries do.
- **Codegen contracts are not lang items.**
  - They are: the platform entry symbol (which calls the driver-generated entry thunk, MEM §3.6), the test table
    symbol `zaken_test_table`, stack probes, the FFI counter bracket around extern calls, the error-return trace
    write, and the `captures errno`/`captures LastError` read after an extern call.
  - They are obligations of CG ([09-codegen](09-codegen.md)) that Std relies on ([10-runtime](10-runtime.md) §3.3),
    and none of them names a Std item.
  - The test binary's `Main` and the entry thunk are source files generated by the driver (`.zaken/gen/testmain.zk`
    and `.zaken/gen/entry.zk`, as Go generates `_testmain.go`), which import Std by ordinary name resolution.

### 3.3 The intrinsic list (25 of 25)

Every intrinsic is body-less in Std and has one row in `catalog.toml`. "Irreducible" means it cannot be written in
Zaken, even with `unsafe`, at acceptable cost. Zaken has no inline assembly (D-85), so anything that needs a specific
instruction, register or linker feature is an intrinsic or an `[native]` assembly file (§7.9). The semantics columns
(reads, writes, block, panic) are owned by [05-mir](05-mir.md) §4.8.4. This table owns the list, the public
signatures, the selector counts and the reasons. The "05 row" column maps each entry to the MIR table.

| # | Sel. | Identity and signature | 05 row | Why irreducible | Main users |
| --- | --- | --- | --- | --- | --- |
| I1 | 3 | `ArithOverflow[T: Integer](const op: ArithOp, a: T, b: T): (T, bool)`; Add, Sub, Mul | 1 | The language's `+ - *` trap and have no flag-returning form; without a 128-bit type, a 64-bit overflowing multiply cannot be detected cheaply in source | `CheckedAdd`, parsers, big integers |
| I2 | 7 | `BitOp[T: Integer](const op: BitOpKind, x: T, n: int): T`; PopCount, LeadingZeros, TrailingZeros, ByteSwap, BitReverse, RotateLeft, RotateRight | 2 | Single instructions; portable loops are an order of magnitude slower and not reliably recognized | `Map` group scan, UTF-8 decoding, Ryu, endian conversion |
| I3 | 10 | `FloatOp[T: Float](const op: FloatOpKind, a: T, b: T, c: T): T`; Sqrt, Fma, Floor, Ceil, Trunc, Round, Abs, CopySign, Min, Max (unused operands ignored) | 3 | Exact IEEE results (single-rounding `Fma`, correctly rounded `Sqrt`) in one instruction; no libm in `std/core` | `std/math`, `simd`, formatting |
| I4 | 1 | `Trap(): Never` | 4 | Works with corrupted state and without any library; lowers to `ud2`/`brk` | the last step of the `Panic` lang item; `--runtime none` |
| I5 | 1 | `AtomicLoad[T: AtomicScalar](p: *T, const order: MemOrder): T` | 5 | The memory model: only the compiler may order or fuse memory accesses | `Atomic`, `AtomicShared`, locks, the scheduler |
| I6 | 1 | `AtomicStore[T: AtomicScalar](p: *T, v: T, const order: MemOrder)` | 6 | As I5 | as I5 |
| I7 | 8 | `AtomicRmw[T: AtomicScalar](const op: RmwOp, p: *T, v: T, const order: MemOrder): T`; Xchg, Add, Sub, And, Or, Xor, Min, Max | 7 | As I5 | counts, run-queue indices, `SharedArena` |
| I8 | 2 | `AtomicCmpXchg[T: AtomicScalar](p: *T, expected: T, desired: T, const success: MemOrder, const failure: MemOrder, const weak: bool): (T, bool)`; strong, weak | 8 | As I5 | deques, locks, the first-failure claim |
| I9 | 1 | `Fence(const order: MemOrder)` | 9 | As I5 | Chase–Lev deque, seqlocks |
| I10 | 2 | `MemCopy(dst: *u8, src: *u8, n: int, const overlapping: bool)`; non-overlapping, overlapping | 10 | Lowers to the backend's `memcpy`/`memmove`; a Zaken loop is far slower in debug builds and depends on idiom recognition in release builds | List growth core, `String`, I/O buffers |
| I11 | 2 | `Volatile[T: Copy](const op: VolatileOp, p: *T, v: T): T`; Load, Store | 12 and 13, merged | Must not be elided or merged | MMIO, `ffi.Volatile`, `test.BlackBox` |
| I12 | 2 | `RawMove[T](const op: RawMoveOp, p: *T, v: ?T): ?T`; Read (moves the value out of `*p` without dropping anything), Write (moves `v` into `*p` without dropping the old contents) | new | Assignment through a raw place drops the old value (INV-MIR-9), and a move out of raw memory is invisible to the moves analysis. Containers need bitwise moves in and out of uninitialized storage. Dropping an element in place is `RawMove(.Read)` followed by the ordinary drop of the result | `List`, `Deque`, `Map`, `Pool`, `Box`, the inline containers |
| I13 | 3 | `HeapOp(const op: HeapOpKind, p: *u8, size: int, align: int, newSize: int): *u8`; Allocate, Release, Resize (null means exhausted) | new | Allocation must behave the same in compile-time evaluation, where `extern` calls are refused (ZK0620), and the interpreter must see allocation boundaries for provenance ([08-interp-meta](08-interp-meta.md) §7.3; MEM INV-MEM-9). Natively it lowers to the platform C heap. Allocate and Resize are the only catalog operations that allocate, which the `@noalloc` check reads (D-215) | `mem.Heap`, `mem.FallibleHeap` |
| I14 | 27 | `SimdLanewise[V: SimdVector, W: SimdVector](const op: LaneOp, a: V, b: V, c: V): W`; Add, Sub, Mul, Div (float lanes only), Neg, Abs, Min, Max, Sqrt, AddSat, SubSat, And, Or, Xor, Not, Shl, Shr, Eq, Ne, Lt, Le, Gt, Ge (W is the mask), Select, Fma, Convert, Bitcast | 14 | Vector registers have no Zaken spelling (10 §10.5) | `simd.Vec`, hashing, UTF-8 validation, `Words`, the portable crypto paths |
| I15 | 1 | `SimdShuffle[V: SimdVector, const lanes: int[N]](a: V, b: V): V` | 15 | As I14; the lane pattern must be a constant | `simd`, base64, hex |
| I16 | 2 | `SimdMemory[V: SimdVector](const op: SimdMemOp, p: *V.Lane, v: V): V`; Load, Store (unaligned) | 16 | As I14 | `simd.Vec.Load`, `Store` |
| I17 | 5 | `SimdReduce[V: SimdVector](const op: ReduceOp, a: V): V.Lane`; Sum, Min, Max, And, Or | 17 | Horizontal operations have target-specific lowerings | `Dot`, checksums |
| I18 | 3 | `TypeQuery[T](const q: TypeQueryKind): int`; SizeOf, AlignOf, NeedsDrop (0 or 1) | 18 | Layout comes from `zaken_sema::layout` and needs-drop from type properties (decision D-56); generic Std code passes size and alignment to its non-generic cores; folded to a constant at S8 | `List`, `Map`, `Pool`, `Arena` |
| I19 | 1 | `StackStart(ctx: *Context, stackTop: *u8, entry: *u8, arg: *u8)` | 19 | Writes a new task's initial register context; needs the target ABI's register conventions | the scheduler only ([10-runtime](10-runtime.md) §7.4) |
| I20 | 1 | `StackSwitch(from: *Context, to: *Context)` | 20 | Saves and restores callee-saved registers, the stack pointer and, on Windows, the TEB stack bounds | the scheduler only |
| I21 | 5 | `ThreadSlot(const op: SlotOp, v: *u8): *u8`; GetWorker, SetWorker, FfiCounter, GetTraceRing, SetTraceRing | 21, extended | Native TLS models are linker and ABI features (initial-exec TLS on ELF and Mach-O, the TLS directory on PE). `FfiCounter` returns the address of the calling thread's FFI counter word, which CG increments around every extern call; the trace-ring word is where CG writes error-return trace entries ([10-runtime](10-runtime.md) §3.3, C2, C3, C9) | the scheduler, the blocked-worker monitor, error-return traces, `GeneralPurpose`'s per-worker caches |
| I22 | 1 | `CpuHas(const feature: CpuFeature): bool` | 23 | `CPUID` has no source spelling; at compile time it answers from the target's baseline feature set (05 §4.8.4) | `simd` runtime dispatch, `crypto` |
| I23 | 48 | `MetaQuery(const op: MetaOp, handle: meta.Decl, args: meta.Value[]): meta.Value` (08's `meta_query`). The count is exact: the generated op table of [08-interp-meta](08-interp-meta.md) §7.9, one selector per distinct query name (D-320) | 24, renamed | Each op is a pure read of S3 facts, the target, options, declared inputs or `collect` sections, or one of the evaluation-local operations `Log`, `Freeze` and `Site`; compile-time only | `std/meta`, `std/build`, derivers, `embed`, the runtime's guard size |
| I24 | 1 | `MetaEmit(code: meta.Code): meta.Code` (08's `meta_emit`) | new (D-58) | Materializes `quote` fragments into typed declarations; only the compiler can produce them | the quote materializer only |
| I25 | 1 | `BuildDeclare(action: build.Action): build.ActionOutput` (08's `build_declare`) | new (D-58) | Appends an action to the build graph; available only in `Mode::Build` | `std/build` |

**Removed from the 05 table, and why** (so they are not re-added by accident):
- `MemSet` (05 row 11): zero-initialization is a language operation, and `Fill` is a Std loop that LLVM's idiom
  recognition turns into `memset`.
- `StackProbeInterval` (05 row 22): a target constant, read at compile time through `MetaQuery`
  (`const Guard = build.Target.StackProbeInterval()`).
- `VolatileLoad` and `VolatileStore` (05 rows 12 and 13) are one identity (I11), as `SimdMemory` is.

**Not intrinsics, and why:**
- **A 64×64→128 multiply (`MulWide`)** is Std code over 32-bit halves. D-74's pre-approved fallback applies: if
  foldhash or Ryu miss their baseline by more than 10% at M6 (REQ-STD-21, REQ-STD-28, REQ-STD-32) without a
  wide-multiply intrinsic, `MulWide` is added and the intrinsic budget becomes 26 by amendment.
- **Hardware crypto instructions** (SHA-NI, AES-NI, PMULL, the ARMv8 SHA2 and AES extensions) are `[native]`
  assembly kernels in `std/crypto` and `std/hash` (D-217, §7.9). They add no intrinsic and no selector.
- **Lossy numeric conversions** (`Truncate`, saturating float-to-int, `ToBits`) are Std code over the language's
  checked conversion, masking, and an `unsafe` `RawMove(.Read)` of a reinterpreted pointer.
- **`MemCompare`** is Std code over `simd`.
- **Backtraces on panic** use the platform's unwinder-free APIs through `extern` calls (`RtlCaptureStackBackTrace`,
  frame-pointer walking on ELF and Mach-O, where CG keeps frame pointers). No register intrinsic is needed.
- **OS pages** (`mem.Page`) are `extern` calls (`mmap`, `VirtualAlloc`) on hosted targets. Compile-time evaluation
  does not need them; it allocates through `meta.Arena` (`meta.EvalArena`, D-170, MEM §3.6).

**The budget is full.** Adding an intrinsic needs a design amendment that retires or merges one (§7.6 rule 6), except
for D-74's pre-approved `MulWide`.

### 3.4 The lang-item list (20 of 20)

| # | Mem. | Lang item | Kind, in module | Compiler feature that needs it | Read by | Under `--runtime none` |
| --- | --- | --- | --- | --- | --- | --- |
| L1 | 1 | `Drop` | interface, `core` (`func Drop(take self)`) | Drop glue and elaboration on every exit (04 §4.2) | S3 props, S5, S6 | present |
| L2 | 1 | `Copy` | marker interface, `core` | Copy versus move; the Copy bound; `with` updates | S3 props, S4, S6 | present |
| L3 | 2 | `Option` | enum, `core` (`Some`, `None`) | `?T`, `none`, `??`, `?.`, postfix `!`, `?view T` results; must-finish propagation (07-analyses) | S4, S5 | present |
| L4 | 2 | `Result` | enum, `core` (`Ok`, `Err`) | `attempt`, `try r` | S4, S5 | present |
| L5 | 3 | `Iterator` | interface, `core` (`Next`, `Item`, `Error`) | `for`, `try for` | S4 | present |
| L6 | 3 | `Cursor` | interface, `core` (`Next`, `Item`, `Error`) | `for` over lending cursors (D-Q17) | S4 | present |
| L7 | 1 | `Eq` | interface, `core` (`Equals`) | `==`, `!=` and literal patterns on non-scalar types | S4 | present |
| L8 | 4 | `Ordered` | interface, `core` (`Compare`, and the `Ordering` cases `Less`, `Equal`, `Greater`) | `<`, `<=`, `>`, `>=` and range patterns on non-scalar types | S4 | present |
| L9 | 3 | `Additive` | interface, `core` (`Add`, `Sub`, `Neg`) | `+`, binary `-`, unary `-`, `+=`, `-=` on non-scalar types (06 §6.3's "`+` to `Add`") | S4 | present |
| L10 | 3 | `Multiplicative` | interface, `core` (`Mul`, `Div`, `Rem`) | `*`, `/`, `%` and compound forms on non-scalar types | S4 | present |
| L11 | 4 | `Index` | interface, `core` (`At`, `AtMut`, `Slice`, `Item`) | `a[i]`, `a[i..j]` on non-builtin types | S4 | present |
| L12 | 3 | `FormatText` | `fmt.Text` with `FromPlan` and `Plan`, in **`fmt`** | `$"…"` lowers to one call taking a static plan and `(view any Display)[]` (08 §8.6a); `Display` is reached through that parameter type; string literals typed as `fmt.Text` (D-39) | S4, S5 | present |
| L13 | 3 | `ListLiteral` | interface, `core` (`static func FromArray[const N: int](take items: Item[N], in alloc: Alloc): Self`, `Item`, `Alloc`) | Conversion C5: an array literal where a container is expected (03 §3.14). `List` conforms; the compiler never names `List` itself. C5 needs `Alloc.Failure == Never`; with a reporting allocator the fix-it is `try List.From(…)` (ZK0177) | S4 | present |
| L14 | 1 | `Box` | struct, `mem` (`Box[T, A]`) | Conversion C8, `Box[T, A]` to `Box[any I, A]` (04-types-hir) | S4, S9 | present |
| L15 | 4 | `Allocator` | interface, `mem` (`Allocator`, `Stored`, `Failure`, and the adapter `Aborting`) | `in` slots, `in: x` arguments, forwarding, elision and adaptation ([16-memory-control](16-memory-control.md) §3.2); closure boxing (D-222); its own diagnostic help (06-borrowck) | S3, S4, S5 | present |
| L16 | 1 | `Interior` | struct, `mem` (`Interior[T]`, the `UnsafeCell` analog) | No `readonly`/`noalias` on pointers to it; writes through look views permitted in the oracle (D-60, INV-CG-12) | S9, the interpreter | present |
| L17 | 10 | `Panic` | function, `core` (`func Panic(kind: PanicKind, site: SourceSite, msg: str): Never`; the compiler names six `PanicKind` cases and the three `SourceSite` fields) | `panic`, `assert`, bounds, overflow, `!` on `none`, unreachable arms | S5, S9 | present (writes to a platform hook, then `Trap`) |
| L18 | 5 | `Scope` | struct, `task` (`Enter`, `Spawn`, `SpawnOwned`, `Join`, `Leave`; 10-runtime §3.1, D-130–D-134) | `scope`, `spawn`, scope handles; `Task[T, E]` reached through `Spawn`'s result | S4, S5, S9 | **absent**: `scope` and `spawn` are rejected by S4 |
| L19 | 2 | `CancelMask` | struct, `task` (`Enter`, `Exit`) | Cleanup runs execute with cancellation masked (04 §4.2, INV-ANL-4) | S5, S9 | **absent**: the brackets lower to nothing |
| L20 | 3 | `RuntimeStart` | function, `task` (`func Start[E: Error, R: Allocator](kind: EntryKind, name: str, take root: R, body: (str[], view R) => int fails E): int`, and the `EntryKind` cases `Main`, `Test`) | The driver-generated entry thunk calls it with `.Main`, the program's root allocator and `Main` (MEM §3.6, D-214). Each `test` block's thunk calls it with `.Test`, a fresh `mem.Test` root and the test's name. It prints a failure and maps exit codes (05 §5.11) | S5, S9 | present, from `std/core/freestanding` (no scheduler; the program supplies the platform entry) |

**The budget is full.** Before a 21st lang item, an amendment must show that the need cannot be met by a
signature-reached type (§3.2), and must retire one.

**Reconciliation with the subsystem documents.**
- [04-types-hir](04-types-hir.md) lists `Range`, `Display`, `List` and `Task`, and [05-mir](05-mir.md) lists `Task`
  and `ErrorTrace`.
- In this list, `Range` is a builtin type, `Display` and `Task` are reached through signatures, and `List` is reached
  through `ListLiteral`. The error-return trace is a CG write through the `ThreadSlot` trace-ring word (I21) instead
  of a call.
- 04 §4 and 05 §4.8.5 have adopted this list (formerly open items O-1 and O-2). MIR and codegen reference eight
  lang items: REQ-MIR-10's seven plus `Allocator`, for boxed closure environments (D-201, D-222).
- **Compiler contracts in Std declarations:**
  - the case order of `PanicKind` (L17) is fixed, because codegen emits the case index;
  - every conforming `Allocate` and `Remap` returns a fresh block (MEM §3.1 contract item 1), which 09's
    return-`noalias` row (B7) relies on.

**Freestanding mode** (D-223):
- Available: `std/core` and `std/fmt` (D-215: no function obtains memory except through a declared `in` slot), `std/mem` without `Page`, `Heap`, `FallibleHeap`
  and `GeneralPurpose` (hosted only), and `std/collections`, whose `List` and `Map` need an explicitly named allocator
  (ZK0174).
- L18 and L19 are absent. L17 and L20 come from `std/core/freestanding`.
- `std/core/freestanding` needs one platform hook supplied by the program
  (`@export func PlatformWrite(bytes: u8[])`); without it, a panic traps silently.

### 3.5 Budget totals (X-4, D-221)

The repository check recounts these from the `Sel.` and `Mem.` columns above (request to the coordinator for
`tools/zaken_check.py`):

| Budget | Identities | Limit | Selectors or members |
| --- | --- | --- | --- |
| intrinsic identities | 25 | 25 | — |
| intrinsic selectors | — | — | 139 |
| lang-item identities | 20 | 20 | — |
| lang-item members | — | — | 59 |

In like units, Buk's compiler knew 72 MIR operators, each one operation, and dispatched further methods by spelling
(10 §10.1). Zaken's 139 operation selectors are larger because they include SIMD (35), atomics (13) and reflection
(48), none of which Buk had. The containers' share, which Buk carried in its compiler, is zero in Zaken.

## 4. Data structures: architecture and APIs

### 4.1 Layers and the module graph

Modules form a DAG checked by the compiler (no cycles between modules, 09). The layering, lowest first, where an
arrow means "is imported by":

```text
core ─► fmt ─► mem ─► collections ─► text ─► io ─► os ─► fs ─────────────► test
                │                              └─► task ─► time ─► net ─► (layer 3)
                │                                   └──────────────────► test   (test imports task: L20)
                └─► (freestanding programs stop here, plus collections)
```

- `core` depends on nothing. It obtains memory only through declared `in` slots (`Clone`, `ToList`, `FromArray`); every other function is `@noalloc` (D-215). It never calls `extern`
  functions (INV-STD-4). `Display`, `Debug` and the `Formatter` sink interface live here, so `fmt` and every type can
  format without allocation.
- `fmt` owns `Text`, plans, number formatting and parsing, and `fmt.To`. It allocates nothing.
- `mem` owns allocation ([16-memory-control](16-memory-control.md)). `collections` and `text` allocate only through
  allocators passed with `in` or kept as a container's `A`.
- `io`, `os`, `fs` are hosted only.
- `test` imports `task`, because each test thunk calls `task.Start` (L20).

**Layers by delivery** (10 §10.7):
- layer 1 = `core mem collections text fmt io fs os test`;
- layer 2 = `task time net(TCP, UDP, DNS) log cli encoding/json hash meta`;
- layer 3 = `net/http crypto compress regex math time/zones`, plus the rest of `encoding`, `collections`, `text` and
  `fs`, and the public `ffi` (§4.4).

### 4.2 Naming grammar (lint, 10 §10.3)

- Constructors: `New`, `WithCapacity`, `From`. Size: `Len`.
- Access: `Get`/`GetMut`, returning `?view T`/`?change T`.
- **No `Try` prefix on any operation that has an untried twin** (D-211, Buk's "no Try twins" law). `Try` is legal only
  as the name of an operation with no other form.
- Lossy conversions are verbs (`Truncate`, `Lossy`). Boolean queries: `Is…`/`Has…`.
- Iteration methods return iterators: `Items`, `Keys`, `Values`. Taking the first *n* items is `First(n)`, because
  `Take` always means moving a value out (D-73).
- Exported fields are camelCase. `none` is the absent value.
- The lint is part of `zaken lint` and is an error in Std (INV-STD-8).

### 4.3 Layer-1 API outline

The outline fixes names, modes, allocation and failure. Bodies and private helpers are omitted. Every block is a
*Zaken proposal (Std)*. Allocating APIs use the typed `in` slot and declare `fails A.Failure` (MEM §3.2). Under the
D-105 default `mem.Heap` that failure is `Never`, and callers write no `try`.

**`std/core`**

```zaken
// corpus: parse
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

// D-215: the members marked @noalloc are checked in every conformance (MEM §3.7)
@lang(.Drop) export interface Drop { func Drop(take self) }   // not @noalloc: flushing and reaping drops call I/O
@lang(.Copy) export interface Copy { }
export interface Clone { func Clone[A: mem.Allocator](self, in alloc: A): Self fails A.Failure }
@lang(.Eq) export interface Eq { @noalloc func Equals(self, other: Self): bool }
export interface PartialOrdered: Eq { @noalloc func PartialCompare(self, other: Self): ?Ordering }
@lang(.Ordered) export interface Ordered: Eq {
    @noalloc func Compare(self, other: Self): Ordering
    func Less(self, other: Self): bool { return self.Compare(other) == .Less }
}
export interface Hasher { @noalloc func Write(change self, bytes: u8[])
    @noalloc func Finish(self): u64 }
export interface Hash { @noalloc func Hash(self, change h: Hasher) }
@lang(.Additive) export interface Additive {
    @noalloc static func Add(a: Self, b: Self): Self
    @noalloc static func Sub(a: Self, b: Self): Self
    @noalloc static func Neg(a: Self): Self
}
@lang(.Multiplicative) export interface Multiplicative {
    @noalloc static func Mul(a: Self, b: Self): Self
    @noalloc static func Div(a: Self, b: Self): Self
    @noalloc static func Rem(a: Self, b: Self): Self
}
export interface Number: Additive + Multiplicative + Eq {     // D-220: Ordered moved to Integer
    static func Zero(): Self
    static func One(): Self
}
@lang(.Index) export interface Index {
    type Item
    @noalloc func At(self, i: int): view Item                 // panics when out of range
    @noalloc func AtMut(change self, i: int): change Item
    @noalloc func Slice(self, r: Range[int]): Item[]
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
    type Alloc: mem.Allocator
    static func FromArray[const N: int](take items: Item[N], in alloc: Alloc): Self fails Alloc.Failure
}
export interface Display { @noalloc func Format(self, change f: Formatter) }
export interface Debug { @noalloc func FormatDebug(self, change f: Formatter) }     // in core, one owner (INV-STD-1)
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
    OutOfMemory }                                              // emitted by abort-class allocators (D-211)
export struct SourceSite { export file: str
    export line: int
    export col: int }

export interface Integer: Number + Ordered + Hash + Copy { }  // conformed by every integer scalar
export interface Unsigned: Integer { }
export interface Float: Number + PartialOrdered + Copy { }   // f32, f64: IEEE Eq, no Hash, no Ordered (D-220)
export interface AtomicScalar: Copy { }                       // integers up to 64 bits, bool, *T

extend int {                                                  // and every other integer type (§7.8)
    export func CheckedAdd(self, other: int): ?int            // over ArithOverflow
    export func WrappingAdd(self, other: int): int
    export func Truncate[U: Integer](self): U
    export func Abs(self): int
    export func Pow(self, exp: int): int
    export func LeadingZeros(self): int
    export func Parse(text: str): int fails ParseIntError     // radix 10
    export func ParseRadix(text: str, radix: int): int fails ParseIntError   // radix 2..36; outside it panics
}
extend f64 {                                                  // and f32 (§7.8)
    export func Sqrt(self): f64
    export func ToBits(self): u64
    export func FromBits(bits: u64): f64
    export func IsNan(self): bool
    export func TotalCompare(self, other: f64): Ordering      // IEEE 754 totalOrder
    export func Total(self): TotalF64                         // a key for Map, Set and Sort
    export func Canonical(self): f64                          // every NaN to the canonical quiet NaN; -0.0 to +0.0
}
export struct TotalF64 { export value: f64 }                  // Eq (bitwise), Hash, Ordered (totalOrder); and TotalF32
extend TotalF64: Ordered, Hash, Display

extend[T] T[] {                                               // builtin slices
    export func Len(self): int
    export func IsEmpty(self): bool
    export func Get(self, i: int): ?view T
    export func Items(self): SliceItems[T]
    export func Chunks(self, n: int): SliceChunks[T]
    export func SplitAt(self, i: int): (T[], T[])
    export func First(self, n: int): T[]                      // min(n, Len) items (D-73)
    export func IndexOf(self, v: T): ?int requires T: Eq
    export func Ptr(self): *T                                 // safe to obtain; dereference needs unsafe
}
extend[T] change T[] {
    export func GetMut(change self, i: int): ?change T
    export func GetDisjointMut[const K: int](change self, indices: int[K]): ?(change T)[K]
    export func Swap(change self, i: int, j: int)
    export func Fill(change self, v: T) requires T: Copy
}
extend str {
    export func Len(self): int                                // bytes
    export func Bytes(self): u8[]
    export func Runes(self): Runes
    export func HasPrefix(self, p: str): bool
    export func HasSuffix(self, s: str): bool
    export func Find(self, needle: str): ?int
    export func Split(self, sep: str): Split
    export func Trim(self): str
    export func FromBytes(bytes: u8[]): str fails Utf8Error from(bytes)
}
export func Swap[T](change a: T, change b: T)
export func Replace[T](change dst: T, take v: T): T
export func TakeOut[T](change dst: ?T): ?T                    // rule 9 of 03 §3.6

// std/core/iter: adapters (Map, Filter, First, Skip, Zip, Chain, Enumerate) as methods of Iterator (D-73),
//   ToList[A: mem.Allocator](take self, in alloc: A): List[Item] fails A.Failure, Sum, Count,
//   and export func FromFn[S, T](take state: S, next: change (S) => ?T): FromFnIter[S, T]  (D-Q14)
// std/core/unchecked: unsafe unchecked arithmetic for audited hot loops (D-Q9)
// extend[T: Integer] Range[T]: Iterator                          // Range is a builtin type (§3.2)

// std/core/simd
export struct Vec[T: Copy, const N: int] {                    // conforms to Additive, Multiplicative, Eq
    export func Splat(v: T): Self
    export func Load(src: T[]): Self                           // panics if src.Len() < N
    export func Store(self, change dst: T[])
    export func MulAdd(self, a: Self, b: Self): Self
    export func ReduceSum(self): T
    export func Select(mask: Mask[T, N], a: Self, b: Self): Self
    export func And(self, other: Self): Self                   // bitwise forms are methods (no operator lang item)
}
```

**`std/mem`** is specified in [16-memory-control](16-memory-control.md) §4.1: the `Allocator` interface, the
roster, `AnyAlloc`, `OutOfMemory`, `Handle[T]`/`Pool[T, A]`, `Interior`, `StaticCell`, `Box[T, A]`,
`Shared[T, A]`/`Weak`, `AtomicShared[T, A]`, `Atomic[T]`, `Cell`, `RefCell` and the raw memory helpers. `Cell[T]`
and `RefCell[T]` are unchanged: `@local`, with `T` allowed to be a view kind (N5), and `RefCell` handing out guard
views.

**`std/collections`**

```zaken
// corpus: parse
@shareable("the buffer pointer is owned uniquely")             // conditional: local iff T or A is local (D-159)
export struct List[T, A: mem.Allocator = mem.Heap] { … }     // D-105; A is a stored type (MEM §3.4)
extend[T, A: mem.Allocator] List[T, A] {
    export static func New(in alloc: A): Self                  // allocates on first growth
    export static func WithCapacity(n: int, in alloc: A): Self fails A.Failure
    export static func From(items: T[], in alloc: A): Self fails A.Failure requires T: Copy
    export func Len(self): int
    export func IsEmpty(self): bool
    export func Capacity(self): int
    export func Push(change self, take v: T) fails A.Failure  // one API; no TryPush (D-211)
    export func Pop(change self): ?T
    export func Insert(change self, i: int, take v: T) fails A.Failure
    export func Remove(change self, i: int): T
    export func SwapRemove(change self, i: int): T
    export func Get(self, i: int): ?view T
    export func GetMut(change self, i: int): ?change T
    export func GetCopy(self, i: int): ?T requires T: Copy     // ?T takes rule G alone (06 R6, D-116)
    export func Items(self): ListItems[T]
    export func ItemsMut(change self): ListItemsMut[T]
    export func AsSlice(self): T[]
    export func AsSliceMut(change self): change T[]
    export func First(self, n: int): T[]                       // 03 §3.1 uses `top.First(10)` (D-73)
    export func Clear(change self)
    export func Truncate(change self, n: int)
    export func Extend(change self, take other: List[T, A]) fails A.Failure
    export func RetainWhere(change self, keep: (view T) => bool)
    export func SortBy[K: Ordered](change self, key: (view T) => K)
    export func ToOwnedList[B: mem.Allocator](self, in alloc: B): List[T, B] fails B.Failure requires T: Clone
}
extend[T: Ordered, A: mem.Allocator] List[T, A] { export func Sort(change self)
    export func SortStable(change self) fails A.Failure }      // the merge buffer comes from A
extend[T, A: mem.Allocator] List[T, A]: Index, ListLiteral, Drop

export interface HashKey: Eq + Hash {
    type View: Eq + Hash = Self                                // String's View is str
    func AsView(self): View like(self)
}
export struct Map[K: HashKey + Owned, V, A: mem.Allocator = mem.Heap, H: BuildHasher = hash.Fold] { … }   // insertion-ordered; §7.2
extend[K: HashKey + Owned, V, A: mem.Allocator, H: BuildHasher] Map[K, V, A, H] {
    export static func New(in alloc: A): Self
    export static func WithCapacity(n: int, in alloc: A): Self fails A.Failure
    export static func WithHasher(hasher: H, in alloc: A): Self
    export func Len(self): int
    export func IsEmpty(self): bool
    export func Get(self, key: K.View): ?view V
    export func GetMut(change self, key: K.View): ?change V
    export func GetCopy(self, key: K.View): ?V requires V: Copy
    export func Has(self, key: K.View): bool
    export func Insert(change self, take key: K, take v: V): ?V fails A.Failure    // returns the replaced value
    export func Update(change self, take key: K, take initial: V, f: (V) => V) fails A.Failure
    export func Remove(change self, key: K.View): ?V          // keeps the order of the rest
    export func Items(self): MapItems[K, V]                    // entries with `key` and `value` fields
    export func Keys(self): MapKeys[K, V]
    export func Values(self): MapValues[K, V]
    export func Clear(change self)
}
export struct Set[T: HashKey + Owned, A: mem.Allocator = mem.Heap, H: BuildHasher = hash.Fold] { … }
//   New(in alloc: A); Insert(change self, take v: T): bool fails A.Failure; Has; Remove; Len; Items
export struct Deque[T, A: mem.Allocator = mem.Heap] { … }
//   New(in alloc: A); PushBack, PushFront fails A.Failure; PopBack; PopFront; Get; Len; Items
// collections/inline: InlineList[T, const N: int], SmallList[T, const N: int, A], InlineMap[K: Eq, V, const N: int],
//   Ring[T, const N: int], InlineBitSet[const N: int]  (MEM §4.4; all @noalloc except SmallList's growth)
// collections/sort: export func Sort[T: Ordered](change xs: T[])                         // pdqsort, @noalloc
//                   export func SortStable[T: Ordered, A: mem.Allocator](change xs: T[], in alloc: A) fails A.Failure
//                   export func BinarySearch[T: Ordered](xs: T[], x: T): ?int        // @noalloc
```

**`std/text`**

```zaken
// corpus: parse
export struct String[A: mem.Allocator = mem.Heap] { … }
extend[A: mem.Allocator] String[A] {
    export static func New(in alloc: A): Self
    export static func WithCapacity(bytes: int, in alloc: A): Self fails A.Failure
    export static func From[D: Display](value: D, in alloc: A): Self fails A.Failure   // a thin shell over one core
    export func Len(self): int
    export func IsEmpty(self): bool
    export func AsStr(self): str
    export func Append(change self, s: str) fails A.Failure
    export func AppendRune(change self, r: rune) fails A.Failure
    export func AppendFormat(change self, t: fmt.Text) fails A.Failure
    export func Clear(change self)
}
extend[A: mem.Allocator] String[A]: HashKey, Display, Ordered, Clone
export enum StaticOrString { Static(s: static str)            // D-38, named by D-72
    Owned(s: String) }
export interface ToOwned { type Owned }
extend str: ToOwned { type Owned = String }
export view enum Cow[T: ToOwned] { Borrowed(v: view T)        // D-38: `Cow[str]` is borrowed text or a String
    Owned(v: T.Owned) }
export func Words(s: str): Words                                // view struct iterator of str, from(s); @noalloc
export func Lines(s: str): Lines                                // @noalloc
export func Lower[A: mem.Allocator](s: str, in alloc: A): String fails A.Failure   // String = String[A] (MEM IN-4)
export func Upper[A: mem.Allocator](s: str, in alloc: A): String fails A.Failure
export func EqualFold(a: str, b: str): bool                     // @noalloc
// text/inline: InlineString[const N: int], SmallString[const N: int, A]  (MEM §4.4)
// text/utf16: Encode[A](s: str, in alloc: A): List[u16] fails A.Failure;
//             Decode[A](u: u16[], in alloc: A): String fails Utf16Error | A.Failure
```

**`std/fmt`**

```zaken
// corpus: parse
export struct Plan { … }                                        // static data emitted by the compiler
@lang(.FormatText) export view struct Text {
    export func FromPlan(plan: view Plan, args: (view any Display)[]): Text
}
extend Text: Display
export func To(change buf: u8[], text: Text): str fails mem.OutOfMemory from(buf)   // $"…" into a buffer (MEM §4.4)
export func Int(change f: Formatter, v: i64, spec: IntSpec)
export func Float(change f: Formatter, v: f64, spec: FloatSpec)   // Ryu, shortest round trip by default (§7.8)
export func ParseFloat(text: str): f64 fails ParseFloatError       // correctly rounded (§7.8)
export enum ParseIntError { Empty
    InvalidDigit(at: int)
    Overflow }
export enum ParseFloatError { Empty
    Invalid(at: int) }
```

**`std/io`**

```zaken
// corpus: parse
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
    func Read(change self, change buf: u8[]): int fails IoError     // 0 at the end
}
export interface Writer {
    func Write(change self, bytes: u8[]): int fails IoError
    func WriteAll(change self, bytes: u8[]) fails IoError { … }    // default (03 §3.10)
}
export struct BufReader[R: Reader, A: mem.Allocator = mem.Heap] {
    export static func New(take inner: R, in alloc: A): Self fails A.Failure
    export func Lines(change self): LineCursor[R]                 // Cursor: items borrow the reader (H10c)
}
@must_finish export struct BufWriter[W: Writer, A: mem.Allocator = mem.Heap] {   // abandonment: lossy (D-139)
    export static func New(take inner: W, in alloc: A): Self fails A.Failure
    export func Finish(take self): W fails IoError                 // flush, then give the inner writer back
}
extend[W: Writer, A: mem.Allocator] BufWriter[W, A]: Writer, Drop
export const Out: Stdout
export const Err: Stderr
export const In: Stdin
extend Stdout { export func WriteText(self, text: fmt.Text) fails IoError }
export func Print(text: fmt.Text)                                // panics if stdout fails (D-32)
export func PrintErr(text: fmt.Text)                             // a string literal is typed fmt.Text here (D-39)
```

**`std/fs`**

```zaken
// corpus: parse
export func ReadText[A: mem.Allocator](path: str, in alloc: A): String fails io.IoError | A.Failure
export func ReadAll[A: mem.Allocator](path: str, in alloc: A): List[u8] fails io.IoError | A.Failure
export func WriteAll(path: str, data: u8[]) fails io.IoError
export struct File {
    export func Open(path: str): File fails io.IoError
    export func Create(path: str): File fails io.IoError           // truncates; writers built on it are destructive (D-139)
    export func Lock(change self) fails io.IoError                 // OS locks (flock/fcntl, LockFileEx), released at exit
    export func Unlock(change self) fails io.IoError
    export func Lines[A: mem.Allocator](change self, in alloc: A): FileLines fails A.Failure  // Cursor of str, fails io.IoError
    export func Sync(change self) fails io.IoError
    export func Metadata(self): Metadata fails io.IoError
}
extend File: io.Reader, io.Writer, Drop
@must_finish export struct AtomicFile[A: mem.Allocator = mem.Heap] {   // safe class (05 §5.16, D-136)
    export static func Create(path: str, in alloc: A): Self fails io.IoError | A.Failure   // temp file beside `path`
    export func Finish(take self) fails io.IoError                 // sync, then rename over `path`
}
extend[A: mem.Allocator] AtomicFile[A]: io.Writer, Drop           // Drop removes the temporary file
export func ReadDir[A: mem.Allocator](path: str, in alloc: A): DirEntries fails io.IoError | A.Failure
export func CreateDir(path: str) fails io.IoError
export func Remove(path: str) fails io.IoError
export func Rename(from: str, to: str) fails io.IoError
@must_finish export struct TempDir { export func Finish(take self) fails io.IoError }   // removes the tree; reports
export func TempDir[A: mem.Allocator](in alloc: A): TempDir fails io.IoError | A.Failure
extend TempDir: Drop                                             // abandonment: best effort, without allocating (D-215)
// fs/path: Join[A](a: str, b: str, in alloc: A): String fails A.Failure; Parent(p: str): ?str;
//          FileName(p: str): ?str; Extension(p: str): ?str
```

**`std/os`**

```zaken
// corpus: parse
export func Env[A: mem.Allocator](name: str, in alloc: A): ?String fails A.Failure
export func Exit(code: int): Never                              // runs no drops, like panic
export func OnPanic(take hook: take (str) => void)               // once per process; the hook must not park or lock (10 §7.16)
export struct Command[A: mem.Allocator = mem.Heap] {
    export static func New(program: str, in alloc: A): Self fails A.Failure
    export func Arg(change self, a: str) fails A.Failure
    export func Spawn(change self): Child fails io.IoError
    export func Output[B: mem.Allocator](change self, in alloc: B): Output fails io.IoError | B.Failure
}
@must_finish export struct Child {                               // abandonment: lossy (D-139)
    export func Finish(take self): ExitStatus fails io.IoError    // waits (04 §4.2's example class)
}
extend Child: Drop                                               // abandonment kills and reaps
// os/windows, os/posix, os/linux, os/macos: generated raw and safe bindings (§4.4, 15-ffi-unsafe §7.9)
```

**`std/test`**

```zaken
// corpus: parse
export func Main(args: str[], in alloc): int                     // called by the driver-generated testmain; runs the table
// Each `test` block's thunk calls task.Start(.Test, name, root, body) (L20) with a fresh mem.Test root (MEM §7.5).
// test/expect: Eq[T: Eq + Debug](a: T, b: T); True(cond: bool); Fails[E](f: () => void fails E)
//   A failed expectation records a failure in the running test and returns; it never panics.
// test/prop:   Check[A: Arbitrary](f: (A) => void); seed printed on failure, rerun with --seed
// test/bench:  struct Bench { export func Run(change self, f: () => void) }
// test/snapshot: Matches(name: str, actual: str)                  // testdata/, --update
// test/fail:   EachFailure(body: (view mem.Failing[mem.Test]) => void)  // fail injection (MEM §7.5, INV-MEM-8)
```

### 4.4 Layer-2 and layer-3 modules

| Layer | Module | Content | Milestone |
| --- | --- | --- | --- |
| 2 | `std/task` (public) | `Scope` handles (`@local`), `Task` (`@local`; `Wait(take self): T fails E`), `WaitAll`, `WithStack`, `Check`, `Shield()` (a guard), `Within`, `WithinOrFail`, `Blocking`, `Scratch` and `ScratchFrame` (D-141), `Enter`, `PinToThread`, `Local` (`Set(…, in alloc)`); `Mutex[T]` and `RwLock[T]` with `T: Owned + Shareable` (D-132), whose `Lock`, `Read` and `Write` return the guards `MutexGuard`, `ReadGuard` and `WriteGuard` (D-116: `Value(self): view T`, `ValueMut(change self): change T` on the writable ones, private view fields, no `like(self)` member); `Channel[T, A]` (`Bounded`, `Rendezvous`, `Unbounded`) with `Sender`/`Receiver`, `Select`, `WaitGroup`; the runtime itself. Signatures and the channel and `Select` semantics are normative in [10-runtime](10-runtime.md) §3.1 and §7.5 | runtime core, `Scratch` and `Mutex` M4; the rest M5 |
| 2 | `std/time` | `Instant`, `Duration`, monotonic and wall clocks, `Sleep`, calendar dates (UTC) | M5 |
| 2 | `std/net` | `IpAddr`, `SocketAddr`, `TcpListener`, `TcpStream`, `UdpSocket`, DNS resolution (system resolver through the blocking pool) | M5 |
| 2 | `std/log` | structured records, levels, sinks, spans, counters | M5 |
| 2 | `std/cli` | `@derive(cli.Args)` argument parsing, help text | M5 |
| 2 | `std/encoding/json` | `json.Serialize`/`json.Deserialize` derivers, a streaming `Reader` over a caller buffer (`@noalloc`) and `Writer`, `json.Value[A]`, `json.Parse[A]` (MEM §7.9) | M5 |
| 2 | `std/hash` | foldhash, SipHash-1-3, CRC32 (needed by `Map` and `compress`) | foldhash M4 (inside `collections`), module M5 |
| 2 | `std/meta`, `std/build` | The frozen 1.0 list of 08 §9.1 (D-182): the handles of §3.2, the queries, `meta.Arena` (the evaluation's `meta.EvalArena`, D-170), `meta.Freeze`, `meta.AllOf`/`AnyOf`, `meta.Collect`, `meta.Log`, `meta.Apply`, `meta.SizeOf`/`AlignOf`/`OffsetOf`; `quote` helpers; the build graph, `CImport` front | M4 subset (D-57), M5 (INT owns semantics) |
| 3 | `std/net/http` | HTTP/1.1 client and server, `url` (no HTTP/2 and no TLS in 1.0, D-218) | M6 |
| 3 | `std/crypto` | SHA-2, SHA-3, BLAKE3, HMAC, HKDF, ChaCha20-Poly1305, Ed25519, secure random, constant-time helpers; SHA-256 hardware kernels (§7.9). AES-GCM and X25519 move to the post-1.0 `tls` package | M6 |
| 3 | `std/compress` | deflate and gzip (both directions), zstd decoding | M6 |
| 3 | `std/regex` | linear-time engine; patterns compiled at compile time or run time (08 §8.6 case 8) | M6 |
| 3 | `std/math` | integer and float math, big integers, rationals, statistics, linear algebra over `simd` | M6 |
| 3 | `std/time/zones` | embedded tzdb, zoned date-times | M6 |
| 3 | `std/encoding` (rest) | csv (a `Reader` over a caller buffer), toml, base64, hex, varint | M6 |
| 3 | `std/collections` (rest) | `OrderedMap` (B-tree), `PriorityQueue`, `BitSet[A]`, `SecondaryMap` | M6 |
| 3 | `std/text` (rest) | Unicode case mapping and segmentation (normalization is post-1.0, D-218) | M6 |
| 3 | `std/fs` (rest) | recursive walking, watching, file locking | M6 |
| 3 | `std/ffi` | See below | M4, M5 and M6 |

**`std/ffi` contents** (A14). The normative surface is [15-ffi-unsafe](15-ffi-unsafe.md) §4.6, which this list
mirrors:
- `CStr` and `WStr`: borrowed NUL-terminated text. A literal in their position is encoded at compile time.
- `CString[A]`: Zaken-allocated C text, `s.ToCString(in alloc)`, failing with `CStrError` (an interior NUL); and
  `s.ToCStrIn(change buf: u8[])`, which writes into a caller buffer such as a stack array (D-96).
- `CText` and `CBytes`: C-allocated text or bytes with their C deallocator.
- `ffi.Handle[T]`: the move-only owner of a `*change T`, the field type of generated handles. It is distinct from
  `mem.Handle[T]`; one owner per name per module.
- `Movable` and `Transfer[T]`.
- `CallbackBox[F]` and `Lease[F]`: callback storage.
- `BytesIn` (`unsafe`) and `Utf8OrTrap`.
- `Exported`.
- `Ledger`: the debug handle ledger.
- `Void` (`@repr(opaque)`), `Volatile[T]` (`@repr(transparent)`, over I11) and `VaList`.
- `com`: `com.Ptr[I]`, `com.Query[J]` and GUID constants.

Foreign threads enter through `task.Enter`, which is defined in `std/task` (10-runtime C10).

The milestones follow 15's deliverables:

| Milestone | Deliverable | What lands |
| --- | --- | --- |
| M3 | DEL-FFI-M3-1 | The raw layer, type-checked, with no native call yet |
| M4 | DEL-FFI-M4-1 | Native calls: `CStr`, `CString`, `WStr`, `Void`, `Volatile` and the scalar helpers (the runtime needs them) |
| M4 | DEL-FFI-M4-3 | The safe generator's support types: `ffi.Handle`, `Transfer`, `CallbackBox`, `Lease` and `Ledger` |
| M5 | DEL-FFI-M5-1 | `Exported` and the export side |
| M6 | DEL-FFI-M6-1 | `com` and the generated `std/os/windows` |

**How `std/os/*` is generated** ([15-ffi-unsafe](15-ffi-unsafe.md) §7.9):
- `std/os/windows` is generated by `tools/winmd-gen` from the pinned `Windows.Win32.winmd`. It has one directory module
  per metadata namespace, raw and safe layers, import libraries from `.def` files, and is checked into the Std tree
  with input hashes in each header (`zaken dev regen-windows`).
- `std/os/posix`, `linux` and `macos` are imported from pinned sysroots through checked-in `bind.toml` files (glibc
  2.28 with kernel 4.18 UAPI; macOS SDK with deployment target 11.0). Their generated source is checked in.
- The generated modules are Tier 3, and their line counts are not part of §9's estimates.

### 4.5 Collection internals (data layout)

| Type | Layout | Notes |
| --- | --- | --- |
| `List[T, A]` | `{ptr: *T, len: int, cap: int, alloc: A}`; 24 bytes with a static `A`, 32 otherwise (MEM §4.5) | Growth by one non-generic `GrowRaw(change raw, elemSize, elemAlign, minCap)` (INV-STD-6) over `view any Allocator` for the cold path only (FAIL-MEM-5) and the inlined fast path of `A` |
| `Map[K, V, A, H]` | `entries: List[Entry[K, V], A]` (dense, insertion order, tombstones); `index: RawTable[u32, A]` (SwissTable control bytes plus `u32` entry indices); `hasher: H`; `live: int` | Probing, control-byte groups and resizing are non-generic over `u32` indices; only hashing and key comparison are generic |
| `Pool[T, A]` | `slots: List[Slot[T], A]` with `{gen: u32, value: ?T}`; free list threaded through vacant slots | `Handle` is `(index: u32, gen: u32)` |
| `String[A]` | as `List[u8, A]` with the UTF-8 invariant | |
| `Deque[T, A]` | ring buffer, power-of-two capacity | |
| `Arena[P]`, the inline types | [16-memory-control](16-memory-control.md) §4.5 | |

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-STD-1 | One owner per public name; no re-exports | `zaken lint` duplicate-concept rule over Std's `.zki` |
| INV-STD-2 | The intrinsic set equals the 25 rows of §3.3 and the lang-item set the 20 rows of §3.4; counts ≤ 25 and ≤ 20; the selector and member totals of §3.5 equal the column sums | Repository check: `@intrinsic` and `@lang` attributes in `std/` versus `std/BUDGET.toml` versus `catalog.toml` (INV-X-9, INV-X-10); the §3.5 recount (D-221) |
| INV-STD-3 | The compiler names Std items only through `LangItem` and `Intrinsic`; never by spelling | Architecture test: no string literal naming a Std path in `zaken_sema`, `zaken_mir`, `zaken_codegen` (INV-X-10) |
| INV-STD-4 | No `core` or `fmt` function obtains memory except through an `in` slot it declares (`Clone`, `ToList`, `FromArray`); every function without a slot or a function-value parameter is `@noalloc` (D-215). None calls an `extern` function | The `@noalloc` check (MEM §7.6); no `extern` import in these modules; a test builds them for `--runtime none` |
| INV-STD-5 | The module graph is the DAG of §4.1 | Architecture test over Std's import graph |
| INV-STD-6 | Generic code is a thin shell: each exported generic function of a container either has ≤ 15 lines or delegates its loop to a non-generic core | Lint rule `std-thin-generic`; the Std instance-size report (bytes of code per instance, per allocator type) in the benchmark run |
| INV-STD-7 | Every exported item has a documentation example compiled and run as a test | `zaken test --doc std` fails on a missing or failing example |
| INV-STD-8 | The naming grammar holds with zero violations, including "no `Try` twins" (D-211) | `zaken lint --naming std` |
| INV-STD-9 | Every blocking operation's error type has an `@cancellation` case; the operation checks cancellation on entry and when woken | The cancellation lattice family ([13-testing](13-testing.md) TEST-L5) |
| INV-STD-10 | Allocation is explicit: an allocating function has an `in` slot (typed, in Std) or allocates through a container's `A`; no Std item constructs `Heap`, `FallibleHeap`, `GeneralPurpose` or `Page` except `Over`/`Os` themselves (MEM INV-MEM-1) | Lint over Std sources; `zaken audit memory` over Std's test binaries; the `Test` root in every test |
| INV-STD-11 | The exported interface of every module is identical on every supported target; behavioural differences are written in the item's documentation | The compiler's per-target interface check (09 §9.5); a doc lint for `platform:` notes on items with target files |
| INV-STD-12 | Std at milestone *k* uses only language features frozen at *k*−1 or earlier (§7.6) | The compiler's feature ceiling: Std is compiled with `--feature-ceiling M<k-1>` at every milestone exit from M2, with zero violations (D-219) |
| INV-STD-13 | An exported Std item published at milestone *k* freezes at the entry of *k*+1; later changes are additive unless an amendment lists the break | `zaken api diff` against the previous milestone's Std `.zki` at every milestone entry from M5 (D-219) |
| INV-STD-14 | Every `unsafe` block in Std carries a non-filler reason, and its module is Tier 3 | `zaken check` reason check (ZK0030, D-66); review routing reads the module's `unsafe` count |
| INV-STD-15 | `Map` and `Set` iterate in insertion order, independent of the hash seed; compile-time evaluation uses a fixed seed | Lattice test: same program, two seeds, identical output; interpreter determinism test (INV-X-1) |
| INV-STD-16 | No friction-log entry is older than two milestones without its resolving item merged | Milestone exit check over `flagship/*/FRICTION.md` ([14-process](14-process.md) §7.8) |
| INV-STD-17 | Each hot path of §6.2 is within 10% of its baseline, or has a written exception in this document | Std benchmark run at M6 exit and later |
| INV-STD-18 | `f32`/`f64` conform to `Eq` and `PartialOrdered` only; `TotalF64`/`TotalF32` order by IEEE totalOrder; parsing and formatting meet §7.8 | Corpus `std/numeric/` (ZK0300 on `Map[f64, V]`); the property tests of §10 |
| INV-STD-19 | `[native]` assembly appears only in `std/crypto` and `std/hash`, and every kernel has an `@oracle_shim` running the portable path (D-217) | Std lint over package manifests; the oracle count (INV-FFI-18) |

## 6. Requirements

### 6.1 Functional

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-STD-1 | Layer 1 suffices to port bsum and wordfreq with no third-party package | Flagship 1 output equals Buk's bsum goldens (16 Phase 3 exit) |
| REQ-STD-2 | Layer 2 suffices for a TCP service with 10K concurrent connections | Flagship 2 gate (16 Phase 4 exit) |
| REQ-STD-3 | Layer 3 suffices for a tool people use: HTTP/1.1 client and server, JSON, compression, regex, hashing (TLS is post-1.0, D-218) | Flagship 3 gate (16 Phase 5 exit) |
| REQ-STD-4 | Every layer-1 item behaves the same on the four host targets (00 §1) | The Std test suite passes on all four |
| REQ-STD-5 | Std precompiles into the toolchain cache; a program never re-checks Std | T14 ≤ 20 ms Std import overhead (12 §12.5), gated at M4; E0 on a program importing every layer-1 module re-checks 0 Std bodies |
| REQ-STD-6 | The Std index fits in ≤ 15K tokens (AF-L1) | Token count in the repository check |
| REQ-STD-7 | `zaken outline` of each Std module is ≤ 1/10 of its source tokens (AF-T7) | Measured on Std at M6 |
| REQ-STD-8 | Every milestone exit from M2 runs the co-evolution gates: `--feature-ceiling M<k-1>` with zero violations, the lang-item rename corpus (DEL-STD-M2-2), and the same-change migration check (§7.6 rule 3) | Milestone exit check (D-219) |
| REQ-STD-9 | Every allocating export passes `test.EachFailure` (MEM INV-MEM-8) | Std test suite from M4 |

### 6.2 Performance baselines (hot paths)

Each row names its algorithm and its baseline. The baseline runs on the same machine, built with its own release
settings. The 10% rule is gated at M6. Rows are measured and reported from the milestone where the module lands.
Allocator rows are in [16-memory-control](16-memory-control.md) §6.2 (REQ-MEM-20..24).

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
| REQ-STD-29 | Float parsing | Eisel–Lemire with a big-decimal slow path | Rust `str::parse::<f64>` | |
| REQ-STD-30 | Buffered file read and line splitting, 1 GB | 64 KiB buffer, SIMD newline search | Rust `BufReader::lines` | bsum |
| REQ-STD-31 | Buffered write of 10⁷ formatted lines | `BufWriter` 64 KiB | Rust `BufWriter` plus `write!` | |
| REQ-STD-32 | foldhash of 8-byte and 64-byte keys | foldhash, with the 64×64→128 multiply in 32-bit halves (D-74 fallback) | Rust `foldhash` crate | |
| REQ-STD-33 | Uncontended `Mutex` lock and unlock | futex-style word, task-aware parking | Rust `parking_lot::Mutex` | M5 |
| REQ-STD-34 | Bounded channel, 1 producer and 1 consumer, 10⁷ messages | ring buffer with parked waiters | Rust `crossbeam-channel` (threads) and Go channels (goroutines) | M5 |
| REQ-STD-35 | Spawn and join of an empty task | [10-runtime](10-runtime.md) REQ-RT-6 | Go `go` plus `WaitGroup` | M4 |
| REQ-STD-36 | TCP echo, 10K connections | per-worker poller | Go `net` | M5 |
| REQ-STD-37 | SHA-256 and BLAKE3, 1 GB | SHA-NI / ARMv8 SHA2 `[native]` kernels when `CpuHas` (D-217); BLAKE3 SIMD over I14 | Rust `sha2` (asm feature) and `blake3` crates | M6 |
| REQ-STD-38 | Deflate decompression and compression, zstd decompression | inflate with table decoding; deflate with lazy matching; zstd reference algorithm | zlib-ng; libzstd (decode) | M6 |
| REQ-STD-39 | Regex search, linear time | lazy DFA over an NFA (RE2 design) | Rust `regex` | M6 |
| REQ-STD-40 | JSON parse and serialize, 100 MB | derive-generated visitors; SIMD scanning of strings | Rust `serde_json` | M5 (reported), M6 (gated) |
| REQ-STD-41 | HTTP/1.1 static file serving | per-connection task, `sendfile`/`TransmitFile` | Go `net/http` | M6 |

A miss is answered by a fix or by a written exception in this table, with the reason and the measured gap. It is
never carried silently (12 §12.5).

## 7. Algorithms

### 7.1 List growth

- `Push` checks `len < cap` inline.
- Growth calls one non-generic routine over raw bytes. The new capacity is `max(2·cap, minCap, 4)`. It calls `Resize`
  on the stored allocator first, then `Remap`, and otherwise allocates, copies with `MemCopy` and releases
  (MEM §4.3).
- Element moves use `RawMove(.Read)`/`RawMove(.Write)`. Element drops (a `RawMove(.Read)` followed by the ordinary
  drop) run only when `TypeQuery(.NeedsDrop)` is 1, a constant per instance.
- Complexity: amortized O(1).
- Rejected: growth factor 1.5. It makes more copies in the common short-list case, and the measured case for it is
  allocator reuse, which a per-container allocator does not need.

### 7.2 Map: insertion order with a SwissTable index

- **Entries** are a dense `List` of `(hash: u32, key, value)` in insertion order. Removal writes a tombstone; iteration
  skips tombstones.
- **The index** is a SwissTable of `u32` entry positions: 16-byte control groups with 7-bit hash tags, matched with
  I14/I2 (SSE2 or NEON), quadratic probing over groups, load factor 7/8.
- **Removal** marks the index slot deleted and the entry a tombstone, O(1). When tombstones exceed half of the
  entries, one compaction pass removes them in order and rebuilds the index. The remaining order is preserved: this
  is a behavioural contract, tested.
- **Hashing.** foldhash with a per-`Map` seed taken from a per-process random value at first use (§7.3).
  `WithHasher(SipHash13…)` remains for callers that want a keyed, DoS-resistant hash.
- **Complexity.** Expected O(1) insert, lookup and removal. Iteration is O(live + tombstones) ≤ O(2·live). Memory:
  entries plus 5 bytes per index slot.
- **Rejected:**
  - a plain SwissTable: unordered iteration makes outputs depend on the seed, which INV-X-1 and 08 §8.2 forbid for
    compile time and which makes tests flaky;
  - a B-tree as the default: ordered by key rather than by insertion, and 2–3× slower lookups;
  - CPython's split-table variant: complexity without a measured gain here.

### 7.3 The hash seed

At run time, the process seed comes from the OS random source on first use and is mixed with a per-`Map` counter.
Because iteration follows insertion order, no output depends on the seed; only timing does. In the interpreter
(compile time) the seed is a fixed constant, so evaluation stays deterministic. This is decision D-Q16 of
[../17-open-questions.md](../17-open-questions.md).

### 7.4 Formatting

- `$"…"` lowers (TYP, MIR) to `fmt.Text.FromPlan(&PLAN_k, [a0, a1, …])`, where `PLAN_k` is static data (literal pieces,
  hole specs) and the arguments are `view any Display` values in a caller-frame array.
- Writing a `Text` walks the plan and calls each `Format`.
- The `Formatter` sink never fails. A sink error is recorded, later writes become no-ops, and the caller that owns the
  sink (`io.Out.WriteText`, `fmt.To`) turns it into `IoError` or `OutOfMemory` afterwards. This keeps `Display` free
  of an error set and of allocation (`@noalloc`, D-215).
- Number formatting: a two-digit table for integers, Ryu for floats. Parsing: Eisel–Lemire with the big-decimal
  fallback (§7.8).

### 7.5 Allocators and handles

Specified in [16-memory-control](16-memory-control.md): the interface (§3.1), the classes (§3.3), the roster and its
algorithms (§4.2, §7.3–§7.5). `Pool` uses generational slots, and a stale handle returns `none`. `RefCell` keeps one
`int` borrow flag (−1 exclusive, n shared).

### 7.6 Co-evolution rules (00 §11 made concrete; D-219)

1. **Frozen means delivered and gated.** A language feature is *frozen at milestone k* when, at k's exit:
   - its rule rows are in the grammar table ([02-syntax](02-syntax.md)) and the semantics table
     ([06-borrowck](06-borrowck.md), [07-analyses](07-analyses.md));
   - its front-end checks are merged;
   - its corpus family is green.

   A backend may implement a frozen feature later: `extern` and `unsafe` rules frozen at M3 are compiled natively at
   M4.
2. **Std at milestone k uses only features frozen at k−1, and a gate proves it.**
   - Each feature row in the compiler's feature table carries its freeze milestone. Std is compiled with
     `--feature-ceiling M<k-1>` at every milestone exit from M2, with zero violations (INV-STD-12, REQ-STD-8).
   - The Std *seed* written at M2–M3 (the lang items and the parts of `core` that front-end tests need) uses only the
     Zaken-0 core frozen at M1, and becomes the M4 `core` after review.
   - **The one recorded exception is basic derive (decision D-57).** The minimal reflection and `quote` subset arrives
     at M4 together with the four basic derivers (`Eq`, `Hash`, `Copy`, `Debug`), which are Std code. Layer-1 modules
     may use `@derive` within M4, but only after the INT deliverable for that subset and the derivers' corpus family
     are green. The feature table marks the subset `frozen-at: M4 (D-57)`, and no other same-milestone use is allowed.
3. **A language change migrates Std in the same change.**
   - A change that alters a frozen rule and breaks existing Std or flagship code fixes that code in the same change,
     or it is rejected.
   - Where the change is mechanical, it ships a `zaken fix` migration that is used for the Std migration itself.
   - Std is never rewritten wholesale. A same-change migration, including the move from hand-written conformances to
     `@derive` after D-57's subset is green, is a migration, not a rewrite. The M1 toy-IR declarations
     (DEL-STD-M1-1) are prototypes, not Std.
4. **Flagship friction logs.** Each flagship program keeps `FRICTION.md` ([14-process](14-process.md) §7.8). Every
   entry names the Std or language item that resolves it. An entry open for more than two milestones fails the
   milestone exit (INV-STD-16).
5. **API freezing (D-219).**
   - An exported Std item published at milestone *k* is *provisional* during *k*. It may change with a `zaken fix`
     migration, without an amendment.
   - It freezes at the **entry of *k*+1**, after *k*'s flagship friction log is triaged: layer 1 at M5 entry, layer 2
     at M6 entry, layer 3 at M7 entry, which is the 1.0 freeze (INV-STD-13).
   - Before export, an item passes the naming and design review (§11, items 1–4).
   - After freezing, changes are additive, or they go through an amendment listing each break and a `zaken fix`
     migration, and after 1.0 the edition policy.
6. **Intrinsic and lang-item additions need a design amendment** to this document, with an irreducibility argument
   (§3.2), Tier 3 review, CG and RES sign-off, and an updated `std/BUDGET.toml`. At budget, an addition must retire an
   entry. The exception is D-74's pre-approved `MulWide`.
7. **No throwaway Std.** No module is written to be replaced. A stand-in for an unimplemented feature is forbidden;
   the module waits for the feature (the Buk SB8 rule, tightened).
8. **Containers, strings, the scheduler and I/O are library code from the first commit.** A compiler change that
   would special-case a Std type is rejected by INV-STD-3.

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
| `Try…` twins of allocating APIs (D-96's first wording) | Replaced by the allocator's `Failure` type (D-211) |
| Floats as `Hash`/`Ordered` (NaN breaks reflexivity and totality) | `TotalF64` makes the choice explicit (D-220) |
| CPU-specific intrinsic selectors for crypto | Adds selectors and interpreter emulation for a per-buffer gain; `[native]` kernels cost one call per buffer (D-217) |

### 7.8 Numeric edge semantics (D-220, R11-7)

| Case | `==` and `Eq` | `Hash`, `HashKey` | `Ordered`, `Sort`, `OrderedMap` | `TotalF64` |
| --- | --- | --- | --- | --- |
| `NaN` | `NaN != NaN` (IEEE), for every payload | Not conformed: `Map[f64, V]` and `Set[f64]` are rejected (ZK0300, fix-it `x.Total()`) | Not conformed: `PartialCompare` gives `none`; `Sort` of `f64[]` is rejected with the fix-it `xs.SortBy((x) => x.Total())` | Bitwise equal and hashed by bits; `-NaN < -∞ < … < -0 < +0 < … < +∞ < +NaN` |
| `-0.0` and `+0.0` | Equal (IEEE) | — | `PartialCompare` gives `.Equal` | Distinct; `-0 < +0` |
| A key that wants numeric equality | — | Use `x.Canonical().Total()`: every NaN becomes one key, and `-0.0` becomes `+0.0` | Same | — |

- **Float formatting** is shortest round-trip (Ryu). `ParseFloat(Format(x))` gives back the bits of `x` for every
  finite `x`. `-0.0` formats as `-0`. Infinities format as `inf` and `-inf`. NaN formats as `NaN`, and the payload is
  not printed.
- **Float parsing** (`fmt.ParseFloat`, `f64.Parse`) is correctly rounded (round half to even) for every input length.
  It uses the Eisel–Lemire fast path and an exact big-decimal slow path.
  - Accepted: an optional sign; digits with an optional `.` (`.5` and `5.` are accepted); an optional exponent
    (`e`/`E`, optional sign); `inf`, `infinity` and `nan` in any ASCII case.
  - Rejected: empty input (`Empty`), whitespace, `_`, hexadecimal floats, and trailing characters
    (`Invalid(at)` with the byte index).
  - A result beyond the range rounds to ±infinity and is not an error. An underflow rounds to the nearest subnormal
    or ±0.
- **Integer parsing** (`Parse`, `ParseRadix`):
  - accepts an optional `+`, a `-` for signed types only, and digits of the radix (letters in either case);
  - accepts no prefix such as `0x` (`ParseRadix(text, 16)` instead), and no `_` or whitespace;
  - reports `Empty`, `InvalidDigit(at)` (including `-` for an unsigned type, so `"-0"` is rejected for `u32`) and
    `Overflow` exactly when the value is outside the type's range. `i64.Parse("-9223372036854775808")` succeeds,
    because it accumulates negatively with I1;
  - a radix outside 2..36 is a precondition failure (panic, `Assert`).
- **Integer formatting** covers the whole range, including `i64.Min`, with the two-digit table.

### 7.9 Crypto and SIMD (R11-3, D-217)

One option is chosen: **`[native]` assembly kernels, confined to `std/crypto` and `std/hash`**. The alternative,
lowering REQ-STD-37's baseline to what I14–I17 express, is rejected: it would give up SHA-NI and ARMv8 SHA2, the
reason Rust's `sha2` asm feature exists.
- **The kernels:**
  - SHA-256 block compression with SHA-NI (x86_64) and with the ARMv8 SHA2 extension (aarch64);
  - CRC32 folding with PCLMULQDQ and PMULL.

  They are `.s`/`.asm` files in `[native]`, assembled by the bundled toolchain (D-77, D-85) and called through
  `extern` declarations. AES-NI and GHASH kernels arrive with the post-1.0 `tls` package.
- **No budget growth:** zero intrinsics and zero selectors (§3.5).
- **Dispatch:** `cpu.Has(.ShaNi)` at run time (I22) selects the kernel. Otherwise the portable Zaken path runs over
  I1, I2 and I14.
- **Compile time:** `extern` is refused (ZK0620), so compile-time evaluation runs the portable path.
- **The oracle:** each kernel has an `@oracle_shim` that runs the portable path (INV-FFI-18), so oracle mode and
  differential tests compare the two.
- **The price:** one `extern` call per buffer, not per block. The FFI counter bracket adds two counter updates per
  call (10-runtime C2). There is no inlining across the kernel boundary, which matters only for inputs under one block.
- **The confinement is a lint** (INV-STD-19), and every kernel module is Tier 3.
- **SIMD in the rest of Std** uses `simd.Vec` over I14–I17 only. `simd.x86` and `simd.arm` are Std functions over the
  same intrinsic family, not assembly.

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-STD-1 | wrong code | An `unsafe` container bug (double drop, uninitialized read) | The dynamic oracle runs Std's tests under the interpreter's provenance heap ([13-testing](13-testing.md) TEST-O1); differential testing | Fix plus a regression in the same change; a second defect of the class in one module triggers a redesign (00 §10) |
| FAIL-STD-2 | wrong code | `Map` order changes after `Remove` or compaction | Order-contract property tests | Fix; the contract is never relaxed |
| FAIL-STD-3 | wrong code | A blocking operation misses its cancellation check, so a cancelled task hangs | Cancellation lattice TEST-L5 | Fix the operation; add its row to the lattice |
| FAIL-STD-4 | internal error | A lang item or one of its members is missing or ill-typed in a Std build, and the compiler panics | Lang-item validation at S3 emits a diagnostic, never a panic (INV-X-7) | The diagnostic names the item and the expected signature |
| FAIL-STD-5 | false rejection | Std code needs a feature above the ceiling | `--feature-ceiling` error | Wait for the freeze, or move the module to the next milestone; never a stand-in |
| FAIL-STD-6 | performance cliff | Monomorphization blow-up from a fat generic, multiplied by allocator types | Instance-size report per allocator type; INV-STD-6 lint | Split into a non-generic core |
| FAIL-STD-7 | performance cliff | Hash flooding against `Map` | Seeded hashing makes precomputed collisions infeasible; SipHash option documented | — |
| FAIL-STD-8 | performance cliff | A hot path misses its baseline | §6.2 benchmark run | Fix or written exception; never carried |
| FAIL-STD-9 | wrong code | Platform divergence (path separators, line endings, error kinds) | The suite on the four host targets | Normalize in Std, or document per item |
| FAIL-STD-10 | wrong code | An assembly kernel diverges from the portable path | Differential tests and `@oracle_shim` runs (INV-STD-19) | Fix the kernel; dispatch falls back to the portable path until fixed |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-STD-M0-1 | M0 | `std/BUDGET.toml` with the 25 intrinsics and 20 lang items of §3, their selector and member counts, and its repository check | The check fails when a test fixture adds a 26th intrinsic, a 21st lang item or an uncounted selector |
| DEL-STD-M0-2 | M0 | The naming-grammar lint rules as data (spellings, prefixes, the no-twins rule) | Lint unit tests over good and bad names |
| DEL-STD-M1-1 | M1 | The lang items L1–L6, L15 and L17–L19 expressed in the Zaken-0 toy IR used by the borrow and runtime prototypes | Prototypes run H1–H23 with these declarations; no extra compiler-known type was needed |
| DEL-STD-M2-1 | M2 | Std seed: `core` (L1–L11, L13 and L17, slices, `str` basics, integer methods) and the `fmt.Text` lang item L12 in `fmt`, checked by the front end and run by the interpreter | Corpus family `std/core` green under `run --interp` |
| DEL-STD-M2-2 | M2 | Lang-item resolution through Std's `.zki` (with RES) | A corpus case renaming a lang item's spelling still compiles; removing `@lang` gives a diagnostic; rerun at every milestone exit (REQ-STD-8) |
| DEL-STD-M2-3 | M2 | The co-evolution gate harness: `--feature-ceiling` over Std, and the same-change migration check | REQ-STD-8 runs at the M2 exit and at every later exit |
| DEL-STD-M3-1 | M3 | `mem` core (DEL-MEM-M3-1) and `collections` `List`/`Map` running on the interpreter's provenance heap | The dynamic oracle reports no violation on the Std tests; lattice cells using `List[str]` and `Arena` (H15, H17, H23) pass |
| DEL-STD-M4-1 | M4 | Layer 1 complete: `core mem collections text fmt io fs os test`, with the inline containers (MEM §4.4) | INV-STD-1..14 and INV-STD-18 green; every exported item has a run example; REQ-STD-9 |
| DEL-STD-M4-2 | M4 | Std precompiled and shipped in the toolchain cache | T14 ≤ 20 ms; REQ-STD-5 |
| DEL-STD-M4-3 | M4 | Flagship 1: bsum and wordfreq ported, with `FRICTION.md` | Output identical to Buk's bsum goldens; REQ-STD-26 and REQ-STD-30 measured and reported |
| DEL-STD-M4-4 | M4 | The public `std/task` surface needed by layer 1 (`scope` support, `Mutex`, `Blocking`, `Check`, `Shield`, `Scratch`) over the runtime of [10-runtime](10-runtime.md)'s M4 deliverables | Concurrency corpus family green natively |
| DEL-STD-M4-5 | M4 | The derivers for `Eq`, `Hash`, `Ordered`, `Copy`, `Debug` and `Default` in Std, over INT's M4 reflection and `quote` subset (D-57, D-182). `Eq`, `Hash` and `Ordered` share the skip attribute `eq.Skip` (D-173); `Debug` uses `debug.Skip`. Both live in `std/core/eq` and `std/core/debug` | `derive/` corpus family green; layer-1 types use `@derive` only after it is |
| DEL-STD-M4-6 | M4 | The graph flagship: a dependency-graph solver over 10⁶ nodes on `Pool`/`Handle` and `Arena` views, under load, with `FRICTION.md` (D-219) | Runs on four hosts; `Pool` stale-handle and arena-reset lattice cells green; REQ-MEM-20 reported |
| DEL-STD-M4-7 | M4 | The zero-heap and freestanding flagships (DEL-MEM-M4-3) | REQ-MEM-3, REQ-MEM-4 |
| DEL-STD-M5-1 | M5 | Layer 2: `task` (channels, `Select`, `RwLock`, `WaitGroup`, `Within`), `time` (Instant, Duration, clocks, dates), `net` (TCP, UDP, DNS, IP), `log`, `cli`, `encoding/json` | Flagship 2 serves 10K concurrent connections; JSON round trip through derive; the R11-9 acceptance programs (REQ-MEM-2) |
| DEL-STD-M5-2 | M5 | The `json.Serialize`/`json.Deserialize` and `cli.Args` derivers over the full reflection of M5 | JSON round trip through derive; `cli` corpus family |
| DEL-STD-M5-3 | M5 | Flagship 2 friction log; every M4 entry resolved or carried at most once; the layer-1 freeze at M5 entry | INV-STD-16; INV-STD-13 |
| DEL-STD-M6-1 | M6 | Layer 3: `net/http` (HTTP/1.1), `crypto`, `compress` (deflate, gzip, zstd decoding), `regex`, `math`, `time/zones` (embedded tzdb), `hash`, `encoding` (csv, toml, base64, hex) and the rest of §4.4 (D-218) | Flagship 3 runs; REQ-STD-37..41 measured |
| DEL-STD-M6-2 | M6 | The 10% baseline gate over §6.2 | INV-STD-17 green or written exceptions |
| DEL-STD-M6-3 | M6 | Std naming and design review of every exported item; `outline` and index token budgets | REQ-STD-6, REQ-STD-7 |
| DEL-STD-M7-1 | M7 | The 1.0 freeze of every exported Std item at M7 entry; generated Std documentation | `api diff` against M6 reviewed; AF-D1 |
| DEL-STD-M7-2 | M7 | Extended packages moved to their own repositories and versioned independently, including the post-1.0 packages of D-218 | The toolchain contains no extended package |

**Std modules by milestone and flagship:**

| Milestone | Modules | Flagships |
| --- | --- | --- |
| M2–M3 | Std seed: `core`, then `mem` and `collections` on the interpreter | none (interpreter corpus) |
| M4 | Layer 1 plus the runtime core of `task` | Flagship 1 (bsum, wordfreq), the graph flagship, the zero-heap flagship, the freestanding flagship |
| M5 | Layer 2; layer 1 frozen at entry | Flagship 2: a TCP service (an HTTP/1.1 static server) |
| M6 | Layer 3; layer 2 frozen at entry | Flagship 3: a tool people use (build tool, static site generator or the Zaken formatter in Zaken) |
| M7 | 1.0 freeze at entry; extended packages out of tree | Three flagships in production use |

**Estimated size** (R11-1). Lines are Zaken lines, **E**. Generated `std/os` bindings and assembly kernels are
excluded. **The rate is D:** Buk's Std grew from 66 lines at `0403ce367` (2026-08-26) to 9,167 lines in 39 files at
`5ee3fecec` (2026-10-09), and is unchanged at `3cf422e1c`. That is 9,101 net lines in 6.3 weeks, ≈ 1,450 lines per
lane-week (newline counts over `git ls-files lib | grep '\.buk$'`). "Lane-weeks" applies that rate to Zaken (**E**).

| Layer | Package | Lines (E) | Named algorithmic baselines |
| --- | --- | --- | --- |
| 1 | `core` (interfaces, scalar methods, slices, `str`, iterator adapters, `simd.Vec`, `unchecked`, `TotalF64`) | 8,000 | — |
| 1 | `fmt` (plans, sinks, `fmt.To`, integer and float formatting and parsing) | 3,500 | Ryu; Eisel–Lemire |
| 1 | `mem` (the roster of MEM §4.2) | 7,000 | mimalloc (for `GeneralPurpose`); bumpalo |
| 1 | `collections` (List, Map, Set, Deque, sort, search, the inline types) | 7,500 | pdqsort; SwissTable; indexmap |
| 1 | `text` (String, Words, Lines, Split, ASCII, UTF-8 and UTF-16, `InlineString`, `SmallString`) | 4,000 | simdutf |
| 1 | `io`, `fs`, `os` | 8,300 | Rust `std::io` and `std::fs` |
| 1 | `test` (runner, expect, prop, bench, snapshot, `EachFailure`) | 3,000 | Go `testing`; Zig `checkAllAllocationFailures` |
| 2 | `task` public surface; the runtime (RT's estimate in 10-runtime) | 3,500 + 8,000 | Go runtime; Tokio |
| 2 | `time`, `net`, `log`, `cli` | 9,500 | Go `net`; Rust `clap` |
| 2 | `encoding/json`, `hash`, `meta`/`build` helpers | 7,500 | serde_json; foldhash; SipHash |
| 3 | `net/http` (HTTP/1.1 client and server, `url`) | 5,000 | Go `net/http` |
| 3 | `crypto` (§4.4) | 6,000 | RustCrypto `sha2`, `blake3`, `chacha20poly1305`, `ed25519-dalek` |
| 3 | `compress` (deflate and gzip both ways, zstd decoding) | 5,500 | zlib-ng; libzstd |
| 3 | `regex` | 7,000 | Rust `regex` |
| 3 | `math` (big integers, rationals, statistics, linear algebra) | 6,000 | Go `math/big`; `num-bigint` |
| 3 | `time/zones`, the rest of `encoding`, `collections`, `text` and `fs`, public `ffi` | 13,500 | `csv`, `toml`, `base64` crates; Rust `BTreeMap`; ICU4X segmenter |
| | **Total** | **≈ 116,000** | ≈ 80 lane-weeks at the Buk rate |

- **Layers:** layer 1 ≈ 41K, layer 2 ≈ 28.5K, layer 3 ≈ 46.5K.
- **Per-container functions (D-100).** With no higher-kinded types, direct `Map`, `Filter`, `AndThen` and `OrElse`
  exist only on `Option`, `Result` and `List` ([06-types](../06-types.md) §6.6), ≈ 400 lines (**E**) inside `core`
  and `collections`; every other container reaches them through its iterator.
- **Removed by D-218:** TLS (≈ 12K), HTTP/2 (≈ 6K), zstd encoding (≈ 4K), Unicode normalization (≈ 2K plus tables),
  AES-GCM and X25519 (≈ 1.5K), together ≈ 25K.
- **Added in layer 1:** the allocator roster and the stack-first types, ≈ 9K.
- **If the budget forces a choice**, the roster stays (owner directive OD-6). Layer-3 breadth gives way in this order:
  `math` linear algebra, `time/zones`, then `regex`'s compile-time patterns.

## 10. Tests

- **Corpus families:**
  - `std/<module>/`: run cases per exported item, beyond doc examples;
  - `std/fail/`: misuse diagnostics (arena reset while borrowed, ZK0180; `Map` iteration with mutation, H3 and H10c);
  - `std/numeric/`: §7.8;
  - the MEM families of [16-memory-control](16-memory-control.md) §10.
- **Lattice axes** ([13-testing](13-testing.md) §7.3.1):
  - Std containers are the `holder` axis values `list`, `map`, `pool`, `arena` and `inline`;
  - `Cell`/`RefCell`/`Mutex` are the interior-mutability axis;
  - the cancellation family TEST-L5 covers every blocking operation.
- **Oracle:** all Std tests run under the interpreter's checking mode (TEST-O1) at M3 and every milestone after, with
  the `mem.Test` root.
- **Property tests:**
  - the `Map` order contract;
  - `Sort` versus a reference sort;
  - UTF-8 round trips;
  - floats: `ParseFloat(Format(x))` gives back the bits of `x` for every finite `f64` sample, and parsing matches a
    reference big-decimal parser on random and adversarial inputs (long mantissas, halfway cases);
  - integers: `Parse(Format(n)) == n` over the full range of every width, and `Overflow` exactly outside it;
  - `TotalF64` order versus the IEEE totalOrder definition.
- **Fail injection:** `test.EachFailure` over every allocating export (REQ-STD-9).
- **Benchmarks:** §6.2 rows, plus scenarios E0, E2 and E4 on programs importing Std. Std edits must re-check only their
  importers' reading bodies.

## 11. Review checklist

1. Does every new exported name follow the naming grammar (no `Try` twins) and have one owner?
2. Does every allocating function take a typed `in` slot or use a container's `A`, and declare `fails A.Failure`?
3. Does every blocking operation's error type have an `@cancellation` case, and is the check on entry and on wake?
4. Is the generic code a thin shell over a non-generic core?
5. Does each `unsafe` block state a reason that a reviewer can check against the code, and does the module have Tier 3
   review?
6. Does the change use a feature above the ceiling?
7. Does it touch `BUDGET.toml`, a selector or a lang-item member? Then it is an amendment (§7.6 rule 6), and §3.5's
   totals change in the same edit.
8. Does it change a frozen export? Then `api diff` output and a migration are attached.
9. Do hot-path changes include the baseline run?
10. Are platform differences documented on the item?
11. Are `@noalloc`/`@no_panic` declared where D-215 requires them?

## 12. Open items

None (D-89). The first drafts' open items are closed:
- O-1 (the 05 intrinsic table) and O-2 (the lang-item tables of 04 and 05) are adopted in 05 §4.8.4–§4.8.5 and 04 §4.
- O-3 (`First`) is D-73.
- O-4 is D-71.
- O-5 (`Display` and `Debug` placement): both are in `core` (§4.1), and 10 §10.2 says so.
- O-6 (`MulWide`) follows D-74's pre-approved fallback (§3.3).
- O-7 (the name of D-38's type) is D-72's `text.StaticOrString`, with the generic `Cow[str]` of D-38.
