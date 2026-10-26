# Zaken engineering design 03: resolution, signatures, type properties, coherence and `.zki`

Status: design for review. Nothing here is implemented, and no number in this
document is a measurement. ID prefix: **RES**. Master document:
[00-architecture](00-architecture.md).

This document covers pipeline stages **S2 (Index)** and **S3 (Signatures)**,
the facts they produce (§5 of 00: declarations, signatures, `TypeProps`,
`ConformanceIndex`), and the interface file `.zki` that carries those facts
across module boundaries.

## 1. Purpose and scope

**In scope:**
1. **Module index (S2).** The declaration table of one module, built from the
   syntax trees of its files, for one target's file set.
2. **Name resolution and imports.** Qualified imports and aliases, the
   prelude, visibility (`export`, the `internal/` rule), the acyclic module
   graph, target-suffix files and the identical-interface check across
   targets.
3. **Signature resolution (S3).** Every declared item's resolved signature:
   generics, bounds and `requires`, parameter modes, the `in` allocator
   parameter, result type and kind, the **view dependency** (`from` set or the
   default rule E1–E4, G, with Borrow/Inherit modes), `like(self)`, the W1
   write-back flows of `change` parameters, and the flattened error set.
4. **Type properties of declared types** (`TypeProps`): kind, Copy, `local`,
   needs-drop, must-finish, with the declared-versus-computed checks; and the
   **one pure function** that computes properties of generic instances.
5. **Coherence.** The conformance index per (type, interface), the
   per-package orphan rule and the overlap check.
6. **Compile-time evaluation demanded by signatures**, through `zaken_interp`,
   restricted to upstream modules, and the **taint** of values derived from
   `build.Target` and `build.Options`.
7. **The `.zki` format**: sections, canonical encoding, per-item hashes, alias
   hashing, the closure rule for `inline` and `comptime`, versioning and import
   verification.

**Non-goals:**
- Body checking, inference and the HIR ([04-types-hir](04-types-hir.md)).
- The encoding of MIR bodies inside `inline` and `comptime` (owned by
  [05-mir](05-mir.md); this document owns only the container and hashing).
- Computing sizes and offsets (owned by `zaken_sema::layout`, a pure function
  of types and target, D-56; ABI lowering stays in `zaken_codegen`,
  [09-codegen](09-codegen.md)); this document owns only the `layout` section
  schema.
- Running evaluations (owned by [08-interp-meta](08-interp-meta.md)); this
  document owns when S3 may demand one and what it may reach.
- Query scheduling, persistence and invalidation mechanics
  ([01-driver-query-cache](01-driver-query-cache.md)); this document defines
  the keys and hashes those mechanics consume.
- Version resolution, lock files and fetching (driver).
- Any `.zki` compatibility across compiler versions. A `.zki` is a cache
  product. Packages are distributed as source; Std's `.zki` ships with the
  toolchain that wrote it.

## 2. Owner

| Module | Path | Job |
| --- | --- | --- |
| `index` | `zaken_sema/src/index/` | S2: `DeclTable`, header hashes, naming-convention check for declarations |
| `resolve` | `zaken_sema/src/resolve/` | Import resolution, scopes, path lookup, module graph and cycle check, target file selection |
| `sig` | `zaken_sema/src/sig/` | S3: `Signature`, `ViewDeps`, `ChangeFlow`, `ErrorSet`, generics and bounds, S3 evaluation requests, taint |
| `props` | `zaken_sema/src/props/` | `TypeProps`, `PropsScheme`, the pure `instance_props` function |
| `coherence` | `zaken_sema/src/coherence/` | `ConformanceIndex`, orphan and overlap checks |
| `zki` | `zaken_sema/src/zki/` | Container format, canonical encoder, `api` and `tooling` sections, hashing, reader and verification |

