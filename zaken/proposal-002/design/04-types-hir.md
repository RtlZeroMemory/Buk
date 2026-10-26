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
   built-in bounds `Owned` and `Shareable`, `requires` predicates and `const if`
   in generic bodies.
4. Method and interface member resolution; `any I` in its `view` and `change`
   modes; the coercion list.
5. The typing half of error handling (R1–R7 of [05-errors](../05-errors.md)),
   with an explicit split against [07-analyses](07-analyses.md).
6. The desugarings: `for` over `Iterator`/`Cursor`, `try for`, `?.`, `??`, `!`,
   `is`, `$"…"`, `take p with {}`, `p with {}`, named arguments; and the typing
   of `scope`/`spawn`.
7. **The complete HIR**: node enums, side tables, invariants, the read-set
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
    pub fixes: Vec<FixHint>,            // e.g. the exact `from(…)` set for E4
    pub counters: CheckCounters,
}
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
| L12 `FormatText` (`fmt.Text` with `FromPlan` and `Plan`) | `$"…"` lowering; string literals typed `fmt.Text` (D-39). `Display` is reached through `FromPlan`'s `[]view any Display` parameter type, not as a lang item |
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
pub enum ReadEntry {
    Item     { key: StableItemKey, hash: Hash128 },       // signature / type / interface / alias / const-type entry
    Member   { owner: StableItemKey, name: Symbol, hash: Option<Hash128> },  // None = absent
    Props    { key: StableItemKey, hash: Hash128 },
    Conf     { ty: StableTypeKey, iface: StableItemKey, hash: Option<Hash128> }, // None = absent
    ConstVal { key: StableItemKey, hash: Hash128 },
    Eval     { key: EvalKey, hash: Hash128 },
    Name     { scope: NameScope, name: Symbol, resolved: Option<StableItemKey> },  // module, import or prelude scope
    Import   { file: LocalFileId, qualifier: Symbol, module: StableModuleKey },    // qualifier → module; key input
    MemberIndex { name: Symbol, candidates: Hash128 },     // hash of the sorted interfaces declaring `name`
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
5. every constant value and every evaluation result;
6. every alias the body names (the alias entry hash already folds its target).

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
    Str,                                 // UTF-8 view
    Slice(TypeId),                       // []T
    ChangeSlice(TypeId),                 // change []T
    ViewOne(TypeId),                     // view T
    ChangeOne(TypeId),                   // change T
    Static(TypeId),                      // static str / static []T / static view T
    Array { len: ConstValueId, elem: TypeId },
    Tuple(TyList),
    Fn(FnTyId),                          // params, result, fails, FnMode, local
    Any { iface: ItemId, args: GenArgsId, assoc: AssocBindingsId, mode: AnyMode },
    RawPtr(TypeId),
    Adt { item: ItemId, args: GenArgsId },        // struct/enum incl. Option (`?T`), Result
    Param(GenericParamRef),              // type parameter in scope (depth, index)
    Assoc { base: TypeId, iface: ItemId, name: Symbol },   // T.Item, I.Error
    TypeFnProj { func: ItemId, args: GenArgsId },          // `$(StorageFor(T))`, opaque in S4
    SelfTy,                              // inside interfaces and default methods
    Infer(InferVar),                     // only during checking; never in HIR (INV-TYP-1)
    Error,                               // after a diagnostic; never in an accepted body
}
pub enum IntTy { I8, I16, I32, I64, U8, U16, U32, U64, Usize, Isize }   // int = I64, byte = U8
pub enum FloatTy { F32, F64 }
pub enum FnMode { View, Change, Take }   // (A) => R, change (A) => R, take (A) => R
pub enum AnyMode { View, Change, Owned }  // Owned: only as the argument of the lang `Box`
pub struct FnTy { pub params: TyList, pub result: TypeId, pub fails: ErrorSetId,
                  pub mode: FnMode, pub local: bool }
```

**Interner.** One `TypeInterner` per compilation session, sharded 64 ways by
hash, append-only, lock-free reads. `TypeId`s are dense `u32`s; equality of
types is equality of IDs. Each `TypeId` caches its `StableTypeKey` (a 128-bit
hash of the canonical encoding), computed once on interning.

**Decisions on type spelling:**
1. **Bare `any I`** means `view any I` everywhere, except in a parameter or
   receiver declared `change`, where the parameter mode makes it `change any I`
   (03 §3.10 `change out: any Writer`). `change any I` in field and result
   position is spelled out. `[]any Widget` is a slice of `view any Widget`.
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
   that adapts at each use like a literal.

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
    Index { base: ExprId, index: ExprId },        // built-in [N]T, []T, change []T only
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
    ArrayZeroed { ty: TypeId },                   // [4096]u8{}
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
    Quote { fragment: QuoteId, holes: ListRange<ExprId> },            // meta.Code (M5)
    // concurrency
    Scope { handle: Option<LocalId>, body: BlockId },
    Spawn { scope: ScopeRef, task: ExprId },      // `task` is a Call or a Lambda; type Task[T, E]
}

pub struct HirArg { pub expr: ExprId, pub mode: ArgMode }
pub enum ArgMode { Look, LookCopy, Change, Reborrow, Take, TakeCopy }
pub enum AllocArg { None, Forwarded(LocalId), Explicit(ExprId) }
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
    Downgrade,              // C7: change T → view T, change []T → []T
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
   3]` to `[3]int` unless a `List` is expected (C5). A literal that does not fit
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
| C6 | lambda → function type | Captures fit the mode: `take` types need all captures owned; non-`local` types need no `local` capture; `change (A) => R` iff a capture is changed |
| C7 | `change T` → `view T`, `change []T` → `[]T` | Look downgrade (04 §4.4) |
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
   declare a member named `M` (an index from member name to interfaces, built
   from visible `api` entries), each checked by a recorded conformance lookup.
   Exactly one → `Callee::Iface`.
