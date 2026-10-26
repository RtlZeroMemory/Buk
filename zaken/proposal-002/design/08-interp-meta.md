# Zaken engineering design: interpreter, oracle and metaprogramming (INT)

Status: final design for approval ([00-architecture](00-architecture.md)). Nothing here is implemented, and no number
in it is a measurement; numbers are labelled **D** (derived), **E** (estimated) or **U** (unanchored). The normative
sources are [../08-metaprogramming.md](../08-metaprogramming.md), the oracle row of [../11-compiler.md](../11-compiler.md)
§11.7, [../04-memory.md](../04-memory.md) §4.13, and decisions D-95, D-106 and D-170–D-183 of
[../17-open-questions.md](../17-open-questions.md). Where the chapter's prose and this document differ, this document
wins (D-101). The borrow checker that the oracle tests is [06-borrowck](06-borrowck.md).

## 1. Purpose and scope

`zaken_interp` executes MIR. One execution engine serves three modes:

| Mode | Used for | Checks |
| --- | --- | --- |
| **Const** | `const` items and `const assert`, `const` parameters, `requires`, type functions, derivers, constructed declarations, module splices, collections | bounds, allocation liveness, initialization, alignment, value validity, budgets, hermeticity |
| **Build** | `build.zk` | Const, plus one capability: declaring build actions |
| **Oracle** | every accepted corpus and lattice program, Std's tests, and the **verification run** of a compile-time evaluation that reached user `unsafe` code (D-174, §7.3) | Const, plus concrete provenance in the Tree Borrows style, protectors, dynamic drop flags, data races between tasks, and catalog conformance |

In scope:
1. The value representation, the emulated byte-addressed heap with provenance, frames, the step and memory budgets.
2. Dynamic drop flags on MIR taken **before** drop elaboration.
3. Unsafe code at compile time: Std's trusted code and verified user code (D-174).
4. The oracle mode, its violation classes, its catalog check and its independence from `06-borrowck`.
5. Compile-time evaluation: requests, keys, read-sets, hermeticity, `embed`, the upstream-only rule, taint (D-176) and
   budgets at cache-miss scale (D-179).
6. Reflection and its recording (D-175); typed `quote` and materialization (D-172); `@derive` with field-derived bounds
   (D-173); constructed declarations (D-171); module splices and the generated-declarations layer (D-178); collectors
   (D-177); `.zaken/gen` and `zaken expand`.
7. The build program: graph construction, actions, `CImport` (D-181) and sandboxing.
8. Compile-time debugging: origin chains, `meta.Log`, stepping (D-180).

Non-goals:
- **Static analysis of any kind.** That belongs to `zaken_mir::analysis` (00 §2). The interpreter never decides
  whether a program is well-formed. It executes the program and reports what it observed. Type-checking a `quote` at
  its definition is S4's work (§7.10, [04-types-hir](04-types-hir.md)); this document states what S4 must check.
- **A third IR.** The interpreter runs MIR directly. Its per-function `FrameLayout` is a side table of slot offsets
  that lowers nothing (§7.1).
- **A JIT.** Weak-memory modelling: atomics are sequentially consistent in the oracle (FAIL-INT-1 names the blind
  spot).
- **Staged generics, body transforms, quoted closures and function-body reflection**
  ([../08-metaprogramming.md](../08-metaprogramming.md) §8.13; D-182).
- **Executing build actions.** The driver does that (§2).

## 2. Owner

| Module | Contents |
| --- | --- |
| `zaken_interp::value` | `Immediate`, `Pointer`, `ConstValue` |
| `zaken_interp::memory` | allocations, init masks, provenance maps, the emulated allocator, the evaluation arena (`meta.Arena`) |
| `zaken_interp::provenance` | the Tree Borrows tree, retags, protectors (Oracle only) |
| `zaken_interp::frame` | frames, `FrameLayout`, dynamic drop flags |
| `zaken_interp::exec` | `execute`: the one exhaustive match over `MirOp` (INV-X-4); the step counter |
| `zaken_interp::intrinsics` | the compiler intrinsics, including `MetaQuery`, `MetaEmit` and `BuildDeclare` (12-std I23–I25) |
| `zaken_interp::platform` | the virtual platform shims for Oracle mode |
| `zaken_interp::sched` | interpreted tasks, the seeded scheduler, the race detector |
| `zaken_interp::oracle` | the violation report and the catalog observer |
| `zaken_interp::comptime` | requests, read-sets, the hermetic environment, the upstream check, taint, the unsafe class, budgets, `embed` |
| `zaken_interp::reflect` | reflection handles and tables; answer recording; `Collect` |
| `zaken_interp::quote` | template instances, hole substitution, applied holes, hygiene, the origin map, materialization |
| `zaken_interp::gen` | the derive, constructed-declaration and module-splice drivers |
| `zaken_interp::buildprog` | `build.Graph` construction |
| `zaken_interp::debug` | breakpoints, step events and replay-to-step for `expand --debug` |

Outside the crate, but specified here:
- `zaken_driver::genfiles` writes `.zaken/gen`.
- `zaken_driver::actions` executes, caches and sandboxes build actions.
- `zaken_driver::cc` runs the bundled clang, `llvm-ml` and the clang AST bridge as sandboxed actions;
  `zaken_sema::cimport` is the pure mapping from the bridge's declaration table to Zaken modules. Both are specified
  in [15-ffi-unsafe](15-ffi-unsafe.md) §2 and §7.2; this document only declares them as build actions (§7.12).
- `zaken_driver::dap` is the Debug Adapter Protocol front end of `zaken expand --debug` (§7.16).
- `zaken expand` is a CLI command.

Review tier: **three reviewers** for `memory`, `provenance`, `frame`, `exec`, `sched` and `oracle`, which is the
provenance model in the soundness core (00 §10), and for `comptime`'s unsafe-class logic (§7.3), which decides what
reaches `.zki`. One reviewer suffices for the rest.

**Size budget.** The crate is 15–25K lines, excluding generated catalog code:

| Part | Lines |
| --- | --- |
| `exec` | ≈4K |
| `memory` + `provenance` | ≈4.5K |
| `intrinsics` + `platform` | ≈3K |
| `sched` | ≈2K |
| `comptime` | ≈2K |
| `reflect` | ≈2.5K |
| `quote` | ≈3.5K |
| `gen` + `buildprog` | ≈2.5K |
| `debug` | ≈0.5K |
| **Total** | **≈24.5K** (E) |

The driver parts are budgeted separately: the gen writer ≈1K lines, actions and sandbox ≈3K lines, the DAP front end
≈1K lines. `cc`, the bridge and `cimport` are budgeted in design/15.

## 3. Interfaces

```rust
// zaken_interp
pub enum Mode { Const, Build, Oracle(OracleConfig) }

pub fn evaluate(req: &EvalRequest, env: &EvalEnv<'_>) -> EvalResult;
pub fn verify(req: &EvalRequest, env: &EvalEnv<'_>) -> EvalResult;   // the same request in Oracle mode (D-174)
pub fn run_oracle(entry: OracleEntry, env: &EvalEnv<'_>, cfg: &OracleConfig) -> OracleReport;

pub struct EvalRequest {
    pub site: EvalSite,
    pub callee: mir::InstanceRef,          // the function to run, fully instantiated
    pub args: SmallVec<[ConstValue; 4]>,
    pub demanded_by: Demand,               // Signature(ModuleId) | Body | Build | Tool
}
pub enum EvalSite {                        // every site names its package: the scope of `Collect` (D-177)
    Const(DeclId),
    ConstParam { item: DeclId, index: u16 },
    Requires(DeclId),
    TypeFunction { func: DeclId, args: TypeArgsId },
    Derive { target: DeclId, interface: DeclId },
    Construct(DeclId),                     // `struct N[…] = $(e)` / `enum N[…] = $(e)` (D-171)
    Splice { module: ModuleId, index: u16 },
    BuildProgram(PackageId),
}

pub struct EvalEnv<'a> {
    pub mir: &'a dyn MirProvider,          // MIR **before drop elaboration**, by instance
    pub catalog: &'a catalog::Catalog,
    pub layouts: &'a dyn LayoutLookup,     // zaken_sema::layout (D-56)
    pub decls: &'a dyn ReflectSource,      // signatures, decl tables, shapes, conformance index, attributes
    pub collect: &'a dyn CollectSource,    // `collect` sections of the demanding package's closure (D-177)
    pub options: &'a BuildOptions,         // target and options; every read is recorded
    pub files: &'a dyn InputFiles,         // embed: manifest input roots only
    pub trust: &'a TrustTable,             // which packages are the toolchain's Std; which may contain unsafe (09 §9.6)
    pub budget: Budget,                    // steps, bytes (D-179)
    pub debug: Option<&'a dyn DebugHooks>, // only under `expand --debug` (§7.16); never part of a key
    pub counters: &'a zaken_base::Counters,
}

pub struct EvalResult {                    // the S7 fact (00 §5)
    pub outcome: EvalOutcome,              // Value(ConstValue) | Fragments(Vec<GeneratedFragment>)
                                           // | Members(GeneratedFragment) | Graph(BuildGraph) | Failed(EvalFailure)
    pub reads: ReadSet,                    // everything read, with answer hashes (§4.6)
    pub taint: Taint,                      // { target: bool, options: bool } (D-176, §7.8)
    pub unsafe_reached: UnsafeReach,       // None | Trusted | User; User only after verify() succeeded (D-174)
    pub steps: u64,
    pub bytes_peak: u64,
    pub log: Arc<[LogLine]>,               // meta.Log output; stored beside the result, excluded from its hash (D-180)
}

pub struct OracleReport {
    pub verdict: OracleVerdict,            // Clean | Abort(AbortKind) | Violations(Vec<Violation>) | Unsupported(String) | Budget
    pub catalog_mismatches: Vec<CatalogMismatch>,
    pub schedules_run: u32,
}
```

**Dependency injection.** S3 and S4 (`zaken_sema`) demand S7, but `zaken_sema` lies to the left of `zaken_interp`
(00 §2). The interface is therefore defined on the left and implemented by the driver:

```rust
// zaken_sema::eval (owned by RES/TYP; declared here for the contract)
pub trait EvalProvider: Sync {
    fn eval(&self, req: EvalRequest) -> Arc<EvalResult>;   // a driver query, cached by key
}
```

`zaken_driver` implements the trait by calling `zaken_interp::evaluate` inside a query, and `verify` when the result
is `User` class (§7.3). The query engine detects cycles and reports them (ZK0631; ZK0660 for collections).

**Facts read:**
- MIR before drop elaboration;
- catalog rows, for dispatch names and for their declared effects (Oracle check);
- layouts;
- signatures, declaration tables, shape hashes, the conformance index and attribute values (reflection, method
  dispatch);
- `collect` sections (D-177);
- build options and the target.

**Facts never read:** `MoveFacts`, `LoanFacts`, `FinishFacts`, `ErrorFacts`, `TaskFacts`, the D-88 effect facts, and
every kind property in the oracle path (INV-INT-2). Reflection never reads a body (D-183).

**Facts produced:** `EvalResult` (00 §5, S7), and through it the `GenDecls` layer (§7.11) and the `comptime` section
payloads. `OracleReport` is a test product, not a compiler fact.

## 4. Data structures

### 4.1 Values and memory

```rust
pub enum Immediate {                       // locals never address-taken, in Const and Build modes
    Uninit,
    Scalar { bits: u128, size: u8 },
    Pair(Scalar, Scalar),                  // fat pointers: (ptr, len), (data, vtable)
    Ptr(Pointer),
}
pub struct Pointer { pub alloc: AllocId, pub offset: u64, pub tag: TagId }   // TagId::NONE outside Oracle

pub struct Allocation {
    pub bytes: ArenaSlice<u8>,
    pub init: InitMask,                    // run-length bit ranges
    pub prov: ProvMap,                     // sorted (offset, AllocId, TagId) for every stored pointer
    pub kind: AllocKind,                   // Stack(FrameId) | Heap | EvalArena | Static | Const | Reflection
    pub align: u8,
    pub state: AllocState,                 // Live | Freed (a tombstone kept: IDs are never reused)
    pub tree: Option<BorrowTreeId>,        // Oracle only
    pub interior: RangeSet,                // bytes inside `@interior` types (Cell, RefCell)
}
```

