# Zaken engineering design: interpreter, oracle and metaprogramming (INT)

Status: design for review. Nothing here is implemented, and no number in it
is a measurement. The normative sources are
[../08-metaprogramming.md](../08-metaprogramming.md), the oracle row of
[../11-compiler.md](../11-compiler.md) §11.7, and [../04-memory.md](../04-memory.md)
§4.13. The borrow checker that the oracle tests is
[06-borrowck](06-borrowck.md).

## 1. Purpose and scope

`zaken_interp` executes MIR. One execution engine serves three modes:

| Mode | Used for | Checks |
| --- | --- | --- |
| **Const** | `const` items, `const` parameters, `requires`, type functions, derivers, module splices | bounds, allocation liveness, initialization, alignment, value validity, budgets, hermeticity |
| **Build** | `build.zk` | Const, plus one capability: declaring build actions |
| **Oracle** | running every accepted corpus and lattice program, and Std's tests, in checking mode | Const, plus concrete provenance in the Tree Borrows style, protectors, dynamic drop flags, data races between tasks, and catalog conformance |

In scope:
1. The value representation, the emulated byte-addressed heap with
   provenance, frames, the step and memory budgets.
2. Dynamic drop flags on MIR taken **before** drop elaboration.
3. Running Std's trusted `unsafe` code at compile time.
4. The oracle mode, its violation classes, its catalog check and its
   independence from `06-borrowck`.
5. Compile-time evaluation: requests, keys, hermeticity, `embed`, the
   upstream-only rule and taint.
6. The reflection API, `quote` and `$(…)` materialization into typed
   fragments, `@derive` through `@deriver`, module splices, `.zaken/gen` and
   `zaken expand`.
7. The build program: graph construction, actions, `CImport` and sandboxing.

Non-goals:
- **Static analysis of any kind.** That belongs to `zaken_mir::analysis` (00
  §2). The interpreter never decides whether a program is well-formed. It
  executes the program and reports what it observed.
- **A third IR.** The interpreter runs MIR directly. Its per-function
  `FrameLayout` is a side table of slot offsets that lowers nothing (§8.1).
- **A JIT.** Weak-memory modelling: atomics are sequentially consistent in
  the oracle (FAIL-INT-1 names the blind spot).
- **Staged generics, body transforms, quoted closures and function-body
  reflection** ([../08-metaprogramming.md](../08-metaprogramming.md) §8.9).
- **Executing build actions.** The driver does that (§2).

## 2. Owner

| Module | Contents |
| --- | --- |
| `zaken_interp::value` | `Immediate`, `Pointer`, `ConstValue` |
| `zaken_interp::memory` | allocations, init masks, provenance maps, the emulated allocator |
| `zaken_interp::provenance` | the Tree Borrows tree, retags, protectors (Oracle only) |
| `zaken_interp::frame` | frames, `FrameLayout`, dynamic drop flags |
| `zaken_interp::exec` | `execute`: the one exhaustive match over `MirOp` (INV-X-4) |
| `zaken_interp::intrinsics` | the compiler intrinsics, including `meta_query`, `meta_emit` and `build_declare` |
| `zaken_interp::platform` | the virtual platform shims for Oracle mode |
| `zaken_interp::sched` | interpreted tasks, the seeded scheduler, the race detector |
| `zaken_interp::oracle` | the violation report and the catalog observer |
| `zaken_interp::comptime` | requests, read-sets, hermetic environment, upstream check, taint, `embed` |
| `zaken_interp::reflect` | reflection handles and tables |
| `zaken_interp::quote` | templates, hygiene, materialization |
| `zaken_interp::gen` | the derive and module-splice drivers |
| `zaken_interp::buildprog` | `build.Graph` construction |

Outside the crate, but specified here:
- `zaken_driver::genfiles` writes `.zaken/gen`.
- `zaken_driver::actions` executes, caches and sandboxes build actions.
- `zaken_driver::cimport` is the `zaken-cimport` tool, built on libclang.
- `zaken expand` is a CLI command.

Review tier: **three reviewers** for `memory`, `provenance`, `frame`, `exec`,
`sched` and `oracle`, which is the provenance model in the soundness core (00
§10). One reviewer suffices for the rest.

**Size budget.** The crate is 15–25K lines, excluding generated catalog code:

| Part | Lines |
| --- | --- |
| `exec` | ≈4K |
| `memory` + `provenance` | ≈4.5K |
| `intrinsics` + `platform` | ≈3K |
| `sched` | ≈2K |
| `comptime` | ≈1.5K |
| `reflect` | ≈2K |
| `quote` | ≈3.5K |
| `gen` + `buildprog` | ≈2K |
| **Total** | **≈22.5K** |

The driver parts are budgeted separately: the gen writer ≈1K lines, actions
and sandbox ≈3K lines, and `cimport` ≈2K lines plus libclang.

## 3. Interfaces