00 §5 writes `sig::props` and `sig::coherence`; this document places them as
siblings of `sig` (the assignment's layout). The fact producers are the same.

**Change control (00 §10).** One writer per module per wave. A change to the
`.zki` canonical encoding, to `ViewDeps` or to `instance_props` is a
soundness-core change (three reviewers), because a wrong hash or a wrong
default is wrong code. Other changes take one reviewer.

## 3. Interfaces

### 3.1 Queries (entry points the driver calls)

```rust
// zaken_sema::index
pub fn index_module(m: ModuleId, target: TargetId, files: &[SyntaxTreeRef], cx: &IndexCx)
    -> Arc<DeclTable>;                         // S2; key: module header hash for this file set

// zaken_sema::resolve
pub fn module_graph(pkgs: &PackageSet, tables: &dyn Fn(ModuleId) -> Arc<DeclTable>)
    -> Result<ModuleGraph, Vec<Diagnostic>>;   // imports only; cycle check
pub fn resolve_path(scope: &ScopeChain, path: &SyntaxPath, rec: &mut ReadRecorder)
    -> Resolution;

// zaken_sema::sig
pub fn signature(item: ItemId, cx: &SigCx, rec: &mut ReadRecorder) -> Arc<Signature>;
pub fn type_def(item: ItemId, cx: &SigCx, rec: &mut ReadRecorder) -> Arc<TypeDef>;
pub fn interface_def(item: ItemId, cx: &SigCx, rec: &mut ReadRecorder) -> Arc<InterfaceDef>;
pub fn module_signatures(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<ModuleSigs>; // S3 per module

// zaken_sema::props
pub fn type_props(item: ItemId, cx: &SigCx) -> TypeProps;            // declared types (fact)
pub fn instance_props(scheme: &PropsScheme, args: &[ArgProps]) -> InstanceProps; // pure, total

// zaken_sema::coherence
pub fn conformance_index(m: ModuleId, cx: &SigCx) -> Arc<ConformanceIndex>; // visible set of m
pub fn lookup_conformance(ix: &ConformanceIndex, ty: TypeId, iface: ItemId, rec: &mut ReadRecorder)
    -> ConfAnswer;
pub fn package_coherence(p: PackageId, cx: &SigCx) -> Vec<Diagnostic>;  // orphan + overlap

// zaken_sema::zki
pub fn api_section(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<SectionBuf>;
pub fn tooling_section(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<SectionBuf>;
pub fn assemble(header: ZkiHeader, sections: [Arc<SectionBuf>; 5]) -> Vec<u8>;
pub fn open(bytes: Mmap, expect: &ZkiExpect) -> Result<ZkiReader, ZkiError>;
```

`ReadRecorder` is the single read-recording interface shared with S4; its
record types are specified in [04-types-hir](04-types-hir.md) §3.4. S3 uses it
too: a module's S3 product is keyed by its header hash plus the upstream `api`
entries, conformance answers and evaluation results its items read.

### 3.2 Facts produced and read

| Fact | Produced here | Read from |
| --- | --- | --- |
| `DeclTable` | `index` (S2) | syntax trees (`zaken_syntax`) |
| `Signature`, `TypeDef`, `InterfaceDef`, `ErrorSet`, `ViewDeps`, `ChangeFlow` | `sig` (S3) | `DeclTable`, imported `api` entries, `EvalResult` |
| `TypeProps`, `PropsScheme` | `props` (S3) | `TypeDef`s, imported `api` |
| `InstanceProps` | **computed only by `props::instance_props`**; cached as a fact by `zaken_mir::mono` (S8) and called directly by S4/S6 on generic types | `PropsScheme`, argument props |
| `ConformanceIndex` | `coherence` (S3) | `DeclTable` conformance heads, imported `api` |
| `.zki` `api`, `tooling` sections | `zki` | the facts above |
| `.zki` `inline`, `comptime` payloads | `zaken_mir::zki_body` (05-mir) | — (opaque to this crate; hashed here) |
| `.zki` `layout` payload | `zaken_sema::layout` (D-56) | — (opaque; hashed here) |
| `EvalResult` | `zaken_interp` (S7) | demanded by `sig` through `EvalRequest` |

`zaken_sema` cannot depend on `zaken_mir` or `zaken_codegen` (00 §2). The two
body sections are therefore produced by a later crate, and the `layout`
section by `zaken_sema::layout` (D-56), each as
`SectionBuf { entries: Vec<ZkiEntry> }`, and handed to `zki::assemble` by the
driver. The container, sorting and hashing stay here, so there is one encoder
of the file format.

## 4. Data structures

All IDs are `u32` newtypes from `zaken_base`. All tables are arenas per module
(`IndexVec<Id, T>`); there is no per-node heap allocation. Names are interned
`Symbol`s. Interner IDs never appear in hashes or files (INV-RES-7).

### 4.1 Index (S2)

```rust
pub struct DeclTable {
    pub module: ModuleId,
    pub target: TargetId,              // file set it was built from
    pub decls: IndexVec<DeclId, Decl>,
    pub members: IndexVec<MemberId, Member>,
    pub imports: IndexVec<ImportId, Import>,   // per file
    pub files: IndexVec<LocalFileId, FileEntry>, // file name, suffix tag, is_test
    pub by_name: SortedMap<Symbol, DeclId>,    // module-level names, sorted by bytes
    pub splices: Vec<DeclId>,                  // top-level `$(…)`, in source order
    pub header_hash: Hash256,                  // position-free hash of every header
}

pub struct Decl {
    pub name: Symbol,
    pub kind: DeclKind,
    pub export: bool,
    pub file: LocalFileId,
    pub attrs: AttrRange,              // syntax of `@derive`, `@local`, `@must_finish`, …
    pub header: SyntaxRef,             // signature syntax; no body
    pub body: Option<SyntaxRef>,       // for S4; hashed separately
    pub header_hash: Hash256,          // position-free (D-67)
    pub body_hash: Option<Hash256>,
}

pub enum DeclKind {                    // exhaustive; no catch-all (INV-X-4)
    Func,                              // `func`
    ExternFunc { abi: Symbol, captures: Option<Symbol> },
    Struct { view: bool },
    Enum { view: bool },
    Interface,
    Const { typed: bool },
    TypeAlias,
    Extend { target: SyntaxRef },      // inherent `extend T { … }`; members merged into T
    Conformance { generics: Option<SyntaxRef>, target: SyntaxRef, iface: SyntaxRef }, // `extend[…] T: I`
    DeriveHead { target: DeclId, iface: SyntaxRef },   // reserved head from `@derive(I)`
    ModuleSplice,                      // top-level `$(…)`
    Test,                              // `test "name" { … }`
}

pub enum MemberKind { Field { export: bool }, Method { static_: bool }, Case,
                      AssocType { has_default: bool }, AssocConst { has_default: bool } }
pub struct Member { pub owner: DeclId, pub name: Symbol, pub kind: MemberKind,
                    pub file: LocalFileId, pub header: SyntaxRef, pub body: Option<SyntaxRef>,
                    pub header_hash: Hash256, pub body_hash: Option<Hash256> }

pub struct Import { pub file: LocalFileId, pub path: ModulePathSym, pub alias: Symbol /* qualifier */ }
```

Rules applied by `index`:
1. Every `.zk` file in the module directory belongs to it; for target `t` a file
   `name.<tag>.zk` is included iff `tag` matches `t` in the fixed tag table
   (`linux`, `windows`, `macos`, and `posix` = linux ∪ macos). `*_test.zk`
   files are included only in the test configuration.
2. Members of `extend T { … }` blocks in any file are merged into `T`'s member
   list. `T` must be declared in the same module. Duplicate member names are an
   error naming both sites.
3. `@derive(I)` creates a `DeriveHead` immediately: the conformance head is
   known after parsing (08 §8.5), before any generator runs.
4. Naming convention for declarations and members (PascalCase types, functions,
   constants, cases; camelCase fields and parameters) is checked here, with a
   machine-applicable rename.
5. `header_hash` covers the header syntax with no positions at all; trivia and
   comments are excluded, and stored spans are token-relative, so a whitespace
   edit changes no hash (D-67, [02-syntax](02-syntax.md) §3.3). A file rename inside
   the module changes nothing (E10). A body edit changes only `body_hash`.

### 4.2 Resolution

```rust
pub enum Resolution {                  // result of resolving a path
    Local(LocalRef),                   // only in S4
    Item(ItemRef),
    Member(ItemRef, Symbol),
    Module(ModuleId),                  // an import qualifier
    Prelude(LangOrPrelude),
    Predeclared(PrimTy),
    Error,                             // after a diagnostic
}

pub struct ItemRef {                   // stable, position-free identity
    pub package: PackageKey,           // canonical package name + major version
    pub module: ModulePathSym,         // path from the package root, '/'-separated
    pub item: Symbol,
    pub member: Option<Symbol>,
}
```

**Scope chain**, innermost first: locals (S4) → generic parameters → module
declarations → the file's import qualifiers → the Std prelude (09 §9.2) →
predeclared names. Rules:
1. A module declaration may shadow a prelude name in its own module. An import
   qualifier equal to a module declaration name is an error.
2. **Qualified access only.** `fs.ReadText` resolves `fs` to a module and then
   `ReadText` among that module's **exported** items. There are no wildcard
   imports, no re-exports and no relative imports.
3. **Import paths.** The first segment names a package: the importing package's
   own name, `std`, or a dependency key of the root manifest (`json`, `wire`,
   `acme.dev`). The rest is the module directory path.
4. **`internal/`.** Module `p/a/internal/b/...` is importable only from modules
   whose path starts with `p/a/`. Checked at import resolution.
5. **Unused imports** are an error. Uses are collected from S3 (signatures) and
   from S4 read sets (bodies); the check is a per-file product keyed by both.
6. **Exported aliases** (`export type Request = http.Request`) are the facade
   mechanism. An alias is an item with its own `api` entry (§4.7, alias hashing).

**Module graph.** Nodes are modules; edges are imports (union over the target
file sets and the test configuration). It must be acyclic. `module_graph` runs
Tarjan's SCC; any SCC with more than one module, or a self-import, is an error
that lists the cycle in import order. S3 schedules modules by topological
**waves** (the longest-path level), parallel inside a wave.

### 4.3 Signatures (S3)

```rust
pub struct Signature {
    pub item: ItemId,
    pub generics: GenericsId,
    pub receiver: Option<Receiver>,         // methods only
    pub params: IdxRange<Param>,
    pub alloc: Option<AllocParam>,          // `in alloc`
    pub result: TypeId,
    pub result_kind: Kind,                  // from props of `result`
    pub deps: ViewDeps,                     // empty when the result is not a view kind
    pub flows: IdxRange<ChangeFlow>,        // W1, one row per (into, from) pair
    pub fails: ErrorSetId,
    pub attrs: FnAttrs,
}

pub struct Receiver { pub mode: Mode, pub ty: TypeId }      // `self`, `change self`, `take self`
pub enum Mode { Look, Change, Take }
pub struct Param { pub name: Symbol, pub mode: Mode, pub ty: TypeId, pub source: SourceRole }
pub enum SourceRole { NotASource, Source, InheritOnly }    // per 04 §4.3 "which parameters"
pub struct AllocParam { pub name: Symbol }                 // never a dependency source

pub struct ViewDeps {
    pub rule: DepRule,
    pub members: SmallVec<[DepMember; 2]>,  // sorted by source
    pub generic_inherit: BitSet16,          // rule G: params whose type mentions a result type param
    pub like_self: bool,                    // `like(self)`: self is inherit-only
}
pub enum DepRule { NotAView, E1Method, E2SingleChange, E3SingleSource, Explicit, Static, GenericOnly }
pub enum DepSource { SelfRecv, Param(u16) }
pub enum DepMode { Borrow, Inherit }
pub struct DepMember { pub source: DepSource, pub mode: DepMode }

pub struct ChangeFlow { pub into: DepSource, pub from: DepSource }   // W1

pub struct ErrorSet { pub members: Box<[TypeId]> }   // flattened, deduplicated, sorted by stable key
pub struct FnAttrs { pub extern_abi: Option<Symbol>, pub captures: Option<Symbol>,
                     pub budget_steps: Option<u64>, pub lang: Option<LangItem> }

pub struct Generics {
    pub params: IdxRange<GenericParam>,
    pub requires: Option<RequiresId>,       // compile-time predicate, by synthesized item
    pub parent: Option<GenericsId>,         // method inside a generic type
}
pub enum GenericParam { Type { name: Symbol, bounds: BoundList }, Const { name: Symbol, ty: TypeId } }
pub enum Bound { Iface { item: ItemId, args: GenArgsId }, Owned, Shareable }
```

**Dependency resolution** (04 §4.3), computed by `sig::deps` from the
signature alone, in this order:
1. If the result type is not a view kind and mentions no type parameter:
   `NotAView`.
2. An explicit `from(a, b)` gives `Explicit`; `from()` gives `Static`. Every
   named source must have `SourceRole::Source` or `InheritOnly`; naming the `in`
   parameter, a scalar or a `take` parameter of owned kind is an error.
3. Otherwise **E1** (method → `self`), then **E2** (changeable view result and
   exactly one `change` parameter), then **E3** (read-only view result and
   exactly one parameter that can be a source).
4. Rule **G** is computed independently: every parameter whose type mentions a
   type parameter occurring in the result goes into `generic_inherit`. If the
   result's type mentions only type parameters and steps 2–3 found nothing,
   the rule is `GenericOnly` and no `from` is needed.
5. Otherwise **E4**: error "`from(…)` required", carrying the candidate list.
   The exact set is offered as a fix by S4 after the body is checked (the
   fix needs the body; the error does not).

**Mode per member** (exactly R9 of [06-borrowck](06-borrowck.md)): `Inherit`
iff the source is a view-kind `take` parameter; or rule G gives the member; or
the source's type is a shared view (`str`, `[]T`, `view T`, `view any I`, or a
view struct or enum whose view fields are all shared **and which owns no
non-Copy field**) **and the result contains no `change` view**; or `like_self`
and the source is `self`. Otherwise `Borrow`. `Words(): List[str]` therefore
inherits, and a view struct with an owned field lends by borrow (H24).

