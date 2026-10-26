# Zaken engineering design 04: types, body checking and the HIR

Status: design for review. Nothing here is implemented, and no number in this
document is a measurement. ID prefix: **TYP**. Master document:
[00-architecture](00-architecture.md).

This document covers pipeline stage **S4 (Bodies)**: the type representation,
body checking with local inference, checked generics, interface method
resolution, the typing half of error handling, the desugarings, and the
complete specification of the **HIR**, the first of the two IRs (00 §4).

## 1. Purpose and scope

**In scope:**
1. The type representation: interned `TypeId`, `TypeKind`, generic arguments,
   constant values in types.
2. Body checking (S4), one function body at a time, against signatures only,
   with local bidirectional inference (no overloading, literal defaulting).
3. Checked generics: bodies checked once against bounds, including the
   built-in bounds `Owned`, `Shareable` and `NoDrop`, associated-type bounds,
   `requires` predicates and `const if` in generic bodies; the exhaustive table
   of per-instance work (§7.4.1); termination of instantiation (§7.4 item 8).
4. The declared function facts `noalloc` and `no_panic` (D-99), checked
   against the callees' declared facts (§7.10).
5. Method and interface member resolution; `any I` in its `view` and `change`
   modes; the coercion list.
6. The typing half of error handling (R1–R7 of [05-errors](../05-errors.md)),
   with an explicit split against [07-analyses](07-analyses.md).
7. The desugarings: `for` over `Iterator`/`Cursor`, `try for`, `?.`, `??`, `!`,
   `is`, `$"…"`, `take p with {}`, `p with {}`, named arguments; and the typing
   of `scope`/`spawn`.
8. **The complete HIR**: node enums, side tables, invariants, the read-set
   recording interface for incremental keys (INV-X-2, INV-X-5).

**Non-goals:**
- Name resolution of module-level paths, signatures, type properties and
  coherence ([03-resolve-interfaces](03-resolve-interfaces.md)).
- Control flow, places, moves, drops, loans, `try` completeness, must-finish,
  task crossing: all MIR analyses ([05-mir](05-mir.md), [06-borrowck](06-borrowck.md),
  [07-analyses](07-analyses.md)).
- Lowering of `scope`/`spawn` to runtime calls ([10-runtime](10-runtime.md));
  HIR keeps them as typed nodes.
- Pattern-match compilation into decision trees (MIR lowering); HIR keeps
  `Match` with its exhaustiveness already proven.
- Evaluating constants (S7); S4 demands evaluations and reads their results.

## 2. Owner

| Module | Path | Job |
| --- | --- | --- |
| `ty` | `zaken_sema/src/ty/` | `TypeId`, `TypeKind`, the interner, stable type keys |
| `check` | `zaken_sema/src/check/` | S4 driver per body: statements, expressions, patterns, coercions, desugarings |
| `infer` | `zaken_sema/src/infer/` | Inference variables, unification, literal defaulting |
| `generics` | `zaken_sema/src/generics/` | Bound obligations, `requires`, method lookup through bounds, `any I` dyn-compatibility |
| `hir` | `zaken_sema/src/hir/` | The HIR data model, its stable hasher, the dumper, the HIR validator (debug builds) |

Change control: one writer per module per wave (00 §10). Changes to `hir`
node definitions are design amendments of §4 first. Changes to coercions,
capture inference or the read-set recorder are soundness-relevant and take the
soundness-core review tier, because each can produce wrong code downstream.

## 3. Interfaces

### 3.1 Entry points

```rust
// zaken_sema::check
pub fn check_body(owner: BodyOwner, cx: &BodyCx) -> CheckedBody;   // S4; one task per body

pub enum BodyOwner { Func(ItemId), Method(ItemId), ConfMethod(ConfId, Symbol),
                     DefaultMethod(ItemId, Symbol), Const(ItemId), Test(ItemId),
                     RequiresPred(ItemId), DerivedMethod(ConfId, Symbol) }

pub struct BodyCx<'a> {                 // immutable inputs; no global state (INV-X-8)
    pub sigs: &'a dyn SigEnv,           // signatures, types, props, conformances (records reads)
    pub evals: &'a dyn EvalEnv,         // demands S7 evaluations (records reads)
    pub syntax: SyntaxRef,              // the body's syntax subtree
    pub target: TargetId,
    pub budget: &'a Budgets,
}

pub struct CheckedBody {
    pub hir: Option<Arc<HirBody>>,      // None iff a diagnostic was emitted
    pub spans: Arc<HirSpans>,           // side product; never part of a semantic key
    pub diags: Vec<Diagnostic>,
    pub reads: ReadSet,                 // completes the body's key
    pub fixes: Vec<FixHint>,            // machine-applicable fixes of S4 diagnostics (never the E4 set: BCK, D-167)
    pub generic_uses: Box<[GenericUse]>,// generic applications made by a generic body (§7.4 item 8)
    pub counters: CheckCounters,
}
pub struct GenericUse { pub item: StableItemKey, pub args: Box<[StableTypeKey]> }  // args over the body's parameters
```

S4's key is `(position-free body syntax hash, signature hash of the owner,
ReadSet digest)`; the syntax hash contains no positions at all (D-67,
[02-syntax](02-syntax.md) §3.3). The driver revalidates a cached body by
re-asking each recorded read and comparing its hash (red-green).

### 3.2 Facts read and produced

| Fact | Role |
| --- | --- |
| `Signature`, `TypeDef`, `InterfaceDef`, `ErrorSet` (S3) | read, via `SigEnv` |
| `TypeProps` (S3), `instance_props` (pure, `zaken_sema::props`) | read / called |
| `ConformanceIndex` (S3) | read; every lookup recorded |
| `EvalResult` (S7) | read; every demand recorded |
| **Expression types, resolved calls, instances, coercions, captures, failure sites** | **produced: the HIR** |

### 3.3 The environment trait

```rust
pub trait SigEnv {
    fn signature(&self, item: ItemId, rec: &mut ReadRecorder) -> &Signature;
    fn type_def(&self, item: ItemId, rec: &mut ReadRecorder) -> &TypeDef;
    fn interface(&self, item: ItemId, rec: &mut ReadRecorder) -> &InterfaceDef;
    fn props(&self, item: ItemId, rec: &mut ReadRecorder) -> &PropsScheme;
    fn member(&self, owner: ItemId, name: Symbol, rec: &mut ReadRecorder) -> Option<MemberRef>;
    fn conformance(&self, ty: TypeId, iface: ItemId, rec: &mut ReadRecorder) -> ConfAnswer;
    fn resolve_path(&self, path: &SyntaxPath, rec: &mut ReadRecorder) -> Resolution;
}
pub trait EvalEnv {
    fn eval(&self, req: EvalRequest, rec: &mut ReadRecorder) -> Result<EvalResult, EvalError>;
}
```

**Lang items this subsystem names** (INV-X-10 caps the total at 20; the list
is owned by [12-std](12-std.md), and this table lets it count S4's share):

| Lang item (12-std §3.4) | Why S4 needs it |
| --- | --- |
| L3 `Option` | `?T`, `none`, `??`, `?.`, `!`, C2 |
| L4 `Result` | `attempt`, `try r` |
| L5 `Iterator`, L6 `Cursor` | `for` (built-in types conform to them through Std conformances; no separate `IntoIter` item) |
| L12 `FormatText` (`fmt.Text` with `FromPlan` and `Plan`) | `$"…"` lowering; string literals typed `fmt.Text` (D-39). `Display` is reached through `FromPlan`'s `(view any Display)[]` parameter type, not as a lang item |
| L13 `ListLiteral` | C5 array-literal conversion; `List` conforms, and the compiler never names `List` |
| L14 `Box` | C8 and `Box[any I]` |
| L7 `Eq`, L8 `Ordered`, L9 `Additive`, L10 `Multiplicative`, L11 `Index` | operator resolution |
| L1 `Drop`, L2 `Copy` | the Copy bound; `with` and partial-move checks |
| L15 `Allocator` | `in alloc` parameters and forwarding |
| L17 `Panic` | `panic`, `assert`, `!` on `none` |
| L18 `Scope` | `scope s`, `spawn`; `Task[T, E]` is reached through `Scope.Spawn`'s result type, not as a lang item |

**Not lang items:** `Range[T]` is a builtin type (`a..b` values and
`for i in 0..n`, D-76); `Display` and `Task` are reached through signatures;
`List` through `ListLiteral`. The total, with the items other subsystems name,
is 20 of 20 (12-std §3.4, D-74).

`SigEnv` is the **only** way S4 reaches information outside its body. It
takes a `&mut ReadRecorder` on every call, so a read that is not recorded does
not compile.

### 3.4 The read set (INV-X-2, INV-X-5)

```rust
pub struct ReadRecorder { entries: Vec<ReadEntry> }      // per body, arena-backed
pub enum ReadEntry {                                       // Hash128 = first 16 bytes of the Hash256 (03 §4.7)
    Item     { key: StableItemKey, hash: Hash128 },       // signature / type / interface / alias / `K` (const type) entry
    Member   { owner: StableItemKey, name: Symbol, hash: Option<Hash128> },  // None = absent
    Props    { key: StableItemKey, hash: Hash128 },        // the type's `props_hash` (03 §4.4), not its entry hash
    Conf     { ty: StableTypeKey, iface: StableItemKey, hash: Option<Hash128> }, // None = absent
    ConstVal { key: StableItemKey, hash: Hash128 },        // a signature-grade `V` entry (D-150)
    Eval     { key: EvalKey, hash: Hash128 },              // an evaluation result, incl. a body-graded constant's value
    Name     { scope: NameScope, name: Symbol, resolved: Option<StableItemKey> },  // module, import or prelude scope
    Import   { file: LocalFileId, qualifier: Symbol, module: StableModuleKey },    // qualifier → module; key input
    MemberIndex { name: Symbol, candidates: Hash128 },     // hash of the merged owners of the visible `N\0name` entries
}
pub enum NameScope { Module, FileImports(LocalFileId), Prelude }
pub struct ReadSet {                     // sorted by stable key, deduplicated
    pub entries: Box<[ReadEntry]>,
    pub digest: Hash256,                 // BLAKE3 over the sorted key-input entries
}
impl ReadRecorder { pub fn finish(self) -> ReadSet; }   // sort + dedup + digest
```

**Principle: every query S4 asks is recorded with its full answer**, not
only the entries it then used. A query whose answer could change while every
used entry stays the same (a new shadowing declaration, an edited import
path, a new interface that declares a member name) is otherwise invisible to
red-green revalidation.

What is recorded:
0. every name resolved outside the body's locals (`Name`: module scope, the
   file's import qualifiers, the prelude), with the item it resolved to or
   `None`; every import qualifier used, with the module it denotes (`Import`,
   also the input of the unused-import check); every member-name candidate
   index consulted (`MemberIndex`, §7.3 step 3);
1. every signature, type definition and interface the body reads, including
   items reached only through a result type (`a.B().C()` records `B`'s result
   type's definition and member `C`);
2. every member lookup, **found or absent** (an inherent method added later
   changes resolution);
3. every conformance lookup, found or absent;
4. the props of every nominal type whose props S4 used (Copy, kind for
   coercions and capture);
5. every constant value and every evaluation result: a signature-grade
   constant through its `V` entry (`ConstVal`), a body-graded one through the
   `Eval` of its initializer, keyed by content (D-150);
6. every alias the body names (the alias entry hash already folds its target).

S3 records with the same recorder and the same principle (03 §3.1).

Stable keys (`StableItemKey`, `StableTypeKey`) are the canonical encodings of
[03-resolve-interfaces](03-resolve-interfaces.md) §4.7, hashed; never interner
IDs (INV-TYP-14).

## 4. Data structures

### 4.1 Types

```rust
pub struct TypeId(u32);                  // interned; session-local; never hashed directly
pub struct GenArgsId(u32);               // interned list of GenArg
pub enum GenArg { Ty(TypeId), Const(ConstValueId) }

