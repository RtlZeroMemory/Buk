# Zaken engineering design: MIR, the operation catalog and lowering

ID prefix: **MIR**. Status: final design for approval
([00-architecture](00-architecture.md)). Nothing here is implemented, and no
number in this document is a measurement. Budgets are labelled **D** (derived
from a measured system), **E** (estimated, extrapolated from one) or **U**
(unanchored), as in [../12-performance.md](../12-performance.md).

This document is the specification of the second and last IR between syntax
and the backend ([00-architecture](00-architecture.md) §4). It fixes:
- every Rust type an implementer of `zaken_mir::ir` declares, once (§4); a
  writer given only 00 and this document declares them without inventing a
  name (the R10-1 test, §10);
- the reader traits through which MIR stages see other stages' facts (§3.4);
- the operation catalog: its typed schema, its generator and its rows,
  including the intrinsics and the lang items MIR and code generation reference;
- the lowering rule for every HIR construct, the result-placement rules and
  the evaluation order;
- the `.zki` body encoding (`zaken_mir::zki_body`);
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

**MIR is designed for the optimizer (D-94, D-193).** MIR preserves and exposes
every fact LLVM needs: argument modes, loan kinds, dependency sources, the
`Interior` bits, which locals are ever borrowed, which edges are failure edges,
and which checks guard which projections. Code generation turns these into IR
attributes and IR shapes ([09-codegen](09-codegen.md) §7.7, §7.8). MIR does not
reimplement LLVM's scalar optimizations: release builds run exactly the four
passes of 09 §7.6, each justified by a fact LLVM cannot recover. Lowering keeps
values in **promotable** locals: a local becomes address-taken only where a rule
of §7.7 or a capture forces a `Borrow`, `Slice` or `RawAddr` of it
(INV-MIR-21).

**Non-goals:**
- SSA form. MIR is a memory-form IR over places, because borrows, moves and
  drops are facts about places. LLVM and Cranelift build SSA themselves.
- Optimization in debug builds. Debug MIR goes to the backend as elaborated.
- A third IR. `Built`, `Elaborated` and `Optimized` MIR are **phases of one
  data structure** (§4.1), with one node set. Elaboration and the release
  passes are **rebuilds**: each produces a new body in one forward pass through
  the `BodyBuilder` (§7.1). Elaboration may add blocks (the `Switch` of an open
  enum drop, §7.5.1), `DropFlag` locals and flag writes; it never edits a body
  in place.
- Flow facts. Initialization, loans, obligations and error flow are analysis
  facts (00 §5). MIR is well formed even when a place is used uninitialized;
  that is a diagnostic or an internal error, never a structural rule.
- The constructs HIR desugars: the list is owned by
  [04-types-hir](04-types-hir.md) §7.6, and MIR sees only the node list of
  04 §4.2.
- Unwinding. A panic aborts ([../05-errors.md](../05-errors.md) §5.2), so MIR has
  no unwind edges and no landing pads.

## 2. Owner

| Module | Contents | Review tier |
| --- | --- | --- |
| `zaken_mir::ir` | MIR data structures, the builder, the span side table, the canonical encoding and hash, the structural verifier (`ir::verify`, compiled under `debug_assertions` and in the test runner only) | 1 reviewer |
| `zaken_mir::read` | The reader traits of §3.4 (implemented by `zaken_driver::db`) | 1 reviewer |
| `zaken_mir::lower` | HIR→MIR lowering, pattern compilation, drop trees, scope lowering, result placement | 1 reviewer |
| `zaken_mir::zki_body` | The `.zki` `inline` and `comptime` payload encoding and decoding (§4.9) | 1 reviewer |
| `zaken_mir::catalog` | `catalog.toml`, the generated `OpRow` table and `MirOp` enum, the query API | **3 reviewers** (soundness core, 00 §10) |
| `gen_catalog` (a workspace binary, 00 §2, not a build script) | Reads `catalog.toml`, writes the generated Rust files in `zaken_mir`, `zaken_interp` and `zaken_codegen` | 3 reviewers (it produces catalog semantics) |

`zaken_mir::mono` and the release passes are owned by
[09-codegen](09-codegen.md); `zaken_mir::analysis::*` by 06 and 07.

One writer per owner module per wave (00 §10). A change to `catalog.toml` that
alters a semantic column (reads, writes, loans, moves, consumes, absorbs,
crosses, may-fail, may-block, may-panic, unsafe-only) is a design amendment to
this document first.

## 3. Interfaces

### 3.1 Inputs and outputs

```rust
// zaken_mir::lower
pub fn lower_body(
    hir: &HirBody,                 // from S4, one per body owner (04 §4.2)
    lambda: Option<LambdaId>,      // Some: lower this lambda of `hir` as its own body (§7.10)
    sigs: &dyn SigReader,          // §3.4
    props: &dyn PropsReader,       // §3.4
    types: &dyn TypeReader,        // §3.4
    lang: &LangItemTable,          // 12-std §3.1
    opts: &LowerOptions,
) -> LowerResult;

pub struct LowerOptions { pub traces: bool }   // the only option lowering reads (§7.8)

pub struct LowerResult {
    pub body: MirBody,             // phase = Built
    pub spans: MirSpans,           // side table, not hashed
    pub hash: MirHash,             // BLAKE3 of the canonical encoding (§4.10), spans excluded
}

// zaken_mir::ir::verify (debug compiler builds and the test runner only)
pub fn verify(body: &MirBody, cat: &Catalog, sigs: &dyn SigReader, types: &dyn TypeReader)
    -> Result<(), VerifyError>;
pub struct VerifyError { pub invariant: u16, pub at: Location, pub detail: String }  // invariant: the INV-MIR number

// zaken_mir::catalog
pub struct Catalog { rows: &'static [OpRow] }  // generated; indexed by MirOp::index()
impl Catalog {
    pub fn get() -> &'static Catalog;
    pub fn row(&self, op: MirOp) -> &'static OpRow;
    pub fn rvalue_op(rv: &Rvalue) -> MirOp;          // generated, exhaustive
    pub fn stmt_op(s: &Stmt, body: &MirBody) -> MirOp; // generated; an Assign maps to its rvalue's op
    pub fn term_op(t: &Terminator) -> MirOp;         // generated, exhaustive
}
```

The S5 key is the HIR hash, the hashes of the reads recorded through the three
readers (§3.4), and `LowerOptions`. `LowerOptions.traces` changes only whether
`TraceRecord` statements are emitted.

### 3.2 Facts produced and read

| Fact | Produced here? | Notes |
| --- | --- | --- |
| The MIR body: control flow, places, temporaries | **Produced** by `lower` | Registry row in 00 §5 |
| Per-operation static semantics | **Produced** by `catalog` (`OpRow`) | Read by every S6 analysis, `zaken_interp`, `zaken_codegen` |
| `.zki` `inline` and `comptime` payloads | **Produced** by `zki_body` (§4.9) | Product `ModuleBodies` (D-200) |
| Signatures, modes, error sets, dependency sources | Read through `SigReader` | Argument modes and failure edges come only from the callee's signature |
| Needs-drop, `Interior`, cancellation case | Read through `PropsReader` | Needs-drop decides whether lowering emits `Drop`; must-finish and `local` are not read by lowering |
| HIR, its `props_digest` | Read (S4) | Including the failure handling of each call (§3.3) |

### 3.3 What MIR requires from HIR (interface requirement on 04-types-hir)

The HIR names below are 04 §4.2's.
1. Every fallible call has a `FailSite` whose `handling` is a
   `FailHandling`: `Propagate`, `Caught(ExprId)`, `Attempted(ExprId)`, `Raise`,
   `Residual(..)` or `Unmarked` (no marker although the callee's set is not
   `Never`). S4 does **not** report a missing `try`; `analysis::errors` is the
   single reporter of ZK0416–ZK0419 and ZK0421 ([07-analyses](07-analyses.md)
   §7.4). Lowering produces a well-formed CFG for `Unmarked` by treating it as
   `Propagate` and tagging the call (`TryMarker::Missing`).
2. Every `Catch` node records, per arm: the matched (member type, case) pairs or
   "wildcard" or "member type", the binding local, and the guard.
3. Every expression statement whose value is not `void` and is not written
   `_ = …` is `HirStmt::ImplicitDiscard` (for ZK0421), **except** a `spawn`
   statement whose `Task` value is unused: the scope owns and joins it
   (07 §7.2).
4. `match` exhaustiveness is decided by S4. Lowering lowers an uncovered path
   to `Unreachable`, and the verifier checks that S4 marked the match
   exhaustive.
5. Every `spawn` is lexically inside a `scope` (S4 rejects others) and names
   its scope (`ScopeRef`).
6. Call arguments are in declaration order, and HIR's `Temp(NamedArgOrder)`
   locals already hold out-of-order named arguments in source order (04 §4.2),
   so lowering's left-to-right rule (§7.1) realizes D-290.

### 3.4 Reader traits

The three traits are the only way MIR-stage code (lowering, the verifier, the
analyses, `mono`) reaches facts outside the body. `zaken_driver::db`
implements them over the query engine, and **every call is a recorded read**
that enters the calling query's key (01, INV-X-2). They take `&self`; the
recording is the engine's.

```rust
// zaken_mir::read
pub trait SigReader {
    /// The callee's signature with the call's type arguments substituted (03 §4.3), flattened for MIR.
    fn call_sig(&self, callee: &InstanceRef) -> CallSig;
    /// An `extern` declaration's signature, with its capture attribute.
    fn extern_sig(&self, item: ItemId) -> CallSig;
    /// The signature of a value of function type (rule F) or of slot `slot` of `any I`.
    fn fn_type_sig(&self, fn_ty: TypeId) -> CallSig;
    fn dyn_slot_sig(&self, any_ty: TypeId, slot: u32) -> CallSig;
}

pub struct CallSig {
    pub params: Box<[ParamSig]>,       // receiver first, then the parameters, then the `in` allocator
    pub result: TypeId,
    pub fails: Option<ErrorSetId>,     // None = `Never`: the call has no failure edge
    pub capture: Option<CaptureKind>,  // `captures errno` / `captures LastError`; extern only
    pub conv: CallConv,
}
pub struct ParamSig {
    pub mode: Mode,                    // Look | Change | Take (03 §4.3)
    pub ty: TypeId,
    pub source: SourceRole,            // NotASource | Source | InheritOnly (03 §4.3)
    pub w1_source: bool,               // this parameter may flow into a `change` parameter (R11)
    pub is_alloc: bool,                // the `in` allocator (D-210)
}
pub enum CallConv { Zaken, C }

pub trait PropsReader {
    fn needs_drop(&self, ty: TypeId) -> Tri;
    fn has_interior(&self, ty: TypeId) -> Tri;        // contains `mem.Interior` (L16, D-60)
    fn is_copy(&self, ty: TypeId) -> Tri;
    fn cancel_case(&self, member: TypeId) -> Option<CaseIdx>;  // the `@cancellation` case (D-59)
    fn props_hash(&self, ty: TypeId) -> Hash128;      // for instance keys (D-205)
}
/// Tri::Param: the answer depends on a type parameter and is decided at S8.
pub enum Tri { No, Yes, Param }

pub trait TypeReader {
    fn kind(&self, ty: TypeId) -> TypeKind;                       // 04 §4.1
    fn fields(&self, ty: TypeId) -> Box<[TypeId]>;                // struct, tuple or environment, declaration order
    fn case_payload(&self, ty: TypeId, case: CaseIdx) -> Box<[TypeId]>;
    fn case_count(&self, ty: TypeId) -> u32;
    fn err_members(&self, set: ErrorSetId) -> Box<[TypeId]>;      // flattened, sorted by stable key
    fn err_tag(&self, member: TypeId) -> u32;                     // odd (D-207, §7.3)
    fn env_type(&self, owner: BodyOwner, lambda: LambdaId) -> TypeId; // a lambda's environment tuple
}

pub trait MirQuery {
    /// Checked MIR (phase Elaborated) of a body owner or one of its lambdas.
    fn checked(&self, owner: &MirOwner) -> Arc<MirBody>;
    /// A body decoded from an imported `.zki` `inline` or `comptime` section (§4.9).
    fn by_hash(&self, hash: MirHash) -> Arc<MirBody>;
}
```

