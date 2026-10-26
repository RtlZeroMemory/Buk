# Zaken engineering design: monomorphization, ABI, backends, linking

ID prefix: **CG**. Status: final design for approval
([00-architecture](00-architecture.md)). Nothing here is implemented, and no
number in this document is a measurement. Every number is a target labelled
**D** (derived from a measured system), **E** (estimated, extrapolated from
one) or **U** (unanchored), as in [../12-performance.md](../12-performance.md).

This document specifies stages S8 (instantiate), S9 (codegen) and S10 (link)
of [00-architecture](00-architecture.md) §3: how checked MIR
([05-mir](05-mir.md)) becomes instances, objects and an executable, how fast
that must be, and how good the generated code must be.

**Optimization-first (D-94, D-193).** Zaken targets Zig-class code. The
frontend's job is to **preserve and expose** every fact LLVM needs and to
**emit IR in the shape LLVM optimizes best**. It does not reimplement LLVM's
scalar optimizations. Concretely this document fixes:
- the four release MIR passes and why LLVM cannot do their work (§7.6);
- the IR-shape invariants INV-CG-16 to INV-CG-25 (§7.7);
- the normative table from borrow facts to LLVM attributes and metadata
  (§7.8), each row citing the [06-borrowck](06-borrowck.md) rule that proves
  it;
- two-tier inlining, hot and cold shaping, devirtualization and allocator
  monomorphization (§7.6, §7.7, §7.9);
- debug information that survives optimization (§7.15);
- two worked examples from MIR to LLVM IR that become golden tests (§7.11);
- the pre-registered domain benchmark suite and its gates (§10.2).

## 1. Purpose and scope

In scope:
- **Monomorphization**: instance keys, demand-driven collection, build-wide
  deduplication, per-instance properties and the specialization of MIR.
- **Layout and ABI**: the Zaken ABI with its register-pair fallible convention,
  the platform C ABI for `@repr(C)` and `extern`, by-reference passing of
  dependency sources, error-set values, dynamic interface values, function
  values.
- **Backends**: LLVM through its C API for release builds **from M2**, and the
  debug backend chosen by the M2 shoot-out between Cranelift and LLVM at `O0`
  (§7.5, D-191); the build profiles (§7.6, D-192).
- **Partitions and caching**: stable partitions, COMDAT instance partitions,
  the object cache.
- **Linking**: lld-link, mold or ld.lld, ld64.lld; the relink-only edit path;
  native link order and rpath.
- **Debug information**: line tables by default; variable locations in
  optimized builds; full DWARF or PDB on request.
- **FFI**: `extern` declarations, `captures errno`/`LastError`, callbacks
  (D-83), variadic C functions through fixed-arity shims
  ([15-ffi-unsafe](15-ffi-unsafe.md) §7.4).
- **Runtime support**: stack probes, the large-frame policy and the runtime
  intrinsics (stack start and switch, thread slot).
- **Budgets**: the stage decomposition of T4, T5, T7, T8 and T14
  ([../12-performance.md](../12-performance.md) §12.5 owns the targets), and
  generated-code quality gates.

**Targets.** Four host targets: x86_64 Windows, x86_64 Linux, aarch64 Linux
and aarch64 macOS (00 §1).

**Non-goals:**
- In-place binary patching (D-Q25: relink only for 1.0).
- A custom code generator for release (00 §1).
- Cross-compilation beyond the four host targets (00 §1).
- Semantic decisions. Code generation never accepts or rejects a program; a
  rejected construct reaching it is an internal error (INV-X-7).
- MIR optimization in debug builds (00 §7).
- A variadic calling convention. Variadic C functions are called through the
  fixed-arity shims of 15 §7.4, which clang compiles; codegen sees ordinary
  `extern` functions.
- C++ interoperability in 1.0 (D-85).
- Layout-shape sharing of instances (D-Q15: post-1.0, not prototyped in 1.0).

## 2. Owner

| Module | Contents | Review tier |
| --- | --- | --- |
| `zaken_mir::mono` | Instance keys, the collector, `InstanceMir`, the instance-properties cache, the four release MIR passes (`mono::opt`) | 1 reviewer |
| `zaken_codegen::abi` | ABI lowering (the Zaken convention and the four C classifiers, `abi::c::check_record` of 15 §7.3), the per-instance layout cache | **3 reviewers** (ABI is soundness-critical: a mismatch is wrong code) |
| `zaken_codegen::attrs` | The borrow-fact attribute table of §7.8, computed from `AbiSig`, `CallSig` and `PropsReader` | **3 reviewers** (a wrong attribute is a miscompile) |
| `zaken_codegen::part` | Partitioning, object keys, symbol mangling | 1 reviewer |
| `zaken_codegen::clif` | Cranelift backend (`CodegenOps` implementation), if the shoot-out keeps it | 1 reviewer |
| `zaken_codegen::debuginfo` | Relative line maps, per-file line objects, DWARF and CodeView emission helpers | 1 reviewer |
| `zaken_codegen::link` | Linker discovery, the link key, response files, invocation, atomic outputs, the entry point | 1 reviewer |
| `zaken_codegen/rt/<target>.s` | The stack-switch routines, assembled at toolchain build | **3 reviewers** (runtime, 00 §10) |
| `zaken_llvm` (crate, D-197) | LLVM backend over the C API (`CodegenOps` implementation), the pass pipelines, ThinLTO, PGO; `zaken_llvm::sys` is the only `unsafe` FFI wrapper | 1 reviewer; `sys` **3** |

The layout **algorithm** is specified in §7.3; it is implemented in
`zaken_sema::layout` (D-56), and `abi` keeps the per-instance cache and all ABI
lowering.

## 3. Interfaces

### 3.1 Functions

```rust
// zaken_mir::mono (S8)
pub fn collect(roots: &[InstanceRef], q: &dyn MirQuery, props: &dyn PropsReader, cfg: &MonoConfig)
    -> Result<InstanceSet, MonoError>;                   // MonoError: an instance budget (ZK0801, D-156)
pub fn instance_mir(inst: InstanceId, set: &InstanceSet, q: &dyn MirQuery) -> InstanceMir;
pub fn optimize(m: &InstanceMir, q: &dyn MirQuery, profile: Profile) -> MirBody;  // release: phase = Optimized

// zaken_codegen (S9)
pub fn partition(set: &InstanceSet, pkgs: &PackageIndex, prev: &PartitionPlan, target: Target) -> PartitionPlan;
pub fn emit(part: &Partition, backend: Backend, opts: &CodegenOptions, q: &dyn CodegenQuery) -> EmittedObject;
pub fn line_object(file: FileId, maps: &[FuncLineMap], lines: &LineStarts, target: Target) -> EmittedObject;

// zaken_codegen::link (S10)
pub fn link(inputs: &LinkInputs, linker: &LinkerSpec) -> Result<LinkOutput, LinkError>;

pub enum Profile { Debug, Release, Small }                        // `check` emits no code (§7.6)
pub enum Backend { DebugBackend, Llvm { pipeline: Pipeline, lto: LtoMode } }  // DebugBackend: the shoot-out winner
pub enum Pipeline { O0, O3, Oz }
pub enum LtoMode { None, Thin }
pub struct EmittedObject { pub key: Hash128, pub bytes: CacheRef, pub line_maps: Vec<FuncLineMap>, pub bitcode: bool }

/// What emission reads besides MIR; implemented by zaken_driver::db; every call is a recorded read (INV-CG-6).
pub trait CodegenQuery {
    fn layout(&self, ty: TypeId) -> Arc<Layout>;
    fn abi_sig(&self, callee: &InstanceRef) -> Arc<AbiSig>;
    fn extern_abi(&self, item: ItemId) -> Arc<AbiSig>;
    fn body(&self, inst: InstanceId) -> Arc<MirBody>;           // InstanceMir materialized for emission
    fn props(&self) -> &dyn PropsReader;                        // 05 §3.4
    fn sigs(&self) -> &dyn SigReader;                           // 05 §3.4
    fn symbol(&self, inst: InstanceId) -> SymbolName;
}
```

### 3.2 Facts produced and read

| Fact | Role | Notes |
| --- | --- | --- |
| `InstanceSet` (instances, keys, partition members) | **Produced** by `mono` | Deterministic set; ordering by `InstanceHash` |
| `InstanceProps` cache | **Produced** by `mono` (a cache of the pure `zaken_sema::props::instance_props`, 00 §5) | Read by `abi`, `part`, the backends |
| `Layout` of every instance | **Produced** by `zaken_sema::layout` (00 §5, D-56); cached per instance by `abi` | Read by S3 (`.zki`), S7, S8 and S9 |
| Objects, line objects, executable | **Produced** by `codegen`, `link` | Content-keyed products (INV-X-2) |
| Elaborated MIR | Read; produced by `zaken_mir::analysis::drops` ([07-analyses](07-analyses.md) §2, §7.2) | Codegen never reads Built MIR |
| Signatures, `TypeProps`, lang items | Read (S3, 12-std) | ABI decisions read only signatures and types (04 §4.2) |
| Catalog rows | Read | Through the generated `CodegenOps` trait (INV-MIR-13) |
| Span side tables | Read only by `debuginfo` | Never by code emission (INV-X-6) |

## 4. Data structures