**Conformance check of boundary facts** (R6, D-90): for each member of an
`extend T: I`, SIG compares the implementation's `ParamMode`s, `DepSpec` and W1
flows with the interface member's after substituting `Self := T` and keeping
`Self` opaque in the flow test. Modes must be equal, the implementation's
sources a subset with inherit only where the interface inherits, and its flows
a subset; otherwise ZK0116. Generic and `any I` callers rely on the interface
signature, so this check is what makes that reliance sound. Rule F
(calls through function values) is a call-site rule owned by
[06-borrowck](06-borrowck.md); it needs no signature data beyond the function
type.

**W1 flows.** For each `change` parameter (or `change self`) `p` and each other
parameter `q` whose type is a view kind or mentions a type parameter: add
`ChangeFlow { into: p, from: q }` iff the declared type of `p` contains, as a
sub-term, the type of `q` or a type parameter that `q`'s type is. The check is a
structural occurrence test on `TypeId`s. `List[T].Push(change self, take x: T)`
gets one row; `File.Write(change self, buf: []byte)` gets none.

**Error sets** (R1): members are resolved, aliases expanded, nested sets
flattened, duplicates removed, sorted by the stable type key (§4.7). Each member
must be `Owned` (a declared type whose kind is not view) or a type parameter
bounded `Owned`; `Never` is the empty set. Nothing is inferred.

**Parameter names are API.** Named arguments (03 §3.14) bind by name, so a
renamed parameter breaks callers. Names go in `api`, not `tooling` (09 §9.4).
There are no default parameter values; named arguments only reorder (D-40).

### 4.4 Type properties

```rust
pub struct TypeDef {
    pub item: ItemId, pub generics: GenericsId,
    pub shape: TypeShape,                      // Struct{fields} | Enum{cases} | Alias{target}
    pub declared: DeclaredProps,
    pub props: PropsScheme,
}
pub struct DeclaredProps { pub view: bool, pub local: bool, pub shareable: Option<Symbol /*reason*/>,
                           pub must_finish: bool, pub copy: bool /* @derive(Copy) */,
                           pub repr_c: bool }

pub enum Kind { Scalar, Owned, View { exclusive: bool } }   // exclusive ⇒ move-only
pub struct TypeProps { pub kind: Kind, pub copy: bool, pub local: bool,
                       pub needs_drop: bool, pub must_finish: bool, pub has_user_drop: bool }

pub enum PropBit { Const(bool), AnyArg(BitSet16), ConstOrAnyArg(bool, BitSet16), AtInstance }
pub struct PropsScheme { pub kind_view_if: PropBit, pub exclusive_if: PropBit, pub copy: PropBit,
                         pub local: PropBit, pub needs_drop: PropBit, pub must_finish: PropBit,
                         pub has_user_drop: bool }
pub struct ArgProps { pub kind: Kind, pub copy: bool, pub local: bool,
                      pub needs_drop: bool, pub must_finish: bool }
pub type InstanceProps = TypeProps;
```

Computation (`props`), per type definition SCC within a module (types of
other modules are already final):
1. **Kind.** A non-`view` struct or enum is `Owned` unless it is a scalar enum
   (no payloads) or a `@derive(Copy)` struct of scalars (`Scalar`). A
   `view struct`/`view enum` is `View`. A generic instance is a view if any
   argument is a view kind (`kind_view_if = AnyArg(params)`). `[N]T` has `T`'s
   kind; tuples take the join (View > Owned > Scalar). Static views count as
   owned for containment (04 §4.3).
