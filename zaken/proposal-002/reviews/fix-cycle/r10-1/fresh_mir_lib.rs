//! R10-1 fresh-agent transcription of the MIR types of
//! design/00-architecture.md, design/05-mir.md and design/05a-mir-catalog.md.
//! Only names those three documents give are used. Types the documents import
//! from other owners (05 §4.0) are opaque placeholders marked EXTERNAL.
#![allow(dead_code)]

// ---------------------------------------------------------------------------
// External placeholders (05 §4.0 type index)
// ---------------------------------------------------------------------------
pub mod external {
    use std::marker::PhantomData;

    pub struct Hash128; // EXTERNAL: cited as zaken_base::hash, 00 §2 / 05 §4.0 ([u8; 16])
    pub struct Hash256; // EXTERNAL: cited as zaken_base::hash, 00 §2 / 05 §4.0 ([u8; 32])
    pub struct IdxVec<I, T>(PhantomData<(I, T)>); // EXTERNAL: cited as zaken_base::idx, 05 §4.0
    pub trait Idx {} // EXTERNAL: cited as zaken_base::idx::Idx, 05 §4.0 (methods not given)

    pub struct ItemId; // EXTERNAL: cited as zaken_sema, 04 §4.1 / 03 §4.3
    pub struct GenArgsId; // EXTERNAL: cited as zaken_sema, 04 §4.1 / 03 §4.3
    pub struct TypeId; // EXTERNAL: cited as zaken_sema, 04 §4.1 / 03 §4.3
    pub struct ErrorSetId; // EXTERNAL: cited as zaken_sema, 04 §4.1 / 03 §4.3
    pub struct FieldIdx; // EXTERNAL: cited as zaken_sema, 04 §4.2
    pub struct CaseIdx; // EXTERNAL: cited as zaken_sema, 04 §4.2
    pub struct IntTy; // EXTERNAL: cited as zaken_sema, 04 §4.1 (an enum)
    pub struct FloatTy; // EXTERNAL: cited as zaken_sema, 04 §4.1 (an enum)
    pub struct TypeKind; // EXTERNAL: cited as zaken_sema, 04 §4.1 (an enum)
    pub struct BodyOwner; // EXTERNAL: cited as zaken_sema::hir, 04 §3.1 / §4.2
    pub struct LambdaId; // EXTERNAL: cited as zaken_sema::hir, 04 §3.1 / §4.2
    pub struct HirBody; // EXTERNAL: cited as zaken_sema::hir, 04 §3.1 / §4.2
    pub struct FailHandling; // EXTERNAL: cited as zaken_sema::hir, 04 §4.2
    pub struct Mode; // EXTERNAL: cited as zaken_sema::sig, 03 §4.3 (Look | Change | Take)
    pub struct SourceRole; // EXTERNAL: cited as zaken_sema::sig, 03 §4.3 (NotASource | Source | InheritOnly)
    pub struct LangItem; // EXTERNAL: cited as zaken_sema::lang, 12-std §3.1
    pub struct LangItemTable; // EXTERNAL: cited as zaken_sema::lang, 12-std §3.1
    pub struct StableItemKey; // EXTERNAL: cited as zaken_sema::zki, 03 §4.7
    pub struct StableTypeKey; // EXTERNAL: cited as zaken_sema::zki, 03 §4.7
    pub struct InterpError; // EXTERNAL: cited as zaken_interp, 08 / 05 §4.0
    pub struct CodegenError; // EXTERNAL: cited as zaken_codegen, 09 / 05 §4.0
}

use external::*;
use std::ops::Range;
use std::sync::Arc;

// ---------------------------------------------------------------------------
// zaken_mir::ir (05 §4.0-§4.7)
// ---------------------------------------------------------------------------

// IDs (05 §4.0)
pub struct LocalId(u32);
pub struct BlockId(u32);
pub struct PlaceId(u32);
pub struct RvalueId(u32);
pub struct ConstId(u32);
pub struct DataId(u32);
pub struct ScopeId(u32);
pub struct CallId(u32);
pub struct CatchId(u32);
pub struct SpawnId(u32);
pub struct CleanupRunId(u32);
pub struct MemberIdx(u32); // one member type of an ErrorSet, in its sorted order
pub struct ParamIdx(u16); // a type or const parameter of the body's generics, by position
pub struct MirHash(pub Hash128);