pub enum TypeKind {                      // exhaustive; no catch-all arm anywhere (INV-X-4)
    Int(IntTy), Float(FloatTy), Bool, Rune, Void, Never,
    CScalar(CScalarTy),                  // c_int, c_long, …: distinct builtins with per-target layout (D-91, A1)
    Str,                                 // UTF-8 view
    Slice(TypeId),                       // T[]
    ChangeSlice(TypeId),                 // change T[]
    ViewOne(TypeId),                     // view T
    ChangeOne(TypeId),                   // change T
    Static(TypeId),                      // static str / static T[] / static view T
    Array { len: ConstValueId, elem: TypeId },    // T[N]; `u8[4][16]` is Array{4, Array{16, u8}} (D-103)
    Tuple(TyList),
    Fn(FnTyId),                          // params, result, fails, FnMode, local, abi
    Any { iface: ItemId, args: GenArgsId, assoc: AssocBindingsId, mode: AnyMode },
    RawPtr(TypeId),                      // *T
    RawPtrChange(TypeId),                // *change T
    ManyPtr(TypeId),                     // T[*]
    ManyPtrChange(TypeId),               // change T[*]
    SentinelPtr { sentinel: ConstValueId, elem: TypeId },  // T[*:0] (only 0 in 1.0, D-79)
    Range(TypeId),                       // builtin Range[T] (D-76)
    Adt { item: ItemId, args: GenArgsId },        // struct/enum incl. Option (`?T`, `?*T`), Result; defaults filled
    Param(GenericParamRef),              // type parameter in scope (depth, index)
    Assoc { base: TypeId, iface: ItemId, name: Symbol },   // T.Item, I.Error
    TypeFnProj { func: ItemId, args: GenArgsId },          // `$(StorageFor(T))`, opaque in S4
    SelfTy,                              // inside interfaces and default methods
    Infer(InferVar),                     // only during checking; never in HIR (INV-TYP-1)
    Error,                               // after a diagnostic; never in an accepted body
}
pub enum IntTy { I8, I16, I32, I64, U8, U16, U32, U64, Usize, Isize }   // int = I64, byte = U8
pub enum CScalarTy { Char, SChar, UChar, Short, UShort, Int, UInt, Long, ULong, LongLong, ULongLong, WChar }
pub enum FloatTy { F32, F64 }
pub enum FnMode { View, Change, Take }   // (A) => R, change (A) => R, take (A) => R
pub enum FnAbi { Zaken, C }              // `extern "C" (A) => R` (D-83): mode View, not local, fails Never
pub enum AnyMode { View, Change, Owned }  // Owned: only as the argument of the lang `Box`
pub struct FnTy { pub params: TyList, pub result: TypeId, pub fails: ErrorSetId,
                  pub mode: FnMode, pub local: bool, pub abi: FnAbi }
```

The C scalars are not aliases of the integer types: `c_long` and `i64` are
different types even on a target where they have the same layout, so
`std/ffi` has one interface on every target (A1, D-91). Conversions between
them are explicit `Convert` nodes, checked like every integer conversion.

**Interner.** One `TypeInterner` per compilation session, sharded 64 ways by
hash, append-only, lock-free reads. `TypeId`s are dense `u32`s; equality of
types is equality of IDs. Each `TypeId` caches its `StableTypeKey` (a 128-bit
hash of the canonical encoding), computed once on interning.

**Decisions on type spelling:**
1. **Bare `any I`** means `view any I` everywhere, except in a parameter or
   receiver declared `change`, where the parameter mode makes it `change any I`
   (03 §3.10 `change out: any Writer`). `change any I` in field and result
   position is spelled out. `(any Widget)[]` is a slice of `view any Widget`;
   the parentheses are needed because a dimension suffix binds tighter than a
   prefix (D-103).
   **`Box[any I]`** is the owned existential (04 §4.5, 06 §6.1): the argument
   of the lang `Box` is `Any { mode: Owned }`, an owned kind, formed only by
   coercion C8 from `Box[T]` with `T: I` and `T: Owned`. `AnyMode::Owned` is
   rejected anywhere else. Method calls on a `Box[any I]` deref to `change any
   I` or `view any I` by the receiver's access (D-53).
2. **`?T`** is `Adt { item: lang Option, args: [T] }`; `none` is its empty case.
3. **Type-function projections are opaque in S4**, even when their arguments
   are concrete: S4 sees only the `requires result:` bounds. Evaluation happens
   at instantiation (S8). S4 therefore never evaluates a type function (D-44).
4. **Untyped constants** (`const MaxLine = 4096`) have an untyped-literal type
   that adapts at each use like a literal. They are always signature-grade; a
   body-graded constant needs an explicit type (D-150).
5. **Default type arguments** (D-105, refined by D-210) are filled in by
   resolution before a type is interned (03 §4.3), so S4 never sees an
   incomplete argument list. In a type position an omitted trailing
   allocator argument is `mem.Heap` (`List[int]` is the same `TypeId` as
   `List[int, mem.Heap]`), except in the result type of a signature that
   declares an `in` slot, where it is the slot's type (16 IN-4). In expression
   position it is inferred from the `in` argument and never defaulted (IN-5).
   Under `--runtime none` and in Std layers 0–1 the default does not exist
   (ZK0174, with a fix-it naming an allocator). A non-stored allocator type as
   a type argument, or a container whose allocator argument differs from the
   `in` argument's, is ZK0177; a call that needs an allocator with none in
   scope is ZK0173 (IN-3). Inference never falls back to a default (§7.1
   rule 4).
6. **The `in` slot** (D-210, 16 §3.2; `InSlot` is 03 §4.3). An untyped
   `in alloc` gives the body the implicit type parameter `S: mem.Allocator`
   with `S.Stored == S` and `S.Failure == Never`, and the last parameter
   `alloc: view S`; a typed `in alloc: A` requires `A.Stored == A`. At a
   call, S4 records `AllocArg::Forwarded` when no `in:` is written,
   `AllocArg::Explicit` for `in: x` (a view of `x`, or of the temporary
   `x.Retain()` when `x`'s type is not stored), and `AllocArg::Adapted` when
   an argument whose `Failure` is not `Never` meets an untyped slot; S5 lowers
   `Adapted` by building `mem.Aborting[…]` (L15 member `aborting`) at zero
   cost, and `zaken lint` notes it unless written `.OrAbort()`.

### 4.2 The HIR

One `HirBody` per body owner. All node vectors are arenas indexed by `u32`
newtypes; lists are ranges into shared list arenas. Lambdas belong to their
enclosing body. `size_of::<HirExpr>() ≤ 24` bytes is a compile-time assertion.

```rust
pub struct HirBody {
    pub owner: BodyOwner,
    pub generics: GenericsId,                 // explicit parameters in scope (from S3)
    pub params: IdxRange<LocalId>,            // receiver first, then parameters, then `in` allocator
    pub alloc: Option<LocalId>,               // the `in` allocator local, if declared
    pub root: BlockId,
    pub locals: IndexVec<LocalId, HirLocal>,
    pub exprs: IndexVec<ExprId, HirExpr>,
    pub expr_ty: IndexVec<ExprId, TypeId>,    // side table: type of every expression
    pub stmts: IndexVec<StmtId, HirStmt>,
    pub blocks: IndexVec<BlockId, HirBlock>,
    pub pats: IndexVec<PatId, HirPat>,
    pub pat_ty: IndexVec<PatId, TypeId>,      // side table: type of every pattern
    pub arms: IndexVec<ArmId, HirArm>,
    pub lambdas: IndexVec<LambdaId, HirLambda>,
    pub loops: IndexVec<LoopId, HirLoop>,
    pub fails: IndexVec<FailId, FailSite>,    // one per fallible call / `try` / `fail`
    pub statics: IndexVec<StaticId, HirStatic>,  // format plans and other static data
    pub lists: ListArena,                     // ExprId, StmtId, PatId, ArmId, FieldInit lists
    pub props_digest: Hash256,                // INV-TYP-13
}