```rust
// zaken_interp
pub enum Mode { Const, Build, Oracle(OracleConfig) }

pub fn evaluate(req: &EvalRequest, env: &EvalEnv<'_>) -> EvalResult;
pub fn run_oracle(entry: OracleEntry, env: &EvalEnv<'_>, cfg: &OracleConfig) -> OracleReport;

pub struct EvalRequest {
    pub site: EvalSite,
    pub callee: mir::InstanceRef,          // the function to run, fully instantiated
    pub args: SmallVec<[ConstValue; 4]>,
    pub demanded_by: Demand,               // Signature(ModuleId) | Body | Build | Tool
}
pub enum EvalSite {
    Const(DeclId),
    ConstParam { item: DeclId, index: u16 },
    Requires(DeclId),
    TypeFunction { func: DeclId, args: TypeArgsId },
    Derive { target: DeclId, interface: DeclId },
    Splice { module: ModuleId, index: u16 },
    BuildProgram(PackageId),
}

pub struct EvalEnv<'a> {
    pub mir: &'a dyn MirProvider,          // MIR **before drop elaboration**, by instance
    pub catalog: &'a catalog::Catalog,
    pub layouts: &'a dyn LayoutLookup,     // see OI-1
    pub decls: &'a dyn ReflectSource,      // signatures, decl tables, conformance index, attributes
    pub options: &'a BuildOptions,         // target and options; every read is recorded
    pub files: &'a dyn InputFiles,         // embed: manifest input roots only
    pub budget: Budget,                    // steps, bytes
    pub counters: &'a zaken_base::Counters,
}

pub struct EvalResult {                    // the S7 fact (00 §5)
    pub outcome: EvalOutcome,              // Value(ConstValue) | Fragments(Vec<GeneratedFragment>) | Graph(BuildGraph) | Failed(EvalFailure)
    pub reads: ReadSet,                    // everything read, with hashes (§8.6)
    pub tainted: bool,                     // read build.Target or build.Options (§8.8)
    pub steps: u64,
    pub bytes_peak: u64,
}

pub struct OracleReport {
    pub verdict: OracleVerdict,            // Clean | Abort(AbortKind) | Violations(Vec<Violation>) | Unsupported(String) | Budget
    pub catalog_mismatches: Vec<CatalogMismatch>,
    pub schedules_run: u32,
}
```

**Dependency injection.** S3 and S4 (`zaken_sema`) demand S7, but
`zaken_sema` lies to the left of `zaken_interp` (00 §2). The interface is
therefore defined on the left and implemented by the driver:

```rust
// zaken_sema::eval (owned by RES/TYP; declared here for the contract)
pub trait EvalProvider: Sync {
    fn eval(&self, req: EvalRequest) -> Arc<EvalResult>;   // a driver query, cached by key
}
```

`zaken_driver` implements the trait by calling `zaken_interp::evaluate` inside
a query. The query engine detects cycles and reports them (ZK0631).

**Facts read:**
- MIR before drop elaboration;
- catalog rows, for dispatch names and for their declared effects (Oracle
  check);
- layouts;
- signatures, declaration tables, the conformance index and attribute values
  (reflection, method dispatch);
- build options.

**Facts never read:** `MoveFacts`, `LoanFacts`, `FinishFacts`, `ErrorFacts`,
`TaskFacts`, and every kind property in the oracle path (INV-INT-2).

**Facts produced:** `EvalResult` (00 §5, S7). `OracleReport` is a test
product, not a compiler fact.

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
    pub kind: AllocKind,                   // Stack(FrameId) | Heap | Static | Const | Reflection
    pub align: u8,
    pub state: AllocState,                 // Live | Freed (a tombstone kept: IDs are never reused)
    pub tree: Option<BorrowTreeId>,        // Oracle only
    pub interior: RangeSet,                // bytes inside `@interior` types (Cell, RefCell)
}
```

- **Addresses.** An address is deterministic: `base(alloc) = id · 2³² +
  0x1000`, so a pointer cast to an integer is reproducible. Integer-to-pointer
  casts get wildcard provenance in Oracle mode, as Miri's permissive mode does,
  and are reported as `info`.
- **Local placement.** Before running a function, a pre-scan of its MIR marks
  every local that is ever borrowed, has its address taken, or (in Oracle
  mode) has a type whose layout contains a pointer. Those locals live in a
  stack allocation, and the rest are `Immediate`. This is the main reason
  Const mode can meet its speed target.
- **Interning.** At the end of an evaluation, `ConstValue = { bytes, relocs:
  Vec<(offset, ConstAllocId)> }` interns every allocation reachable from the
  result as a read-only static allocation, hashed by content. A constant whose
  type needs drop is rejected (ZK0622), because a constant is never dropped.
  Types such as compiled regex tables offer a `static view` form (OI-4).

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
| `Borrow(change, p)`, a `change` argument | child tag `Reserved` (`ReservedInterior` on interior ranges); `Active` on first write. This matches two-phase `change` arguments (06 R14). |
| function entry: by-reference look parameter | `Frozen` with a protector for the call |
| function entry: `change` parameter | `Reserved` with a protector |
| function entry: a parameter whose layout contains pointers (`str`, `[]T`, view structs) | each contained pointer is retagged by its static mode, from the parameter's `change`/look declaration in MIR |
| raw pointer from a view (`buf.Ptr()`) | no retag; inherits the tag (Std `unsafe` acts under the view's authority) |
| static and `Const` allocations | root `Frozen`; writes are violations |
| drop or free | a write access to every byte, then deallocation. Freeing under a live protector is a violation. |

Reads and writes follow the Tree Borrows transition tables for child and
foreign accesses. An access through a `Disabled` tag, or one that would
disable a protected tag, is a violation.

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

MIR before elaboration carries `Drop(place)` at every scope exit for every
local that needs drop, plus `StorageDead`. The interpreter manages the init
bits itself:
- it sets them on assignment;
- it clears them on a move-out, as the catalog row's `moves` field says;
- at `Drop(p)` it runs drop glue only for the initialized parts.

The drop glue is computed by the interpreter from the type's structure: the
user `Drop` first, then the fields in reverse order. A `take self` method
ends with field drops that skip `Drop`, because MIR marks the place as
`DropFields`. This is deliberately a second implementation of drop order,
independent of ANL's elaboration. Differential testing against native code
reconciles the two (FAIL-INT-3).

### 4.4 Tasks (Oracle mode)

- An interpreted thread is a stack of frames.
- Std's runtime is Zaken code. The `stack_switch` intrinsic switches the
  interpreter between fiber stacks, and OS threads are interpreter threads.
- A seeded scheduler preempts at atomics, stack switches and blocking
  platform shims.
- **Races.** Every non-atomic access updates a FastTrack-style vector-clock
  shadow per 8-byte range. Atomics and the runtime's park and wake
  synchronize the clocks.

### 4.5 Metaprogramming values

```rust
pub struct MetaHandle { pub kind: MetaKind, pub id: u32 }      // stored as a scalar pair in interp memory
pub enum MetaKind { Type, Decl, Field, Case, Func, Module, Code, Attribute }