`MirQuery` is read by `mono` (09), the interpreter (08) and `zki_body`.
[06-borrowck](06-borrowck.md) and [07-analyses](07-analyses.md) use
`SigReader` and `PropsReader` under these names.

## 4. Data structures

### 4.0 Type index

Every type the MIR declarations name is either declared in this section or
imported from the owner listed here.

| Type | Defined in | Shape |
| --- | --- | --- |
| `Hash128`, `Hash256` | `zaken_base::hash` (00 §2) | `[u8; 16]`, `[u8; 32]` BLAKE3 digests |
| `IdxVec<I, T>` | `zaken_base::idx` | a `Vec<T>` indexed by the `u32` newtype `I` |
| `ItemId`, `GenArgsId`, `TypeId`, `ErrorSetId` | `zaken_sema` (04 §4.1, 03 §4.3) | interned `u32` newtypes |
| `FieldIdx`, `CaseIdx` | `zaken_sema` (04 §4.2) | `u32` newtypes: a field or enum case in declaration order |
| `IntTy`, `FloatTy`, `TypeKind` | `zaken_sema` (04 §4.1) | enums |
| `BodyOwner`, `LambdaId`, `HirBody`, `FailHandling` | `zaken_sema::hir` (04 §3.1, §4.2) | as declared there |
| `Mode`, `SourceRole` | `zaken_sema::sig` (03 §4.3) | `Look \| Change \| Take`; `NotASource \| Source \| InheritOnly` |
| `LangItem`, `LangItemTable` | `zaken_sema::lang` (12-std §3.1) | the 20 lang items |
| `StableItemKey`, `StableTypeKey` | `zaken_sema::zki` (03 §4.7) | 128-bit hashes of canonical encodings |
| `Range`, `Arc`, `Box`, `Vec`, `String` | Rust `std` | — |
| `InterpError`, `CodegenError` | `zaken_interp`, `zaken_codegen` (08, 09) | the error types of the generated traits' implementers |
| `IntrinsicId` | `zaken_mir::catalog`, generated | `#[repr(u8)]` enum whose 25 members are the identities of §4.8.4, in that order (`ArithOverflow` … `BuildDeclare`) |
| Everything else in §4 | `zaken_mir::ir` or `zaken_mir::catalog`, here | below |

IDs declared by `zaken_mir::ir`, each a `u32` newtype implementing
`zaken_base::idx::Idx`:

```rust
pub struct LocalId(u32);     pub struct BlockId(u32);   pub struct PlaceId(u32);
pub struct RvalueId(u32);    pub struct ConstId(u32);   pub struct DataId(u32);
pub struct ScopeId(u32);     pub struct CallId(u32);    pub struct CatchId(u32);
pub struct SpawnId(u32);     pub struct CleanupRunId(u32);
pub struct MemberIdx(u32);   // one member type of an ErrorSet, in its sorted order
pub struct ParamIdx(u16);    // a type or const parameter of the body's generics, by position
pub struct MirHash(pub Hash128);

pub struct Location { pub block: BlockId, pub index: u32 }   // index == the block's statement count: the terminator
```

### 4.1 The body

```rust
pub enum MirOwner { Body(BodyOwner), Lambda { parent: BodyOwner, lambda: LambdaId } }

pub struct MirBody {
    pub phase: MirPhase,
    pub owner: MirOwner,
    pub generic: bool,                         // has type or const parameters
    pub props_digest: Hash256,                 // copied from HirBody (04 INV-TYP-13); part of the S6 key
    pub locals: IdxVec<LocalId, LocalDecl>,
    pub blocks: IdxVec<BlockId, Block>,
    pub stmts: Vec<Stmt>,                      // all statements; each block owns a contiguous range
    pub rvalues: IdxVec<RvalueId, Rvalue>,     // Stmt::Assign points here
    pub places: IdxVec<PlaceId, PlaceData>,    // interned per body
    pub projs: Vec<Proj>,
    pub consts: IdxVec<ConstId, ConstValue>,
    pub data: IdxVec<DataId, StaticData>,      // string, byte and blob literals (§4.2)
    pub scopes: IdxVec<ScopeId, ScopeData>,    // lexical scopes, for drop trees and task scopes
    pub calls: IdxVec<CallId, CallData>,       // call details (§4.5), kept out of Terminator for size
    pub catches: IdxVec<CatchId, CatchInfo>,   // catch-arm metadata (§4.6)
    pub spawns: IdxVec<SpawnId, SpawnInfo>,    // spawn-site metadata (§4.7)
    pub lists: MirLists,                       // every list a node refers to by Range<u32>
}

pub struct MirLists {
    pub operands: Vec<Operand>,                // aggregate fields, intrinsic arguments
    pub args: Vec<ArgOperand>,                 // call arguments
    pub captures: Vec<CaptureOperand>,         // closure captures
    pub targets: Vec<SwitchTarget>,            // Switch targets
    pub arms: Vec<CatchArm>,
    pub arm_cases: Vec<CatchCase>,
    pub block_refs: Vec<BlockId>,              // CatchArm exits
}

pub struct MirSpans {                          // side table, NOT part of the body hash
    pub stmt: Vec<RelSpan>,                    // parallel to MirBody::stmts
    pub term: IdxVec<BlockId, RelSpan>,
    pub local: IdxVec<LocalId, RelSpan>,
    pub inlined: Vec<InlineScope>,             // Optimized only: one per inlined call (09 §7.6, INV-CG-25)
}
pub struct RelSpan { pub start: u32, pub len: u32 }   // byte offsets relative to the function's start
pub struct InlineScope {
    pub stmts: Range<u32>,                     // the statements that came from the callee
    pub callee: InstanceRef,                   // whose spans are relative to the callee's start
    pub call_site: RelSpan,                    // in the caller
    pub parent: Option<u32>,                   // the enclosing InlineScope, for nested inlining
}

pub enum MirPhase { Built, Elaborated, Optimized }

pub struct LocalDecl {
    pub ty: TypeId,                            // interned; may mention type parameters
    pub kind: LocalKind,
    pub scope: ScopeId,                        // declaring lexical scope
    pub mutable: bool,                         // `var` or compiler temporary
    pub borrowed: bool,                        // some Borrow, Slice or RawAddr names it (INV-MIR-21)
}
pub enum LocalKind {
    Return,                                    // _0, the success value
    Error,                                     // _err, the failure value; type = the declared ErrorSet
    Param { index: u16, mode: Mode },
    SelfParam { mode: Mode, destructured: bool }, // destructured: `take self` method declared on Self's type (07 §7.1.4)
    Alloc,                                     // the `in` allocator parameter (D-210)
    Env,                                       // a lambda body's environment parameter (§7.10)
    User,                                      // `let` / `var` / pattern binding
    Temp,
    DiscardTemp,                               // implicit discard of a non-void value (ZK0421 marker)
    ScopeState,                                // the state of one task scope (§7.9)
    Capture(CaptureKind),                      // one slot per kind per function (§7.11)
    DropFlag,                                  // added by elaboration only
}

pub struct Block {
    pub stmts: Range<u32>,                     // into MirBody::stmts
    pub term: Terminator,
    pub kind: BlockKind,
}
pub enum BlockKind { Normal, Cleanup { run: CleanupRunId, failure: bool } }  // failure: on a failure exit (cold, 09 §7.7)

pub struct ScopeData {
    pub parent: Option<ScopeId>,
    pub kind: ScopeKind,
}
pub enum ScopeKind { Block, Loop, Task { state: LocalId }, Unsafe }
```

**Layout budgets** (static assertions in `ir`): `Stmt` ≤ 16 bytes,
`Terminator` ≤ 32 bytes, `Rvalue` ≤ 24 bytes, `Proj` ≤ 12 bytes,
`Operand` ≤ 8 bytes. Lists (call arguments, aggregate fields, switch targets)
are ranges into `MirLists`, never `Vec` fields inside nodes. A body is built by
one `BodyBuilder` with arena-backed vectors; elaboration and the release passes
rebuild the arrays in one forward pass (§7.1).

### 4.2 Places, operands and constants

```rust
pub struct PlaceData { pub base: LocalId, pub proj: Range<u32> }   // into MirBody::projs

pub enum Proj {
    Field(FieldIdx),                 // struct, tuple or closure-environment field
    Variant(CaseIdx),                // downcast to an enum case; then Field selects a payload
    ErrMember(MemberIdx),            // downcast of an ErrorSet value to one member type
    Index(LocalId),                  // array or slice element; the bounds Check precedes it
    ConstIndex(u32),                 // fixed-array element with a constant index (statically in bounds)
    Range { lo: LocalId, hi: LocalId }, // element range of an array or slice (borrowing a sub-slice)
    Deref,                           // through a view: `view T`, `change T`, `T[]`, `change T[]`, `str`, `any I`
    DerefRaw,                        // through `*T`, `*change T` or `T[*]`; legal only inside an `unsafe` scope (U1)
}

pub enum Operand { Copy(PlaceId), Move(PlaceId), Const(ConstId) }

pub enum ScalarTy { Int(IntTy), Float(FloatTy), Bool, Rune }

pub enum ConstValue {
    Int { bits: u128, ty: ScalarTy }, Float { bits: u64, ty: ScalarTy }, Bool(bool), Rune(u32),
    Str(DataId),                     // static storage; type `static str` (R3)
    Bytes(DataId),                   // embed(...) and byte-array literals; type `static u8[]`
    Blob { data: DataId, ty: TypeId },  // a constant aggregate or array of ≥ 64 bytes (D-206)
    Unit,
    FnRef(InstanceRef),              // a function item as a value
    ConstItem(InstanceRef),          // address of a `const` item's static storage
    Zeroed(TypeId),                  // `u8[4096]{}`
    TypeParamConst(ParamIdx),        // `const N: int` inside a generic body; folded at S8
}
pub struct StaticData { pub bytes: Box<[u8]>, pub align: u32 }   // deduplicated by content at emission

pub struct InstanceRef { pub body: BodyOwner, pub args: GenArgsId }  // a resolved item plus type arguments (generic-relative)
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
    Discard(Operand),                               // `_ = e`; the value is dropped by a following Drop
}

pub enum DropCause {
    ScopeEnd, Return, Break, Continue,             // normal exits
    Overwrite,                                      // assignment over an initialized place
    Discard,                                        // `_ = e` and implicit discards
    Failure,                                        // propagated failure, including cancellation
}

/// Case order equals the case order of Std's `PanicKind`, reached through L17's signature (12-std §3.4).
pub enum PanicKind { Bounds, Overflow, DivZero, Shift, Conversion, Unwrap, Assert, Unreachable, Explicit }
```

`Check` needs no CFG edge: a failed check aborts the process and runs nothing
(05 §5.2). Making checks explicit statements lets the catalog state "may
panic" honestly and lets code generation mark the failing branch cold
(09 §7.7). Overflow-trapping arithmetic carries its check inside the operation
instead (`IntAdd` traps), because the backend fuses the add with the overflow
test.

### 4.4 Rvalues