2. **Containment check.** A field or payload of view kind in a non-`view` type
   is error **ZK0110**. For a field whose type mentions a type parameter `T` of
   a non-`view` generic type, nothing is required: the instance becomes a view
   kind (rule above).
3. **Copy.** `@derive(Copy)` requires every field Copy, no `change` view, no
   `Drop` conformance.
4. **`local`.** Computed as "any field is `local`", with `Cell`, `RefCell`,
   `Shared`, `Weak` and raw pointers `local` by their declarations. Exported
   types **declare** `@local`; the check is computed ⊑ declared (declaring
   `@local` on a type that computes non-local is allowed, to reserve the right).
   An exported type that computes `local` without declaring it is an error
   with a fix. `@shareable("reason")` overrides to non-local; it counts as
   `unsafe` code for `[unsafe] allow` (09 §9.6).
5. **needs-drop** = has a `Drop` conformance (looked up in the type's own
   package) or any field needs drop. **must-finish** = `@must_finish` declared.
   A type with a must-finish field must itself be `@must_finish`.
6. **Must-finish as a type argument** is an error (04 §4.5), except for the
   lang items `Option` and `Result`, whose scheme propagates must-finish
   structurally (`must_finish = AnyArg`).
7. **Type-function fields** (`store: $(StorageFor(T))`) have props
   `AtInstance` for needs-drop and Copy; their kind and `local` come from the
   type function's declared `requires result:` bounds (`Owned`, `Shareable`), and
   default to view and local when unbounded. They are resolved at
   instantiation by S8, which evaluates the type function.
8. Recursion: properties are a monotone fixpoint over the SCC, starting from
   (Scalar, false…). Direct recursion without indirection is an error with a
   fix (06 §6.8).

**`instance_props`** is the only function that computes instance properties.
It lives here, in `zaken_sema::props`, because `zaken_sema` cannot depend on
`zaken_mir`; `zaken_mir::mono` calls it and caches the result as the
`InstanceProps` fact, and S4/S6 call it directly on the generic types they
check. It is pure, total and allocation-free: O(number of properties ×
argument count).

### 4.5 Coherence

```rust
pub struct ConfHead { pub generics: GenericsId, pub ty: TypeId, pub iface: ItemId,
                      pub iface_args: GenArgsId, pub origin: ItemRef }
pub struct ConformanceIndex {          // visible to one module
    pub module: ModuleId,
    pub by_iface: SortedMap<StableItemKey, Vec<ConfEntryRef>>, // bucketed by interface
}
pub enum ConfAnswer { Present { entry: ConfEntryRef, hash: Hash256 }, Absent }
```

1. **Visibility.** A body in module `M` sees the conformances declared in `M`
   and in every module `M` imports transitively (including Std). A
   conformance declared in a module `M` does not import is invisible to `M`.
   This keeps lookups a function of the upstream closure, so no module ever
   waits for a downstream one. It is sound because Zaken has no negative
   reasoning: an absent conformance can only cause a rejection. Overlap and
   the orphan rule are checked per package, and a module's own declarations
   may shadow prelude names (D-43).
2. **Orphan rule (per package).** A conformance `T: I` must be declared in the
   package that declares `T`'s head item or the one that declares `I`. A
   blanket conformance (`extend[T: Display] List[T]: Display`) must be in the
   package of `I` or of the generic type's head.
3. **Overlap (per package).** Two heads overlap if they unify, ignoring bounds.
   `package_coherence` buckets all heads of the package and its dependencies'
   heads for the same interface by the type head constructor, and unifies
   within buckets. Cross-package overlap cannot arise: whichever of `T`'s and
   `I`'s packages declares the conformance must import the other, and
   packages are acyclic, so only one of them can declare it.
4. `package_coherence` is a per-package diagnostic product. It runs after S2
   and S3 of all modules in the package and **gates no body**; a failure fails
   the build.
5. **Lookups record their answer.** `lookup_conformance` records `(type key,
   interface key) → Present(hash) | Absent` in the caller's read set. Absent
   answers are never stored in `.zki`: the reader's key covers them (09 §9.4
   says "present or absent"; this is how that is realized).
6. Lookups match blanket heads by one-way matching (heads against the
   concrete type), depth-limited to 64 nested obligations; exceeding it is an
   error, not a hang.

### 4.6 Evaluation demanded by S3 and taint

S3 demands an evaluation for: a constant used in a type (array length, `const`
generic argument), a `requires` predicate in a signature it checks, a type
function application appearing in a signature (rare; usually only at
instantiation) and every **module splice** of the module. Derives are **not**
evaluated in S3: the conformance head is reserved at S2 and its method
signatures come from the interface, so derived bodies are produced on demand
for S4. A deriver's interface may declare associated types and constants only
with defaults, so the signature phase never runs a deriver (D-42).

```rust
pub struct EvalRequest {
    pub root: ItemRef,              // the function to call
    pub args: Box<[ConstValueRef]>, // already-evaluated constants
    pub forbidden_module: ModuleId, // the requesting module
    pub purpose: EvalPurpose,       // TypeConst | Requires | TypeFn | ModuleSplice
}
pub struct EvalResult { pub value: ConstValueRef, pub tainted_target: bool,
                        pub tainted_options: bool, pub reads: EvalReadSet }
```

1. **Upstream only.** The interpreter refuses to load any body of
   `forbidden_module` (or any module downstream of it, which is impossible by
   acyclicity). The first such load fails the evaluation with a diagnostic
   that names the call path. Arguments that are function values referring to
   items of `forbidden_module` are rejected before evaluation.
2. **Taint.** `EvalResult` carries two bits, set when the evaluation read
   `build.Target` or `build.Options`, and propagated through every constant
   computed from a tainted one.
   - An **Options**-tainted value in an exported signature, an exported
     constant or the layout of an exported type is an error in every module
     (09 §9.5: options change bodies only; D-46).
   - A **Target**-tainted value there is an error outside a platform-named
     module. A module is platform-named iff a segment of its path is a tag from
     the fixed table (`linux`, `windows`, `macos`, `posix`, `x86_64`, `aarch64`).
3. **Exported constant values** are split: the constant's type is an `api`
   entry produced by S3; its **value** is a separate `ConstValue` entry
   produced by S7 after the module's own bodies are checked (08 §8.2 allows
   `const CrcTable = MakeCrcTable()` with a same-module callee). Readers that
   only type-check against the constant read the type entry; readers that use
   the value in a type, a `const if`, a `const` argument or an evaluation read
   the value entry. A constant whose value is used in a signature of its own
   module must be computable from upstream functions only (rule 1).

### 4.7 The `.zki` format

One file per (module, target). Every integer is little-endian. Fixed-width
fields are used in the header and tables; ULEB128 is used for counts and
lengths inside entry payloads. Strings are ULEB128 length plus UTF-8 bytes,
NFC-normalized by the lexer.