pub struct QuoteTemplate {                 // produced at S4 for each quote; stored in HIR as a constant
    pub tree: syntax::GreenNodeId,         // the quoted syntax, from the source file
    pub hygiene: Vec<HygieneEntry>,        // per identifier token in reference position
    pub holes: Vec<HoleKind>,              // Type | Name | Expr | Decls | Constant, from syntactic position
}
pub enum HygieneEntry { Resolved(DeclId), BoundInside(u32), Literal }

pub struct GeneratedFragment {
    pub tree: syntax::GreenNode,           // a typed syntax tree, never text
    pub hygiene: HygieneTable,
    pub origin: Origin,                    // generator, target decl or splice site, input hash
}

pub struct BuildGraph { pub actions: Vec<Action>, pub provides: Vec<(ModuleName, ActionOutput)> }
pub enum Action {
    CImport { header: InputPath, defines: Vec<String>, includes: Vec<InputPath> },
    CompileC { sources: Vec<InputPath>, flags: Vec<String> },
    Link { lib: String },
}
```

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-INT-1 | **Determinism.** The same `EvalRequest` and the same read-set values give a byte-identical `EvalResult`. An evaluation is single-threaded, and Oracle schedules come from recorded seeds. | Double-run test; randomized host thread counts |
| INV-INT-2 | **Oracle independence.** `zaken_interp` imports nothing from `zaken_mir::analysis::*`. The modules `memory`, `provenance`, `frame`, `exec`, `sched` and `oracle` import no `TypeProps` or `InstanceProps` (kind, `local`, needs-drop); only `reflect` may. The oracle runs MIR before drop elaboration. | Architecture test over `use` paths and the crate graph |
| INV-INT-3 | **Oracle sensitivity.** Every program in the seeded-UB suite (`tests/oracle/seeded/`) produces its named violation class. The suite has at least 60 programs across every class of §8.3. | Oracle harness |
| INV-INT-4 | **Catalog conformance.** For every executed operation, the observed reads, writes, retags, moves, frees, failures, blocks and panics are a subset of the effects its `OpRow` declares. Every declared move clears the operand's init flag, and every declared loan kind matches the retag observed. | The catalog observer, on every oracle run |
| INV-INT-5 | `exec::execute` is the interpreter's only match on `MirOp`. It is exhaustive, with no catch-all arm (INV-X-4). | Source lint |
| INV-INT-6 | **Hermeticity.** An evaluation's result depends only on its request and its read-set. Changing anything outside the read-set, such as the environment, the clock, the working directory or undeclared files, leaves the result unchanged. | Mutation test over the comptime corpus |
| INV-INT-7 | **Upstream only.** An evaluation demanded by S3 for module `M` executes no function declared in `M` or in a module not upstream of `M`. | Checked at every frame entry (ZK0630); corpus |
| INV-INT-8 | **Exact budgets.** Step and byte counts are deterministic, and exceeding a budget fails at the same step on every run. | Double-run test |
| INV-INT-9 | **Generated code is a tree.** Fragments reach S2 as syntax trees and are never re-parsed from rendered text. Rendering round-trips: `parse(render(t)) == t`. Only `CImport` output is text, because an external tool produces it. | Round-trip test over every generated fragment in the corpus |
| INV-INT-10 | `meta.Module().Decls()` never returns a splice output. | Corpus case with two splices that query each other |
| INV-INT-11 | **Differential agreement.** The interpreter's output equals native output, debug and release, on the run corpus. | TEST differential harness (from M4) |
| INV-INT-12 | Const and Oracle modes compute the same values. Oracle mode only adds checks. | Every comptime corpus case is also run in Oracle mode |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-INT-1 | Const mode runs **at most 50× slower than native code on table builders**: CRC tables, Unicode property tables, regex DFA construction, perfect-hash builders. | `bench/comptime/`, against the same Zaken function compiled with `--release` |
| REQ-INT-2 | Oracle mode is ≤ 2,000× native (Miri class). The whole lattice of [06-borrowck](06-borrowck.md) §10.2 runs under the oracle in ≤ 10 min on 8 cores. | Oracle harness timings |
| REQ-INT-3 | The crate is ≤ 25K lines, excluding generated code. | Repository check |
| REQ-INT-4 | Default budgets: 10⁷ steps (loop back-edges plus calls) and 256 MiB of emulated memory per evaluation. `@budget(steps: …)` raises the step budget at one site. Exceeding a budget is a compile error naming the evaluation and its call path. | Corpus `comptime/budget/` |
| REQ-INT-4b | Oracle runs use their own budgets: 10⁹ steps and 1 GiB per program, configurable in `OracleConfig`. | Harness config |
| REQ-INT-5 | An E3b edit re-runs only the evaluations whose read-set contains the edited function's MIR hash. An unchanged result stops invalidation (early cutoff). | Work counter `interp.evaluations` |
| REQ-INT-6 | E7, E11, E12 and E13 hold. An option toggle re-runs only the evaluations that read that option. A generator edit re-runs that generator once per annotated declaration. An embedded asset edit re-runs the evaluations that read it. A declaration added to a module with a registry splice re-runs the splice only if its query result changed. | E-suite work counters |
| REQ-INT-7 | Evaluation setup costs ≤ 50 µs, with no global initialization (INV-X-8). | Micro-benchmark |
| REQ-INT-8 | A compile-time failure or panic reports the failure value and a compile-time trace (call path with spans) at the `const` site. | Corpus `comptime/fail/` |
| REQ-INT-9 | A cached build graph with unchanged inputs reruns 0 actions and costs ≤ 5 ms within T6. | E0 with a `build.zk` fixture |
| REQ-INT-10 | Derive and splice drivers run per declaration, in parallel. | Counter `interp.generators` with parallel timings |

**Derivation of REQ-INT-1.**
- A table builder is a scalar loop over immediates.
- Executing one MIR statement on an immediate costs a dispatch through
  `execute` plus an operand fetch from `FrameLayout` slots, about 20–40 host
  instructions.
- Native code spends about one instruction per MIR-level operation once
  optimized.
- That gives an expected 20–40×, and 50× is the gate. It holds only if those
  locals stay `Immediate`, which is the reason for the placement pre-scan
  (§4.1).

## 7. Algorithms

### 7.1 The interpreter loop

1. **Entering a function** looks up or builds its `FrameLayout`, cached per
   MIR hash. It allocates the frame in the evaluation arena and applies
   function-entry retags (Oracle). Then it checks the upstream rule (§7.7) and
   counts one step.
2. **A statement** calls `execute(op, operands)`. The catalog generator emits
   a dense table from `OpId` to the `exec` function. The hand-written `match`
   in `exec.rs` is the semantics. The catalog's "interpreter semantics" field
   only names the handler (OI-2), so the observer of INV-INT-4 compares two
   independent statements of an operation's effects.
3. **A loop back-edge** counts one step.
4. **A terminator**:
   - a call pushes a frame;
   - a failure edge propagates the failure value;
   - a cancellation point checks the task's flag (Oracle with tasks);
   - `Drop` applies the drop flags (§4.3).

### 7.2 Memory accesses

Every load and store passes these checks, in order:
1. the allocation is live, else `UseAfterFree`;
2. the access is in bounds, else `OutOfBounds`;
3. the alignment is right;
4. on a read, the bytes are initialized, else `UninitRead`;
5. the value is valid for its type: `bool` is 0 or 1, enum discriminants
   exist, and a `rune` is a valid Unicode scalar value.

Oracle mode then applies the Tree Borrows access to the tag's tree and the
race-detector update. The checks are O(1) amortized: run-length init masks,
and range maps with cached last lookups.

### 7.3 Std's trusted `unsafe` at compile time

- **Allocation.** Std's allocators call the allocation intrinsics, which the
  interpreter backs with emulated `Heap` allocations. Arena page pools and
  counted handles are ordinary Zaken code over those intrinsics, so a
  `List[T]` built in a `const` runs the same code as at run time.
- **Raw pointers.** Pointer arithmetic and raw reads and writes are checked by
  §7.2.
- **What Const mode refuses:**
  - `extern` calls (ZK0620);
  - `spawn`, `stack_switch` and clock or environment intrinsics (ZK0620);
  - an `unsafe` block in a package not marked trusted (ZK0621). Only the
    toolchain's own Std packages carry the trust mark in the toolchain
    manifest. A user manifest cannot set it.
- **Aliasing in Const mode.** Aliasing UB in Std is not detected in Const mode,
  because Tree Borrows is off there. Such a bug cannot make a constant
  nondeterministic, because the interpreter has no optimizer. Oracle mode
  finds it when it runs Std's test suite (DEL-INT-M4-1).

### 7.4 Oracle mode

1. **Entry.**
   - `run_oracle` takes a corpus or lattice program's `Main`, or one `test`
     block.
   - Programs that use tasks run with `cfg.schedules` seeds, 4 by default.
   - Programs without tasks run once.
2. **Platform.** `platform` implements a fixed table of the extern functions
   Std's lowest layer uses:
   - an in-memory file system, and standard I/O to buffers;
   - a fixed monotonic clock;
   - memory mapping through the emulated allocator;
   - thread creation as interpreter threads;
   - an emulated I/O poller.

   Any other extern gives `Unsupported`, which must be 0 for lattice programs.
3. **Verdicts.** These are the violation classes:
   - `UseAfterFree`, `DoubleFree`, `OutOfBounds` (reached inside `unsafe`,
     because safe bounds failures are aborts);
   - `UninitRead`, `InvalidValue`, `Misaligned`;
   - `Aliasing { tag, access, perm }`, `ProtectorViolation`;
   - `DataRace { a, b }`;
   - `WriteToStatic`.

   A program panic (bounds, overflow, the arena count, `assert`) is
   `Abort(kind)`, not a violation. Leaks are reported as information, since
   04 §4.13 does not guarantee leak freedom.
4. **The catalog observer.** For each executed operation, an observer records:
   - the places whose bytes were read or written, attributed through the
     operand places;
   - the retags made, with their kind;
   - the init flags cleared;
   - whether a failure edge, a park or a panic occurred.

   A `CatalogMismatch { op, field, declared, observed }` is reported when the
   observed set is not contained in the declared one, or a declared move or
   loan did not happen. The mismatch is assigned to the catalog owner (05-mir).
5. **The report** names the violation, both tags' creation sites with spans,
   and the schedule seed, so a failure can be replayed exactly.

### 7.5 Why the oracle is independent of 06-borrowck

1. **Inputs.**
   - BCK reads MIR after drop elaboration, `MoveFacts`, signatures'
     `DepSpec` and `WriteBack`, kind properties and catalog loan rows.
   - The oracle reads MIR **before** elaboration, layouts, and catalog rows
     only to check them. INV-INT-2 enforces this.
2. **Algorithm.**
   - BCK is a static analysis over all paths, with loan sets and liveness.
   - The oracle replays concrete accesses against provenance trees on one
     execution. No data structure, function or table is shared.
3. **The catalog** is the one semantic table both touch. BCK believes it,
   and the oracle tests it (INV-INT-4). A wrong row cannot hide from both.
4. **What is still shared:** the parser, the type checker, HIR→MIR lowering
   and layouts. A lowering bug visible to both is the remaining blind spot. It
   is covered by:
   - differential testing against native debug and release code (INV-INT-11);
   - ASan/TSan builds of the native output on the run corpus at M4;
   - MIR unit tests in 05-mir.
5. **Sensitivity.** An oracle that never reports anything would also be
   "independent". INV-INT-3, the seeded-UB suite, proves the oracle actually
   detects each class. Each seed is a short Zaken program that reaches the
   violation through `unsafe`, so it does not depend on BCK accepting it.

### 7.6 Compile-time evaluation: requests, keys and reuse

Keys follow rustc's red-green scheme: the identity is fixed in advance, and
the validity is discovered during the run.
- **Identity:** `(site, callee instance, BLAKE3 of the argument ConstValues,
  evaluator version)`.
- **Read-set**, recorded in order during the run:
  - `Mir(instance, hash)` at first entry to each function;
  - `Fact(kind, id, hash)` for every reflection query, including **absent**
    results ("no `json.Skip` attribute");
  - `Option(name, value)` for every target or option read;
  - `Embed(path, hash)`;
  - `Const(id, hash)` for every interned constant read.
- **Reuse.** The driver re-validates the read-set in order. If every entry
  still has its hash, the cached result is reused. At the first changed entry
  the evaluation runs again. If the new result's hash equals the old one,
  dependents stay green (early cutoff).
- **Failures**, budget errors included, are cached under the same key.

**Hermetic rules**, each enforced by construction:
- **No clock, environment, network or file access** except `embed`. Those are
  extern or intrinsic calls that Const mode refuses.
- **No global mutable state survives an evaluation.** Each evaluation gets a
  fresh heap. Statics are readable only as interned constants.
- **Deterministic iteration.** Std's `Map` iterates in insertion order (a Std
  property, tested), and addresses are deterministic (§4.1).
- **Single thread:** no `spawn`.

**`embed(path)`.**
- `path` is relative to the package. After normalization it must lie under an
  input root declared in the manifest. Escaping a root with `..` or a link is
  ZK0623.
- The bytes are hashed into the read-set and returned as a `static []byte`
  interned constant. Their size counts against the memory budget.

### 7.7 The upstream-only rule

The rule applies when `Demand::Signature(M)`, that is, when S3 asks for:
- a constant used in a type;
- a type function;
- a `requires` predicate;
- a deriver;
- a module splice;
- the build program.

The evaluator then holds `allowed = upstream*(M) \ {M}` as a bitset over
module IDs, built from the module graph. Every frame entry checks
`allowed[callee.module]`. A violation is ZK0630, naming the call path from
the site to the offending function. Std modules are always upstream of user
modules. Evaluations demanded by bodies (`Demand::Body`, such as `CrcTable`
in a body) may call their own module. Their cycles are found by the query
engine (ZK0631).

### 7.8 Taint

Taint is **per evaluation**, not per value. It is sound because it
over-approximates.
- `EvalResult.tainted` is true when the read-set contains an `Option` entry,
  or a `Const` entry whose result was tainted.
- `meta.SizeOf` and every layout query count as `Option(target)`, because
  layouts depend on the target.
- S3 rejects a tainted value in an exported signature, an exported constant or
  an exported layout, outside a module whose name marks it as a platform
  module (ZK0640, owned by RES, fed by this flag).
- Per-value taint was rejected: it costs a shadow bit on every value, and it
  buys only fewer errors on exported constants, which are rare.

### 7.9 Reflection

The reflection API is Std code in `std/meta` over **one** intrinsic,
`meta_query(op: u16, handle, args)`. The `op` table is generated, and each
`op` is a pure read of S3 facts. A second intrinsic, `meta_emit`, is used
only by the quote materializer. The surface:

| Type | Queries |
| --- | --- |
| `meta.Type` | `Name()`, `Kind()` (struct, enum, scalar, view…), `Fields()`, `Cases()`, `Params()`, `Implements(I)`, `IsView()`, `IsCopy()`; `meta.SizeOf[T]()`, `meta.AlignOf[T]()` (tainted) |
| `meta.Decl` | `Name()`, `Type()`, `Fields()`, `Cases()`, `Attribute[A](): ?A`, `Attributes()`, `Module()`, `IsExported()` |
| `meta.Field` | `Name()`, `Type()`, `Index()`, `Attribute[A]()`, `IsExported()` |
| `meta.Case` | `Name()`, `Payload(): []meta.Field` |
| `meta.Func` | `Name()`, `Params()`, `Result()`, `Fails()` (signatures only; bodies are not inspectable in 1.0) |
| `meta.Module` | `Decls()`, which returns source-written and derived declarations, never splice outputs; `.WithAttribute[A]()` |
| `meta.Code` | opaque; built only by `quote` and `meta.AllOf`/`meta.AnyOf` |
| `meta.Error` | `At(target, message)`, a failure whose span is the target's declaration |

- **Handles** are `(kind, u32)` scalar pairs. Lists such as `Fields()` are
  returned as slices into a read-only `Reflection` allocation built for that
  evaluation.
- **Attribute values** are `ConstValue`s that S3 already evaluated, because
  attributes are typed constants.
- **Recording.** Every query records `Fact(kind, id, hash)` in the read-set:
  - `Fields()` records the type's `api` hash;
  - `Attribute[A]()` records the attribute list hash of that declaration,
    including when the attribute is absent;
  - `Implements` records the conformance-index entry, present or absent.

### 7.10 `quote` and `$(…)` materialization

1. **At S4 (TYP).** A `quote { … }` or `quote(expr)` is parsed with its file,
   and a `QuoteTemplate` is built:
   - every identifier in **reference position** that resolves at the quote
     site becomes `Resolved(DeclId)`;
   - a name bound inside the quote (a parameter, `self`, a local) becomes
     `BoundInside`;
   - a name in **declaration position** is `Literal`;
   - every `$(e)` becomes a hole whose kind comes from its syntactic
     position. `e` is type-checked against the matching Std type: `meta.Type`,
     `str` or `meta.Field` for a name, `meta.Code`, or a constant type.
   The quote body itself is not type-checked here, because its holes are
   unknown.
2. **At evaluation.** A `quote` expression produces a `meta.Code` value:
   `(TemplateId, hole values)`.
3. **Materialization** (`quote::materialize`, through `meta_emit`, when the
   generator returns) builds a green tree with `zaken_syntax`'s builder. It
   substitutes each hole:
   - a type becomes a type node carrying a hygienic reference to its `DeclId`;
   - a name becomes an identifier token, checked to be a valid identifier
     (ZK0652);
   - a `meta.Code` is materialized recursively;
   - a constant becomes a literal node.

   `Resolved` identifiers are emitted as hygienic references, so they resolve
   to the same declaration at the landing site whatever is in scope there.
   `BoundInside` names get a hygiene suffix that cannot collide with
   user-written names.
4. **The result is a `GeneratedFragment`.** S2 and S3 index it as a tree, and
   S4 type-checks it like source. A type error inside it is reported at the
   fragment span, with a secondary span at the derive or splice site.

### 7.11 Generators

**`@derive(I)`.**
1. S2 sees `@derive(I)` syntactically and **reserves the conformance head**
   `extend T: I` in the declaration table. For a generic `T[P]`, the head is
   `extend[P: I] T[P]: I`, by the fixed fieldwise rule. S3's conformance index
   and the type properties (for example Copy-ness through `@derive(Copy)`)
   therefore see the head before any generator runs.
2. `I`'s `@deriver(F)` names `F`, which must be upstream of `T`'s module
   (§7.7).
3. The evaluator runs `F(target: meta.Decl)` once per annotated declaration,
   in parallel across declarations, and materializes the result.
4. The output must contain exactly one `extend` whose head equals the
   reserved head, plus optional private helper functions. Anything else is
   ZK0650.
5. S4 checks the emitted conformance like handwritten code.

**Module splices.**
1. A top-level `$(G(args))` is a splice site, known right after parsing.
2. Its output declarations join the module's declaration table at that site.
   A name clash with a source declaration is ZK0651.
3. `meta.Module().Decls()` excludes every splice output (INV-INT-10), so no
   splice can observe another and splice order is unobservable.
4. A registry splice's read-set records the query and its result (names and
   attributes), so E13 re-runs it only when that result changes.

**`.zaken/gen` and `zaken expand`.**
- `zaken_driver::genfiles` renders each fragment with the formatter to
  `.zaken/gen/<content-hash>/<module>/<origin>.zk`.
- The file starts with a header comment naming the generator, the target
  declaration or splice site, the input hashes and the evaluator version.
- Files are written atomically, are never read back by the compiler
  (INV-INT-9), and are removed by `zaken clean`.
- `zaken expand <item> [--json]` prints:
  - the expanded declarations;
  - for each `const if`, the arm chosen and the value that chose it;
  - origin spans.

### 7.12 The build program

1. **Evaluation.**
   - `build.zk` exports `func Build(change b: build.Graph) fails build.Error`.
   - It is evaluated in `Mode::Build`, which is Const mode plus the intrinsic
     `build_declare(action) -> ActionOutput`. That intrinsic **appends** a
     node and returns an opaque handle, so it executes nothing.
   - `b.ProvideModule(name, out)` records a module provided by an action.
   - The resulting `BuildGraph` is the `EvalResult`, cached by the §7.6 rules.
   - The build program may read files only through declared inputs, with the
     same rule as `embed`.
2. **Action keys.** Each action has the key `BLAKE3(kind, arguments, content
   hashes of its declared inputs, tool identity)`. The tool identity is the
   hash of the tool binary plus its locked version, so native actions hash
   their toolchain (review-notes, build-speed P2).
3. **Execution** (`zaken_driver::actions`) is demand-driven, from the modules
   a package's code imports and the objects the link needs. Outputs go to the
   content-addressed cache. An unchanged graph with unchanged inputs runs
   nothing (REQ-INT-9).
4. **The sandbox.**
   - Each action runs as a subprocess in a fresh directory that contains only
     its declared inputs, hard-linked or copied. Undeclared relative reads
     therefore fail by construction.
   - The environment is cleared to a fixed allow-list.
   - Network access is denied: a network namespace on Linux, a sandbox profile
     on macOS, and an AppContainer without the network capability on Windows.
   - Absolute-path reads cannot be fully blocked on Windows. They are detected
     by the double-build test (FAIL-INT-9).
   - Only declared output paths are collected.
5. **`CImport`.**
   - It runs the compiler-supplied tool `zaken-cimport` (libclang) as an
     action, and writes a readable `sdl.zk` under `.zaken/gen/cimport/<hash>/`.
   - This output is text produced by an external tool, so it is parsed like
     any source. It is the one exception in INV-INT-9.
   - `ProvideModule` makes it importable inside the package.

### 7.13 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| Compiling MIR to an interpreter bytecode | That is a third IR between syntax and the backend (00 §4 budget). `FrameLayout` plus immediates is the cheaper route to 50×. |
| A JIT for compile-time code | Complexity and nondeterminism risk, and the 50× target does not need it. |
| A separate compile-time evaluator and oracle | Two executions of Std's semantics that could drift. 08 §8.2 requires one component. |
| Stacked Borrows | Two-phase `change` arguments and reserved-until-written exclusive views map directly onto Tree Borrows' `Reserved`. Stacked Borrows rejects more correct `unsafe` Std patterns. |
| Oracle on MIR after drop elaboration | It would consume ANL's drop decisions, the facts BCK also trusts, and so break independence. |
| Per-value taint | Its cost was not justified (§7.8). |
| Running build actions inside the interpreter | Actions are processes. Recording a graph keeps configuration cheap and cacheable, as Zig's configure/make split does. |
| String-based generation (`#insert`, mixins) | Untyped and unreadable for tools (08 §8.9). |

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-INT-1 | The oracle misses UB (a false negative), so BCK unsoundness passes. Weak-memory races are a known blind spot. | wrong code | Seeded-UB suite (INV-INT-3); ASan/TSan native runs; differential runs | Fix and add a seed. A second miss in the same class triggers a design amendment of §4.2 (00 §10). |
| FAIL-INT-2 | The oracle reports a violation on a correct program (a false positive) | false rejection (of the gate) | Triage against the Tree Borrows tables; the same program in Miri-equivalent Rust when one exists | Fix the retag mapping; regression |
| FAIL-INT-3 | The interpreter diverges from native code, for example in drop order or overflow, giving a wrong constant | wrong code | Differential harness (INV-INT-11) | Fix the side that is wrong; regression in both |
| FAIL-INT-4 | A nondeterministic evaluation poisons the shared cache | wrong code | Double-run and randomized-thread tests (INV-INT-1) | Treat as a P1; disable the cache for that site kind until fixed |
| FAIL-INT-5 | An incomplete read-set leaves a stale constant | wrong code | Key-completeness mutation test (INV-X-2, INV-INT-6) | Record the missing read; regression |
| FAIL-INT-6 | Const mode is slow: locals fall to memory, or the budget is exceeded spuriously | performance cliff | `bench/comptime/` against REQ-INT-1; the placement counter | Fix the placement or dispatch; never raise the default budget to hide it |
| FAIL-INT-7 | A panic on an operation, intrinsic or extern not handled | internal error | Fuzzing; exhaustive `execute` | Regression in the same change (INV-X-7) |
| FAIL-INT-8 | A generator output captures a name (a hygiene bug) or mismatches its head | false rejection, or wrong binding | `meta/quote/hygiene/` corpus; ZK0650 cases | Fix the hygiene table |
| FAIL-INT-9 | A build action reads an undeclared input | wrong code (a stale build) | Sandboxed input directory; a double build with undeclared files mutated | Declare the input, or fix the sandbox |
| FAIL-INT-10 | S3 waits on its own module through an evaluation (a cycle) | internal error, or hang | The upstream check (ZK0630); query-engine cycle detection (ZK0631) | A diagnostic, never a hang |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-INT-M0-1 | M0 | Crate skeleton with the module split of §2; size and dependency checks; the INV-INT-2 architecture test | Repository check is green |
| DEL-INT-M1-1 | M1 | **Toy-IR oracle** for the Phase 1 gate: allocations, Tree Borrows retags, protectors, drop flags, a scope scheduler, written apart from the toy checker | Runs the BCK lattice; 0 shared modules with the prototype checker |
| DEL-INT-M1-2 | M1 | Seeded-UB suite v0 (≥ 30 programs) on the toy IR | INV-INT-3 on the toy IR |
| DEL-INT-M2-1 | M2 | Const mode on real MIR: `zaken run --interp`, scalar `const`, `const` parameters, `requires`, budgets, the red-green read-set, the upstream rule, taint | REQ-INT-4, REQ-INT-5 (E3b), INV-INT-1/6/7/8 |
| DEL-INT-M3-1 | M3 | Oracle mode on real MIR: provenance, drop flags, the catalog observer, violation reports, replay by seed | REQ-INT-2; INV-INT-3 (≥ 60 seeds), INV-INT-4 |
| DEL-INT-M4-1 | M4 | Std's trusted `unsafe` at compile time (`List`, `Map`, arenas in `const`); Oracle on Std's test suite; tasks, platform shims and the race detector | Std tests clean under the oracle; INV-INT-11 against Cranelift output |
| DEL-INT-M4-2 | M4 | **Minimal reflection** (`Fields`, `Cases`, `Name`, `Type`, `Attribute`) and `quote` materialization, enough for the Std derivers of `Eq`, `Hash`, `Copy` and `Debug` (OI-3); `.zaken/gen` and basic `expand` | The derive corpus is green with no compiler-known derive |
| DEL-INT-M4-3 | M4 | `embed` with manifest roots | Corpus; E12 |
| DEL-INT-M5-1 | M5 | Full reflection, module splices, registries, the json deriver | INV-INT-9/10; E11, E13 |
| DEL-INT-M5-2 | M5 | `build.zk`, `build.Graph`, the action executor, the sandbox, `CImport` | REQ-INT-9; the double-build test |
| DEL-INT-M6-1 | M6 | REQ-INT-1 confirmed on `bench/comptime/`; `expand` in LSP and MCP | Benchmarks; tool tests |
| DEL-INT-M7-1 | M7 | The oracle's provenance rules (§4.2) cited by the Zaken-0 operational semantics in the Lean model; the `std/meta` API frozen for the edition | Proof references; `api diff` clean |