impl Idx for LocalId {}
impl Idx for BlockId {}
impl Idx for PlaceId {}
impl Idx for RvalueId {}
impl Idx for ConstId {}
impl Idx for DataId {}
impl Idx for ScopeId {}
impl Idx for CallId {}
impl Idx for CatchId {}
impl Idx for SpawnId {}
impl Idx for CleanupRunId {}
impl Idx for MemberIdx {}

pub struct Location {
    pub block: BlockId,
    pub index: u32, // == the block's statement count: the terminator
}

// 4.1 The body
pub enum MirOwner {
    Body(BodyOwner),
    Lambda { parent: BodyOwner, lambda: LambdaId },
}

pub struct MirBody {
    pub phase: MirPhase,
    pub owner: MirOwner,
    pub generic: bool,
    pub props_digest: Hash256,
    pub locals: IdxVec<LocalId, LocalDecl>,
    pub blocks: IdxVec<BlockId, Block>,
    pub stmts: Vec<Stmt>,
    pub rvalues: IdxVec<RvalueId, Rvalue>,
    pub places: IdxVec<PlaceId, PlaceData>,
    pub projs: Vec<Proj>,
    pub consts: IdxVec<ConstId, ConstValue>,
    pub data: IdxVec<DataId, StaticData>,
    pub scopes: IdxVec<ScopeId, ScopeData>,
    pub calls: IdxVec<CallId, CallData>,
    pub catches: IdxVec<CatchId, CatchInfo>,
    pub spawns: IdxVec<SpawnId, SpawnInfo>,
    pub lists: MirLists,
}

pub struct MirLists {
    pub operands: Vec<Operand>,
    pub args: Vec<ArgOperand>,
    pub captures: Vec<CaptureOperand>,
    pub targets: Vec<SwitchTarget>,
    pub arms: Vec<CatchArm>,
    pub arm_cases: Vec<CatchCase>,
    pub block_refs: Vec<BlockId>,
}

pub struct MirSpans {
    pub stmt: Vec<RelSpan>,
    pub term: IdxVec<BlockId, RelSpan>,
    pub local: IdxVec<LocalId, RelSpan>,
    pub inlined: Vec<InlineScope>,
}
pub struct RelSpan {
    pub start: u32,
    pub len: u32,
}
pub struct InlineScope {
    pub stmts: Range<u32>,
    pub callee: InstanceRef,
    pub call_site: RelSpan,
    pub parent: Option<u32>,
}

pub enum MirPhase {
    Built,
    Elaborated,
    Optimized,
}

pub struct LocalDecl {
    pub ty: TypeId,
    pub kind: LocalKind,
    pub scope: ScopeId,
    pub mutable: bool,
    pub borrowed: bool,
}
pub enum LocalKind {
    Return,
    Error,
    Param { index: u16, mode: Mode },
    SelfParam { mode: Mode, destructured: bool },
    Alloc,
    Env,
    User,
    Temp,
    DiscardTemp,
    ScopeState,
    Capture(CaptureKind),
    DropFlag,
}

pub struct Block {
    pub stmts: Range<u32>,
    pub term: Terminator,
    pub kind: BlockKind,
}
pub enum BlockKind {
    Normal,
    Cleanup { run: CleanupRunId, failure: bool },
}

pub struct ScopeData {
    pub parent: Option<ScopeId>,
    pub kind: ScopeKind,
}
pub enum ScopeKind {
    Block,
    Loop,
    Task { state: LocalId },
    Unsafe,
}

// 4.2 Places, operands and constants
pub struct PlaceData {
    pub base: LocalId,
    pub proj: Range<u32>,
}

pub enum Proj {
    Field(FieldIdx),
    Variant(CaseIdx),
    ErrMember(MemberIdx),
    Index(LocalId),
    ConstIndex(u32),
    Range { lo: LocalId, hi: LocalId },
    Deref,
    DerefRaw,
}

pub enum Operand {
    Copy(PlaceId),
    Move(PlaceId),
    Const(ConstId),
}