```rust
pub enum Rvalue {
    Use(Operand),
    Bin { op: BinOp, a: Operand, b: Operand },
    Un  { op: UnOp, a: Operand },
    Cast { op: CastOp, a: Operand, to: TypeId },
    Aggregate { kind: AggKind, fields: Range<u32> }, // into MirLists::operands, declaration order
    Borrow { kind: LoanKind, place: PlaceId },     // `view T` (Shared) or `change T` (Exclusive)
    Slice { kind: LoanKind, place: PlaceId },      // place ends in Proj::Range; yields T[], change T[] or str
    Len(PlaceId),                                  // length of an array, slice or str
    Discriminant(PlaceId),
    ErrTag(PlaceId),                               // member tag of an ErrorSet value
    ErrInject { set: ErrorSetId, member: MemberIdx, a: Operand },  // member value -> set value
    ErrWiden { to: ErrorSetId, a: Operand },        // subset -> superset; tags unchanged (§7.3)
    Closure { lambda: LambdaId, env_alloc: Option<Operand>, captures: Range<u32> }, // §7.10
    MakeDyn { iface: TypeId, mode: LoanKind, a: Operand }, // view any I / change any I from a view
    RawAddr { place: PlaceId },                    // *T or *change T; no loan
    PtrOffset { p: Operand, n: Operand },          // unsafe only (U2)
    Spawn(SpawnId),                                // child task of a lexical scope (§7.9)
    SpawnOwned { scope: Operand, f: Operand },     // `s.Spawn(f)` through a scope handle
    Intrinsic { id: IntrinsicId, op: u8, args: Range<u32> }, // op = the family's compile-time selector
}

/// One member per binary catalog row (§4.8.3); the backend chooses signed, unsigned or float forms by operand type.
pub enum BinOp {
    IntAdd, IntSub, IntMul, IntDiv, IntRem,        // trap on overflow; Div/Rem also on zero and MIN / -1
    IntAddWrap, IntAddSat,                         // `+%`, `+|`
    IntShl, IntShr,                                // trap if the amount ≥ width; `>>` is arithmetic for signed
    IntAnd, IntOr, IntXor,
    BoolAnd, BoolOr,                               // non-short-circuit forms on pure operands
    CmpEq, CmpNe, CmpLt, CmpLe, CmpGt, CmpGe,      // Int, Float (IEEE ordered), bool, rune, raw pointer
    FloatAdd, FloatSub, FloatMul, FloatDiv, FloatRem,
}
pub enum UnOp { IntNeg, BoolNot, FloatNeg }
pub enum CastOp {
    IntConvert, IntTruncate, IntBits, IntToFloat, FloatToInt, FloatConvert,
    RuneFromInt, RuneToInt,
    PtrCast, PtrToInt, IntToPtr,                   // safe (D-91, A6); IntToPtr yields a nullable pointer (D-204)
}
pub enum AggKind { Struct(TypeId), Enum(TypeId, CaseIdx), Tuple(TypeId), Array(TypeId), Zeroed(TypeId) }

pub enum LoanKind { Shared, Exclusive }
pub struct CaptureOperand { pub mode: CaptureMode, pub place: PlaceId }
pub enum CaptureMode { Copy, Borrow, BorrowChange, Move }   // from HIR's Copy | Look | Change | Move (04 §4.2)
```

### 4.5 Terminators

```rust
pub enum Terminator {
    Goto(BlockId),
    Branch { cond: Operand, then_: BlockId, else_: BlockId },
    Switch { on: Operand, targets: Range<u32>, otherwise: BlockId }, // into MirLists::targets
    Call(CallId),                                  // details in MirBody::calls
    Return,                                        // success; _0 holds the value
    Fail,                                          // failure; _err holds the value (the signature's ErrorSet)
    Unreachable,
}
pub struct SwitchTarget { pub value: u128, pub target: BlockId }

pub struct CallData {                              // stored in MirBody::calls
    pub callee: Callee,
    pub args: Range<u32>,                          // into MirLists::args, declaration order
    pub dest: PlaceId,                             // success value
    pub normal: BlockId,
    pub fail: Option<FailEdge>,                    // None iff the callee's set is Never
    pub capture: Option<CaptureKind>,
    pub marker: TryMarker,                         // Present | Missing (diagnostic input only)
}
pub enum Callee {
    Direct(InstanceRef),                           // resolved item plus type arguments
    Indirect(Operand),                             // a function value; rule F applies (06 R8)
    Dyn { recv: Operand, slot: u32 },              // a method of `any I`
    Extern(ItemId),                                // an `extern` declaration; C ABI
}
pub struct ArgOperand { pub mode: Mode, pub op: Operand } // Look: Copy or a shared-borrow temp; Change: exclusive borrow; Take: Move
pub struct FailEdge { pub target: BlockId, pub err: LocalId } // err: a local of the callee's ErrorSet type
pub enum TryMarker { Present, Missing }
pub enum CaptureKind { Errno, LastError }
```

**Cancellation points are not a terminator.** Tasks are stackful and
cancellation arrives as the `Cancelled` case of a blocking operation's error
type (05 §5.8). A cancellation point in MIR is therefore a `Call` whose
`FailEdge` can carry a member type with a cancellation case (D-59). No other
construct can observe cancellation. **Rejected:** a dedicated `CancelPoint`
terminator. It would need compiler-known suspension points, which stackful
tasks do not have (07 §7.8), and it would give cancellation a second path into
the CFG.

### 4.6 Catch metadata

```rust
pub struct CatchInfo {
    pub call: CallId,                // the call whose failure edge enters the catch
    pub dispatch: BlockId,           // the block that switches on the member tag / case
    pub arms: Range<u32>,            // into MirLists::arms
    pub residual: Option<BlockId>,   // partial catch: the block that propagates unmatched members
}
pub struct CatchArm {
    pub pattern: ArmPattern,
    pub binding: Option<LocalId>,
    pub entry: BlockId,              // first block of the arm body (after the guard)
    pub exits: Range<u32>,           // into MirLists::block_refs: blocks where control leaves the arm
}
pub enum ArmPattern { Cases(Range<u32>), MemberType(MemberIdx), Wildcard }  // Cases: into MirLists::arm_cases
pub struct CatchCase { pub member: MemberIdx, pub case: Option<CaseIdx> }
```

This is semantic metadata, not syntax: `analysis::errors` needs the arm
structure for ZK0417 and ZK0419 ([07-analyses](07-analyses.md) §7.4).

### 4.7 Spawn metadata

```rust
pub struct SpawnInfo {
    pub scope_state: LocalId,        // the ScopeState local of the target scope (or its captured copy in a lambda)
    pub entry: SpawnEntry,
    pub env: PlaceId,                // the environment tuple built in the parent
    pub result_ty: TypeId,           // Task[T, E]
}
pub enum SpawnEntry { Call(InstanceRef), Lambda(LambdaId) }
```

### 4.8 The operation catalog

#### 4.8.1 Schema and typed columns

`zaken_mir/catalog/catalog.toml` has one `[[op]]` table per operation. Every
column is mandatory; the generator rejects a missing column, an unknown value
or a duplicate name. Each column has one Rust type in the generated `OpRow`;
the TOML spelling of a value is the variant's name in snake case.

```rust
// zaken_mir::catalog — generated by gen_catalog; plain data
pub struct OpRow {
    pub op: MirOp,
    pub form: Form,
    pub classes: ClassSet,              // operand type classes the verifier checks
    pub result: ResultRule,
    pub reads: RoleSet,                 // roles whose value is read
    pub reads_deref: RoleSet,           // roles whose referent is read (`deref:<role>` in TOML)
    pub writes: RoleSet,                // places written
    pub writes_deref: RoleSet,          // referents written
    pub loans: &'static [LoanSpec],
    pub moves: RoleSet,                 // deinitialized at the source; the value is transferred
    pub consumes: RoleSet,              // the value's life ends; its drop obligation is discharged
    pub absorbs: &'static [AbsorbSpec],
    pub crosses: RoleSet,               // values that enter another task (must be Shareable)
    pub may_fail: Effect,
    pub may_block: Effect,
    pub may_panic: PanicRule,
    pub const_ok: bool,                 // may run in compile-time evaluation
    pub unsafe_only: bool,              // legal only inside an `unsafe` scope (D-80, D-91)
}

pub enum Form { Stmt, Term, Use, Bin, Un, Cast, Agg, Borrow, Slice, Query, Err, Closure, Dyn, Raw, Task, Intrinsic }

/// Operand roles. Positional roles name operands in declaration order of the node's fields.
#[repr(u8)]
pub enum Role {
    A, B,                              // Bin/Un/Cast/Use/Err/Dyn operands; PtrOffset's p and n
    Dest,                              // the destination place of the enclosing Assign, or a Call's dest
    Place,                             // the place of Borrow, Slice, Len, Discriminant, ErrTag, RawAddr, Drop
    Lo, Hi,                            // the bounds locals of the Slice place's Range projection
    Flag, Cond,                        // DropIf's flag; Check, Branch and Switch operands
    Fields,                            // every aggregate field operand
    CapCopy, CapBorrow, CapBorrowChange, CapMove, EnvAlloc,   // closure captures by mode; the env allocator
    Env, ScopeState, SpawnFn, SpawnScope,                     // Spawn and SpawnOwned
    ArgsLook, ArgsChange, ArgsTake,    // call arguments by declared mode
    FnValue, Receiver,                 // Callee::Indirect operand; Callee::Dyn receiver
    Ret, Err,                          // _0 and _err at Return and Fail
    I0, I1, I2, I3, I4,                // intrinsic arguments by position
}
pub struct RoleSet(pub u64);           // bit i = Role as u8 == i

pub struct ClassSet(pub u16);          // bits of TypeClass
#[repr(u8)]
pub enum TypeClass { Int, SignedInt, Float, Bool, Rune, RawPtr, View, FnValue, ErrSet, Copy, Any }

pub enum ResultRule {
    None,          // statements and terminators (Assign takes its rvalue's row)
    SameAsA,       // arithmetic, Use
    Bool,          // comparisons, BoolNot
    Int,           // Len, Discriminant, PtrToInt
    U32,           // ErrTag
    Declared,      // Cast: the `to` type; Aggregate: the AggKind's type; ErrInject/ErrWiden: the set
    ViewOfPlace,   // Borrow: view T / change T by LoanKind
    SliceOfPlace,  // Slice: T[] / change T[] / str by LoanKind
    FnOfLambda,    // Closure: the lambda's function type
    AnyOfIface,    // MakeDyn: view any I / change any I
    RawPtrOfPlace, // RawAddr: *T or *change T
    SameAsAPtr,    // PtrOffset, PtrCast keep the pointer form (PtrCast changes the pointee)
    Task,          // Spawn, SpawnOwned: Task[T, E]
    Callee,        // Call: the callee signature's result
    IntrinsicSig,  // the intrinsic's declared signature (12-std §3.3)
}

pub struct LoanSpec { pub of: Role, pub rule: LoanRule, pub holder: Holder }
pub enum LoanRule {
    Shared, Exclusive,
    ByLoanKind,    // the node's own LoanKind field (Borrow, Slice, MakeDyn)
    ByFnType,      // shared for (A) => R and take (A) => R, exclusive for change (A) => R (rule F, R8)
    Signature,     // computed from the callee signature by 06's boundary rules R6–R9 (the call's result dependency)
    Inherit,       // the operand's loans pass to the holder (R14 copy, R15)
}
pub enum Holder {
    Result,        // the value written to Dest; the loan is live while that value may be used (R17)
    Call,          // held by the callee; ends when the call returns
    Role(Role),    // another operand's place (absorption targets)
}
pub struct AbsorbSpec { pub from: Role, pub into: AbsorbInto }
pub enum AbsorbInto { Role(Role), WriteBack }   // WriteBack: R11–R12 over the callee's W1 flows
pub enum Effect { No, Callee, Always }
pub enum PanicRule { None, Kinds(u16 /* bitset of PanicKind */), Callee }
```

The TOML for one row (the columns not shown are empty lists, `"no"` or
`false`):

```toml
[[op]]
name = "IntAdd"                  # becomes MirOp::IntAdd and BinOp::IntAdd
form = "bin"
classes = ["int"]
result = "same_as_a"
reads = ["a", "b"]
writes = ["dest"]
may_panic = ["overflow"]
const_ok = true
interp = "int_add"               # method on the generated InterpOps trait
codegen = "int_add"              # method on the generated CodegenOps trait
reason = ""                      # intrinsics only: the irreducible reason (12-std §3.3)
```

The generator still requires every column in the file; the defaults above are
written out there.

Column meanings that analyses rely on:
- **reads/writes** are what the dynamic oracle checks against observed
  accesses ([../11-compiler.md](../11-compiler.md) §11.7).
- **loans** list the loans an operation creates and who holds them.
  `Signature` is evaluated by 06's call-site rules over the callee's `CallSig`
  and its dependency; `ByFnType` is rule F.