```
ZkiFile   := Header SectionDir[5] Section[5]
Header (128 bytes):
  magic            [u8; 8]  = "ZAKENZKI"
  format_version   u32      = 1         // container layout
  encoding_version u32                  // TypeEnc + MIR codec + layout codec; bumped with any change
  compiler_id      [u8; 16]             // BLAKE3 of the compiler's version string, truncated
  target           u32                  // index into the fixed target table
  flags            u32                  // bit 0: test configuration
  assembly_key     [u8; 32]             // hash of the five section inputs' keys (S3 api, S7 values,
                                        // S6 bodies, S9 layout, tooling); the file is final only at assembly
  module_path_hash [u8; 32]             // BLAKE3 of the canonical module path (path itself is in tooling)
  reserved         [u8; 24] = 0
SectionDir[i] (64 bytes): kind u32, entry_count u32, offset u64, length u64,
                          section_hash [u8; 32], reserved [u8; 8]
Section   := KeyRow[entry_count] KeyBytes Payloads
KeyRow (56 bytes): key_off u32, key_len u32, body_off u64 (from Payloads start),
                   body_len u32, reserved u32 = 0, entry_hash [u8; 32]
```

Header: 8 + 4 + 4 + 16 + 4 + 4 + 32 + 32 + 24 = 128 bytes. Sections are laid
out in kind order, each 8-byte aligned, with zero padding. Rows are sorted by
`KeyBytes` (bytewise), so a reader finds an entry by binary search without
decoding others.

**Section kinds**: 1 `api`, 2 `layout`, 3 `inline`, 4 `comptime`, 5 `tooling`.

**Entry keys** (`KeyBytes`): one tag byte, then names joined by `0x00`:

| Tag | Entry | Section(s) |
| --- | --- | --- |
| `F` | exported function | api, comptime (non-generic) or inline (generic) |
| `T` | exported struct/enum | api, layout |
| `I` | exported interface | api, inline (default methods) |
| `M` | `Type\0Method` or `Iface\0Method` | api, comptime or inline |
| `C` | conformance: canonical encoding of the head | api, inline (generic) |
| `K` | constant (type) | api |
| `V` | constant value | api |
| `A` | exported alias | api |
| `R` | synthesized `requires` predicate of an item | inline |
| `P` | private closure member (`P` + private item path) | layout, inline, comptime |
| `D` | documentation / spans / tooling data of an item | tooling |

**Canonical type encoding** (`TypeEnc`), used in every payload and every hash:

| Tag | Type | Payload |
| --- | --- | --- |
| 0x01 | integer | u8: bit 7 signed, bits 0–6 width log2 (`int` = i64, `byte` = u8, `usize`/`isize` own codes 0x7E/0x7F) |
| 0x02 | float | u8 width |
| 0x03/0x04/0x05/0x06 | `bool`/`rune`/`void`/`Never` | — |
| 0x10/0x11 | `[]T` / `change []T` | T |
| 0x12 | `str` | — |
| 0x13/0x14 | `view T` / `change T` | T |
| 0x15 | `static` view | inner view encoding |
| 0x18 | `[N]T` | ConstEnc, T |
| 0x19 | tuple | count, T* |
| 0x20 | function type | u8 mode (view/change/take), u8 local, count, params T*, result T, error set |
| 0x21 | `any I` | u8 mode (view/change), interface ref, sorted associated bindings |
| 0x22 | `*T` | T |
| 0x30 | nominal | ItemRefEnc, count, GenArgEnc* (`?T` is `Option[T]`) |
| 0x31 | generic parameter | u8 depth (0 = innermost), u16 index |
| 0x32 | associated type | base T, interface ref, name |
| 0x33 | type-function projection | ItemRefEnc, GenArgEnc* |
| 0x34 | `Self` | — |

`ItemRefEnc` = package key string, module path string, item name, optional
member. Aliases are **expanded** in every encoding, so an item's encoding
depends on what it means, not on how it was spelled. Error sets encode as a
count plus member encodings, already sorted. Constant values (`ConstEnc`)
encode scalars as fixed-width little-endian, strings as length plus bytes,
arrays and structs as counts plus fields in declaration order.

**`api` payloads** (fields in this fixed order):
- `F`/`M`: generics (params, bounds sorted by encoding, `requires` reference),
  receiver mode, params (name, mode, type), alloc flag, result type, result
  kind, `ViewDeps` (rule byte, members sorted, `generic_inherit`, `like_self`),
  flows (sorted), error set, attrs.
- `T`: generics, shape (struct: exported fields sorted by name with types, a
  `has_private_fields` flag; enum: cases sorted by name with payload names and
  types), declared props, the full `PropsScheme`.
- `I`: generics, required interfaces, members sorted by name (methods with
  signatures and a has-default bit, static functions, associated types with
  bounds and default presence, associated constants with types), dyn-compatible
  bit (computed from the signatures, 06 §6.3), deriver reference.
- `C`: head, associated type bindings, associated constant types and value
  hashes.
- `K`: type. `V`: `ConstEnc` value and its two taint bits.
- `A`: generics, expanded target encoding.

**`layout` payloads** (encoded by `zaken_sema::layout`, D-56): for a non-generic
exported type, size, alignment, field offsets in declaration order (private
fields included, unnamed), the enum tag encoding and niche; for a generic
exported type, the **recipe**: the full field list including private field
types as `TypeEnc` over parameters, plus `@repr`, so an importer computes
instance layouts itself. Private types reachable from `inline` bodies get `P`
entries.

**`inline` and `comptime` payloads** (encoded by `zaken_mir::zki_body`): the
checked MIR of the item in the form S7 and S8 consume (defined in
[05-mir](05-mir.md)), followed by the closure list.

**Hashing.** BLAKE3 in derive-key mode with context
`"zaken.zki.v1.<section>"`:

1. `entry_hash(api item) = H(KeyBytes ‖ payload)`.
2. **Alias:** `entry_hash(A) = H(KeyBytes ‖ payload ‖ api_hash(target head item))`,
   recursively for alias chains. A change to the target's definition therefore
   changes the alias entry, and every reader that recorded the alias re-checks
   (E6b).
3. Other items do **not** fold in the hashes of the items they mention. Readers
   record the items they read themselves (04-types-hir §3.4). Type properties
   of mentioned types reach downstream keys through the HIR props digest
   (04-types-hir INV-TYP-13).
4. `entry_hash(inline/comptime item) = H(KeyBytes ‖ MIR payload ‖ sorted
   closure member hashes)`.
5. `section_hash = H(kind ‖ for each row in key order: key_len ‖ KeyBytes ‖
   entry_hash)`. The module's interface hash is the `api` section hash; the
   file hash covers sections 1–4, never `tooling`.

**Closure rule.**
- `inline` holds every exported generic function and method, every generic
  conformance's methods, every exported interface's default methods, every
  exported type function, every `requires` predicate of an exported item, and
  the **private closure**: the private generic functions, private type
  functions and private default methods those bodies reach, as `P` entries.
  Private **non-generic** callees are referenced by link symbol, not copied.
  Private types those bodies construct get `P` entries in `layout`.
- `comptime` holds every exported non-generic function and method, plus the
  private closure of **all** callees (generic and non-generic), as `P` entries:
  the interpreter cannot call native code. Callees in other modules are
  referenced by `ItemRefEnc` and resolved through that module's own `comptime`
  or `inline` entry. Generic items are evaluated from their `inline` entry and
  are never duplicated into `comptime`.