4. If `T` is `any I`: the members of `I` and its required interfaces →
   `Callee::Dyn`. A `view any I` dispatches only `Look` receivers; `change any
   I` dispatches `Look` and `Change`; `take self` and static members are never
   dispatchable.
5. Two or more candidates at step 2 or 3 is an ambiguity error. The fix is the
   qualified call form `I.M(x, …)`, which is ordinary path syntax (an
   interface member used as a function with the receiver first) (D-41).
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

1. A generic body is checked **once**, with each type parameter as
   `TypeKind::Param`. It may use only the operations its bounds provide and the
   structural operations every type has: move, look access, `change` access,
   drop (06 §6.2).
2. **Obligations.** Each call to a generic item creates obligations `A: I` for
   its bounds after substitution. Each is discharged by a parameter bound in
   scope or by a recorded conformance lookup, with blanket heads matched
   one-way; nested obligations are bounded at depth 64.
3. **Built-in bounds.** `T: Owned` is discharged by `instance_props(...)`
   kind ≠ View, or by an `Owned` bound in scope; `T: Shareable` by `local =
   false` or a `Shareable` bound. Both are pure property checks, not
   conformance lookups. `Copy` is a lang-item bound with the same treatment.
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
   reports an error. No solver is used.
6. **`const if` in generic bodies** may test only bounds, `const` parameters,
   `build.Target` and `build.Options` (08 §8.3). Every arm is type-checked; in a
   non-generic body the condition is evaluated in S4 (recorded) but both arms
   remain in the HIR and only S5 drops the unchosen one. Arms are checked
   against the interfaces of every supported target (D-Q11): a name absent on a
   supported target is an error.
7. **Instantiation never type-checks.** S8 substitutes; it never calls `check`
   (INV-TYP-12).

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
   - `[]T`, `change []T`, `str` and `Range` conform to `Iterator` through Std
     conformances (Std owns `Iterator`, so the orphan rule allows them); the
     loop iterates a copy of the view (`change []T` is reborrowed). A place of
     type `[N]T` is first borrowed as `[]T` (`Borrow` + C7-style view), so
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
    - Bind a `Temp(FmtArgs)` local of type `[n]view any Display`, initialized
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
      (inside a lambda, the lambda's enclosing scope) is an error.
    - `s.Spawn(f)` is an ordinary method call; its `take () => void` and
      `fails Never` requirements are the signature's (D-33).
    - Which places a child may borrow, and `Shareable` of captures, are checked
      by `analysis::tasks` (07-analyses), not here.

### 7.7 Lambdas and capture inference

After the lambda body is typed, one pass over it computes each captured
local's mode: `Copy` for a Copy value that the body does not change; `Look`
if only read; `Change` if changed (including a changed Copy value); `Move` if
the body writes `take x`, or for every capture of a `take (x) => …` lambda. The
lambda's function type is `change (A) => R` iff any capture is `Change`;
`local` iff any captured type is `local`; `take` iff written `take` (and then
every capture must be owned: C6). In 1.0 a `take` lambda may not mutate its
captures, and a mutating lambda fits only a `change (A) => R` parameter
(D-51). Its kind is the join of its captures' kinds (04 §4.5). The lambda's error set is the union of the residual sets of its
body's propagating sites.

### 7.8 Other body-level checks owned by S4

- Naming convention for locals and parameters (camelCase), with a rename fix.
- Exhaustiveness of every `Match` and `ConstMatch` (usefulness algorithm,
  §7.9), with a missing-pattern witness; unreachable arms are errors.
- Patterns' binding modes from the match mode (03 §3.7): `match x` binds
  views (or copies for Copy payloads), `match change x` changeable views,
  `match take x` moves.
- `unsafe "reason" { }` with an empty or filler reason is rejected by the
  formatter (04 §4.10); S4 checks that raw-pointer dereferences and `extern`
  calls occur only inside an `Unsafe` block, and that user compile-time code
  (`BodyOwner::Const`, `RequiresPred`) contains neither.
- The E4 fix: for an item whose signature reported "`from(…)` required", S4
  computes the parameters the returned value's expression tree depends on
  (syntactically, over the HIR) and emits the exact `from(…)` set as a
  machine-applicable fix. This never changes the signature; it only suggests.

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
3. **Obligation discharge**: direct lookup plus one-way head matching, depth ≤
   64. *Rejected:* a general trait solver; coherence without overlap makes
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

## 12. Open items

Contradictions found in 00 and the chapters, with the resolution this document
applies. Every item is closed by 00 or by a decision in
[../17-open-questions.md](../17-open-questions.md):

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