- **moves** vs **consumes**: a move transfers the value (the source becomes
  uninitialized; the destination or callee owns it). A consume ends the
  value's life (`Drop`); its drop obligation is discharged.
- **absorbs** is the only way loans move between holders other than value
  flow. It expresses W2 for calls (`WriteBack`) and the scope region for
  `Spawn` (§7.9).
- **crosses** names the operands `analysis::tasks` must find `Shareable`.

**The literal reading does not dangle.** A loan held by `Result` lives as long
as the value written to `Dest` may be used, never only for the call. Example:
`let e = list.First(); list.Clear(); Use(e)`. `First(self)` returns a view by
E1, so the `Call` row's `{of: ArgsLook, rule: Signature, holder: Result}`
entry gives `e` a shared loan of the place `list`. `Clear(change self)`
creates an exclusive loan of `list` while `e` is still used, so R18 reports
ZK0120. The `{of: ArgsLook, rule: Shared, holder: Call}` entry alone would
have ended at `First`'s return; it is not the entry that carries the result.

#### 4.8.2 Generation

`gen_catalog` reads `catalog.toml` and writes, deterministically (rows sorted
by `name`, byte-identical output for identical input):
1. `zaken_mir/src/catalog/generated.rs`: `enum MirOp` (§4.8.3), the `ROWS`
   table of `OpRow`, and the exhaustive `rvalue_op`/`stmt_op`/`term_op`
   mappings from MIR nodes to `MirOp`. These mappings are the **only** `match`
   over MIR operations inside `zaken_mir` (INV-X-4).
2. `zaken_interp/src/ops_generated.rs`: `trait InterpOps` with one required
   method per row, named by the `interp` column:
   `fn int_add(&mut self, site: OpSite<'_>) -> Result<(), InterpError>;`.
   `zaken_interp` implements it; a missing semantics is a Rust compile error.
   Execution code never lives in `zaken_mir` (00 §2).
3. `zaken_codegen/src/ops_generated.rs`: `trait CodegenOps` with one required
   method per row, named by the `codegen` column:
   `fn int_add(&mut self, site: OpSite<'_>) -> Result<(), CodegenError>;`.
   Each backend implements it.

```rust
// zaken_mir::catalog (generated), passed to every InterpOps and CodegenOps method
pub struct OpSite<'a> { pub body: &'a MirBody, pub at: Location, pub op: MirOp }
```

The generated files are committed. The repository check regenerates them and
fails on any difference, so `cargo check` never runs the generator. Each
generated file stays under 1,500 lines (rows are data, not code).

#### 4.8.3 `MirOp` and the rows

`MirOp` is the generated enum with one variant per row: 76 named rows plus
`Intrinsic(IntrinsicId)` for the 25 intrinsic rows, so 101 rows in all. Its
complete member list:

```rust
pub enum MirOp {
    // statements (Assign has no row of its own: it takes its rvalue's row)
    StorageLive, StorageDead, Drop, DropIf, Check, CancelMask, CancelUnmask, TraceRecord, Discard,
    // terminators
    Goto, Branch, Switch, Unreachable, Call, Return, Fail,
    // uses
    UseCopy, UseMove, UseConst,
    // binary (the members of BinOp, 1:1)
    IntAdd, IntSub, IntMul, IntDiv, IntRem, IntAddWrap, IntAddSat, IntShl, IntShr,
    IntAnd, IntOr, IntXor, BoolAnd, BoolOr, CmpEq, CmpNe, CmpLt, CmpLe, CmpGt, CmpGe,
    FloatAdd, FloatSub, FloatMul, FloatDiv, FloatRem,
    // unary (the members of UnOp, 1:1)
    IntNeg, BoolNot, FloatNeg,
    // casts (the members of CastOp, 1:1)
    IntConvert, IntTruncate, IntBits, IntToFloat, FloatToInt, FloatConvert,
    RuneFromInt, RuneToInt, PtrCast, PtrToInt, IntToPtr,
    // aggregates (the members of AggKind)
    AggStruct, AggEnum, AggTuple, AggArray, AggZeroed,
    // places and views
    Borrow, Slice, Len, Discriminant, ErrTag, ErrInject, ErrWiden, Closure, MakeDyn, RawAddr, PtrOffset,
    // tasks
    Spawn, SpawnOwned,
    // intrinsics: one row per identity (12-std §3.3); selectors share their identity's row
    Intrinsic(IntrinsicId),
}
```

Abbreviations in the tables: R reads, W writes, L loans (`of`, rule,
holder), M moves, C consumes, Ab absorbs, X crosses, F may-fail, B may-block,
P may-panic. Family rows on one line are separate `[[op]]` entries; members
share every column except `name`, `interp` and `codegen`. An intrinsic whose
selectors differ in reads or writes (`Volatile`, `SimdMemory`) has the union of
its selectors' columns, which over-approximates and is sound for every
analysis; the oracle checks the selector actually used.

**Statements and terminators**