## 10. Tests

- **Corpus families:**
  - `interp/`: Const and run;
  - `comptime/`: values, `budget/`, `fail/`, `taint/`, `upstream/`, `embed/`;
  - `meta/derive/`, `meta/splice/`, `meta/quote/` (including `hygiene/`);
  - `build/`.
- **Oracle suites:**
  - `tests/oracle/seeded/`, one directory per violation class;
  - every accepted program of `tests/corpus/` and of the BCK lattice
    ([06-borrowck](06-borrowck.md) §10.2), run under the oracle.
- **Lattice:** INT owns no axes. It is the verdict engine for every BCK
  lattice cell.
- **Benchmarks:**
  - `bench/comptime/` (REQ-INT-1);
  - E3b (an exported body evaluated at compile time);
  - E7 (an option toggled);
  - E11 (a generator body);
  - E12 (an embedded asset);
  - E13 (a declaration added beside a registry splice);
  - T6 with a `build.zk` fixture;
  - the large-constant-table pathology fixture.
- **Differential:** the interpreter against Cranelift from M4, and against
  LLVM from M6, on the whole run corpus.

## 11. Review checklist

- [ ] The change names its `DEL`, `INV` and `REQ` IDs.
- [ ] No import from `zaken_mir::analysis`, and no kind property in the oracle
      path (INV-INT-2).