pub struct HirLocal {
    pub name: Symbol,                         // for diagnostics and debug info; not a position
    pub ty: TypeId,
    pub mutable: bool,                        // `var`
    pub origin: LocalOrigin,
    pub scope: BlockId,                       // declaring block: drop order is reverse declaration
}
pub enum LocalOrigin { Receiver, Param, Alloc, Let, PatternBinding, LoopBinding,
                       CatchBinding, ScopeHandle, Capture(LambdaId), Temp(TempKind) }
pub enum TempKind { CallResultPlace, NamedArgOrder, FmtArgs, IterState, Scrutinee, ListLiteral, WithBase }

pub struct HirBlock { pub stmts: ListRange<StmtId>, pub tail: Option<ExprId>, pub kind: BlockKind }
pub enum BlockKind { Plain, Unsafe { reason: Symbol }, LambdaBody(LambdaId), ScopeBody }

pub enum HirStmt {
    Let { pat: PatId, init: Option<ExprId> },     // `let`/`var`; mutability is on the locals
    Expr(ExprId),                                 // type void or Never (R7)
    ImplicitDiscard(ExprId),                      // a non-void, non-Never expression statement without `_ =` (input to ZK0421, D-63)
    Discard(ExprId),                              // `_ = e`
    Assign { place: ExprId, value: ExprId },      // `p = v`
    CompoundAssign { place: ExprId, op: ArithOp, value: ExprId },  // `p += v` on scalars
    Defer(ExprId),                                // `defer e`; fails Never
}

pub enum HirExpr {
    // literals and constants
    Lit(Lit),                                     // typed by expr_ty
    Static(StaticId),                             // static data (format plans)
    ItemValue { item: ItemId, args: GenArgsId },  // a function item as a value, or a const
    // places
    Local(LocalId),
    Field { base: ExprId, field: FieldIdx },
    TupleField { base: ExprId, index: u16 },
    Index { base: ExprId, index: ExprId },        // built-in T[N], T[], change T[] only
    Slice { base: ExprId, lo: Option<ExprId>, hi: Option<ExprId>,
            inclusive: bool, access: Access },    // buf[a..b], change buf[0..n]
    Deref { base: ExprId },                       // through view T / change T
    // ownership markers made explicit
    Move { place: ExprId },                       // `take p` as a value
    Borrow { place: ExprId, access: Access },     // `change p` as a value; shared borrows to view T
    Coerce { expr: ExprId, kind: Coercion },
    Convert { expr: ExprId, kind: Conversion },   // i32(x), f64(i): checked conversions
    // operators on built-in scalar types (others resolve to Call)
    Unary { op: UnOp, operand: ExprId },
    Binary { op: BinOp, lhs: ExprId, rhs: ExprId },
    Logic { op: LogicOp, lhs: ExprId, rhs: ExprId },   // short-circuit `and`/`or`
    // calls
    Call { callee: Callee, args: ListRange<HirArg>, alloc: AllocArg, fail: Option<FailId> },
    // construction
    StructLit { ty: TypeId, fields: ListRange<FieldInit> },   // all fields, declaration order
    EnumLit { ty: TypeId, case: CaseIdx, payload: ListRange<ExprId> },
    TupleLit(ListRange<ExprId>),
    ArrayLit(ListRange<ExprId>),
    ArrayZeroed { ty: TypeId },                   // u8[4096]{}
    Lambda(LambdaId),
    // control
    Block(BlockId),
    If { cond: ExprId, then: BlockId, els: Option<ExprId> },
    Match { scrutinee: ExprId, mode: MatchMode, arms: ListRange<ArmId> },
    Loop { id: LoopId, body: BlockId },           // every loop form
    Break { target: LoopId },
    Continue { target: LoopId },
    Return { value: Option<ExprId> },
    Fail { value: ExprId, site: FailId },         // `fail e`; type Never
    // errors
    Catch { call: ExprId, arms: ListRange<ArmId>, residual: ErrorSetId, site: FailId },
    Attempt { call: ExprId },                     // → Result[T, E]
    TryResult { value: ExprId, site: FailId },    // `try r` on a Result value
    // compile time
    ConstIf { cond: ConstRef, then: BlockId, els: Option<ExprId> },   // both arms typed
    ConstMatch { scrutinee: ConstRef, arms: ListRange<ArmId> },
    Quote { fragment: QuoteId, holes: ListRange<ExprId> },            // meta.Expr[T] for quote(e), meta.Code for item,
                                                                      //   member and arm quotes (M4, D-57, D-172; §7.11)
    // concurrency
    Scope { handle: Option<LocalId>, body: BlockId },
    Spawn { scope: ScopeRef, task: ExprId },      // `task` is a Call or a Lambda; type Task[T, E]
}

pub struct HirArg { pub expr: ExprId, pub mode: ArgMode }
pub enum ArgMode { Look, LookCopy, Change, Reborrow, Take, TakeCopy }
pub enum AllocArg { None, Forwarded(LocalId), Explicit(ExprId),
                    Adapted(ExprId) }   // a reporting allocator passed to an untyped slot; S5 wraps it in
                                        //   mem.Aborting (L15 member `aborting`, D-210, 16 §3.2)
pub struct FieldInit { pub field: FieldIdx, pub value: ExprId }
pub enum Access { Shared, Exclusive }
pub enum MatchMode { Look, Change, Take }

pub enum Callee {
    Fn { item: ItemId, args: GenArgsId },                     // free function or static member
    Method { item: ItemId, args: GenArgsId, recv: RecvMode }, // inherent; receiver = args[0]
    Iface { iface: ItemId, member: Symbol, self_ty: TypeId,   // static dispatch through a bound
            args: GenArgsId, recv: RecvMode },                //   or a resolved conformance
    Dyn { iface: ItemId, member: Symbol, recv: RecvMode },    // through `any I`
    Value { callee: ExprId },                                 // a function value (rule F)
}
pub enum RecvMode { Look, Change, Take, Static }

pub enum Coercion {
    NeverToAny,             // C1
    WrapSome,               // C2: T → ?T at a coercion site
    StaticToView,           // C3: static str → str
    ToAny { conf: ConfRef },// C4: concrete → view/change any I
    ArrayToList,            // C5: array literal → a `ListLiteral` container (L13); uses the allocator
    LambdaToFn,             // C6: lambda → expected function type (capture kinds checked)
    Downgrade,              // C7: change T → view T, change T[] → T[]
    BoxToAny { conf: ConfRef }, // C8: Box[T] → Box[any I]
}
pub enum Conversion { IntToInt, IntToFloat, FloatToInt, FloatToFloat }   // all checked; trap on loss

pub struct HirArm { pub pat: PatId, pub guard: Option<ExprId>, pub body: ExprId }
pub enum HirPat {
    Wild,
    Bind { local: LocalId, mode: BindMode, sub: Option<PatId> },
    Lit(Lit),
    Range { lo: Lit, hi: Lit, inclusive: bool },
    Case { enum_ty: TypeId, case: CaseIdx, payload: ListRange<PatId> },   // positional, reordered from names
    Tuple(ListRange<PatId>),
    Or(ListRange<PatId>),
    TypeTest { ty: TypeId, bind: Option<LocalId> },   // catch arm `e: io.IoError`
}
pub enum BindMode { Copy, View, Change, Move }       // from the match mode and the binding's type

pub struct HirLambda {
    pub params: IdxRange<LocalId>, pub body: BlockId, pub fn_ty: TypeId,
    pub captures: ListRange<Capture>, pub owned: bool,   // `take (x) => …`
    pub fails: ErrorSetId,                               // inferred from the body (05 §5.5)
    pub env_alloc: Option<LocalId>,  // owned lambda whose environment may exceed four words: the in-scope
                                     //   `in` allocator that boxes it (D-201, D-222); lowering passes it as
                                     //   `env_alloc` (05 §7.10); None when the environment fits inline
}
pub struct Capture { pub outer: LocalId, pub inner: LocalId, pub mode: CaptureMode }
pub enum CaptureMode { Copy, Look, Change, Move }

