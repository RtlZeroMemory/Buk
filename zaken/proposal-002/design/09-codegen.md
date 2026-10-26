# Zaken engineering design: monomorphization, ABI, backends, linking

ID prefix: **CG**. Status: design for review. Nothing here is implemented, and
no number in this document is a measurement. Budgets are labelled **D**
(derived), **E** (extrapolated) or **U** (unanchored), as in
[../12-performance.md](../12-performance.md).

This document specifies stages S8 (instantiate), S9 (codegen) and S10 (link)
of [00-architecture](00-architecture.md) §3: how checked MIR
([05-mir](05-mir.md)) becomes instances, objects and an executable, how fast
that must be, and how good the generated code must be.

## 1. Purpose and scope

In scope:
- **Monomorphization**: instance keys, demand-driven collection, build-wide
  deduplication, per-instance properties and the specialization of MIR.
- **Layout and ABI**: the Zaken ABI, the platform C ABI for `@repr(C)` and
  `extern`, by-reference passing of dependency sources, the fallible-call
  convention, error-set values, dynamic interface values.
- **Backends**: Cranelift for debug builds; LLVM, through its C API, for release
  builds; the three MIR passes permitted before LLVM.
- **Partitions and caching**: stable partitions, COMDAT instance partitions,
  the object cache.
- **Linking**: lld-link, mold or ld.lld, ld64.lld; the relink-only edit path.
- **Debug information**: line tables by default as a separate per-file product;
  full DWARF or PDB on request.
- **FFI**: `extern` declarations, `captures errno`/`LastError`, callbacks.
- **Runtime support**: stack probes and the runtime intrinsics (stack start and
  switch, thread slot, probe interval).
- **Budgets**: T4, T5, T7, T8 and T14 decomposed per stage; generated-code
  quality targets.

**Non-goals:**
- In-place binary patching (D-Q25: relink only for 1.0).
- A custom code generator for release (00 §1).
- Cross-compilation beyond the three host targets (00 §1).
- Semantic decisions. Code generation never accepts or rejects a program; a
  rejected construct reaching it is an internal error (INV-X-7).
- MIR optimization in debug builds (00 §7).
- Variadic C functions and C++ interoperability in 1.0.

## 2. Owner

| Module | Contents | Review tier |
| --- | --- | --- |
| `zaken_mir::mono` | Instance keys, the collector, `InstanceMir`, the instance-properties cache, the three release MIR passes (`mono::opt`) | 1 reviewer |
| `zaken_codegen::abi` | ABI lowering (Zaken and C classifiers for the three targets), the per-instance layout cache | **3 reviewers** (ABI is soundness-critical: a mismatch is wrong code) |
| `zaken_codegen::part` | Partitioning, object keys, symbol mangling | 1 reviewer |
| `zaken_codegen::clif` | Cranelift backend (`CodegenOps` implementation) | 1 reviewer |
| `zaken_codegen::llvm` | LLVM backend over the C API (`CodegenOps` implementation); `llvm::sys` is the only `unsafe` FFI wrapper | 1 reviewer; `llvm::sys` 3 |
| `zaken_codegen::debuginfo` | Relative line maps, per-file line objects, full DWARF/CodeView | 1 reviewer |
| `zaken_codegen::link` | Linker discovery, response files, invocation, the entry point | 1 reviewer |
| `zaken_codegen/rt/<target>.s` | The stack-switch routines, assembled at toolchain build | **3 reviewers** (runtime, 00 §10) |

The layout **algorithm** is specified in §7.3; it is implemented in
`zaken_sema::layout` (D-56, open item 3), and `abi` keeps the per-instance
cache and all ABI lowering.

## 3. Interfaces

### 3.1 Functions

```rust
// zaken_mir::mono (S8)
pub fn collect(roots: &[InstanceRef], q: &dyn MirQuery, props: &dyn PropsReader, cfg: &MonoConfig)
    -> Result<InstanceSet, MonoError>;                   // MonoError: depth limit (ZK0801)
pub fn instance_mir(inst: InstanceId, set: &InstanceSet, q: &dyn MirQuery) -> InstanceMir;
pub fn optimize(m: &InstanceMir, q: &dyn MirQuery) -> MirBody;   // release only: materializes, phase = Optimized

// zaken_codegen (S9)
pub fn partition(set: &InstanceSet, pkgs: &PackageIndex, prev: &PartitionPlan) -> PartitionPlan;
pub fn emit(part: &Partition, backend: Backend, opts: &CodegenOptions, q: &dyn CodegenQuery) -> EmittedObject;
pub fn line_object(file: FileId, maps: &[FuncLineMap], lines: &LineStarts, target: Target) -> EmittedObject;

// zaken_codegen::link (S10)
pub fn link(inputs: &LinkInputs, linker: &LinkerSpec) -> Result<PathBuf, LinkError>;

pub enum Backend { Cranelift, Llvm { opt: OptLevel, lto: LtoMode } }
pub struct EmittedObject { pub key: Hash128, pub bytes: CacheRef, pub line_maps: Vec<FuncLineMap> }
```

### 3.2 Facts produced and read