- A `P` entry appears once per section and is shared; its hash is computed
  once. An exported entry lists its closure as indices into the section's `P`
  rows.
- **Materialization.** In the build cache, `comptime` entries are produced per
  item on demand (an importer's evaluation demands `comptime(item)`). A `.zki`
  file written for distribution with the toolchain (Std) contains every entry.

**Determinism.** Rows are sorted by `KeyBytes`, never by interner IDs or
hash-map order. Sets inside payloads are sorted by their encodings. No span,
path, timestamp or host datum appears outside `tooling`; `tooling` stores spans
relative to the package root.

**Versioning.** `format_version` changes with the container layout;
`encoding_version` with any payload codec (type encoding, MIR codec, layout
codec). A reader accepts a file only if both equal its own and `compiler_id`
matches. Any mismatch means "not present": the driver rebuilds. There is no
migration and no compatibility promise; `.zki` is never a distribution format
for third-party packages.

**Import verification** (`zki::open`), given `ZkiExpect { assembly_key,
target, compiler_id, versions }`:
1. Check magic, versions, `compiler_id`, `target` and `assembly_key`; any
   mismatch → `ZkiError::Stale` (rebuild silently).
2. Recompute every `section_hash` from its rows; mismatch →
   `ZkiError::Corrupt`.
3. Verify an entry's `entry_hash` against its bytes **when the entry is first
   decoded** (lazy), so opening Std costs O(rows), not O(bytes).
4. For the toolchain's Std files, `assembly_key` is checked against the hash list
   shipped with the toolchain. `Corrupt` on Std is a hard error ("toolchain
   files are damaged"); on a cache product it discards the file and rebuilds.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-RES-1 | **S2 reads only syntax.** `DeclTable` is a function of the module's syntax trees for one file set. | Key-completeness test (INV-X-2): mutate every input, compare keys; query instrumentation shows S2 demands nothing else |
| INV-RES-2 | **S3 never reads a body of its own module.** Signatures, type properties and the conformance index depend only on declaration headers, upstream `api` entries and upstream evaluations. | Query-dependency instrumentation (INV-X-5): no S3 query of module M depends on S4/S5/S6/S7 of a body of M; the interpreter's `forbidden_module` guard |
| INV-RES-3 | **No unresolved name leaves S3.** Every type in a `Signature`, `TypeDef` or `InterfaceDef` is a resolved `TypeId` or `TypeKind::Error` with a diagnostic emitted. | Debug assertion on S3 products; fuzzing |
| INV-RES-4 | **Modules form a DAG.** | `module_graph`; corpus `resolve/cycles` |
| INV-RES-5 | **One interface per module across targets.** For a module with target-suffix files, the `api` section hash, computed **without the `V` entries whose Target-taint bit is set**, is equal for every target the package supports. Those `V` entries can exist only in platform-named modules (INV-RES-14), whose constant values may legitimately differ per target; their types (`K` entries) may not. | `identical_interface` check (§7, item 4); corpus `resolve/targets` |
| INV-RES-6 | **Canonical `.zki`.** Two runs with any thread count produce byte-identical files; `decode(encode(x)) = x`; `encode(decode(b)) = b`. | Double-run test (INV-X-1); a round-trip property test over generated signatures |
| INV-RES-7 | **No interner ID, position or host datum in a hash or a non-tooling section.** | A test that writes the same module under two interner seeds and two directory roots and compares bytes; E1 |
| INV-RES-8 | **Per-item locality.** Editing one declaration changes only its own `api` entry, the `api` entries of aliases that reach it, and the `inline`/`comptime` entries whose closure contains it. | E-scenario counters E3, E4b, E6, E6b (§10) |
| INV-RES-9 | **Declared ⊒ computed.** Kind and `local` of every exported type are at least what its fields compute; must-finish containment holds; no view field in an owned type. | `props` checks; corpus `props/` |
| INV-RES-10 | **Type-definition facts are in `api`.** needs-drop, must-finish, kind, `local` and Copy of every exported type are in its `T` entry, so a private field edit that flips one changes `api`. | E5b counter test: the `T` entry hash changes; E5a: it does not |
| INV-RES-11 | **Instance properties have one function.** Only `props::instance_props` computes properties of instances. | Architecture test (INV-X-3): no other module constructs `InstanceProps`; `instance_props` is `#[must_use]` and pure |
| INV-RES-12 | **Coherence.** No two visible conformance heads overlap; every conformance satisfies the per-package orphan rule. | `package_coherence`; corpus `coherence/` |
| INV-RES-13 | **Lookups are recorded.** Every conformance lookup, inherent-member lookup and constant-value read by S3 or S4 appears in the reader's read set with its answer hash (or `ABSENT`). | Key-completeness test; E6c |
| INV-RES-14 | **Taint stays out of public facts.** No Options-tainted value, and no Target-tainted value outside a platform-named module, appears in an exported signature, constant or layout. | Taint check in `sig`; corpus `comptime-sig/taint`; E7 (0 `api` changes) |
| INV-RES-15 | **Dependencies are signature-local.** `ViewDeps` and `ChangeFlow` are a function of the signature text and the resolved types it mentions; E4 is always an error, never a silent union. | Table test of every row in 04 §4.3 and H1–H23; fuzzing the default function against a brute-force reference |
| INV-RES-16 | **A rejected `.zki` is never used.** Version, key or hash mismatch makes the file absent. | Corruption test: flip one byte per section; the build must rebuild or fail cleanly |
| INV-RES-17 | **One producer.** Only `sig` constructs `Signature`, only `props` constructs `TypeProps`, only `coherence` constructs `ConformanceIndex`, only `zki` writes containers. | Rust privacy; architecture test |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-RES-1 | Index every declaration form of 03 §3.3–§3.11, merge `extend` blocks, reserve derive heads | Corpus `index/` passes; every declaration form in 03 appears in at least one case |
| REQ-RES-2 | Resolve qualified imports, aliases, prelude, `internal/`, unused imports, cycles | Corpus `resolve/` with one negative case per rule |
| REQ-RES-3 | Record E1–E4, G, `from`, `like`, Borrow/Inherit modes and W1 flows exactly as 04 §4.3 | A table test with one row per rule and one per H-case; the M1 prototype uses the same function |
| REQ-RES-4 | Flatten, deduplicate and sort error sets; reject non-owned members | Corpus `sig/errors` |
| REQ-RES-5 | Compute `TypeProps` and check declarations; compute `instance_props` | Corpus `props/`; a property test: `instance_props` is monotone in its arguments |
| REQ-RES-6 | Conformance index with visibility, orphan and overlap rules | Corpus `coherence/` |
| REQ-RES-7 | S3 evaluations restricted to upstream; taint enforced | Corpus `comptime-sig/` |
| REQ-RES-8 | `.zki` writer and reader as specified in §4.7 | Round-trip and corruption tests; INV-RES-6, -16 |
| REQ-RES-9 (perf) | **S2 throughput** ≥ 1M source lines/s per core (headers only) | Benchmark suite, five shapes at 100K lines. **E**: S2 is ≤ 5% of the T1 front-end budget (50K lines/s/core) |
| REQ-RES-10 (perf) | **S3 cost** ≤ 10% of front-end CPU time on the generated shapes; S3 wall time on the critical path ≤ 5 ms per module-graph wave at 100K lines | `--timings` stage breakdown. **E** from T3 (0.5 s cold check of 100K lines) |
| REQ-RES-11 (perf) | **Signature edit** (E6): S3 re-runs only for the edited module and for downstream modules whose S3 read the item; early cutoff stops at unchanged entries | Work counters: `sig.items_resolved`; contributes to T9 (≤ 0.3 s + 20 ms·k) |
| REQ-RES-12 (perf) | **Std import** (T14 ≤ 20 ms): opening all of Std's `.zki` files costs O(rows), ≤ 0.1 ms per module; decoding an entry ≤ 2 µs at the median | Benchmark `std-open`; counters `zki.rows_scanned`, `zki.entries_decoded` |
| REQ-RES-13 (perf) | **Allocation**: S2 and S3 allocate from per-module arenas; heap allocations per module ≤ 32 plus arena chunk growths | Allocation counter per stage (00 §7); 10% regression gate |
| REQ-RES-14 (perf) | **Multi-target cost** is paid only by modules with target-suffix files | Counter `sig.target_variants` = number of (suffix module × supported target) |
| REQ-RES-15 | Determinism under any thread count | INV-X-1 double-run and randomized-thread tests |

## 7. Algorithms

1. **Indexing.** One linear walk over each file's top-level syntax nodes; a
   sort of names by bytes per module. O(n log n) in declarations. *Rejected:*
   a global name table across modules (forces global invalidation).
2. **Module graph.** Tarjan SCC over import edges, O(V + E); waves by longest
   path. *Rejected:* allowing cycles and checking SCCs together (Buk's
   package-wide SCC).
3. **Signature resolution.** A memoized query per item; within a module, items
   are resolved on demand, so declaration order is irrelevant. Alias cycles
   are detected by an on-stack mark and reported. O(size of headers).
4. **Identical interface across targets.** For each module with suffix files,
   run S2/S3 once per supported target (the `[package] targets` list,
   default the four 1.0 targets, D-46) and compare `api` section hashes
   (excluding Target-tainted `V` entries, INV-RES-5); on a
   mismatch, diff the sorted rows and report each differing entry with the
   targets involved. Std ships its platform modules' interfaces for all
   supported targets, so no foreign toolchain is needed (D-Q11). Cost: (#targets
   − 1) extra S2/S3 runs for those modules only.
5. **Type properties.** Tarjan SCC over the type-definition graph of the
   module, then a monotone fixpoint on a lattice of height ≤ 3 per property:
   O(fields × 3). *Rejected:* inferring kind or `local` from use (Buk's
   body-derived facts; B-F1).
6. **Dependency defaults.** A pure function over `(params, receiver, result,
   explicit from, like)`: O(params). *Rejected:* a union default for E4
   (04 §4.3); body-inferred dependencies (P3).
7. **Coherence.** Bucket heads by (interface, type head constructor); unify
   within buckets: O(h + Σ bucket²), with buckets small in practice. Lookup is
   a binary search in the bucket followed by one-way matching. *Rejected:*
   storing negative conformances (unbounded); a trait solver with search
   (no overlap and no specialization make it unnecessary).
8. **Hashing and encoding.** One canonical encoder writes both the file bytes
   and the hash input, so they cannot diverge. BLAKE3 with per-section
   derive-key contexts. *Rejected:* a global string table in the file
   (inserting a string shifts indices and changes unrelated entries' hashes);
   a textual interface format (slow to read, ambiguous canonical form);
   folding mentioned items' hashes into every entry (transitive invalidation
   chains).
9. **Reading.** `mmap` plus binary search over fixed-size key rows; lazy decode
   with hash check on first decode.

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-RES-1 | An alias entry omits its target's hash; a reader of the alias keeps stale results after the target changes | wrong code | E6b counter test; key-completeness test | Fix the encoder; regression test in the same change |
| FAIL-RES-2 | A type-definition property is missing from the `T` entry; E5b leaves stale accepted code | wrong code | E5b test; INV-RES-10 | Same |
| FAIL-RES-3 | Sorting by interner ID or hash-map order; files differ across runs | internal error (non-determinism, cache misses) | Double-run test | Fix; add the field to the canonical-order test |
| FAIL-RES-4 | A dependency default picks the wrong source (E3 with two sources, mode Inherit where Borrow is required) | wrong code (unsound borrow acceptance) | Table test; M1 lattice and oracle; fuzzing against the reference function | Soundness-core review; design amendment if the rule text is at fault |
| FAIL-RES-5 | An S3 evaluation reaches a body of its own module | false rejection (with a clear diagnostic) or a query cycle (internal error) | `forbidden_module` guard; cycle detector in the driver | Diagnostic names the call path and the rule (08 §8.2) |
| FAIL-RES-6 | Private details leak into `api` (field order, private names), so the cross-target check fails spuriously or E5a invalidates importers | false rejection / performance cliff | E5a counter; `resolve/targets` corpus | Move the datum to `layout` or `tooling` |
| FAIL-RES-7 | A corrupted cache `.zki` | internal error | Hash verification (INV-RES-16) | Discard and rebuild; Std corruption is a hard error |
| FAIL-RES-8 | Many blanket conformances make overlap checking quadratic | performance cliff | `coherence.unify_pairs` counter on the benchmark suite | Finer buckets (by first argument head) |
| FAIL-RES-9 | Deep blanket chains in lookup | performance cliff / hang | Depth limit 64 | Error naming the chain |
| FAIL-RES-10 | Too many S3 evaluations (module splices calling expensive generators) | performance cliff | `sig.evals` counter and evaluation step budgets (08 §8.2) | Budget error naming the evaluation |
| FAIL-RES-11 | Missing read record on an absent lookup (inherent member or conformance) | wrong code (stale resolution after E6c) | E6c test; key-completeness test | Fix the recorder call site |
| FAIL-RES-12 | Taint not propagated through a constant chain | wrong code (target-dependent public interface) | `comptime-sig/taint` corpus; cross-target check catches the visible part | Fix propagation in `EvalResult` handling |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-RES-M0-1 | M0 | `zaken_sema` module skeleton (`index`, `resolve`, `sig`, `props`, `coherence`, `zki`) with private fact constructors registered in the architecture test | Architecture test passes; file and function budgets hold |
| DEL-RES-M1-1 | M1 | `sig::deps` and the W1 flow function as standalone pure functions over a toy type representation, used by the borrow prototype | Table test of every 04 §4.3 rule and H1–H23 signature; the prototype links the same code |
| DEL-RES-M2-1 | M2 | S2 `index` with target file selection, derive heads, naming check | REQ-RES-1; REQ-RES-9 measured on the benchmark suite |
| DEL-RES-M2-2 | M2 | `resolve` and `module_graph` | REQ-RES-2; INV-RES-4 |
| DEL-RES-M2-3 | M2 | S3 `sig` (signatures, generics, bounds, deps, flows, error sets) and `props` (`TypeProps`, `instance_props`) | REQ-RES-3/4/5; INV-RES-9/10/11/15 |
| DEL-RES-M2-4 | M2 | `coherence` with visibility, orphan and overlap checks | REQ-RES-6; INV-RES-12/13 |
| DEL-RES-M2-5 | M2 | `.zki` container, `api` and `tooling` sections, the `layout`/`inline`/`comptime` slots, reader and verification | REQ-RES-8; INV-RES-6/7/16; E1, E2, E3, E5a, E5b, E6, E6b, E6c invariants pass on the benchmark suite |
| DEL-RES-M2-6 | M2 | S3 evaluation of scalar constants in types via `zaken_interp`, with the upstream guard | `comptime-sig/` scalar cases; INV-RES-2 |
| DEL-RES-M2-7 | M2 | `layout`: the pure, target-parametrized layout function implementing [09-codegen](09-codegen.md) §7.3 items 1–6, 8, 9, and the `.zki` `layout` payload (D-56) | `TypeQuery` folds agree with C `sizeof`/`alignof` for `@repr(C)` types on all targets; one implementation (grep-checked) |
| DEL-RES-M3-1 | M3 | W1 flows and `ViewDeps` consumed by the borrow analysis on real MIR; any mismatch found by the lattice is fixed here or by amendment | Lattice axes "route" and "holder: change parameter written by the callee" pass with the oracle |
| DEL-RES-M4-1 | M4 | Std precompiled `.zki` shipped with the toolchain; Std file verification; cross-target identical-interface check on Std's `os` modules | T14 ≤ 20 ms (gate); INV-RES-5 on all four 1.0 targets |
| DEL-RES-M4-2 | M4 | Basic derive: reserved heads for `Eq`, `Hash`, `Copy`, `Debug`; generic derive heads with the fieldwise bound | Corpus `derive/heads`; E5a/E5b with derived conformances |
| DEL-RES-M5-1 | M5 | Module splices, type functions in field types, `requires` predicates, taint, registry splices | REQ-RES-7; INV-RES-14; E7, E11, E12, E13 invariants; T9 (gate) |
| DEL-RES-M6-1 | M6 | `zaken api diff` over two `.zki` sets (per-entry diff by key) and the `tooling` section for LSP hover and go-to-definition | `api diff` reports exactly the changed entries on a scripted history; T12 support |
| DEL-RES-M7-1 | M7 | `.zki` format v1 frozen and documented as an appendix to this document; edition policy for `api`-visible changes | Review against the edition policy (14-process) |

## 10. Tests

**Corpus families** (`tests/corpus/`): `index/`, `resolve/` (imports, aliases,
`internal/`, unused imports, cycles, `targets/` with suffix files), `sig/`
(defaults E1–E4, G, `from`, `like`, flows, error sets, named parameters),
`props/` (kind, Copy, `local`, needs-drop, must-finish, ZK0110), `coherence/`
(orphan, overlap, blanket, visibility), `comptime-sig/` (upstream rule, taint,
splices), `zki/` (round trip, corruption, determinism; driven by the test
runner, not by source headers).

**Lattice axes** (13-testing) that depend on this subsystem: *route* (direct,
helper, interface, generic: the signature facts each route reads), *holder:
`change` parameter written by the callee* (W1 flows), *view producer: generic
instance* (rule G, `instance_props`).

**Benchmark scenarios** (12 §12.6) owned or co-owned here, with the invariant
checked:
- E3b: only the evaluations that called the item re-run (`comptime` entry key).
- E4 / E4b: only instances whose `inline` closure contains the edited item
  re-instantiate; no `api` entry changes.
- E5a: only the `layout` entry changes; 0 bodies re-checked.
- E5b: the `T` entry changes; re-checked bodies ≤ the bodies whose read set or
  props digest contains the type.
- E6: re-checked bodies ≤ readers of the item. E6b: alias readers included.
- E6c: only bodies that recorded the (type, interface) lookup re-check.
- E7: 0 `api` entries change (taint rule).
- E10: 0 changes for a file rename without a suffix change.
- E13: only the registry splice re-runs, keyed by declaration names and
  attributes.
- Wall-time targets: T9 (gate M5), T14 (gate M4); REQ-RES-9/10 as warnings.

## 11. Review checklist

1. Does the change name its DEL, INV and REQ IDs?
2. Does any new datum in a non-`tooling` section contain a position, path,
   interner ID or hash-map order? (INV-RES-7)
3. Does every new lookup record its answer, including `Absent`? (INV-RES-13)
4. Does any S3 code path demand a body or an evaluation that could reach the
   own module? (INV-RES-2)
5. If `ViewDeps`, flows or `instance_props` changed: is the 04 §4.3 table test
   updated, and has the change had soundness-core review?
6. Does a new type property enter the `T` entry and `PropsScheme`? (INV-RES-10)
7. Is every match over `DeclKind`, `MemberKind`, `TypeEnc` tags or
   `DepRule` exhaustive? (INV-X-4)
8. Are new encodings covered by the round-trip test and versioned
   (`encoding_version` bumped)?
9. Do file and function budgets still hold (≤ 1,500 / ≤ 200 lines)?
10. Are allocation counters for S2/S3 within 10% of the previous baseline?

## 12. Open items

Each item is a contradiction found in 00 or the chapters, with the resolution
this document applies. Items marked **Closed** are settled by 00 or by a
decision in [../17-open-questions.md](../17-open-questions.md).

1. **Closed (00 §5).** Instance-property function home. The pure function is
   `zaken_sema::props::instance_props`; `mono` caches its results. 00 §5 now
   says so.
2. **Closed (D-56, 00 §2 and §5).** `.zki` assembly. `zaken_sema::zki` owns the
   container, `api`, `tooling` and hashing; the `layout` payload comes from
   `zaken_sema::layout`, the `inline`/`comptime` payloads from
   `zaken_mir::zki_body`; the driver assembles.
3. **Exported constant values (09 §9.4 vs 00 §3).** 09 puts constant values in
   `api`, which S3 builds before bodies; 08 §8.2 allows a constant computed by
   a same-module function. Resolution: separate `K` (type, S3) and `V` (value,
   S7) entries (§4.6). **Closed:** 09 §9.4's `api` row now says so.
4. **Closed (09 §9.4).** Parameter names are in `api`, because named arguments
   make them API (named arguments only reorder, D-40).
5. **Closed (D-46).** Supported target list: `[package] targets = [...]`,
   default the four 1.0 targets of 00 §1 (09 §9.5).
6. **Closed (D-46).** Options taint: options are forbidden in every exported
   signature, constant and layout; target taint only outside platform-named
   modules. 08 §8.3 now says so.
7. **Closed (00 §5, 09 §9.4).** Only present conformance entries are stored;
   absence is recorded in the reader's read set (§4.5).
8. **Closed (D-39–D-45).** Decided while finalizing and applied where they
   touch this document: deriver interfaces have defaulted associated items
   only (D-42, §4.6); conformance visibility, per-package coherence and
   prelude shadowing (D-43, §4.5). D-39, D-40, D-41, D-44 and D-45 are body
   checking rules ([04-types-hir](04-types-hir.md)).