- **Addresses.** An address is deterministic: `base(alloc) = id · 2³² + 0x1000`, so a pointer cast to an integer is
  reproducible. Integer-to-pointer casts get wildcard provenance in Oracle mode, as Miri's permissive mode does, and
  are reported as `info`.
- **Local placement.** Before running a function, a pre-scan of its MIR marks every local that is ever borrowed, has
  its address taken, or (in Oracle mode) has a type whose layout contains a pointer. Those locals live in a stack
  allocation, and the rest are `Immediate`. This is the main reason Const mode can meet its speed target.
- **The evaluation arena.** `meta.Arena` (D-170) is an allocator value of the compile-time-only type
  `meta.EvalArena`: static class, `Failure = Never` (§7.3). Its allocations are `EvalArena` allocations: never freed during the evaluation, so a
  `meta.Freeze` view into them (§7.9) stays valid, and released or interned when the evaluation ends.
- **Interning.** At the end of an evaluation, `ConstValue = { bytes, relocs: Vec<(offset, Reloc)> }` interns every
  allocation reachable from the result as a read-only static allocation, hashed by content. A `Reloc` targets an
  interned allocation or a non-capturing function (a function value with no environment), so a constant may hold a
  table of function references (§7.15). A constant whose type needs drop is rejected (ZK0622), because a constant is
  never dropped; types such as compiled regex tables offer a `static view` form (D-55).

### 4.2 Provenance (Oracle mode)

```rust
pub struct BorrowTree { nodes: Vec<TagNode>, root: TagId }
pub struct TagNode {
    parent: TagId,
    children: SmallVec<[TagId; 4]>,
    perms: RangeMap<Perm>,                 // lazily split per byte range
    protector: Option<FrameId>,
    origin: mir::Location,                 // for the report
}
pub enum Perm { Reserved, ReservedInterior, Active, Frozen, Cell, Disabled }
```

Zaken's operations map onto Tree Borrows as follows:

