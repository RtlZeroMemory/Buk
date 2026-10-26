# Zaken engineering design: MIR, the operation catalog and lowering

ID prefix: **MIR**. Status: design for review. Nothing here is implemented, and
no number in this document is a measurement. Budgets are labelled **D**
(derived from a measured system), **E** (extrapolated) or **U** (unanchored), as
in [../12-performance.md](../12-performance.md).

This document is the specification of the second and last IR between syntax
and the backend ([00-architecture](00-architecture.md) §4). It fixes:
- the complete MIR node list and its data layout;
- the operation catalog: its schema, its generator and its initial rows,
  including the intrinsics and the lang items MIR and code generation reference;
- the lowering rule for every HIR construct;
- the structural invariants and the debug-only verifier.

## 1. Purpose and scope

MIR is one control-flow graph per function body over **places** and
**catalogued operations**. It makes explicit what HIR leaves implicit:
- control flow, including failure edges and the cleanup that runs on every exit;
- temporaries and the place every value lives in;
- moves, copies and borrows, with the argument mode of every call;
- drops (as drop-if-initialized intents before elaboration, as unconditional or
  flag-guarded drops after it);
- the scope, spawn and join protocol of structured concurrency;
- runtime checks (bounds, overflow, division) as explicit statements.

Every S6 analysis ([07-analyses](07-analyses.md), [06-borrowck](06-borrowck.md)),
the interpreter ([08-interp-meta](08-interp-meta.md)) and code generation
([09-codegen](09-codegen.md)) read MIR, and they learn what an operation does
only from its catalog row.

**Non-goals:**
- SSA form. MIR is a memory-form IR over places, because borrows, moves and
  drops are facts about places. LLVM and Cranelift build SSA themselves.
- Optimization in debug builds. Debug MIR goes to the backend as elaborated.
- A third IR. Elaborated and optimized MIR are **phases of the same data
  structure** (§4.1), not new IRs. The node set is the same; elaboration only
  rewrites `Drop` statements and adds flag locals.
- Flow facts. Initialization, loans, obligations and error flow are analysis
  facts (§5 of 00). MIR is well formed even when a place is used uninitialized;
  that is a diagnostic or an internal error, never a structural rule.
- `const if`, `for`, `?.`, `??`, `$"…"` and `take p with {}`. HIR desugars or
  resolves them ([04-types-hir](04-types-hir.md)); MIR never sees them.
- Unwinding. A panic aborts ([../05-errors.md](../05-errors.md) §5.2), so MIR has
  no unwind edges and no landing pads.

## 2. Owner

| Module | Contents | Review tier |
| --- | --- | --- |
| `zaken_mir::ir` | MIR data structures, the builder API, the span side table, the structural verifier (`ir::verify`, compiled under `debug_assertions` and in the test runner only) | 1 reviewer |
| `zaken_mir::lower` | HIR→MIR lowering, pattern compilation, drop trees, scope lowering | 1 reviewer |
| `zaken_mir::catalog` | `catalog.toml`, the generated `OpRow` table and the query API | **3 reviewers** (soundness core, 00 §10) |
| `tools/gen_catalog` (a workspace binary, not a build script) | Reads `catalog.toml`, writes the generated Rust files in `zaken_mir`, `zaken_interp` and `zaken_codegen` | 3 reviewers (it produces catalog semantics) |

One writer per owner module per wave (00 §10). A change to `catalog.toml` that
alters a semantic column (reads, writes, loans, moves, consumes, absorbs,
crosses, may-fail, may-block, may-panic) is a design amendment to this
document first.

## 3. Interfaces

### 3.1 Inputs and outputs

```rust
// zaken_mir::lower
pub fn lower_body(
    hir: &HirBody,                 // from S4, one per function (04-types-hir)
    sigs: &dyn SigReader,          // resolved signatures, modes, error sets (S3)
    props: &dyn PropsReader,       // TypeProps (S3) and InstanceProps (pure fn, see §12)
    lang: &LangItems,              // the lang-item table (12-std)
    opts: &LowerOptions,           // { traces: bool } — the only option lowering reads
) -> LowerResult;

pub struct LowerResult {
    pub body: MirBody,             // phase = Built
    pub hash: Hash128,             // BLAKE3 of the canonical encoding, spans excluded
}

// zaken_mir::ir::verify (debug compiler builds and the test runner only)
pub fn verify(body: &MirBody, cat: &Catalog, types: &dyn TypeReader) -> Result<(), VerifyError>;

// zaken_mir::catalog
pub struct Catalog { /* generated: rows: [OpRow; N], by OpCode */ }
impl Catalog {
    pub fn row(&self, op: OpCode) -> &'static OpRow;
    pub fn rvalue_op(rv: &Rvalue) -> OpCode;   // generated, exhaustive
    pub fn stmt_op(s: &Stmt) -> OpCode;        // generated, exhaustive
    pub fn term_op(t: &Terminator) -> OpCode;  // generated, exhaustive
    pub fn intrinsic(id: IntrinsicId) -> &'static OpRow;
}
```

`LowerOptions.traces` is part of the S5 key: it changes only whether
`TraceRecord` statements are emitted (§7.8).

### 3.2 Facts produced and read

| Fact | Produced here? | Notes |
| --- | --- | --- |
| Control flow, places, temporaries (11 §11.3) | **Produced** by `lower` | The MIR body itself |
| Per-operation semantics | **Produced** by `catalog` (generated `OpRow`) | Read by every S6 analysis, `zaken_interp`, `zaken_codegen` |
| Signatures, modes, error sets, `from` sets | Read (S3) | Call argument modes and failure edges come only from the callee's signature |
| `TypeProps`, `InstanceProps` | Read | Needs-drop decides whether lowering emits `Drop`; must-finish and `local` are not read by lowering |
| HIR | Read (S4) | Including the failure-handling form of each call (§3.3) |

### 3.3 What MIR requires from HIR (interface requirement on 04-types-hir)

1. Every call node records its **handling form**: `Try`, `Catch(CatchId)`,
   `Attempt`, or `Unmarked` (no marker although the callee's set is not
   `Never`). S4 does **not** report a missing `try`; `analysis::errors` is the
   single reporter of ZK0416–ZK0419 and ZK0421 ([07-analyses](07-analyses.md)
   §7.4). Lowering produces a well-formed CFG for `Unmarked` by treating it as
   `Try` and tagging the call (`TryMarker::Missing`).
2. Every `catch` records, per arm: the matched (member type, case) pairs or
   "wildcard" or "member type", the binding local, and the guard.
3. Every expression statement whose value is not `void` and is not written
   `_ = …` is marked `ImplicitDiscard` (for ZK0421), **except** a `spawn`
   statement whose `Task` value is unused: the scope owns and joins it
   (07 §7.2).
4. `match` exhaustiveness is decided by S4. Lowering lowers an uncovered path
   to `Unreachable` and the verifier checks that S4 marked the match
   exhaustive.
5. Every `spawn` is lexically inside a `scope` (S4 rejects others) and names
   its scope: the innermost enclosing `scope` expression, or, inside a lambda,
   the scope enclosing that lambda (07 §7.2).

## 4. Data structures

### 4.1 The body

```rust
// zaken_mir::ir — all IDs are u32 newtypes from zaken_base
pub struct MirBody {
    pub phase: MirPhase,                       // Built | Elaborated | Optimized
    pub owner: ItemId,                         // the function or lambda item
    pub sig: SigId,                            // resolved signature (S3)
    pub generic: bool,                         // has type parameters
    pub locals: IdxVec<LocalId, LocalDecl>,
    pub blocks: IdxVec<BlockId, Block>,
    pub stmts: Vec<Stmt>,                      // all statements; each block owns a contiguous range
    pub rvalues: Vec<Rvalue>,                  // Stmt::Assign points here
    pub places: IdxVec<PlaceId, PlaceData>,    // interned per body: (base, projection range)
    pub projs: Vec<Proj>,
    pub operands: Vec<Operand>,                // argument and aggregate lists, by range
    pub consts: IdxVec<ConstId, ConstValue>,
    pub scopes: IdxVec<ScopeId, ScopeData>,    // lexical scopes, for drop trees and task scopes
    pub calls: IdxVec<CallId, CallData>,       // call details (§4.5), kept out of Terminator for size
    pub catches: IdxVec<CatchId, CatchInfo>,   // catch-arm metadata (§4.6)
    pub spawns: IdxVec<SpawnId, SpawnInfo>,    // spawn-site metadata (§4.7)
}

pub struct MirSpans {                          // side table, NOT part of the body hash
    pub stmt: Vec<RelSpan>,                    // parallel to MirBody::stmts
    pub term: IdxVec<BlockId, RelSpan>,
    pub local: IdxVec<LocalId, RelSpan>,
}
pub struct RelSpan { pub start: u32, pub len: u32 }   // byte offsets relative to the function's start

pub enum MirPhase { Built, Elaborated, Optimized }

pub struct LocalDecl {
    pub ty: TypeId,                            // interned; may mention type parameters
    pub kind: LocalKind,
    pub scope: ScopeId,                        // declaring lexical scope
    pub mutable: bool,                         // `var` or compiler temporary
}
pub enum LocalKind {
    Return,                                    // _0, the success value
    Error,                                     // _err, the failure value; type = the declared ErrSet
    Param { index: u16, mode: Mode },          // Mode = Look | Change | Take
    SelfParam { mode: Mode, destructured: bool }, // destructured: `take self` method declared on Self's type (07 §7.1.4)
    User,                                      // `let` / `var` / pattern binding
    Temp,
    DiscardTemp,                               // implicit discard of a non-void value (ZK0421 marker)
    ScopeState,                                // the state of one task scope (§7.9)
    Capture(CaptureKind),                      // one slot per kind (Errno, LastError) per function (§7.11)
    DropFlag,                                  // added by elaboration only
}

pub struct Block {
    pub stmts: Range<u32>,                     // into MirBody::stmts
    pub term: Terminator,
    pub kind: BlockKind,
}
pub enum BlockKind { Normal, Cleanup { run: CleanupRunId } }

pub struct ScopeData {
    pub parent: Option<ScopeId>,
    pub kind: ScopeKind,
}
pub enum ScopeKind { Block, Loop { label: Option<LabelId> }, Task { state: LocalId }, Unsafe }
```