| Fact | Role | Notes |
| --- | --- | --- |
| `InstanceSet` (instances, keys, partition members) | **Produced** by `mono` | Deterministic set; ordering by `InstanceHash` |
| `InstanceProps` cache | **Produced** by `mono` (the pure function's owner: open item 1) | Read by `abi`, `part`, the backends |
| `Layout` of every instance | **Produced** by `zaken_sema::layout` (00 §5, D-56); cached per instance by `abi` | Read by S3 (`.zki`), S7, S8 and S9 |
| Objects, line objects, executable | **Produced** by `codegen`, `link` | Content-keyed products (INV-X-2) |
| Elaborated MIR | Read (S6 `drops`) | Codegen never reads Built MIR |
| Signatures, `TypeProps`, lang items | Read (S3, 12-std) | ABI decisions read only signatures and types (04 §4.2) |
| Catalog rows | Read | Through the generated `CodegenOps` trait (INV-MIR-13) |
| Span side tables | Read only by `debuginfo` | Never by code emission (INV-X-6) |

## 4. Data structures

```rust
// zaken_mir::mono
pub struct InstanceKey {                 // canonical, position-free
    pub item: StableItemHash,            // the item's api-level identity
    pub tys: Range<u32>,                 // normalized type arguments: aliases resolved, error sets flattened and sorted
    pub consts: Range<u32>,              // const arguments, canonically encoded
}
pub struct InstanceHash(pub [u8; 16]);   // BLAKE3 of the canonical InstanceKey encoding
pub struct InstanceSet {
    pub instances: IdxVec<InstanceId, Instance>,   // sorted by InstanceHash; InstanceId is the sorted index
    pub by_hash: SortedMap<InstanceHash, InstanceId>,
}
pub struct Instance {
    pub key: InstanceKey,
    pub hash: InstanceHash,
    pub kind: InstanceKind,              // Fn | DropGlue(TypeId) | Vtable(TypeId, IfaceId) | ClosureBody | SpawnEntry
    pub body: Option<MirHash>,           // Elaborated MIR of the generic body (None for synthesized glue)
    pub home: Home,                      // Package(PkgId) for non-generic items; Shared for generic instances
}
pub struct InstanceMir {                  // NOT a copy of the body (00 §4)
    pub base: MirHandle,                 // Elaborated generic MIR, shared
    pub subst: SubstId,                  // interned type and const substitution
    pub elided_drops: BitSet,            // Drop/DropIf statements whose type does not need drop here
    pub elided_masks: BitSet,            // CancelMask pairs left empty
    pub folded: Range<u32>,              // TypeQuery / TypeParamConst folds: (stmt, constant)
}

// zaken_sema::layout (Layout, D-56); zaken_codegen::abi (AbiSig and the per-instance cache)
pub struct Layout { pub size: u64, pub align: u32, pub fields: Range<u32>, pub variants: VariantsLayout, pub niche: Option<Niche> }
pub enum VariantsLayout { Single, Tagged { tag: ScalarTy, tag_offset: u32, cases: Range<u32> }, Niche { dataful: CaseIdx, niche: Niche } }
pub struct AbiSig {                       // a signature lowered to scalars and pointers
    pub params: Range<u32>,               // AbiParam: Scalar(ty) | Ptr { readonly, noalias, nocapture } | SRet | ErrSlot
    pub ret: AbiRet,                      // Void | Scalar(ty) | Status (fallible)
    pub conv: CallConv,                   // Zaken (= platform C convention over lowered params) | C
}

// zaken_codegen::part
pub struct PartitionKey { pub space: Space, pub bucket: u16 }   // Space = Package(PkgId) | Instances
pub struct PartitionPlan { pub buckets: SortedMap<Space, u16> } // bucket count per space (power of two)
pub struct Partition { pub key: PartitionKey, pub members: Range<u32> } // sorted by InstanceHash
pub struct ObjectKeyInputs {             // hashed into EmittedObject::key
    pub members: Vec<(InstanceHash, MirHash)>,
    pub inlined: Vec<MirHash>,           // release: bodies inlined by mono::opt (read-set)
    pub layouts_read: Vec<Hash128>,
    pub options_read: OptionsHash,       // only the options this partition's emission reads
    pub line_starts: Option<Hash128>,    // PE/COFF and Mach-O only: line-start hashes of the members' files (§7.10)
    pub backend: BackendId,              // backend name, version, target triple
}

// zaken_codegen::debuginfo
pub struct FuncLineMap { pub symbol: SymbolId, pub rows: Range<u32> } // rows: (code offset, line relative to the function's first line, column)
```

**Symbols.** `zk$<package>$<module>$<item>$<h>` where `<h>` is the first 16
base32 characters of the `InstanceHash`. Symbols are deterministic, position
free and readable in a debugger; the debug-info side table maps them to the
full instance name (`List[String].Push`).

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-CG-1 | **No semantic decisions.** Code generation accepts every elaborated, analysed MIR body and rejects none; a construct it cannot emit is an internal error with a regression test. | Fuzzed corpus through both backends; INV-X-7 |
| INV-CG-2 | **One ABI lowering.** Both backends obtain every function's `AbiSig` and every type's `Layout` from `abi`; neither computes one itself. A Cranelift object and an LLVM object for the same target link and interoperate. | Architecture test; mixed-backend test (debug user code against release-compiled Std) |
| INV-CG-3 | **ABI from signatures only.** Passing modes, by-value vs by-reference choices and attributes depend only on the callee's signature and argument types, never on its body (04 §4.2). | Architecture test: `abi` reads no `MirBody`; E2 test: a body edit that changes what a function returns a view of re-emits no caller object |
| INV-CG-4 | **Instances are deduplicated build-wide.** One instance key yields one emitted body per build; across precompiled Std and the user build, duplicates are COMDAT/`linkonce_odr` and the linker keeps one. | `zaken query instances` count equals distinct keys; link map check |
| INV-CG-5 | **Stable placement.** An instance's partition depends only on its own hash and the plan's bucket count for its space; a non-generic item's partition depends only on its package, its item hash and that count. Adding or changing an unrelated item never moves it, except when the bucket count changes (§7.4). | Partition-stability test over E2–E13 |
| INV-CG-6 | **Objects are keyed by what they read** (INV-X-2): member body hashes, substitutions, inlined bodies, layouts read, options read, backend identity. | Key-completeness test (mutate each input, the key changes); E7 (an unread option toggle re-emits nothing) |
| INV-CG-7 | **On targets with separate line objects (ELF from M4; PE/COFF and Mach-O only if the open item 6 spike succeeds), code objects contain no absolute source positions** under the default line-table setting; line information lives in per-file line objects (§7.10). On the other targets, absolute lines enter only the code objects' line rows and their keys, never code. | E1 on ELF: 0 code objects emitted for a line insertion; byte comparison of objects before and after. Elsewhere: E1 re-emits only the touched file's partitions, and their `.text` bytes are unchanged |
| INV-CG-8 | **Determinism** (INV-X-1): objects, line objects and the linker response file are byte-identical across runs and thread counts. Member order, symbol order and section order are sorted by hash or key. | Double-run test; randomized-thread-count test |
| INV-CG-9 | **Error capture is atomic with the foreign call** (INV-MIR-11): the platform `errno`/`GetLastError` read is emitted immediately after the call returns, in the same machine basic block, with no Zaken call or switch point between. | Disassembly test per target; FFI corpus case with an `errno`-clobbering drop |
| INV-CG-10 | **Probes cover every large frame.** Every function whose frame exceeds the target's stack-probe interval touches each page of its frame in order; task stacks have a guard region of at least that interval. | Per-backend test: a function with a 64 KiB frame on a fresh task stack faults in the guard page, never past it |
| INV-CG-11 | **The fallible-call convention is total.** Every call with a `FailEdge` tests the returned status and branches; every `Fail` terminator writes the error slot and returns a non-zero status; `fails Never` functions have neither. | ABI conformance tests; differential tests |
| INV-CG-12 | **Interior mutability blocks aliasing assumptions.** No pointer parameter or load whose pointee type contains the lang item `Interior` is marked `readonly` or `noalias` for the parts that contain it. | IR-attribute test on `Cell`, `Mutex` and scope-state signatures |
| INV-CG-13 | **The three release MIR passes preserve MIR invariants** and observable behaviour. | `verify` on `Optimized` MIR; differential tests interpreter vs release |
| INV-CG-14 | **C layout is exact.** `@repr(C)` types and `extern` signatures match the platform C compiler's layout and calling convention bit for bit. | ABI conformance suite against clang on each target (§10) |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-CG-1 | **T4**: cold debug build to a runnable binary, 100K lines, 8 cores ≤ 2 s. Stage budget **E**: front end ≤ 0.35 s (T2), mono ≤ 0.05 s, Cranelift emission ≤ 1.2 s wall, cache writes ≤ 0.1 s, link ≤ 0.3 s. Emission therefore needs ≥ 10.5K source lines/s per core, or ≈ 15K lines/s/core counting Std instances and glue at 1.5×. | Benchmark harness, `--timings`; gated at the M4 exit |
| REQ-CG-2 | **T7**: private-function edit to a runnable binary ≤ 500 ms p50 through the daemon, by relinking. Budget **E**: S4–S6 for one body ≤ 10 ms, mono delta ≤ 5 ms, one partition emitted ≤ 30 ms, line objects ≤ 5 ms, link ≤ 350 ms, scheduling and cache ≤ 100 ms. | E2 on the 100K-line generated programs; gated at M4 |
| REQ-CG-3 | **T8**: the same edit through a cold CLI ≤ 1 s. Budget **E**: process start ≤ 20 ms, query-graph load ≤ 300 ms, then REQ-CG-2. | Gated at M4 |
| REQ-CG-4 | **T5**: cold release build, 100K lines ≤ 30 s. Budget **E**: front end ≤ 0.35 s, MIR passes ≤ 1 s, LLVM O2 ≤ 26 s wall on 8 cores, link ≤ 2 s. Functions above 50K MIR statements are optimized at O1 (FAIL-CG-7). | Gated at M6 |
| REQ-CG-5 | **T14**: Std import overhead ≤ 20 ms. Std is shipped precompiled (objects, `.zki`, inline MIR); a program never compiles Std's non-generic code. | Gated at M4: a hello-world build vs an empty-Std build |
| REQ-CG-6 | **Work counts (12 §12.5):** E0 emits 0 code objects; E1 emits 0 code objects where the target supports separate line objects (ELF; §7.10) and only the touched file's partitions elsewhere; E2 emits exactly 1 code object; E3 emits 1 plus those of compile-time evaluations' dependents; E4 emits the partitions containing the edited generic's instances; E5a re-emits importers' objects without re-checking them; E7 emits only objects whose emission read the toggled option. | Benchmark invariants, gated from M4 |
| REQ-CG-7 | **Generated-code quality**: Std hot paths in release builds within 10% of the named Rust or C baseline (10 §10.3: pdqsort, SwissTable, foldhash, Ryu/Eisel–Lemire, futex locks, B-tree), or a written exception. | Std benchmark suite, gated at M6 |
| REQ-CG-8 | Release code with overflow and bounds checks on: the flagship programs' inner loops within 3% of the same code with checks off after LLVM optimization, or a written redesign follows (D-Q9 keeps traps; `std/core/unchecked` serves audited loops). | D-Q9 measurement at M4 (debug) and M6 (release) |
| REQ-CG-9 | Debug code runs within 5× of release code on the benchmark suite. **U**. | Benchmark suite, reported from M4; a warning, not a gate |
| REQ-CG-10 | Large constants (the 4,096-element array literal) are emitted as one data blob, never as per-element stores; emission time is linear in data size. | Pathology fixture: ≤ 5 ms in either backend |
| REQ-CG-11 | Peak memory of S8–S10 for a 100K-line program ≤ 512 MiB above the front end. **U**. | Benchmark harness |
| REQ-CG-12 | Layout-shape sharing (D-Q15) ships only if it saves ≥ 20% of debug codegen time on the benchmark suite. | D-Q15 prototype at M4 |

## 7. Algorithms

### 7.1 Instance collection (S8)

**Roots:** the lang item `RuntimeStart` and `Main` for executables; `test`
blocks for test builds; every exported non-generic function and every
exported callback for library artifacts (Std's precompiled build).

**Walk.** A parallel worklist over instances. For each instance, the
collector reads its Elaborated MIR through the substitution and adds:
- `Callee::Direct` instances and `ConstValue::FnRef` targets;
- drop glue for every `Drop`/`DropIf` whose type needs drop in this instance;
- for each `MakeDyn`, the vtable instance (concrete type, interface): the drop
  glue and every interface method;
- lambda bodies (`Closure`) and spawn entries (`Spawn`, `SpawnOwned`);
- the `Panic`, `CancelMask` and `Scope` lang-item functions the body's
  operations lower to (error-return traces are a store through the
  `ThreadSlot` trace-ring word, not a lang-item call; 05 §7.8).

Deduplication uses a sharded concurrent map keyed by `InstanceHash`. The
resulting **set** is deterministic; `InstanceId`s are assigned after the walk
by sorting on the hash, so thread scheduling never reaches a product
(INV-CG-8).

**Substitution.** Type arguments are normalized before hashing: aliases
resolved, error sets flattened and sorted, `E = Never` removed (which deletes
the failure edge, 05 §5.5). `InstanceMir` records, without copying the body:
drops whose type does not need drop in this instance, mask pairs left empty,
and folds of `TypeQuery` and `TypeParamConst` (05 INV-MIR-16).

**Depth limit.** Instantiation depth ≤ 64 (polymorphic recursion such as
`F[T]` calling `F[List[T]]`). Beyond it: ZK0801, naming the chain. The limit
is a compile-time budget, not a semantic rule; it is listed in the budgets of
INV-X-9.

Complexity: O(instances + Σ call sites); each body is read once per instance
but never copied in debug builds.

**Rejected:** collecting per package (Rust's model): it duplicates instances
across packages, the cost matklad measured (12 §12.2 lever 4).

### 7.2 Instance properties

Needs-drop, must-finish, `local`, kind and layout of a generic instance are a
pure function of declared `TypeProps` and the type arguments (00 §5). `mono`
memoizes the function per normalized type in a build-wide cache. Where the
function's code lives is open item 1.

### 7.3 Layout and ABI

**Layout rules** (the algorithm; one implementation, `zaken_sema::layout`, D-56):
1. Scalars: natural size and alignment; `bool` is one byte (0 or 1); `rune`
   is a `u32`; `int` is `i64`.
2. Structs without `@repr(C)`: fields sorted by descending alignment, ties in
   declaration order; size rounded up to alignment. The order is stable for a
   given field list, so it is a function of the type definition.
3. `@repr(C)` structs: declaration order, platform C rules (INV-CG-14).
4. Enums: a tag of the smallest unsigned width that holds the case count,
   then payloads overlapped at the first offset that satisfies every payload's
   alignment. **Niche layout**: when exactly one case has a payload and that
   payload has enough invalid values (a non-null pointer, a `bool`, an enum tag
   with spare values, a `rune` above U+10FFFF), the other cases are encoded in
   those values and there is no tag. `?view T`, `?str`, `?Handle[T]` and
   `?Box[T]` are therefore one pointer or one slice wide (06 §6.1).
5. Fixed arrays `[N]T`: `N × stride(T)`.
6. Views: `view T` and `change T` are one pointer; `[]T`, `change []T` and
   `str` are (pointer, `int` length); `any I` is (data pointer, vtable
   pointer); a borrowing function value `(A) => R` is (code pointer,
   environment pointer into the creating frame).
7. Owned function values `take (A) => R`: open item 4.
8. Error-set values: `{ tag: u32, payload }` with the stable member tags of
   05 §7.3; an empty set has no representation.
9. Vtables: `[drop glue, size, align, methods in interface declaration
   order]`, emitted as read-only data in the instance partition of the
   (type, interface) pair.

**The Zaken ABI.** To let Cranelift-compiled user code call LLVM-compiled Std
code (INV-CG-2), the Zaken ABI is the **platform C calling convention applied
to a lowered signature** of scalars and pointers. Lowering rules, decided from
the signature alone (INV-CG-3; 04 §4.2, §4.3):

| Parameter | Lowered as |
| --- | --- |
| Look, type that is a **dependency source** of the result (a view-kind parameter, an owned parameter in the result's `from` set or default dependency, a function value under rule F, a scalar receiver of a method that returns a view of it) | Pointer: `readonly`, `noalias`, `nocapture` unless the type contains `Interior` (INV-CG-12) |
| Look, Copy type ≤ 2 words, not a source | By value, split into at most two scalar parameters |
| Look, any other type | Pointer: `readonly`, `noalias`, `nocapture` unless it contains `Interior` |
| `change` | Pointer: `noalias` (the access is exclusive) |
| `take`, ≤ 2 words | By value, split into scalars |
| `take`, larger | Pointer to a caller-owned temporary that the callee owns from entry: the callee drops it; the caller treats it as moved |
| Allocator (`in alloc`) | The allocator view's two words |

| Result | Lowered as |
| --- | --- |
| `void`, not fallible | No return value |
| One scalar, not fallible | Returned in the register |
| Anything else, not fallible | `SRet` pointer as the first parameter |
| Fallible (`fails E`, `E ≠ Never`) | Returns a status word (0 = success); the success value, if not `void`, through an `SRet` pointer; the error value through a trailing `ErrSlot` pointer into the caller's frame |

The fallible convention costs one test and branch per call on the success
path. Release builds recover most of the rest: LLVM promotes the `SRet` of
internal functions within a partition and inlines across it.

**Rejected:** returning `{value, status}` aggregates. Aggregate returns are
classified differently on Win64, SysV and AAPCS64, and Cranelift's
multi-value returns do not follow every platform's C rules, which would break
INV-CG-2. **Rejected:** a Zig-style error union returned by value, for the same
reason and because it widens every successful return by the largest error.

**The C ABI** (`@repr(C)`, `extern`, callbacks) is implemented by four
classifiers in `abi::c`: x86_64 SysV, x86_64 Windows, AArch64 AAPCS64 (Linux)
and AArch64 Apple. They decide register or memory passing of aggregates exactly
as clang does. Both backends consume the classifier's output; neither relies on
the backend's own C ABI lowering (LLVM's C API offers none for aggregates).

**Dynamic dispatch.** `Callee::Dyn { slot }` loads the method pointer at
`vtable + 3 + slot` words and calls it with the data pointer as the receiver.

### 7.4 Partitions

Two partition spaces:
- **Package space** for non-generic items: partition = (package, bucket), where
  the bucket is the top bits of the item's stable hash.
- **Instance space** for generic instances, drop glue and vtables, build-wide:
  partition = (instances, bucket of the `InstanceHash`). Instance symbols are
  emitted as COMDAT (`any` selection) and `linkonce_odr`, so an instance
  emitted both in precompiled Std and in the user build is kept once by the
  linker (INV-CG-4).

**Bucket counts.** Each space has a power-of-two count `B`, chosen as the
power of two nearest to members / 32 and changed only when members / B leaves
the band [8, 128] (hysteresis by a factor of 4 each way). Adding or removing
one function therefore never changes `B` unless the space grows or shrinks by
at least 4×; when it does, every partition of that space is re-emitted once,
and the counter `codegen.repartitions` records it. Debug partitions average
32 members (≈ 30 ms of Cranelift work at REQ-CG-1's rate; **E**). Release
uses the same keys with `B` divided by 8, because LLVM's per-module overhead
and intra-module inlining favour larger modules.

E2 is satisfied by construction: a private body edit changes one member hash,
so exactly the one partition containing it gets a new key (REQ-CG-6).

**Rejected:** one object per function (minimal re-emission, but tens of
thousands of objects make linking and the cache slower, and it defeats
intra-partition inlining in release); partitions by module (a large module
re-emits wholesale on every edit).

### 7.5 Cranelift (debug backend)

- One Cranelift `ObjectModule` per partition; functions within it are compiled
  in parallel on the work pool and then written in member order.
- Settings: `opt_level = none`; the fastest register allocator Cranelift
  offers (the choice is measured against T4 at M4); stack probes inline
  (§7.8); the Cranelift IR verifier only in debug builds of the compiler.
- The `CodegenOps` implementation maps each catalog row to Cranelift
  instructions; trapping arithmetic uses the overflow-flag forms followed by a
  branch to a shared per-function panic block per `PanicKind`.
- `Check` statements become a compare and a branch to the panic block; the
  panic block calls the `Panic` lang item with the kind and a location index
  (resolved through the line tables, so the code bytes stay position-free).
- Line information: Cranelift's source locations are set to the **relative**
  line of each MIR statement; `debuginfo` turns them into a `FuncLineMap`.

T4 assumes a backend 8–24× faster than LLVM -O0 (12 §12.5). If Cranelift
misses REQ-CG-1 at M4, **the backend changes, not the target** (12 §12.5): the
options, in order, are Cranelift tuning, a TPDE-class LLVM-based fast path,
then an owned backend (11 §11.2). The decision is a design amendment to this
section.

### 7.6 LLVM (release backend) and the MIR passes

**MIR passes before LLVM** (release only, 00 §7), each producing `Optimized`
MIR that passes `verify`:
1. **Tiny-function inlining**: callees of ≤ 16 MIR statements, without loops
   or failure edges, inlined at `Direct` call sites, including across packages
   (Std ships the inline-candidate MIR of its non-generic functions as a
   release-only artifact keyed by Std's hash; it is not part of `.zki` `api`,
   09 §9.4). The inlined bodies' hashes enter the object key (INV-CG-6).
2. **Dead-drop removal**: drops and drop flags made constant by inlining and
   instantiation, and the `CancelMask` pairs they leave empty.
3. **Copy simplification**: forwarding of `UseMove`/`UseCopy` chains through
   temporaries and destination propagation into `Assign` targets.

**Rejected passes:** GVN, LICM, SROA and every other LLVM-equivalent pass;
they duplicate LLVM's work and add MIR invariants to maintain.

**LLVM through the C API.** One `LLVMContext` and one module per partition,
built with the `LLVMBuild*` API by the `CodegenOps` implementation;
`LLVMRunPasses(module, "default<O2>", tm, opts)`; the object is written to a
memory buffer with `LLVMTargetMachineEmitToMemoryBuffer`. One pinned LLVM major
version per toolchain release. `llvm::sys` is the only `unsafe` wrapper,
≤ 3,000 lines. Attributes come from `AbiSig` (`noalias`, `readonly`,
`nocapture`, `nonnull`, `dereferenceable`) and from catalog rows (`nsw`/`nuw`
are never set on trapping arithmetic; the trap is an explicit
`llvm.*.with.overflow` plus branch, which LLVM removes when ranges are known).

**LTO.** Off by default; `--lto thin` enables ThinLTO through the C LTO API
(`llvm-c/lto.h`). The default keeps T5 within budget and matches Rust's
release default (no LTO, several codegen units), which is the baseline of
REQ-CG-7.

### 7.7 Object cache

Objects are content-addressed by `EmittedObject.key` (the hash of
`ObjectKeyInputs`) in the persisted cache of
[01-driver-query-cache](01-driver-query-cache.md). A partition whose key is
unchanged is not emitted (early cutoff). Std's precompiled objects are cache
entries installed with the toolchain (REQ-CG-5). The cache records, per key,
the `FuncLineMap`s of its members, which `debuginfo` needs without
re-emitting.

### 7.8 Stack probes and runtime intrinsics

**Probes.** Every function whose frame exceeds the target's stack-probe
interval (4 KiB on all three targets) probes each page of its frame in order before using it
(INV-CG-10): LLVM `"probe-stack"="inline-asm"` on ELF and Mach-O and the
platform `__chkstk` on Windows; Cranelift's inline probe strategy. Smaller
frames need no probe: the next push or call lands in the guard page. The
runtime allocates guard regions of at least that interval. The interval is a
**target constant**, not an intrinsic: Std reads it at compile time through
`MetaQuery` (`const Guard = build.Target.StackProbeInterval()`,
[12-std](12-std.md) §3.3).

**Stack switch.** `StackStart` and `StackSwitch` lower to C-ABI calls of two
routines per target, written as assembly in `zaken_codegen/rt/<target>.s`,
assembled at toolchain build by LLVM's integrated assembler and shipped as one
object with Std. They save and restore the callee-saved general registers, the
callee-saved vector registers (XMM6–XMM15 on Win64, the low halves of V8–V15
on AArch64) and the stack pointer. On Windows, `StackSwitch` also saves and
restores the TEB's `StackBase`, `StackLimit` and `DeallocationStack` fields,
so `__chkstk` and guard-page handling work on task stacks; that this is
reliable is verified in the runtime prototype (07 §7.8). Cranelift has no
inline assembly, which is why the routines are a shipped object rather than
emitted code.

**Thread slot.** `ThreadSlot` Get/Set access one static thread-local pointer
in the runtime object (initial-exec TLS on ELF, the TLS directory on Windows,
`__thread` on Mach-O); release builds inline the access, debug builds call
two shipped accessor routines.

**Entry.** Executables get a platform entry (`main`, or `wmain` on Windows)
that calls the lang item `RuntimeStart` with `Main`'s instance. Freestanding
builds (`--runtime none`) emit no entry; the program supplies one.

### 7.9 Linking

| Target | Linker | Notes |
| --- | --- | --- |
| x86_64 Windows | bundled `lld-link` | `/DEBUG:GHASH` when line tables are requested, which speeds PDB merging |
| x86_64 and aarch64 Linux | `mold` if installed, else bundled `ld.lld` | dynamic glibc by default |
| aarch64 macOS | bundled `ld64.lld` | system `ld` as a fallback |

- Inputs, in a response file sorted by partition key: package objects,
  instance objects, line objects, Std's object archive, the runtime routine
  object, native objects from the build program
  ([../09-modules-build.md](../09-modules-build.md)), platform libraries.
- **Relink only.** Every edit relinks the full input list; there is no
  incremental linking and no in-place patching (D-Q25). REQ-CG-2 budgets 350 ms
  for the link of a 100K-line program, which assumes mold- or lld-class
  throughput (12 §12.2 lever 8; **E**).
- The linker's own diagnostics (undefined symbols from `extern`, duplicate
  strong symbols) are mapped to DIAG diagnostics with the declaring span;
  nothing is printed raw.

### 7.10 Debug information

**Default: line tables only.** For each function, emission records a
`FuncLineMap` of (code offset, line relative to the function's first line,
column). How the absolute tables reach the executable depends on what each
target's linker and debuggers accept:

- **ELF (Linux): a separate per-file line object.** Code objects contain no
  absolute lines (INV-CG-7). For each source file, `line_object` combines its
  functions' maps with the file's current line starts and emits a small object
  holding a `.debug_line` program (sequences start with `DW_LNE_set_address`
  relocated against each function symbol) **and** a `.debug_info` compile unit
  with `DW_AT_stmt_list` and relocated `DW_AT_ranges` plus one subprogram DIE
  per function (relocated `low_pc`/`high_pc`, `decl_line`), because gdb and
  lldb find line programs only through a compile unit. The line object's key is
  (the file's line-start hash, the hashes of its functions' line maps). A line
  inserted above a function re-emits **0 code objects** and **1 line object**.
- **PE/COFF (Windows) and Mach-O (macOS): line information stays in the code
  objects** until the M4 spike (open item 6) shows otherwise. A PDB attributes
  line subsections to the module that owns the code's section contribution, so
  CodeView lines in a different object may be ignored; on macOS, DWARF is read
  from the `.o` files through the debug map, which does not resolve
  relocations to symbols defined in another object. On these targets each code
  object's line rows are absolute, the object key includes the line-start hash
  of its members' files, and E1 re-emits the partitions of the touched file.

The counters `codegen.objects` and `codegen.line_objects` are reported
separately (open item 5). Location indices for panics resolve through the same
tables.

**Full debug info** (`--debug full`): variables, types and scopes in DWARF or
CodeView, emitted into the code objects. Positions then enter code objects, so
E1 re-emits the affected partitions; the trade is documented in the option's
help, and the default stays line tables only (12 §12.2 lever 10).

### 7.11 FFI

- **`extern "C"` declarations**: lowered with the C classifier (§7.3); the
  symbol name is the declared name, unmangled.
- **`captures errno` / `captures LastError`**: right after the foreign call
  instruction, in the same machine basic block, emission inserts the platform
  read (`__errno_location()` on glibc, `__error()` on macOS, `_errno()` with
  the Windows CRT, `GetLastError()` for `LastError`) and stores the value into
  the function's `Capture(kind)` local for that capture kind (INV-CG-9). These are C library calls, not
  Zaken calls, so no task switch can intervene (07 §7.7).
- **Callbacks**: a Zaken function declared `extern "C" func Name(…) { … }` is
  emitted with the C convention and exported by its name. S4 guarantees
  non-view parameters and `fails Never`. The callback runs on the caller's
  thread and stack, outside any task unless it calls `task.Enter`
  ([../15-edge-cases.md](../15-edge-cases.md) §15.1); probes still apply. A
  panic aborts; nothing unwinds into C.
- **Short foreign calls run inline** on the task stack. The "in FFI" marker
  the scheduler's monitor reads (07 §7.7) is a **code-generation bracket
  around every `extern` call**: a release-store increment of the calling
  thread's FFI counter (reached through `ThreadSlot.FfiCounter`) before the
  call and another after it, so the counter is odd inside a foreign call
  (contract C3 of [10-runtime](10-runtime.md) §3.3). User `extern` calls are
  bracketed too, not only Std wrappers.

### 7.12 Layout-shape sharing (D-Q15: a later optimization, conditional)

A debug-only experiment at M4: instances whose type arguments are used only
by pointer, by view or by `MemCopy` share one body per **shape** (size,
alignment, needs-drop), with a static dictionary for drop glue and interface
witnesses. Shapes are known at compile time; no runtime-sized generics exist.
It ships only if REQ-CG-12 holds; otherwise the code is deleted (greenfield:
no dormant path).

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-CG-1 | wrong code | ABI mismatch between backends (a parameter split or attribute differs) | Mixed-backend test (INV-CG-2); differential tests | Fix in `abi`; both backends must consume the change |
| FAIL-CG-2 | wrong code | C ABI misclassification of an aggregate | ABI conformance suite against clang (INV-CG-14) | Fix the classifier; add the generated case |
| FAIL-CG-3 | wrong code | `readonly`/`noalias` on memory reachable through `Interior` | INV-CG-12 attribute test; release differential test on `Cell`/`Mutex` programs | Fix the `Interior` propagation in `abi` |
| FAIL-CG-4 | wrong code | Two instances with different bodies get one symbol (instance-key collision, or a key missing an input) | 128-bit hash makes collisions negligible; key-completeness test; link map check for COMDAT bodies with different sizes | Treat as a key-completeness bug (INV-X-2) |
| FAIL-CG-5 | wrong code | `errno` read after an intervening call | INV-CG-9 disassembly test | Fix emission order |
| FAIL-CG-6 | internal error / crash | Windows task stack without updated TEB bounds: `__chkstk` faults | Runtime prototype; INV-CG-10 test on Windows | Fix in `rt/x86_64-windows.s`; 3-reviewer change |
| FAIL-CG-7 | performance cliff | LLVM super-linear time on one huge function (the 4,096-element literal took 57 s in a Buk test) | Per-function optimization timer; pathology fixtures | Constants as data blobs (REQ-CG-10); functions above 50K MIR statements at O1 |
| FAIL-CG-8 | performance cliff | Bucket-count change re-emits a whole space | `codegen.repartitions` counter | Hysteresis (§7.4); a counter above one per 100 edits in the benchmark is a gate failure |
| FAIL-CG-9 | performance cliff | Link time dominates T7 (PDB merging on Windows) | `--timings` link stage | GHASH; line tables only; if still over budget, the backend/linker question reopens at the M4 exit |
| FAIL-CG-10 | performance cliff | Instance explosion (deep generic chains) | Instance counter; `zaken query instances` | Depth limit ZK0801; thin generic shells (10 §10.3 rule 2) |
| FAIL-CG-11 | internal error | Non-deterministic object bytes (unsorted symbols, backend nondeterminism) | Double-run test | Sort inputs; a backend nondeterminism is pinned or worked around in `CodegenOps` |
| FAIL-CG-12 | false rejection | None by design: code generation rejects nothing (INV-CG-1). The depth limit ZK0801 is a budget, documented as such. | — | — |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance criteria |
| --- | --- | --- | --- |
| DEL-CG-M0-1 | M0 | `zaken_codegen` skeleton; linker discovery and response-file invocation on the three targets | Links a C-compiled hello-world object on each host target |
| DEL-CG-M1-1 | M1 | The stack-switch and stack-start routines for x86_64 Windows and Linux (aarch64 drafts), used by the runtime prototype | The prototype's measurements (07 §7.11) are taken with these routines; Windows TEB handling verified |
| DEL-CG-M2-1 | M2 | `mono`: instance keys, normalization, the collector, `InstanceMir`, the instance-properties cache | The interpreter runs generic corpus programs through `InstanceMir`; INV-CG-8 (set determinism) |
| DEL-CG-M2-2 | M2 | Layout rules of §7.3 (items 1–6, 8, 9) implemented where open item 3 places them | `TypeQuery` folds agree with C `sizeof`/`alignof` for `@repr(C)` types on all targets |
| DEL-CG-M3-1 | M3 | `abi`: Zaken lowering and the four C classifiers | ABI conformance suite against clang passes (INV-CG-14) |
| DEL-CG-M4-1 | M4 | Cranelift backend over `CodegenOps` for every catalog row | Corpus and lattice: interpreter and Cranelift outputs agree |
| DEL-CG-M4-2 | M4 | Partitions, symbols, the object cache, early cutoff | REQ-CG-6 work counts for E0–E7, E10, E12 |
| DEL-CG-M4-3 | M4 | Linking on the three targets; the entry point; runtime intrinsics; stack probes | INV-CG-10 on all targets; Std runtime runs natively |
| DEL-CG-M4-4 | M4 | Line tables: per-file line objects on ELF; in code objects on PE/COFF and Mach-O; the open item 6 spike | INV-CG-7; gdb, lldb and WinDbg show correct lines on all targets; the spike's result is recorded and §7.10 amended if it succeeds |
| DEL-CG-M4-5 | M4 | FFI: `extern`, captures, `@repr(C)` | INV-CG-9; FFI corpus |
| DEL-CG-M4-6 | M4 | Budgets T4, T7, T8, T14 (REQ-CG-1, 2, 3, 5); D-Q15 decision (REQ-CG-12); D-Q9 debug measurement | Gated at the M4 exit; a miss is fixed or answered by a written redesign (12 §12.5) |
| DEL-CG-M5-1 | M5 | Callbacks and `task.Enter`; code for generated declarations; COMDAT dedup between precompiled Std and user builds | INV-CG-4 on the flagship-2 TCP service; callback corpus |
| DEL-CG-M6-1 | M6 | LLVM backend, the three MIR passes, ThinLTO opt-in | Differential tests interpreter vs Cranelift vs LLVM on the whole corpus; INV-CG-13 |
| DEL-CG-M6-2 | M6 | Full DWARF and PDB | Variables and types visible in gdb/lldb/WinDbg on the flagship programs |
| DEL-CG-M6-3 | M6 | T5 (REQ-CG-4); Std baselines within 10% (REQ-CG-7); D-Q9 release measurement (REQ-CG-8) | Gated at the M6 exit |
| DEL-CG-M7-1 | M7 | Reproducible builds; frozen symbol scheme; a written statement that the Zaken ABI is unstable across toolchain versions and the C ABI is the stable one | Two clean builds on different machines produce byte-identical objects and executables |

## 10. Tests

- **Differential tests:** every accepted corpus and lattice program runs in
  the interpreter, as a Cranelift binary and (from M6) as an LLVM binary; the
  outputs, exit codes and destructor traces must agree (11 §11.7).
- **ABI conformance:** generated `@repr(C)` structs and `extern` signatures
  (scalars, nested aggregates, floats in aggregates, over-aligned fields, up
  to 16 parameters) called in both directions between Zaken and clang-compiled
  C on each target.
- **Mixed-backend test:** debug user code against release-compiled Std
  (INV-CG-2).
- **Corpus families:** `corpus/codegen/abi/*`, `corpus/codegen/layout/*`
  (niches, enums, error sets), `corpus/codegen/ffi/*`,
  `corpus/codegen/probes/*`, `corpus/codegen/runtime/*` (stack switch on all
  targets), `corpus/codegen/debuginfo/*` (debugger scripts).
- **Benchmark scenarios** (12 §12.6), with code-object and line-object
  counters: E0, E1 (0 code objects on ELF; the touched file's partitions
  elsewhere, §7.10), E2 (1), E3, E3b, E4, E4b (instance
  partitions only), E5a (importer objects re-emitted, not re-checked), E5b,
  E6, E6b, E6c (vtable partitions), E7 (options read), E8, E9 (cache hits after
  a branch switch), E10 (rename: line object only), E11, E12 (data blob
  partition), E13. Pathology fixtures: the 4,096-element literal, the
  10,000-statement function, deep generic chains.
- **Std benchmark suite** against named Rust and C baselines (REQ-CG-7).
- **Determinism:** double-run and randomized-thread-count builds of the
  benchmark programs compare object bytes (INV-CG-8).

## 11. Review checklist

1. Does the change name its `DEL`, `INV` and `REQ` IDs?
2. Does any code-generation decision read a function body other than the one
   being emitted, or any source position outside `debuginfo` (INV-CG-3,
   INV-CG-7)?
3. Do both backends get the change through `abi` and `CodegenOps`, with no
   per-backend ABI logic?
4. Is every new object input part of `ObjectKeyInputs` (INV-CG-6)?
5. Are all orderings (members, symbols, sections, linker inputs) sorted by key
   (INV-CG-8)?
6. Does a change near `Interior`, `noalias` or `readonly` come with an
   attribute test (INV-CG-12)?
7. For runtime routines: are the callee-saved register sets complete for each
   target, and is the Windows TEB handled?
8. Did the benchmark work counts (REQ-CG-6) and the relevant time budgets
   run?
9. Is any new MIR pass one of the three permitted (00 §7)?

## 12. Open items

Items 1–6 are closed by 00 or by decisions in
[../17-open-questions.md](../17-open-questions.md); they keep their numbers
because the text above refers to them.

1. **Closed (00 §5).** The instance-properties function is the pure
   `zaken_sema::props::instance_props`; `zaken_mir::mono` owns only the cache.
2. **Closed (D-60).** One lang item `mem.Interior[T]` (12-std L16), recorded as
   a `TypeProps` bit; codegen never marks a pointer to it `noalias` or
   `readonly` (INV-CG-12).
3. **Closed (D-56).** The layout algorithm of §7.3 is one pure,
   target-parametrized function in `zaken_sema::layout`, used by S3 (exported
   types), S7, S8 and S9; `zaken_codegen::abi` owns the per-instance cache and
   all ABI lowering. 00 §5 says so.
4. **Closed (D-61).** Representation of owned function values. D-61: up to 4
   words of captures inline; a larger environment is boxed in the forwarded
   allocator, so creating one needs `in alloc` in scope. The design analysis
   follows. A `take (A) => R` value has
   one type for every capture set, so its captures need storage the type does
   not size. **Default:** four words (code pointer, environment-vtable pointer
   holding drop glue and size, and four inline words (D-61)); environments larger than
   two words live in a block from the creating function's forwarded allocator,
   so creating such a lambda requires `in alloc` in scope (a typing rule for
   04-types-hir; it keeps allocation visible, 02 P5).
5. **Closed (D-62).** E1 wording. 12 §12.5 says E1 emits "0 objects". With line tables as a
   separate product (11 §11.6), a line insertion re-emits one small line
   object per touched file. **Default:** the invariant reads "0 code objects
   emitted"; line objects are counted separately (`codegen.line_objects`) and
   reported, not gated.
6. **Closed (D-62: E1 is per target).** Separate line tables on PE/COFF and
   Mach-O. 11 §11.6 and 12 §12.2
   lever 10 state that line tables are a separate per-file product, so a line
   shift re-emits no code. This design confirms that only for ELF (§7.10).
   **Default:** ELF uses line objects; Windows and macOS keep line rows in the
   code objects, and E1 there re-emits the touched file's partitions (their
   code bytes are unchanged). An M4 spike tests (a) CodeView line subsections
   in a separate object against WinDbg and the DIA SDK and (b) a separate DWARF
   line object with an `lld`-linked Mach-O and lldb, or a link-time line-table
   rewrite in `zaken_codegen::link`. Success amends §7.10; failure amends 11
   §11.6 and 12 §12.5 to state the per-target E1 invariant.