pub struct HirLoop { pub kind: LoopSource }      // for diagnostics only: Infinite, While, ForIter, ForCursor
pub struct FailSite { pub set: ErrorSetId, pub handling: FailHandling }
pub enum FailHandling { Unmarked, Propagate, Caught(ExprId), Attempted(ExprId), Raise, Residual(FailHandlingResidual) }
pub enum FailHandlingResidual { Unmarked, Propagate }
pub struct HirStatic { pub ty: TypeId, pub bytes: Box<[u8]> }   // canonical encoding; no positions
pub enum ScopeRef { Lexical(ExprId) }            // the enclosing Scope node
```

Notes on the node list:
- **Places** are `Local`, `Field`, `TupleField`, `Index`, `Slice` and `Deref`
  over a place. The HIR validator checks that `Assign.place`, `Move.place` and
  `Borrow.place` are places.
- **Operators.** `Binary`/`Unary` exist only for built-in scalar types and
  slices/text comparisons defined by the language. On any other type an
  operator resolves through its lang-item interface (`+` to `Add`, `==` to
  `Eq`, `<` to `Ordered`, `[]` to `Index`) and becomes a `Call` with
  `Callee::Iface`.
- **Arguments** are in **declaration order** in `Call.args`. When named
  arguments appear out of declaration order, S4 binds each to a
  `Temp(NamedArgOrder)` local in source order first, so evaluation order is
  the source order and `args` are plain locals.
- **Failure sites.** Every call whose callee's error set (after substitution)
  is non-empty gets a `FailSite`. S4 records the handling it sees; it does not
  judge completeness (§7.5, error split).

### 4.3 Side tables and products

| Table | Content | In the semantic key? |
| --- | --- | --- |
| `expr_ty`, `pat_ty` | type of every expression and pattern | yes (part of `HirBody`) |
| `HirSpans` | for every `ExprId`, `PatId`, `StmtId`, `LocalId`: a **token-relative** span (`AnchoredRange`, D-67), which stays correct across trivia edits | no; a separate product read only by diagnostics, tools and debug info |
| `ReadSet` | §3.4 | completes the S4 key; not part of the HIR hash |
| `props_digest` | hash of the sorted `(StableItemKey, props hash)` of every nominal type occurring in `expr_ty`, `pat_ty` or a local's type | yes |

The **HIR hash** is a stable hash over the node arrays in index order, with
`TypeId`s replaced by their `StableTypeKey`s and `ItemId`s by
`StableItemKey`s. It is the S5 key (00 §3).

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-TYP-1 | **Fully typed.** Every `ExprId` and `PatId` has a type in its side table; no `TypeKind::Infer` or `TypeKind::Error` occurs in an accepted `HirBody`. | HIR validator (debug builds and tests) on every corpus body |
| INV-TYP-2 | **No unresolved names.** Every path is a `LocalId`, an `ItemId` with explicit `GenArgsId`, a member index or a `Callee`. | Validator; fuzzing |
| INV-TYP-3 | **Explicit generic arguments** on every `Callee`, `ItemValue`, `Adt` and `Spawn`. | Validator |
| INV-TYP-4 | **Explicit coercions.** At every parent-child edge, the child's type equals the type the parent expects, except under `Coerce`, `Convert` and the documented operand types of `Binary`/`Unary`. | Validator: a type-equality pass over all edges |
| INV-TYP-5 | **Explicit modes.** Every argument, receiver, pattern binding and capture carries its mode; `Move` and `Borrow` mark every value-producing ownership operation not implied by an argument mode. | Validator; corpus `modes/` |
| INV-TYP-6 | **Explicit temporaries and evaluation order.** Operands are evaluated in the order of their position in the node's operand list; reordering (named arguments, `with`, format holes) goes through `Temp` locals. | Differential test: interpreter on HIR-derived MIR vs. a source-order reference on the corpus |
| INV-TYP-7 | **Sugar-free.** No node represents `for`, `?.`, `??`, `!`, `is`, `$"…"`, `try for`, `with` or named arguments. | The enum itself (no such variants); review checklist |
| INV-TYP-8 | **No positions in semantic data.** `HirBody` contains no `Span`, line, column or file offset; spans live in `HirSpans`. | E1: a whitespace or line-insertion edit re-checks 0 bodies and produces identical HIR hashes |
| INV-TYP-9 | **Every `Match` is exhaustive** and has no unreachable arm. | Exhaustiveness checker; corpus `match/` |
| INV-TYP-10 | **Read-set completeness.** Every fact from outside the body that influenced the HIR or a diagnostic is in the `ReadSet`, including absent lookups. | Key-completeness test (INV-X-2): for each recorded or unrecorded input, mutate it and check that the key changes iff the output can |
| INV-TYP-11 | **Body isolation.** S4 of a body reads no other body's HIR, MIR or syntax; its only cross-body input is S7 results. | Query-dependency instrumentation (INV-X-5) |
| INV-TYP-12 | **Checked once.** A generic body is checked once; S8 never calls `check`; no type error is produced at instantiation. | Counter `check.bodies` independent of instance count on the "diamond with generics" shape |
| INV-TYP-13 | **Props reach downstream keys.** `props_digest` covers every nominal type occurring in the body's types; S5 copies it into the MIR product and S6 keys include it, so an E5b property flip re-runs S6 even when the HIR is otherwise unchanged. | E5b counter test on a body whose HIR does not change |
| INV-TYP-14 | **Determinism.** HIR, its hash and diagnostics are identical across runs and thread counts; no `TypeId`/`ItemId` value enters a hash. | Double-run and randomized-thread tests (INV-X-1); a test with a shuffled interner seed |
| INV-TYP-15 | **One producer.** Only `check` constructs `HirBody` (private constructor); analyses never re-derive expression types. | Rust privacy; architecture test (INV-X-3) |
| INV-TYP-16 | **No catch-all** over `HirExpr`, `HirStmt`, `HirPat`, `Callee`, `Coercion` or `TypeKind` in any consumer. | Source lint (INV-X-4) |
| INV-TYP-17 | **Kinds respected at coercions.** C6 rejects a `take` function type with a borrowed capture and a non-`local` type with a `local` capture; C4 rejects a non-dyn-compatible interface. | Corpus `lambdas/`, `any/`; lattice axis "view producer: lambda" |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-TYP-1 | Type every expression form of 03 and the chapters' examples | Reference-example test: every code block of 03 that is complete compiles to HIR (or fails with its documented error) |
| REQ-TYP-2 | Local inference with literal defaulting, no search | Corpus `infer/`; a fuzz test asserting no inference step count grows super-linearly in body size |
| REQ-TYP-3 | Checked generics with bounds, `Owned`, `Shareable`, `requires` | Corpus `generics/` with one negative case per bound kind |
| REQ-TYP-4 | Method resolution and `any I` with both modes | Corpus `interfaces/`, `any/` |
| REQ-TYP-5 | Error typing per §7.5 | Corpus `errors-typing/`: HIR-shape assertions for `FailSite` handling, recorded catch arms and `ImplicitDiscard` (the codes themselves are tested by 07, D-63); ZK0422 cases |
| REQ-TYP-6 | Desugarings per §7.6 | Corpus `desugar/` with an HIR-shape assertion per form (`zaken query hir` JSON, structural, not textual goldens) |
| REQ-TYP-7 | Complete read sets | INV-TYP-10 key-completeness test |
| REQ-TYP-8 (perf) | **S4 throughput** ≥ 125K lines/s per core | **E**: S4 is ≤ 40% of the T1 front-end budget (50K lines/s/core for parse through borrow check). Benchmark shapes at 100K lines; `--timings` |
| REQ-TYP-9 (perf) | **Linear in body size**: the 10,000-statement pathology fixture checks in ≤ 2× the per-statement time of a 100-statement body | Pathology benchmark (12 §12.6) |
| REQ-TYP-10 (perf) | **Allocation**: ≤ 8 heap allocations per body below 1,000 nodes (arenas reused per worker thread) | Allocation counter; 10% regression gate |
| REQ-TYP-11 (perf) | **HIR size**: `HirExpr` ≤ 24 bytes; total HIR ≤ 64 bytes per expression including side tables | Static assertion; memory counter on the suite |
| REQ-TYP-12 (perf) | **Edit invariants**: E0/E1 re-check 0 bodies; E2 re-checks 1; E6 re-checks ≤ the bodies whose read set contains the item | Work counters `check.bodies` (INV-X-11) |
| REQ-TYP-13 (perf) | **Keystroke**: re-checking one edited body and publishing diagnostics fits T11 (≤ 100 ms p95) | Daemon benchmark at M6 |
| REQ-TYP-14 (perf) | Deep generic chains (`chained-generic-8000`) check in time linear in chain length | Pathology benchmark |

## 7. Algorithms

The checking rules (§7.1–§7.8) are the algorithm S4 runs; §7.9 lists the
implementation algorithms with their complexity and rejected alternatives.


### 7.1 Inference

1. **Bidirectional.** `check(expr, expected)` pushes an expected type into
   lambdas, literals, `.Case` shorthand, `none`, array literals and `$"…"`;
   `synth(expr)` produces a type bottom-up. Inference variables are local to
   one body; nothing escapes into a signature.
2. **No overloading.** A name resolves to one declaration; a method name on a
   type resolves to one member (§7.3). Inference never searches.
3. **Literal defaulting.** An integer literal takes the expected integer type
   and defaults to `int`; a float literal to `f64`; an array literal `[1, 2,
   3]` to `int[3]` unless a `List` is expected (C5). A literal that does not fit
   its type is an error (`300` as `u8`). Defaulting happens at the end of the
   statement, or earlier when a method is called on the literal (`2.Seconds()`
   resolves `2` to `int` first). A string literal is `static str`, except where
   `fmt.Text` is expected, where it is typed `fmt.Text` (D-39), so
   `io.Print("hi\n")` needs neither overloading nor a conversion.
4. **Generic arguments at calls** are inferred by unifying parameter types with
   argument types, then the result type with the expected type. Arguments
   that remain unknown are an error asking for explicit `[…]`.
5. **Lambda parameter types** come from the expected function type; without
   one they must be annotated.
6. **`let` types** come from the initializer unless annotated.
7. Unification is union-find over `InferVar`s: O(n α(n)).

### 7.2 Coercions (the complete list)

Coercions apply only at **coercion sites**: an argument, a `let` with an
annotation, a `return` value, a field initializer, an array element, an arm
of an `if`/`match` with a known expected type, and the right side of an
assignment. Each produces an explicit `Coerce` node; nothing else is implicit.

| ID | Coercion | Rule |
| --- | --- | --- |
| C1 | `Never` → any type | Always |
| C2 | `T` → `?T` | Expected type is `?T` and the actual is `T` (03 §3.6 `return … { self.words[i].AsStr() } else { none }`) |
| C3 | `static V` → `V` | Static views to ordinary views |
| C4 | concrete `T` → `view any I` / `change any I` | `T: I` found (recorded); `I` dyn-compatible; for `change`, the source is a `change` place or argument |
| C5 | array literal → `List[T]` | Expected type is a `List` instance (03 §3.14); needs an `in` allocator in scope |
| C6 | lambda → function type | Captures fit the mode: `take` types need all captures owned; non-`local` types need no `local` capture; a lambda that changes a capture fits only `change (A) => R`, and a non-mutating lambda fits `(A) => R` or `change (A) => R` (D-168) |
| C7 | `change T` → `view T`, `change T[]` → `T[]` | Look downgrade (04 §4.4) |
| C8 | `Box[T]` → `Box[any I]` | `T: I` found (recorded), `T: Owned`, `I` dyn-compatible; the box is moved |

Conversions between numeric types are never coercions: `i32(x)` is `Convert`
(checked, traps); `x.Truncate[u8]()` is an ordinary Std method.

### 7.3 Member and interface method resolution

For `x.M(…)` with `x: T` (after `Deref` through `view T`/`change T`):
1. **Inherent members** of `T`'s head type (its declaration and all `extend T`
   blocks of its module). Found → `Callee::Method`. The lookup is recorded,
   found or absent.
2. Otherwise, if `T` is a type parameter: the methods of its bounds and their
   required interfaces. Exactly one → `Callee::Iface`.
3. Otherwise, the interfaces with a **visible** conformance for `T` (03 §4.5)
   that declare `M`. The candidate set is computed from the interfaces that
   declare a member named `M`: the merged owners of the `N\0M` entries of the
   module and of every module it imports transitively (03 §4.7, `N` entries),
   recorded as one `MemberIndex { name: M }` read; each candidate is then
   checked by a recorded conformance lookup. Exactly one → `Callee::Iface`.
4. If `T` is `any I`: the members of `I` and its required interfaces →
   `Callee::Dyn`. A `view any I` dispatches only `Look` receivers; `change any
   I` dispatches `Look` and `Change`; `take self` and static members are never
   dispatchable.
5. Two or more candidates at step 2 or 3 is an ambiguity error (**ZK0330**).
   The fix is the qualified call form `I.M(x, …)`, which is ordinary path
   syntax (an interface member used as a function with the receiver first)
   (D-41). Because an added interface member can create this error in code
   that compiled before, `zaken api diff` classifies it as potentially breaking
   (03 §4.7, D-160).
6. **Static members** `T.Zero()` with `T` a parameter or a concrete type
   resolve through the same steps without a receiver.

**Receiver modes** are implicit at the call (03 §3.3): S4 takes a
`Look`/`Change`/`Take` access of the receiver place as the signature says, and
reports an error if the place does not allow it (a `change self` method on a
`let` binding, a `take self` method on a borrowed place).

**Call-site markers.** `change`/`take` on an argument must match the
parameter's mode exactly; a mismatch is an error with a machine-applicable
fix. `take` on a Copy value is `TakeCopy` (03 §3.5 rule 2). A look argument of
a Copy type is `LookCopy`. A `change T` value passed to a `change` parameter is
`Reborrow` (a move-only view is not consumed by the call).

### 7.4 Checked generics

**The promise, stated exactly (D-157).** A generic body is type-checked once,
at its definition, and **instantiation produces no new typing error**. Two
kinds of check are not per-instance typing and are stated separately, as Buk
does (`F:\Buk\language\generics-interfaces.md:66-73`, SEM095):
- **application obligations** (items 2–5 and 9) are checked where a generic is
  applied, against the arguments written or inferred there, by the S4 run of
  the *caller*, before any instance exists;
- **per-instance work** is exactly the table in §7.4.1. Nothing outside that
  table may be computed or checked per instance; [09-codegen](09-codegen.md)
  cites the table.

1. A generic body is checked **once**, with each type parameter as
   `TypeKind::Param`. It may use only the operations its bounds provide and the
   structural operations every type has: move, look access, `change` access,
   drop (06 §6.2). An associated projection `P.X` has only the properties the
   interface's bounds on `X` give (03 §4.4 rule 9, D-158).
2. **Obligations.** Each call to a generic item creates obligations `A: I` for
   its bounds after substitution. Each is discharged by a parameter bound in
   scope or by a recorded conformance lookup, with blanket heads matched
   one-way. Nested obligations terminate by the measure of 03 §4.5 item 6, with
   a step budget instead of a depth limit (ZK0223).
3. **Built-in bounds.** `T: Owned` is discharged by `instance_props(...)`
   kind ≠ View, or by an `Owned` bound in scope; `T: Shareable` by `local =
   false` or a `Shareable` bound; `T: NoDrop` by `needs_drop = false` or a
   `NoDrop` bound (D-54). All three are pure property checks, not conformance
   lookups. `Copy` is a lang-item bound with the same treatment.
4. **Must-finish arguments.** Instantiating any generic other than `Option` and
   `Result` with a must-finish type is an error (04 §4.5); S4 reports it
   (**ZK0422**, D-87) at every generic use in the body, through the pure
   function `props::check_must_finish_args` that S3 also calls for
   declarations.
5. **`requires` predicates.** At a call with concrete constant arguments S4
   demands the predicate's evaluation (`EvalEnv`, recorded) and rejects
   `false`. In a generic body whose arguments are still parameters, the
   callee's predicate must be implied: S4 requires the caller to state the
   same predicate (syntactic equality after substitution) and otherwise
   reports an error. No solver is used. A concrete constant argument that the
   callee's **signature** uses as an array length must be ≥ 0 (ZK0342).
6. **`const if` in generic bodies** may test only bounds, `const` parameters,
   `build.Target` and `build.Options` (08 §8.3). Every arm is type-checked; in a
   non-generic body the condition is evaluated in S4 (recorded) but both arms
   remain in the HIR and only S5 drops the unchosen one. Arms are checked
   against the interfaces of every supported target (D-Q11): a name absent on a
   supported target is an error.
7. **Instantiation never type-checks.** S8 substitutes; it never calls `check`
   (INV-TYP-12).
8. **Instantiation terminates by structure (D-156).** There is no depth limit.
   A generic body records its generic applications (`CheckedBody.generic_uses`,
   with the arguments over its own parameters). The per-module product
   `GenericRecursion(m)` (01 §4.2) builds the instantiation graph of the
   module's generic items, extended with the summaries of upstream generic
   items they reach (read from their `inline` entries) and with the
   conformances visible in `m` for calls dispatched through a bound. Each edge
   maps every callee parameter to a copy of a caller parameter, to a term
   that strictly contains one, or to a closed term. A cycle through at least
   one growing edge is Buk's growing-argument recursion
   (`F:\Buk\language\generics-interfaces.md:32-46`) and is **ZK0340** at the
   use site that closes it: it has no finite instantiation. A cycle is checked
   in the downstream-most module among its members, the only module that sees
   all of its edges, so it is checked exactly once. Type definitions get the
   same check in S3 (03 §4.4 rule 8). Finite but explosive instantiation is
   caught by `mono`'s build budgets (§7.4.1, IW-7). The algorithm is the
   expansive-cycle test on the product graph of (item, parameter): O(edges ×
   parameters).

   ```zaken
   // corpus: reject ZK0340
   struct Wrap[T] { v: T }

   func Nest[T](take x: T, depth: int): int {
       if depth == 0 { return 0 }
       let w = Wrap[T] { v: take x }
       return Nest[Wrap[T]](take w, depth - 1)     // T ↦ Wrap[T]: a growing cycle, no finite instance set
   }
   ```

   ```zaken
   // corpus: parse
   // The generated case generics/budget/fan24 expects ZK0801. Fan0 … Fan24 follow this pattern;
   // there is no cycle, so ZK0340 does not apply, but Fan24 has 2^24 instances and the
   // instance budget (2^20) rejects the build at the first user application, Main's call.
   func Fan0[T: Copy](x: T) { Fan1[(T, int)]((x, 0)); Fan1[(T, bool)]((x, true)) }
   func Fan1[T: Copy](x: T) { Fan2[(T, int)]((x, 0)); Fan2[(T, bool)]((x, true)) }
   func Fan24[T: Copy](x: T) { }
   export func Main() { Fan0[int](1) }
   ```

   The deep finite chain accepted: a generated chain `Step0[T]` → `Step1[T]` →
   … → `Step7999[T]` (Buk's `chained-generic-8000` pathology fixture, 12
   §12.6) has no cycle and 8,000 instances per argument; it compiles in time
   linear in its length (REQ-TYP-14), where a depth limit of 64 would have
   rejected it.
9. **Constant parameters (D-155).** A constant parameter has an integer,
   `bool` or `rune` type (ZK0342 otherwise). A constant argument is a literal,
   a signature-grade named constant (D-150) or a constant parameter in scope,
   forwarded unchanged: `Matrix[R, K]` is legal, `T[N + M]` and `Dot[N * 2]`
   are **ZK0341**. Two constant arguments are equal iff their `ConstEnc` bytes
   are equal, so instance identity needs no evaluation of expressions over
   parameters.
10. **Default type arguments (D-105)** are already substituted when S4 sees a
    type (§4.1 decision 5). In an inferred position, inference never uses a
    default.

#### 7.4.1 The per-instance work table (exhaustive)

| ID | Per-instance work | Producer | Can it reject a program? | Why this is not a per-instance typing error |
| --- | --- | --- | --- | --- |
| IW-1 | Instance properties: kind, Copy, `local`, needs-drop, must-finish, `drop_uses_loans`, `drop_noalloc`, `drop_no_panic` | `props::instance_props`, cached by S8 | No | A pure function of declared facts and the arguments (03 §4.4). Generic code reaches these properties only through bounds, which are application obligations |
| IW-2 | Layout: size, alignment, offsets, niche | `zaken_sema::layout` (D-56) | Only by a capacity limit: an instance whose size exceeds the target's object-size limit, or an array whose length is negative because only the body used the parameter as a length (ZK0802-class capacity error at the first user application) | A capacity limit, like a stack-size limit; the signature-visible length case is an application obligation (item 5) |
| IW-3 | Type-function evaluation for `$(F(T))` fields and projections | S8 through S7 | Yes: the evaluation fails, exceeds its budget, or returns a type that violates the function's declared `requires result:` bounds (ZK06xx, INT block) | Generic code was checked against the declared result bounds; the evaluation is compile-time code run per (function, argument) key (08 §8.4), and D-Q13 keeps reflection out of generic bodies |
| IW-4 | Drop glue, vtables, the `Drop` and conformance method instances | S8 `mono`, S9 | No | Code generation |
| IW-5 | ABI lowering, including the by-value or by-reference choice of `Passing::ByValue` parameters by size | S9 `abi` | No | Code generation (R10 decides only the `ByRef` cases, at the signature) |
| IW-6 | The `@may_dangle` exemption per instance (`drop_uses_loans`) | `instance_props` | No: the drop-check runs in the concrete caller's body (S6), which sees concrete types | Generic bodies are never drop-checked per instance |
| IW-7 | Build budgets: at most 2^20 instances per build and 2^16 type nodes per type argument (**U**, D-156) | S8 `mono` | Yes: ZK0801, at the first user application in the chain, with the counts | A budget, like a compile-time step budget, not a typing rule |

No other per-instance check exists. In particular, `NoDrop` for arena elements
is a bound (D-54), associated-type bounds are checked at the conformance
(D-158), and the growing-cycle rule is checked at the definition (item 8).

### 7.5 Error handling: what S4 owns

00 §5 gives `try` completeness and error-set flow to `analysis::errors` (S6).
S4 owns only typing, so each rule has one producer:

| Rule | S4 (this document) | S6 `analysis::errors` / `musfinish` |
| --- | --- | --- |
| R1 sets declared | Lambda error sets inferred from the lambda body (05 §5.5); `fails E` with `E` a parameter is substituted at calls | Signature sets are S3 |
| R2 `try` propagates | Records `FailSite.handling = Propagate` and the callee's set | **ZK0416** missing `try`, **ZK0418** member not in the caller's set |
| R3 `catch` | Types arms against the failure set: case patterns, `TypeTest` patterns, wildcard; records each arm and the members it can match; computes the residual set of a partial `catch` | **ZK0417** (an arm that can never match); completeness of the residual (ZK0416); **ZK0419** wildcard swallowing `Cancelled` |
| R4 context | Types `fail .Variant(…, cause: e)` as an enum constructor | — |
| R5 `attempt` | `Attempt` has type `Result[T, E]`; `try r` on a `Result` is `TryResult` | Flow of `TryResult`'s set |
| R6 `fail` | `fail e` has type `Never`; `cond ?? fail e` types through `??` | Membership of `e`'s type in the set (ZK0418) |
| R7 discards | Emits `HirStmt::ImplicitDiscard` for an expression statement of a type other than `void`/`Never` without `_ =`, except `spawn` statements (07 §7.2) | **ZK0421**, from the `DiscardTemp` marker that lowering makes of it (05) |
| `defer` | The deferred expression may contain no `try` that propagates out of it (structural error); its residual set is recorded | That the deferred expression's set is empty after handling |
| must-finish | **ZK0422**: a must-finish type as a generic argument (§7.4 item 4, D-87) | **ZK0420** not finished; **ZK0423** captured by a non-spawn lambda |
| projections | `fails A.Failure` (an associated-type projection, like `Iterator`'s `fails Error`) is admitted in a signature and substituted at each call; a member that substitutes to `Never` leaves the set. A `catch` arm matches an abstract member through a type-test arm (`e: A.Failure`) or a wildcard | `try` on a call whose substituted set is empty is accepted; `zaken lint` notes it (D-211) |

### 7.6 Desugarings (HIR output for each)

Each desugaring is fixed; MIR sees only the node list of §4.2.

1. **`for x in e { B }`** where `e: E`:
   - If `E: Iterator` (a recorded conformance lookup): `let it = e`
     (`Temp(IterState)`, moved if owned, otherwise the value itself) and
     `Loop { body: { match Iterator.Next(change it) { .Some(x) => B; none =>
     break } } }`. The `Next` call has a `FailSite` with handling `Unmarked`
     unless `try for`.
   - Else if `E: Cursor`: the same with `Cursor.Next`. A type that is both
     uses `Iterator` (D-44).
   - `T[]`, `change T[]`, `str` and `Range` conform to `Iterator` through Std
     conformances (Std owns `Iterator`, so the orphan rule allows them); the
     loop iterates a copy of the view (`change T[]` is reborrowed). A place of
     type `T[N]` is first borrowed as `T[]` (`Borrow` + C7-style view), so
     `for x in arr` needs no extra lang item.
   - Both protocols present is impossible to resolve silently: the
     `Iterator` conformance wins, because a type that implements both must
     state that `Cursor` items borrow it, and `Iterator`'s `like(self)` items
     are strictly more usable. The choice is recorded.
   - `for i, x in e` binds a tuple pattern over `Item = (int, T)`.
2. **`for cond { B }`** → `Loop { if cond { B } else { break } }`; **`for { B }`**
   → `Loop { B }`.
3. **`try for x in e { B }`** → as (1) with the `Next` call's handling
   `Propagate`.
4. **`a ?? b`** → `Match { a (Temp Scrutinee) ; .Some(v) => v ; none => b }`
   with `b` checked against `T` (it may be `Never`: `fail`, `return`).
5. **`a?.b`** (chains flatten) → `Match { a ; .Some(v) => WrapSome(v.b) ;
   none => none }`; if `v.b` is itself `?U` the result is `?U`, not `??U`.
6. **`a!`** → `Match { a ; .Some(v) => v ; none => Call(panic intrinsic, static message) }`.
7. **`if e is P { A } else { B }`** → `Match { e ; P => A ; _ => B }`. An `is`
   in a top-level `and` chain of an `if` condition nests: `if e is P and c
   { A } else { B }` → `Match { e ; P if c => A ; _ => B }` (bindings of `P`
   are visible in `c` and `A`). Elsewhere `e is P` is a `bool` match without
   bindings.
8. **`try call`** → the call's `FailSite.handling = Propagate`. **`try (call
   catch { … })`** → `Catch` whose residual handling is `Propagate`.
9. **`call catch e => x`** → `Catch` with one arm `Bind(e) => x`.
10. **`$"…{h1}…{h2,7}…{h3:.2}"`**, expected or synthesized type `fmt.Text`:
    - Parse holes; resolve each hole expression; require `T: Display`
      (recorded); parse the alignment and spec; validate the spec against the
      hole type's `Display` conformance's associated constant `Specs` (a
      recorded constant-value read). Errors are **ZK0610**.
    - Build the static plan: a `Static` entry whose bytes are the canonical
      encoding of the lang-item plan type (literal pieces, argument index,
      width, spec), with no positions.
    - Bind a `Temp(FmtArgs)` local of type `(view any Display)[n]`, initialized
      by an `ArrayLit` of `Coerce(ToAny)` over each hole (each hole a look
      borrow). **The temporary's scope is the innermost enclosing block**, not
      the statement, so `let line: fmt.Text = $"…"` stays valid for the rest of
      the block (03 §3.8, D-45); returning the value beyond the block is rejected by
      the borrow checker because it views locals.
    - The value is `Call { Fn: lang fmt_text_new, args: [Static(plan),
      Coerce(Slice of the temp)] }`: one non-generic call, no instance per
      format string (08 §8.6a, D-Q12).
11. **`take p with { f: v, … }`** → `let base = Move(p)` (`Temp(WithBase)`), then
    `StructLit` with the listed fields from their values and every other field
    `Move(Field(base, f))`. The type must be a struct whose fields are all
    visible here and that has no `Drop` conformance (partial moves out of a
    `Drop` type are forbidden, 04 §4.4). **`p with { … }`** requires `p`'s type
    Copy and uses copies.
12. **Named arguments** → declaration-order `args` via `Temp(NamedArgOrder)`
    locals when out of order (§4.2). There are no default parameter values:
    every parameter is passed, positionally or by name (D-40).
13. **Enum-case shorthand** `.Case` resolves against the expected type; with no
    expected type it is an error.
14. **`0..n`** in expression position is a value of the builtin type `Range[T]`
    (D-76); in a `Slice` it is folded into `lo`/`hi`.
15. **Compound assignment** on non-scalar types (`s += t` for a user `Add`) →
    `Assign { place, Call(Iface Add, [place, t]) }`; on built-in scalars →
    `CompoundAssign`.
16. **`scope` / `spawn`** are typed, not lowered:
    - `scope { B }` has the type of `B`'s tail and fails with the union of the
      body's and the children's sets; `scope s { B }` binds `s: Scope`
      (`LocalOrigin::ScopeHandle`).
    - `spawn Call(args)` evaluates `args` in the parent and has type
      `Task[T, E]` from the callee's signature; `spawn () => { … }` takes the
      lambda's result and inferred set. `spawn` outside a lexical `scope`
      (inside a lambda, the lambda's enclosing scope) is an error. The instance
      `Task[T, E]` must satisfy `T: Shareable` and `E: Owned + Shareable`
      (D-132): spawning a function that returns a `local` value is a bound
      error at the spawn site.
    - `s.Spawn(f)` is an ordinary method call; its `take () => void` and
      `fails Never` requirements are the signature's (D-33).
    - Which places a child may borrow is BCK's R27 (D-69); `Shareable` of
      captures is `analysis::tasks` (07-analyses). Neither is checked here.

### 7.7 Lambdas and capture inference

After the lambda body is typed, one pass over it computes each captured
local's mode: `Copy` for a Copy value that the body does not change; `Look`
if only read; `Change` if changed (including a changed Copy value); `Move` if
the body writes `take x`, or for every capture of a `take (x) => …` lambda. The
lambda's function type is `change (A) => R` iff any capture is `Change`;
`local` iff any captured type is `local`. A function type written in a
signature (`(A) => R`, `change (A) => R`, `take (A) => R`) is non-`local`, so a
`local` lambda never coerces to a parameter of that type (R24, ZK0132);
`task.Blocking`, `task.WithStack` and `task.Enter` rely on this as their
crossing rule (D-133). A non-mutating lambda also coerces to a
`change (A) => R` parameter (C6, D-168): exclusive call access is stronger
than look access, so this is sound, and it lets `task.Within(d, () =>
conn.Read(change buf))` take `f: change () => T fails E`. The lambda's type is
`take` iff written `take` (and then
every capture must be owned: C6). In 1.0 a `take` lambda may not mutate its
captures, and a mutating lambda fits only a `change (A) => R` parameter
(D-51). Its kind is the join of its captures' kinds (04 §4.5). The lambda's error set is the union of the residual sets of its
body's propagating sites. A Copy capture is captured by `Look`, not by copy,
when the body takes a borrow-mode view of it, and the body is checked against
its environment as `like(self)`, so a lambda never returns a view of its own
environment (D-110, ZK0126 from BCK).

**Boxed environments (D-201, D-222).** An owned (`take`) lambda whose
environment may exceed four words records in `HirLambda.env_alloc` the `in`
allocator in scope that boxes it. That allocator's `Stored` must be owned
(static or counted class) and its `Failure` must be `Never`; otherwise the
lambda is **ZK0133**, with the fix-its "capture a view struct of four words or
fewer" and "box explicitly with `Box.New(env, in: …)`". A borrowing lambda
never allocates (D-115).

### 7.8 Other body-level checks owned by S4

- Naming convention for locals and parameters (camelCase), with a rename fix.
- Exhaustiveness of every `Match` and `ConstMatch` (usefulness algorithm,
  §7.9), with a missing-pattern witness; unreachable arms are errors.
- Patterns' binding modes from the match mode (03 §3.7): `match x` binds
  views (or copies for Copy payloads), `match change x` changeable views,
  `match take x` moves.
- `unsafe "reason" { }` with an empty or filler reason is ZK0030, reported by
  `zaken check`, not by the formatter, which stays total (D-66). S4 checks that
  the unsafe operations U1–U7 (raw-pointer dereference and arithmetic, calls of
  `unsafe func` and `extern` functions, union field reads, `static var`
  access, `mem.Bits`, D-80 and D-91) occur only inside an `Unsafe` block, and
  that user compile-time code (`BodyOwner::Const`, `RequiresPred`) contains
  none of them.
- S4 computes **no** E4 fix. The exact `from(…)` set is computed by BCK from
  the loans of the returned value and attached to ZK0114 (06 R6, D-167).

### 7.9 Implementation algorithms

1. **Bidirectional checking** with union-find inference variables: O(n α(n))
   per body. *Rejected:* Hindley–Milner across functions (06 §6.6: P3);
   constraint solving with disjunctions (Swift's exponential case, needed only
   with overloading); separate "bound tree" and "HIR" passes (Buk's 47-case
   clone).
2. **Member resolution**: hash lookups in the inherent-member table, then the
   member-name → interfaces index, then recorded conformance lookups: O(1)
   expected per call site. *Rejected:* Rust-style "trait in scope" imports (one
   more invisible rule); structural lookup (06 §6.6).
3. **Obligation discharge**: direct lookup plus one-way head matching, bounded
   by the step budget of 03 §4.5 (ZK0223), not a depth. *Rejected:* a general trait solver; coherence without overlap makes
   search unnecessary.
4. **Exhaustiveness**: Maranget's usefulness algorithm over the pattern matrix,
   with constructors from enum cases, `none`, literals (as infinite domains
   with ranges for integers and runes) and tuples. Worst case exponential in
   nesting; a budget of 10⁶ matrix rows per match yields a "match too complex"
   error instead of a hang (FAIL-TYP-6).
5. **Capture inference**: one post-pass per lambda, O(uses).
6. **HIR hashing**: one linear pass with a streaming BLAKE3 hasher over stable
   keys. *Rejected:* hashing the syntax tree only (misses read-set facts) and
   hashing `TypeId` values (session-dependent).
7. **Parallelism**: one pool task per body; no locks except the interner's
   sharded insert path. Lambdas are checked inside their enclosing body's task.

### 7.10 The `@noalloc` and `@no_panic` check (D-99, D-164, D-215)

Both facts are declared on a function or an interface member (03 §4.3
`FnAttrs`) and never inferred. S4 checks each body that declares one against
the **declared** facts of its callees, read through `SigEnv` and recorded, so
a callee's body edit never re-runs the check; editing a callee's declared
fact changes its `api` entry. The check runs once per generic body; an
instance needs no check, because every call through a bound was checked
against the bound's member (§7.4.1 has no row for it).

| ID | Rule for a body declared `@noalloc` | Code |
| --- | --- | --- |
| NA-1 | The function declares no `in` slot | ZK0263 (S3, 03 §4.3) |
| NA-2 | No call carries an `AllocArg` other than `None` | ZK0171 |
| NA-3 | No C5 array-to-container coercion, no `HirLambda` with `env_alloc`, no `Spawn` | ZK0171 |
| NA-4 | Every callee is declared `@noalloc`: `Callee::Fn` and `Method` by the item's `FnAttrs`, `Iface` by the bound's member, `Dyn` by the interface member. `Callee::Value` is rejected in 1.0 | ZK0171 |
| NA-5 | Every value the body may drop (locals, temporaries, overwritten places) has `drop_noalloc` (03 §4.4 rule 5). A type parameter has it only when bounded `Copy` or `NoDrop` | ZK0171 |

| ID | Rule for a body declared `@no_panic` | Code |
| --- | --- | --- |
| NP-1 | No `panic`, no run-time `assert`, no `!` on `none`, no other explicit panic source | ZK0172 |
| NP-2 | Every callee is declared `@no_panic` (as NA-4); an `AllocArg::Adapted` argument is a panic source, because `mem.Aborting` aborts on exhaustion (D-215) | ZK0172 |
| NP-3 | Every dropped value has `drop_no_panic` (as NA-5) | ZK0172 |
| NP-4 | Traps (overflow, bounds, division by zero, stack overflow) are not panics and are allowed: Buk's `no_panic`/`no_trap` split (`F:\Buk\language\callables.md:306-308`); 1.0 has no `no_trap` | — |

`@noalloc` means that no memory is obtained from an allocator (`Allocate`,
`Resize`, `Remap`); freeing is permitted, and `Allocator.Release` is declared
`@noalloc` in Std layer 0, so container drop glue is `drop_noalloc` (D-215).
`Drop.Drop` is not `@noalloc`. A conformance member must declare every fact
its interface member declares (ZK0116, S3, 03 §4.3); S4 then checks its body
like any other. The layer-0 members that carry the facts are listed in
[16-memory-control](16-memory-control.md) §3.7.

```zaken
// corpus: reject ZK0171, ZK0172
@noalloc
func Total(xs: int[]): int {
    var t = 0
    for x in xs { t += x }                       // accepted: an overflow trap is neither allocation nor panic
    return t
}