- [ ] `execute` stays exhaustive, and a new `MirOp` has its handler, its
      catalog row and an observer test.
- [ ] Every new intrinsic or platform shim is listed. Intrinsics count toward
      the ≤ 25 budget (00 INV-X-9).
- [ ] Every new reflection query records a read, including on absence.
- [ ] Nothing reads time, the environment, thread IDs or host addresses in
      Const or Build mode.
- [ ] A new Tree Borrows mapping row has a seeded-UB program and a clean
      counter-program.
- [ ] Generated code stays a tree, and rendering round-trips.
- [ ] Budgets and counters are unchanged, or the change is justified against
      REQ-INT-1/2.

## 12. Open items

| # | Issue | Source | Proposed resolution (decision needed) |
| --- | --- | --- | --- |
| OI-1 | **Layouts.** 00 §5 makes `Layout` an S9 (`zaken_codegen::abi`) fact read by S9 only. A byte-addressed heap (S7) and `meta.SizeOf` in `const assert` and type functions (S3) need layouts long before S9, and `zaken_interp` cannot depend on `zaken_codegen`. | 00 §2, §5 | Amend 00: move the producer to `zaken_mir::layout`, a pure function of `InstanceProps` and the target, with readers S3 (through S7), S7, S8 and S9. Layout queries are target-tainted (§7.8). |
| OI-2 | 11 §11.4 says each catalog row carries "its interpreter semantics". If that semantics were generated from the row, INV-INT-4 would compare the catalog with itself. | 11 §11.4 | The row names the `exec` handler only. The semantics is hand-written in `exec.rs`, and the declared effects are checked against it. |
| OI-3 | The roadmap puts basic derive (Eq, Hash, Copy, Debug) at M4/Phase 3 and reflection and `quote` at M5/Phase 4. Without a reflection subset at M4, those derives would have to be compiler-known, which is library code in the compiler (00 §1, INV-X-10). | 00 §9; 16 §16.2 | DEL-INT-M4-2: deliver minimal reflection and `quote` at M4, and write the four derivers in Std. |
| OI-4 | 08 §8.6 row 8 freezes regex tables "into static data", but nothing says what a `const` of a type that needs drop means. | 08 §8.6 | A `const` value's type must not need drop (ZK0622). Std types that are built at compile time expose a `static view` form, for example `static Regex`, whose interned storage is never freed. |
| OI-5 | 08 §8.2 says compile-time code runs on "the provenance-tracking heap". This design tracks allocation provenance in Const mode, but runs the Tree Borrows tags only in Oracle mode, for speed (REQ-INT-1). | 08 §8.2 | Accept the split. Aliasing UB in Std is caught by Oracle runs of Std's tests, and Const results stay deterministic. |
| OI-6 | The intrinsic budget (≤ 25) now includes `meta_query`, `meta_emit` and `build_declare`, in addition to the allocation, stack-switch and atomic intrinsics. | 00 §11 rule 2 | Register all three in 12-std's intrinsic list with their irreducibility reasons. |