**Layout budgets** (static assertions in `ir`): `Stmt` ≤ 16 bytes,
`Terminator` ≤ 32 bytes, `Rvalue` ≤ 24 bytes, `Proj` ≤ 8 bytes,
`Operand` ≤ 8 bytes. Lists (call arguments, aggregate fields, switch targets)
are ranges into the shared vectors, never `Vec` fields inside nodes. A body is
built by one `BodyBuilder` with arena-backed vectors; transforms (elaboration,
release passes) rebuild the arrays in one forward pass instead of inserting in
place.

### 4.2 Places, operands and constants

```rust
pub struct PlaceData { pub base: LocalId, pub proj: Range<u32> }   // into MirBody::projs

pub enum Proj {
    Field(FieldIdx),                 // struct, tuple or closure-environment field
    Variant(CaseIdx),                // downcast to an enum case; then Field selects a payload
    ErrMember(MemberIdx),            // downcast of an ErrSet value to one member type
    Index(LocalId),                  // array or slice element; the bounds Check precedes it
    ConstIndex(u32),                 // fixed-array element with a constant index (statically in bounds)
    Range { lo: LocalId, hi: LocalId }, // element range of an array or slice (borrowing a sub-slice)
    Deref,                           // through a view: `view T`, `change T`, `[]T`, `change []T`, `str`, `any I`
    DerefRaw,                        // through `*T`; legal only inside an `unsafe` scope
}

pub enum Operand { Copy(PlaceId), Move(PlaceId), Const(ConstId) }

pub enum ConstValue {
    Int { bits: u128, ty: ScalarTy }, Float { bits: u64, ty: ScalarTy }, Bool(bool), Rune(u32),
    Str(StaticId),                   // static storage; type `str` with dependency set from()
    Bytes(StaticId),                 // embed(...) and byte-array literals
    Unit,
    FnRef(InstanceRef),              // a function item as a value
    Static(StaticId),                // address of a `const` item's storage
    Zeroed(TypeId),                  // `[4096]u8{}`
    TypeParamConst(ParamIdx),        // `const N: int` inside a generic body; folded at S8
}
```

A place is **field-sensitive**: `a.x` and `a.y` are distinct places, which is
what the borrow checker needs for H8a ([../04-memory.md](../04-memory.md) §4.11).
Places are interned per body, so two uses of `a.x` share one `PlaceId`, and
analyses can index bitsets by place.

### 4.3 Statements

```rust
pub enum Stmt {
    Assign { dest: PlaceId, rv: RvalueId },
    StorageLive(LocalId),
    StorageDead(LocalId),
    Drop { place: PlaceId, cause: DropCause },     // Built: drop if initialized. Elaborated: unconditional.
    DropIf { flag: LocalId, place: PlaceId, cause: DropCause }, // Elaborated only
    Check { cond: Operand, kind: PanicKind },      // abort with `kind` unless cond is true
    CancelMask,                                     // enter a cleanup run (cancellation masked)
    CancelUnmask,                                   // leave it
    TraceRecord,                                    // debug/test: push this site's return address (05 §5.10)
    Discard(Operand),                               // `_ = e`; evaluates and drops through Drop afterwards
}

pub enum DropCause {
    ScopeEnd, Return, Break, Continue,             // normal exits
    Overwrite,                                      // assignment over an initialized place
    Discard,                                        // `_ = e` and implicit discards
    Failure,                                        // propagated failure, including cancellation
}

pub enum PanicKind { Bounds, Overflow, DivZero, Shift, Conversion, Unwrap, Assert, Unreachable, Explicit }
```

`Check` needs no CFG edge: a failed check aborts the process and runs nothing
(05 §5.2). Making checks explicit statements lets the catalog state "may
panic" honestly and lets release passes delete checks that the optimizer
proves dead. Overflow-trapping arithmetic carries its check inside the
operation instead (`IntAdd` traps), because the backend fuses the add with
the overflow test.

### 4.4 Rvalues

```rust
pub enum Rvalue {
    Use(Operand),
    Bin { op: BinOp, a: Operand, b: Operand },     // BinOp: see catalog family rows
    Un  { op: UnOp, a: Operand },
    Cast { op: CastOp, a: Operand, to: TypeId },
    Aggregate { kind: AggKind, fields: Range<u32> }, // Struct(TypeId) | Enum(TypeId, CaseIdx) | Tuple | Array(TypeId)
    Borrow { kind: LoanKind, place: PlaceId },     // `view T` (Shared) or `change T` (Exclusive)
    Slice { kind: LoanKind, place: PlaceId },      // place ends in Proj::Range; yields []T, change []T or str
    Len(PlaceId),                                  // length of an array, slice or str
    Discriminant(PlaceId),
    ErrTag(PlaceId),                               // member tag of an ErrSet value
    ErrInject { set: ErrSetId, member: MemberIdx, a: Operand },  // member value -> set value
    ErrWiden { to: ErrSetId, a: Operand },          // subset -> superset; tags unchanged (§7.7)
    Closure { item: ItemId, captures: Range<u32> }, // captures: CaptureOperand list (mode + place)
    MakeDyn { iface: TypeId, mode: LoanKind, a: Operand }, // view any I / change any I from a view
    RawAddr { place: PlaceId },                    // *T; no loan
    PtrOffset { p: Operand, n: Operand },          // unsafe only
    Spawn(SpawnId),                                // child task of a lexical scope (§7.9)
    SpawnOwned { scope: Operand, f: Operand },     // `s.Spawn(f)` through a scope handle
    Intrinsic { id: IntrinsicId, op: u8, args: Range<u32> }, // op = the family's compile-time selector
}

pub enum LoanKind { Shared, Exclusive }
pub struct CaptureOperand { pub mode: CaptureMode, pub place: PlaceId }
pub enum CaptureMode { Copy, Borrow, BorrowChange, Move }
```

### 4.5 Terminators

```rust
pub enum Terminator {
    Goto(BlockId),
    Branch { cond: Operand, then_: BlockId, else_: BlockId },
    Switch { on: Operand, targets: Range<u32>, otherwise: BlockId }, // targets: (u128 value, BlockId)
    Call(CallId),                                  // details in MirBody::calls (below)
    Return,                                        // success; _0 holds the value
    Fail,                                          // failure; _err holds the value (ErrSet of the signature)
    Unreachable,
}

pub struct CallData {                              // stored in MirBody::calls
    pub callee: Callee,
    pub args: Range<u32>,                          // ArgOperand list
    pub dest: PlaceId,                             // success value
    pub normal: BlockId,
    pub fail: Option<FailEdge>,                    // None iff the callee's set is Never
    pub capture: Capture,                          // None | Errno | LastError
    pub marker: TryMarker,                         // Present | Missing (diagnostic input only)
}
pub enum Callee {
    Direct(InstanceRef),                           // resolved item plus type arguments (generic-relative)
    Indirect(Operand),                             // a function value; rule F applies (04 §4.3)
    Dyn { recv: Operand, slot: u32 },              // a method of `any I`
    Extern(ItemId),                                // an `extern` declaration; C ABI
}
pub struct ArgOperand { pub mode: Mode, pub op: Operand } // Look: Copy or a shared-borrow temp; Change: exclusive borrow; Take: Move
pub struct FailEdge { pub target: BlockId, pub err: LocalId } // err: a local of the callee's ErrSet type
pub enum TryMarker { Present, Missing }
```