| Op | R | W | L | M / C | Ab / X | F | B | P | Interp / codegen |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `StorageLive`, `StorageDead` | — | — (liveness only) | — | — | — | no | no | none | `storage` / stack-slot lifetime marker |
| `Drop` | Place (whole; a use of its views iff the type has a user `Drop` that lacks Std's stated "reads no views" obligation, 04 §4.4) | Place | — | C: Place | — | no | callee (drop glue may block; runs masked) | callee | `drop` / call drop glue |
| `DropIf` | Flag, Place | Place, Flag | — | C: Place | — | no | callee | callee | `drop_if` / branch and glue |
| `Check` | Cond | — | — | — | — | no | no | by kind | `check` / cold branch to the panic block |
| `CancelMask`, `CancelUnmask` | — | task mask (runtime) | — | — | — | no | no | none | `cancel_mask` / call lang `CancelMask` pair |
| `TraceRecord` | — | task trace ring | — | — | — | no | no | none | `trace` / store through the `ThreadSlot` trace-ring word (§7.8) |
| `Discard` | A | — | — | — (the following `Drop` consumes) | — | no | no | none | `discard` / nothing |
| `Goto`, `Branch`, `Switch`, `Unreachable` | Cond | — | — | — | — | no | no | none (`Unreachable`: trap) | control flow |
| `Call` | ArgsLook, ArgsChange, ArgsTake, FnValue, Receiver; deref: ArgsLook | Dest; deref: ArgsChange | `{ArgsLook, Shared, Call}`, `{ArgsChange, Exclusive, Call}`, `{ArgsLook, Signature, Result}`, `{ArgsChange, Signature, Result}`, `{ArgsTake, Inherit, Result}` when the result inherits, `{FnValue, ByFnType, Call}` | M: ArgsTake | Ab: `{ArgsLook, WriteBack}`, `{ArgsTake, WriteBack}` (W2 into `change` arguments' places) | callee | callee | callee | `call` / call per ABI |
| `Return` | Ret | — | — | M: Ret | — | no | no | none | `ret` |
| `Fail` | Err | — | — | M: Err | — | always | no | none | `fail` / return with the status (09 §7.3) |

`Assign { dest, rv }` uses `rvalue_op(rv)`'s row; that row's `writes` names
`Dest`, and its `Result`-held loans are held by `dest`'s value.

**Uses, arithmetic, comparisons** (every row: W Dest, no loans, no moves
except `UseMove`, F no, B no, `const_ok`)

| Op (family) | Classes | R | P | Notes |
| --- | --- | --- | --- | --- |
| `UseCopy`, `UseMove`, `UseConst` | any (Copy for `UseCopy`) | A | none | `UseMove`: M A |
| `IntAdd`, `IntSub`, `IntMul` | Int | A, B | overflow | trap on overflow, every build (D-Q9; deferral inside pure loops, D-194) |
| `IntDiv`, `IntRem` | Int | A, B | divzero, overflow | `MIN / -1` traps |
| `IntNeg` | SignedInt | A | overflow | |
| `IntAddWrap` (`+%`), `IntAddSat` (`+\|`) | Int | A, B | none | |
| `IntShl`, `IntShr` | Int | A, B | shift | amount ≥ width traps; `>>` is arithmetic for signed types |
| `IntAnd`, `IntOr`, `IntXor` | Int | A, B | none | |
| `BoolNot`, `BoolAnd`, `BoolOr` | Bool | A, B | none | `and`/`or` short-circuit is control flow; these rows are the forms lowering uses when both sides are pure operands |
| `CmpEq`, `CmpNe`, `CmpLt`, `CmpLe`, `CmpGt`, `CmpGe` | Int, Float, Bool, Rune, RawPtr | A, B | none | floats: IEEE ordered comparisons |
| `FloatAdd`, `FloatSub`, `FloatMul`, `FloatDiv`, `FloatRem`, `FloatNeg` | Float | A, B | none | IEEE 754 |

**Casts** (R A, W Dest, result `Declared`; `unsafe_only = false` for every
row, D-91 and amendment A6)

| Op | From → to | P |
| --- | --- | --- |
| `IntConvert` | Int → Int | conversion (`i32(x)` traps if the value does not fit) |
| `IntTruncate` | Int → narrower Int | none (`x.Truncate[u8]()`) |
| `IntBits` | Int → Int of equal width | none (`x.Bits[u32]()`) |
| `IntToFloat` | Int → Float | none (rounds to nearest) |
| `FloatToInt` | Float → Int | conversion (NaN or out of range traps) |
| `FloatConvert` | f32 ↔ f64 | none |
| `RuneFromInt`, `RuneToInt` | Int ↔ rune | conversion (surrogates and > U+10FFFF trap) |
| `PtrCast` | between raw pointer forms; nullability kept | none |
| `PtrToInt` | raw pointer → `usize` | none |
| `IntToPtr` | `usize` → `?*T` or `?T[*]` (D-204) | none |

**Aggregates, places, views**

| Op | R | W | L | M / C | Notes |
| --- | --- | --- | --- | --- | --- |
| `AggStruct`, `AggEnum`, `AggTuple`, `AggArray`, `AggZeroed` | Fields | Dest | `{Fields, Inherit, Result}` | M: moved Fields | |
| `Borrow` | — | Dest | `{Place, ByLoanKind, Result}` | — | `view T` / `change T`; a borrow of a place under `Deref` of a `change` view reborrows |
| `Slice` | Lo, Hi | Dest | `{Place, ByLoanKind, Result}` over the element range | — | the bounds `Check` precedes it |
| `Len`, `Discriminant`, `ErrTag` | Place | Dest | — | — | queries; read the place but not its referent |
| `ErrInject` | A | Dest | `{A, Inherit, Result}` | M: A | member value → set value |
| `ErrWiden` | A | Dest | `{A, Inherit, Result}` | M: A | subset → superset; no re-tagging (§7.3) |
| `Closure` | CapCopy, CapBorrow, CapBorrowChange, CapMove, EnvAlloc | Dest | `{CapBorrow, Shared, Result}`, `{CapBorrowChange, Exclusive, Result}` | M: CapMove | the result's kind is the union of capture kinds (06 R24); `EnvAlloc` is read only when the environment is boxed (§7.10) |
| `MakeDyn` | A | Dest | `{A, Inherit, Result}` | M: A for `change any I`; Copy for `view any I` | |
| `RawAddr` | — | Dest | none | — | safe (A6); no loan, by design |
| `PtrOffset` | A, B | Dest | none | — | `unsafe_only` (U2); no bounds check |
| `Spawn` | Env, ScopeState | Dest; scope state (runtime) | `{ScopeState, Shared, Result}` | M: Env | Ab: `{Env, ScopeState}`; X: Env; lowered with the spawn site's glue `__glue_j` (10 §7.12.1) |
| `SpawnOwned` | SpawnFn, SpawnScope | Dest; scope state (runtime) | none | M: SpawnFn | X: SpawnFn |

`Spawn` and `SpawnOwned` lower to calls of the lang item `Scope` protocol
(§4.8.5). They are catalog operations, not plain calls, because their
`absorbs` and `crosses` columns carry the task-region and crossing semantics
that `analysis::tasks` and the borrow checker read generically.

`DerefRaw` (U1) and `PtrOffset` (U2) are the only unsafe operations MIR itself
represents; `RawAddr`, `PtrCast`, `PtrToInt` and `IntToPtr` create or convert
pointers without access and are safe (D-91's U1–U7 list is closed). INV-MIR-2
checks `DerefRaw` placement; INV-MIR-3 checks `unsafe_only` rows.

#### 4.8.4 Intrinsics (25 identities; budget ≤ 25, INV-X-9)

Std declares each with `@intrinsic(.Name)` ([../10-stdlib.md](../10-stdlib.md)
§10.1); resolution is by declared identity, never by spelling. A family
selector (`op: u8`) is a compile-time enum and does not count as a separate
identity. The list, its numbering I1–I25, the public signatures and reasons are
[12-std](12-std.md) §3.3; this table owns their semantics. The budget is full
(D-74).

| # | Identity | Selector members | R / W | B | P | Irreducible reason |
| --- | --- | --- | --- | --- | --- | --- |
| I1 | `ArithOverflow` | Add, Sub, Mul | args | no | none | Returns `(T, bool)`; the flag cannot be computed in Zaken without the trap the operation avoids |
| I2 | `BitOp` | PopCount, LeadingZeros, TrailingZeros, ByteSwap, BitReverse, RotateLeft, RotateRight | args | no | none | Single instructions; a Zaken loop would not be recognised reliably |
| I3 | `FloatOp` | Sqrt, Fma, Floor, Ceil, Trunc, Round, Abs, CopySign, Min, Max | args | no | none | Exact IEEE semantics and single instructions; no libm dependency in `std/core` |
| I4 | `Trap` | — | — | no | explicit | The abort primitive under `panic` |
| I5 | `AtomicLoad` | ordering in selector | deref:I0 | no | none | Memory model |
| I6 | `AtomicStore` | ordering | W deref:I0 | no | none | Memory model |
| I7 | `AtomicRmw` | Xchg, Add, Sub, And, Or, Xor, Min, Max (× ordering) | R/W deref:I0 | no | none | Memory model |
| I8 | `AtomicCmpXchg` | strong/weak × orderings | R/W deref:I0 | no | none | Memory model |
| I9 | `Fence` | ordering | — | no | none | Memory model |
| I10 | `MemCopy` | NonOverlapping, Overlapping | R deref:I1, W deref:I0 | no | none | Untyped bulk copy for containers; `unsafe` only |
| I11 | `Volatile` | Load, Store | R or W deref:I0 | no | none | Must not be elided or merged |
| I12 | `RawMove` | Read, Write | Read: R deref:I0, moves the value out; Write: W deref:I0, no drop of the old contents | no | none | A move through a raw place is invisible to `moves`, and a raw assignment drops the old value (INV-MIR-9); containers need bitwise moves in and out of uninitialized storage |
| I13 | `HeapOp` | Allocate, Release, Resize | allocation | no | none | Allocation must work in compile-time evaluation, where `extern` is refused, and the interpreter must see allocation boundaries for provenance ([08-interp-meta](08-interp-meta.md) §7.3) |
| I14 | `SimdLanewise` | arithmetic, compare, select, fma, conversions | args | no | none | Vector registers have no Zaken spelling (10 §10.5) |
| I15 | `SimdShuffle` | — | args | no | none | Same |
| I16 | `SimdMemory` | Load, Store | R/W deref:I0 | no | none | Same |
| I17 | `SimdReduce` | Sum, Min, Max, And, Or | args | no | none | Same |
| I18 | `TypeQuery` | SizeOf, AlignOf, NeedsDrop | — | no | none | Thin generic shells (10 §10.3 rule 2) need layout facts from `zaken_sema::layout` (D-56); folded to a constant at S8 |
| I19 | `StackStart` | — | W deref:I0 | no | none | Prepares a new task stack's initial context; needs the ABI's register conventions |
| I20 | `StackSwitch` | — | R/W deref:I0, deref:I1 | **yes** | none | Saves and restores callee-saved registers and the stack pointer (and, on Windows, the TEB stack bounds); cannot be written in Zaken |
| I21 | `ThreadSlot` | GetWorker, SetWorker, FfiCounter, GetTraceRing, SetTraceRing | thread register | no | none | The scheduler's per-OS-thread pointer (07 §7.7), the FFI counter word CG brackets every `extern` call with, and the trace-ring word CG writes error-return traces to ([10-runtime](10-runtime.md) C2, C3, C9) |
| I22 | `CpuHas` | feature | — | no | none | Runtime CPU-feature query (10 §10.5) |
| I23 | `MetaQuery` | reflection, target and option queries (including the target's stack-probe interval), `embed` | — | no | none | Compile-time only: answers from the compiler's tables (08's `meta_query`) |
| I24 | `MetaEmit` | — | — | no | none | Compile-time only: materializes `quote` fragments into typed declarations (08's `meta_emit`, D-58) |
| I25 | `BuildDeclare` | — | — | no | none | Compile-time only, in `Mode::Build`: appends an action to the build graph (08's `build_declare`, D-58) |

Removed from the first draft (12-std §3.3): `MemSet`, `StackProbeInterval`,
`VolatileLoad`/`VolatileStore` (merged into `Volatile`).

**Compile-time evaluation (`const_ok`).** I19–I21 have `const_ok = false`: the
interpreter reports a compile-time error naming the evaluation. I22 (`CpuHas`)
is `const_ok = true` but answers from the **target's baseline feature set**,
never from the host CPU, so evaluation stays hermetic and deterministic
(INV-X-1; 08 §8.10). I23–I25 are compile-time only, and code generation
rejects them (an internal error if reached). Every other row is
`const_ok = true`.

#### 4.8.5 Lang items referenced by MIR and code generation

12-std owns the master list L1–L20 (INV-X-10, [12-std](12-std.md) §3.4). MIR
lowering and code generation reference exactly this subset of eight:

| Lang item | Kind | Used by | Why it cannot be avoided |
| --- | --- | --- | --- |
| `Drop` | interface | lowering (drop glue), elaboration | Drop glue calls `Drop.Drop(take self)` |
| `Result` | enum | lowering of `attempt` | `attempt` builds `Ok`/`Err` |
| `Scope` | type with `Enter`, `Spawn`, `SpawnOwned`, `Join`, `Leave` | lowering of `scope`, `spawn`, `s.Spawn`, the claim slot (§7.9) | The runtime is Std code (07 §7.7). `Task[T, E]` is not a lang item: it is reached through `Scope.Spawn`'s result type |
| `CancelMask` | function pair | code generation of `CancelMask`/`CancelUnmask` | Masking is runtime state (07 §7.5) |
| `Panic` | function | code generation of `Check`, `Trap` paths | Std prints the message and trace, then aborts |
| `RuntimeStart` | function | code generation of the entry point | `Main` runs as the first task (07 §7.7) |
| `Interior` | type (the `UnsafeCell` analog) | code generation (`readonly`/`noalias`), the oracle | A look view of a type containing `Interior` may be written through ([09-codegen](09-codegen.md) §7.8) |
| `Allocator` | interface (`Allocate`, `Release`) | lowering and code generation of a boxed owned-lambda environment (§7.10, D-201, D-222) | The only allocation the language performs on the user's behalf is visible as `in alloc`; it must call that allocator, monomorphized on its type (D-104) |

Error-return traces need no lang item: code generation stores into the trace
ring through the `ThreadSlot` trace-ring word (§7.8).

In freestanding mode (`--runtime none`) `Scope` and `CancelMask` are absent:
S4 rejects `scope`/`spawn`, and code generation lowers
`CancelMask`/`CancelUnmask` to nothing. `RuntimeStart` comes from
`std/core/freestanding` (12-std L20).

### 4.9 `zki_body`: the `inline` and `comptime` payloads

`zaken_mir::zki_body` encodes the checked (Elaborated) MIR of each member of an
exported item's closure for the `.zki` `inline` and `comptime` sections
([03-resolve-interfaces](03-resolve-interfaces.md) §4.7, closure rule there).
These sections form the product `ModuleBodies`, available after S6 of the
closure members, separately from S3's `ModuleInterface` (D-200).

```rust
// zaken_mir::zki_body
pub fn encode(members: &[(StableItemKey, &MirBody)], out: &mut Vec<u8>);
pub fn decode(bytes: &[u8], resolve: &dyn ZkiResolve) -> Result<Vec<MirBody>, ZkiError>;
pub trait ZkiResolve {                          // implemented by the importer's db
    fn item(&self, key: StableItemKey) -> ItemId;
    fn ty(&self, key: StableTypeKey) -> TypeId;
}
pub struct ZkiError { pub offset: u32, pub reason: &'static str }   // a truncated or ill-formed payload
```

**Encoding.** One payload per closure member, in `StableItemKey` order: the
member's key, then its body in the canonical encoding of §4.10 with every
`TypeId`, `ItemId`, `InstanceRef` and `ErrorSetId` replaced by its stable key
(03 §4.7), then the sorted list of closure-member keys its body references.
Spans are never encoded (INV-MIR-5). The entry hash is 03's
`H(KeyBytes ‖ MIR payload ‖ sorted closure member hashes)`. Decoding
re-interns through `ZkiResolve` and runs `verify` in debug compiler builds.
`StableItemKey` and `StableTypeKey` are 03 §4.7's.

### 4.10 Canonical encoding and the body hash

The canonical encoding writes, in order: `phase`, `owner` (as its stable key),
`generic`, `props_digest`, then each `IdxVec` and `Vec` of `MirBody` and
`MirLists` in index order, each element as its enum tag (one byte) followed by
its fields in declaration order, integers little-endian at their declared
width, `TypeId`/`ItemId` as stable keys. `MirHash` is BLAKE3 over it.
Positions never enter it (INV-MIR-5).

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-MIR-1 | Every block has exactly one terminator; every target is a valid `BlockId`; every block is reachable from the entry or is deleted by the builder's final compaction. | `verify`; corpus run with `--verify-mir` |
| INV-MIR-2 | Every place is well typed: `Field` on struct/tuple/closure environment, `Variant` then `Field` on enums, `ErrMember` only on `ErrorSet` values, `Deref` only on view types, `DerefRaw` only on raw pointer types and only inside an `Unsafe` scope, `Index`/`Range` only on arrays and slices with `int` locals. | `verify` |
| INV-MIR-3 | Every operation's operands belong to the classes its catalog row lists, its result type equals the destination place's type exactly (interned `TypeId` equality), and an `unsafe_only` row appears only inside an `Unsafe` scope: MIR contains no implicit conversion. | `verify` against `OpRow.classes`, `result` and `unsafe_only` |
| INV-MIR-4 | **Initialization is not a structural rule.** A well-formed body may use an uninitialized place; the moves analysis decides whether that is a diagnostic or an internal error. The verifier never checks initialization. | Review checklist; the verifier's code is audited for it |
| INV-MIR-5 | MIR contains no names, paths, source text or positions. Spans live in `MirSpans`, relative to the function start, and are excluded from the body hash (INV-X-6). | `verify`; E1 benchmark invariant (whitespace edit leaves every MIR hash unchanged) |
| INV-MIR-6 | Every `Call` whose callee's error set is not `Never` has a `FailEdge`, and every `Call` with a `Never` callee has none. The `FailEdge.err` local's type is the callee's `ErrorSet` instantiated with the call's type arguments. | `verify` against `SigReader::call_sig` |
| INV-MIR-7 | **Cleanup runs have no failure edges.** A block of kind `Cleanup` contains no `Call` with a `FailEdge`, no `Fail` and no `Return`; every path from a run's entry reaches the run's single exit. Defer bodies are `fails Never` and drops cannot fail. | `verify` |
| INV-MIR-8 | Phase rules. `Built`: no `DropIf`, no `DropFlag` locals, `Drop` means drop-if-initialized. `Elaborated`: a rebuild of the Built body (§7.5.1); every `Drop` is on a place the moves analysis proved definitely initialized; maybe-initialized places use `DropIf`; open drops of partially moved enums are a `Switch` on `Discriminant` into per-case blocks. `Optimized` exists only in release instances. | `verify` per phase; the oracle compares `Built` (dynamic flags) with `Elaborated` |
| INV-MIR-9 | In `Built` MIR, an assignment to a place of a type that may need drop and that is not freshly `StorageLive` is immediately preceded by `Drop { cause: Overwrite }` on that place. | `verify` (a local pattern check) |
| INV-MIR-10 | **Task scope ordering (D-135).** On every exit from a task scope, `_s` is joined (normal end), left (`return`, `break`, `continue`) or dropped (failure) at its reverse-declaration position: after the drops of the scope's inner locals, before the drops of everything declared outside it. | `verify` walks each exit chain; the drop lattice axis "exit × scope" (§10) |
| INV-MIR-11 | A `Call` with `capture ≠ None` writes the captured value as part of the terminator; no statement, call or switch point lies between the foreign call and the capture (04 §4.10, 07 §7.7). | `verify` (structural: the capture is a field of `CallData`); code generation test that the read is emitted in the same machine basic block |
| INV-MIR-12 | Lowering is deterministic. Locals, blocks and places are numbered in HIR traversal order; no hash-map iteration affects numbering; identical HIR and identical reads give a byte-identical canonical encoding. | INV-X-1 double-run test on the benchmark suite; randomized-thread-count test |
| INV-MIR-13 | Every MIR node maps to exactly one catalog row, and every row has an `InterpOps` method and a `CodegenOps` method. | `gen_catalog` (fails on a gap); Rust exhaustiveness in the generated mappings; the repository check |
| INV-MIR-14 | No analysis matches on `Rvalue`, `Stmt`, `Terminator`, `BinOp`, `CastOp`, `MirOp` or `IntrinsicId` outside the generated mappings, the interpreter and code generation. | The source lint of INV-X-4 (TEST-A2) |
| INV-MIR-15 | Every CFG produced by lowering is reducible. Analyses may rely on it for iteration bounds, never for correctness. | `verify` (dominator-based back-edge test) |
| INV-MIR-16 | Generic MIR is lowered and analysed once. Instantiation (S8) changes a body only by: substituting types, folding `TypeQuery` and `TypeParamConst`, turning drops of types that do not need drop into nothing, deleting `CancelMask`/`CancelUnmask` pairs that enclose no remaining drop or call, and choosing inline or boxed storage for a `Closure` environment by its layout (§7.10). | S8 instance verifier mode; differential test (interpreter on generic MIR vs native instance) |
| INV-MIR-17 | Each `Check` with `kind = Bounds` dominates the `Index`/`Range` projection it guards, in the same block. | `verify` |
| INV-MIR-18 | The layout budgets of §4.1 hold. | `static_assertions` in `ir` |
| INV-MIR-19 | **Result placement (D-195).** For every case RP-1–RP-8 of §7.13, the value is written directly into its final place: no `Assign(final, Use(Move(t)))` exists whose temporary `t` was written exactly once, by a `Call` destination or an aggregate, in the same body. | `verify`; `codegen/placement/` goldens (09 §10) |
| INV-MIR-20 | **No hidden heap.** The only allocations in MIR are `Call`s that HIR resolved from source and the boxed environment of an owned lambda through its `env_alloc` operand (§7.10); lowering emits no other call to an allocator, and no intrinsic `HeapOp` outside a body that calls it in source. | `verify` (allocation calls carry a source span); `zaken audit memory` corpus |
| INV-MIR-21 | **Promotable locals.** `LocalDecl.borrowed` is true exactly when some `Borrow`, `Slice`, `RawAddr` or `Borrow`/`BorrowChange` capture names a place based on the local; lowering creates such a borrow only where §7.7 (argument modes), §7.2 (`change` and slicing expressions), a capture or `RawAddr` in source requires it. | `verify` recomputes the flag; 09 SHAPE-1 golden |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-MIR-1 | Every HIR node kind has exactly one lowering function, and lowering is total: any HIR accepted by S4 lowers to a verifier-clean body. | Corpus plus fuzzed HIR (from the S4 fuzzer); 0 verifier failures |
| REQ-MIR-2 | Lowering throughput ≥ 500K source lines/s per core. **E**: T1 allows 50K lines/s/core for the whole front end; lowering is given 10% of that time. | Benchmark suite, `--timings` stage S5 |
| REQ-MIR-3 | MIR size ≤ 160 bytes per source line on the generated benchmark shapes. **U**. | Self-timing counters report bytes per body |
| REQ-MIR-4 | No per-node heap allocation: ≤ 12 allocations per body lowered (**U**), amortized over the benchmark suite (vector growth in the builder's arena only). | Allocation counter per stage (00 §7), gated at +10% |
| REQ-MIR-5 | The 10,000-statement pathology function lowers in time linear in its size: ≤ 20 ms on one core. **E** from REQ-MIR-2. | Pathology fixture (12 §12.6) |
| REQ-MIR-6 | A whitespace, comment or line-insertion edit (E1) changes no MIR hash. | E1 work-count invariant: 0 bodies re-lowered past early cutoff |
| REQ-MIR-7 | Each `defer` body is emitted at most once per exit class (normal fall-through, return, failure, each loop target) it can be reached from. | Corpus code-size test on a function with 8 defers and 6 exit classes: ≤ 48 copies, and exactly the reachable ones |
| REQ-MIR-8 | Pattern compilation produces a decision tree of size ≤ 4 × (arms × columns); beyond that it falls back to sequential arm testing. | Pathology fixture with a 64-arm, 6-column match |
| REQ-MIR-9 | The verifier is ≤ 10% of `zaken_mir`'s lines (11 §11.8) and adds ≤ 15% to S5 time when enabled (**U**). It is compiled only under `debug_assertions` and in the test runner. | Repository check (line count); benchmark with `--verify-mir` |
| REQ-MIR-10 | ≤ 25 intrinsic identities and exactly the eight lang items of §4.8.5 are referenced from `zaken_mir` and `zaken_codegen`. | Repository check over the generated tables and `LangItemTable` uses |
| REQ-MIR-11 | Catalog generation is deterministic and takes ≤ 1 s (**U**); no generated file exceeds 1,500 lines. | Repository check |
| REQ-MIR-12 | The R10-1 fresh-agent test passes: a writer given only 00 and this document declares every type of §4 and the reader traits of §3.4, the result compiles with stub imports for the types of §4.0, and TEST-A2 passes over it, without a name that is not in these two documents. | Run before M0 by a writer who has not read the other design documents; the record is kept (14) |

## 7. Algorithms

### 7.1 The builder, destination-passing lowering and evaluation order

Lowering walks HIR once, in source order, with a `BodyBuilder` that holds the
current block, a **scope stack** and the per-scope list of drop-needing locals
and pending defers. Expressions lower in two modes:
- `lower_into(expr, dest: PlaceId)` writes the value into a given place; this
  is the mechanism of result placement (§7.13);
- `lower_operand(expr) -> Operand` returns a constant, a `Copy` of a place, or a
  `Move` of a fresh temporary.

Each HIR node kind has one function, dispatched by one exhaustive `match`
(INV-X-4 permits matching on HIR in its consumer; no catch-all arm). Place
expressions (`a.b[i]`, `*v`) lower through `lower_place`, which returns a
`PlaceId` without copying and emits the bounds `Check` for each `Index` and
`Range` projection.

**Evaluation order (D-290)** is a property of this walk:
- A call evaluates its receiver, then its arguments in declaration order
  (which HIR has made equal to source order, §3.3 item 6), then performs the
  call. The exclusive loan of a `change` argument is created by its `Borrow`
  in that order, and becomes active at the `Call` (two-phase, 06 R14).
- Binary operands, literal elements and struct-literal fields are lowered
  left to right.
- An assignment `p.f[i] = e` lowers the operands inside the place (here `i`)
  left to right, then `e`, then the final projection with its bounds `Check`,
  then `Drop { Overwrite }` of the old value (INV-MIR-9), then the `Assign`.

The builder is also the rebuild mechanism: elaboration (07 §7.2) and the
release passes (09 §7.6) create a new `BodyBuilder`, copy the input body
forward, and replace or expand statements as they go; block IDs are
renumbered in the output and no input array is edited.

Complexity: O(HIR nodes + emitted nodes). The only super-linear step is
pattern compilation, capped by REQ-MIR-8.

### 7.2 Lowering rules per HIR construct

The HIR node kinds are owned by [04-types-hir](04-types-hir.md) §4.2; this
table is the contract per construct.

| HIR construct | MIR |
| --- | --- |
| Literal | `UseConst`; string literals are `ConstValue::Str` in static data; a constant aggregate or array of ≥ 64 bytes is one `ConstValue::Blob` (D-206) |
| Local read | `Copy` if the type is Copy, else a use of the place (a `Move` only where HIR marks a move: `take x`, `return x`, a temporary) |
| `let x = e` / `var x = e` | `StorageLive(x)`; `lower_into(e, x)`; `x` is registered in the current scope's drop list if its type may need drop |
| Assignment `p = e` | §7.1 order; `lower_into(e, p)` directly when RP-4 applies (§7.13), else through a temporary |
| Compound assignment `p += e` | `Assign(p, Bin(op, Copy p, e))` (scalars only; user types resolved by S4 to calls) |
| Field, index, slice | `lower_place` (§7.1); `Slice`/`Borrow` with the access HIR records (`change` → Exclusive) |
| `take x` | `Move(x)`; on a Copy type, `Copy(x)` (04 §4.2) |
| `change p` argument or `let v = change p[...]` | `Borrow`/`Slice` Exclusive |
| Look argument | §7.7. Never decided by size (by-value vs by-pointer is the ABI's choice, 09 §7.3) |
| Direct, method, interface (static) call | `Call { Direct(instance) }`; arguments as `ArgOperand` with the declared mode; failure edge per §7.6; destination by RP-1 |
| Call through a function value | `Call { Indirect }` |
| `any I` method call | `Call { Dyn { slot } }` |
| `extern` call | `Call { Extern }`, `capture` from the declaration (§7.11) |
| Struct, enum, tuple, array literal | `Agg*` into the destination (RP-3, RP-5) |
| Lambda | `Closure { lambda, env_alloc, captures }` by capture mode; the lambda body is its own `MirBody` (§7.10) |
| `if` / value `if` | `Branch`; both arms `lower_into` the same destination (RP-7) |
| `and` / `or` | Short-circuit `Branch` |
| `match` / `is` | Pattern compilation (§7.4) to `Switch` on `Discriminant`/scalars, guards as `Branch`; bindings by the scrutinee's mode: look → `Borrow` Shared, `match change` → Exclusive, `match take` → `Move` of payload places |
| Loops (HIR desugars `for`, 04 §7.6) | Header block, `Loop` scope, `break`/`continue` through the drop tree (§7.5) |
| `break` / `continue` / `return e` | `lower_into(e, _0)` for return (RP-2); then an exit through the drop tree with cause `Break`/`Continue`/`Return` |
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
| Integer arithmetic | The trapping row; `+%`/`+\|` the wrap/saturate rows |
| Conversions `i32(x)`, `x.Truncate[u8]()`, `x.Bits[u32]()` | Cast rows; S4 resolves each conversion spelling to a cast HIR node by declared identity, never by method name |

### 7.3 Error-set values

An `ErrorSet` type is a flattened, deduplicated set of owned member types
(05 R1). Its value is `{ tag: u32, payload: union of members }`. The tag of a
member is its **error tag**: the low 32 bits of the member type's stable
identity hash (the `api`-level type identity, so it is stable across builds)
**with bit 0 set**, so no tag is 0 and the fallible-call status 0 always means
success (D-207, 09 §7.3). S3 checks that the members of every set written in a
signature have distinct tags; S8 re-checks every instantiated set, because
substitution can merge sets. A collision is an internal error naming both
types (probability below 10⁻⁶ for a set of 100 members, **D** from the birthday
bound on 31 bits); it is fixed by a salt in the type's identity, which is a
design amendment.

Consequences:
- `ErrWiden` from a subset to a superset copies the payload and keeps the tag:
  no remapping table. In registers, `try` propagates the callee's status and
  payload words unchanged when the caller's payload class is the same
  (09 §7.3).
- `ErrMember(i)` and the `Switch` on `ErrTag` use the member's tag as the
  switch value. A k-arm `catch` dispatches over sparse 32-bit values; LLVM
  lowers the switch to a balanced compare tree of ⌈log₂(k+1)⌉ compares (**D**),
  on the cold failure path.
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
(`BlockKind::Cleanup { run, failure }`, `failure` set on the failure exit
class). Lowering brackets every run that contains a `Drop` of a type that may
need drop or a `defer` with `CancelMask` at its entry edges and `CancelUnmask`
at its exit (07 §7.5). In a generic body, whether `T` needs drop is unknown,
so the bracket stays; S8 deletes pairs left empty (INV-MIR-16).

The `take self` rule (04 §4.4: "Drop does not run again") is not a lowering
rule. Lowering emits `Drop` of `self` like any parameter; the moves analysis
and elaboration turn it into field-wise drops for a `destructured` self
([07-analyses](07-analyses.md) §7.1.4).

#### 7.5.1 Elaboration is a rebuild: a partial enum drop

The phase rules of INV-MIR-8, on one function. `Msg` is an enum whose cases
own `String` payloads (it needs drop and has no user `Drop`), and one path
moves the payload out:

```zaken
// corpus: accept
enum Msg { Text(body: String), Pair(a: String, b: String), Empty }

func Route(take m: Msg, urgent: bool, change log: List[String]) {
    if urgent {
        match take m {
            .Text(body) => log.Push(take body)   // moves m's payload only on this path
            _ => {}
        }
    }
}   // m is dropped here: whole on one path, partially moved on the other
```

`Built` MIR ends with one `Drop(m, ScopeEnd)`, which means "drop if
initialized". At that point the moves analysis gives the path `m` the state
`Partial`, because `(m as Text).body` is maybe-uninitialized. Elaboration
rebuilds the body:

```text
Built (excerpt)                          Elaborated (rebuild)
bb_exit:                                 bb_exit:
  Drop(m, ScopeEnd)                        _d = Discriminant(m)
  Return                                   Switch(_d, [Text: bb_t, Pair: bb_p], otherwise: bb_e)
                                         bb_t:                         // new block
                                           DropIf(_f_body, (m as Text).body, ScopeEnd)
                                           Goto(bb_end)
                                         bb_p:                         // new block: case never moved from
                                           Drop((m as Pair).b, ScopeEnd)
                                           Drop((m as Pair).a, ScopeEnd)
                                           Goto(bb_end)
                                         bb_e:                         // Empty: nothing to drop
                                           Goto(bb_end)
                                         bb_end:
                                           Return
```

Elaboration also adds the flag local `_f_body: bool` (`DropFlag`), set to
`true` where `m` is initialized at entry and to `false` at the `Move` out of
the payload. On every path each `String` is dropped exactly once: the urgent
`Text` path drops nothing (`_f_body` is false, the payload went to `log`), the
non-urgent `Text` path drops `body`, `Pair` drops `b` then `a` (reverse
declaration order), and `Empty` drops nothing. The oracle checks this against
the destructor trace of `Built` MIR run with dynamic flags (INV-ANL-2), and the
case is `corpus/mir/drops/partial-enum`.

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
  destination (RP-7). A `CatchInfo` records the structure (§4.6). In a
  **partial catch** the residual members flow to a `residual` block that
  propagates them as `try` does (S4 has typed the residual set and required
  the outer `try`).
- **`attempt c`**: the normal edge writes `AggEnum(Result, Ok, value)`, the
  failure edge `AggEnum(Result, Err, Move e)`, into the same destination.

`fail e` and every propagating `try` emit `TraceRecord` when
`LowerOptions.traces` is set (debug and test builds by default, a package
option in release; 05 §5.10).

### 7.7 Calls and argument modes

Argument modes come only from the callee's signature (`CallSig`), never from
the callee's body (04 §4.2). `ArgOperand.mode` is the declared mode; the
operand is:
- **Look**, decided from the signature and the argument's type only, never
  from its size (layout is not known at S5, and generic MIR is lowered once,
  INV-MIR-16):
  1. if the parameter is a **dependency source** of the result
     (`ParamSig.source ≠ NotASource`, including a scalar receiver of a method
     that returns a view of it, H20): `Copy` of a temporary holding a
     `Borrow` Shared **of the argument place itself**, so the result's
     `Signature` loan names the real place, not a dead temporary;
  2. else, if the type is Copy (in a generic body: bounded `Copy`): `Copy` of
     the place;
  3. else: `Copy` of a temporary holding a `Borrow` Shared of the place.

  The loan is held by the callee for the call's duration (catalog `Call` row).
  Whether the value then travels in registers or by pointer is decided by the
  ABI from the same signature facts (09 §7.3).
- **Change**: a temporary holding a `Borrow`/`Slice` Exclusive; W2 absorption
  after the call is the `WriteBack` entry of the `absorbs` column.
- **Take**: `Move` (or `Copy` for Copy types), constructed in place (RP-6).

These are the only borrows lowering creates for calls (INV-MIR-21).

### 7.8 Error-return traces

`TraceRecord` statements are emitted only when `LowerOptions.traces` is true.
Code generation lowers each to a store of the site's return address into the
trace ring, whose address it reads through the `ThreadSlot` trace-ring word
(I21; [12-std](12-std.md) §3.3, [10-runtime](10-runtime.md) C9); the ring of
32 entries lives in the task's state (05 §5.10). No lang item is called. In
release builds without traces, no statement exists, so the failure path costs
nothing extra.

### 7.9 `scope` and `spawn`

```text
scope { body }           lowers to

  StorageLive(_s: ScopeState)
  _s = Call Scope.Enter()                    // lang item; cannot fail
  StorageLive(_ff: ?Es); _ff = none          // claim slot; written only by the parent, inside Join and Leave
  [Task scope { state: _s }]
    body…                                    // spawns: _t = Spawn(id) with the environment built in the parent
    // normal end, value v computed into a temporary:
    drops of locals declared inside the scope (inner to outer)
    Call Scope.Join(take _s, &_ff)           // masked; waits for every child; claims (10 §7.12.2)
    if _ff is .Some(e) { fail take e }
  [/Task scope]
  // return, break and continue edges leaving the Task scope:
  drops of locals declared inside the scope, then Call Scope.Leave(take _s, &_ff)   // cancels, waits, claims
  then: if _ff is .Some(e) { fail take e }, else the exit continues with the outer drop tree
  // a failure edge e leaving the Task scope:
  drops of locals declared inside the scope (cause Failure), then Drop(_s, cause)    // cancels, waits, drops outcomes
  then: fail e
```

**The claim slot `_ff`.** A child never claims and never cancels anything: its
thunk stores its outcome in its task record. `Scope.Join` (normal end) and
`Scope.Leave` (`return`, `break`, `continue`) wait for the children and claim
the first unconsumed failure in spawn order into `_ff` through the spawn
site's glue; the failure edge's `Drop(_s)` claims nothing, and the body's error
wins. Only the parent writes `_ff`, so no cross-task write exists (D-130; the
runtime side and the glue are [10-runtime](10-runtime.md) §7.12).

**Scope state order (INV-MIR-10, D-135).** `_s` is an ordinary local in
reverse declaration order. It is declared first in the scope, so on every exit
its join, `Leave` or cancelling drop follows the drops of every local declared
inside the scope and precedes the drops of everything declared outside it.
Children borrow only owners declared outside the scope (R27), so no inner local
needs to outlive the join, and a lock guard or `defer` inside the scope body
runs before the join.

**Spawn.** `spawn F(args)` evaluates `args` in the parent by their declared
modes, left to right in written order (D-290), into an environment tuple (look → `Borrow` Shared, change → `Borrow`
Exclusive, take → `Move`); `spawn () => { … }` builds the lambda's
environment. Then `_t = Spawn(id)`. Its catalog row:
- **moves** the environment into the child;
- **absorbs** the environment's loans into `_s`, so they stay live until `_s`
  is joined or dropped. The borrow checker therefore sees "a `change` borrow
  given to one child excludes every other access until the scope ends"
  (07 §7.2) from ordinary liveness, with no task-specific rule;
- creates a **shared loan of `_s`** held by `_t`, so `Task[T, E]` is a view of
  its scope (07 §7.2; `Task` is `@local`, D-132) and cannot outlive it, again by ordinary liveness;
- lists the environment in **crosses**, so `analysis::tasks` checks it is
  `Shareable`.

`Spawn` takes `_s` by shared access because the scope state is runtime-managed
interior state (it contains `Interior`); several live `Task` views of one scope
therefore never conflict with each other. A `spawn` inside a lambda refers to
the scope enclosing the lambda; the lambda captures `_s` by `Borrow` Shared,
and `SpawnInfo.scope_state` names the captured copy.

**The scope's error set** is the union of the body's set and the spawned
children's sets, computed by S4 from the spawn sites (07 §7.4). `Scope.Join`
and `Scope.Leave` cannot fail; the claimed error is raised by the
`fail take e` that follows them.

### 7.10 Lambdas and function values

A lambda lowers to its own `MirBody` (`MirOwner::Lambda`) whose first local
after `_0` is the environment (`LocalKind::Env`). Its mode follows how often
the body can run: look for `(A) => R` and for `take (A) => R` (an owned
function value can be called many times; its environment is dropped with the
value), change for `change (A) => R`, and **take** for a spawn entry, which
runs exactly once and owns its environment. Lambda bodies are separate S5/S6
units with their own keys, which keeps the per-function parallelism of 00 §3.

The enclosing body creates the value with `Closure`. The representation is
09 §7.3 rule 7 (D-201): a borrowing function value is (code, environment
pointer into the creating frame); a `take (A) => R` value is
`{code, envVtable, inline: word[4]}`. When the environment of an owned lambda
can exceed four words (a capture of a type parameter, or a known size above
32 bytes), S4 requires an owned `in` allocator in scope (D-222) and HIR
records it; lowering passes it as `env_alloc`. S8 decides per instance: an
environment of at most four words is stored inline and `env_alloc` is unused;
a larger one is boxed by a call of that allocator's `Allocate`, through lang
item `Allocator` and monomorphized on its type, and the box keeps the erased
allocator for its release (D-222). No other lowering allocates (INV-MIR-20).

### 7.11 Foreign calls and error capture

`extern` declarations with `captures errno` or `captures LastError` produce
`CallData.capture`. Code generation reads the platform value (`errno` via the
C library's thread-local accessor; `GetLastError()` on Windows) immediately
after the foreign call returns, inside the same machine basic block, and
stores it into the function's `Capture(kind)` local for that kind; a function
has at most one slot per kind, so a Windows function may capture both the CRT
`errno` and `LastError`. The HIR name `errno` (or `LastError`) reads its slot.
No task switch can occur in between, because no Zaken call or blocking point
lies between the two (INV-MIR-11).

### 7.12 The structural verifier

`ir::verify` is an independent, single-pass checker (11 §11.8: independent
algorithms only). It checks INV-MIR-1, 2, 3, 5 (no stray span data in the
body encoding), 6, 7, 8, 9, 10, 11, 15, 17, 19, 20 and 21, using the catalog's
`classes`, `result` and `unsafe_only` columns and the readers. Dominators for
INV-MIR-15 and INV-MIR-17 use the Cooper–Harvey–Kennedy iterative algorithm,
O(B·d) on reducible graphs. It never checks initialization (INV-MIR-4), loans
or obligations; those are analysis facts. Budget: ≤ 1,500 lines (REQ-MIR-9).

### 7.13 Guaranteed result placement (D-195, D-96)

Result placement is a language guarantee, not an optimization: debug builds
place results exactly as release builds do, and a value of any size costs no
copy in these cases. `lower_into` implements every rule; the release pass
`place` (09 §7.6) only forwards temporaries the rules leave.

| Rule | Case | Placement |
| --- | --- | --- |
| RP-1 | `let x = f(…)`, `var x = f(…)` | The callee's result is written into `x`'s slot: `x` is the `SRet` slot (09 §7.3) or receives the register pair directly |
| RP-2 | `return e` where `e` is a call, a literal, an `if`/`match` or another placed form | Lowered into `_0`, which in an `SRet` function is the caller's slot, so a chain of returns builds the value once |
| RP-3 | Struct, enum and tuple literal fields | Each field expression is lowered into its field place of the destination |
| RP-4 | Assignment `p = e` | Into `p` directly when `p`'s type needs no drop or `p` is known uninitialized, and no argument of `e` mentions `p`'s base local; otherwise through a temporary and a `Move`, because the old value is dropped after `e` (D-290) |
| RP-5 | Array literals and `T[N]{}` | Elements are written into the destination; `u8[4096]{}` is a zero fill of the destination; a constant one is a blob copy (D-206) |
| RP-6 | `take` arguments | The argument expression is lowered into the caller-owned temporary that the ABI passes (09 §7.3), so `Consume(MakeBig())` builds the value once |
| RP-7 | Arms of value `if`, `match`, `catch` and `attempt` | Every arm lowers into the expression's single destination |
| RP-8 | Captured values of `take` lambdas and spawn environments | Captures move or are built into the environment slots directly (inline, or in the box) |

Not covered, by design: a value that lives in a local and is later moved
(`let a = Make(); Use(take a)`) is one move, which LLVM's memcpy optimizer
usually removes when the type is larger than two words, but which is not
guaranteed. **Rejected:** C++17-style placement of named locals into the
return slot (NRVO) as a guarantee; it needs an escape analysis of every return
path and is left to `place` and LLVM.

### 7.14 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| SSA MIR | Borrows, moves and drops are about places; SSA would need memory SSA to express them and the backends build SSA anyway |
| Separate elaborated IR | Violates the two-IR budget (00 §4); a phase on one structure, rebuilt by one builder, is enough |
| In-place elaboration | It cannot add the blocks an open enum drop needs without renumbering under live references; a forward rebuild is linear and simpler |
| Unwind edges | Panics abort; failure is an ordinary edge |
| Defers lowered as closures called at exit | Allocates or needs an environment per defer, and hides the defer's reads from the borrow checker |
| A `CancelPoint` terminator | §4.5 |
| Implicit drops (inserted by code generation) | Drops would be invisible to the borrow checker and the oracle |
| Untyped catalog columns ("from rv", free-text results) | A reader could take the call-duration loan for the result's loan (§4.8.1); typed columns make the literal reading the right one |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-MIR-1 | wrong code | A drop tree runs drops or defers in the wrong order, or misses an exit class | Oracle (pre-elaboration order vs observed destructor trace); drop lattice axis exit × holder | Fix in `lower::drop_tree`; regression in the drop lattice |
| FAIL-MIR-2 | wrong code | Scope state out of order: `_s` joined or dropped out of its reverse-declaration position, or `_ff` written by a child | INV-MIR-10 verifier; scope lattice cell "local declared inside the scope, failure exit" | Fix; the verifier rule stays |
| FAIL-MIR-3 | wrong code | `errno` captured after an intervening call or switch | INV-MIR-11; FFI corpus test that calls a function clobbering `errno` in drop glue | Fix in code generation's capture emission |
| FAIL-MIR-4 | wrong code | A catalog row understates reads, writes or loans, so an analysis accepts an unsound program | Oracle compares observed accesses with the row (11 §11.7) | Row fix is a design amendment with 3 reviewers |
| FAIL-MIR-5 | wrong code | Error-tag collision inside one set | S3 and S8 checks (§7.3) | Internal error naming both types; salt amendment |
| FAIL-MIR-6 | internal error | Lowering meets an HIR shape S4 should have rejected (non-exhaustive match, `spawn` outside a scope) | `Unreachable` lowering plus verifier; fuzzed HIR | Regression test in the same change (INV-X-7); fix the S4 rule |
| FAIL-MIR-7 | false rejection | Conservative `Drop { Overwrite }` makes a later analysis see a use that never happens | Elaboration removes dead drops; analyses read MoveFacts' init state, never the statement alone | Corpus case; the moves analysis is the fix point |
| FAIL-MIR-8 | performance cliff | Drop trees duplicate defers per exit class beyond REQ-MIR-7 | Code-size counter per body | Shared-suffix fix in `drop_tree` |
| FAIL-MIR-9 | performance cliff | Exponential pattern trees | REQ-MIR-8 fixture | Sequential fallback (already designed) |
| FAIL-MIR-10 | performance cliff | Per-node allocation creeps in (a `Vec` field inside a node) | Layout static asserts; allocation counters | Reject in review |
| FAIL-MIR-11 | performance cliff | A gratuitous borrow makes a local address-taken, so LLVM cannot promote it (a loop counter stays in memory) | INV-MIR-21; SHAPE-1 golden (09 §10) | Remove the borrow at its lowering rule |
| FAIL-MIR-12 | performance cliff | A placement case falls back to a temporary and a copy (a large value copied per call) | INV-MIR-19; `codegen/placement/` | Fix `lower_into` for the case |

## 9. Deliverables

Each intrinsic and lang item is delivered at exactly one milestone; a later
milestone may only name it in an acceptance criterion.

| ID | Milestone | Deliverable | Acceptance criteria |
| --- | --- | --- | --- |
| DEL-MIR-M0-1 | M0 | Crate skeleton `zaken_mir::{ir, read, lower, catalog, zki_body}`; `gen_catalog` with the schema validator and an empty row set | Repository check runs the generator and the byte comparison; budgets (file size, intrinsic count) are measured |
| DEL-MIR-M0-2 | M0 | A synthetic workspace slice of about 50K lines in the data style of §4 (u32 IDs, arenas, ranges, no lifetimes in IR types), used to measure the `cargo check` gates of D-197 | `cargo check -p zaken_mir` ≤ 1.5 s and workspace `cargo check` ≤ 3 s after a one-file body edit (**E**); a miss triggers D-291's structural fallback |
| DEL-MIR-M1-1 | M1 | `catalog.toml` schema frozen; the toy IR of the Phase-1 borrow prototype consumes rows generated from it | The prototype's checker and oracle read loans, moves and absorbs from generated rows; no hand-written op list in the prototype |
| DEL-MIR-M1-2 | M1 | Lowering rules of §7.2, §7.5, §7.6 and §7.9 written as the per-construct table of Zaken-0 (04 §4.13) | Each rule has a Zaken-0 row reference; reviewers find no MIR construct without one |
| DEL-MIR-M1-3 | M1 | The R10-1 fresh-agent test of REQ-MIR-12, run by a writer given only 00 and 05 | Recorded result; a missing name is a design amendment to §4 before M0 closes (X-6) |
| DEL-MIR-M2-1 | M2 | `ir` data structures, builder, span side table, canonical encoding and hash | INV-MIR-5, 12, 18 tested; E1 invariant passes on the benchmark suite |
| DEL-MIR-M2-2 | M2 | `lower` for every HIR construct of §7.2 except `scope`/`spawn`, with the D-290 order and RP-1–RP-8 | REQ-MIR-1 on the M2 corpus; REQ-MIR-2 measured (warning until M3); INV-MIR-19 and 21 checked |
| DEL-MIR-M2-3 | M2 | Catalog rows of §4.8.3 and the rows of intrinsics I1–I18, I22 and I23 | INV-MIR-13; the interpreter and both backends (09 DEL-CG-M2-3) run the M2 corpus |
| DEL-MIR-M2-4 | M2 | `ir::verify` | All verifier invariants checked; ≤ 1,500 lines |
| DEL-MIR-M2-5 | M2 | `zki_body` encoding and decoding (§4.9); the `ModuleBodies` product (D-200) | E3 and E4 invariants on the benchmark suite; decode∘encode is the identity on the corpus |
| DEL-MIR-M3-1 | M3 | `scope`/`spawn`/`SpawnOwned` lowering with the scope-state order (INV-MIR-10); boxed lambda environments through `Allocator` (§7.10) | INV-MIR-10 verified; scope lattice axis passes under the oracle; INV-MIR-20 corpus |
| DEL-MIR-M3-2 | M3 | Catch metadata, trace records, capture slots | ZK0417/ZK0419 corpus passes through `analysis::errors`; FFI capture test |
| DEL-MIR-M3-3 | M3 | Performance: REQ-MIR-2, 4, 5, 7, 8 | Gated at the M3 exit with T1–T3 |
| DEL-MIR-M4-1 | M4 | Rows of intrinsics I19–I21 (stack start and switch, thread slot with its FFI-counter and trace-ring selectors) and I24; lang items `Scope`, `CancelMask`, `RuntimeStart` | Runtime in Std runs the M4 corpus natively; REQ-MIR-10; acceptance also covers I12–I13 connected to Std's containers and `HeapOp` (delivered at M2) and minimal `MetaQuery` reflection for basic derive (D-57) |
| DEL-MIR-M5-1 | M5 | The row of intrinsic I25 (`BuildDeclare`); MIR for generated declarations (quote and splice output lowers like source) | Generated code passes the verifier; reflection corpus |
| DEL-MIR-M7-1 | M7 | Catalog and lowering cross-checked against the mechanized Zaken-0 rules | Every catalog semantic column traced to a proof rule or marked "Std obligation" |

The `Optimized` phase arrives with the release passes at M2 (09 DEL-CG-M2-4);
its verifier rules are part of DEL-MIR-M2-4.

## 10. Tests

- **Corpus families:** `corpus/mir/lower/*` (one directory per HIR construct of
  §7.2), `corpus/mir/order/*` (D-290 cases: receiver before arguments, named
  arguments out of order, assignment with a fallible right-hand side),
  `corpus/mir/drops/*` (order, defers, exit classes, scope-state order,
  `partial-enum`), `corpus/mir/errors/*` (try, catch, partial catch, attempt,
  traces), `corpus/mir/ffi/*` (captures), `corpus/mir/intrinsics/*` (one per
  identity), `corpus/codegen/placement/*` (one per RP rule).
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
- **The fresh-agent test** (REQ-MIR-12): its stub file and the TEST-A2 run are
  kept with the record.

## 11. Review checklist

1. Does the change name its `DEL`, `INV` and `REQ` IDs?
2. New MIR node? It has a catalog row, an `InterpOps` and a `CodegenOps`
   method, verifier coverage, a lowering rule in §7.2, and an entry in §4.0 or
   §4.1–§4.8 with its full Rust declaration. The layout budgets still hold.
3. Changed catalog semantic column? A design amendment exists, three
   reviewers signed, and the oracle corpus was rerun.
4. No `match` over MIR operations outside the generated mappings, the
   interpreter and code generation; no catch-all arm anywhere.
5. Does lowering read anything besides HIR, the three readers, lang items and
   `LowerOptions`? If so, it is a key-completeness bug (INV-X-2).
6. Do drop trees keep one reverse order across drops and defers, and does
   the scope-state order (INV-MIR-10) hold on every exit?
7. Is every cleanup run free of failure edges and correctly bracketed by
   `CancelMask`/`CancelUnmask`?
8. Does any output depend on hash-map order or thread scheduling (INV-X-1)?
9. Intrinsic or lang item added? It needs a 12-std amendment with an
   irreducibility argument and keeps the counts within budget.
10. Does the verifier stay independent (it must not call lowering or analysis
    code)?
11. Does a new borrow in lowering have a rule that forces it (INV-MIR-21), and
    does every placement case still write in place (INV-MIR-19)?

## 12. Open items

None. The former items are closed by 00 or by decisions in
[../17-open-questions.md](../17-open-questions.md): `InstanceProps` is the pure
`zaken_sema::props::instance_props` (00 §5); the cancellation case is
`@cancellation` (D-59); interior mutability is `mem.Interior[T]` (D-60); the
intrinsic table is 12-std's I1–I25 and the claim slot `_ff` is written only by
the parent (§7.9, D-130); owned function values are D-201; the `.zki` body
sections are D-200.