pub enum ScalarTy {
    Int(IntTy),
    Float(FloatTy),
    Bool,
    Rune,
}

pub enum ConstValue {
    Int { bits: u128, ty: ScalarTy },
    Float { bits: u64, ty: ScalarTy },
    Bool(bool),
    Rune(u32),
    Str(DataId),
    Bytes(DataId),
    Blob { data: DataId, ty: TypeId },
    Unit,
    FnRef(InstanceRef),
    ConstItem(InstanceRef),
    Zeroed(TypeId),
    TypeParamConst(ParamIdx),
}
pub struct StaticData {
    pub bytes: Box<[u8]>,
    pub align: u32,
}

pub struct InstanceRef {
    pub body: BodyOwner,
    pub args: GenArgsId,
}

// 4.3 Statements
pub enum Stmt {
    Assign { dest: PlaceId, rv: RvalueId },
    StorageLive(LocalId),
    StorageDead(LocalId),
    Drop { place: PlaceId, cause: DropCause },
    DropIf { flag: LocalId, place: PlaceId, cause: DropCause },
    Check { cond: Operand, kind: PanicKind },
    CancelMask,
    CancelUnmask,
    TraceRecord,
    Discard(Operand),
}

pub enum DropCause {
    ScopeEnd,
    Return,
    Break,
    Continue,
    Overwrite,
    Discard,
    Failure,
}

pub enum PanicKind {
    Bounds,
    Overflow,
    DivZero,
    Shift,
    Conversion,
    Unwrap,
    Assert,
    Unreachable,
    Explicit,
}

// 4.4 Rvalues
pub enum Rvalue {
    Use(Operand),
    Bin { op: BinOp, a: Operand, b: Operand },
    Un { op: UnOp, a: Operand },
    Cast { op: CastOp, a: Operand, to: TypeId },
    Aggregate { kind: AggKind, fields: Range<u32> },
    Borrow { kind: LoanKind, place: PlaceId },
    Slice { kind: LoanKind, place: PlaceId },
    Len(PlaceId),
    Discriminant(PlaceId),
    ErrTag(PlaceId),
    ErrInject { set: ErrorSetId, member: MemberIdx, a: Operand },
    ErrWiden { to: ErrorSetId, a: Operand },
    Closure { lambda: LambdaId, env_alloc: Option<Operand>, captures: Range<u32> },
    MakeDyn { iface: TypeId, mode: LoanKind, a: Operand },
    RawAddr { place: PlaceId },
    PtrOffset { p: Operand, n: Operand },
    Spawn(SpawnId),
    SpawnOwned { scope: Operand, f: Operand },
    Intrinsic { id: IntrinsicId, op: u8, args: Range<u32> },
}

pub enum BinOp {
    IntAdd,
    IntSub,
    IntMul,
    IntDiv,
    IntRem,
    IntAddWrap,
    IntAddSat,
    IntShl,
    IntShr,
    IntAnd,
    IntOr,
    IntXor,
    BoolAnd,
    BoolOr,
    CmpEq,
    CmpNe,
    CmpLt,
    CmpLe,
    CmpGt,
    CmpGe,
    FloatAdd,
    FloatSub,
    FloatMul,
    FloatDiv,
    FloatRem,
}
pub enum UnOp {
    IntNeg,
    BoolNot,
    FloatNeg,
}
pub enum CastOp {
    IntConvert,
    IntTruncate,
    IntBits,
    IntToFloat,
    FloatToInt,
    FloatConvert,
    RuneFromInt,
    RuneToInt,
    PtrCast,
    PtrToInt,
    IntToPtr,
}
pub enum AggKind {
    Struct(TypeId),
    Enum(TypeId, CaseIdx),
    Tuple(TypeId),
    Array(TypeId),
    Zeroed(TypeId),
}

pub enum LoanKind {
    Shared,
    Exclusive,
}
pub struct CaptureOperand {
    pub mode: CaptureMode,
    pub place: PlaceId,
}
pub enum CaptureMode {
    Copy,
    Borrow,
    BorrowChange,
    Move,
}