**Cancellation points are not a terminator.** Tasks are stackful and
cancellation arrives as the `Cancelled` case of a blocking operation's error
type (05 §5.8). A cancellation point in MIR is therefore a `Call` whose
`FailEdge` can carry a member type whose `TypeProps.cancel_case` is set (the
case marked `@cancellation`, D-59). No other construct can observe cancellation. **Rejected:** a
dedicated `CancelPoint` terminator. It would need compiler-known suspension
points, which stackful tasks do not have (07 §7.8), and it would give
cancellation a second path into the CFG.

### 4.6 Catch metadata

```rust
pub struct CatchInfo {
    pub call: CallId,                // the call whose failure edge enters the catch
    pub dispatch: BlockId,           // the block that switches on the member tag / case
    pub arms: Range<u32>,            // CatchArm list
    pub residual: Option<BlockId>,   // partial catch: the block that propagates unmatched members
}
pub struct CatchArm {
    pub pattern: ArmPattern,         // Cases(range of (MemberIdx, Option<CaseIdx>)) | MemberType(MemberIdx) | Wildcard
    pub binding: Option<LocalId>,
    pub entry: BlockId,              // first block of the arm body (after the guard)
    pub exits: Range<u32>,           // blocks where control leaves the arm
}
```

This is semantic metadata, not syntax: `analysis::errors` needs the arm
structure for ZK0417 and ZK0419 ([07-analyses](07-analyses.md) §7.4).

### 4.7 Spawn metadata

```rust
pub struct SpawnInfo {
    pub scope_state: LocalId,        // the ScopeState local of the target scope (or its captured copy in a lambda)
    pub entry: InstanceRef,          // the child's entry function or lambda item
    pub env: PlaceId,                // the environment tuple built in the parent
    pub result_ty: TypeId,           // Task[T, E]
}
```

### 4.8 The operation catalog

#### 4.8.1 Schema (`zaken_mir/catalog/catalog.toml`)

One `[[op]]` table per operation. Every column is mandatory; the generator
rejects a missing column, an unknown value or a duplicate name.

```toml
[[op]]
name      = "IntAdd"                  # unique; becomes OpCode::IntAdd
form      = "bin"                     # stmt | term | use | bin | un | cast | agg | borrow | slice | query
                                      # | err | closure | dyn | raw | task | intrinsic
classes   = ["Int"]                   # operand type classes the verifier checks
result    = "same"                    # result type rule: same | bool | usize-int | view | task | ...
reads     = ["a", "b"]                # operand roles read; "place:<role>" for a place; "deref:<role>" for the referent
writes    = ["dest"]                  # places written
loans     = []                        # [{ of = "<role>", kind = "shared|exclusive|by-type|sig", holder = "result|callee|<role>" }]
moves     = []                        # roles whose place is deinitialized and whose value is transferred
consumes  = []                        # roles whose value is destroyed (its drop obligation discharged)
absorbs   = []                        # [{ from = "<role>", into = "<role>" }] loans of `from` become held by `into`
crosses   = []                        # roles whose values cross into another task (must be Shareable)
may_fail  = "no"                      # no | callee | always
may_block = "no"                      # no | callee | yes
may_panic = "overflow"                # none | overflow | bounds | divzero | shift | conversion | explicit | callee
const_ok  = true                      # may run in compile-time evaluation
interp    = "int_add"                 # method name on the generated InterpOps trait (zaken_interp)
codegen   = "iadd.trap"               # backend hint; one method per row on the generated CodegenOps trait
reason    = ""                        # intrinsics only: the irreducible reason (10 §10.1)
```

Column meanings that analyses rely on:
- **reads/writes** are what the dynamic oracle checks against observed
  accesses ([../11-compiler.md](../11-compiler.md) §11.7).
- **loans** list the loans an operation creates and who holds them. `sig`
  means "computed from the callee signature by the BCK boundary rules"
  ([06-borrowck](06-borrowck.md)); `by-type` means "shared or exclusive by the
  operand's function type" (rule F).
- **moves** vs **consumes**: a move transfers the value (the source becomes
  uninitialized; the destination or callee owns it). A consume ends the
  value's life (`Drop`); its drop obligation is discharged.
- **absorbs** is the only way loans move between holders other than value
  flow. It expresses W2 for calls (`sig`) and the scope region for `Spawn`
  (§7.9).
- **crosses** names the operands `analysis::tasks` must find `Shareable`.

#### 4.8.2 Generation

`tools/gen_catalog` reads `catalog.toml` and writes, deterministically (rows
sorted by `name`, byte-identical output for identical input):
1. `zaken_mir/src/catalog/generated.rs`: `enum OpCode`, the `ROWS` table of
   `OpRow` (plain data: bitsets and small enums), and the exhaustive
   `rvalue_op`/`stmt_op`/`term_op` mappings from MIR nodes to `OpCode`. These
   mappings are the **only** `match` over MIR operations inside `zaken_mir`
   (INV-X-4).
2. `zaken_interp/src/ops_generated.rs`: `trait InterpOps` with one required
   method per row, named by the `interp` column. `zaken_interp` implements it;
   a missing semantics is a Rust compile error. Execution code never lives in
   `zaken_mir` (00 §2).
3. `zaken_codegen/src/ops_generated.rs`: `trait CodegenOps` with one required
   method per row, named by the `codegen` column. Cranelift and LLVM each
   implement it.

The generated files are committed. The repository check regenerates them and
fails on any difference, so `cargo check` never runs the generator. Each
generated file stays under 1,500 lines (rows are data, not code).

#### 4.8.3 Initial rows

Abbreviations: R reads, W writes, L loans (holder), M moves, C consumes,
Ab absorbs, X crosses, F may-fail, B may-block, P may-panic. Family rows (one
line below) are separate `[[op]]` entries per member; members share every
column except `name`, `interp` and `codegen`.

**Statements and terminators**

| Op | R | W | L | M / C | Ab / X | F | B | P | Interp / codegen |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `Assign` | rv inputs | dest | from rv | from rv | — | no | no | from rv | `assign` / store |
| `StorageLive`, `StorageDead` | — | local (liveness only) | — | — | — | no | no | none | `storage` / stack slot lifetime |
| `Drop` | place (whole; a use of its views iff the type has a user `Drop` that lacks Std's stated "reads no views" obligation, 04 §4.4) | place | — | C: place | — | no | callee (drop glue may block; runs masked) | callee | `drop` / call drop glue |
| `DropIf` | flag, place | place, flag | — | C: place | — | no | callee | callee | `drop_if` / branch + glue |
| `Check` | cond | — | — | — | — | no | no | by kind | `check` / branch to panic lang item |
| `CancelMask`, `CancelUnmask` | — | task mask (runtime) | — | — | — | no | no | none | `cancel_mask` / call lang `CancelMask` pair |
| `TraceRecord` | — | task trace ring | — | — | — | no | no | none | `trace` / store through the `ThreadSlot` trace-ring word (§7.8) |
| `Discard` | a | — | — | C: a (via a following `Drop`) | — | no | no | none | `discard` / nothing |
| `Goto`, `Branch`, `Switch`, `Unreachable` | cond/on | — | — | — | — | no | no | none (`Unreachable`: UB-free trap) | control flow |
| `Call` | args by mode | dest, change-args' referents | Look args passed as borrows (§7.7): shared (callee, call duration); Change args: exclusive (callee, call duration); result: `sig`; `Indirect`: `by-type` on the function value | Take args: M | Ab: `sig` (W2 into `change` args' places) | callee | callee | callee | `call` / call per ABI |
| `Return` | `_0` | — | — | M: `_0` | — | no | no | none | `ret` |
| `Fail` | `_err` | — | — | M: `_err` | — | always | no | none | `fail` / ret with failure flag |

**Uses, arithmetic, comparisons**

| Op (family) | Classes | R | P | Notes |
| --- | --- | --- | --- | --- |
| `UseCopy`, `UseMove`, `UseConst` | any (Copy for `UseCopy`) | a | none | `UseMove`: M a |
| `IntAdd`, `IntSub`, `IntMul` | Int | a, b | overflow | trap on overflow, every build |
| `IntDiv`, `IntRem` | Int | a, b | divzero, overflow | `MIN / -1` traps |
| `IntNeg` | signed Int | a | overflow | |
| `IntAddWrap` (`+%`), `IntAddSat` (`+\|`) | Int | a, b | none | |
| `IntShl`, `IntShr` | Int | a, b | shift | amount ≥ width traps; `>>` is arithmetic for signed types |
| `IntAnd`, `IntOr`, `IntXor` | Int | a, b | none | |
| `BoolNot`, `BoolAnd`, `BoolOr` | bool | a, b | none | `and`/`or` short-circuit is control flow; these rows are the non-short-circuit forms lowering uses when both sides are pure operands |
| `CmpEq`, `CmpNe`, `CmpLt`, `CmpLe`, `CmpGt`, `CmpGe` | Int, Float, bool, rune, raw pointer | a, b | none | floats: IEEE ordered comparisons |
| `FloatAdd`, `FloatSub`, `FloatMul`, `FloatDiv`, `FloatRem`, `FloatNeg` | Float | a, b | none | IEEE 754 |