```rust
// zaken_mir::mono
pub struct InstanceKey {                 // canonical, position-free
    pub item: StableItemKey,             // the item's api-level identity (03 §4.7)
    pub tys: Range<u32>,                 // normalized type arguments: aliases resolved, error sets flattened and sorted
    pub consts: Range<u32>,              // const arguments, canonically encoded
}
pub struct InstanceHash(pub [u8; 16]);   // BLAKE3 of the canonical InstanceKey encoding
pub struct InstanceId(u32);              // the index in InstanceSet::instances
pub struct InstanceSet {
    pub instances: IdxVec<InstanceId, Instance>,   // sorted by InstanceHash
    pub by_hash: SortedMap<InstanceHash, InstanceId>,
}
pub struct Instance {
    pub key: InstanceKey,
    pub hash: InstanceHash,
    pub kind: InstanceKind,
    pub body: Option<MirHash>,           // Elaborated MIR of the generic body (None for synthesized glue)
    pub props_read: Range<u32>,          // (StableTypeKey, props hash) of every type argument read (D-205)
    pub home: Home,
}
pub enum InstanceKind { Fn, DropGlue(TypeId), Vtable(TypeId, ItemId), ClosureBody, SpawnEntry, EnvVtable(TypeId) }
pub enum Home { Package(PackageId), Shared }   // Shared: instance space (§7.4)
pub struct InstanceMir {                  // NOT a copy of the body (00 §4)
    pub base: Arc<MirBody>,              // Elaborated generic MIR, shared
    pub subst: GenArgsId,                // interned type and const substitution
    pub elided_drops: BitSet,            // Drop/DropIf statements whose type does not need drop here
    pub elided_masks: BitSet,            // CancelMask pairs left empty
    pub folded: Range<u32>,              // TypeQuery / TypeParamConst folds: (statement, constant)
    pub boxed_envs: BitSet,              // Closure rvalues whose environment exceeds four words here (05 §7.10)
}

// zaken_sema::layout (Layout, D-56); zaken_codegen::abi (AbiSig and the per-instance cache)
pub struct Layout { pub size: u64, pub align: u32, pub fields: Range<u32>, pub variants: VariantsLayout, pub niche: Option<Niche> }
pub enum VariantsLayout { Single, Tagged { tag: ScalarTy, tag_offset: u32, cases: Range<u32> }, Niche { dataful: CaseIdx, niche: Niche } }

pub struct AbiSig {                       // a signature lowered to scalars and pointers
    pub params: Range<u32>,               // into AbiTables::params
    pub ret: AbiRet,
    pub conv: CallConv,                   // Zaken | C (05 §3.4)
}
pub enum AbiParam {
    Scalar { ty: AbiScalar, attrs: ParamAttrs },
    Ptr { attrs: ParamAttrs },            // by-reference parameters and the pointer half of a view
    SRet { size: u64, align: u32 },       // caller-owned result slot (noalias, B14)
    ErrSlot { size: u64, align: u32 },    // caller-owned payload slot, only for payloads above one word
    Ignore,                               // zero-size (a static allocator's view, `void`)
}
pub enum AbiScalar { I1, I8, I16, I32, I64, F32, F64, Ptr }
pub struct ParamAttrs {                   // computed by `attrs` from the §7.8 table
    pub noundef: bool, pub nonnull: bool, pub readonly: bool, pub noalias: bool, pub nocapture: bool,
    pub dereferenceable: u64, pub align: u32, pub range: Option<(i128, i128)>,
}
pub enum AbiRet {
    Void,
    One(AbiScalar),                       // one register (integer or float)
    Pair(AbiScalar, AbiScalar),           // two integer registers (non-fallible values of two words)
    SRet,
    Fallible { value: FallibleValue, payload: FalliblePayload },   // D-190, §7.3
}
pub enum FallibleValue { None, IntReg(AbiScalar), FloatReg(AbiScalar), SRet }
pub enum FalliblePayload { None, IntReg, ErrSlot }

// zaken_codegen::part
pub struct PartitionKey { pub space: Space, pub bucket: u16 }
pub enum Space { Package(PackageId), PackageFile(PackageId, FileStableId), Instances,
                 InstancesFile(FileStableId) }  // the *File forms on PE/COFF and Mach-O (D-165, D-202)
pub struct PartitionPlan { pub buckets: SortedMap<Space, u16> }       // bucket count per space (power of two)
pub struct Partition { pub key: PartitionKey, pub members: Range<u32> } // sorted by InstanceHash
pub struct ObjectKeyInputs {             // hashed into EmittedObject::key
    pub members: Vec<(InstanceHash, MirHash)>,
    pub inlined: Vec<MirHash>,           // release: bodies inlined by mono::opt, and shim bitcode (15 §7.4)
    pub layouts_read: Vec<Hash128>,
    pub props_read: Vec<Hash128>,        // D-205
    pub options_read: OptionsHash,       // only the options this partition's emission reads (profile, target CPU and features, PGO profile hash)
    pub line_starts: Option<Hash128>,    // PE/COFF and Mach-O only: line-start hashes of the members' files (§7.15)
    pub backend: BackendId,              // backend name, version, target triple, flavour (§4.1)
}

// zaken_codegen::debuginfo
pub struct FuncLineMap { pub symbol: SymbolName, pub rows: Range<u32> } // rows: (code offset, line relative to the function's first line, column)

// zaken_codegen::link
pub struct LinkKey {                     // the S10 product key (R8-7)
    pub linker: LinkerIdentity,          // flavour, executable path hash, `--version` output hash
    pub args: Hash128,                   // the exact argument list, input paths replaced by their content hashes
    pub inputs: Vec<(InputRole, Hash128)>,  // in link order (§7.14)
    pub target: Target,
    pub output: OutputKind,              // Exe | StaticLib | DyLib
}
pub struct LinkOutput { pub image: PathBuf, pub debug: Option<PathBuf> }   // debug: the PDB on Windows
```

### 4.1 Symbols

`zk$<package>$<module>$<item>$<h>` where `<h>` is the first 16 base32
characters of the `InstanceHash`. `InstanceHash` covers the item's identity
and type arguments, not its body, so a body edit keeps the symbol (which also
keeps PGO profiles valid, §7.6). Symbols are deterministic, position free and
readable in a debugger; the debug-info side table maps them to the full
instance name (`List[String].Push`).

**Flavour suffix (D-196, MW-18).** An instance-space symbol (a generic
instance, drop glue, a vtable or an environment vtable) emitted by the
`debug` profile ends in `$d`. Release and small builds emit no suffix.
Package-space symbols (non-generic items) never have one. Consequences:
- A debug object's COMDAT instance never pairs with a release body from
  precompiled Std, so the line map built from the debug body always describes
  the code the linker keeps.
- Debug user code calls Std's non-generic functions under their one name, so
  debug builds link precompiled release Std (REQ-CG-5).
- FAIL-CG-4's check ("one COMDAT symbol, bodies of different sizes") compares
  only bodies of one flavour, where a size difference really is a key bug.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-CG-1 | **No semantic decisions.** Code generation accepts every elaborated, analysed MIR body and rejects none; a construct it cannot emit is an internal error with a regression test. | Fuzzed corpus through both backends; INV-X-7 |