@noalloc
func Grow(change out: List[int]) {
    out.Push(1)                                  // ZK0171: List.Push is not @noalloc
}

@no_panic
func First(xs: int[]): int {
    return xs.Get(0)!                            // ZK0172: `!` on none panics; write `xs.Get(0) ?? 0`
}
```

### 7.11 Quotes and compile-time-only types (D-170, D-172)

- **Quotes are checked once, at the quote** (D-172), as a generic body whose
  parameters are its holes and `meta.Self`. `quote(e)` has type
  `meta.Expr[T]`, `T` the type of `e`; the item, member and arm quotes have
  type `meta.Code`. Each hole's type is its static description (the hole table
  of [08-interp-meta](08-interp-meta.md) §7.10: expression, element-list,
  statement-list (applied), type, field, name, case, binder, code and
  constant holes, with what each assumes). S4 sets `QuoteTemplate.defers`
  when a `meta.Name` is used as a reference or an expression of unknown type
  is spliced; those parts are checked when the fragment is materialized. An
  operation that needs a bound the hole's type does not carry is ZK0657; a
  quote reference to a non-exported declaration is ZK0656 (INT block, emitted
  by TYP).
- **Compile-time-only types** (D-170). A function whose declared signature
  mentions a `meta.*` handle type is compile-time-only. A run-time body that
  calls one or names such a type is ZK0627 (INT block, emitted by TYP).
- **Constructed declarations** (D-171) get their `TypeDef` from `GenDecls`
  (03 §4.3, D-178); a `@derive` head on one follows D-173 like any other.

```zaken
// corpus: reject ZK0627
import std/meta