**Casts**

| Op | From → to | P |
| --- | --- | --- |
| `IntConvert` | Int → Int | conversion (`i32(x)` traps if the value does not fit) |
| `IntTruncate` | Int → narrower Int | none (`x.Truncate[u8]()`) |
| `IntBits` | Int → Int of equal width | none (`x.Bits[u32]()`) |
| `IntToFloat` | Int → Float | none (rounds to nearest) |
| `FloatToInt` | Float → Int | conversion (NaN or out of range traps) |
| `FloatConvert` | f32 ↔ f64 | none |
| `RuneFromInt`, `RuneToInt` | Int ↔ rune | conversion (surrogates and > U+10FFFF trap) |
| `PtrCast`, `PtrToInt`, `IntToPtr` | `*T` ↔ `*U`, `*T` ↔ `usize` | none; `unsafe` scopes only |

**Aggregates, places, views**

| Op | R | W | L | M / C | Notes |
| --- | --- | --- | --- | --- | --- |
| `AggStruct`, `AggEnum`, `AggTuple`, `AggArray`, `AggZeroed` | fields | dest | inherits the fields' loans (holder: result) | M: moved fields | |
| `Borrow` | — | — | `kind` loan of place (holder: result) | — | `view T` / `change T`; a borrow of a place under `Deref` of a `change` view reborrows |
| `Slice` | lo, hi | — | `kind` loan of the element range (holder: result) | — | bounds `Check` precedes it |
| `Len`, `Discriminant`, `ErrTag` | place | — | — | — | queries; read the place but not its referent |
| `ErrInject` | a | — | inherits a | M: a | member value → set value |
| `ErrWiden` | a | — | inherits a | M: a | subset → superset; no re-tagging (§7.7) |
| `Closure` | captures | — | Borrow captures: shared; BorrowChange captures: exclusive (holder: result) | M: Move captures | result kind is the union of capture kinds (04 §4.5) |
| `MakeDyn` | a | — | inherits a | Copy (`view any I`) or M (`change any I`) | |
| `RawAddr` | — | — | none | — | `unsafe` scopes only; no loan, by design |
| `PtrOffset` | p, n | — | none | — | `unsafe` only; no bounds check |
| `Spawn` | env, scope state, `&_ff` (first-failure slot, §7.9) | scope state (runtime) | shared loan of scope state (holder: result `Task`) | M: env | Ab: env → scope state; X: env |
| `SpawnOwned` | f, scope | scope state (runtime) | none | M: f | X: f |

`Spawn` and `SpawnOwned` lower to calls of the lang item `Scope` protocol
(§4.8.5). They are catalog operations, not plain calls, because their
`absorbs` and `crosses` columns carry the task-region and crossing semantics
that `analysis::tasks` and the borrow checker read generically.

#### 4.8.4 Intrinsics (25 identities; budget ≤ 25, INV-X-9)

Std declares each with `@intrinsic(.Name)` ([../10-stdlib.md](../10-stdlib.md)
§10.1); resolution is by declared identity, never by spelling. A family
selector (`op: u8`) is a compile-time enum and does not count as a separate
identity. The list and its numbering I1–I25 are [12-std](12-std.md) §3.3,
which owns the public signatures and reasons; this table owns their semantics.
The budget is full (D-74).