// 4.5 Terminators
pub enum Terminator {
    Goto(BlockId),
    Branch { cond: Operand, then_: BlockId, else_: BlockId },
    Switch { on: Operand, targets: Range<u32>, otherwise: BlockId },
    Call(CallId),
    Return,
    Fail,
    Unreachable,
}
pub struct SwitchTarget {
    pub value: u128,
    pub target: BlockId,
}

pub struct CallData {
    pub callee: Callee,
    pub args: Range<u32>,
    pub dest: PlaceId,
    pub normal: BlockId,
    pub fail: Option<FailEdge>,
    pub capture: Option<CaptureKind>,
    pub marker: TryMarker,
}
pub enum Callee {
    Direct(InstanceRef),
    Indirect(Operand),
    Dyn { recv: Operand, slot: u32 },
    Extern(ItemId),
}
pub struct ArgOperand {
    pub mode: Mode,
    pub op: Operand,
}
pub struct FailEdge {
    pub target: BlockId,
    pub err: LocalId,
}
pub enum TryMarker {
    Present,
    Missing,
}
pub enum CaptureKind {
    Errno,
    LastError,
}

// 4.6 Catch metadata
pub struct CatchInfo {
    pub call: CallId,
    pub dispatch: BlockId,
    pub arms: Range<u32>,
    pub residual: Option<BlockId>,
}
pub struct CatchArm {
    pub pattern: ArmPattern,
    pub binding: Option<LocalId>,
    pub entry: BlockId,
    pub exits: Range<u32>,
}
pub enum ArmPattern {
    Cases(Range<u32>),
    MemberType(MemberIdx),
    Wildcard,
}
pub struct CatchCase {
    pub member: MemberIdx,
    pub case: Option<CaseIdx>,
}

// 4.7 Spawn metadata
pub struct SpawnInfo {
    pub scope_state: LocalId,
    pub entry: SpawnEntry,
    pub env: PlaceId,
    pub result_ty: TypeId,
}
pub enum SpawnEntry {
    Call(InstanceRef),
    Lambda(LambdaId),
}

// ---------------------------------------------------------------------------
// zaken_mir::catalog (05 §3.1, 05a §4.8)
// ---------------------------------------------------------------------------

/// 05 §4.0: #[repr(u8)], the 25 identities of 05a §4.8.4 in order.
#[repr(u8)]
pub enum IntrinsicId {
    ArithOverflow,
    BitOp,
    FloatOp,
    Trap,
    AtomicLoad,
    AtomicStore,
    AtomicRmw,
    AtomicCmpXchg,
    Fence,
    MemCopy,
    Volatile,
    RawMove,
    HeapOp,
    SimdLanewise,
    SimdShuffle,
    SimdMemory,
    SimdReduce,
    TypeQuery,
    StackStart,
    StackSwitch,
    ThreadSlot,
    CpuHas,
    MetaQuery,
    MetaEmit,
    BuildDeclare,
}

/// 05a §4.8.3: 76 named rows plus Intrinsic.
pub enum MirOp {
    // statements
    StorageLive,
    StorageDead,
    Drop,
    DropIf,
    Check,
    CancelMask,
    CancelUnmask,
    TraceRecord,
    Discard,
    // terminators
    Goto,
    Branch,
    Switch,
    Unreachable,
    Call,
    Return,
    Fail,
    // uses
    UseCopy,
    UseMove,
    UseConst,
    // binary
    IntAdd,
    IntSub,
    IntMul,
    IntDiv,
    IntRem,
    IntAddWrap,
    IntAddSat,
    IntShl,
    IntShr,
    IntAnd,
    IntOr,
    IntXor,
    BoolAnd,
    BoolOr,
    CmpEq,
    CmpNe,
    CmpLt,
    CmpLe,
    CmpGt,
    CmpGe,
    FloatAdd,
    FloatSub,
    FloatMul,
    FloatDiv,
    FloatRem,
    // unary
    IntNeg,
    BoolNot,
    FloatNeg,
    // casts
    IntConvert,
    IntTruncate,
    IntBits,
    IntToFloat,
    FloatToInt,
    FloatConvert,
    RuneFromInt,
    RuneToInt,
    PtrCast,
    PtrToInt,
    IntToPtr,
    // aggregates
    AggStruct,
    AggEnum,
    AggTuple,
    AggArray,
    AggZeroed,
    // places and views
    Borrow,
    Slice,
    Len,
    Discriminant,
    ErrTag,
    ErrInject,
    ErrWiden,
    Closure,
    MakeDyn,
    RawAddr,
    PtrOffset,
    // tasks
    Spawn,
    SpawnOwned,
    // intrinsics
    Intrinsic(IntrinsicId),
}