| INV-CG-2 | **One ABI lowering.** Both backends obtain every function's `AbiSig` and every type's `Layout` from `abi`; neither computes one itself. A debug-backend object and an LLVM object for the same target link and interoperate, including fallible calls in both directions (§7.3). | Architecture test; mixed-backend test (debug user code against release-compiled Std) on all four targets |
| INV-CG-3 | **ABI from signatures only.** Passing modes, by-value vs by-reference choices and attributes depend only on the callee's signature and argument types, never on its body (04 §4.2). | Architecture test: `abi` and `attrs` read no `MirBody`; E2 test: a body edit that changes what a function returns a view of re-emits no caller object |
| INV-CG-4 | **Instances are deduplicated build-wide per flavour.** One instance key yields one emitted body per build and flavour; across precompiled Std and a release user build, duplicates are COMDAT/`linkonce_odr` and the linker keeps one. | `zaken query instances` count equals distinct keys; link map check |
| INV-CG-5 | **Stable placement.** An instance's partition depends only on its own hash and the plan's bucket count for its space; a non-generic item's partition depends only on its package, its file (PE/COFF and Mach-O), its item hash and that count. Adding or changing an unrelated item never moves it, except when the bucket count changes (§7.4). | Partition-stability test over E2–E13 |
| INV-CG-6 | **Objects are keyed by what they read** (INV-X-2): member body hashes, substitutions, inlined bodies, layouts and props read, options read, backend identity. | Key-completeness test (mutate each input, the key changes); E7 (an unread option toggle re-emits nothing) |
| INV-CG-7 | **Positions stay out of code on ELF.** On ELF, code objects contain no absolute source positions under the default line-table setting; line information lives in per-file line objects (§7.15). On PE/COFF and Mach-O, absolute lines enter only the code objects' line rows and their keys, never code, and partitions are per file (D-202). | E1 on ELF: 0 code objects emitted for a line insertion. Elsewhere: E1 re-emits only partitions of the touched file (and instance partitions holding instances of generics defined there), and their `.text` bytes are unchanged |
| INV-CG-8 | **Determinism** (INV-X-1): objects, line objects and the linker response file are byte-identical across runs and thread counts. Member order, symbol order and section order are sorted by hash or key. | Double-run test; randomized-thread-count test |
| INV-CG-9 | **Error capture is atomic with the foreign call** (INV-MIR-11): the platform `errno`/`GetLastError` read is emitted immediately after the call returns, in the same machine basic block, with no Zaken call or switch point between. | Disassembly test per target; FFI corpus case with an `errno`-clobbering drop |
| INV-CG-10 | **Probes cover every large frame.** Every function whose frame exceeds the target's stack-probe interval touches each page of its frame in order; task stacks have a guard region of at least that interval. | Per-backend test: a function with a 64 KiB frame on a fresh task stack faults in the guard page, never past it |
| INV-CG-11 | **The fallible-call convention is total.** Every call with a `FailEdge` tests the returned status register and branches; every `Fail` terminator returns a non-zero status (the member's odd tag, D-207) with the payload in its register or slot; `fails Never` functions have neither. | ABI conformance tests; differential tests |
| INV-CG-12 | **Interior mutability blocks aliasing assumptions.** No pointer parameter or load whose pointee type contains the lang item `Interior` is marked `readonly` or `noalias` for the parts that contain it. | IR-attribute test on `Cell`, `Mutex`, allocator and scope-state signatures |
| INV-CG-13 | **The four release MIR passes preserve MIR invariants** and observable behaviour. | `verify` on `Optimized` MIR; differential tests interpreter vs release |
| INV-CG-14 | **C layout is exact.** `@repr(C)` types and `extern` signatures match the platform C compiler's layout and calling convention bit for bit. | ABI conformance suite against clang on each target (§10); `abi::c::check_record` (15 INV-FFI-3) |
| INV-CG-15 | **Every attribute is proved.** Code generation emits an LLVM attribute or metadata kind only through a row of §7.8, and only where that row's premise holds for the signature or access. | `attrs` is the only module that builds `ParamAttrs` (architecture test); per-row attribute and differential tests (§10.1) |

The IR-shape invariants INV-CG-16 to INV-CG-25 are in §7.7, and INV-CG-26
(atomic link outputs) is in §7.14.

## 6. Requirements

The targets T1–T15 are defined once, in [../12-performance.md](../12-performance.md)
§12.5. The rows here decompose them per stage and add code-quality gates.

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-CG-1 | **T4** stage budget (cold `debug` build, 100K lines, 8 cores ≤ 2 s; **U**): front end ≤ 0.35 s (T2), mono ≤ 0.05 s, debug emission ≤ 1.2 s wall, cache writes ≤ 0.1 s, link ≤ 0.3 s. Emission therefore needs ≥ 10.5K source lines/s per core, or ≈ 15K lines/s/core counting Std instances and glue at 1.5× (**E**, arithmetic from the budget). | `--timings`; criterion SO-1 at M2; gated at M4 |
| REQ-CG-2 | **T7** stage budget. The single decomposition of T7 is [01-driver-query-cache](01-driver-query-cache.md) §7.8. This document owns three of its rows: S8 ≤ 10 ms, S9 one partition ≤ 50 ms (including its line object), S10 relink ≤ 400 ms (**E**, lld-class throughput). | E2 on the 100K-line generated programs; gated at M4 |
| REQ-CG-3 | **T8**: the T7 path from a cold CLI process, adding process start and graph load (01 §7.8). | Gated at M4 |
| REQ-CG-4 | **T5** stage budget (cold `release` build, 100K lines, 8 cores ≤ 45 s; **E**): front end ≤ 0.35 s, MIR passes ≤ 1 s, LLVM pre-link `O3` ≤ 26 s wall, ThinLTO thin-link and backends ≤ 15 s, final link ≤ 2 s. Functions above 50K MIR statements are optimized at `O1` (FAIL-CG-7). A warm `release` rebuild after a one-body edit re-optimizes only the modules ThinLTO's cache invalidates (T5b, **U**). | Gated at M6; measured from M2 on the M2 subset |
| REQ-CG-5 | **T14**: Std import overhead. Std is shipped precompiled (objects for the debug profile, ThinLTO bitcode for release, `.zki`, inline MIR); a program never compiles Std's non-generic code. | Gated at M4: a hello-world build vs an empty-Std build |
| REQ-CG-6 | **Work counts** (13 §7.8 owns the scenario table and the gating milestones; object and link counts are gated from M4, when partitions and the object cache exist): E0 emits 0 code objects; E1 emits 0 code objects on ELF and only the touched file's partitions elsewhere (D-62, D-202); E2 emits exactly 1 code object; E3 emits 1 plus those of compile-time evaluations' dependents; E4 emits the partitions containing the edited generic's instances; E5a re-emits importers' objects without re-checking them; E7 emits only objects whose emission read the toggled option. | Benchmark invariants at the milestones of 13 §7.8 |
| REQ-CG-7 | **Std hot paths** in `release` within 10% of the named Rust or C baseline (12-std §6.2), or a written exception there. | Std benchmark suite, gated at M6 |
| REQ-CG-8 | **The price of checks, gated.** On each domain D1–D4 (§10.2) in `release`, time with overflow and bounds checks on, divided by time with them off, is ≤ 1.05 (geometric mean over the domain's kernels, **U**). "Off" is the measurement-only harness mode `zaken dev bench --checks off`, which is never a build profile. A domain above 1.05 fails the gate unless 12 §12.8 holds its priced exception; the ratio may not grow by more than 0.01 from one milestone record to the next. | D1 at M2; D1–D4 at M4 and M6 |
| REQ-CG-9 | **Debug code speed.** `debug` binaries run within 5× of `release` on D1–D4 (geometric mean, **U**). | Shoot-out criterion SO-2 at M2; gated at M4; a miss is fixed or answered by a written redesign |
| REQ-CG-10 | Large constants (the 4,096-element array literal) are emitted as one data blob, never as per-element stores; emission time is linear in data size (D-206). | Pathology fixture: ≤ 5 ms in either backend (**U**) |
| REQ-CG-11 | Peak memory of S8–S10 for a 100K-line program ≤ 512 MiB above the front end. **U**. | Benchmark harness |
| REQ-CG-13 | **Domain parity** (D-198): every domain of §10.2 is inside its parity band at its gating milestone, or 12 §12.8 holds a priced exception. | `zaken dev bench --suite domains` at the milestone exits of §10.2 |
| REQ-CG-14 | **No performance regression** (D-198): from M2, a change that worsens a domain's geometric mean by more than 3% (95% bootstrap interval excluding zero, ≥ 10 runs) against the last milestone record fails. | `zaken dev bench --gate`, at milestone exits and for every change touching `zaken_mir`, `zaken_codegen`, `zaken_llvm` or Std hot paths (13 §7.8) |
| REQ-CG-15 | **Binary size** (D-199, **U**): stripped `release` hello world ≤ 256 KiB with the task runtime and ≤ 16 KiB under `--runtime none`; `small` ≤ 160 KiB and ≤ 8 KiB, on each host target. | Domain D8; `--runtime none` from M2, runtime from M4 |
| REQ-CG-16 | **Monomorphization size report and budget.** `zaken query instances --size` reports, per generic item, its instances with MIR statements and emitted bytes, grouped by type argument and by allocator type (D-105). A generic item with more than 8 instances and more than 64 KiB of emitted code whose body has more than 16 statements that depend on a type parameter gets warning ZK0804 (a thin-shell candidate); Std's own build treats ZK0804 as an error, which makes the thin-shell rule enforceable. | Std build at every milestone from M4; the report on the flagships |
| REQ-CG-17 | **Optimized code stays debuggable.** On the flagship programs built `release`, every parameter is available at function entry, and the covered fraction of variable bytes reported by `llvm-dwarfdump --statistics` is ≥ 60% (**U**). | Debugger scripts and statistics at M6 |
| REQ-CG-18 | **Attribute coverage.** Every row of §7.8 has an IR-attribute test and a differential test, and TEST-S1 seeds one misattribution per row that its differential test detects. | 13 TEST-S1 at milestone exits from M2 |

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
- lambda bodies (`Closure`), their environment vtables for owned values, and
  spawn entries (`Spawn`, `SpawnOwned`);
- for a boxed environment (§7.3 rule 7), the `Allocate` and `Release` instances
  of the forwarded allocator's type (lang item `Allocator`, D-201);
- the `Panic`, `CancelMask` and `Scope` lang-item functions the body's
  operations lower to.

Deduplication uses a sharded concurrent map keyed by `InstanceHash`. The
resulting **set** is deterministic; `InstanceId`s are assigned after the walk
by sorting on the hash, so thread scheduling never reaches a product
(INV-CG-8).

**Substitution.** Type arguments are normalized before hashing: aliases
resolved, error sets flattened and sorted, `E = Never` removed (which deletes
the failure edge, 05 §5.5). `InstanceMir` records, without copying the body:
drops whose type does not need drop in this instance, mask pairs left empty,
folds of `TypeQuery` and `TypeParamConst`, and boxed environments
(05 INV-MIR-16). Every props answer it uses is recorded in `props_read`
(D-205), because needs-drop can flip without a layout change.

**Budgets, not a depth limit (D-156).** Termination is structural: a generic
that re-enters itself with strictly larger arguments (`F[T]` calling
`F[List[T]]`) is ZK0340 at its definition (04 §7.4 item 8), so a deep finite
chain (8,000 distinct generic functions) is accepted. `mono` enforces two
build budgets: at most 2^20 instances per build and at most 2^16 type nodes
per type argument (**U**); beyond either, ZK0801 at the first user
application in the chain, with the counts. They are budgets, not typing rules
(INV-X-9). The per-instance work `mono` does is exactly the table of
[04-types-hir](04-types-hir.md) §7.4.1 (D-157); nothing else is checked per
instance.

Complexity: O(instances + Σ call sites); each body is read once per instance
but never copied in debug builds.

**Rejected:** collecting per package (Rust's model): it duplicates instances
across packages, the cost matklad measured (12 §12.2 lever 4).

### 7.2 Instance properties

Needs-drop, must-finish, `local`, kind and layout of a generic instance are a
pure function of declared `TypeProps`, the type arguments and the
type-function results (`zaken_sema::props::instance_props`, 00 §5; 03 §4.4
rule 7, R5-3). `mono` memoizes it per normalized type in a build-wide cache;
the instance key includes the hash of every type-function evaluation it used
and the `props_read` of §7.1 (D-205).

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
   those values and there is no tag. `?view T`, `?str`, `?Handle[T]`,
   `?Box[T]` and `?*T` are therefore one pointer or one slice wide (06 §6.1).
5. Fixed arrays `T[N]`: `N × stride(T)`.
6. Views: `view T` and `change T` are one pointer; `T[]`, `change T[]` and
   `str` are (pointer, `int` length); `any I` is (data pointer, vtable
   pointer); a borrowing function value `(A) => R` or `change (A) => R` is
   (code pointer, environment pointer into the creating frame). **A view's
   pointer is never null**, including the pointer of an empty slice, which is
   a dangling pointer aligned for `T`. That is what makes the niche of rule 4
   and attribute B1 (§7.8) sound.
7. **Owned function values `take (A) => R` (D-201): `{code, envVtable,
   inline: word[4]}`**, six words. `envVtable` points to read-only data
   `{drop, size, align}` for the environment. An environment of at most four
   words is stored in `inline`. A larger one is boxed by the forwarded
   allocator (05 §7.10, D-222): `inline[0]` holds the box pointer, and the box
   header holds what releases it: the erased `mem.AnyAlloc` (two words), or
   nothing when the allocator type is static and known at creation (a
   zero-size handle). The environment vtable's `drop` drops the environment
   and releases the box through it.
8. Error-set values: `{ tag: u32, payload }` with the odd stable member tags
   of 05 §7.3; an empty set has no representation.
9. Vtables: `[drop glue, size, align, methods in interface declaration
   order]`, emitted as read-only `constant` data in the instance partition of
   the (type, interface) pair.

**The Zaken ABI.** Parameters use the **platform C calling convention applied
to a lowered signature** of scalars and pointers, so a debug-backend object and
an LLVM object interoperate (INV-CG-2). Return values use the Zaken return
rules below, which both backends implement identically from `AbiRet`. Lowering
is decided from the signature alone (INV-CG-3; 04 §4.2, §4.3):

| Parameter | Lowered as |
| --- | --- |
| Look, type that is a **dependency source** of the result (`ParamSig.source ≠ NotASource`: a view-kind parameter, an owned parameter in the result's `from` set or default dependency, a function value under rule F, a scalar receiver of a method that returns a view of it) | Pointer (attributes B1–B4, B11; **not** `nocapture`, because the result captures it) |
| Look, Copy type ≤ 2 words, not a source | By value, split into at most two scalars |
| Look, any other type | Pointer (B1–B4, B6, B11) |
| `change` | Pointer (B1, B2, B5, B6 unless a W1 source, B11) |
| `take`, ≤ 2 words | By value, split into scalars |
| `take`, larger | Pointer to a caller-owned temporary that the callee owns from entry (B15): the callee drops it; the caller treats it as moved; the argument is built in place (05 RP-6) |
| `in` allocator (`alloc: view S`, D-210, D-104) | A view of the slot's type: no argument when `S` is zero-size (a static handle such as `mem.Heap`; its address is never observable); otherwise one word (counted: the handle's address; borrowed: the view), without `readonly` or `noalias` when `S` contains `Interior` (INV-CG-12) |

| Result | Lowered as |
| --- | --- |
| `void`, not fallible | No return value |
| Not fallible, ≤ 2 words | One or two return registers (`AbiRet::One` or `Pair`) |
| Not fallible, larger | `SRet` pointer as the first parameter (B14) |
| Fallible (`fails E`, `E ≠ Never`) | **Register pair (D-190):** status in the first integer return register; the success value in the second integer register (or the first float register) if it is one word, else through `SRet`; on failure, the member payload in the second integer register if it is at most one word, else through a trailing `ErrSlot` pointer |

**The fallible convention, at instruction level.** The return registers are
RAX and RDX on both x86_64 targets (with XMM0 for a float success value) and
X0 and X1 on both AArch64 targets (with D0); LLVM returns a two-integer
first-class aggregate in exactly these registers, Cranelift returns two values
in them, and the mixed-backend test verifies it per target at M2. The status is
0 on success and the failing member's odd tag otherwise (D-207). For
`func Read(change self, change buf: u8[]): int fails IoError`:

| Step | Status + `SRet` + `ErrSlot` (superseded) | Register pair (D-190) |
| --- | --- | --- |
| Caller before the call | `lea` of the result slot and of the error slot into two argument registers | nothing |
| Callee, success | store the value through the `SRet` pointer; `xor eax, eax`; `ret` | value into RDX; `xor eax, eax`; `ret` |
| Caller, success | `test eax, eax`; `jnz` (fused, predicted not taken); reload the value from the slot (a store-to-load forward of about 4–5 cycles, **E**) | `test eax, eax`; `jnz` (one fused µop); the value is already in RDX. AArch64: one `cbnz w0` |
| Callee, failure (cold) | store the payload into the `ErrSlot`; `mov eax, tag`; `ret` | `mov eax, tag`; payload into RDX; `ret` |
| `try` propagation in the caller (cold) | reload the payload, store it into the caller's own `ErrSlot`, set the status, `ret` | when the caller's payload class equals the callee's, the status and payload registers are already correct: the epilogue and `ret` only, because tags are stable (05 §7.3) |

On the success path the convention costs, against a non-fallible call, one
`xor` in the callee and one fused test-and-branch in the caller, and no memory
traffic (**E**). The threshold of one word follows from the two available
integer return registers, one of which carries the status. Values above one
word (a returned `str` or slice, for example) pay the `SRet` store and reload;
payloads above one word pay one `lea` per call for the `ErrSlot`. Release
builds recover much of the rest: LLVM promotes `SRet` slots of internal
functions and inlines across partitions under ThinLTO. If a backend cannot
return the pair on a target, that target's convention is `SRet` plus status
for **both** backends (one convention per target, INV-CG-2).

**The C ABI** (`@repr(C)`, `extern`, callbacks) is implemented by four
classifiers in `abi::c`: x86_64 SysV, x86_64 Windows, AArch64 AAPCS64 (Linux)
and AArch64 Apple. They decide register or memory passing of aggregates exactly
as clang does; `abi::c::check_record` compares each used imported function's
classification with clang's ABI record and fails the build on a difference
(ZK0706, 15 §7.3). Both backends consume the classifier's output; neither
relies on the backend's own C ABI lowering (LLVM's C API offers none for
aggregates). Variadic functions never reach the classifier (§1).

**Result placement (D-115, D-195; normative rules RP-1–RP-8 in
[05-mir](05-mir.md) §7.13).** A call's result is written into the place that
receives it through its `SRet` destination (or, for the register pair, stored
once from the second register): a binding, a struct-literal field, an
array-literal element, a `take` argument, or the caller's own `return` slot,
which is forwarded. No intermediate copy exists in any profile; the golden of
§7.12 checks it. **`const` placement (D-113).** A `const` whose type has an
`@interior` part is emitted to writable static memory and is never marked
`readonly` or `constant`; every other `const` is read-only data.

**Dynamic dispatch.** `Callee::Dyn { slot }` loads the method pointer at
`vtable + 3 + slot` words and calls it with the data pointer as the receiver.
The load carries `!invariant.load` (B9), so LLVM forwards it when it knows the
vtable (§7.9).

### 7.4 Partitions

Two partition spaces:
- **Package space** for non-generic items. On ELF, partition = (package,
  bucket), where the bucket is the top bits of the item's stable hash. On
  PE/COFF and Mach-O, where line rows live in code objects (D-62), partition =
  (package, file, bucket within the file) (D-202), so a line shift re-emits
  only the touched file's partitions.
- **Instance space** for generic instances, drop glue and vtables, build-wide:
  partition = (instances, bucket of the `InstanceHash`); on PE/COFF and
  Mach-O, (the generic's defining file, bucket), because an instance's line
  rows point into that file (D-165, D-303). Instance symbols are
  emitted as COMDAT (`any` selection) and `linkonce_odr`, so an instance
  emitted both in precompiled Std and in a release user build is kept once by
  the linker (INV-CG-4).

**Bucket counts.** Each space has a power-of-two count `B`, chosen as the
power of two nearest to members / 32 and changed only when members / B leaves
the band [8, 128] (hysteresis by a factor of 4 each way). Adding or removing
one function therefore never changes `B` unless the space grows or shrinks by
at least 4×; when it does, every partition of that space is re-emitted once,
and the counter `codegen.repartitions` records it. Debug partitions average
32 members (≈ 50 ms of debug emission at REQ-CG-1's rate; **E**). Release uses
the same keys with `B` divided by 8, because LLVM's per-module overhead and
intra-module inlining favour larger modules.

E2 is satisfied by construction: a private body edit changes one member hash,
so exactly the one partition containing it gets a new key (REQ-CG-6).

**Rejected:** one object per function (minimal re-emission, but tens of
thousands of objects make linking and the cache slower, and it defeats
intra-partition inlining in release); partitions by module (a large module
re-emits wholesale on every edit).

### 7.5 The debug backend and the M2 shoot-out (D-191)

**Candidates.** (a) Cranelift with `opt_level = none` and its fastest register
allocator; (b) LLVM at `O0` with FastISel, through the same `zaken_llvm`
`CodegenOps` implementation as release. Both consume `abi` and the catalog;
both emit trapping arithmetic as an overflow-flag form followed by a branch to
a shared per-function panic block per `PanicKind`, and `Check` as a compare and
a cold branch to it. The panic block calls the `Panic` lang item with the kind
and a location index resolved through the line tables, so code bytes stay
position-free. Line information is the **relative** line of each MIR
statement; `debuginfo` turns it into a `FuncLineMap`.

**Pre-registered criteria**, measured at M2 on the shoot-out corpus (the
generated 100K-line program restricted to the M2 language subset, plus domains
D1 and D8):

| ID | Criterion | Threshold |
| --- | --- | --- |
| SO-1 | Debug emission throughput, source lines per second per core | ≥ 15K (**E**, REQ-CG-1); and the ratio between the candidates |
| SO-2 | Debug code speed: D1 in `debug` within 5× of `release` (REQ-CG-9) | pass or fail (**U**) |
| SO-3 | Line tables correct under gdb, lldb and WinDbg on the four targets | pass or fail |
| SO-4 | Mixed-backend conformance with release LLVM objects, including the fallible pair (INV-CG-2) | pass or fail |
| SO-5 | Determinism of object bytes (INV-CG-8) | pass or fail |

**Decision rule.** Cranelift is the debug backend if its SO-1 throughput is at
least twice LLVM `O0`'s and it passes SO-2 to SO-5. Otherwise LLVM `O0` is the
debug backend and `zaken_codegen::clif` is deleted (greenfield: no dormant
path). If neither candidate reaches SO-1's 15K lines/s/core, T4's backend
question gets a written redesign at M2, in this order of options: tuning the
winner, a TPDE-class LLVM-IR fast path, an owned backend (11 §11.2). **The
backend changes, not the target.** The record goes to the decision log with
the measurements. The same run measures BOLT-class post-link optimization on
ELF (§7.6), for the notes.

### 7.6 The release pipeline, profiles and MIR passes

**Profiles (D-192).**

| Profile | Code | Optimization | LTO | Build-time target | Purpose |
| --- | --- | --- | --- | --- | --- |
| `check` | none | — | — | T3, T11–T13 | diagnostics only |
| `debug` | the debug backend (§7.5) | none | none | T4, T6–T10 | edit latency |
| `release` | LLVM | `default<O3>`; target CPU (below) | ThinLTO across Zaken partitions and Std bitcode | T5 (≤ 45 s, **E**) | the binary |
| `small` | LLVM | `default<Oz>` | ThinLTO; `--gc-sections`/`/OPT:REF` and ICF | none (**U**) | size (REQ-CG-15) |

Build-speed targets bind `check` and `debug` only; `release` spends build time
within its own budget (REQ-CG-4), so neither speed goal is traded for the
other. Every profile emits each function and each data object in its own
section, and `release` and `small` dead-strip at link.

**Target CPU and features.** Each target has a baseline: `x86-64-v2` on both
x86_64 targets, `generic` (Armv8-A) on aarch64 Linux, `apple-m1` on aarch64
macOS. `--target-cpu <name>|native` and `--target-feature +f,-g` override it.
The choice is an option read by emission (`ObjectKeyInputs.options_read`), and
`CpuHas` at compile time answers from the chosen CPU's feature set, as from the
baseline (05 §4.8.4).

**PGO (scheduled, M6).** `zaken build --release --pgo gen` builds with LLVM's
IR instrumentation and the bundled profile runtime; running the program writes
a raw profile; `zaken pgo merge` (the bundled `llvm-profdata`) produces a
profile file; `zaken build --release --pgo use=<file>` applies it. The profile
file's hash is an option read by every object. Symbols are stable across body
edits (§4.1), so a profile survives unrelated edits; an edited function's
changed CFG hash makes LLVM ignore its stale counts.

**Post-link optimization.** BOLT-class optimization supports only ELF. The M2
shoot-out notes measure `llvm-bolt` on D1 and D8. At M6 it is adopted as
`--post-link-opt` for ELF `release` builds only if it gains ≥ 5% on the
flagship set (**U**); otherwise it is not shipped.

**LLVM through the C API.** One `LLVMContext` and one module per partition,
built with the `LLVMBuild*` API by the `CodegenOps` implementation. `release`
runs `thinlto-pre-link<O3>`, writes bitcode with a module summary, and lets the
bundled lld (on every target; mold is used only for non-LTO links) run the thin
link and the per-module `thinlto<O3>` backends, with its cache in the Zaken
cache directory. One pinned LLVM major version per
toolchain release, the same as the bundled clang (15 §7.1). `zaken_llvm::sys`
is the only `unsafe` wrapper, ≤ 3,000 lines.

**C and Zaken LTO.** Each shim has one definition, in the shim object, in
every profile. In `release` its bitcode is also linked into each calling
partition (`LLVMLinkModules2`, keyed in `ObjectKeyInputs.inlined`) with every
function marked `available_externally`, so it can be inlined but is never
defined twice; a shim whose bitcode references an internal-linkage global is
not linked into partitions (15 §7.4, INV-FFI-25, D-236). ThinLTO
across `[native]` C sources is opt-in in 1.0 (D-91): `--lto-native` compiles
them to bitcode with the bundled clang and adds them to the thin link.

**The four release MIR passes (D-193)**, each producing `Optimized` MIR that
passes `verify`, each doing work LLVM cannot do from the IR alone:

| Pass | Work | Why LLVM cannot recover it |
| --- | --- | --- |
| `inline_tiny` | Inline `Direct` callees of ≤ 16 MIR statements without loops, including across partitions and packages from `.zki` `inline` MIR (Std ships its non-generic functions' inline MIR as a release artifact keyed by Std's hash). The inlined bodies' hashes enter the object key (INV-CG-6). | Without LTO LLVM sees one partition; with ThinLTO, importing happens after every module's IR is built. Inlining in MIR shrinks the IR emitted per partition (build time) and exposes drops, cancellation masks and checks to the next passes, which LLVM cannot interpret. |
| `drop_fold` | Delete drops and drop flags made constant by inlining and instantiation, and `CancelMask` pairs they leave empty. | A mask pair is two calls into runtime state; LLVM must assume they matter. Only MIR knows the pair brackets nothing. |
| `place` | Forward a temporary that a placement rule (05 §7.13) leaves into its final place, and remove `UseMove`/`UseCopy` chains through temporaries. | MIR knows the temporary is never borrowed (`LocalDecl.borrowed`, INV-MIR-21); LLVM's memcpy optimizer must prove non-aliasing through memory and often cannot. |
| `check_coalesce` | Only if D-194 is ratified: inside a pure loop (no call, no store except to promotable locals, no volatile or atomic, no `Check`), replace the per-operation overflow traps of `IntAdd`, `IntSub` and `IntNeg` whose results flow only into the loop's promotable locals by one sticky flag, `ovf |= ((a ^ r) & (b ^ r))` for an add, checked on every loop exit before any use. | The trap is a side effect; LLVM must keep it in order per iteration. Only the language rule permits deferral, and only deferral lets a checked integer reduction vectorize. |

Every other optimization (GVN, LICM, SROA, vectorization, inlining beyond tier
1) is LLVM's, reached by emitting IR that meets §7.7. **Rejected:** MIR
versions of LLVM passes; they duplicate LLVM's work and add MIR invariants to
maintain.

**Two-tier inlining.** Tier 1 is `inline_tiny`. It never inlines a callee with
a loop, so the `noalias` facts of the callee's pointer parameters, which
disappear with the call, matter only for loop-free bodies of ≤ 16 statements
(**U**). Tier 2 is LLVM's inliner, under ThinLTO across partitions, with
Zaken-supplied attributes: `inlinehint` on functions of ≤ 64 MIR statements;
`cold noinline` on L17 `Panic` and on functions whose every path ends in `Fail`
or a trap; `alwaysinline` never. When LLVM inlines a call, it keeps the
callee's `noalias` parameters as scoped alias metadata itself. The `inline`
section carries everything these attributes need, because they derive from
signatures (`api`) and MIR sizes.

### 7.7 IR-shape invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-CG-16 | **Promotable locals.** Every MIR local becomes one `alloca` in the entry block, accessed by whole-value or constant-field loads and stores, so `SROA`/`mem2reg` promote it. A local is address-taken only if `LocalDecl.borrowed` (INV-MIR-21). Single-assignment temporaries used once in their block are SSA values with no `alloca`. | SHAPE golden: no `alloca` survives `O1` in a function whose locals are all unborrowed scalars |
| INV-CG-17 | **Memory operations only for memory.** Loads and stores appear only for places reached through `Deref`, `DerefRaw`, `Index`/`Range` of memory, borrowed locals and aggregates above two words; a `Copy` of an unborrowed scalar local is a register use. | IR-shape test per catalog form |
| INV-CG-18 | **Aggregates follow the ABI table.** Values of at most two words cross calls as split scalars (§7.3); larger ones by pointer or `SRet`; no LLVM first-class aggregate is passed by value except the returned pair. Aggregates of ≤ 16 bytes are copied with typed loads and stores, not `memcpy`. | ABI conformance and IR-shape tests |
| INV-CG-19 | **Canonical loops.** Each MIR `Loop` scope becomes a natural loop with one preheader, one latch and dedicated exit blocks (LoopSimplify form; MIR is reducible, INV-MIR-15). Counters from `for` over `Range` are promotable locals compared against a loop-invariant bound. | IR-shape test; vectorization remarks on D1 kernels |
| INV-CG-20 | **No assumed overflow facts.** Zaken never emits `nsw`, `nuw` or `exact`. Trapping arithmetic is `llvm.*.with.overflow` plus a cold branch; LLVM derives `nsw` itself where it proves the branch dead. `std/core/unchecked` arithmetic is wrapping. | IR grep test over the corpus: no `nsw`/`nuw` before optimization |
| INV-CG-21 | **No `undef`; `freeze` only in `unsafe`.** Zaken emits no `undef`, and safe code produces no poison: the moves analysis forbids reads of uninitialized places, and INV-CG-20 forbids poison flags. In `unsafe` code, the result of a U4 union read or a U6 `mem.Bits` reinterpretation is `freeze`d before a branch, switch or index uses it. | IR grep test; the oracle (D-81) reports the precondition violation itself |
| INV-CG-22 | **Lifetime markers.** In `release` and `small`, `llvm.lifetime.start/end` bracket the `alloca` of every borrowed local or local above 16 bytes at its `StorageLive`/`StorageDead`, so stack colouring overlaps disjoint locals. | Frame-size test (§7.12): two disjoint 4 KiB buffers share one slot |
| INV-CG-23 | **Constants are data.** A `ConstValue::Blob`, `Str` or `Bytes` is a private `unnamed_addr constant` global; a placement of it is one `memcpy` or a direct use (REQ-CG-10). | Pathology fixture |
| INV-CG-24 | **Cold by construction.** Every branch into a block that reaches only `Fail`, a failed `Check`, `Trap`, `Unreachable`, a `Cleanup { failure: true }` run, or an allocator's exhaustion edge carries branch weights 1:2000 (**U**); calls of `Panic` and `Trap` are `cold noreturn`; a fallible call's status test uses `llvm.expect` toward success. | IR-attribute test; D1 kernels show the panic blocks outside the loop body |
| INV-CG-25 | **Debug info survives optimization.** In `release` and `small`, every user local and parameter gets a debug variable on its `alloca` before promotion, so `SROA`/`mem2reg` turn it into location records; inlined code (both tiers) carries inlined-at scopes from the Optimized MIR span table. | REQ-CG-17 |

### 7.8 Borrow facts to LLVM facts

This table is normative (INV-CG-15). Each row's premise is computed from the
callee's `CallSig` (05 §3.4), the parameter's type and `PropsReader`, never
from a body (INV-CG-3). **Global exclusion:** rows B3, B4 and B5 never apply
to memory whose type contains `Interior` (06 R13, INV-CG-12). A row that
proves nothing for a case is simply not applied; the fallback is fewer
attributes, never a weaker check.

| Row | Zaken fact | LLVM fact | Proved by |
| --- | --- | --- | --- |
| B1 | A view pointer: by-reference look or `change` parameter, `view T`, `change T`, the data pointer of `T[]`, `change T[]`, `str`; and raw `*T`, `*change T`, `T[*]` (not `?`) | `nonnull` | Views are created only from places (06 R14) and are valid while live (R17); layout rule 6 makes empty slices non-null; `IntToPtr` yields `?*T` (D-204) |
| B2 | By-reference parameters and `view T`/`change T` of sized `T` | `dereferenceable(size_of T)`, `align(align_of T)` | The callee holds the argument's loan for the whole call (05 `Call` row), and a move or drop of the referent conflicts with it (R18), so it stays allocated. Not for slices (dynamic length) or raw pointers |
| B3 | Look by-reference parameters, `view T`, and the data pointer of a look `T[]` or `str` | `readonly` | R16 and R20: a look access cannot write, and a `change` view reached through it is read-only |
| B4 | The same parameters as B3 | `noalias` | R18: no exclusive loan overlaps a live shared loan, so nothing writes the memory during the call |
| B5 | `change` parameters, `change T`, the data pointer of `change T[]` | `noalias` | R18 (an exclusive loan conflicts with every other access) and R14 (two-phase activation at the call, so no other argument aliases); R19 (move-only) |
| B6 | A pointer parameter that is neither a dependency source (R5–R9, `ParamSig.source = NotASource`) nor a W1 flow source (R11, `w1_source`) | `nocapture` | R4 (a view never enters an owned value, a global or a `take` function value), R22 (only declared dependencies reach the result), R11 (only declared flows reach `change` parameters), R27 (a scope inside the callee joins before it returns) |
| B7 | The result of `Allocate` and `Remap` of a `mem.Allocator` conformance (L15), and of the `HeapOp` lowering | return `noalias` on an outlined call; for an inlined fast path, `!alias.scope`/`!noalias` metadata separating the returned block from the allocator's state (16 §7.1) | **Not a view rule:** the allocator contract of 12-std and design/16 (an obligation of the allocator's `unsafe` code, U2/U3), checked by the oracle's provenance model (08 §7.3) |
| B8 | Several exclusive views returned by one call (R19 splits: `SplitAt`, `GetDisjointMut`) | a distinct `!alias.scope` per result, with `!noalias` of the others on every access through each, while all are live | R19: such results conflict only with their source; Std's `unsafe` implementation carries the obligation |
| B9 | Loads through a static view (`static str`, `static T[]`, `static view T`) and vtable loads | `!invariant.load`; static data and vtables are `constant` globals | R3 (static views point to immutable literals, `const` items and `embed` data); vtables are read-only by layout rule 9 |
| B10 | Scalars with invalid values: `bool`, enum tags, `rune`, `int` lengths (`Len`, a slice's length) | `range` parameter attribute and `!range` load metadata: `[0, 2)`, `[0, cases)`, `[0, 0xD800) ∪ [0xE000, 0x110000)`, `[0, 2⁶³)` | **Not a view rule:** type validity (layout rules 1 and 4; checked conversions trap, 05 §4.8.3) |
| B11 | Every parameter, return value and load of a scalar, pointer or padding-free aggregate | `noundef` | **Not a view rule:** the moves analysis (07 §7.1) rejects reads of uninitialized places, and INV-CG-20/21 exclude poison |
| B12 | Every Zaken function and call, and every `extern` call | `nounwind` | **Not a view rule:** panics abort (D-Q7, 05 §5.2); foreign code must not unwind into Zaken (15 INV-FFI-10) |
| B13 | A view-typed value loaded from memory (a field of a view struct, an element of an array of views) | `!nonnull`, `!dereferenceable`, `!align` on the load | R17: loading a view is a use, legal only while its loans are live, so its referent is allocated at that point |
| B14 | `SRet` and `ErrSlot` pointers | `noalias nonnull dereferenceable align` | 05 RP-1 and RP-4 place a result only into a slot that no argument mentions; R18 forbids an argument loan on it |
| B15 | A `take` parameter passed by pointer (above two words) | `noalias nonnull dereferenceable align` | The value was moved (R18: a move conflicts with every loan of the place), so the callee is its only holder |

Rejected rows: type-based alias analysis (`!tbaa`), because `mem.Bits` and
raw pointers can reinterpret memory and B4/B5 already give stronger facts;
`dereferenceable` on raw pointers, which may point one past an allocation.

### 7.9 Allocators, dynamic dispatch and SIMD

**Allocation monomorphizes on the allocator type (D-104, D-105).** A container
`List[T, A]` calls `A`'s allocator members directly, so with a static or
borrowed allocator the call is an ordinary direct call that tier 1 or LLVM
inlines. Example: pushing in a loop into a `List[int]` over a borrowed
`mem.Bump` (D-213; built by `Bump.Over(change buf: u8[])` or, hosted,
`Bump.Reserve(bytes, page)`). The typed slot admits it without adaptation, and
`Bump.Failure` is `mem.OutOfMemory`, so the failure is named (D-210, D-305):

```zaken
// corpus: accept
// IN-4: the result's omitted allocator is A; IN-6: under a borrowed handle the list borrows `alloc`.
import std/mem

export func Squares[A: mem.Allocator](n: int, in alloc: A): List[int] fails A.Failure {
    var out = List[int].New()                    // A inferred from the forwarded `in` (IN-5)
    for i in 0..n {
        try out.Push(i * i)
    }
    return out
}
```

In `Squares[A = mem.Borrowed[mem.Bump]]`, `out.Push` inlines to a
length-capacity compare whose growth side is a cold call of the non-generic
growth core; that core calls `Bump.Allocate`, which inlines to pointer
arithmetic and one compare (the untyped form `in alloc` would instantiate at
`S = mem.Aborting[mem.Borrowed[mem.Bump]]`, adding one never-taken branch,
IN-3). The companion golden is the bump loop of
[16-memory-control](16-memory-control.md) §7.1, whose text is the expected IR
of `Arena.New` in a loop (REQ-MEM-20); both are golden tests of §7.11 and use
B7:

```text
; Bump.Allocate(size, align) after inlining: no call, no vtable
  %cur  = load ptr, ptr %bump.cur
  %pad  = …                                       ; (-ptrtoint %cur) & (align - 1): two ALU ops
  %p    = getelementptr i8, ptr %cur, i64 %pad
  %next = getelementptr i8, ptr %p, i64 %size
  %end  = load ptr, ptr %bump.end
  %fits = icmp ule ptr %next, %end                ; the one compare
  br i1 %fits, label %ok, label %exhausted, !prof !cold   ; INV-CG-24
ok:
  store ptr %next, ptr %bump.cur                  ; %p is the new block
```

With `A = mem.AnyAlloc`, the only erased allocator, the same growth core loads
`Allocate` from the vtable and calls it indirectly: the one place allocation
pays a vtable. `zaken query instances --size` (REQ-CG-16) shows the separate
instances per allocator type that this costs in code size.

**Devirtualization of `any I`.** When the concrete type behind an `any I` is
known after inlining or instantiation, LLVM devirtualizes the call itself: the
vtable is a `constant` global (layout rule 9), `MakeDyn` is emitted as a
two-pointer value that `SROA` splits, and the slot load carries
`!invariant.load` (B9), so GVN forwards the function pointer and the inliner
sees a direct call. No MIR pass is needed. Golden test: `Render(w: any Writer)`
inlined into a caller that passes a concrete `File` contains a direct call of
`File.Write`.

**SIMD.** `simd.Vec[T, N]` maps to LLVM `<N x T>` through I14–I17; masks are
`<N x i1>`. Canonical loops (INV-CG-19) with the checks of §7.11 removed are
what LLVM's loop vectorizer needs; integer reductions with surviving overflow
traps are not vectorized unless D-194 is ratified. `CpuHas` (I22) supports
explicit runtime dispatch; hardware crypto kernels are `[native]` assembly
(D-217). **Not in 1.0:** automatic function multiversioning, scalable vector
types (SVE as a type), and gather/scatter beyond what LLVM's vectorizer
produces itself.

### 7.10 Object cache

Objects (and, in `release`, bitcode modules) are content-addressed by
`EmittedObject.key` (the hash of `ObjectKeyInputs`) in the persisted cache of
[01-driver-query-cache](01-driver-query-cache.md). A partition whose key is
unchanged is not emitted (early cutoff). Std's precompiled objects and bitcode
are cache entries installed with the toolchain (REQ-CG-5). The cache records,
per key, the `FuncLineMap`s of its members, which `debuginfo` needs without
re-emitting. The ThinLTO backend cache lives beside it.

### 7.11 Worked examples (golden tests)

Both are golden tests from M2 (`corpus/codegen/golden/`). A golden asserts
structural facts of the IR after `release` optimization (attributes, the
presence or absence of named branches and calls, loop vectorization remarks),
not its text.

**(a) A checked arithmetic loop.**

```zaken
// corpus: accept
export func Sum(xs: int[]): int {
    var acc = 0
    for i in 0..xs.Len() {
        acc = acc + xs[i]
    }
    return acc
}
```

Optimized MIR after `inline_tiny` inlined `Range[int].Next` and the iterator
protocol (abbreviated; `_1` is `xs`, passed by value as two scalars):

```text
bb0: _2 acc = 0; _3 n = Len(_1); _4 i = 0; Goto bb1
bb1: _5 = CmpLt(Copy _4, Copy _3); Branch(_5, bb2, bb4)          // loop header
bb2: _6 = CmpLt(Copy _4, Len(_1)); Check(_6, Bounds)            // bounds check of xs[i]
     _7 = Use(Copy (*_1)[_4]); _2 = IntAdd(Copy _2, Copy _7)    // trapping add
     _4 = IntAdd(Copy _4, 1); Goto bb1                           // Range.Next's checked increment
bb4: _0 = Use(Copy _2); Return
```

Emitted IR (excerpt), before LLVM optimization:

```text
define i64 @"zk$demo$kern$Sum$…"(ptr noundef nonnull readonly noalias nocapture align 8 %xs.ptr,
        i64 noundef range(i64 0, 9223372036854775807) %xs.len) nounwind {   ; B1, B3, B4, B6, B10, B11, B12
body:
  %inb = icmp ult i64 %i, %xs.len                       ; Check(Bounds)
  br i1 %inb, label %ok, label %panic.bounds, !prof !cold
ok:
  %p = getelementptr inbounds i64, ptr %xs.ptr, i64 %i
  %x = load i64, ptr %p, align 8, !noundef !0
  %s = call { i64, i1 } @llvm.sadd.with.overflow.i64(i64 %acc, i64 %x)
  ...                                                    ; branch on the flag to %panic.overflow, cold
  %n = call { i64, i1 } @llvm.sadd.with.overflow.i64(i64 %i, i64 1)
```

(`xs` is a look parameter of a Copy type of two words and not a dependency
source, since the result is not a view, so it travels by value as two
scalars; its data pointer carries the view rows B1, B3, B4 and B6.)

The golden asserts, after `release` optimization:

| Check | Before | After | Why |
| --- | --- | --- | --- |
| Bounds check of `xs[i]` | 1 per iteration | **0** | dominated by `i < n` with `n = xs.len`, and `i ≥ 0` from the counter starting at 0 |
| Overflow trap of `i + 1` | 1 per iteration | **0**; LLVM marks the increment `add nuw nsw` itself | `i < n ≤ 2⁶³ − 1` (B10) |
| Overflow trap of `acc + x` | 1 per iteration | **1 per iteration**, a predicted, cold-target branch | no proof exists: this is D-Q9's price, measured by REQ-CG-8 |
| Vectorized | — | **no**, without D-194; **yes**, with it (one sticky check per exit) | a per-iteration trap is an early exit with a side effect |
| Panic blocks | in the loop | outside the loop, `cold` (INV-CG-24) | |

**The joint price on one hot loop (R9-2).** For a loop
`for i in 0..xs.Len() { out.Push(xs[i] * k) }` with `out: List[int]` over a
counted arena allocator:

| Check | Count before elision | After | Elided by |
| --- | --- | --- | --- |
| Bounds check `xs[i]` | per iteration | 0 | the loop bound (LLVM, as in (a)) |
| Overflow of `i + 1` | per iteration | 0 | B10 range plus the bound (LLVM) |
| Overflow of `xs[i] * k` | per iteration | per iteration | none: the price; `+%`-style wrapping or `std/core/unchecked` is the audited escape |
| `Push` capacity compare | per iteration | per iteration | not a safety check (Std's growth logic); the growth branch is cold |
| Arena handle count (D-104) | once, at `List` creation | once | not in the loop at all: counted handles cost per container lifetime, not per allocation |

**(b) A view-returning accessor.**

```zaken
// corpus: accept
export struct Grid { cells: u8[64][64] }

extend Grid {
    export func Row(self, r: int): u8[] {     // E1: the result depends on self
        return self.cells[r][..]
    }
}
```

`self` is a look receiver and a dependency source of the result (R6 E1), and
`Grid` is 4,096 bytes, so it travels by reference. The result `u8[]` is two
words and returns in the register pair.

```text
define { ptr, i64 } @"zk$demo$grid$Grid.Row$…"(
        ptr noundef nonnull readonly noalias align 1 dereferenceable(4096) %self,   ; B1–B4, B11; no nocapture (B6)
        i64 noundef %r) nounwind {
  %inb = icmp ult i64 %r, 64
  br i1 %inb, label %ok, label %panic.bounds, !prof !cold
ok:
  %row = getelementptr inbounds [64 x [64 x i8]], ptr %self, i64 0, i64 %r
  %v0 = insertvalue { ptr, i64 } poison, ptr %row, 0
  %v1 = insertvalue { ptr, i64 } %v0, i64 64, 1
  ret { ptr, i64 } %v1
}
```

The golden asserts: `readonly noalias dereferenceable(4096)` on `%self`;
**no** `nocapture` on `%self` (marking it would let LLVM assume the returned
row cannot alias `self`, a miscompile caught by B6's differential test); the
return is a register pair, not an `SRet`; at a caller `g.Row(3)[0]` after
inlining, both bounds checks fold away.

### 7.12 Stack probes, frames and runtime intrinsics

**Probes.** Every function whose frame exceeds the target's stack-probe
interval (4 KiB on all four targets) probes each page of its frame in order
before using it (INV-CG-10): LLVM `"probe-stack"="inline-asm"` on ELF and
Mach-O and the platform `__chkstk` on Windows; Cranelift's inline probe
strategy. Smaller frames need no probe: the next push or call lands in the
guard page. The interval is a **target constant**, not an intrinsic: Std reads
it at compile time through `MetaQuery`
(`const Guard = build.Target.StackProbeInterval()`, [12-std](12-std.md) §3.3).

**Large frames (D-203, D-96).** Stack data is as first-class as heap data, so
large frames are legal and priced, never forbidden:
- above 4 KiB: probes (above);
- above 64 KiB, a quarter of the default 256 KiB task reservation
  ([10-runtime](10-runtime.md) §7.3): warning **ZK0803**, naming the largest
  locals, with fix-its to use the task scratch region, an allocator, or a
  larger `SpawnOptions.stackReserve` for the spawn that reaches it;
- no `alloca` and no variable-length arrays exist (D-96);
- `release` and `small` frames are usually smaller than `debug` frames,
  because lifetime markers let disjoint locals share slots (INV-CG-22); the
  default task reservation is sized for `debug`.

**`zaken query frame-size <function>`** reports the emitted frame size per
profile (from the backend: LLVM's stack-size section, Cranelift's frame
layout), the five largest locals with sizes, and for a spawn entry or `Main`
the deepest static call chain below it when that call graph is acyclic and has
no indirect calls; otherwise it names the first recursive or indirect call
that makes the depth unbounded.

**A stack-heavy hot loop.**

```zaken
// corpus: accept
export func Histogram(data: u8[]): int[16] {
    var counts = int[16]{}
    for b in data {
        counts[int(b >> 4)] += 1
    }
    return counts
}
```

`counts` (128 bytes) is indexed dynamically, so it stays one stack slot; `b`,
the loop pointer and the bound are registers. RP-2 places `counts` directly
into the caller's `SRet` slot, so no 128-byte copy happens on return. The
bounds check of `counts[…]` folds away (`b >> 4 ≤ 15` for a `u8`), and the
`+= 1` overflow trap remains, cold. The frame is below 4 KiB, so there is no
probe.

**Stack switch.** `StackStart` and `StackSwitch` lower to C-ABI calls of two
routines per target, written as assembly in `zaken_codegen/rt/<target>.s`,
assembled at toolchain build by LLVM's integrated assembler and shipped as one
object with Std. They save and restore the callee-saved general registers, the
callee-saved vector registers (XMM6–XMM15 on Win64, the low halves of V8–V15
on AArch64) and the stack pointer. On Windows, `StackSwitch` also saves and
restores the TEB's `StackBase`, `StackLimit` and `DeallocationStack` fields,
so `__chkstk` and guard-page handling work on task stacks; the runtime
prototype verifies this (07 §7.8). Neither debug candidate emits inline
assembly, which is why the routines are a shipped object.

**Thread slot.** `ThreadSlot` Get/Set access one static thread-local pointer
in the runtime object (initial-exec TLS on ELF, the TLS directory on Windows,
`__thread` on Mach-O); `release` inlines the access, `debug` calls two shipped
accessor routines.

**Entry.** Executables get a platform entry (`main`, or `wmain` on Windows)
that calls the lang item `RuntimeStart` with `Main`'s instance through the
driver-generated entry thunk (D-214). Freestanding builds (`--runtime none`)
emit no runtime entry; the program or, at M2, the benchmark harness supplies
one.

### 7.13 Frame pointers and unwind tables

On ELF and Mach-O every Zaken function keeps a frame pointer in every profile,
so Std's unwinder-free backtraces (12-std §3.3) and external profilers walk
the stack. On Windows every function gets unwind information
(`.pdata`/`.xdata`), which `RtlCaptureStackBackTrace` and debuggers read;
nothing unwinds through it (D-Q7). The frame pointer's price is one register
on x86_64 Linux (**E**: low single-digit percent on register-bound kernels),
measured in D1.

### 7.14 Linking

| Target | Linker | Notes |
| --- | --- | --- |
| x86_64 Windows | bundled `lld-link` | `/DEBUG:GHASH` when debug information is requested, which parallelizes PDB type merging |
| x86_64 and aarch64 Linux | `mold` if installed, else bundled `ld.lld`; bundled `ld.lld` for ThinLTO | dynamic glibc by default |
| aarch64 macOS | bundled `ld64.lld` | system `ld` as a fallback outside ThinLTO |

- **Inputs, in a response file, in this order** (15 §7.12): Zaken package
  objects and instance objects sorted by partition key; line objects; Std's
  object archive; the runtime routine object; each package's native objects in
  reverse-topological dependency order, ties broken by package name; native
  libraries in the same order; platform libraries. lld, mold and ld64.lld
  resolve archives without `--start-group`, so the order only chooses between
  duplicate archive definitions; two strong definitions are ZK0802.
- **rpath.** The copied closure of non-system shared libraries goes next to
  the output, each as a direct `DT_NEEDED` with `RUNPATH $ORIGIN` on Linux, and
  with `@rpath` install names rewritten and ad-hoc re-signing on macOS
  (`@executable_path`/`@loader_path`); Windows finds DLLs in the executable's
  directory (15 §7.12, D-239).
- **The link key (R8-7).** The `Link` product is keyed by `LinkKey` (§4): the
  linker's identity (flavour, executable hash, version), the exact arguments,
  and the content hashes of every input in link order. Changing the linker or a
  flag relinks; nothing else outside the key can.
- **Relink only.** Every edit relinks the full input list; there is no
  incremental linking and no in-place patching (D-Q25). REQ-CG-2 budgets the
  relink of a 100K-line program, which assumes mold- or lld-class throughput
  (12 §12.2 lever 8; **E**).
- The linker's own diagnostics (undefined symbols from `extern`, duplicate
  strong symbols, ZK0802) are mapped to DIAG diagnostics with the declaring
  span; nothing is printed raw.

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-CG-26 | **Atomic outputs.** The linker writes the image (and the PDB) to a temporary name in the output directory, and the driver renames it over the output only after the link succeeds; the cache records the `Link` product after the rename. A failed or interrupted link leaves the previous output intact. On Windows, an output that is running is first renamed aside (Windows permits renaming a running image), and the PDB path recorded in the image is the final name (`/PDBALTPATH`). | Fault-injection test: a link killed midway leaves the old binary runnable; a link while the old binary runs succeeds on Windows |

### 7.15 Debug information

**Default: line tables.** For each function, emission records a
`FuncLineMap` of (code offset, line relative to the function's first line,
column). How the absolute tables reach the executable depends on each target's
linker and debuggers:
- **ELF (Linux): a separate per-file line object.** Code objects contain no
  absolute lines (INV-CG-7). For each source file, `line_object` combines its
  functions' maps with the file's current line starts and emits a small object
  holding a `.debug_line` program (sequences start with `DW_LNE_set_address`
  relocated against each function symbol) **and** a `.debug_info` compile unit
  with `DW_AT_stmt_list` and relocated `DW_AT_ranges` plus one subprogram DIE
  per function, because gdb and lldb find line programs only through a
  compile unit. The line object's key is (the file's line-start hash, the
  hashes of its functions' line maps). A line inserted above a function
  re-emits **0 code objects** and **1 line object**.
- **PE/COFF (Windows) and Mach-O (macOS): line rows stay in the code objects**
  (D-62). A PDB attributes line subsections to the module that owns the code's
  section contribution, and on macOS DWARF is read from the `.o` files through
  the debug map, which does not resolve relocations to symbols defined in
  another object. Each code object's line rows are absolute, the object key
  includes the line-start hash of its members' files, and partitions are per
  file (D-202), so E1 re-emits the partitions of the touched file. Separate
  line objects on these targets remain an optional later optimization, not a
  plan.

**Per-platform strategy.**

| Target | `debug` | `release` | Full (`--debug full`) |
| --- | --- | --- | --- |
| Linux | DWARF 5 line tables in line objects | DWARF 5 line tables and variable locations in code objects | DWARF 5 variables, types and scopes in code objects |
| macOS | DWARF in the `.o` files, read through the debug map; no `dsymutil` in the edit loop | as `debug`, plus variable locations; `--dsym` runs `dsymutil` for distribution | as `release`, plus types and scopes |
| Windows | CodeView line tables in code objects; PDB by `lld-link /DEBUG:GHASH` | CodeView lines and variable locations; PDB | CodeView types and scopes; PDB |

On macOS the debug map points at cache objects, so evicting a cache entry
loses the debug information of older binaries built from it; `--dsym` is the
remedy for binaries that must keep it. Full debug information puts positions
into code objects, so E1 re-emits the affected partitions; the trade is stated
in the option's help, and the default stays line tables (12 §12.2 lever 10).
The counters `codegen.objects` and `codegen.line_objects` are reported
separately (D-62). Location indices for panics resolve through the same
tables. Optimized builds keep variable locations by INV-CG-25.

### 7.16 FFI

- **`extern "C"` declarations**: lowered with the C classifier (§7.3); the
  symbol name is the declared name or `@link_name`, unmangled.
- **`captures errno` / `captures LastError`**: right after the foreign call
  instruction, in the same machine basic block, emission inserts the platform
  read (`__errno_location()` on glibc, `__error()` on macOS, `_errno()` with
  the Windows CRT, `GetLastError()` for `LastError`) and stores the value into
  the function's `Capture(kind)` local (INV-CG-9). These are C library calls,
  not Zaken calls, so no task switch can intervene (07 §7.7).
- **The FFI bracket** (contract C3 of [10-runtime](10-runtime.md) §3.3): around
  every `extern` call, a release-store increment of the calling thread's FFI
  counter (reached through `ThreadSlot.FfiCounter`) before the call and another
  after it, so the counter is odd inside a foreign call. User `extern` calls are
  bracketed too, not only Std wrappers. Its price is two increments per call
  (REQ-RT-5: ≤ 5 ns, **E**), measured in D7.
- **Callbacks (D-83).** C function pointers are values of `extern "C" (A) => R`
  type: Zaken `extern "C" func` definitions, and C pointers. A definition is
  emitted with the C convention and exported by name. Every such body gets the
  **C10 prologue and epilogue**: when the thread slot's worker word is set,
  increment the FFI counter and the task's `callbackDepth` on entry, and the
  reverse on exit (INV-FFI-11); when it is null, nothing
  ([10-runtime](10-runtime.md) C10, D-145). The pinned-park rule is Std code
  ([15-ffi-unsafe](15-ffi-unsafe.md) §7.10). `ffi.Callback` trampolines are generated Zaken `extern "C"`
  functions, so they need nothing more from codegen. S4 guarantees that a
  C-callable definition's signature is C-representable and `fails Never`. A
  panic aborts; nothing unwinds into C (B12). Under `--runtime none` the bracket
  and the prologue increments are not emitted.
- **Variadic functions** are called through the fixed-arity shims of 15 §7.4;
  their bitcode is linked into calling partitions in `release` (§7.6).
- **Error-return traces (C9, D-144).** Per `TraceRecord` (05 §7.8), CG emits
  `p = ThreadSlot.GetTraceRing()`; `c = load u32 [p + 0]`;
  `store u64 [p + 8 + 8·c] = return address`; `store u32 [p + 0] = (c + 1) & 31`,
  against `rt.TraceRing` layout version 1 ([10-runtime](10-runtime.md) §4), and
  emits the data symbol `zaken_trace_ring_version` = 1. A CG test compares
  these offsets with `zaken_sema::layout` of `rt.TraceRing` (INV-RT-15).

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-CG-1 | wrong code | ABI mismatch between backends (a parameter split, the fallible pair, or an attribute differs) | Mixed-backend test (INV-CG-2); differential tests | Fix in `abi`; both backends must consume the change |
| FAIL-CG-2 | wrong code | C ABI misclassification of an aggregate | ABI conformance suite against clang (INV-CG-14); `check_record` | Fix the classifier; add the generated case |
| FAIL-CG-3 | wrong code | An attribute without its premise: `readonly`/`noalias` on memory reachable through `Interior`, `nocapture` on a dependency source, `range` on an unchecked value | INV-CG-15 per-row differential tests; seeded misattributions (REQ-CG-18) | Fix the row's premise in `attrs`; 3-reviewer change |
| FAIL-CG-4 | wrong code | Two instances with different bodies get one symbol (an instance-key collision, or a key missing an input) | 128-bit hash makes collisions negligible; key-completeness test; link map check for COMDAT bodies of one flavour with different sizes (cross-flavour pairs cannot occur, §4.1) | Treat as a key-completeness bug (INV-X-2) |
| FAIL-CG-5 | wrong code | `errno` read after an intervening call | INV-CG-9 disassembly test | Fix emission order |
| FAIL-CG-6 | internal error / crash | Windows task stack without updated TEB bounds: `__chkstk` faults | Runtime prototype; INV-CG-10 test on Windows | Fix in `rt/x86_64-windows.s`; 3-reviewer change |
| FAIL-CG-7 | performance cliff | LLVM super-linear time on one huge function (the 4,096-element literal took 57 s in a Buk test) | Per-function optimization timer; pathology fixtures | Constants as data blobs (D-206); functions above 50K MIR statements at `O1` |
| FAIL-CG-8 | performance cliff | Bucket-count change re-emits a whole space | `codegen.repartitions` counter | Hysteresis (§7.4); a counter above one per 100 edits in the benchmark is a gate failure |
| FAIL-CG-9 | performance cliff | Link time dominates T7 (PDB merging on Windows) | `--timings` link stage | GHASH; line tables only; if still over budget, the linker question reopens at the M4 exit |
| FAIL-CG-10 | performance cliff | Instance explosion (deep generic chains, one instance per allocator type) | Instance counter; REQ-CG-16 report; ZK0804 | Depth limit ZK0801; thin generic shells (10 §10.3 rule 2) |
| FAIL-CG-11 | internal error | Non-deterministic object bytes (unsorted symbols, backend nondeterminism) | Double-run test | Sort inputs; a backend nondeterminism is pinned or worked around in `CodegenOps` |
| FAIL-CG-12 | false rejection | None by design: code generation rejects nothing (INV-CG-1). ZK0801 is a budget, documented as such | — | — |
| FAIL-CG-13 | performance cliff | An IR shape defeats LLVM (an address-taken counter, a by-value large aggregate, a trap left inside a loop that could be outside) | INV-CG-16 to INV-CG-24 goldens; domain regressions (REQ-CG-14) | Fix the lowering or emission rule; never add a MIR copy of an LLVM pass |
| FAIL-CG-14 | performance cliff | The shoot-out picks a debug backend that later misses T4 | REQ-CG-1 at M4 | §7.5's ordered options; the target stays |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance criteria |
| --- | --- | --- | --- |
| DEL-CG-M0-1 | M0 | `zaken_codegen` and `zaken_llvm` skeletons; linker discovery and response-file invocation on the four targets | Links a C-compiled hello-world object on each host target |
| DEL-CG-M1-1 | M1 | The stack-switch and stack-start routines for x86_64 Windows and Linux (aarch64 drafts), used by the runtime prototype | The prototype's measurements (07 §7.11) are taken with these routines; Windows TEB handling verified |
| DEL-CG-M1-2 | M1 | Domain D5's runtime microbenchmarks (spawn, switch, channel round trip) against Go, Rust and Zig references, on the runtime prototype | Results recorded in the evidence store; no band gate at M1 |
| DEL-CG-M2-1 | M2 | `mono`: instance keys with `props_read`, normalization, the collector, `InstanceMir`, the instance-properties cache | The interpreter runs generic corpus programs through `InstanceMir`; INV-CG-8 (set determinism) |
| DEL-CG-M2-2 | M2 | Moved to RES (DEL-RES-M2-7, D-56): the layout rules of §7.3 (items 1–6, 8, 9) are implemented in `zaken_sema::layout`; CG reviews them against §7.3 | As DEL-RES-M2-7 |
| DEL-CG-M2-3 | M2 | **Native code for the M2 subset in both backends** (D-191): `CodegenOps` for every catalog row lowered at M2 (all but `Spawn`, `SpawnOwned`, I19–I21, I24, I25 and `extern` calls); the Zaken ABI with the fallible pair (D-190); one object per package; linking with a freestanding entry; stack probes; flavour suffixes | Differential tests interpreter vs both backends on the M2 corpus; the mixed-backend test, including fallible calls, on all four targets; INV-CG-10 |
| DEL-CG-M2-4 | M2 | **The release pipeline**: the four MIR passes (D-193), the attribute table rows B1–B6 and B8–B15, the IR-shape invariants INV-CG-16 to INV-CG-25, the `release` and `small` profiles with ThinLTO and target CPU options, the worked examples of §7.11 as goldens | INV-CG-13, 15–25 tests; goldens pass; REQ-CG-4 measured on the M2 subset |
| DEL-CG-M2-5 | M2 | **The shoot-out** of §7.5 and BOLT notes | SO-1 to SO-5 measured; the decision recorded under D-191's rule; the losing debug configuration deleted (`zaken_codegen::clif`, or LLVM `O0` as a debug profile) |
| DEL-CG-M2-6 | M2 | **The domain suite** (§10.2): harness, the reference implementations of D1 and D8, the D1 subset expressible at M2, the regression gate | REQ-CG-13 for D1 and for D8 under `--runtime none`; REQ-CG-14 live; REQ-CG-8 for D1 |
| DEL-CG-M3-1 | M3 | `abi`: the four C classifiers and `check_record` | ABI conformance suite against clang passes (INV-CG-14) |
| DEL-CG-M3-2 | M3 | Owned function values (§7.3 rule 7) and boxed environments (D-201) in both backends | ABI conformance for function values; closure corpus under the oracle and natively |
| DEL-CG-M4-1 | M4 | Both backends over `CodegenOps` for every catalog row; the attribute row B7 | Corpus and lattice: interpreter, debug and release outputs agree |
| DEL-CG-M4-2 | M4 | Partitions (D-202), symbols, the object cache, early cutoff | REQ-CG-6 for the scenarios 13 §7.8 gates by M4 |
| DEL-CG-M4-3 | M4 | Linking on the four targets with the runtime entry; runtime intrinsics; the link key; atomic outputs; native link order and rpath; the frame-size query and ZK0803 | INV-CG-10 and INV-CG-26 on all targets; Std runtime runs natively |
| DEL-CG-M4-4 | M4 | Line tables: per-file line objects on ELF; in code objects on PE/COFF and Mach-O | INV-CG-7; gdb, lldb and WinDbg show correct lines on all targets |
| DEL-CG-M4-5 | M4 | FFI: `extern`, captures, `@repr(C)`, the C3 bracket, shims linked | INV-CG-9; FFI corpus |
| DEL-CG-M4-6 | M4 | Budgets T4, T7, T8, T14 (REQ-CG-1, 2, 3, 5); D2–D4 at band; REQ-CG-8 and REQ-CG-9 for D1–D4; D8 with the runtime; REQ-CG-16 | Gated at the M4 exit; a miss is fixed or answered by a written redesign (12 §12.5) |
| DEL-CG-M5-1 | M5 | Callbacks (D-83) with the prologue and epilogue bracket; `task.Enter`; code for generated declarations; COMDAT dedup between precompiled Std and user builds; D5–D7 at band | INV-CG-4 on the flagship-2 TCP service; callback corpus; INV-FFI-11 |
| DEL-CG-M6-1 | M6 | The PGO path; the BOLT decision (D-192) | A PGO build of each flagship runs and is recorded; BOLT adopted or dropped by its rule |
| DEL-CG-M6-2 | M6 | Full DWARF and PDB; optimized debug information | Variables and types visible in gdb, lldb and WinDbg on the flagship programs; REQ-CG-17 |
| DEL-CG-M6-3 | M6 | T5 (REQ-CG-4); Std baselines within 10% (REQ-CG-7); every domain at band (REQ-CG-13) | Gated at the M6 exit |
| DEL-CG-M7-1 | M7 | Reproducible builds; frozen symbol scheme; a written statement that the Zaken ABI is unstable across toolchain versions and the C ABI is the stable one | Two clean builds on different machines produce byte-identical objects and executables |

## 10. Tests

### 10.1 Correctness tests

- **Differential tests:** every accepted corpus and lattice program runs in
  the interpreter, as a debug binary and as a `release` binary, from M2 on the
  M2 subset; the outputs, exit codes and destructor traces must agree
  (11 §11.7).
- **Attribute tests (REQ-CG-18):** per row of §7.8, a minimal function whose
  emitted IR must carry exactly the row's attributes, a program whose
  `release` output differs from the interpreter's if the row's premise is
  dropped (for B6, a returned view of `self`; for INV-CG-12, a `Cell` written
  through a look view), and a seeded misattribution in 13 TEST-S1.
- **ABI conformance:** generated `@repr(C)` structs and `extern` signatures
  (scalars, nested aggregates, floats in aggregates, over-aligned fields, up
  to 16 parameters) called in both directions between Zaken and clang-compiled
  C on each target; Zaken fallible calls between the two backends.
- **Mixed-backend test:** debug user code against release-compiled Std
  (INV-CG-2).
- **IR-shape goldens:** INV-CG-16 to INV-CG-25, the examples of §7.11, the
  `any I` devirtualization case and the allocator example of §7.9.
- **Corpus families:** `corpus/codegen/abi/*`, `corpus/codegen/layout/*`
  (niches, enums, error sets, function values), `corpus/codegen/ffi/*`,
  `corpus/codegen/probes/*`, `corpus/codegen/runtime/*` (stack switch on all
  targets), `corpus/codegen/debuginfo/*` (debugger scripts),
  `corpus/codegen/golden/*`, `corpus/codegen/placement/*`,
  `corpus/codegen/coalesce/*` (D-194).
- **Benchmark scenarios** (12 §12.6, 13 §7.8), with code-object and
  line-object counters. Pathology fixtures: the 4,096-element literal, the
  10,000-statement function, deep generic chains.
- **Determinism:** double-run and randomized-thread-count builds of the
  benchmark programs compare object bytes (INV-CG-8).

### 10.2 The domain benchmark suite (pre-registered, D-198)

Each domain has Zaken kernels and reference implementations in Zig and Rust,
and in Go where the comparison is meaningful, committed with the suite and
pinned to compiler versions in its lock. Reference builds use each language's
release mode (Zig `ReleaseFast` and `ReleaseSafe` both reported; Rust
`--release` with `codegen-units=1` and LTO; Go default). **Parity** is the
ratio of Zaken's `release` time to the best reference's time, geometric mean
over the domain's kernels. Every band is **U**: a target, registered before
any measurement exists.

| Domain | Kernels | References | Band (ratio ≤) | Lands |
| --- | --- | --- | --- | --- |
| D1 Compute | n-body, spectral norm, Mandelbrot, blocked matrix multiply, fannkuch-redux, an integer dot product, a `simd.Vec` dot product | Zig, Rust, C (as a ceiling) | 1.05 against the best of Zig `ReleaseSafe` and Rust; Zig `ReleaseFast` reported | M2 (frame-array subset), M4 (full) |
| D2 Parsing and formatting | JSON to a tree and streaming; integer and float parsing (Eisel–Lemire); shortest float printing (Ryu); `$"…"` into a fixed buffer; CSV tokenizing | Zig `std.json`/`std.fmt`, Rust `serde_json`/`ryu`/`lexical`, Go `encoding/json`/`strconv` | 1.10 against the best of Zig and Rust | M4 |
| D3 Allocation-heavy structures | binary trees, a hash map with insert/lookup/remove churn, a B-tree, a pooled graph; each run with a bump/arena, the general-purpose heap and the C heap | Zig (`ArenaAllocator`, `GeneralPurposeAllocator`, `c_allocator`), Rust (`bumpalo`, the system allocator), Go (garbage-collected) | arena/bump 1.05 against Zig's arena; general-purpose 1.10 against Rust's system allocator | M4 |
| D4 Strings and bytes | UTF-8 validation, substring search, word frequency, base64, hex, line splitting | Zig `std.mem`/`std.unicode`, Rust `memchr`/`std`, Go `strings`/`bytes` | 1.10 against the best of Zig and Rust | M4 |
| D5 Concurrency | one million spawn-and-join tasks; channel ping-pong latency; fork-join parallel sum and sort; contended mutex; idle-task memory | Go goroutines, Rust `tokio` and `rayon`, Zig `std.Thread.Pool` | throughput 1.10 against `rayon`; spawn and switch 1.5 against Go; idle-task memory: a stated loss (12 §12.8) | M1 (microbenchmarks, recorded), M5 |
| D6 I/O | sequential file read, many small files, TCP echo throughput and p99 latency, an HTTP/1.1 small-request server | Rust `std` and `tokio`, Go `net`/`net/http`, Zig `std.net` | throughput 1.10 against Rust; p99 latency 1.20 against the best | M5 |
| D7 FFI round trips | an empty C call; a C call with `errno` capture; a `qsort` callback; sqlite insert and select through the safe binding | Zig, Rust, Go `cgo` | plain call: the best reference plus the C3 bracket price; callbacks 1.10 | M4 (calls), M5 (callbacks) |
| D8 Startup and size | process start to exit for hello world; stripped binary size (REQ-CG-15) | C, Zig, Rust, Go | startup 1.5 against C | M2 (`--runtime none`), M4 (runtime) |

From M2, no milestone claims performance without running its domains;
REQ-CG-13 and REQ-CG-14 are the gates. After the design freeze, every merged
language or runtime feature carries its delta on this suite or a written
zero-cost argument (D-94).

## 11. Review checklist

1. Does the change name its `DEL`, `INV` and `REQ` IDs?
2. Does any code-generation decision read a function body other than the one
   being emitted, or any source position outside `debuginfo` (INV-CG-3,
   INV-CG-7)?
3. Do both backends get the change through `abi` and `CodegenOps`, with no
   per-backend ABI logic?
4. Is every new object input part of `ObjectKeyInputs` (INV-CG-6), and every
   new link input part of `LinkKey`?
5. Are all orderings (members, symbols, sections, linker inputs) sorted by key
   (INV-CG-8)?
6. Does a new or changed attribute come from a row of §7.8 with its premise,
   an attribute test and a differential test (INV-CG-15)?
7. For runtime routines: are the callee-saved register sets complete for each
   target, and is the Windows TEB handled?
8. Did the work counts (REQ-CG-6), the relevant time budgets and the domain
   gate (REQ-CG-14) run?
9. Is any new MIR pass one of the four of §7.6, and does any new emission rule
   keep INV-CG-16 to INV-CG-25?

## 12. Resolved contradictions

None open (D-89). Former items are closed: the instance-properties function (00 §5);
`mem.Interior[T]` (D-60, INV-CG-12); the layout function (D-56); owned
function values (D-201, §7.3 rule 7); E1 per target (D-62, D-165, D-202). Layout-shape
sharing is post-1.0 (D-Q15) and is not prototyped.