| Zaken operation | Retag |
| --- | --- |
| `Borrow(look, p)`, or a shared view created from a place | child tag `Frozen`; `Cell` on `interior` ranges |
| `Borrow(change, p)`, a `change` argument | child tag `Reserved` (`ReservedInterior` on interior ranges); `Active` on first write. This matches two-phase `change` arguments (06 R14, D-52). |
| function entry: by-reference look parameter | `Frozen` with a protector for the call |
| function entry: `change` parameter | `Reserved` with a protector |
| function entry: a parameter whose layout contains pointers (`str`, `T[]`, view structs) | each contained pointer is retagged by its static mode, from the parameter's `change`/look declaration in MIR |
| raw pointer from a view (`buf.Ptr()`) | no retag; inherits the tag (Std `unsafe` acts under the view's authority) |
| static and `Const` allocations | root `Frozen`; writes are violations |
| drop or free | a write access to every byte, then deallocation. Freeing under a live protector is a violation. |

Reads and writes follow the Tree Borrows transition tables for child and foreign accesses. An access through a
`Disabled` tag, or one that would disable a protected tag, is a violation.

### 4.3 Frames and dynamic drop flags

```rust
pub struct Frame {
    instance: mir::InstanceRef,
    layout: Arc<FrameLayout>,              // cached per MIR hash: slot offsets, sizes, placement
    locals: ArenaSlice<LocalSlot>,         // Immediate or stack-allocation pointer
    init: BitSet<FieldPathId>,             // dynamic drop flags, per local and per moved-out field path
    block: BlockId, stmt: u32,
    ret: Option<(FrameId, mir::Place)>,
}
```

MIR before elaboration carries `Drop(place)` at every scope exit for every local that needs drop, plus `StorageDead`.
The interpreter manages the init bits itself:
- it sets them on assignment;
- it clears them on a move-out, as the catalog row's `moves` field says;
- at `Drop(p)` it runs drop glue only for the initialized parts.

The drop glue is computed by the interpreter from the type's structure: the user `Drop` first, then the fields in
reverse order. A `take self` method ends with field drops that skip `Drop`, because MIR marks the place as
`DropFields`. This is deliberately a second implementation of drop order, independent of ANL's elaboration.
Differential testing against native code reconciles the two (FAIL-INT-3).

### 4.4 Tasks (Oracle mode)

- An interpreted thread is a stack of frames.
- Std's runtime is Zaken code. The `StackSwitch` intrinsic switches the interpreter between fiber stacks, and OS
  threads are interpreter threads.
- A seeded scheduler preempts at atomics, stack switches and blocking platform shims.
- **Races.** Every non-atomic access updates a FastTrack-style vector-clock shadow per 8-byte range. Atomics and the
  runtime's park and wake synchronize the clocks.

### 4.5 Metaprogramming values

```rust
pub struct MetaHandle { pub kind: MetaKind, pub id: u32 }      // stored as a scalar pair in interp memory
pub enum MetaKind { Type, Param, Decl, Field, Case, Func, Module, Code, Expr, Name, Entry, Site, Attribute }

pub struct QuoteTemplate {                 // produced by S4 for each quote, after checking it (§7.10)
    pub tree: syntax::GreenNodeId,         // the quoted syntax, from the source file
    pub form: QuoteForm,                   // Expr | Items | StructMembers | EnumMembers | Arms
    pub hygiene: Vec<HygieneEntry>,        // per identifier token in reference position
    pub holes: Vec<HoleSig>,               // one per `$(…)`, in source order
    pub defers: bool,                      // true iff some hole defers checks (§7.10, level 2)
    pub span: AnchoredRange,               // the quote's own source span: the first origin frame (D-180)
}
pub enum HygieneEntry { Resolved(ItemRef), BoundInside(u32), LandingSelf, Literal }
pub struct HoleSig { pub position: HolePos, pub ty: TypeId, pub applied: Option<u8> } // arity when written `$(e)(…)`
pub enum HolePos { Expr, Elements, Stmts, Type, FieldName, DeclName, RefName, Items, Members, Cases, Arms,
                   CasePattern, Binder, Literal }

pub struct GeneratedFragment {
    pub tree: syntax::GreenNode,           // a typed syntax tree, never text
    pub hygiene: HygieneTable,
    pub node_origin: NodeOriginMap,        // every node → (TemplateId, template node, hole index if substituted)
    pub origin: Origin,                    // generator, site (derive, construct, splice), input hash
}

pub struct GenDecl {                       // one entry of the GenDecls layer (§7.11, D-178)
    pub name: Symbol, pub kind: DeclKind, pub export: bool,
    pub site: GenSite,                     // Splice { index } | Construct(DeclId)
    pub output_index: u16,
    pub header: SyntaxRef, pub body: Option<SyntaxRef>,     // into the fragment tree
    pub header_hash: Hash256, pub body_hash: Option<Hash256>, // position-free, as for source (D-67)
    pub taint: Taint, pub unsafe_reached: UnsafeReach,
}

pub struct CollectEntry {                  // one row of a module's `collect` section (§7.15, D-177)
    pub registry: StableItemKey,           // R
    pub item: ItemRef,                     // the registrant
    pub kind: DeclKind,
    pub payload: Option<(ConstEnc, Hash128)>, // `@register(r)`: the constant r
}

pub struct BuildGraph { pub actions: Vec<Action>, pub provides: Vec<(ModuleName, ActionOutput)> }
pub enum Action {
    CImport { headers: Vec<InputPath>, defines: Vec<(String, Option<String>)>, include: Vec<InputPath>,
              bind: Option<InputPath>, module: ModuleName },        // design/15 §7.2 (D-181)
    CompileC { sources: Vec<InputPath>, lang: SrcLang, flags: Vec<String> },
    Link { lib: String },
}
```

### 4.6 The read-set of an evaluation

```rust
pub enum EvalRead {                        // recorded in order; each entry carries the hash of its full answer
    Mir     { instance: InstanceKey, hash: Hash128 },               // first entry to each function
    Item    { key: StableItemKey, hash: Hash128 },                  // a signature or `api` entry read (`f.Signature()`, `AsFunc`)
    Shape   { decl: StableItemKey, hash: Hash128 },                 // Fields(), Cases() (D-175)
    TypeOf  { member: (StableItemKey, Symbol), ty: StableTypeKey }, // f.Type()
    Layout  { ty: StableTypeKey, target: TargetId, hash: Hash128 }, // SizeOf, AlignOf, OffsetOf, TypeQuery folds
    Props   { ty: StableTypeKey, hash: Hash128 },                   // IsCopy, IsView, NeedsDrop, IsLocal
    Attrs   { decl: StableItemKey, hash: Option<Hash128> },         // attribute list; None = no attributes
    Conf    { ty: StableTypeKey, iface: StableItemKey, hash: Option<Hash128> }, // Implements; None = absent
    ModDecls{ module: StableModuleKey, hash: Hash128 },             // meta.Module().Decls(): names, kinds, attribute hashes
    Collect { registry: StableItemKey, scope: PackageKey, closure: Hash128, subs: Box<[(PackageKey, Hash128)]> },
    Target  { query: TargetQuery, value: Hash128 },                 // build.Target.*, CpuHas
    Option  { name: OptionKey, value: Hash128 },                    // build.Options.*, build.Mode
    Embed   { path: InputPath, hash: Hash128 },
    Const   { key: StableItemKey, hash: Hash128 },                  // an interned constant read (carries its taint and class)
}
```

The shapes follow S4's `ReadEntry` ([04-types-hir](04-types-hir.md) §3.4) where they overlap, and its principle:
every query is recorded with its full answer, never with the hash of a coarser container that might not change.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-INT-1 | **Determinism.** The same `EvalRequest` and the same read-set values give a byte-identical `EvalResult`, including its `log`. An evaluation is single-threaded, and Oracle schedules come from recorded seeds. | Double-run test; randomized host thread counts |
| INV-INT-2 | **Oracle independence.** `zaken_interp` imports nothing from `zaken_mir::analysis::*`. The modules `memory`, `provenance`, `frame`, `exec`, `sched` and `oracle` import no `TypeProps` or `InstanceProps` (kind, `local`, needs-drop); only `reflect` may. The oracle runs MIR before drop elaboration. | Architecture test over `use` paths and the crate graph |
| INV-INT-3 | **Oracle sensitivity.** Every program in the seeded-UB suite (`tests/oracle/seeded/`) produces its named violation class. The suite has at least 60 programs across every class of §7.4. | Oracle harness |
| INV-INT-4 | **Catalog conformance.** For every executed operation, the observed reads, writes, retags, moves, frees, failures, blocks and panics are a subset of the effects its `OpRow` declares. Every declared move clears the operand's init flag, and every declared loan kind matches the retag observed. | The catalog observer, on every oracle run |
| INV-INT-5 | `exec::execute` is the interpreter's only match on `MirOp`. It is exhaustive, with no catch-all arm (INV-X-4). | Source lint |
| INV-INT-6 | **Hermeticity.** An evaluation's result depends only on its request and its read-set. Changing anything outside the read-set, such as the environment, the clock, the working directory or undeclared files, leaves the result unchanged. | Mutation test over the comptime corpus |
| INV-INT-7 | **Upstream only.** An evaluation demanded by S3 for module `M`, and every deriver run for a declaration of `M`, executes no function declared in `M` or in a module not upstream of `M`. | Checked at every frame entry (ZK0630); corpus |
| INV-INT-8 | **Exact budgets.** Step and byte counts are deterministic, and exceeding a budget fails at the same step on every run. | Double-run test |
| INV-INT-9 | **Generated code is a tree.** Fragments reach S2 as syntax trees and are never re-parsed from rendered text. Rendering round-trips: `parse(render(t)) == t`. Only `CImport` output is text, because an external tool's declaration table is mapped to text by the pure `cimport` ([15-ffi-unsafe](15-ffi-unsafe.md) §3.2). | Round-trip test over every generated fragment in the corpus |
| INV-INT-10 | `meta.Module().Decls()` never returns a splice output, and no evaluation for module `M` reads a `GenOutput(Splice(M, _))`. It may demand `GenOutput(Construct(_))` of `M` (a constructed type's members); a cycle there is ZK0631. | Corpus case with two splices that query each other; a splice over a constructed type |
| INV-INT-11 | **Differential agreement.** The interpreter's output equals native output, debug and release, on the run corpus. | TEST differential harness (from M4) |
| INV-INT-12 | Const and Oracle modes compute the same values. Oracle mode only adds checks. | Every comptime corpus case is also run in Oracle mode |
| INV-INT-13 | **Quotes are checked where they are written.** A quote that S4 accepted, whose `defers` flag is false, materializes into code that S4 accepts for every hole value of the declared hole types. Materialization can then fail only for the residual classes of §7.10 (hole fit, name clash, coherence, recursive size, cycles). | Corpus `meta/quote/typed/`: each typed quote materialized with generated hole values of its declared types |
| INV-INT-14 | **Answer recording.** Every reflection query records the hash of its whole answer (D-175). Changing any fact that would change an answer changes the recorded hash. | Key-completeness mutation test (INV-X-2) over `meta/`; the two E5a fixtures (§7.9) |
| INV-INT-15 | **No unverified user `unsafe` result escapes.** An `EvalResult` whose execution reached user `unsafe` code is used, cached, interned or written to `.zki` only after `verify` returned a clean Oracle run for the same request (D-174). | Seeded comptime-UB corpus `comptime/unsafe/`; a fault-injection test that skips `verify` must fail it |
| INV-INT-16 | **Constructors and derivers run per declaration.** A constructed declaration's constructor runs once per (declaration, target); a deriver runs once per (`@derive` head, target). Neither runs per generic instance or per use. | Counters `interp.constructors`, `interp.derivers` against the corpus's declaration counts |
| INV-INT-17 | **Collections are scoped and canonical.** `meta.Collect[R]()` returns exactly the registrations for `R` in the demanding package's dependency closure, none from splice outputs, in canonical order, whatever the build order, thread count or cache state. | Corpus `meta/collect/`; randomized build-order test |
| INV-INT-18 | **Taint is complete.** A result's `taint` bits include every bit of every source in its read-set (D-176). | Mutation test: flipping any target or option a result read must flip its key, and a result that read one must carry the bit |
| INV-INT-19 | **Origin is complete.** Every node of a materialized fragment maps to a template node; every diagnostic whose primary span is generated carries the D-180 chain (feeds INV-DIAG-11). | Generator-error corpus |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-INT-1 | Const mode runs **at most 50× slower than native code on table builders**: CRC tables, Unicode property tables, regex DFA construction, perfect-hash builders. | `bench/comptime/`, against the same Zaken function compiled with `--release` |
| REQ-INT-2 | Oracle mode is ≤ 2,000× native (Miri class). The whole lattice of [06-borrowck](06-borrowck.md) §10.2 runs under the oracle in ≤ 10 min on 8 cores. | Oracle harness timings |
| REQ-INT-3 | The crate is ≤ 25K lines, excluding generated code. | Repository check |
| REQ-INT-4 | Default budgets per evaluation: 10⁷ steps and 256 MiB of emulated memory. A **step** is one executed MIR statement or terminator (D-179). `@budget(steps: …, bytes: …)` raises the budget at one site, up to ceilings of 10¹⁰ steps and 4 GiB. Exceeding a budget is ZK0624, naming the evaluation and its call path. | Corpus `comptime/budget/` |
| REQ-INT-4b | Oracle runs use their own budgets: 10⁹ steps and 1 GiB per program, configurable in `OracleConfig`. A verification run (D-174) uses the evaluation's own budget. | Harness config |
| REQ-INT-5 | An E3b edit re-runs only the evaluations whose read-set contains the edited function's MIR hash. An unchanged result stops invalidation (early cutoff). | Work counter `interp.evaluations` |
| REQ-INT-6 | E7, E11, E12, E13 and E13b hold ([13-testing](13-testing.md) §7.4; E13b is requested there). An option toggle re-runs only the evaluations that read that option. A generator edit re-runs that generator once per annotated or constructed declaration. An embedded asset edit re-runs the evaluations that read it. A declaration added beside a module-local registry splice (`meta.Module().Decls().WithAttribute[A]()`) re-runs that splice only if its answer changed (E13). A registration added for `R` re-runs only the collections of `R` whose scope contains it (E13b, §7.15). | E-suite work counters |
| REQ-INT-7 | Evaluation setup costs ≤ 50 µs, with no global initialization (INV-X-8). | Micro-benchmark |
| REQ-INT-8 | A compile-time failure or panic is ZK0626 at the site, with the failure value, the compile-time trace (call path with spans) and the evaluation's `meta.Log` lines. | Corpus `comptime/fail/` |
| REQ-INT-9 | A cached build graph with unchanged inputs reruns 0 actions and costs ≤ 5 ms within T6. | E0 with a `build.zk` fixture |
| REQ-INT-10 | Derive, construct and splice drivers run per declaration, in parallel. | Counter `interp.generators` with parallel timings |
| REQ-INT-11 | **Package budget (M-8).** The steps of every evaluation demanded while building a package from an empty cache are summed in the counter `interp.package_steps`; the sum is ≤ the manifest's `[comptime] steps` (default 2×10⁸), else ZK0625 lists the five largest evaluations. | Corpus `comptime/budget/package/`; counter |
| REQ-INT-12 | **Clean-build allowance (M-8).** On the R8-5 workspace with its comptime load (§7.14), compile-time interpretation is ≤ 5% of the CPU time of T3 and of T4 at cache miss, and no single signature-demanded evaluation exceeds 0.2 s. **E** | M5 benchmark run; `interp.steps` |
| REQ-INT-13 | A verification run (D-174) costs ≤ 40× the Const run of the same evaluation. **E** (REQ-INT-2 ÷ REQ-INT-1) | `bench/comptime/unsafe/` |
| REQ-INT-14 | `zaken expand <item>` answers from the cache in ≤ 50 ms when the item is cached; `--debug` starts a session in ≤ 200 ms plus one re-run of the evaluation. **U** | Tool tests |

**Derivation of REQ-INT-1.**
- A table builder is a scalar loop over immediates.
- Executing one MIR statement on an immediate costs a dispatch through `execute` plus an operand fetch from
  `FrameLayout` slots, about 20–40 host instructions.
- Native code spends about one instruction per MIR-level operation once optimized.
- That gives an expected 20–40×, and 50× is the gate. It holds only if those locals stay `Immediate`, which is the
  reason for the placement pre-scan (§4.1).

## 7. Algorithms

### 7.1 The interpreter loop

1. **Entering a function** looks up or builds its `FrameLayout`, cached per MIR hash. It allocates the frame in the
   evaluation arena and applies function-entry retags (Oracle). Then it checks the upstream rule (§7.7) and records
   `Mir(instance, hash)` on first entry.
2. **A statement** calls `execute(op, operands)` and counts one step. The catalog generator emits a dense table from
   `OpId` to the `exec` function. The hand-written `match` in `exec.rs` is the semantics. The catalog's "interpreter
   semantics" field only names the handler (OI-2), so the observer of INV-INT-4 compares two independent statements of
   an operation's effects.
3. **A terminator** counts one step:
   - a call pushes a frame;
   - a failure edge propagates the failure value;
   - a cancellation point checks the task's flag (Oracle with tasks);
   - `Drop` applies the drop flags (§4.3).
4. **Budget.** The step counter is one decrement per statement or terminator; reaching zero fails the evaluation with
   ZK0624 at a deterministic step (INV-INT-8). The byte counter moves on every allocation and release.
5. **Debug hooks** (§7.16), when present, are called at statement boundaries whose location has a breakpoint. They
   never change execution or counts.

### 7.2 Memory accesses

Every load and store passes these checks, in order:
1. the allocation is live, else `UseAfterFree`;
2. the access is in bounds, else `OutOfBounds`;
3. the alignment is right;
4. on a read, the bytes are initialized, else `UninitRead`;
5. the value is valid for its type: `bool` is 0 or 1, enum discriminants exist, and a `rune` is a valid Unicode scalar
   value.

Oracle mode then applies the Tree Borrows access to the tag's tree and the race-detector update. The checks are O(1)
amortized: run-length init masks, and range maps with cached last lookups.

### 7.3 Unsafe code at compile time (D-174)

- **Allocation (D-170, D-214).** Compile-time code allocates through `meta.Arena`, a value of `meta.EvalArena`: a
  **static-class** allocator (D-104), a zero-size handle naming the evaluation's arena, with `Failure = Never`.
  Exhaustion is the evaluation's byte-budget error (§7.14, D-179), never an abort of the compiler. Compile-time
  evaluation reaches no heap: `Page.Os()` is refused (ZK0620), so `Heap`, `GeneralPurpose` and `Page` cannot be built
  in Const mode. Std's allocators over `meta.Arena` (arenas, `Bump`, `FixedBuffer`) call the `HeapOp` intrinsic
  (12-std I13), which the interpreter backs with one emulated block per call, so provenance holds per block
  ([16-memory-control](16-memory-control.md) INV-MEM-9). Arena page pools and counted handles are ordinary Zaken code
  over those intrinsics, so a `List[T, meta.EvalArena]` built in a `const` runs the same code as at run time. Oracle
  runs of Std tests use the test's `mem.Test` root instead.
- **Raw pointers.** Pointer arithmetic and raw reads and writes are checked by §7.2 in every mode.
- **What Const mode refuses:** `extern` calls and `extern "C" var` accesses (ZK0620); `spawn`, `StackSwitch` and clock
  or environment intrinsics (ZK0620).
- **The unsafe class.** Each evaluation records the strongest class it reached:
  - `None`: no unsafe operation was executed;
  - `Trusted`: only the toolchain's own Std packages executed one of the unsafe operations U1–U4 or U6
    ([15-ffi-unsafe](15-ffi-unsafe.md) §7.13), including calls of `unsafe func`;
  - `User`: a function of any other package did. That package must be the root or listed in `[unsafe] allow`, as at
    run time ([../09-modules-build.md](../09-modules-build.md) §9.6). The class is set when the operation executes, by
    the package of the executing function, so an `unsafe` block that is never reached does not set it.
- **What Const mode cannot see.** Tree Borrows is off in Const mode, so aliasing UB is not detected there. Without an
  optimizer such UB cannot make a constant nondeterministic, but it can make it disagree with what native code would
  compute. The design therefore never relies on Const mode for unsafe code:
  1. A `User` result is withheld. On that cache miss the driver calls `verify` with the same request. A clean run
     yields the result with class `User`, which is then cached and may be interned. A violation is ZK0621, carrying the
     oracle report: the violation class, both tags' creation sites and the compile-time trace. The Const result is
     discarded (INV-INT-15).
  2. A `Trusted` result is used at once. `zaken test --oracle` re-runs, in Oracle mode, every `Trusted` evaluation of
     the packages under test, and the milestone deep run (D-75) re-runs every `Trusted` evaluation of the workspace.
     Std's own tests run under the oracle (DEL-INT-M4-1).
  3. The class is part of the `EvalResult`, of the `comptime` entry and of the `V` entry of an interned constant. It is
     the third answer of `zaken query effects` for an evaluation site (D-88) and is listed by `zaken audit`.
- **Price.** A verification run is up to 40× the Const run (REQ-INT-13). User `unsafe` at compile time is rare; the
  price is paid once per cache miss.

**Worked example** (corpus `comptime/unsafe/alias-user/`). A user package's table builder makes a second exclusive view
of bytes it already holds exclusively, then uses both. BCK cannot see the overlap, because the second view comes from
a raw pointer; it accepts the module:

```zaken
// corpus: accept
// package acme (the root, so its own unsafe code is allowed). Module acme/tables.
// Accepted on its own: the undefined behaviour happens only when Mixed runs.
export func Mixed(key: byte[]): u8[256] {
    var out = u8[256]{}
    for i in 0..256 { out[i] = key[i % key.Len()] }
    Scramble(change out[..])
    return out
}

func Scramble(change buf: u8[]) {
    let alias = unsafe "demonstrates aliasing UB: a second exclusive view of buf's bytes" {
        mem.FromRawParts(buf.Ptr(), buf.Len())       // U3: an `unsafe func` returning a change view
    }
    alias[0] = 1                                     // activates alias
    buf[0] = 2                                       // a foreign write: alias becomes Disabled
    buf[1] = alias[0]                                // a read through a Disabled tag: UB
}
```

```zaken
// corpus: reject ZK0621
// Module acme/use (downstream of acme/tables): the evaluation runs Mixed on user input.
const Table = tables.Mixed(embed("keys/master.bin"))
```

Const mode computes a value (with `out[1] == 1`) and records class `User`. Before the value is used, `verify` re-runs
the evaluation under Tree Borrows: `alias` is a `Reserved` child of `buf`'s protected tag, the write through `buf`
disables it, and the read through `alias` is an `Aliasing { access: Read, perm: Disabled }` violation:

```text
error[ZK0621]: compile-time evaluation reached undefined behaviour in unsafe code
  --> src/use/use.zk:3:15
3 | const Table = tables.Mixed(embed("keys/master.bin"))
  |               ^^^^^^^^^^^^ while evaluating this constant
  = violation: read through `alias` after a write through `buf` disabled it (Tree Borrows)
  = note: `alias` was created here: src/tables/tables.zk:12 (from a raw pointer of `buf`)
  = note: `buf` wrote here: src/tables/tables.zk:15
  = note: the read happened here: src/tables/tables.zk:16
  = note: compile-time trace: Table → tables.Mixed → tables.Scramble (step 2,341)
  = help: compile-time results that reach user `unsafe` code are verified under the oracle before use (D-174)
```

No constant is baked, and nothing reaches `.zki`. Without the `unsafe` block the builder is class `None` and is used
directly.

### 7.4 Oracle mode

1. **Entry.**
   - `run_oracle` takes a corpus or lattice program's `Main`, or one `test` block.
   - Programs that use tasks run with `cfg.schedules` seeds, 4 by default.
   - Programs without tasks run once.
2. **Platform and foreign calls.** `platform` implements the virtual platform: an in-memory file system, standard I/O
   to buffers, a fixed monotonic clock, memory mapping through the emulated allocator, thread creation as interpreter
   threads, and an emulated I/O poller. Every `extern` call goes, in order, to:
   1. the built-in libc shim (the C functions and the Windows functions listed in
      [15-ffi-unsafe](15-ffi-unsafe.md) §7.14, on the emulated heap and file system, with provenance);
   2. a user model declared `@oracle_shim("symbol") func …` in a test file, which is Zaken code excluded from native
      builds;
   3. otherwise `Unsupported(symbol)`: the test is reported as not oracle-checkable, which is information, not a pass.

   Shims access memory through the passed pointer's tag, with the access the C prototype implies (INV-FFI-18).
   `Unsupported` must be 0 for lattice programs. A verification run (§7.3) never reaches this step, because Const mode
   already refused every `extern` call.
3. **Verdicts.** These are the violation classes:
   - `UseAfterFree`, `DoubleFree`, `OutOfBounds` (reached inside `unsafe`, because safe bounds failures are aborts);
   - `UninitRead`, `InvalidValue`, `Misaligned`;
   - `Aliasing { tag, access, perm }`, `ProtectorViolation`;
   - `DataRace { a, b }`;
   - `WriteToStatic`.

   A program panic (bounds, overflow, the arena count, `assert`) is `Abort(kind)`, not a violation. Leaks are reported
   as information, since 04 §4.13 does not guarantee leak freedom.
4. **The catalog observer.** For each executed operation, an observer records:
   - the places whose bytes were read or written, attributed through the operand places;
   - the retags made, with their kind;
   - the init flags cleared;
   - whether a failure edge, a park or a panic occurred.

   A `CatalogMismatch { op, field, declared, observed }` is reported when the observed set is not contained in the
   declared one, or a declared move or loan did not happen. The mismatch is assigned to the catalog owner (05-mir).
5. **The report** names the violation, both tags' creation sites with spans, and the schedule seed, so a failure can be
   replayed exactly.

### 7.5 Why the oracle is independent of 06-borrowck

1. **Inputs.**
   - BCK reads MIR after drop elaboration, `MoveFacts`, signatures' `DepSpec` and `WriteBack`, kind properties and
     catalog loan rows.
   - The oracle reads MIR **before** elaboration, layouts, and catalog rows only to check them. INV-INT-2 enforces this.
2. **Algorithm.**
   - BCK is a static analysis over all paths, with loan sets and liveness.
   - The oracle replays concrete accesses against provenance trees on one execution. No data structure, function or
     table is shared.
3. **The catalog** is the one semantic table both touch. BCK believes it, and the oracle tests it (INV-INT-4). A wrong
   row cannot hide from both.
4. **What is still shared:** the parser, the type checker, HIR→MIR lowering and layouts. A lowering bug visible to both
   is the remaining blind spot. It is covered by:
   - differential testing against native debug and release code (INV-INT-11);
   - ASan/TSan builds of the native output on the run corpus at M4;
   - MIR unit tests in 05-mir.
5. **Sensitivity.** An oracle that never reports anything would also be "independent". INV-INT-3, the seeded-UB suite,
   proves the oracle actually detects each class. Each seed is a short Zaken program that reaches the violation
   through `unsafe`, so it does not depend on BCK accepting it.

### 7.6 Compile-time evaluation: requests, keys and reuse

Keys follow rustc's red-green scheme: the identity is fixed in advance, and the validity is discovered during the run.
- **Identity:** `(site, callee instance, BLAKE3 of the argument ConstValues, evaluator version)`.
- **Read-set:** the `EvalRead` entries of §4.6, recorded in order during the run.
- **Reuse.** The driver re-validates the read-set in order, recomputing each entry's answer hash from current facts
  (a pure S3 read, or a content hash). If every entry still has its hash, the cached result is reused, with its
  `log`. At the first changed entry the evaluation runs again. If the new result's hash equals the old one, dependents
  stay green (early cutoff). The result hash covers `outcome`, `taint` and `unsafe_reached`, never `log` or `steps`.
- **Failures**, budget errors included, are cached under the same key.

**Hermetic rules**, each enforced by construction:
- **Declared inputs only.** A compile-time evaluation reads files only through `embed` under the manifest's input
  roots, the target and options through `build.Target`/`build.Options`/`build.Mode`, declarations through
  reflection, registrations through `meta.Collect`, and constants it reads by name. Each is a recorded read.
- **No clock, environment, network or other file access.** Those are extern or intrinsic calls that Const mode refuses
  (ZK0620).
- **No global mutable state survives an evaluation.** Each evaluation gets a fresh heap and a fresh arena. Statics are
  readable only as interned constants.
- **Deterministic iteration.** Std's `Map` iterates in insertion order (a Std property, tested), addresses are
  deterministic (§4.1), and collections come in canonical order (INV-INT-17).
- **Single thread:** no `spawn`.

**`embed(path)`.**
- `path` is relative to the package. After normalization it must lie under an input root declared in the manifest
  (`[native] embed`, [../09-modules-build.md](../09-modules-build.md) §9.5). Escaping a root with `..` or a link is
  ZK0623.
- The bytes are hashed into the read-set and returned as a `static byte[]` interned constant. Their size counts
  against the memory budget.

### 7.7 The upstream-only rule

The rule applies when `Demand::Signature(M)`, that is, when S3 asks for:
- a constant used in a type;
- a type function;
- a `requires` predicate;
- a constructed declaration's constructor;
- a module splice;
- the build program;

and to every deriver run for a declaration of `M`, whatever demanded it (D-35).

The evaluator then holds `allowed = upstream*(M) \ {M}` as a bitset over module IDs, built from the module graph.
Every frame entry checks `allowed[callee.module]`. A violation is ZK0630, naming the call path from the site to the
offending function. Std modules are always upstream of user modules. Evaluations demanded by bodies (`Demand::Body`,
such as `CrcTable` in a body) may call their own module. Their cycles are found by the query engine (ZK0631).

**Arguments** of a site are expressions of `M` evaluated under the same rule: they may name `M`'s constants, types and
generic parameters (as handles, §7.9), never call `M`'s functions.

### 7.8 Taint (D-176)

Taint is **two bits per evaluation result and per interned constant**: `target` and `options`. Inside an evaluation
no value carries a shadow bit; a result's bits are the union over its read-set.
- **Target sources:** every `Target` entry (`build.Target.*`, `CpuHas` answered from the target's baseline features),
  and every `Layout` entry (`meta.SizeOf`, `AlignOf`, `OffsetOf` and every compile-time fold of `TypeQuery`), because
  layouts depend on the target.
- **Options sources:** every `Option` entry (`build.Options.*` and `build.Mode`).
- **Propagation:** a `Const` entry contributes the bits of the constant it read. Constructed declarations and splice
  outputs carry the bits of the evaluation that produced them (`GenDecl.taint`), so a constructed type whose shape read
  the target is target-tainted.
- **Enforcement** is RES's (ZK0640, D-46), fed by these bits: an Options-tainted value in an exported signature, an
  exported constant or the layout of an exported type is an error in every module; a Target-tainted one is an error
  outside a platform-named module ([03-resolve-interfaces](03-resolve-interfaces.md) §4.6).

The unsafe class (§7.3) is orthogonal to taint and does not gate exports; it gates use (INV-INT-15).

### 7.9 Reflection

The reflection API is Std code in `std/meta` over **one** intrinsic, `MetaQuery(op, handle, args)` (12-std I23). The
`op` table is generated; each `op` is a pure read of S3 facts, the target or options, a declared input or a `collect`
section, or one of three evaluation-local operations (`Log`, `Freeze`, `Site`). `MetaEmit` (I24) is used only by the
quote materializer. New queries are new `MetaOp` selectors, never new intrinsics.

**The generated op table (D-320).** One `MetaOp` selector per distinct query name; a selector dispatches on the
handle's kind, so `Name` serves every handle type. The 1.0 table has **48** selectors (D-221's unit):

| Group | Selectors | Read-set entry |
| --- | --- | --- |
| Shape | `Fields`, `Cases`, `Payload`, `HasPrivateFields` | `Shape` |
| Names | `Name`, `QualifiedName`, `Kind`, `Index`, `IsExported`, `Module`, `MakeName` | `Item` |
| Types | `Type`, `Params`, `Bounds`, `IsParam`, `Apply`, `Result`, `Fails` | `TypeOf`, `Item` |
| Properties | `IsView`, `IsCopy`, `NeedsDrop`, `IsLocal`, `IsNoAlloc`, `IsNoPanic` | `Props`, `Item` |
| Layout | `SizeOf`, `AlignOf`, `OffsetOf` | `Layout` |
| Attributes | `Attribute`, `Has`, `Attributes`, `WithAttribute` | attribute-list hash |
| Conformance | `Implements`, `As`, `AsFunc` | conformance answers, `Item` |
| Module and collectors | `Decls`, `Collect`, `EntryDecl`, `EntryValue` | `ModDecls`, `collect` section |
| Build inputs | `Target`, `TargetHas`, `Option`, `Mode`, `Embed` | `Target`, `Option`, declared input |
| Evaluation-local | `Log`, `Freeze`, `Site`, `SiteArg`, `SiteLiteral` | none |

`meta.Error`, `meta.AllOf` and `meta.AnyOf` are Std code over these selectors and need none of their own. A new query
adds a row here and one to 12-std I23's count in the same change.

**Compile-time-only types** (D-170). The handle types below and `meta.EvalArena` exist only at compile time. A
function whose declared signature mentions one is compile-time-only; a run-time body that calls it or names such a type
is ZK0627 at that call or name. Mono never sees them, because no run-time root can reach them.

| Type | Queries |
| --- | --- |
| `meta.Type` | `Name()`, `Kind()` (struct, enum, scalar, view, param, …), `Fields()`, `Cases()`, `Params()`, `Implements(I)`, `IsView()`, `IsCopy()`, `NeedsDrop()`, `IsLocal()`, `IsParam()`, `Bounds()`; `meta.SizeOf[T]()`, `meta.AlignOf[T]()`, `meta.OffsetOf(f)` (Target-tainted); `meta.Apply(g, args)` builds an applied type and checks its bounds |
| `meta.Decl` | `Name()`, `QualifiedName()`, `Type()`, `Fields()`, `Cases()`, `Attribute[A](): ?A`, `Has[A](): bool`, `Attributes()`, `Module()`, `IsExported()`, `AsFunc[F](): ?meta.Expr[F]` |
| `meta.Field` | `Name()`, `Type()`, `Index()`, `Attribute[A]()`, `Has[A]()`, `IsExported()`, `As[B](): ?meta.FieldOf[B]` |
| `meta.Case` | `Name()`, `Payload(): meta.Field[]` |
| `meta.Func` | `Name()`, `Params()`, `Result()`, `Fails()`, `IsNoAlloc()`, `IsNoPanic()` (declared facts only, D-99, D-183) |
| `meta.Module` | `Decls()`: source-written declarations, derive heads and constructed declarations, never splice outputs; `.WithAttribute[A]()` |
| `meta.Entry[R]` | `Decl()`, `Value(): ?R` (D-177) |
| `meta.Site` | `meta.Site()`: the site being evaluated; `.Arg(i)` and `.Literal(i, offset, len)` give spans for diagnostics |
| `meta.Code`, `meta.Expr[T]`, `meta.TypeOf[B]`, `meta.FieldOf[B]`, `meta.Name` | built only by `quote`, by `meta.Name(s)` (checked identifier, ZK0652), by `As`/`AsFunc`, and by Std helpers over them (`meta.AllOf`, `meta.AnyOf`) |
| `meta.Error` | `At(target, message)`, `AtLiteral(site, arg, offset, len, message)`: a failure whose span is the target's declaration or a range inside a string literal argument |
| functions | `meta.Collect[R](): meta.Entry[R][]`; `meta.Log(text: fmt.Text)`; `meta.Freeze[T: NoDrop](change list: List[T, meta.EvalArena]): static T[]` |

- **Handles** are `(kind, u32)` scalar pairs. Lists such as `Fields()` are returned as slices into a read-only
  `Reflection` allocation built for that evaluation.
- **Attribute values** are `ConstValue`s that S3 already evaluated, because attributes are typed constants.
- **Generic parameters** of the declaration whose site is being evaluated (a constructed declaration's own parameters,
  or a derive target's) are `Param` handles: they can be placed in member types, compared with themselves and asked for
  `Bounds()`. Every shape query on them (`Fields`, `Cases`, `SizeOf`, equality with another type) is ZK0632, because a
  constructor or deriver runs once per declaration, never per instance (D-Q13, INV-INT-16).
- **Visibility.** `Fields()` and `Cases()` return every member when the demanding site is in the declaration's own
  module, and otherwise the exported members plus `HasPrivateFields()`.
- **`meta.Freeze`** turns a list built in `meta.Arena` into a `static T[]` view of the same arena memory. The arena is
  never freed during the evaluation, and interning at its end copies the bytes into the constant. It is how a parser
  running at compile time returns a static view (D-55).
- **Recording** (D-175, INV-INT-14). Every query records the hash of its whole answer:
  - `Fields()` and `Cases()` record `Shape(decl, shape hash)`. The shape hash is BLAKE3 over the position-free
    `header_hash` of every member, in declaration order, private members included. S3 produces it, and `.zki` carries
    it per exported type beside the `api` interface hash, not inside it, so a private-field edit leaves importers'
    bodies green (E5a) while every evaluation that read the shape re-runs.
  - `f.Type()` records `TypeOf(member, resolved type key)`, so an alias retargeted under an unchanged field header is
    seen.
  - `meta.SizeOf`, `AlignOf`, `OffsetOf` and compile-time `TypeQuery` folds record `Layout(type, target, layout hash)`.
  - `IsCopy`, `IsView`, `NeedsDrop` and `IsLocal` record `Props(type, props hash)`.
  - `Attribute[A]()`, `Has[A]()` and `Attributes()` record the declaration's attribute-list hash, including when it has
    none.
  - `Implements` and `As[B]()` record the conformance answers, present or absent.
  - `AsFunc[F]()` and `Func` queries record `Item(key, api hash)`.
  - `meta.Module().Decls()` records `ModDecls(module, hash)` over the names, kinds and attribute-list hashes it
    returned.

**The two E5a fixtures** (required by D-175; corpus `incr/e5a/`).

```zaken
// corpus: accept
// Fixture 1, stale Eq. Module bank. Edit: add the private field `frozen: bool`.
@derive(Eq)
export struct Account {
    id: u64
    balance: int
}
```

Before D-175, `DeriveEq` recorded `Account`'s `api` hash. That hash covers only exported fields and a
`has_private_fields` flag, which was already true, so it did not change; the old `Equals` ignored `frozen`, and two
accounts that differ only in `frozen` compared equal (wrong code). With the shape hash the edit changes `Shape(Account)`,
`DeriveEq` re-runs once, and the new conformance is re-checked. Importers' bodies are untouched, because `Equals`'s
signature did not change. Expected counts: evaluations 1, bodies 1 (the derived `Equals`), importer bodies 0.

```zaken
// corpus: accept
// Fixture 2, stale meta.SizeOf. Module wire. Slot is Target-tainted, which is legal here
// because Slot and Ring are private (D-176).
import net/header
const Slot = meta.SizeOf[header.Frame]()
struct Ring {
    bytes: u8[Slot * 64]        // the layout of Ring reads Slot's value
}
```

The edit adds a private field to `header.Frame` in another module. Before D-175 the evaluation recorded only the
target, not `Frame`'s layout, so `Slot` stayed stale and `Ring` was too small for 64 frames (wrong code). With
`Layout(Frame, target, hash)` recorded, `Slot` re-runs, its value changes, and the readers of its value (`Ring`'s
layout and the bodies that read it) re-check. Bodies of `wire` that did not read `Slot` stay green. Expected counts:
evaluations 1, `wire` bodies ≤ the readers of `Slot`.

### 7.10 `quote`, typed holes and materialization (D-172)

**Quote forms.**

| Form | Value type | Content |
| --- | --- | --- |
| `quote(e)` | `meta.Expr[T]`, where `T` is the type S4 gives `e` with holes and `Self` abstract; `meta.Expr[_]` when `T` mentions a type hole | one expression |
| `quote { items }` | `meta.Code` (items) | file-level items, including `extend` blocks and `test` blocks |
| `quote struct { members }` | `meta.Code` (struct members) | fields and methods, for a constructed `struct` (D-171) |
| `quote enum { cases }` | `meta.Code` (enum members) | cases and methods, for a constructed `enum` |
| `quote match { arms }` | `meta.Code` (match arms) | `pattern => expression` arms, spliced into a `match` body; how enum derivers handle cases |

**Holes.** Each `$(h)` takes its position from the syntax and its meaning from the static type of `h`:

| Hole value type | Positions | What S4 assumes while checking the quote |
| --- | --- | --- |
| `meta.Expr[T]` | expression | an expression of type `T` |
| `meta.Expr[T][]` | array-literal elements; statements (applied, below) | zero or more expressions of type `T` |
| `meta.TypeOf[B]` | type | an abstract type with bounds `B`, like a generic parameter |
| `meta.Type` (including `Param` handles) | type | an abstract type with no bounds |
| `meta.FieldOf[B]` | member name after `.` | a field whose type is abstract with bounds `B` |
| `meta.Field` | member name after `.` | a field of abstract type with no bounds |
| `meta.Name` | declaration name | a fresh name |
| `meta.Name` | reference name | **deferred**: unknown until materialization |
| `meta.Code` | items, struct members, enum members (matching kind) | declarations already checked at their own quotes |
| `meta.Case` | case name in a pattern (`.$(c)`) or a constructor (`.$(c)(…)`) | a case of `Self` whose payload is bound by binder holes |
| `meta.Name` | binder in a pattern | a fresh pattern variable; references to it are `meta.Name` references |
| a constant of type `C` (`int`, `str`, `bool`, `rune`, floats, arrays and structs of those) | expression, `test` name | a literal of type `C` |

A `meta.TypeOf[B]` converts to `meta.Type`, and a `meta.FieldOf[B]` to `meta.Field`, by forgetting the bound; the
reverse is only `t.As[B]()` / `f.As[B]()`, which checks the conformance and records it. A generic parameter `P: B` of
the declaration being generated is a `meta.TypeOf[B]` handle.

**Applied holes.** `$(h)(a1, …, an)` with `h: meta.Expr[F]`, where `F` is a function type, is checked as a call of a
value of type `F`. When `h`'s value is a quoted lambda literal, materialization substitutes the arguments for the
lambda's parameters (an argument that is not a plain name is bound once by a fresh `let`), so the output contains no
lambda. A list hole `$(hs)(a1, …, an)` with `hs: meta.Expr[F][]` in statement position expands to one substituted
statement per element. This is how derivers build per-field code with closed, typed fragments.

**Landing-site `Self`.** `Self` in a quote is the one name resolved at the landing site; while the quote is checked,
it is the abstract type `meta.Self`, which generator code may also name (`meta.Expr[(meta.Self, meta.Self) => bool]`).
A fragment that mentions `Self` landing where there is no `Self` is ZK0653.

**Checking at the definition (level 1).** S4 checks every quote **once, where it is written**, as a generic body whose
parameters are its holes and `meta.Self` ([04-types-hir](04-types-hir.md) owns the checker). Every expression whose
type does not depend on a deferred hole is checked, and every operation on a hole is checked against the hole's type:
`a.$(f) == b.$(f)` with `f: meta.FieldOf[Eq]` checks, with `f: meta.Field` it is ZK0657 at the quote ("`==` needs
`Eq`; the hole `f` carries no bound; use `f.As[Eq]()`"). Only two hole forms defer: a `meta.Name` in reference position
(including references to pattern binders) and an expression of unknown type (`meta.Expr[_]`). The template records
`defers`. Consequence, stated plainly: Std's struct derivers are fully checked at their quotes; the case arms of enum
derivers reference payload binders, so they are checked at materialization, and the M4 derive corpus runs every Std
deriver over a fixed matrix of enum shapes (no payload, one field, several fields, a generic payload, a recursive case)
for that reason (DEL-INT-M4-2). A deferred reference that does not resolve at the landing site is a hole-fit error
(ZK0653).

**Hygiene, in five rules.**
1. A name written in a quote means what it means **where the quote is written**: it is stored as `Resolved(ItemRef)`
   and lands as a hygienic reference, whatever is in scope at the landing site.
2. A name bound inside a quote (a parameter, a local, a lambda parameter) is `BoundInside`: it gets a suffix that
   cannot collide with user names, so it neither captures nor is captured.
3. The only way to put a name into the landing scope is a `meta.Name` hole in declaration position. A clash with
   another declaration there is ZK0651.
4. A quote may reference only declarations visible from every landing site: exported ones, because generated code
   always lands in another module (§7.7). A reference to a module-private declaration is ZK0656, at the quote.
5. A reference adds a dependency edge from the landing module to the referenced module. No import is needed, and a
   resulting cycle is ZK0631.

**Evaluation.** A `quote` expression produces a `Code` or `Expr` handle: `(TemplateId, hole values)`.

**Materialization** (`quote::materialize`, through `MetaEmit`, when a generator returns) builds a green tree with
`zaken_syntax`'s builder. It substitutes each hole:
- a type becomes a type node carrying a hygienic reference;
- a name becomes an identifier token, checked to be a valid identifier (ZK0652);
- a `meta.Code` or `meta.Expr` is materialized recursively; applied holes are substituted as above;
- a constant becomes a literal node.

It records `node_origin` for every node. Then it checks **hole fit**, the value-dependent facts a hole's type does not
carry: a field handle's owner is the type it is applied to, the code kind matches the position, `Self` exists at the
landing site (ZK0653). The result is a `GeneratedFragment`. S2 and S3 index it as a tree, and S4 type-checks it like
source.

**Residual classes**, the only failures INV-INT-13 allows after level 1: hole fit (ZK0653), name clash (ZK0651),
coherence of an emitted conformance (overlap, orphan), recursive size, and cycles (ZK0631). A deferring quote may also
fail ordinary type checks in its deferred parts. Every such error carries the D-180 origin chain.

### 7.11 Generators and the generated-declarations layer

**`@derive(I)`** (D-173).
1. S2 sees `@derive(I)` syntactically and **reserves the conformance head** `extend T: I` (for a generic `T[P]`,
   `extend[P: ?] T[P]: I`, bounds pending) in the declaration table. S3's conformance index and the type properties
   (for example Copy-ness through `@derive(Copy)`) therefore see the head before any generator runs.
2. **S3 computes the bounds** with a fixed rule, a pure function of `sig` and `coherence`, not an evaluation:
   - for each field, and each case payload field, that does not carry the deriver's skip attribute, form the
     obligation `FieldType: I`;
   - reduce each obligation through the conformance index: a concrete type that conforms adds nothing; a parameter `P`
     adds `P: I`; an applied type adds the bounds of the conformance that matches it (`Map[T, int]: Eq` adds
     `T: Eq + Hash`, from `extend[K: Eq + Hash, V: Eq] Map[K, V]: Eq`); the head under construction is assumed
     coinductively, so recursive types terminate;
   - an obligation that no conformance can discharge is ZK0654 at the `@derive` site, naming the field, its type and
     the missing conformance; nothing runs.

   A parameter that no compared field uses gets no bound, so `Phantom[T]` demands nothing of `T`.
3. `I`'s `@deriver(F, skip: A)` names `F`, which must be upstream of `T`'s module (§7.7), and the skip attribute `A`.
4. The evaluator runs `F(target: meta.Decl, in alloc)` once per annotated declaration, in parallel across
   declarations, with `meta.Arena` as `alloc`, and materializes the result. In `target`, the declaration's parameters
   are `Param` handles whose `Bounds()` include the computed bounds, so `f.As[I]()` succeeds on every non-skipped
   field.
5. The output must contain exactly one `extend Self: I` (whose head the materializer replaces with the reserved head
   and its computed bounds), plus optional private helper functions. Anything else is ZK0650.
6. S4 checks the emitted conformance like handwritten code.

**Constructed declarations** (D-171).
1. `[export] [view] struct Name[GenericParams] = $(e)` (and `enum`) is indexed at S2 as a `Struct` or `Enum` declaration
   with `constructed = true`: name, kind, generic parameters, visibility and attributes are syntactic.
2. At S3, the first demand for the declaration's `TypeDef` evaluates the site `Construct(decl)` (`Demand::Signature`,
   upstream rule). In `e`, the declaration's own generic parameters are `Param` handles.
3. The value must be a `meta.Code` of the matching member kind (ZK0655 otherwise). Materialization makes it the
   declaration's member list, entered in `GenDecls` (below).
4. The members are checked once, at the declaration, like hand-written members. `@derive` on the declaration works as
   above, over the constructed fields. An `extend Name { … }` in the same module may add methods.
5. Identity: the declaration's `ItemRef`. A use `Name[f32]` is an ordinary instantiation of a generic type, checked
   against its bounds; the constructor never re-runs for it (INV-INT-16).

**Module splices.**
1. A top-level `$(G(args))` is a splice site, known right after parsing.
2. Its output declarations enter `GenDecls`. A name clash with a source declaration or another output is ZK0651.
3. `meta.Module().Decls()` excludes every splice output (INV-INT-10), so no splice can observe another and splice
   order is unobservable. It returns the view `ModuleDecls` = `DeclTable` ∪ `GenDecls`, in the order that
   [03-resolve-interfaces](03-resolve-interfaces.md) §4.3 fixes for S3: source declarations, derive heads and
   constructed declarations in source order.

**The `GenDecls` layer** (D-178). `DeclTable` stays a function of syntax (INV-RES-1). Generated declarations live in a
separate S3 query:
- The unit is the per-site query `GenOutput(site)`, for `site` = `Splice(M, i)` or `Construct(decl)`, keyed by that
  site's evaluation result hash and the evaluator version. `GenDecls(module, target) = { decls: IndexVec<GenDeclId,
  GenDecl>, by_name, members_of: Map<DeclId, MemberRange> }` is the union of the module's `GenOutput`s, keyed by the
  module's `header_hash` and their hashes.
- **Order inside S3 for module `M`.** (1) Resolve imports and the names in source headers. (2) A constructed
  declaration's members are `GenOutput(Construct(decl))`, demanded by the first need for its `TypeDef`. A name lookup
  in `M` that misses `DeclTable`, or `api_section(M)`, demands every `GenOutput(Splice(M, _))`. (3) Resolve the
  generated headers. An evaluation for `M` may read `M`'s source declarations, derive heads and constructed
  declarations, and may demand a `GenOutput(Construct(_))` of `M` (its members); it never reads a
  `GenOutput(Splice(M, _))` (INV-INT-10).
- **Cycles.** A source signature of `M` that names a generated declaration whose evaluation reads that signature is a
  cycle, reported as ZK0631 with the path ("the splice at db.zk:3 reflects on `Load`, whose signature names `UserRow`,
  which the splice produces").
- **Export.** Generated declarations are exported when the quote says `export`. They enter `api` exactly like source
  items: `ItemRef` by name, the payload from the materialized header, the hash over content only. The generator's
  identity, the site and the input hashes go to the `tooling` section as the item's origin, for `expand` and
  diagnostics across packages. A generator change that produces identical output leaves `api` unchanged (E11).
- **Importers** read `.zki` entries. They never run generators or constructors.

**`.zaken/gen` and `zaken expand`.**
- `zaken_driver::genfiles` renders each fragment with the formatter to `.zaken/gen/<content-hash>/<module>/<origin>.zk`.
- The file starts with a header comment naming the generator, the target declaration or site, the input hashes and
  the evaluator version.
- Files are written atomically, are never read back by the compiler (INV-INT-9), and are removed by `zaken clean`.
- `zaken expand <item> [--json]` prints the expanded declarations, the arm and value of each `const if`, origin spans,
  and the read-set in words (§7.16).

### 7.12 The build program (D-181)

1. **Evaluation.**
   - `build.zk` exports `func Build(change b: build.Graph) fails build.Error`.
   - It is evaluated in `Mode::Build`, which is Const mode plus the intrinsic `BuildDeclare(action) -> ActionOutput`
     (12-std I25). That intrinsic **appends** a node and returns an opaque handle, so it executes nothing.
   - `b.ProvideModule(name, out)` records a module provided by an action.
   - The resulting `BuildGraph` is the `EvalResult`, cached by the §7.6 rules.
   - **Declared inputs.** The build program reads files only through `embed` under the manifest's roots, and every
     path it passes to an action must lie under a declared root (`[native]` sources, headers and `embed` roots;
     ZK0623 otherwise). Reading the target or options taints the graph like any result.
2. **Action keys.** Each action's identity is `BLAKE3(kind, arguments, content hashes of its declared inputs, tool
   identity)`. The tool identity is the hash of the tool binary plus its locked version, so native actions hash their
   toolchain. Validity adds the inputs the tool discovered: for `CImport` and `CompileC`, the recorded include closure
   **including probed-but-absent paths** and the listing hash of each include root (INV-FFI-5). A changed closure
   entry, or a new file that would shadow a header, re-runs the action.
3. **Execution** (`zaken_driver::actions`) is demand-driven, from the modules a package's code imports and the objects
   the link needs. Outputs go to the content-addressed cache. An unchanged graph with unchanged inputs runs nothing
   (REQ-INT-9).
4. **The sandbox.**
   - Each action runs as a subprocess in a fresh directory that contains only its declared inputs, hard-linked or
     copied. Undeclared relative reads therefore fail by construction.
   - The environment is cleared to a fixed allow-list.
   - Network access is denied: a network namespace on Linux, a sandbox profile on macOS, and an AppContainer without
     the network capability on Windows.
   - Absolute-path reads cannot be fully blocked on Windows. They are detected by the double-build test (FAIL-INT-9).
   - Only declared output paths are collected.
5. **`CImport`** ([15-ffi-unsafe](15-ffi-unsafe.md) §7.2).
   - `b.CImport(header, defines:, bind:)` declares an `Action::CImport` per target in the package's `targets` (D-46).
   - Execution runs the **bridge** action of `zaken_driver::cc` (`tools/zaken-clang-bridge`, sandboxed), which writes
     the C declaration table (CDT) per (headers, target), then the **pure** `zaken_sema::cimport`: `raw` per target,
     the per-target merge, and `safe` with the `bind.toml` named by `bind:`.
   - The raw key is INV-FFI-5's raw key; the safe key is (raw CDT hashes, `bind.toml` hash, `cimport` version). A
     `bind.toml` edit regenerates the safe module with 0 clang runs.
   - The output is readable text under `.zaken/gen/cimport/<key>/`, parsed like any source: the one exception in
     INV-INT-9. `ProvideModule` makes it importable inside the package.

### 7.13 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| Compiling MIR to an interpreter bytecode | That is a third IR between syntax and the backend (00 §4 budget). `FrameLayout` plus immediates is the cheaper route to 50×. |
| A JIT for compile-time code | Complexity and nondeterminism risk, and the 50× target does not need it. |
| A separate compile-time evaluator and oracle | Two executions of Std's semantics that could drift. 08 §8.2 requires one component. |
| Stacked Borrows | Two-phase `change` arguments and reserved-until-written exclusive views map directly onto Tree Borrows' `Reserved`. Stacked Borrows rejects more correct `unsafe` Std patterns. |
| Oracle on MIR after drop elaboration | It would consume ANL's drop decisions, the facts BCK also trusts, and so break independence. |
| Refusing user `unsafe` at compile time | Less power than Jai and Zig for no soundness gain: verification under the oracle (§7.3) diagnoses the same programs at a stated price. |
| Tree Borrows always on in Const mode | Every evaluation would pay up to 40× (REQ-INT-13) for the rare one that reaches user `unsafe` code. |
| Recording `api` hashes for reflection | `api` omits private fields and layouts, so derived conformances and size constants went stale (MW-16; §7.9 fixtures). |
| Untyped quotes checked only when materialized | Errors would appear once per derived type, at generated spans, instead of once at the generator's line (R6-3). |
| String-based generation (`#insert`, mixins) | Untyped and unreadable for tools (08 §8.13). |
| A builder API for constructed types beside member quotes | Two owners for one concept; member quotes reuse hygiene, typing and materialization. |
| Anonymous types constructed at a use site (`$(Vec(3, f32))`) | Identity would depend on the use site or need global memoization; errors would appear at first use. Named constructed declarations give one identity, one check and one key. |
| Splice outputs that may register for collectors | A collector could then generate registrations for another collector: a fixpoint with an observable order. |
| Running build actions inside the interpreter | Actions are processes. Recording a graph keeps configuration cheap and cacheable, as Zig's configure/make split does. |

### 7.14 Budgets at cache-miss scale (D-179, M-8)

**Unit.** A step is one executed MIR statement or terminator, so steps are proportional to interpreter time: 20–40
host instructions per step on immediates (§6), about twice that with memory-resident locals. The planning rate is
**5×10⁷ steps per second per core** (E: ≈ 60 host instructions per step at 3×10⁹ instructions per second).

**Three levels.**

| Level | Bound | Default | Raised by | Diagnostic |
| --- | --- | --- | --- | --- |
| Evaluation | steps and bytes of one evaluation | 10⁷ steps (≈ 0.2 s, E) and 256 MiB | `@budget(steps: …, bytes: …)` at the site, up to 10¹⁰ steps and 4 GiB | ZK0624 with the call path and the hottest loop |
| Package | the sum of steps of every evaluation demanded while building the package from an empty cache | 2×10⁸ steps (≈ 4 core-seconds, E) | `[comptime] steps = …` in the package's manifest, visible in review and in the registry | ZK0625 listing the five largest evaluations |
| Build | none | — | — | `zaken query comptime --cold` sums the recorded cold steps of every package |

The package level is the cache-miss bound the backlog asks for: a dependency cannot make a clean build spend more than
its declared budget interpreting, and the budget is visible before anyone builds it. The `comptime` section records
each evaluation's actual cold steps, so the measured cost of a package is known after its first build. Results are
cached in the content-addressed cache, so a clean build of a package version already built on the machine, or present
in a remote cache, interprets nothing.

**Effect on the clean-build targets (REQ-INT-12).** The R8-5 workspace must carry a comptime load; the proposed load
per 100K source lines (a request to design/13) and its estimated cost at the planning rate:

| Load item | Count | Steps each (E) | Steps total (E) |
| --- | --- | --- | --- |
| Std derives (`Eq`, `Hash`, `Debug`) on 1,000 types of ≈ 8 fields | 3,000 | ≈ 500 (≈ 40 per field plus ≈ 180 fixed) | 1.5×10⁶ |
| Module splices (schema-driven) | 10 | ≈ 10⁵ | 10⁶ |
| Constructed declarations | 20 | ≈ 2×10³ | 4×10⁴ |
| Table builders of 64K entries, body-demanded | 2 | ≈ 4×10⁶ (≈ 60 per entry) | 8×10⁶ |
| **Total** | | | **≈ 1.05×10⁷ steps ≈ 0.21 core-seconds** |

T3 (`zaken check`, ≤ 0.5 s on 8 cores) is ≈ 4 core-seconds of CPU and T4 (≤ 2 s) ≈ 16, so interpretation is ≈ 5% of
T3's CPU and ≈ 1.3% of T4's (E). The single largest evaluation, a table builder, takes ≈ 80 ms (E); it is
body-demanded and overlaps other work, and no signature-demanded item of the load exceeds 0.2 s. The generated code
(≈ 30K lines for 3,000 conformances, E) is front-end work: T3 and T4 are measured with it, and T1/T2 count it as
lines. A package whose own load is far larger declares `[comptime] steps` and is visible as such; a load that would
break T4 for its users is a design smell the registry shows, not a silent cost.

### 7.15 Collectors (D-106, D-177)

1. **Registration.** `@register(R)` or `@register(r)` on an exported source-written or constructed declaration (a
   function, type or constant). `R` is an exported type; `r` is a constant of such a type, kept as the entry's
   payload. A non-exported registrant, or `@register` on a splice output, is ZK0661.
2. **The `collect` section.** S3 builds, per module and target, the sorted `CollectEntry` list (§4.5): the registry
   type key, the registrant's `ItemRef` and kind, and the payload as `ConstEnc` with its hash. The section stores one
   sub-hash per registry type, and `.zki` carries it as its own section kind, so a registration changes no `api` hash.
   A body edit of a registrant changes nothing here.
3. **`meta.Collect[R]()`** is a `MetaQuery` op. Its scope is the dependency closure of the demanding package, the
   package of the evaluation's `EvalSite`. It reads, for each package in the closure, the sub-hash for `R`, and returns
   `meta.Entry[R][]` in the canonical order (package key, module path, item name). It records `Collect(R, scope,
   closure package-set hash, per-package sub-hashes)`.
4. **Cycles.** A collection demanded by a signature of module `M` (a splice or constructor of `M`) reads the `collect`
   sections of `M`'s own package; if a registrant's module depends on `M`, the generated code would close a cycle, and
   the query engine reports ZK0660 naming the registrant, the collecting site and the import path, with the fix
   "collect in a module that no registrant imports, normally the package's main module".
5. **Libraries.** A library function that calls `meta.Collect` collects over the closure of whichever package demands
   it. A library cannot collect over the final program on its own: it ships a helper (a generator) that the root calls
   at its own site. That is D-106's stated loss.

**Invalidation trace** (corpus `meta/collect/trace/`, the M5 scenario of D-106). Packages: `app` (the root) depends on
`std/cli`, `plug/a` and `plug/b`. `app/main` holds the splice `$(cli.Table())`, which emits
`export const Commands = cli.Entry[_]{ … }`. Edit: add `@register(cli.Command{name: "export", …}) export func Export`
in module `plug/b/export`.

| Step | Work | Count |
| --- | --- | --- |
| 1 | `plug/b/export`: 1 file parsed; `ItemHeaders` changes; the new item's signature (S3) | 1 signature |
| 2 | `plug/b/export`'s `.zki`: `api` gains `Export`; the `collect` sub-hash for `cli.Command` changes | — |
| 3 | `app`'s modules that read `plug/b/export`'s `api`: none read `Export` before (no recorded read, present or absent) | 0 bodies |
| 4 | `Splice(app/main, 0)`: its `Collect(cli.Command, app, …)` entry has a changed sub-hash for `plug/b`, so it re-runs; `AsFunc` records `Item(Export)` | 1 evaluation |
| 5 | The output differs (a fourth entry): `GenDecls(app/main)` changes; `Commands`'s `api` type goes from `cli.Entry[3]` to `cli.Entry[4]`; a dependency edge `app/main → plug/b/export` is added | — |
| 6 | Readers of `Commands`' type: `Main`'s body | 1 body |
| 7 | Objects: `Export`'s partition and `app/main`'s partition; one link | ≤ 2 objects, 1 link |

Totals: 1 evaluation; 2 bodies (`Export`, `Main`); 0 other packages touched (`std/cli` and `plug/a` do not depend on
`plug/b`). Two neighbouring edits for contrast: a body edit of `Export` changes no `collect` sub-hash, so the splice
does not re-run (1 body, 1 object); a payload edit (`help` text) changes the sub-hash and re-runs the splice, which
changes only the value of `Commands`, not its type, so no body re-checks (1 evaluation, 0 bodies, 1 object).

### 7.16 Debugging compile-time code (D-180)

- **Origin chain.** For a diagnostic whose primary span is in generated code, the driver walks `node_origin` and emits
  `origin` frames ([11-diagnostics-tooling](11-diagnostics-tooling.md)): the quote node's span in the generator source
  ("generated by this quote"), the hole that supplied the offending value ("field `balance` substituted here"), the
  generator's compile-time call path, and the generation site (`@derive`, splice or constructed declaration). A failed
  `meta.Error.AtLiteral` points into the string literal at the site.
- **`meta.Log(text)`** appends a line to the evaluation's `log`. The log is deterministic, stored beside the result and
  excluded from its hash, so it never changes a key or blocks early cutoff. It is printed with every ZK0626 failure, by
  `zaken expand <item> --log`, and by `zaken build --comptime-log <pattern>`; a cache hit replays the stored lines
  without running anything. The log is capped at 64 KiB per evaluation (counted in its byte budget).
- **`zaken expand <item>`** prints, besides the output: the steps used and the budget, the `unsafe_reached` class, and
  the read-set in words, grouped by kind ("re-runs when: the fields of `User` change; the attribute list of a field of
  `User` changes; `json.DeriveSerialize` or a function it calls changes; the target changes").
- **`zaken expand <item> --debug`** re-runs the evaluation under a Debug Adapter Protocol session (`zaken_driver::dap`
  over `zaken_interp::debug`): breakpoints in generator source, stepping by statement, locals with `meta` handles
  rendered as source (`meta.Type(User)`, a `meta.Code` shown as formatted Zaken), and the partially built fragment.
  Because evaluation is deterministic (INV-INT-1), **reverse stepping** is re-execution to step *n − 1*, with no
  recording. A debug session never writes the cache.

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-INT-1 | The oracle misses UB (a false negative), so BCK unsoundness passes. Weak-memory races are a known blind spot. | wrong code | Seeded-UB suite (INV-INT-3); ASan/TSan native runs; differential runs | Fix and add a seed. A second miss in the same class triggers a design amendment of §4.2 (00 §10). |
| FAIL-INT-2 | The oracle reports a violation on a correct program (a false positive) | false rejection (of the gate) | Triage against the Tree Borrows tables; the same program in Miri-equivalent Rust when one exists | Fix the retag mapping; regression |
| FAIL-INT-3 | The interpreter diverges from native code, for example in drop order or overflow, giving a wrong constant | wrong code | Differential harness (INV-INT-11) | Fix the side that is wrong; regression in both |
| FAIL-INT-4 | A nondeterministic evaluation poisons the shared cache | wrong code | Double-run and randomized-thread tests (INV-INT-1) | Treat as a P1; disable the cache for that site kind until fixed |
| FAIL-INT-5 | An incomplete read-set leaves a stale constant | wrong code | Key-completeness mutation test (INV-X-2, INV-INT-6, INV-INT-14) | Record the missing read; regression |
| FAIL-INT-6 | Const mode is slow: locals fall to memory, or the budget is exceeded spuriously | performance cliff | `bench/comptime/` against REQ-INT-1; the placement counter | Fix the placement or dispatch; never raise the default budget to hide it |
| FAIL-INT-7 | A panic on an operation, intrinsic or extern not handled | internal error | Fuzzing; exhaustive `execute` | Regression in the same change (INV-X-7) |
| FAIL-INT-8 | A generator output captures a name (a hygiene bug) or mismatches its head | false rejection, or wrong binding | `meta/quote/hygiene/` corpus; ZK0650 cases | Fix the hygiene table |
| FAIL-INT-9 | A build action reads an undeclared input | wrong code (a stale build) | Sandboxed input directory; a double build with undeclared files mutated | Declare the input, or fix the sandbox |
| FAIL-INT-10 | S3 waits on its own module through an evaluation (a cycle) | internal error, or hang | The upstream check (ZK0630); query-engine cycle detection (ZK0631, ZK0660) | A diagnostic, never a hang |
| FAIL-INT-11 | A reflection query records a coarser hash than its answer, so a derived conformance or size constant goes stale | wrong code | INV-INT-14 mutation test; the E5a fixtures | Record the answer hash; regression |
| FAIL-INT-12 | A user-`unsafe` result is used without verification, or a `Trusted` Std bug on user input bakes a wrong constant | wrong code | INV-INT-15 fault injection; `zaken test --oracle` and the deep run re-verify `Trusted` results | Fix the class logic or the Std bug; add a seed to `comptime/unsafe/` |
| FAIL-INT-13 | A typed quote passes level 1 but its output fails S4 outside the residual classes | false rejection at a generated span (a checker gap) | INV-INT-13 corpus with generated hole values | Fix the quote checker in 04 or the hole typing here; regression |
| FAIL-INT-14 | A collection misses or adds a registrant, or its order varies | wrong code (a missing test or command) | INV-INT-17 corpus; randomized build order | Fix the scope or the sort; regression |
| FAIL-INT-15 | A package's compile-time work at cache miss blows the clean-build targets | performance cliff | REQ-INT-11 counter; REQ-INT-12 on the R8-5 workspace | Fix the generator or move the work to a build action with cached output; never raise the default package budget to hide it |
| FAIL-INT-16 | Generated declarations and signatures of the same module wait on each other | internal error, or hang | Query-engine cycle detection; the ZK0631 cycle corpus | A diagnostic naming the cycle, never a hang |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-INT-M0-1 | M0 | Crate skeleton with the module split of §2; size and dependency checks; the INV-INT-2 architecture test | Repository check is green |
| DEL-INT-M1-1 | M1 | **Toy-IR oracle** for the Phase 1 gate: allocations, Tree Borrows retags, protectors, drop flags, a scope scheduler, written apart from the toy checker | Runs the BCK lattice; 0 shared modules with the prototype checker |
| DEL-INT-M1-2 | M1 | Seeded-UB suite v0 (≥ 30 programs) on the toy IR | INV-INT-3 on the toy IR |
| DEL-INT-M1-3 | M1 | **Comptime unsafe fixture on the toy IR** (R6-1, D-174): a toy evaluation that reaches aliasing `unsafe` on an input value is classed `User`, re-run under the toy oracle and diagnosed; the same evaluation without `unsafe` is `None` and used | The two fixtures; INV-INT-15 on the toy IR |
| DEL-INT-M2-1 | M2 | Const mode on real MIR: `zaken run --interp`, scalar `const`, `const` parameters, `requires`, step and byte budgets with the D-179 step unit and the package counter, the red-green read-set, the upstream rule, two-bit taint, the unsafe class recorded, compile-time-only types (ZK0627), `meta.Arena` | REQ-INT-4, REQ-INT-5 (E3b), REQ-INT-11; INV-INT-1/6/7/8/18 |
| DEL-INT-M3-1 | M3 | Oracle mode on real MIR: provenance, drop flags, the catalog observer, violation reports, replay by seed; `verify` for `User` results | REQ-INT-2, REQ-INT-13; INV-INT-3 (≥ 60 seeds), INV-INT-4, INV-INT-15 |
| DEL-INT-M4-1 | M4 | Std's trusted `unsafe` at compile time (`List`, `Map`, arenas in `const`); Oracle on Std's test suite; tasks, platform shims and the race detector | Std tests clean under the oracle; INV-INT-11 against native output |
| DEL-INT-M4-2 | M4 | **Minimal reflection** (`Fields`, `Cases`, `Name`, `Type`, `Attribute`, `Has`, `As`) with answer recording; **typed `quote`** (expression, item and match-arm forms, typed, case, binder and applied holes, hygiene, level-1 checking with 04); field-derived bounds; the Std derivers `Eq`, `Hash`, `Ordered`, `Copy`, `Debug` and `Default` with `eq.Skip` and `debug.Skip` (D-57, D-173); `.zaken/gen`; `expand` with `--log`; origin chains | The derive corpus is green with no compiler-known derive, including every Std deriver over the enum-shape matrix of §7.10; the three R6-2 cases; INV-INT-13, INV-INT-14, INV-INT-19; E5a fixtures |
| DEL-INT-M4-3 | M4 | `embed` with manifest roots | Corpus `comptime/embed/`; E12 measured (gated at M5 by DEL-INT-M5-1) |
| DEL-INT-M5-1 | M5 | Full reflection, member quotes and **constructed declarations**, module splices, the `GenDecls` layer, **collectors**, the json derivers | INV-INT-9/10/16/17; E11, E12, E13, E13b; the §7.15 trace |
| DEL-INT-M5-2 | M5 | `build.zk`, `build.Graph`, the action executor, the sandbox, `CImport` through `cc` and `cimport` (design/15) | REQ-INT-9; the double-build test; DEL-FFI-M5-1's import goldens through `b.CImport` |
| DEL-INT-M5-3 | M5 | `expand --debug` (DAP, reverse stepping); `query comptime`; the R8-5 comptime load | REQ-INT-12, REQ-INT-14 |
| DEL-INT-M6-1 | M6 | REQ-INT-1 confirmed on `bench/comptime/`; `expand` and `--debug` in LSP and MCP | Benchmarks; tool tests |
| DEL-INT-M7-1 | M7 | The oracle's provenance rules (§4.2) cited by the Zaken-0 operational semantics in the Lean model; the `std/meta` API of §9.1 frozen for the edition | Proof references; `api diff` clean |

### 9.1 The frozen 1.0 subset (R6-5, D-182)

Frozen by name at **M3 exit**; implemented across M2–M5 as §9 places it. Anything not listed is not 1.0.

| Area | In 1.0 |
| --- | --- |
| Entry points (D-170) | the `const` family (items, `const assert`, `const` arguments, `requires`, `const if`/`const match`, type functions); `@derive(I)`; constructed declarations `struct`/`enum N[…] = $(e)`; module splices; `@register` with `meta.Collect`; `build.zk` |
| Language attributes | `@derive`, `@deriver(F, skip: A)`, `@register`, `@budget(steps:, bytes:)`, `@oracle_shim` (design/15) |
| Quote forms | `quote(e)`, `quote { items }`, `quote struct { … }`, `quote enum { … }`, `quote match { … }`; the hole types of §7.10; applied holes |
| `std/meta` handles | `Type`, `Decl`, `Field`, `Case`, `Func`, `Module`, `Code`, `Expr[T]`, `TypeOf[B]`, `FieldOf[B]`, `Name`, `Entry[R]`, `Site`, `Error`, `Self`, `EvalArena`, `Arena` |
| `std/meta` functions | `SizeOf`, `AlignOf`, `OffsetOf`, `Apply`, `Collect`, `Log`, `Freeze`, `AllOf`, `AnyOf`, `Name` |
| Std derivers | `Eq`, `Hash`, `Ordered`, `Copy`, `Debug`, `Default`, `json.Serialize`, `json.Deserialize` |
| Std attributes for derivers | `eq.Skip` (Eq, Hash, Ordered), `debug.Skip`, `json.Name`, `json.Skip` |
| `build` | `build.Target`, `build.Options`, `build.Mode`, `build.Graph` with `CImport`, `CompileC`, `Link`, `ProvideModule` |
| Tools | `zaken expand [--json] [--log] [--debug]`, `zaken query comptime`, `zaken build --comptime-log` |
| **Post-1.0** | body transforms; quoted closures; function-body reflection; member splices inside hand-written type bodies; statement quotes; anonymous use-site type construction |
| **Never** | reflection or staging inside generic bodies (D-Q13); string insertion; compile-time I/O beyond declared inputs; `extern` calls at compile time |

## 10. Tests

- **Corpus families:**
  - `interp/`: Const and run;
  - `comptime/`: values, `budget/` (including `package/`), `fail/`, `taint/`, `unsafe/`, `upstream/`, `embed/`;
  - `meta/derive/` (including `bounds/`: `Phantom[T]`, `Map[T, int]`, a missing conformance; `skip/`),
    `meta/construct/`, `meta/splice/`, `meta/collect/` (including `trace/`), `meta/quote/` (including `hygiene/`,
    `typed/`);
  - `incr/e5a/` (the two fixtures of §7.9);
  - `build/`.
- **Oracle suites:**
  - `tests/oracle/seeded/`, one directory per violation class;
  - every accepted program of `tests/corpus/` and of the BCK lattice ([06-borrowck](06-borrowck.md) §10.2), run under
    the oracle;
  - every `Trusted` evaluation of the corpus, re-run in Oracle mode (D-174).
- **Lattice:** INT owns no axes. It is the verdict engine for every BCK lattice cell.
- **Benchmarks:**
  - `bench/comptime/` (REQ-INT-1) and `bench/comptime/unsafe/` (REQ-INT-13);
  - E3b (an exported body evaluated at compile time);
  - E5a with the two fixtures;
  - E7 (an option toggled);
  - E11 (a generator body, a constructor body);
  - E12 (an embedded asset);
  - E13 (a declaration added beside a registry splice) and E13b (a registration added; §7.15);
  - T6 with a `build.zk` fixture;
  - the R8-5 workspace with its comptime load (REQ-INT-12);
  - the large-constant-table pathology fixture.
- **Differential:** the interpreter against native output from M4 on the whole run corpus.

## 11. Review checklist

- [ ] The change names its `DEL`, `INV` and `REQ` IDs.
- [ ] No import from `zaken_mir::analysis`, and no kind property in the oracle path (INV-INT-2).
- [ ] `execute` stays exhaustive, and a new `MirOp` has its handler, its catalog row and an observer test.
- [ ] Every new intrinsic or platform shim is listed. Intrinsics count toward the ≤ 25 budget (00 INV-X-9); a new
      query is a `MetaOp` selector, not an intrinsic.
- [ ] Every new reflection query records the hash of its whole answer, including on absence (INV-INT-14).
- [ ] Nothing reads time, the environment, thread IDs or host addresses in Const or Build mode.
- [ ] A new Tree Borrows mapping row has a seeded-UB program and a clean counter-program.
- [ ] Generated code stays a tree, rendering round-trips, and every node has an origin (INV-INT-19).
- [ ] A new hole type states its positions and what level 1 assumes (§7.10).
- [ ] The unsafe class cannot be lowered by any path (INV-INT-15).
- [ ] Budgets and counters are unchanged, or the change is justified against REQ-INT-1/2/11/12.

## 12. Closed items

Every item is closed by a decision in [../17-open-questions.md](../17-open-questions.md):

| # | Issue | Source | Closed by |
| --- | --- | --- | --- |
| OI-1 | **Layouts.** S7's byte-addressed heap and `meta.SizeOf` in `const assert` and type functions (S3) need layouts long before S9, and `zaken_interp` cannot depend on `zaken_codegen`. | 00 §2, §5 | **D-56:** layouts are produced by `zaken_sema::layout`, a pure function of types and target, read by S3 (through S7), S7, S8 and S9; S9 keeps the per-instance cache and ABI lowering. Layout queries are Target-taint sources and are recorded (D-175, D-176). |
| OI-2 | 11 §11.4 said each catalog row carries "its interpreter semantics"; generated semantics would make INV-INT-4 compare the catalog with itself. | 11 §11.4 | **D-56:** the catalog holds static columns only; execution semantics are hand-written in `zaken_interp::execute`, and the declared effects are checked against it. |
| OI-3 | Basic derive at M4 needs a reflection subset at M4, or the derives would be compiler-known. | 00 §9; 16 §16.2 | **D-57:** minimal reflection and `quote` at M4 (DEL-INT-M4-2), the Std derivers; M5 adds splices, construction, collectors, json derive and the build program (D-95, D-182). |
| OI-4 | What a `const` of a type that needs drop means. | 08 §8.2 | **D-55:** it is rejected (ZK0622); Std types offer `static view` forms; `meta.Freeze` builds them at compile time (D-170). |
| OI-5 | Compile-time code tracks allocation provenance in Const mode, but Tree Borrows tags only in Oracle mode. | 08 §8.2 | **D-58, D-174:** evaluation runs without full borrow tracking; a result that reached user `unsafe` code is verified in Oracle mode before use; `Trusted` results are re-verified by the oracle test runs. |
| OI-6 | The intrinsic budget includes `MetaQuery`, `MetaEmit` and `BuildDeclare`. | 00 §11 rule 2 | **D-58, D-74:** registered as 12-std's I23–I25; the budget is 25 of 25; every metaprogramming feature of this cycle is a `MetaOp` selector (D-170–D-183 add no intrinsic). |
| OI-7 | A reflection query recorded the `api` hash, which omits private fields and layouts. | MW-16, R8-2 | **D-175** (§7.9 fixtures). |
| OI-8 | The quote body was not type-checked until materialization. | R6-3 | **D-172** (§7.10). |
| OI-9 | Derive bounds were a "fixed fieldwise rule" that S2 cannot compute. | R6-2 | **D-173** (§7.11). |
| OI-10 | Where splice outputs and constructed members live relative to `DeclTable`. | NEW-R03-15 | **D-178** (§7.11). |
| OI-11 | One taint bit per evaluation (here) against two bits per value (03). | NEW-R03-12 | **D-176** (§7.8). |
| OI-12 | The contents of the D-106 collector section. | NEW-R03-5 | **D-177** (§7.15). |