// 05a §4.8.1 schema
pub struct OpRow {
    pub op: MirOp,
    pub form: Form,
    pub classes: ClassSet,
    pub result: ResultRule,
    pub reads: RoleSet,
    pub reads_deref: RoleSet,
    pub writes: RoleSet,
    pub writes_deref: RoleSet,
    pub loans: &'static [LoanSpec],
    pub moves: RoleSet,
    pub consumes: RoleSet,
    pub absorbs: &'static [AbsorbSpec],
    pub crosses: RoleSet,
    pub may_fail: Effect,
    pub may_block: Effect,
    pub may_panic: PanicRule,
    pub const_ok: bool,
    pub unsafe_only: bool,
}

pub enum Form {
    Stmt,
    Term,
    Use,
    Bin,
    Un,
    Cast,
    Agg,
    Borrow,
    Slice,
    Query,
    Err,
    Closure,
    Dyn,
    Raw,
    Task,
    Intrinsic,
}

#[repr(u8)]
pub enum Role {
    A,
    B,
    Dest,
    Place,
    Lo,
    Hi,
    Flag,
    Cond,
    Fields,
    CapCopy,
    CapBorrow,
    CapBorrowChange,
    CapMove,
    EnvAlloc,
    Env,
    ScopeState,
    SpawnFn,
    SpawnScope,
    ArgsLook,
    ArgsChange,
    ArgsTake,
    FnValue,
    Receiver,
    Ret,
    Err,
    I0,
    I1,
    I2,
    I3,
    I4,
}
pub struct RoleSet(pub u64);

pub struct ClassSet(pub u16);
#[repr(u8)]
pub enum TypeClass {
    Int,
    SignedInt,
    Float,
    Bool,
    Rune,
    RawPtr,
    View,
    FnValue,
    ErrSet,
    Copy,
    Any,
}

pub enum ResultRule {
    None,
    SameAsA,
    Bool,
    Int,
    U32,
    Declared,
    ViewOfPlace,
    SliceOfPlace,
    FnOfLambda,
    AnyOfIface,
    RawPtrOfPlace,
    SameAsAPtr,
    Task,
    Callee,
    IntrinsicSig,
}

pub struct LoanSpec {
    pub of: Role,
    pub rule: LoanRule,
    pub holder: Holder,
}
pub enum LoanRule {
    Shared,
    Exclusive,
    ByLoanKind,
    ByFnType,
    Signature,
    Inherit,
}
pub enum Holder {
    Result,
    Call,
    Role(Role),
}
pub struct AbsorbSpec {
    pub from: Role,
    pub into: AbsorbInto,
}
pub enum AbsorbInto {
    Role(Role),
    WriteBack,
}
pub enum Effect {
    No,
    Callee,
    Always,
}
pub enum PanicRule {
    None,
    Kinds(u16 /* bitset of PanicKind */),
    Callee,
}

// 05a §4.8.2: passed to every InterpOps and CodegenOps method
pub struct OpSite<'a> {
    pub body: &'a MirBody,
    pub at: Location,
    pub op: MirOp,
}

// 05 §3.1
pub struct Catalog {
    rows: &'static [OpRow],
}
impl Catalog {
    pub fn get() -> &'static Catalog {
        todo!()
    }
    pub fn row(&self, _op: MirOp) -> &'static OpRow {
        todo!()
    }
    pub fn rvalue_op(_rv: &Rvalue) -> MirOp {
        todo!()
    }
    pub fn stmt_op(_s: &Stmt, _body: &MirBody) -> MirOp {
        todo!()
    }
    pub fn term_op(_t: &Terminator) -> MirOp {
        todo!()
    }
}