| # | Identity | Selector members | R / W | B | P | Irreducible reason |
| --- | --- | --- | --- | --- | --- | --- |
| I1 | `ArithOverflow` | Add, Sub, Mul | args | no | none | Returns `(T, bool)`; the flag cannot be computed in Zaken without the trap the operation avoids |
| I2 | `BitOp` | PopCount, LeadingZeros, TrailingZeros, ByteSwap, BitReverse, RotateLeft, RotateRight | args | no | none | Single instructions; a Zaken loop would not be recognised reliably |
| I3 | `FloatOp` | Sqrt, Fma, Floor, Ceil, Trunc, Round, Abs, CopySign, Min, Max | args | no | none | Exact IEEE semantics and single instructions; no libm dependency in `std/core` |
| I4 | `Trap` | — | — | no | explicit | The abort primitive under `panic` |
| I5 | `AtomicLoad` | ordering in selector | deref:p | no | none | Memory model |
| I6 | `AtomicStore` | ordering | W deref:p | no | none | Memory model |
| I7 | `AtomicRmw` | Xchg, Add, Sub, And, Or, Xor, Min, Max (× ordering) | R/W deref:p | no | none | Memory model |
| I8 | `AtomicCmpXchg` | strong/weak × orderings | R/W deref:p | no | none | Memory model |
| I9 | `Fence` | ordering | — | no | none | Memory model |
| I10 | `MemCopy` | NonOverlapping, Overlapping | R deref:src, W deref:dst | no | none | Untyped bulk copy for containers; `unsafe` only |
| I11 | `Volatile` | Load, Store | R or W deref:p | no | none | Must not be elided or merged (one identity, as `SimdMemory`) |
| I12 | `RawMove` | Read, Write | Read: R deref:p, moves the value out; Write: W deref:p, no drop of the old contents | no | none | A move through a raw place is invisible to `moves` and a raw assignment drops the old value (INV-MIR-9); containers need bitwise moves in and out of uninitialized storage |
| I13 | `HeapOp` | Allocate, Release, Resize | allocation | no | none | Allocation must work in compile-time evaluation, where `extern` is refused, and the interpreter must see allocation boundaries for provenance ([08-interp-meta](08-interp-meta.md) §7.3) |
| I14 | `SimdLanewise` | arithmetic, compare, select, fma, conversions | args | no | none | Vector registers have no Zaken spelling (10 §10.5) |
| I15 | `SimdShuffle` | — | args | no | none | Same |
| I16 | `SimdMemory` | Load, Store | R/W deref:p | no | none | Same |
| I17 | `SimdReduce` | Sum, Min, Max, And, Or | args | no | none | Same |
| I18 | `TypeQuery` | SizeOf, AlignOf, NeedsDrop | — | no | none | Thin generic shells (10 §10.3 rule 2) need layout facts from `zaken_sema::layout` (D-56); folded to a constant at S8 |
| I19 | `StackStart` | — | W deref:ctx | no | none | Prepares a new task stack's initial context; needs the ABI's register conventions |
| I20 | `StackSwitch` | — | R/W deref:from, deref:to | **yes** | none | Saves and restores callee-saved registers and the stack pointer (and, on Windows, the TEB stack bounds); cannot be written in Zaken |
| I21 | `ThreadSlot` | GetWorker, SetWorker, FfiCounter, GetTraceRing, SetTraceRing | thread register | no | none | The scheduler's per-OS-thread pointer (07 §7.7), the FFI counter word CG brackets every `extern` call with, and the trace-ring word CG writes error-return traces to ([10-runtime](10-runtime.md) C2, C3, C9); no thread-local storage in the language |
| I22 | `CpuHas` | feature | — | no | none | Runtime CPU-feature query (10 §10.5) |
| I23 | `MetaQuery` | reflection, target and option queries (including the target's stack-probe interval), `embed` | — | no | none | Compile-time only: answers from the compiler's tables (08's `meta_query`) |
| I24 | `MetaEmit` | — | — | no | none | Compile-time only: materializes `quote` fragments into typed declarations (08's `meta_emit`, D-58) |
| I25 | `BuildDeclare` | — | — | no | none | Compile-time only, in `Mode::Build`: appends an action to the build graph (08's `build_declare`, D-58) |

Removed from the first draft (12-std §3.3): `MemSet` (zero-initialization is a
language operation and `Fill` is a Std loop); `StackProbeInterval` (a target
constant, read through `MetaQuery`, 09-codegen §7.8); `VolatileLoad` and
`VolatileStore`, merged into `Volatile`.

**Compile-time evaluation (`const_ok`).** I19–I21 (`StackStart`,
`StackSwitch`, `ThreadSlot`) have `const_ok = false`: the interpreter reports a
compile-time error naming the evaluation. I22 (`CpuHas`) is `const_ok = true`
but answers from the **target's baseline feature set**, never from the host
CPU, so evaluation stays hermetic and deterministic (INV-X-1; 08 §8.10).
I23–I25 are compile-time only, and code generation rejects them (an internal
error if reached). Every other row is `const_ok = true`.

Raw-pointer dereference, offset and casts are **MIR operations**
(`Proj::DerefRaw`, `PtrOffset`, `PtrCast`), not intrinsics: `*T` is a language
type ([../03-language.md](../03-language.md) §3.14).

#### 4.8.5 Lang items referenced by MIR and code generation

12-std owns the master list L1–L20 (INV-X-10, [12-std](12-std.md) §3.4). MIR
lowering and code generation reference exactly this subset of seven:

| Lang item | Kind | Used by | Why it cannot be avoided |
| --- | --- | --- | --- |
| `Drop` | interface | lowering (drop glue), elaboration | Drop glue calls `Drop.Drop(take self)` |
| `Result` | enum | lowering of `attempt` | `attempt` builds `Ok`/`Err` |
| `Scope` | type with `Enter`, `Spawn`, `SpawnOwned`, `Join`, `ClaimFailure`, `CountLateFailure` | lowering of `scope`, `spawn`, `s.Spawn`, the first-failure slot (§7.9) | The runtime is Std code (07 §7.7). `Task[T, E]` is not a lang item: it is reached through `Scope.Spawn`'s result type |
| `CancelMask` | function pair | code generation of `CancelMask`/`CancelUnmask` | Masking is runtime state (07 §7.5) |
| `Panic` | function | code generation of `Check`, `Trap` paths | Std prints the message and trace, then aborts |
| `RuntimeStart` | function | code generation of the entry point | `Main` runs as the first task (07 §7.7) |
| `Interior` | type (the `UnsafeCell` analog) | code generation (`readonly`/`noalias`), the oracle | A look view of a type containing `Interior` may be written through; see [09-codegen](09-codegen.md) §12 |

Error-return traces need no lang item: code generation stores into the trace
ring through the `ThreadSlot` trace-ring word (§7.8).

In freestanding mode (`--runtime none`) `Scope` and `CancelMask` are absent:
S4 rejects `scope`/`spawn`, and code generation lowers
`CancelMask`/`CancelUnmask` to nothing. `RuntimeStart` comes from
`std/core/freestanding` (12-std L20).

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-MIR-1 | Every block has exactly one terminator; every target is a valid `BlockId`; every block is reachable from the entry or is deleted by lowering's final compaction. | `verify`; corpus run with `--verify-mir` |
| INV-MIR-2 | Every place is well typed: `Field` on struct/tuple/closure environment, `Variant` then `Field` on enums, `ErrMember` only on `ErrSet` values, `Deref` only on view types, `DerefRaw` only on `*T` and only inside an `Unsafe` scope, `Index`/`Range` only on arrays and slices with `int` locals. | `verify` |
| INV-MIR-3 | Every operation's operands belong to the classes its catalog row lists, and its result type equals the destination place's type exactly (interned `TypeId` equality): MIR contains no implicit conversion. | `verify` against `OpRow.classes` and `result` |
| INV-MIR-4 | **Initialization is not a structural rule.** A well-formed body may use an uninitialized place; the moves analysis decides whether that is a diagnostic or an internal error. The verifier never checks initialization. | Review checklist; the verifier's code is audited for it |
| INV-MIR-5 | MIR contains no names, paths, source text or positions. Spans live in `MirSpans`, relative to the function start, and are excluded from the body hash (INV-X-6). | `verify`; E1 benchmark invariant (whitespace edit leaves every MIR hash unchanged) |
| INV-MIR-6 | Every `Call` whose callee's error set is not `Never` has a `FailEdge`, and every `Call` with a `Never` callee has none. The `FailEdge.err` local's type is the callee's `ErrSet` instantiated with the call's type arguments. | `verify` against the callee signature |
| INV-MIR-7 | **Cleanup runs have no failure edges.** A block of kind `Cleanup` contains no `Call` with a `FailEdge`, no `Fail` and no `Return`; every path from a run's entry reaches the run's single exit. Defer bodies are `fails Never` and drops cannot fail. | `verify` |
| INV-MIR-8 | Phase rules. `Built`: no `DropIf`, no `DropFlag` locals, `Drop` means drop-if-initialized. `Elaborated`: every `Drop` is on a place the moves analysis proved definitely initialized; maybe-initialized places use `DropIf`. `Optimized` exists only in release instances. | `verify` per phase; the oracle compares `Built` (dynamic flags) with `Elaborated` |
| INV-MIR-9 | In `Built` MIR, an assignment to a place of a type that may need drop and that is not freshly `StorageLive` is immediately preceded by `Drop { cause: Overwrite }` on that place. | `verify` (a local pattern check) |
| INV-MIR-10 | **Task scope ordering.** On every edge that leaves a `Task` scope, the scope state is joined (normal exit: `Call` of `Scope.Join`) or dropped (failure exit: `Drop` of the state, which cancels and joins) **before** any local declared inside that scope is dropped. | `verify` walks each exit chain; the drop lattice axis "exit × scope" (§10) |
| INV-MIR-11 | A `Call` with `capture ≠ None` writes the captured value as part of the terminator; no statement, call or switch point lies between the foreign call and the capture (04 §4.10, 07 §7.7). | `verify` (structural: the capture is a field of `CallData`); code generation test that the read is emitted in the same machine basic block |
| INV-MIR-12 | Lowering is deterministic. Locals, blocks and places are numbered in HIR traversal order; no hash-map iteration affects numbering; identical HIR and identical signature reads give a byte-identical canonical encoding. | INV-X-1 double-run test on the benchmark suite; randomized-thread-count test |
| INV-MIR-13 | Every MIR node maps to exactly one catalog row, and every row has an `InterpOps` method and a `CodegenOps` method. | `gen_catalog` (fails on a gap); Rust exhaustiveness in the generated mappings; the repository check |
| INV-MIR-14 | No analysis matches on `Rvalue`, `Stmt`, `Terminator`, `BinOp`, `CastOp` or `IntrinsicId` outside the generated mappings, the interpreter and code generation. | The source lint of INV-X-4 |
| INV-MIR-15 | Every CFG produced by lowering is reducible. Analyses may rely on it for iteration bounds, never for correctness. | `verify` (dominator-based back-edge test) |
| INV-MIR-16 | Generic MIR is lowered and analysed once. Instantiation (S8) changes a body only by: substituting types, folding `TypeQuery` and `TypeParamConst`, turning drops of types that do not need drop into nothing, and deleting `CancelMask`/`CancelUnmask` pairs that enclose no remaining drop or call. | S8 instance verifier mode; differential test (interpreter on generic MIR vs native instance) |
| INV-MIR-17 | Each `Check` with `kind = Bounds` dominates the `Index`/`Range` projection it guards, in the same block. | `verify` |
| INV-MIR-18 | The layout budgets of §4.1 hold. | `static_assertions` in `ir` |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-MIR-1 | Every HIR node kind has exactly one lowering function, and lowering is total: any HIR accepted by S4 lowers to a verifier-clean body. | Corpus plus fuzzed HIR (from the S4 fuzzer); 0 verifier failures |
| REQ-MIR-2 | Lowering throughput ≥ 500K source lines/s per core. **E**: T1 allows 50K lines/s/core for the whole front end; lowering is given 10% of that time. | Benchmark suite, `--timings` stage S5 |
| REQ-MIR-3 | MIR size ≤ 160 bytes per source line on the generated benchmark shapes. **U**. | Self-timing counters report bytes per body |
| REQ-MIR-4 | No per-node heap allocation: ≤ 12 allocations per body lowered, amortized over the benchmark suite (vector growth in the builder's arena only). | Allocation counter per stage (00 §7), gated at +10% |
| REQ-MIR-5 | The 10,000-statement pathology function lowers in time linear in its size: ≤ 20 ms on one core. **E** from REQ-MIR-2. | Pathology fixture (12 §12.6) |
| REQ-MIR-6 | A whitespace, comment or line-insertion edit (E1) changes no MIR hash. | E1 work-count invariant: 0 bodies re-lowered past early cutoff |
| REQ-MIR-7 | Each `defer` body is emitted at most once per exit class (normal fall-through, return, failure, each loop target) it can be reached from. | Corpus code-size test on a function with 8 defers and 6 exit classes: ≤ 48 copies, and exactly the reachable ones |
| REQ-MIR-8 | Pattern compilation produces a decision tree of size ≤ 4 × (arms × columns); beyond that it falls back to sequential arm testing. | Pathology fixture with a 64-arm, 6-column match |
| REQ-MIR-9 | The verifier is ≤ 10% of `zaken_mir`'s lines (11 §11.8) and adds ≤ 15% to S5 time when enabled. It is compiled only under `debug_assertions` and in the test runner. | Repository check (line count); benchmark with `--verify-mir` |
| REQ-MIR-10 | ≤ 25 intrinsic identities and exactly the seven lang items of §4.8.5 (`Drop`, `Result`, `Scope`, `CancelMask`, `Panic`, `RuntimeStart`, `Interior`) are referenced from `zaken_mir` and `zaken_codegen`. | Repository check over the generated tables and `LangItems` uses |
| REQ-MIR-11 | Catalog generation is deterministic and takes ≤ 1 s; no generated file exceeds 1,500 lines. | Repository check |

## 7. Algorithms

### 7.1 The builder and destination-passing lowering

Lowering walks HIR once, in source order, with a `BodyBuilder` that holds the
current block, a **scope stack** and the per-scope list of drop-needing locals
and pending defers. Expressions lower in two modes:
- `lower_into(expr, dest: PlaceId)` writes the value into a given place, which
  avoids a temporary for `let x = Make()`, aggregate fields and returns;
- `lower_operand(expr) -> Operand` returns a constant, a `Copy` of a place, or a
  `Move` of a fresh temporary.

Each HIR node kind has one function, dispatched by one exhaustive `match`
(INV-X-4 permits matching on HIR in its consumer; no catch-all arm). Place
expressions (`a.b[i]`, `*v`) lower through `lower_place`, which returns a
`PlaceId` without copying, emitting the bounds `Check` for each `Index` and
`Range` projection first.

Complexity: O(HIR nodes + emitted nodes). The only super-linear step is
pattern compilation, capped by REQ-MIR-8.

### 7.2 Lowering rules per HIR construct

The HIR node kinds are owned by [04-types-hir](04-types-hir.md); this table is
the contract per construct.

| HIR construct | MIR |
| --- | --- |
| Literal | `UseConst`; string literals are `ConstValue::Str` in static storage |
| Local read | `Copy` if the type is Copy, else a use of the place (a `Move` only where HIR marks a move: `take x`, `return x`, a temporary) |
| `let x = e` / `var x = e` | `StorageLive(x)`; `lower_into(e, x)`; `x` is registered in the current scope's drop list if its type may need drop |
| Assignment `p = e` | `lower_operand(e)`; `Drop { p, Overwrite }` if p's type may need drop (INV-MIR-9); `Assign` |
| Compound assignment `p += e` | `Assign(p, Bin(op, Copy p, e))` (scalars only; user types resolved by S4 to calls) |
| Field, index, slice | `lower_place` (§7.1); `Slice`/`Borrow` with the loan kind HIR records (`change` prefix → Exclusive) |
| `take x` | `Move(x)`; on a Copy type, `Copy(x)` (04 §4.2) |
| `change p` argument or `let v = change p[...]` | `Borrow`/`Slice` Exclusive |
| Look argument | §7.7: a `Borrow` Shared of the argument place if the parameter is a dependency source of the result; else `Copy` if the type is Copy; else a `Borrow` Shared. Never decided by size (by-value vs by-pointer is the ABI's choice, 09 §7.3) |
| Direct, method, interface (static) call | `Call { Direct(instance) }`; arguments as `ArgOperand` with the declared mode; failure edge per §7.6 |
| Call through a function value | `Call { Indirect }` |
| `any I` method call | `Call { Dyn { slot } }` |
| `extern` call | `Call { Extern }`, `capture` from the declaration (§7.11) |
| Struct, enum, tuple, array literal | `Agg*` into the destination |
| Lambda | Environment fields by capture mode (`CaptureOperand`), `Closure { item }`; the lambda body is its own `MirBody` with the environment as parameter 0 |
| `if` / value `if` | `Branch`; both arms `lower_into` the same destination |
| `and` / `or` | Short-circuit `Branch` |
| `match` / `is` | Pattern compilation (§7.4) to `Switch` on `Discriminant`/scalars, guards as `Branch`; bindings by the scrutinee's mode: look → `Borrow` Shared, `match change` → Exclusive, `match take` → `Move` of payload places |
| Loops (HIR desugars `for` into `loop` + `Next` calls) | Header block, `Loop` scope, `break`/`continue` through the drop tree (§7.5) |
| `break` / `continue` / `return e` | `lower_into(e, _0)` for return; then an exit through the drop tree with cause `Break`/`Continue`/`Return` |
| `defer e` | Registers `e` as a pending defer of the current scope; emitted in the drop trees (§7.5) |
| `try call` | §7.6 |
| `call catch { … }`, `catch e =>` | §7.6 |
| `attempt call` | §7.6 |
| `fail e` | `ErrInject` into `_err` (or `ErrWiden` if `e` is already a set), `TraceRecord`, exit with cause `Failure` |
| `panic(msg)`, `assert`, `a!` on `none` | `Check { cond, kind }` or a call to Std's `panic` (an ordinary function whose body ends in `Trap`) |
| `_ = e` | `Discard`, then `Drop { cause: Discard }` of the temporary |
| Implicit discard (HIR-marked) | As `_ = e`, with a `DiscardTemp` local (input to ZK0421) |
| `unsafe "reason" { … }` | An `Unsafe` scope; the reason is not in MIR (it is in the tooling side table) |
| `scope { … }`, `scope s { … }` | §7.9 |
| `spawn Call(args)`, `spawn () => { … }` | §7.9 |
| `s.Spawn(f)` (resolved by S4 to the lang item method) | `SpawnOwned` |
| Integer arithmetic | The trapping row; `+%`/`+|` the wrap/saturate rows |
| Conversions `i32(x)`, `x.Truncate[u8]()`, `x.Bits[u32]()` | Cast rows; S4 resolves each conversion spelling to a cast HIR node by declared identity, never by method name |

### 7.3 Error-set values

An `ErrSet` type is a flattened, deduplicated set of owned member types
(05 R1). Its value is `{ tag: u32, payload: union of members }`. The tag of a
member is its **error tag**: the low 32 bits of the member type's stable
identity hash (the `api`-level type identity, so it is stable across builds).
S8 checks that the members of every instantiated set have distinct tags and
reports an internal error naming the collision otherwise (probability below
10⁻⁶ for a set of 100 members; a collision is fixed by a salt in the type's
identity, which is a design amendment).

Consequences:
- `ErrWiden` from a subset to a superset copies the payload and keeps the tag:
  no remapping table, and `try` costs a copy only when the payload sizes differ.
- `ErrMember(i)` and the `Switch` on `ErrTag` use the member's tag as the
  switch value.
- A type parameter `E` in a generic body is one member with a symbolic tag;
  S8 substitutes and flattens (`E = A | B` inside `fails E | C` becomes
  `A | B | C`); `E = Never` removes the member, and a set that becomes empty
  removes the failure edge (05 §5.5).

**Rejected:** per-set dense tags (0..n). They make `ErrWiden` a table lookup
per propagation and give every set its own numbering, which defeats the
zero-cost `try` path.

### 7.4 Pattern compilation

Maranget-style decision trees, column selection by "first column with a
constructor test in every row", with maximal sharing of identical subtrees.
Bindings are created once per leaf. Guards are `Branch` nodes that fall back
to the next candidate row. Above the REQ-MIR-8 size bound the compiler falls
back to sequential testing of arms (linear, larger code, never exponential).
**Rejected:** backtracking automata (smaller code, but they re-test
discriminants, which complicates the moves analysis of `match take`).

### 7.5 Drop trees, defers and cleanup runs

Each **exit class** (normal fall-through of a scope, `return`, failure, and
each loop target for `break`/`continue`) has one drop tree. A tree node is
(scope, index into the scope's ordered list of drops and defers); children
share their suffix toward the root, so two exits that leave the same scopes
share the same cleanup blocks (the rustc drop-tree technique). For each node
lowering emits:
- `Drop { place, cause }` for a local;
- the lowered body of a `defer` expression (lowered once per tree that
  reaches it, REQ-MIR-7);
- `StorageDead`.

Order is one reverse order of declaration across drops and defers
(04 §4.2). Each maximal chain of cleanup blocks forms a **cleanup run**
(`BlockKind::Cleanup { run }`). Lowering brackets every run that contains a
`Drop` of a type that may need drop or a `defer` with `CancelMask` at its
entry edges and `CancelUnmask` at its exit (07 §7.5: cleanup runs with
cancellation masked). In a generic body, whether `T` needs drop is unknown,
so the bracket stays; S8 deletes pairs left empty (INV-MIR-16).

The `take self` rule (04 §4.4: "Drop does not run again") is not a lowering
rule. Lowering emits `Drop` of `self` like any parameter; the moves analysis
and elaboration turn it into field-wise drops for a `destructured` self
([07-analyses](07-analyses.md) §7.1.4).

### 7.6 `try`, `catch`, `attempt`

For a call `c` with a non-`Never` callee set `S` in a function declared
`fails D`:
- **`try c`** (and `Unmarked`, with `TryMarker::Missing`): the failure edge goes
  to a block that does `_err = ErrWiden(D, Move e)` (or `ErrInject` when `S` is
  a single member and `D` is a set), `TraceRecord` (if traces are on), then
  exits with cause `Failure`. The set check `S ⊆ D` is `analysis::errors`'
  job (ZK0418); lowering does not reject.
- **`c catch { arms }`**: the failure edge goes to the dispatch block, which
  switches on `ErrTag(e)` and then, for case arms, on `Discriminant` of the
  member payload. Each arm binds by `Move` from `ErrMember` (owned errors,
  05 §5.12). Arms that produce a value `lower_into` the catch expression's
  destination. A `CatchInfo` records the structure (§4.6). In a **partial
  catch** the residual members flow to a `residual` block that propagates them
  as `try` does (S4 has typed the residual set and required the outer `try`).
- **`attempt c`**: the normal edge writes `AggEnum(Result, Ok, value)`, the
  failure edge `AggEnum(Result, Err, Move e)`, into the same destination.

`fail e` and every propagating `try` emit `TraceRecord` when
`LowerOptions.traces` is set (debug and test builds by default, a package
option in release; 05 §5.10).

### 7.7 Calls and argument modes

Argument modes come only from the callee's signature, never from the callee's
body (04 §4.2). `ArgOperand.mode` is the declared mode; the operand is:
- **Look**, decided from the signature and the argument's type only, never
  from its size (layout is not known at S5, and generic MIR is lowered once,
  INV-MIR-16):
  1. if the parameter is a **dependency source** of the result (04 §4.3,
     including a scalar receiver of a method that returns a view of it, H20):
     `Copy` of a temporary holding a `Borrow` Shared **of the argument place
     itself**, so the result's `sig` loan names the real place, not a dead
     temporary;
  2. else, if the type is Copy (in a generic body: bounded `Copy`): `Copy` of
     the place;
  3. else: `Copy` of a temporary holding a `Borrow` Shared of the place.

  The loan is held by the callee for the call's duration (catalog `Call` row).
  Whether the value then travels in registers or by pointer is decided by the
  ABI from the same signature facts (09 §7.3).
- **Change**: a temporary holding a `Borrow`/`Slice` Exclusive; W2 absorption
  after the call is the `sig` entry of the `absorbs` column.
- **Take**: `Move` (or `Copy` for Copy types).

### 7.8 Error-return traces

`TraceRecord` statements are emitted only when `LowerOptions.traces` is true.
Code generation lowers each to a store of the site's return address into the
trace ring, whose address it reads through the `ThreadSlot` trace-ring word
(I21; [12-std](12-std.md) §3.3, [10-runtime](10-runtime.md) C9); the ring of
32 entries lives in the task's state (05 §5.10). No lang item is called. In release builds without traces, no statement exists, so the
failure path costs nothing extra.

### 7.9 `scope` and `spawn`

```
scope { body }           lowers to

  StorageLive(_s: ScopeState)
  _s = Call Scope.Enter()                    // lang item; cannot fail
  StorageLive(_ff: ?Es); _ff = none          // first-failure slot; Es = body set | children's sets
  [Task scope { state: _s }]
    body…                                    // spawns: _t = Spawn(id, &_ff) with env built in the parent
    // normal end of the body, value v computed into a temporary:
    Call Scope.Join(take _s)                 // masked; waits for every child
    if _ff is .Some(e) { fail e }            // a child failed first
    drops of locals declared inside the scope (inner to outer)
  [/Task scope]
  // a failure edge e leaving the Task scope (including a Cancelled caused by a child's failure):
  if Scope.ClaimFailure(_s) { _ff = widen(e) } else { drop e; Scope.CountLateFailure(_s) }
  Drop(_s, cause)                            // Scope's Drop cancels and joins; cannot fail
  then the drops of locals declared inside the scope, then: fail take _ff!
  // return and break edges leaving the Task scope:
  Drop(_s, cause), then the drops of locals declared inside the scope, then the outer drop tree
```

**The first-failure slot `_ff`.** A child that fails claims the scope through
`Scope.ClaimFailure` and writes its error into the parent's `_ff` through a
pointer in its task record; it then cancels the siblings and the body. The
body's resulting `Cancelled` takes the failure edge, loses the claim and is
dropped, so the scope fails with the child's error, not with the body's
`Cancelled` (07 §7.4). A body failure that wins the claim is reported itself.
The runtime side, the spawn thunk and the ordering argument are in
[10-runtime](10-runtime.md) §7.12.

**Lowering rule SCOPE-ORDER (INV-MIR-10).** On every exit from a task scope,
the join (normal) or the cancelling drop (every other exit) of `_s` comes
**before** the drops of every local declared inside the scope expression,
including locals of nested blocks. This is the one deliberate exception to
reverse declaration order, required by 07 §7.2 ("the join happens before the
block's own drops on every exit"). Drop-tree construction implements it by
emitting the `_s` node at the leaf end of every chain whose exit crosses the
task scope, instead of at its declaration position.

**Spawn.** `spawn F(args)` evaluates `args` in the parent by their declared
modes into an environment tuple (look → `Borrow` Shared, change → `Borrow`
Exclusive, take → `Move`); `spawn () => { … }` builds the lambda's
environment. Then `_t = Spawn(id)`. Its catalog row:
- **moves** the environment into the child;
- **absorbs** the environment's loans into `_s`, so they stay live until `_s`
  is joined or dropped. The borrow checker therefore sees "a `change` borrow
  given to one child excludes every other access until the scope ends"
  (07 §7.2) from ordinary liveness, with no task-specific rule;
- creates a **shared loan of `_s`** held by `_t`, so `Task[T, E]` is a view of
  its scope (07 §7.2) and cannot outlive it, again by ordinary liveness;
- lists the environment in **crosses**, so `analysis::tasks` checks it is
  `Shareable`.

`Spawn` takes `_s` by shared access because the scope state is runtime-managed
interior state (it contains `Interior`); several live `Task` views of one scope
therefore never conflict with each other.

A `spawn` inside a lambda refers to the scope enclosing the lambda; the lambda
captures `_s` by `Borrow` Shared, and `SpawnInfo.scope_state` names the
captured copy.

**The scope's error set** is the union of the body's set and the spawned
children's sets, computed by S4 from the spawn sites (07 §7.4); `Scope.Join`'s
failure edge carries it.

### 7.10 Lambdas and function values

A lambda lowers to its own `MirBody` (owner: the lambda item) whose parameter 0
is the environment. Its mode follows how often the body can run: look for
`(A) => R` and for `take (A) => R` (an owned function value can be called many
times; its environment is dropped with the value), change for
`change (A) => R`, and **take** for a spawn entry, which runs exactly once and
owns its environment. The enclosing body creates the value with
`Closure`. Lambda bodies are separate S5/S6 units with their own keys, which
keeps the per-function parallelism of 00 §3.

### 7.11 Foreign calls and error capture

`extern` declarations with `captures errno` or `captures LastError` produce
`CallData.capture`. Code generation reads the platform value (`errno` via the
C library's thread-local accessor; `GetLastError()` on Windows) immediately
after the foreign call returns, inside the same machine basic block, and
stores it into the function's `Capture(kind)` local for that kind; a function
has at most one slot per kind, so a Windows function may capture both the CRT
`errno` and `LastError`. The HIR name `errno` (or `LastError`) reads its slot. No task switch can occur in between, because no Zaken call
or blocking point lies between the two (INV-MIR-11).

### 7.12 The structural verifier

`ir::verify` is an independent, single-pass checker (11 §11.8: independent
algorithms only). It checks INV-MIR-1, 2, 3, 5 (no stray span data in the
body encoding), 6, 7, 8, 9, 10, 11, 15 and 17, using the catalog's `classes`
and `result` columns and the signature reader. Dominators for INV-MIR-15 and
INV-MIR-17 use the Cooper–Harvey–Kennedy iterative algorithm, O(B·d) on
reducible graphs. It never checks initialization (INV-MIR-4), loans or
obligations; those are analysis facts. Budget: ≤ 1,500 lines (REQ-MIR-9).

### 7.13 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| SSA MIR | Borrows, moves and drops are about places; SSA would need memory SSA to express them and the backends build SSA anyway |
| Separate elaborated IR | Violates the two-IR budget (00 §4); a phase flag on one structure is enough |
| Unwind edges | Panics abort; failure is an ordinary edge |
| Defers lowered as closures called at exit | Allocates or needs an environment per defer, and hides the defer's reads from the borrow checker |
| A `CancelPoint` terminator | §4.5 |
| Implicit drops (inserted by code generation) | Drops would be invisible to the borrow checker and the oracle |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-MIR-1 | wrong code | A drop tree runs drops or defers in the wrong order, or misses an exit class | Oracle (pre-elaboration order vs observed destructor trace); drop lattice axis exit × holder | Fix in `lower::drop_tree`; regression in the drop lattice |
| FAIL-MIR-2 | wrong code | SCOPE-ORDER violated: a local inside a scope is dropped before the join while a child still runs | INV-MIR-10 verifier; scope lattice cell "local declared inside the scope, failure exit" | Fix; the verifier rule stays |
| FAIL-MIR-3 | wrong code | `errno` captured after an intervening call or switch | INV-MIR-11; FFI corpus test that calls a function clobbering `errno` in drop glue | Fix in code generation's capture emission |
| FAIL-MIR-4 | wrong code | A catalog row understates reads, writes or loans, so an analysis accepts an unsound program | Oracle compares observed accesses with the row (11 §11.7) | Row fix is a design amendment with 3 reviewers |
| FAIL-MIR-5 | wrong code | Error-tag collision inside one set | S8 check (§7.3) | Internal error naming both types; salt amendment |
| FAIL-MIR-6 | internal error | Lowering meets an HIR shape S4 should have rejected (non-exhaustive match, `spawn` outside a scope) | `Unreachable` lowering plus verifier; fuzzed HIR | Regression test in the same change (INV-X-7); fix the S4 rule |
| FAIL-MIR-7 | false rejection | Conservative `Drop { Overwrite }` makes a later analysis see a use that never happens | Elaboration removes dead drops; analyses read MoveFacts' init state, never the statement alone | Corpus case; the moves analysis is the fix point |
| FAIL-MIR-8 | performance cliff | Drop trees duplicate defers per exit class beyond REQ-MIR-7 | Code-size counter per body | Shared-suffix fix in `drop_tree` |
| FAIL-MIR-9 | performance cliff | Exponential pattern trees | REQ-MIR-8 fixture | Sequential fallback (already designed) |
| FAIL-MIR-10 | performance cliff | Per-node allocation creeps in (a `Vec` field inside a node) | Layout static asserts; allocation counters | Reject in review |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance criteria |
| --- | --- | --- | --- |
| DEL-MIR-M0-1 | M0 | Crate skeleton `zaken_mir::{ir, lower, catalog}`; `tools/gen_catalog` with the schema validator and an empty row set | Repository check runs the generator and the byte-comparison; budgets (file size, intrinsic count) are measured |
| DEL-MIR-M1-1 | M1 | `catalog.toml` schema frozen; the toy IR of the Phase-1 borrow prototype consumes rows generated from it | The prototype's checker and oracle read loans, moves and absorbs from generated rows; no hand-written op list in the prototype |
| DEL-MIR-M1-2 | M1 | Lowering rules of §7.2, §7.5, §7.6 and §7.9 written as the per-construct table of Zaken-0 (04 §4.13) | Each rule has a Zaken-0 row reference; reviewers find no MIR construct without one |
| DEL-MIR-M2-1 | M2 | `ir` data structures, builder, span side table, canonical encoding and hash | INV-MIR-5, 12, 18 tested; E1 invariant passes on the benchmark suite |
| DEL-MIR-M2-2 | M2 | `lower` for every HIR construct of §7.2 except `scope`/`spawn` | REQ-MIR-1 on the M2 corpus; REQ-MIR-2 measured (warning until 2b) |
| DEL-MIR-M2-3 | M2 | Catalog rows of §4.8.3, intrinsics 1–18 and 23 executable by the interpreter | INV-MIR-13; interpreter runs the M2 corpus |
| DEL-MIR-M2-4 | M2 | `ir::verify` | All verifier invariants checked; ≤ 1,500 lines |
| DEL-MIR-M3-1 | M3 | `scope`/`spawn`/`SpawnOwned` lowering with SCOPE-ORDER | INV-MIR-10 verified; scope lattice axis passes under the oracle |
| DEL-MIR-M3-2 | M3 | Catch metadata, trace records, capture slots | ZK0417/ZK0419 corpus passes through `analysis::errors`; FFI capture test |
| DEL-MIR-M3-3 | M3 | Performance: REQ-MIR-2, 4, 5, 7, 8 | Gated at the 2b exit with T1–T3 |
| DEL-MIR-M4-1 | M4 | Intrinsics I19–I21 (stack start/switch, thread slot with its FFI-counter and trace-ring selectors), I12–I13 (`RawMove`, `HeapOp`), and lang items `Scope`, `CancelMask`, `RuntimeStart` connected to Std | Runtime in Std runs the M4 corpus natively; REQ-MIR-10 |
| DEL-MIR-M5-1 | M5 | `MetaQuery`, `MetaEmit` and `BuildDeclare` rows (minimal `MetaQuery` reflection for basic derive arrives at M4, D-57); MIR for generated declarations (quote/splice output lowers like source) | Generated code passes the verifier; reflection corpus |
| DEL-MIR-M6-1 | M6 | `Optimized` phase invariants for the three release passes ([09-codegen](09-codegen.md) §7.6) | Verifier phase rules; differential tests interpreter vs release |
| DEL-MIR-M7-1 | M7 | Catalog and lowering cross-checked against the mechanized Zaken-0 rules | Every catalog semantic column traced to a proof rule or marked "Std obligation" |

## 10. Tests

- **Corpus families:** `corpus/mir/lower/*` (one directory per HIR construct of
  §7.2), `corpus/mir/drops/*` (order, defers, exit classes, SCOPE-ORDER),
  `corpus/mir/errors/*` (try, catch, partial catch, attempt, traces),
  `corpus/mir/ffi/*` (captures), `corpus/mir/intrinsics/*` (one per identity).
- **Lattice axes** (13-testing generates them): the memory axes of 04 §4.13
  (backing × producer × holder × route × exit); the error axes of 11 §11.7
  (set × handler × path); a drop axis added here: **exit** (fall-through,
  return, break, continue, failure, cancellation) × **holder** (local, field,
  defer, task-scope state) × **nesting** (0–3 scopes).
- **Oracle:** every accepted corpus and lattice program runs on `Built` MIR
  under the provenance oracle; reads/writes/loans observed are compared with
  the rows (FAIL-MIR-4). Elaborated MIR must produce the same destructor
  trace as `Built` MIR with dynamic flags.
- **Verifier on everything:** the test runner enables `--verify-mir` for the
  corpus, the lattice and fuzzed HIR.
- **Benchmarks:** E0/E1 (MIR hash stability), E2 (one body re-lowered), the
  pathology fixtures (10,000-statement function, 64-arm match).

## 11. Review checklist

1. Does the change name its `DEL`, `INV` and `REQ` IDs?
2. New MIR node? It has a catalog row, an `InterpOps` and a `CodegenOps`
   method, verifier coverage, and a lowering rule in §7.2. The layout budgets
   still hold.
3. Changed catalog semantic column? A design amendment exists, three
   reviewers signed, and the oracle corpus was rerun.
4. No `match` over MIR operations outside the generated mappings, the
   interpreter and code generation; no catch-all arm anywhere.
5. Does lowering read anything besides HIR, signatures, type properties, lang
   items and `LowerOptions`? If so, it is a key-completeness bug (INV-X-2).
6. Do drop trees keep one reverse order across drops and defers, and does
   SCOPE-ORDER hold on every exit?
7. Is every cleanup run free of failure edges and correctly bracketed by
   `CancelMask`/`CancelUnmask`?
8. Does any output depend on hash-map order or thread scheduling (INV-X-1)?
9. Intrinsic or lang item added? It needs a 12-std amendment with an
   irreducibility argument and keeps the counts within budget.
10. Does the verifier stay independent (it must not call lowering or analysis
    code)?

## 12. Open items

Every item is closed by 00 or by a decision in
[../17-open-questions.md](../17-open-questions.md):

1. **Closed (00 §5).** `InstanceProps` is computed by the pure function
   `zaken_sema::props::instance_props`; `zaken_mir::mono` calls it and owns
   only the per-instance cache (`PropsReader` in §3.1).
2. **Closed (D-59).** The cancellation case of an error enum is marked
   `@cancellation` (at most one per error type, payload-free), checked by S3
   and recorded as `TypeProps.cancel_case` in the `api` section; the compiler
   never finds it by name. Cancellation points (§4.5) and ZK0419 read it.
3. **Closed (D-60).** Interior mutability has one lang item, `mem.Interior[T]`
   (12-std L16); code generation never marks a pointer to it `noalias` or
   `readonly`.
4. **Closed (12-std O-1, O-2, O-5).** The intrinsic table is 12-std's I1–I25,
   the lang-item subset is seven, and failure exits of a task scope go
   through the first-failure slot `_ff` (§7.9).