func Main() {
    var t: ?meta.Type = none                     // ZK0627: a run-time body names a compile-time-only type
    _ = t
}
```

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-TYP-1 | A read is not recorded (an absent member, a conformance, an alias) | wrong code (stale HIR after an edit) | Key-completeness test; E6, E6b, E6c tests | Fix the `SigEnv` call; the recorder parameter makes the class rare |
| FAIL-TYP-1b | A query's answer changes while every used entry is unchanged (an edited import path, a new shadowing declaration, a new interface declaring a member name) and the query itself was not recorded | wrong code (stale resolution reused by red-green) | Key-completeness test over `Name`, `Import` and `MemberIndex` mutations | Record the query (§3.4 principle); regression test |
| FAIL-TYP-2 | A coercion is applied implicitly without a `Coerce` node | wrong code (MIR sees mismatched types) | Validator edge check (INV-TYP-4) | Internal error in debug; regression test |
| FAIL-TYP-3 | Wrong capture mode (look where change was needed; Copy where the lambda mutates) | wrong code (data race or lost write) | Lattice axis "view producer: lambda"; oracle; corpus `lambdas/` | Soundness-core review of `check::lambda` |
| FAIL-TYP-4 | Wrong `any I` mode: a `view any I` dispatches a `change` method (06 N6) | wrong code (aliasing) | Corpus `any/`; oracle | Same |
| FAIL-TYP-5 | Temporary scope too short or too long (`$"…"` arguments, call-result places) | false rejection (too short) or retained borrows (too long) | Corpus `desugar/fmt`, `temps/` | Fix the scope rule in §7.6 |
| FAIL-TYP-6 | Exhaustiveness blow-up on nested patterns | performance cliff | Row budget | "match too complex" diagnostic |
| FAIL-TYP-7 | Inference variables leak (unsolved at body end) | internal error | Validator (INV-TYP-1) | Error "type annotations needed" with the site; never a panic |
| FAIL-TYP-8 | `props_digest` omits a type, so S6 stays stale after E5b | wrong code | E5b test (INV-TYP-13) | Fix digest collection |
| FAIL-TYP-9 | Generic body depends on an instance fact (`const if` reflecting on `T`) | false acceptance → per-instance errors | `const if` condition checker; INV-TYP-12 counter | Diagnostic at the condition |
| FAIL-TYP-10 | Interner contention under 16+ workers | performance cliff | Lock-wait counter in `--timings` | Increase shards; per-worker caches of recent lookups |
| FAIL-TYP-11 | A desugaring disagrees with the chapter text (for example, which protocol wins in `for`) | false rejection or surprising semantics | Reference-example test | Amend this document first, then the code |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-TYP-M0-1 | M0 | `zaken_sema::{ty, hir}` skeletons with the HIR enums of §4.2 compiled, size assertions, private constructors registered in the architecture test | Builds; INV-TYP-15/16 lint active |
| DEL-TYP-M1-1 | M1 | A mapping table from every Zaken-0 construct to HIR nodes, reviewed with the BCK owner, so the prototype's toy IR and the HIR agree on modes, captures and temporaries | Table complete; every H1–H23 program has an HIR sketch |
| DEL-TYP-M2-1 | M2 | Type interner and `TypeKind`; S4 for statements, expressions, patterns, coercions C1–C4, C6, C7; inference and defaulting | REQ-TYP-1/2; INV-TYP-1..9, 14 |
| DEL-TYP-M2-2 | M2 | Checked generics, obligations, `Owned`/`Shareable`, `requires`, `const if` | REQ-TYP-3; INV-TYP-12 |
| DEL-TYP-M2-3 | M2 | Member resolution, `any I`, dyn-compatibility | REQ-TYP-4; INV-TYP-17 |
| DEL-TYP-M2-4 | M2 | Desugarings 1–9 and 11–16 of §7.6; error typing of §7.5 | REQ-TYP-5/6 |
| DEL-TYP-M2-5 | M2 | `ReadRecorder`, `ReadSet`, HIR hash, `props_digest`, `HirSpans` | REQ-TYP-7; INV-TYP-8/10/13; E0, E1, E2, E6 invariants |
| DEL-TYP-M3-1 | M3 | `FailSite` data consumed by `analysis::errors`; capture and mode data consumed by the borrow and task analyses; fixes from lattice findings | Lattice axes route, holder, view producer pass with the oracle; T1–T3 (gate) |
| DEL-TYP-M4-1 | M4 | `$"…"` (desugaring 10) against Std's `fmt`; C5 array-to-`List`; C8 `Box[any I]`; derived conformance bodies checked like handwritten code | Corpus `desugar/fmt` incl. ZK0610 cases; `derive/` corpus; flagship 1 compiles |
| DEL-TYP-M5-1 | M5 | `Quote` nodes and splice checking; type-function projections in generic types; `ConstMatch` | Corpus `meta/`; E11, E13 invariants |
| DEL-TYP-M6-1 | M6 | Query APIs over HIR and spans for LSP/MCP (type at position, resolved callee, captures) | T11/T12 (gate) |
| DEL-TYP-M7-1 | M7 | HIR v1 frozen; the mechanized Zaken-0 proof's typing judgment mapped to §5 rules | Mapping reviewed; no unmapped rule |

## 10. Tests

**Corpus families:** `types/`, `infer/`, `generics/`, `interfaces/`, `any/`,
`modes/`, `lambdas/`, `match/`, `desugar/` (one sub-family per form of §7.6),
`errors-typing/`, `temps/`, `const-if/`, `meta/` (M5).

**Lattice axes** (04 §4.13) whose typing this subsystem decides: *view
producer* (slice, method, lambda, split, generic instance, call through a
function value: the HIR must represent each distinctly), *route* (direct,
helper, interface via `Callee::Iface`, generic, dynamic via `Callee::Dyn`),
*holder* (lambda captures, `change` parameters), *passing* (by-value Copy
receiver: `LookCopy` vs. by reference for sources), *scope* (`Scope`/`Spawn`
nodes).

**Benchmark scenarios:** E0, E1 (INV-TYP-8), E2, E6 (read-set bounded), E5b
(INV-TYP-13 through S6 keys), E6c (absent-lookup records); pathology fixtures
(10,000-statement function, deep generic chains, 4,096-element array literal);
targets T1–T3 (gate M3), T11–T13 (gate M6).

**Differential:** HIR → MIR → interpreter versus native code on the corpus
covers lowering of every desugaring (13-testing).

## 11. Review checklist

1. Does the change name its DEL, INV and REQ IDs?
2. Does every new access to outside information go through `SigEnv`/`EvalEnv`
   with the recorder, including absent results? (INV-TYP-10)
3. Does any new node carry a position, a `TypeId` in a hash, or a reference to
   another body? (INV-TYP-8/11/14)
4. Is every new implicit conversion an explicit `Coerce` from the C1–C8 list,
   with a design amendment if the list grows? (INV-TYP-4)
5. Are modes, captures and temporaries explicit for every new construct?
6. Are all matches over HIR and type enums exhaustive? (INV-TYP-16)
7. Does a new desugaring appear in §7.6 with its exact HIR output first?
8. Is a new error rule placed on the correct side of the §7.5 split?
9. Do the validator and the size assertions still pass; are allocation and
   throughput counters within 10%?
10. Do file and function budgets hold (≤ 1,500 / ≤ 200 lines)?

### 11.1 Diagnostics allocated here (block ZK0300–ZK0399)

| Code | Meaning | Section |
| --- | --- | --- |
| ZK0300 | A bound is not satisfied at an application (`Map[f64, V]` carries the fix-it `f64.Total()`, D-220) | §7.4 item 2 |
| ZK0330 | Ambiguous member call: two or more candidates (fix: `I.M(x, …)`) | §7.3 step 5 |
| ZK0340 | A growing instantiation cycle at the definition (D-156) | §7.4 item 8 |
| ZK0341 | An expression over constant parameters in a type (`T[N + M]`, D-155) | §7.4 item 9 |
| ZK0342 | A constant parameter of a type other than integer, `bool` or `rune`; or a negative concrete array length in a signature | §7.4 items 5, 9 |

Five codes against the block's budget of 40. ZK0350–ZK0352, requested for
registration by the first draft of this revision, are not allocated: the
§7.10 check uses ZK0171 and ZK0172 (D-215, D-300). Codes in other blocks that
S4 emits: ZK0030 (SYN); ZK0132, ZK0133, ZK0171–ZK0174, ZK0177 (0100 block); ZK0422 (ANL block,
§7.5); ZK0610, ZK0627, ZK0656, ZK0657 (INT block).

## 12. Resolved contradictions

Contradictions found in 00 and the chapters, with the resolution this document
applies. Every item is closed by 00 or by a decision in
[../17-open-questions.md](../17-open-questions.md) (D-89):

1. **Closed (00 §3).** S6 keys include type properties: `props_digest`
   (INV-TYP-13), carried through MIR into S6 keys. 00 §3's S6 key column now
   names it.
2. **Closed (00 §4).** `Match` stays a HIR node with exhaustiveness proven in
   S4; `is`, `??`, `?.`, `!` and `for` desugar into it; decision trees are
   built by MIR lowering.
3. **Closed (00 §8).** `scope`/`spawn` are typed HIR nodes here, lowered in
   MIR and RT.
4. **Closed (D-53).** Bare `any I` means `view any I`, except as a `change`
   parameter (§4.1 decision 1).
5. **Closed (D-28).** Only `Cell` and `RefCell` hold view-kind `T`;
   review-notes N5 now says so.
6. **Closed.** The keyword count is 36 everywhere (03 §3.2, 02 §2.4,
   review-notes).
7. **Closed (D-39).** A string literal where `fmt.Text` is expected is typed
   `fmt.Text` (literal typing, §7.1 rule 3), so `io.Print` takes one
   `fmt.Text` parameter with no overloading and no coercion.
8. **Closed (D-40–D-45).** Decided while finalizing and applied here: no
   default parameter values (D-40, desugaring 12); `I.M(x, …)` for ambiguous
   calls (D-41, §7.3 step 5); conformance visibility (D-43,
   [03-resolve-interfaces](03-resolve-interfaces.md) §4.5); opaque type-function
   projections and `Iterator` before `Cursor` (D-44); `$"…"` temporaries live
   to the end of the block (D-45, desugaring 10). D-42 and D-46 are S3 rules
   (03-resolve-interfaces).