/// Generated into zaken_interp (05a §4.8.2). One required method per row,
/// named by the row's `interp` column; only `int_add` is named with its full
/// signature in the documents, so only it is transcribed.
pub trait InterpOps {
    fn int_add(&mut self, site: OpSite<'_>) -> Result<(), InterpError>;
}
/// Generated into zaken_codegen (05a §4.8.2); same caveat as InterpOps.
pub trait CodegenOps {
    fn int_add(&mut self, site: OpSite<'_>) -> Result<(), CodegenError>;
}

// ---------------------------------------------------------------------------
// zaken_mir::read (05 §3.4)
// ---------------------------------------------------------------------------
pub trait SigReader {
    fn call_sig(&self, callee: &InstanceRef) -> CallSig;
    fn extern_sig(&self, item: ItemId) -> CallSig;
    fn fn_type_sig(&self, fn_ty: TypeId) -> CallSig;
    fn dyn_slot_sig(&self, any_ty: TypeId, slot: u32) -> CallSig;
}

pub struct CallSig {
    pub params: Box<[ParamSig]>,
    pub result: TypeId,
    pub fails: Option<ErrorSetId>,
    pub capture: Option<CaptureKind>,
    pub conv: CallConv,
}
pub struct ParamSig {
    pub mode: Mode,
    pub ty: TypeId,
    pub source: SourceRole,
    pub w1_source: bool,
    pub is_alloc: bool,
}
pub enum CallConv {
    Zaken,
    C,
}

pub trait PropsReader {
    fn needs_drop(&self, ty: TypeId) -> Tri;
    fn has_interior(&self, ty: TypeId) -> Tri;
    fn is_copy(&self, ty: TypeId) -> Tri;
    fn cancel_case(&self, member: TypeId) -> Option<CaseIdx>;
    fn props_hash(&self, ty: TypeId) -> Hash128;
}
pub enum Tri {
    No,
    Yes,
    Param,
}

pub trait TypeReader {
    fn kind(&self, ty: TypeId) -> TypeKind;
    fn fields(&self, ty: TypeId) -> Box<[TypeId]>;
    fn case_payload(&self, ty: TypeId, case: CaseIdx) -> Box<[TypeId]>;
    fn case_count(&self, ty: TypeId) -> u32;
    fn err_members(&self, set: ErrorSetId) -> Box<[TypeId]>;
    fn err_tag(&self, member: TypeId) -> u32;
    fn env_type(&self, owner: BodyOwner, lambda: LambdaId) -> TypeId;
}

pub trait MirQuery {
    fn checked(&self, owner: &MirOwner) -> Arc<MirBody>;
    fn by_hash(&self, hash: MirHash) -> Arc<MirBody>;
}

// ---------------------------------------------------------------------------
// zaken_mir::lower and zaken_mir::ir::verify (05 §3.1)
// ---------------------------------------------------------------------------
pub struct LowerOptions {
    pub traces: bool,
}

pub struct LowerResult {
    pub body: MirBody,
    pub spans: MirSpans,
    pub hash: MirHash,
}

pub fn lower_body(
    _hir: &HirBody,
    _lambda: Option<LambdaId>,
    _sigs: &dyn SigReader,
    _props: &dyn PropsReader,
    _types: &dyn TypeReader,
    _lang: &LangItemTable,
    _opts: &LowerOptions,
) -> LowerResult {
    todo!()
}

pub fn verify(
    _body: &MirBody,
    _cat: &Catalog,
    _sigs: &dyn SigReader,
    _types: &dyn TypeReader,
) -> Result<(), VerifyError> {
    todo!()
}
pub struct VerifyError {
    pub invariant: u16,
    pub at: Location,
    pub detail: String,
}

// ---------------------------------------------------------------------------
// zaken_mir::zki_body (05 §4.9)
// ---------------------------------------------------------------------------
pub fn encode(_members: &[(StableItemKey, &MirBody)], _out: &mut Vec<u8>) {
    todo!()
}
pub fn decode(_bytes: &[u8], _resolve: &dyn ZkiResolve) -> Result<Vec<MirBody>, ZkiError> {
    todo!()
}
pub trait ZkiResolve {
    fn item(&self, key: StableItemKey) -> ItemId;
    fn ty(&self, key: StableTypeKey) -> TypeId;
}
pub struct ZkiError {
    pub offset: u32,
    pub reason: &'static str,
}
