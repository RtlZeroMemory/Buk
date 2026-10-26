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
   prelude, visibility (`export`, the `internal/` rule), the module graph per
   (target, configuration), test modules, target-suffix files, the bracket-group
   rule of D-103, and the identical-interface check across targets.
3. **Signature resolution (S3).** Every declared item's resolved signature:
   generics with defaults (D-105), bounds and `requires`, parameter modes, the
   `in` allocator parameter with its type and class (D-292), result type and
   kind, the **view dependency** (`DepSpec`: `from`, the default rules E1–E4,
   rule G, with Borrow/Inherit modes), `like(self)`, the W1 write-backs of
   `change` parameters, parameter passing (R10), the flattened error set and
   the declared function facts (`unsafe`, `noalloc`, `no_panic`).
4. **Type properties of declared types** (`TypeProps`): kind, Copy, `local`,
   needs-drop, must-finish, interior mutability, drop facts, with the
   declared-versus-computed checks; and the **one pure function** that computes
   properties of generic instances.
5. **Coherence.** The conformance index per (type, interface), the
   per-package orphan rule and the overlap check.
6. **Compile-time evaluation demanded by signatures**, through `zaken_interp`,
   restricted to upstream modules; **constant grades** (D-150); and the
   **taint** of evaluations that read `build.Target` or `build.Options`.
7. **The `.zki` format**: six sections, canonical encoding, per-item hashes,
   alias hashing, the closure rule for `inline` and `comptime`, the collector
   section (D-106), versioning and import verification.

**Non-goals:**
- Body checking, inference and the HIR ([04-types-hir](04-types-hir.md)).
- The encoding of MIR bodies inside `inline` and `comptime` (owned by
  [05-mir](05-mir.md); this document owns only the container and hashing).
- Computing sizes and offsets (owned by `zaken_sema::layout`, a pure function
  of types and target, D-56; ABI lowering stays in `zaken_codegen`,
  [09-codegen](09-codegen.md)); this document owns only the `layout` section
  schema.
- Running evaluations, and the payload of a collector entry (owned by
  [08-interp-meta](08-interp-meta.md)); this document owns when S3 may demand
  an evaluation, what it may reach, and the collector container.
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
| `index` | `zaken_sema/src/index/` | S2: `DeclTable`, header hashes, registrations, naming-convention check for declarations |
| `resolve` | `zaken_sema/src/resolve/` | Import resolution, scopes, path lookup and the bracket-group rule, module graphs and cycle checks, target file selection |
| `sig` | `zaken_sema/src/sig/` | S3: `Signature`, `DepSpec`, `WriteBack`, `Passing`, `ErrorSet`, generics, defaults and bounds, constant grades, S3 evaluation requests, taint |
| `props` | `zaken_sema/src/props/` | `TypeProps`, `PropsScheme`, the pure `instance_props` function |
| `coherence` | `zaken_sema/src/coherence/` | `ConformanceIndex`, orphan and overlap checks |
| `zki` | `zaken_sema/src/zki/` | Container format, canonical encoder, `api`, `collect` and `tooling` sections, hashing, reader and verification |

`props` and `coherence` are siblings of `sig`, not submodules; 00 §5's
`sig::props` and `sig::coherence` name the same producers (a request to the 00
owner aligns the paths).

**Change control (00 §10).** One writer per module per wave. A change to the
`.zki` canonical encoding, to `DepSpec`, `WriteBack` or `instance_props`, or to
the constant-grade rule is a soundness-core change (three reviewers), because a
wrong hash, a wrong default or a wrong grade is wrong code. Other changes take
one reviewer.

## 3. Interfaces

### 3.1 Queries (entry points the driver calls)

```rust
// zaken_sema::index
pub fn index_module(m: ModuleId, target: TargetId, cfg: Config, files: &[SyntaxTreeRef], cx: &IndexCx)
    -> Arc<DeclTable>;                         // S2; key: module header hash for this file set

// zaken_sema::resolve
pub fn module_graph(pkgs: &PackageSet, target: TargetId, cfg: Config,
                    tables: &dyn Fn(ModuleId, TargetId, Config) -> Arc<DeclTable>)
    -> Result<ModuleGraph, Vec<Diagnostic>>;   // one graph per (target, configuration); cycle check (§4.2)
pub fn resolve_path(scope: &ScopeChain, path: &SyntaxPath, rec: &mut ReadRecorder)
    -> Resolution;                             // includes the D-103 bracket-group rule (§4.2 rule 7)
pub fn member_candidates(scope: &ScopeChain, name: Symbol, rec: &mut ReadRecorder)
    -> MemberCandidates;                       // from visible `N` entries (§4.7); recorded per name

// zaken_sema::sig
pub fn gen_output(site: GenSite, cx: &SigCx) -> Arc<GenOutput>;       // Splice(M, i) | Construct(decl) (D-178)
pub fn gen_decls(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<GenDecls>;  // union of M's GenOutputs
pub fn module_decls(m: ModuleId, target: TargetId, cx: &SigCx) -> ModuleDecls; // view: DeclTable ∪ GenDecls, not stored
pub fn signature(item: ItemId, cx: &SigCx, rec: &mut ReadRecorder) -> Arc<Signature>;
pub fn type_def(item: ItemId, cx: &SigCx, rec: &mut ReadRecorder) -> Arc<TypeDef>;
pub fn interface_def(item: ItemId, cx: &SigCx, rec: &mut ReadRecorder) -> Arc<InterfaceDef>;
pub fn const_def(item: ItemId, cx: &SigCx, rec: &mut ReadRecorder) -> Arc<ConstDef>;   // type and grade (§4.6)
pub fn module_signatures(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<ModuleSigs>; // S3 per module

// zaken_sema::props
pub fn type_props(item: ItemId, cx: &SigCx) -> TypeProps;            // declared types (fact)
pub fn instance_props(scheme: &PropsScheme, args: &[ArgProps], at_instance: &[ArgProps])
    -> InstanceProps;                                                // pure, total (§4.4)

// zaken_sema::coherence
pub fn conformance_index(m: ModuleId, cx: &SigCx) -> Arc<ConformanceIndex>; // visible set of m
pub fn lookup_conformance(ix: &ConformanceIndex, ty: TypeId, iface: ItemId, rec: &mut ReadRecorder)
    -> ConfAnswer;
pub fn package_coherence(p: PackageId, cx: &SigCx) -> Vec<Diagnostic>;  // orphan + overlap

// zaken_sema::zki
pub fn api_section(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<SectionBuf>;      // S3
pub fn collect_section(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<SectionBuf>;  // S3 (D-106)
pub fn tooling_section(m: ModuleId, target: TargetId, cx: &SigCx) -> Arc<SectionBuf>;
pub fn assemble(header: ZkiHeader, sections: [Arc<SectionBuf>; 6]) -> Vec<u8>;
pub fn open(bytes: Mmap, expect: &ZkiExpect) -> Result<ZkiReader, ZkiError>;
```

`Config` is `Normal` or `Test`. `ReadRecorder` is the single read-recording
interface shared with S4; its record types are specified in
[04-types-hir](04-types-hir.md) §3.4. S3 uses it too, and records every query
it asks with its full answer, exactly as S4 does: upstream `api` entries read,
absent item and member lookups (`Member { hash: None }`), `Name` and `Import`
resolutions, `MemberIndex` candidates, conformance answers (present or
absent), `Props` reads and evaluation results. A module's S3 product is keyed
by its header hash plus that read set (INV-RES-13).

### 3.2 Facts produced and read

| Fact | Produced here | Read from |
| --- | --- | --- |
| `DeclTable` | `index` (S2) | syntax trees (`zaken_syntax`) |
| `GenOutput`, `GenDecls` | `sig` (S3, D-178) | the `EvalResult`s of the module's splices and constructed declarations (S7, upstream-only), materialized as generated fragments |
| `ModuleDecls` | a view, not a product | `DeclTable` ∪ `GenDecls` |
| `Signature`, `TypeDef`, `InterfaceDef`, `ConstDef`, `ErrorSet`, `DepSpec`, `WriteBack`, `Passing` | `sig` (S3) | `ModuleDecls`, imported `api` entries, `EvalResult` |
| `TypeProps`, `PropsScheme` | `props` (S3) | `TypeDef`s, imported `api` and `layout` `P` entries |
| `InstanceProps` | **computed only by `props::instance_props`**; cached as a fact by `zaken_mir::mono` (S8) and called directly by S4/S6 on generic types | `PropsScheme`, argument props, resolved type-function results |
| `ConformanceIndex` | `coherence` (S3) | `ModuleDecls` conformance heads, imported `api` |
| `.zki` `api`, `collect`, `tooling` sections | `zki` (S3) | the facts above |
| `.zki` `inline`, `comptime` payloads | `zaken_mir::zki_body` (05-mir §4.9): the product `ModuleBodies`, after S6b of the module's bodies (D-200) | — (opaque to this crate; hashed here) |
| `.zki` `layout` payload | `zaken_sema::layout` (D-56), S3 | — (opaque; hashed here) |
| `EvalResult` | `zaken_interp` (S7) | demanded by `sig` through `EvalRequest` |

`zaken_sema` cannot depend on `zaken_mir` or `zaken_codegen` (00 §2). The two
body sections are therefore produced by a later crate, and the `layout`
section by `zaken_sema::layout` (D-56), each as
`SectionBuf { entries: Vec<ZkiEntry> }`, and handed to `zki::assemble` by the
driver. The container, sorting and hashing stay here, so there is one encoder
of the file format. **Every section an importer's S3 or S4 reads (`api`,
`layout`, `collect`) is an S3 product**; only `inline` and `comptime`, which
importers read at S7 and S8, come after the module's own bodies, as the
product `ModuleBodies` (D-150, D-200, INV-RES-18).

## 4. Data structures

All IDs are `u32` newtypes from `zaken_base`. All tables are arenas per module
(`IndexVec<Id, T>`); there is no per-node heap allocation. Names are interned
`Symbol`s. Interner IDs never appear in hashes or files (INV-RES-7).

### 4.1 Index (S2)

```rust
pub struct DeclTable {
    pub module: ModuleId,
    pub target: TargetId,              // file set it was built from
    pub config: Config,                // Normal, or Test (adds `*_test.zk` files)
    pub decls: IndexVec<DeclId, Decl>,
    pub members: IndexVec<MemberId, Member>,
    pub imports: IndexVec<ImportId, Import>,   // per file
    pub files: IndexVec<LocalFileId, FileEntry>, // file name, suffix tag, is_test
    pub test_module: bool,             // every file is `*_test.zk` (§4.2 rule 9)
    pub by_name: SortedMap<Symbol, DeclId>,    // module-level names, sorted by bytes
    pub splices: Vec<DeclId>,                  // top-level `$(…)`, in source order
    pub constructed: Vec<DeclId>,              // `struct N[…] = $(e)` / `enum N[…] = $(e)` (D-171), in source order
    pub registrations: Vec<Registration>,      // `@register(R)` attributes (D-106), in source order
    pub header_hash: Hash256,                  // position-free hash of every header
}

pub struct Decl {
    pub name: Symbol,
    pub kind: DeclKind,
    pub export: bool,
    pub file: LocalFileId,
    pub attrs: AttrRange,              // syntax of `@derive`, `@local`, `@must_finish`, `@register`, …
    pub header: SyntaxRef,             // signature syntax; for `const`, the type and the initializer
    pub body: Option<SyntaxRef>,       // for S4; hashed separately; `None` for `const`
    pub header_hash: Hash256,          // position-free (D-67)
    pub body_hash: Option<Hash256>,
}

pub enum DeclKind {                    // exhaustive; no catch-all (INV-X-4)
    Func { unsafe_fn: bool },          // `func`, `unsafe func` (D-80, D-91)
    ExternFunc { abi: Symbol, captures: Option<Symbol>, has_body: bool },  // `extern "C" func`
    ExternVar { abi: Symbol },         // `extern "C" var` (design/15 grammar)
    Struct { view: bool, constructed: bool },  // constructed: `= $(e)`; no members in DeclTable (D-171)
    Enum { view: bool, constructed: bool },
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
pub struct Registration { pub decl: DeclId, pub registry: SyntaxRef /* the path `R` */ }
```

Rules applied by `index`:
1. Every `.zk` file in the module directory belongs to it; for target `t` a file
   `name.<tag>.zk` is included iff `tag` matches `t` in the fixed tag table
   (`linux`, `windows`, `macos`, and `posix` = linux ∪ macos). `*_test.zk`
   files are included only in the `Test` configuration.
2. Members of `extend T { … }` blocks in any file are merged into `T`'s member
   list. `T` must be declared in the same module. Duplicate member names are an
   error naming both sites (ZK0209).
3. `@derive(I)` creates a `DeriveHead` immediately, with its bounds pending:
   the head is known after parsing (08 §8.5), before any generator runs. S3
   computes the bounds as a pure function in `coherence`, not an evaluation
   (D-173): for each field and case payload field without the deriver's skip
   attribute it reduces `FieldType: I` through the conformance index,
   coinductively for the head itself; an undischarged obligation is ZK0654.
4. `@register(R)` and `@register(r)` are recorded in `registrations`
   immediately, as syntax; S3 resolves the registry type, evaluates the
   payload `r` and checks that the registrant is exported (ZK0661, RES).
   Splice outputs may not register (ZK0661), so collection needs no fixpoint
   (D-177; §4.7, `collect`).
5. Naming convention for declarations and members (PascalCase types, functions,
   constants, cases; camelCase fields and parameters) is checked here, with a
   machine-applicable rename (ZK0208). Generated `cimport` raw modules are
   exempt (design/15 §7.5).
6. `header_hash` covers the header syntax with no positions at all; trivia and
   comments are excluded, and stored spans are token-relative, so a whitespace
   edit changes no hash (D-67, [02-syntax](02-syntax.md) §3.3). A file rename inside
   the module changes nothing (E10). A body edit changes only `body_hash`. A
   `const` has no body: its initializer is part of its header.

`DeclTable` is a function of syntax alone (INV-RES-1). Generated declarations
(splice outputs and the members of constructed declarations) never enter it;
they are the separate keyed layer `GenDecls` (§4.3, D-178).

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
    pub package: PackageKey,           // canonical package name + compatibility line (09 §9.5)
    pub module: ModulePathSym,         // path from the package root, '/'-separated
    pub item: Symbol,
    pub member: Option<Symbol>,
}
```

**Scope chain**, innermost first: locals (S4) → generic parameters → module
declarations → the file's import qualifiers → the Std prelude (09 §9.2) →
predeclared names. Rules:
1. A module declaration may shadow a prelude name in its own module. An import
   qualifier equal to a module declaration name is an error (ZK0207).
2. **Qualified access only.** `fs.ReadText` resolves `fs` to a module and then
   `ReadText` among that module's **exported** items. There are no wildcard
   imports, no re-exports and no relative imports.
3. **Import paths.** The first segment names a package: the importing package's
   own name, `std`, or a dependency key of **the importing package's own
   manifest** (`json`, `wire`, `acme.dev`; each package has its own
   `[dependencies]` aliases, 09 §9.5). The rest is the module directory path.
4. **`internal/`.** Module `p/a/internal/b/...` is importable only from modules
   whose path starts with `p/a/`. Checked at import resolution (ZK0203).
5. **Unused imports** are an error (ZK0204). Uses are collected from S3
   (signatures) and from S4 read sets (bodies); the check is a per-file product
   keyed by both, per (target, configuration).
6. **Exported aliases** (`export type Request = http.Request`) are the facade
   mechanism. An alias is an item with its own `api` entry (§4.7, alias hashing).
7. **Bracket groups (D-103).** The parser produces `Name[g1][g2]…` as one node.
   `resolve_path` splits it:
   - if `Name` resolves to a **generic item** (a type or function with at least
     one generic parameter), `g1` is its argument list, completed with the
     defaults of omitted trailing parameters (D-105), and every later group is
     an array dimension;
   - otherwise (a non-generic item, a predeclared scalar, a type parameter,
     `Self`) every group is a dimension;
   - dimensions apply in written order, outermost first: `T[d1][d2]` is an
     array of `d1` elements of type `T[d2]`, so `u8[4][16]` is
     `Array { len: 4, elem: Array { len: 16, elem: u8 } }` and `x[i]` with
     `i < 4` is a `u8[16]`;
   - an empty group is a slice dimension (`T[]`); `[*]` and `[*:0]` are
     many-item pointer dimensions (D-79, D-103);
   - parentheses end the node: `(List[int])[4]` is an array of four lists, and
     for a generic `G` whose parameters all have defaults, `G[]` is `G` with
     every default and `(G)[]` is a slice of it.
   Wrong argument counts, a dimension on a non-type, or a non-constant length
   are ZK0211.
8. **Module graphs per (target, configuration) (D-154).** Nodes are modules;
   edges are the imports of the files selected for that target and
   configuration. `module_graph` runs Tarjan's SCC once per (supported target ×
   {`Normal`, `Test`}); any SCC with more than one module, or a self-import, is
   ZK0205, which names the configurations in which the cycle exists and lists
   it in import order with the importing file of each edge. S3 schedules each
   target's modules by topological **waves** (the longest-path level),
   parallel inside a wave.
9. **Test modules (D-154).** A directory whose every `.zk` file is a
   `*_test.zk` file is a **test module**: it exists only in the `Test`
   configuration, may import any module (including modules that import its
   parent), and may not be imported. A test module is therefore a sink of every
   graph and closes no cycle. An in-module test file (`*_test.zk` next to
   ordinary files) is compiled into its module and sees private names; it may
   not import a module that imports its own module (ZK0206, with the fix "move
   this test to a test module").

**Worked cases** (corpus `resolve/cycles-config`, `resolve/test-modules`):

```text
acme/net/a/conn.linux.zk     import acme/net/b
acme/net/b/poll.zk           import acme/net/a
→ ZK0205: import cycle on x86_64-linux and aarch64-linux (Normal, Test):
          acme/net/a (conn.linux.zk) → acme/net/b (poll.zk) → acme/net/a
  The cycle exists only in the Linux configurations; Windows and macOS builds
  of the same package are acyclic and do not report it.

acme/server/server.zk         (module acme/server)
acme/client/client.zk         import acme/server
acme/server/tests/e2e_test.zk import acme/server, acme/client      (a test module)
→ accepted: acme/server/tests is a sink; this is Go's `package server_test`.
acme/server/routing_test.zk   import acme/client                  (an in-module test)
→ ZK0206: acme/client imports acme/server; move this test to a test module.
```

A union graph over all configurations was rejected: it rejects packages with
no cycle in any build (an edge in a Linux file plus the reverse edge in a
Windows file), and the per-configuration graphs are needed anyway because S3
runs per target.

### 4.3 Signatures (S3)

**Generated declarations (D-178).** The unit is the per-site query
`GenOutput(site)`, `site` = `Splice(M, i)` or `Construct(decl)`, keyed by that
site's evaluation result hash. `GenDecls(M, target)` is their union:
`{ decls: IndexVec<GenDeclId, GenDecl>, by_name, members_of: Map<DeclId,
MemberRange> }` (`GenDecl` is defined in [08-interp-meta](08-interp-meta.md)
§4.5: origin site and output index, position-free header and body hashes,
taint). It is keyed by `M`'s `header_hash`, the result hashes of `M`'s splice
and construct evaluations and the evaluator version. `ModuleDecls` is the view
`DeclTable` ∪ `GenDecls`; module scope is `DeclTable.by_name` ∪
`GenDecls.by_name`. The order inside S3 for `M` is fixed:
1. S3 resolves `M`'s imports and the names of its source headers;
2. a constructed declaration's members are demanded by the first need for its
   `TypeDef`; `M`'s splices are demanded by the first name lookup that misses
   `DeclTable`, or by `api_section(M)`, all of `M`'s splices together;
3. each evaluation is upstream-only (§4.6). An evaluation for `M` reads `M`'s
   source declarations, derive heads and constructed declarations, may demand
   a `GenOutput(Construct(_))` of `M`, and never reads a
   `GenOutput(Splice(M, _))` (INV-INT-10), so splice order is unobservable;
4. generated outputs are indexed as fragments (S2 rules 2–6 over the fragment
   tree) and their headers resolved;
5. a name clash between a generated declaration and any other is ZK0651; a
   source signature of `M` that names a generated declaration of `M` whose
   evaluation reads that signature is a query cycle, ZK0631, with the path.

Exported generated declarations and constructed types enter `api` exactly
like source items: `ItemRef` by name, the payload from the materialized
header, the hash over content only, never the generator's identity. The
`tooling` `D` entry carries the origin (generator `ItemRef`, site, input
hashes) for `zaken expand` and diagnostics. Importers read `.zki` and never
run generators.

```rust
pub struct Signature {
    pub item: ItemId,
    pub generics: GenericsId,
    pub receiver: Option<Receiver>,         // methods only; it is ParamIdx 0
    pub params: IdxRange<Param>,            // ParamIdx 1.. for methods, 0.. otherwise
    pub alloc: Option<AllocParam>,          // `in alloc: A` (D-292)
    pub result: TypeId,
    pub result_kind: ResultKind,            // step 1 below
    pub deps: DepSpec,                      // R6–R9 of 06-borrowck
    pub write_backs: IdxRange<WriteBack>,   // R11 (W1), one per `change` parameter that has flows
    pub passing: IdxRange<Passing>,         // R10, one per look parameter, receiver included
    pub fails: ErrorSetId,
    pub attrs: FnAttrs,
}

pub struct Receiver { pub mode: Mode, pub ty: TypeId }      // `self`, `change self`, `take self`
pub enum Mode { Look, Change, Take }
pub struct Param { pub name: Symbol, pub mode: Mode, pub ty: TypeId, pub source: SourceRole }
pub enum SourceRole { NotASource, Source, InheritOnly }    // R5: which parameters can be sources
pub struct AllocParam { pub name: Symbol, pub slot: InSlot, pub ty: TypeId, pub class: AllocClass }
pub enum InSlot { None, Untyped { param: TypeParamId }, Typed { ty: TypeId } }  // 16 §3.1-§3.2, D-210
// Untyped: the implicit `S: mem.Allocator` with S.Stored == S and S.Failure == Never (IN-1); `ty` is S,
// `class` is Param. Typed: `in alloc: A` with A.Stored == A (IN-2; ZK0177 otherwise).
pub enum AllocClass { Static, Counted, Borrowed, Param }   // D-104; Param: `A` is a type parameter

pub enum ResultKind { NotView, View, ViewThroughParams }

// The signature-side contract BCK consumes (06-borrowck §3 quotes it; this is its definition).
pub enum DepSpec {
    NotView,                                   // the result is not a view kind for any argument choice
    Deps { rule: DepRule, deps: SmallVec<[ParamDep; 2]> },  // E1/E2/E3/declared/G-only, plus G entries
    Static,                                    // from()
    Missing,                                   // E4 without from(...): ZK0114 (see step 5)
}
pub enum DepRule { E1, E2, E3, Declared, GOnly }
pub struct ParamDep { pub source: ParamIdx, pub mode: DepMode, pub via: DepVia }  // the `in` slot is the last ParamIdx (D-210)
pub enum DepMode { Borrow(LoanKind), Inherit }
pub enum LoanKind { Shared, Exclusive }
pub enum DepVia { Default, FromClause, RuleG, Like, BorrowedAlloc }   // a parameter selected two ways has two entries
pub struct WriteBack { pub into: ParamIdx, pub flows: SmallVec<[ParamDep; 2]>,
                       pub checked_at_caller: bool }   // W1; checked_at_caller: a flow into an @interior look parameter (R11, R13)
pub enum Passing { ByValue, ByRef }        // ByRef: required by R10; ByValue: not required, the ABI decides
                                           // by size and Copy-ness (09 §7.3), never by the body

pub struct ErrorSet { pub members: Box<[TypeId]> }   // flattened, deduplicated, sorted by stable key
pub struct FnAttrs { pub extern_abi: Option<Symbol>, pub captures: Option<Symbol>,
                     pub budget_steps: Option<u64>, pub lang: Option<LangItem>,
                     pub unsafe_fn: bool,               // D-80/D-91: calling it is an unsafe operation
                     pub noalloc: bool, pub no_panic: bool }  // D-99: declared, checked by S4 (04 §7.10)

pub struct Generics {
    pub params: IdxRange<GenericParam>,     // at most 16 per item (ZK0213)
    pub requires: Option<RequiresId>,       // compile-time predicate, by synthesized item
    pub parent: Option<GenericsId>,         // method inside a generic type
}
pub enum GenericParam {
    Type { name: Symbol, bounds: BoundList, default: Option<TypeId> },   // D-105: trailing only
    Const { name: Symbol, ty: TypeId },     // integers, bool, rune only in 1.0 (D-155)
}
pub enum Bound { Iface { item: ItemId, args: GenArgsId }, Owned, Shareable, NoDrop }  // Copy is Iface(lang L2)
```

`SigSpans` (the span of every `from` entry, parameter and result) is a side
product like `HirSpans`: BCK reads it for the fix-it, the `tooling` section
stores it, and it is never part of an S3 key or of `api`.

**Generics and defaults (D-105).** Only trailing type parameters may have a
default (ZK0212). Every type application, in signatures and in bodies, is
completed with the defaults of its omitted trailing arguments **before** it is
interned and encoded, so `List[int]` and `List[int, mem.Heap]` are one type
with one `TypeEnc`. A default is never used for inference: an argument that a
call leaves to inference and that inference cannot find is an error asking
for explicit arguments, never a silent default. A default resolves per
target; where it names an item the target lacks (`mem.Heap` on a freestanding
target), an omitted argument is ZK0212 with a fix that names an allocator.
At most 64 value parameters per function (ZK0213), so `ParamIdx` is a `u8`
and the G set fits a `BitSet64`.

**Dependency resolution** (R6–R9 of [06-borrowck](06-borrowck.md), 04 §4.3),
computed by `sig::deps` from the signature alone, in this order:
1. **Result kind.** Replace every type parameter and associated projection in
   the result type by an owned scalar. If the result is still a view kind, it
   is `View` (a view kind for every argument choice: `str`, `view T`,
   `List[str]`, `(str, T)`). If it is not, but the original mentions a type
   parameter or projection, it is `ViewThroughParams` (`?T`, `T`, `List[T]`,
   `List[T, A]`). Otherwise it is `NotView` and the dependency is
   `DepSpec::NotView`.
2. **Explicit `from`** (`View` or `ViewThroughParams`). `from(a, b)` gives rule
   `Declared` with entries `via: FromClause`; `from()` gives `Static`. Every
   named source must have `SourceRole::Source` or `InheritOnly`; naming a
   scalar, a `take` parameter of owned kind, or an `in` parameter whose class
   is `Static` or `Counted` is ZK0115. An `in` parameter of class `Borrowed` is
   a source in borrow mode (D-292). `from` on a `NotView` result is ZK0115.
3. **Defaults E1–E3**, only when the result is `View` and there is no `from`:
   **E1** (a method → `self`), then **E2** (a changeable view result and
   exactly one `change` parameter), then **E3** (a read-only view result and
   exactly one parameter that can be a source; a `Borrowed`-class `in`
   parameter counts, D-292). Entries are `via: Default`.
4. **Rule G**, computed independently for every result kind except `NotView`.
   The set is the result's type parameters, closed under function types: `X`
   joins when a function-typed parameter mentions `X` in a parameter position
   and a member of the set in its result (D-112). Every parameter (the
   receiver and a `Param`-class `in` parameter included) whose type mentions a
   member of the closed set gets an entry with mode `Inherit` and
   `via: RuleG`. "Mentions" is transitive (06 R11, D-112). For a `ViewThroughParams`
   result with no `from`, G alone decides: the rule is `GOnly`, no `from` is
   needed, and E1–E3 do not apply.
5. Otherwise (a `View` result, no `from`, no E1–E3 match): **E4**,
   `DepSpec::Missing`. S3 emits nothing for an item with a body; BCK of the
   defining body reports ZK0114 with the exact `from(…)` set as a
   machine-applicable fix (06 R6, 06 §7.11.1), and callers use the union
   dependency meanwhile (06). An item with no body (an interface member without
   a default) cannot be seen by BCK, so S3 reports ZK0114 for it, without a fix.

**Mode per entry** (R9). Steps 2–3 set modes; rule G never changes them. An
entry found by steps 2–3 is `Inherit` iff the source is a view-kind `take`
parameter; or the source's type is a builtin shared view (`str`, `T[]`,
`view T`, `view any I`, static views, non-`change` function types, and `?`,
tuples and arrays of these) **and the result contains no `change` view**; or
`like_self` holds and the source is `self`. **Every user `view struct` and
`view enum` source borrows** unless the member is `like(self)` (D-111), and an
explicit `from(self)` always borrows. A `Borrowed`-class `in` source is
`Borrow(Shared)` with `via: BorrowedAlloc` (D-292). Every other entry is
`Borrow(Shared)` for a look source and `Borrow(Exclusive)` for a `change`
source. G entries are always `Inherit`. **The two sets are independent: a
source found by both carries both entries**, a borrow and an inherit.
`Words(): List[str]` therefore inherits, and a view struct lends by borrow
(H24).

```zaken
// corpus: reject ZK0120
import std/io
import std/mem

export struct Stack[T] {
    items: List[T]
    export func Pop(change self): ?T { return self.items.Pop() }   // ViewThroughParams: GOnly, self inherits
    export func Top(self): ?view T { return self.items.Last() }    // View: E1 borrow on self, plus G inherit
}
func Demo(in alloc: mem.Heap) {
    var names = Stack[String] { items: List[String].New(in alloc) }
    let first = names.Pop()        // ?String owns its value: `names` is not borrowed afterwards
    _ = names.Pop()                // accepted
    let top = names.Top()          // borrows `names` (E1)
    _ = names.Pop()                // ZK0120: `top` is still live (the F2 counterexample of 06)
    io.Print($"{first.IsSome()} {top.IsSome()}")
}
```

A borrowed allocator is a source (D-292): a function can build a container in
its caller's buffer and return it. The result is `View` for every argument
choice and has two sources, so E3 does not apply and `from` names both:

```zaken
// corpus: accept
import std/mem

export func Words(text: str, in alloc: view mem.Scratch): List[str, view mem.Scratch] from(text, alloc) {
    var out = List[str, view mem.Scratch].New(in alloc)    // `text`: Inherit (shared view); `alloc`: Borrow(Shared)
    for w in text.Split(' ') { out.Push(w) }
    return out
}
```

**Conformance check of boundary facts** (R6, D-90): for each member of an
`extend T: I`, SIG compares the implementation's parameter modes, `DepSpec`,
write-backs and declared facts (`noalloc`, `no_panic`, `unsafe_fn`) with the
interface member's after substituting `Self := T` and keeping `Self` opaque in
the flow test. Modes and `unsafe_fn` must be equal; the implementation's
sources must be a subset, inherit only where the interface inherits; its flows
a subset; and it must declare `noalloc` and `no_panic` wherever the interface
member does. Otherwise ZK0116. Each associated type binding must satisfy the
interface's declared bounds on that associated type (R5-1, D-158); otherwise
ZK0222 at the conformance. Generic and `any I` callers rely on the interface
signature, so these checks are what make that reliance sound. Rule F (calls
through function values) is a call-site rule owned by
[06-borrowck](06-borrowck.md); it needs no signature data beyond the function
type.

**W1 write-backs** (R11). For each `change` parameter (or `change self`) `p`
and each other parameter `q` (the receiver and a `Borrowed` or `Param`-class
`in` parameter included) whose type is a view kind or mentions a type
parameter, add a flow `q → p` iff `p`'s declared type contains `q`'s type as a
sub-term, **or `q`'s type mentions a type parameter that `p`'s type
mentions**. The test is a deep structural occurrence test on `TypeId`s:
through generic arguments, array elements, tuples and function types, at any
depth. The flow's mode follows R9 as for dependencies. Examples:
`List[T].Push(change self, take x: T)` and
`List[T].Extend(change self, items: T[])` each get one flow;
`File.Write(change self, buf: byte[])` gets none.

**Passing** (R10). A look parameter (the receiver included) is `ByRef` iff it
is the source of a `Borrow` dependency entry or of a `Borrow` flow. Every
other look parameter is `ByValue` in `Signature`, which leaves the choice to
the ABI by size and Copy-ness and never to the body. `passing` is in `api`.

**Error sets** (R1): members are resolved, aliases expanded, nested sets
flattened, duplicates removed, sorted by the stable type key (§4.7). Each member
must be `Owned` (a declared type whose kind is not view) or a type parameter
bounded `Owned`; `Never` is the empty set (ZK0262 otherwise). Nothing is
inferred. **Error tags (D-207).** A member's tag is the low 32 bits of its
stable identity hash with bit 0 set, so the fallible-call status 0 always
means success (09 §7.3, D-190). S3 checks the tags of every set written in a
signature distinct (ZK0264, D-301, naming both members and the colliding tag);
instantiated sets are checked by `mono` (09).

**Declared function facts.** `unsafe_fn`, `noalloc` and `no_panic` are
declared attributes, never inferred (D-99). A `noalloc` function may not
declare an `in` parameter (ZK0263); the body rules are S4's (04 §7.10).

**Parameter names are API.** Named arguments (03 §3.14) bind by name, so a
renamed parameter breaks callers. Names go in `api`, not `tooling` (09 §9.4).
There are no default parameter values; named arguments only reorder (D-40).

**`InterfaceDef`** records, per associated type, its bounds and default
(`type Item: Owned`, `type Error = Never`), so generic code knows a
projection's properties from the declaration alone (§4.4 rule 9).

### 4.4 Type properties

```rust
pub struct TypeDef {
    pub item: ItemId, pub generics: GenericsId,
    pub shape: TypeShape,                      // Struct{fields} | Enum{cases} | Alias{target}
    pub declared: DeclaredProps,
    pub props: PropsScheme,
    pub shape_hash: Hash256,                   // every field and case, private ones included (R8-2)
}
pub struct DeclaredProps {
    pub view: bool, pub local: bool,
    pub shareable: Option<Symbol /*reason*/>,  // conditional on generic types (rule 4)
    pub interior: bool,                        // `@interior` (R13): `mem.Interior` holders
    pub must_finish: bool, pub copy: bool /* @derive(Copy) */,
    pub repr: Repr, pub align: Option<u32>, pub c_layout: Option<CLayoutId>,   // D-91
    pub may_dangle: bool,                      // on the type's `Drop` (R23), Std `unsafe` only
    pub cancel_case: Option<Symbol>,           // `@cancellation` case of an error enum (D-59)
    pub alloc_class: Option<AllocClass>,       // allocator types only (D-104)
}
pub enum Repr { Zaken, C, Packed, Union, Transparent, Opaque }

pub enum Kind { Scalar, Owned, View { exclusive: bool } }   // exclusive ⇒ move-only
pub struct TypeProps { pub kind: Kind, pub copy: bool, pub local: bool, pub interior: bool,
                       pub needs_drop: bool, pub must_finish: bool, pub has_user_drop: bool,
                       pub drop_uses_loans: bool,          // R23 / D-90
                       pub drop_noalloc: bool, pub drop_no_panic: bool,   // D-99: every user `Drop` in the glue declares it
                       pub cancel_case: Option<CaseIdx> }   // the `@cancellation` case of an error enum (D-59); read by
                                                            //   05 `PropsReader::cancel_case`, 09 INV-CG-12

pub enum PropBit {
    Const(bool),                 // the same value for every instance
    AnyArg(BitSet16),            // OR over the arguments in the set; false for the empty set
    AllArgs(BitSet16),           // AND over the arguments in the set; true for the empty set
    ConstOrAnyArg(bool, BitSet16), // Const(b) OR AnyArg(s)
    AtInstance,                  // depends on a type-function field (rule 7); resolved by S8
}
pub struct PropsScheme { pub kind_view_if: PropBit, pub exclusive_if: PropBit, pub copy: PropBit,
                         pub local: PropBit, pub interior: PropBit, pub needs_drop: PropBit,
                         pub must_finish: PropBit, pub drop_uses_loans: PropBit,
                         pub drop_noalloc: PropBit, pub drop_no_panic: PropBit,
                         pub has_user_drop: bool }
pub struct ArgProps { pub kind: Kind, pub copy: bool, pub local: bool, pub interior: bool,
                      pub needs_drop: bool, pub must_finish: bool, pub drop_uses_loans: bool,
                      pub drop_noalloc: bool, pub drop_no_panic: bool }
pub type InstanceProps = TypeProps;
```

**Argument indexing.** Bit *i* of a `BitSet16` is the *i*-th generic parameter
in declaration order, counting type and constant parameters alike, so the
indices match `GenArgs` positions. The producer never sets a bit for a
constant parameter: a constant argument is a scalar value (`Scalar`, Copy, not
`local`, no drop glue) and has no other effect on properties. `instance_props`
evaluates `AnyArg` and `AllArgs` over the `ArgProps` of the set bits; for
`kind_view_if` "holds" means the argument's kind is `View`, for `copy` it means
Copy, and so on, property by property. A generic item has at most 16 generic
parameters (ZK0213).

Computation (`props`), per type definition SCC within a module (types of
other modules are already final):
1. **Kind.** A non-`view` struct or enum is `Owned` unless it is a scalar enum
   (no payloads) or a `@derive(Copy)` struct of scalars (`Scalar`). A
   `view struct`/`view enum` is `View`. A generic instance is a view if any
   type argument is a view kind (`kind_view_if = AnyArg(type params)`). `T[N]`
   has `T`'s kind; tuples take the join (View > Owned > Scalar). Static views
   count as owned for containment (04 §4.3).
2. **Containment check.** A field or payload of view kind in a non-`view` type
   is error **ZK0110**. For a field whose type mentions a type parameter `T` of
   a non-`view` generic type, nothing is required: the instance becomes a view
   kind (rule above). For a field whose type mentions an **associated
   projection** `P.X`, the projection must be bounded `Owned` (rule 9);
   otherwise ZK0110 at the definition, with the fixes "declare `type X: Owned`
   in the interface" or "declare the type `view`".
3. **Copy.** `@derive(Copy)` requires every field Copy, no `change` view, no
   `Drop` conformance (ZK0111). A Copy generic type has
   `copy = AllArgs(type params)`: an instance is Copy only if every argument is
   (D-48), so `Pair[String]` of a Copy `Pair[T]` is move-only and cannot be
   dropped twice. A type that is not declared Copy has `copy = Const(false)`.
4. **`local`.** Computed as "any field is `local`", with `Cell`, `RefCell`,
   `Shared`, `Weak` and raw pointers `local` by their declarations:
   `local = ConstOrAnyArg(any concrete field is local, type params in fields)`.
   Exported types **declare** `@local`; the check is computed ⊑ declared
   (declaring `@local` on a type that computes non-local is allowed, to reserve
   the right; it gives `Const(true)`). An exported type that computes `local`
   without declaring it is ZK0230, with a fix. **`@shareable("reason")`**
   counts as `unsafe` code for `[unsafe] allow` (09 §9.6) and overrides only
   the type's **own** fields (D-159):
   - on a non-generic type, `local = Const(false)`;
   - on a generic type, `local = AnyArg(type params)`: its raw storage is
     trusted, its arguments still decide; it is never `Const(false)` (D-132).
     `List[T, A]` (Std, `@shareable("the buffer pointer is owned uniquely")`)
     is therefore `local` iff `T` or `A` is:
     `instance_props(List[int]).local = false` and
     `instance_props(List[Cell[int]]).local = true`; both are S3 props test
     cases (corpus `props/shareable`).

   ```zaken
   // corpus: reject ZK0143
   import std/io
   import std/mem

   func Demo(in alloc: mem.Heap) {
       let counts = List[mem.Cell[int]].New(in alloc)    // `local`: Cell is local (D-159)
       let totals = List[int].New(in alloc)              // not `local`: may cross
       scope s {
           spawn () => { io.Print($"{totals.Len()}") }    // accepted: List[int] is Shareable
           spawn () => { io.Print($"{counts.Len()}") }    // ZK0143: a local value crosses into a task
       }
   }
   ```
5. **needs-drop** = has a `Drop` conformance (looked up in the type's own
   package) or any field needs drop. **must-finish** = `@must_finish` declared.
   A type with a must-finish field must itself be `@must_finish` (ZK0231).
   **`drop_uses_loans`** (R23) is true for a view kind with a user `Drop` not
   declared `@may_dangle`, or a field with it. **`drop_noalloc`** and
   **`drop_no_panic`** are true iff every user `Drop` reachable in the drop
   glue is declared `@noalloc` (`@no_panic`); a type with no drop glue has
   both. Each is `ConstOrAnyArg`/`AllArgs` over the fields' parameters in the
   obvious way, so a generic instance's value is a pure function of its
   arguments.
6. **Must-finish as a type argument** is an error (04 §4.5), except for the
   lang items `Option` and `Result`, whose scheme propagates must-finish
   structurally (`must_finish = AnyArg`).
7. **Type-function fields** (`store: $(StorageFor(T))`) have props
   `AtInstance` for needs-drop, Copy and the drop facts; their kind and `local`
   come from the type function's declared `requires result:` bounds (`Owned`,
   `Shareable`), and default to view and local when unbounded. S8 evaluates the
   type function at instantiation and passes the result's props to
   `instance_props` as `at_instance`; **the instance key therefore includes the
   hash of every such evaluation** (R5-3; 09 §7.1 must say "a pure function of
   declared `TypeProps`, the type arguments and the type-function results").
8. Recursion: properties are a monotone fixpoint over the SCC, starting from
   (Scalar, false…). Direct recursion without indirection is an error with a
   fix (06 §6.8). A type definition that instantiates itself with growing
   arguments (`struct A[T] { next: Box[A[List[T]]] }`) has no finite
   instantiation and is ZK0340 at the definition (04 §7.4 item 8, D-156).
9. **Associated projections** (R5-1, D-158). In generic code, the properties of
   `P.X` come only from the bounds declared on `X` in the interface: `Owned`
   makes its kind not `View`, `Copy` makes it Copy, `Shareable` makes it not
   `local`, `NoDrop` makes it have no drop glue. An unbounded projection is
   treated as possibly a view, not Copy, possibly `local` and possibly needing
   drop. Projections are never `AtInstance` and never enter `ArgProps`, so
   `instance_props` stays a function of the arguments.

**`instance_props`** is the only function that computes instance properties.
It lives here, in `zaken_sema::props`, because `zaken_sema` cannot depend on
`zaken_mir`; `zaken_mir::mono` calls it and caches the result as the
`InstanceProps` fact, and S4/S6 call it directly on the generic types they
check. It is pure, total and allocation-free: O(number of properties ×
argument count). The props of a declared type are summarized by
**`props_hash`** = H(`DeclaredProps` ‖ `PropsScheme`), stored at the start of
its `api` `T` payload, so a reader that uses only properties records
`Props { key, props_hash }` and not the whole entry (04 §3.4).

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
   and in every module `M` imports **transitively** (including Std). A
   conformance declared in a module `M` does not import is invisible to `M`.
   This keeps lookups a function of the upstream closure, so no module ever
   waits for a downstream one. It is sound because Zaken has no negative
   reasoning: an absent conformance can only cause a rejection. Overlap and
   the orphan rule are checked per package, and a module's own declarations
   may shadow prelude names (D-43).
2. **Orphan rule (per package).** A conformance `T: I` must be declared in the
   package that declares `T`'s head item or the one that declares `I`
   (ZK0220). A blanket conformance (`extend[T: Display] List[T]: Display`)
   must be in the package of `I` or of the generic type's head; one whose head
   is a bare parameter (`extend[T: Display] T: Show`) only in the package of
   `I`.
3. **Overlap (per package).** Two heads overlap if they unify, ignoring bounds
   (ZK0221). `package_coherence` buckets all heads of the package and its
   dependencies' heads for the same interface by the type head constructor,
   and unifies within buckets. A head whose type is a bare parameter goes in
   the interface's **wildcard bucket**, which is unified against every bucket
   of that interface. Cross-package overlap cannot arise: whichever of `T`'s
   and `I`'s packages declares the conformance must import the other, and
   packages are acyclic, so only one of them can declare it.
4. `package_coherence` is a per-package diagnostic product. It runs after S2
   and S3 of all modules in the package and **gates no body**; a failure fails
   the build.
5. **Lookups record their answer.** `lookup_conformance` records `(type key,
   interface key) → Present(hash) | Absent` in the caller's read set. Absent
   answers are never stored in `.zki`: the reader's key covers them (09 §9.4
   says "present or absent"; this is how that is realized).
6. **Lookups terminate without a depth limit.** Blanket heads are matched
   one-way against the concrete type. A head's bounds constrain its
   parameters, which bind to proper sub-terms of the type, except for a
   bare-parameter head, which binds to the whole type. Every nested
   obligation is therefore on a strictly smaller type, or on the same type and
   another interface; the second kind is memoized per (type, interface) with
   an on-stack mark, and meeting a pair already on the stack answers `Absent`.
   The measure (type size, then the finite set of interfaces) decreases, so
   lookup terminates. A step budget (10⁶ obligation steps per body, **U**)
   turns a pathological but finite case into ZK0223 naming the chain, never a
   hang (FAIL-RES-9).

### 4.6 Evaluation demanded by S3, constant grades and taint

S3 demands an evaluation for: a constant whose value is used in a
signature position (an array length, a `const` generic argument, a `requires`
predicate, an attribute argument), a type function application appearing in
a signature (rare; usually only at instantiation), every **module splice** and
**constructed declaration** of the module (D-178), and every collector call
one of them makes (`meta.Collect`). Derives
are **not** evaluated in S3: the conformance head is reserved at S2 and its
method signatures come from the interface, so derived bodies are produced on
demand for S4. A deriver's interface may declare associated types and
constants only with defaults, so the signature phase never runs a deriver
(D-42).

```rust
pub struct EvalRequest {
    pub root: ItemRef,              // the function to call (a const initializer is a synthesized nullary one)
    pub args: Box<[ConstValueRef]>, // already-evaluated constants
    pub forbidden_module: ModuleId, // the requesting module
    pub purpose: EvalPurpose,       // TypeConst | ConstValue | Requires | TypeFn | ModuleSplice | Construct
}
pub struct EvalResult { pub value: ConstValueRef, pub taint: Taint, pub reads: EvalReadSet,
                        pub unsafe_reached: UnsafeReach }   // None | Trusted | User (D-174)
pub struct Taint { pub target: bool, pub options: bool }      // per evaluation (08 §7.8), two bits
pub struct ConstDef { pub item: ItemId, pub ty: TypeId, pub grade: ConstGrade }
pub enum ConstGrade { Signature, Body }
```

1. **Upstream only.** The interpreter refuses to load any body of
   `forbidden_module` (or any module downstream of it, which is impossible by
   acyclicity). The first such load fails the evaluation with ZK0630 naming
   the call path. Arguments that are function values referring to items of
   `forbidden_module` are rejected before evaluation.
2. **Taint (D-176).** Taint is two bits, `target` and `options`, carried by
   every `EvalResult` and every interned constant (`V` entry). There are no
   per-value shadow bits inside an evaluation: a result's bits are the union
   over its read-set. Target sources: every `build.Target` read, every layout
   query (`meta.SizeOf`, `AlignOf`, `OffsetOf`, and every compile-time fold of
   `TypeQuery`), and `CpuHas` answered at compile time. Options sources: every
   `build.Options` read and `build.Mode`. A `Const` read contributes the read
   constant's bits. Constructed declarations and splice outputs carry the bits
   of the evaluation that produced them (`GenDecl.taint`, 08 §4.5). Two bits
   are needed because D-46 treats them differently (RES reports ZK0640):
   - an **Options**-tainted value in an exported signature, an exported
     constant or the layout of an exported type is ZK0640 in every module
     (09 §9.5: options change bodies only);
   - a **Target**-tainted value there is ZK0640 outside a **platform module**:
     a module a segment of whose path is a tag from the fixed table (`linux`,
     `windows`, `macos`, `posix`, `x86_64`, `aarch64`), or a raw module
     generated by `cimport` (A7, D-163).
   [08-interp-meta](08-interp-meta.md) §7.8 states the same model; one bit
   cannot express D-46.
3. **Constant grades (D-150).** Every `const` has its type in S3 (the `K`
   entry). Its **grade** is computed by S3 from its header alone, which for a
   `const` includes its initializer (§4.1 rule 6), with no evaluation:
   - **signature-grade**: the initializer names no function of its own module
     and no body-graded constant of its own module (it uses literals, upstream
     items and signature-grade constants). S3 may evaluate it upstream-only,
     and its value is an `api` `V` entry **produced at S3**;
   - **body-graded**: otherwise, as `const CrcTable: u32[256] = MakeCrcTable()`
     with a same-module `MakeCrcTable` (08 §8.2 allows this). Its value is
     **never** in `api`. It is the result of an `Eval` of the synthesized
     initializer `CrcTable$init`, demanded by bodies (`Demand::Body`) and keyed
     by content: the initializer's `comptime` entry hash, whose closure covers
     every function it reaches (§4.7 hashing rule 4). A body-graded constant
     must have an explicit type (ZK0252), so its `K` entry exists at S3.

   A use of a constant's **value** in a signature position, in any module
   including its own, requires a signature-grade constant; a body-graded one is
   ZK0251, with the fixes "move the generator function to an upstream module"
   or "use the value in a body". Body positions (`const if` in a body, the
   length in a local's type, a `const` argument at a call in a body, ordinary
   value use) accept both grades. Readers that only type-check against the
   constant read the `K` entry; codegen references a body-graded constant's
   data by link symbol, emitted once by its own module.

   **Consequence:** the `api` section, the `layout` section and the `collect`
   section are pure S3 products, and S3 never waits for a body. A chain "A's
   bodies → A's constant value → B's signatures → B's bodies → …" cannot form
   (INV-RES-18; the trace is 01 §7.12).

```zaken
// corpus: reject ZK0251
// module app/a
func Build(): u32[256] {                       // private: reaching it makes Table body-graded
    var t = u32[256]{}
    for i in 0..256 { t[i] = u32(i) *% 2654435761 }
    return t
}
func Pick(): int { return 16 }
export const Table: u32[256] = Build()         // body-graded: no `V` entry in `api`
export const Width: int = Pick()               // body-graded
export const Size = 256                        // signature-grade: `V` entry at S3
export func Lookup(i: u8): u32 { return Table[int(i)] }     // body use: accepted

// module app/b
import app/a
export func Header(): u8[a.Size] { return u8[a.Size]{} }     // accepted: signature-grade value
export func Pad(): u8[a.Width] { return u8[a.Width]{} }      // ZK0251: body-graded value in a signature
```

### 4.7 The `.zki` format

One file per (module, target, configuration). Every integer is
little-endian. Fixed-width fields are used in the header and tables; ULEB128
is used for counts and lengths inside entry payloads. Strings are ULEB128
length plus UTF-8 bytes. **Identifier** strings are NFC-normalized by the
lexer; the bytes of string constants are stored exactly as the source spells
them after escape processing and are never normalized.

```text
ZkiFile   := Header SectionDir[6] Section[6]
Header (128 bytes):
  magic            [u8; 8]  = "ZAKENZKI"
  format_version   u32      = 2         // container layout (2: six sections)
  encoding_version u32      = 2         // TypeEnc + ConstEnc + MIR codec + layout codec; bumped with any change
  compiler_id      [u8; 16]             // BLAKE3 of the compiler's version string, truncated
  target           u32                  // index into the fixed target table
  flags            u32                  // bit 0: Test configuration
  assembly_key     [u8; 32]             // hash of the six section inputs' keys (S3 api, S3 layout,
                                        // ModuleBodies inline and comptime (after S6b, D-200), tooling,
                                        // S3 collect); final at assembly
  module_path_hash [u8; 32]             // BLAKE3 of the canonical module path (path itself is in tooling)
  reserved         [u8; 24] = 0
SectionDir[i] (64 bytes): kind u32, entry_count u32, offset u64, length u64,
                          section_hash [u8; 32], reserved [u8; 8]
Section   := KeyRow[entry_count] KeyBytes Payloads
KeyRow (56 bytes): key_off u32, key_len u32, body_off u64 (from Payloads start),
                   body_len u32, reserved u32 = 0, entry_hash [u8; 32]
```

Header: 8 + 4 + 4 + 16 + 4 + 4 + 32 + 32 + 24 = 128 bytes; the directory is
6 × 64 = 384 bytes. Sections are laid out in kind order, each 8-byte aligned,
with zero padding. Rows are sorted by `KeyBytes` (bytewise), so a reader finds
an entry by binary search without decoding others.

**Section kinds**: 1 `api`, 2 `layout`, 3 `inline`, 4 `comptime`, 5 `tooling`,
6 `collect` (D-106).

**Entry keys** (`KeyBytes`): one tag byte, then names joined by `0x00`:

| Tag | Entry | Section(s) |
| --- | --- | --- |
| `F` | exported function | api, comptime (non-generic) or inline (generic) |
| `T` | exported struct/enum | api, layout |
| `H` | full shape of an exported type: every field and case with names, types, attributes and export bits (R8-2) | layout |
| `I` | exported interface | api, inline (default methods) |
| `M` | `Type\0Method` or `Iface\0Method` | api, comptime or inline |
| `C` | conformance: canonical encoding of the head | api, inline (generic) |
| `K` | constant (type and grade) | api; comptime (`K\0Name`: the initializer of a body-graded constant) |
| `V` | constant value (signature-grade only, D-150) | api |
| `A` | exported alias | api |
| `N` | `N\0name`: the exported owners in this module that declare a member `name` (R5-7) | api |
| `R` | synthesized `requires` predicate of an item | inline |
| `P` | private closure member (`P` + private item path) | layout, inline, comptime |
| `G` | `G\0Registry\0Registrant`: one registration (D-106, D-177) | collect |
| `D` | documentation / spans / tooling data of an item | tooling |

**Canonical type encoding** (`TypeEnc`, `encoding_version` 2), used in every
payload and every hash. Version 1 had colliding and missing forms
(NEW-R03-4); version 2 gives every type form its own tag:

| Tag | Type | Payload |
| --- | --- | --- |
| 0x01 | integer | u8 code: 0 `i8`, 1 `i16`, 2 `i32`, 3 `i64` (= `int`), 4 `u8` (= `byte`), 5 `u16`, 6 `u32`, 7 `u64`, 8 `isize`, 9 `usize` |
| 0x02 | float | u8 code: 0 `f32`, 1 `f64` |
| 0x03/0x04/0x05/0x06 | `bool`/`rune`/`void`/`Never` | — |
| 0x07 | C scalar (D-91, distinct builtins) | u8 code: 0 `c_char`, 1 `c_schar`, 2 `c_uchar`, 3 `c_short`, 4 `c_ushort`, 5 `c_int`, 6 `c_uint`, 7 `c_long`, 8 `c_ulong`, 9 `c_longlong`, 10 `c_ulonglong`, 11 `c_wchar` |
| 0x10/0x11 | `T[]` / `change T[]` | T |
| 0x12 | `str` | — |
| 0x13/0x14 | `view T` / `change T` | T |
| 0x15 | `static` view | inner view encoding |
| 0x18 | `T[N]` | ConstEnc N, then T; nested arrays outer dimension first (`u8[4][16]` = 0x18 4 (0x18 16 u8)) |
| 0x19 | tuple | count, T* |
| 0x1A | `Range[T]` (builtin, D-76) | T |
| 0x20 | function type | u8 abi (0 Zaken, 1 `extern "C"`, D-83), u8 mode (0 view, 1 change, 2 take; 0 for C), u8 local (0 for C), count, params T*, result T, error set (empty for C) |
| 0x21 | `view any I` | interface ref, sorted associated bindings |
| 0x22 | `*T` | T |
| 0x23 | `*change T` | T |
| 0x24 | `T[*]` | T |
| 0x25 | `change T[*]` | T |
| 0x26 | `T[*:s]` sentinel-terminated (D-79; 1.0 admits only s = 0) | ConstEnc s, T |
| 0x27 | `change any I` | interface ref, sorted associated bindings |
| 0x28 | owned `any I` (the argument of `Box[any I]`, D-53) | interface ref, sorted associated bindings |
| 0x30 | nominal | ItemRefEnc, count, GenArgEnc* after defaults are substituted (`?T` is `Option[T]`, `?*T` is `Option[*T]`) |
| 0x31 | generic parameter | u8 depth (0 = innermost), u16 index |
| 0x32 | associated type | base T, interface ref, name |
| 0x33 | type-function projection | ItemRefEnc, GenArgEnc* |
| 0x34 | `Self` | — |

`ItemRefEnc` = package key string, module path string, item name, optional
member. Aliases are **expanded** and defaults **substituted** in every
encoding, so an item's encoding depends on what it means, not on how it was
spelled. Error sets encode as a count plus member encodings, already sorted.
Constant values (`ConstEnc`) encode integers and floats as fixed-width
little-endian, `bool` as one byte, `rune` as a `u32`, strings as length plus
bytes, arrays as count plus elements, tuples as count plus elements, structs as
fields in declaration order, and enums as a `u32` case index (declaration
order) followed by the payload fields.

**Hash widths.** Files store BLAKE3-256 (`Hash256`). Read sets, graph records
and `StableTypeKey` use `Hash128`, defined as the **first 16 bytes** of the
same `Hash256` (01 §4.1); no other truncation exists.

**`api` payloads** (fields in this fixed order):
- `F`/`M`: generics (params with their default encodings, bounds sorted by
  encoding, `requires` reference), receiver mode, params (name, mode, type),
  the `in` parameter (name, type, class) or absent, result type, result kind,
  `DepSpec` (rule byte, entries sorted by (source, via)), write-backs (sorted),
  passing per look parameter, error set, attrs (extern ABI, captures, lang,
  `unsafe_fn`, `noalloc`, `no_panic`, budget).
- `T`: `props_hash`, generics (with defaults), shape (struct: exported fields
  sorted by name with types, a `has_private_fields` flag; enum: cases sorted by
  name with payload names and types), declared props, the full `PropsScheme`.
- `I`: generics, required interfaces, members sorted by name (methods with
  signatures and a has-default bit, static functions, associated types with
  bounds and default presence, associated constants with types),
  dyn-compatible bit (computed from the signatures, 06 §6.3), deriver
  reference.
- `C`: head, associated type bindings, associated constant types and value
  hashes.
- `K`: type and grade. `V`: `ConstEnc` value, its two taint bits and its
  `unsafe_reached` class (2 bits, D-174, D-176). An exported `V` always has
  `options = 0`, because an Options-tainted exported value is ZK0640.
- `A`: generics, expanded target encoding.
- `N`: the sorted owners declaring the member name: each is (interface, item
  name) or (type, item name, inherent), exported ones only.

**`layout` payloads** (encoded by `zaken_sema::layout`, D-56, at S3): for a
non-generic exported type, size, alignment, field offsets in declaration order
(private fields included, unnamed), the enum tag encoding and niche; for a
generic exported type, the **recipe**: the full field list including private
field types as `TypeEnc` over parameters, plus `@repr`, so an importer
computes instance layouts itself. `H` entries carry the full shape for
reflection (names included) and the type's `shape_hash` (D-175: BLAKE3 over
the `header_hash` of every member in declaration order, private members
included). They are hashed beside the `api` entry and excluded from the
module interface hash, so E5a's "0 importer bodies" holds while every
evaluation that read the shape (`Fields()`, `Cases()`) re-runs, and a private
rename re-emits no object. Each exported type also exposes its `props` hash
and its per-target `layout` hash, which evaluations record as
`Props(type, hash)` and `Layout(type, target, hash)` (08 §7.9). Private types reachable from `inline` bodies get `P` entries holding
their recipe **and their `TypeProps`/`PropsScheme`**, so an importer's
`instance_props` and drop glue have every input.

**`inline` and `comptime` payloads** (encoded by `zaken_mir::zki_body`): the
checked MIR of the item in the form S7 and S8 consume (defined in
[05-mir](05-mir.md)), followed by the closure list.

**`collect` payloads** (section kind 6, D-106, D-177), per (module, target).
One `G` row per `@register` declaration of the module (source-written or
constructed, never a splice output), sorted by (registry type key, item key),
so the rows of one registry are contiguous. Each row holds `registry:
ItemRefEnc` (the type `R`), `item: ItemRefEnc` (the registrant), `kind: u8`
(the `DeclKind` tag: func, struct, enum, const), `payload: Option<ConstEnc>`
(the constant of `@register(r)`) and `payload_hash: Hash128`. After the rows,
a sub-hash table holds one `(registry ItemRefEnc, Hash128)` per distinct
registry type of the module, over that type's rows. The section has its own
key tag and is included in `assembly_key`; `assemble` takes six sections. It
is produced at S3 from `DeclTable.registrations` and the constructed
declarations, so a collector never waits for a body: a registration changes
no `api` hash, and a registrant's body edit changes nothing in the section.
**Scope of `meta.Collect[R]`** (D-177): the dependency closure of the
demanding package (the package of the `EvalSite`); the driver supplies, per
package in the closure, the module sub-hashes for `R` and the closure's
package-set hash, which the evaluation records. A collection demanded by a
signature of module `M` while a registrant's module depends on `M` is ZK0660,
naming the cycle.

**Hashing.** BLAKE3 in derive-key mode with context
`"zaken.zki.v2.<section>"`:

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
   closure member hashes)`, where the closure includes the `P` rows of the
   private functions it reaches **and the `layout` `P` rows of the private
   types it mentions** (NEW-R03-14).
5. `section_hash = H(kind ‖ for each row in key order: key_len ‖ KeyBytes ‖
   entry_hash)`. The module's interface hash is the `api` section hash; the
   file hash covers sections 1–4 and 6, never `tooling`.
6. **Reads of a range.** A collector records, per module it reads, the
   sub-hash of one registry (or `ABSENT`), so a registration of another
   registry in the same module does not re-run it.

**Closure rule.**
- `inline` holds every exported generic function and method, every generic
  conformance's methods, every exported interface's default methods, every
  exported type function, every `requires` predicate of an exported item, and
  the **private closure**: the private generic functions, private type
  functions and private default methods those bodies reach, as `P` entries.
  Private **non-generic** callees are referenced by link symbol, not copied.
  Private types those bodies construct get `P` entries in `layout`.
- `comptime` holds every exported non-generic function and method, the
  initializer of every exported body-graded constant (`K\0Name`), plus the
  private closure of **all** callees (generic and non-generic), as `P`
  entries: the interpreter cannot call native code. Callees in other modules
  are referenced by `ItemRefEnc` and resolved through that module's own
  `comptime` or `inline` entry. Generic items are evaluated from their `inline`
  entry and are never duplicated into `comptime`.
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
`encoding_version` with any payload codec (type encoding, constant encoding,
MIR codec, layout codec). A reader accepts a file only if both equal its own
and `compiler_id` matches. Any mismatch means "not present": the driver
rebuilds. There is no migration and no compatibility promise; `.zki` is never a
distribution format for third-party packages.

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
   The trust model of the cache that holds these files is 01 §4.4.

**`api diff` and the resolution digest (R5-7, D-160).** Adding a member is
not always compatible. `zaken api diff` compares the `api` sections of two
revisions entry by entry, and classifies each change:
- a removed or changed entry is **breaking**;
- an added `N` owner is **potentially breaking (resolution)**: in a module
  whose callers can see both owners, a call `x.Name(…)` that had one
  candidate now has two (04 §7.3 step 5, ZK0330), and an added inherent
  member takes precedence over an interface member of the same name (04 §7.3
  step 1), which changes the callee without an error;
- any other added entry is **compatible**.

Each potentially breaking report names a witness: a visible type that
conforms to (or declares) both owners. The `N` entries are the digest that
makes this cheap: a revision that adds no member name changes no `N` entry,
and `api diff` reports nothing in this class. They are also the index that
`MemberIndex` reads (04 §3.4), so the same change re-checks exactly the bodies
that looked the name up.

```zaken
// corpus: reject ZK0330
// package geo, module geo
export interface Shape { func Area(self): f64 }

// package ui (depends on geo), module ui, revision 1.1
import geo
export interface Widget {
    func Label(self): str
    func Area(self): f64 { return 0.0 }        // added in 1.1, with a default: `N\0Area` gains `Widget`
}
export struct Button { export width: f64; export height: f64 }
extend Button: geo.Shape { func Area(self): f64 { return self.width * self.height } }
extend Button: Widget { func Label(self): str { return "button" } }

// package app (depends on geo and ui)
import ui
func Total(b: ui.Button): f64 { return b.Area() }   // 1.0: one candidate; 1.1: ZK0330 (write geo.Shape.Area(b))
```

`zaken api diff ui@1.0 ui@1.1` reports `N\0Area` with the witness
`ui.Button: geo.Shape + ui.Widget`, classified potentially breaking.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-RES-1 | **S2 reads only syntax.** `DeclTable` is a function of the module's syntax trees for one file set; splice outputs join only `ModuleDecls`. | Key-completeness test (INV-X-2): mutate every input, compare keys; query instrumentation shows S2 demands nothing else |
| INV-RES-2 | **S3 never reads a body of its own module.** Signatures, constant grades, type properties, the conformance index and the `api`, `layout` and `collect` sections depend only on declaration headers (a `const` initializer is a header), upstream `api` entries and upstream evaluations. | Query-dependency instrumentation (INV-X-5): no S3 query of module M depends on S4/S5/S6/S7 of a body of M; the interpreter's `forbidden_module` guard |
| INV-RES-3 | **No unresolved name leaves S3.** Every type in a `Signature`, `TypeDef` or `InterfaceDef` is a resolved `TypeId` or `TypeKind::Error` with a diagnostic emitted. | Debug assertion on S3 products; fuzzing |
| INV-RES-4 | **Modules form a DAG in every (target, configuration).** Test modules are sinks. | `module_graph`; corpus `resolve/cycles`, `resolve/cycles-config`, `resolve/test-modules` |
| INV-RES-5 | **One interface per module across targets.** For a module with target-suffix files, the `api` section hash computed **without every `V` entry and without every entry carrying a target-tainted position** (each entry records whether any position in it is Target-tainted) is equal for every target the package supports. Target-tainted entries can exist only in platform modules (INV-RES-14), whose values and target-derived types (`u8[PathMax]`, D-46) may differ per target. Generated `cimport` raw modules are platform modules (A7); their safe modules obey this invariant (design/15 INV-FFI-8). | `identical_interface` check (§7, item 4); corpus `resolve/targets` |
| INV-RES-6 | **Canonical `.zki`.** Two runs with any thread count produce byte-identical files; `decode(encode(x)) = x`; `encode(decode(b)) = b`. | Double-run test (INV-X-1); a round-trip property test over generated signatures |
| INV-RES-7 | **No interner ID, position or host datum in a hash or a non-tooling section.** | A test that writes the same module under two interner seeds and two directory roots and compares bytes; E1 |
| INV-RES-8 | **Per-item locality.** Editing one declaration changes only its own `api` entry, the `api` entries of aliases that reach it, its `N` entries if it adds or removes a member name, and the `inline`/`comptime` entries whose closure contains it. | E-scenario counters E3, E4b, E6, E6b (§10) |
| INV-RES-9 | **Declared ⊒ computed.** Kind and `local` of every exported type are at least what its fields compute; must-finish containment holds; no view field in an owned type. | `props` checks; corpus `props/` |
| INV-RES-10 | **Type-definition facts are in `api`.** needs-drop, must-finish, kind, `local`, Copy and the drop facts of every exported type are in its `T` entry, so a private field edit that flips one changes `api`. | E5b counter test: the `T` entry hash changes; E5a: it does not |
| INV-RES-11 | **Instance properties have one function.** Only `props::instance_props` computes properties of instances; its inputs are the scheme, the arguments' props and the type-function results, and nothing else. | Architecture test (INV-X-3): no other module constructs `InstanceProps`; `instance_props` is `#[must_use]` and pure |
| INV-RES-12 | **Coherence.** No two visible conformance heads overlap; every conformance satisfies the per-package orphan rule. | `package_coherence`; corpus `coherence/` |
| INV-RES-13 | **Lookups are recorded.** Every name resolution, import, member lookup (found or absent), member-name candidate set, conformance lookup and constant-value read by S3 or S4 appears in the reader's read set with its answer hash (or `ABSENT`). | Key-completeness test; E6c |
| INV-RES-14 | **Taint stays out of public facts.** No Options-tainted value, and no Target-tainted value outside a platform module, appears in an exported signature, constant or layout. | Taint check in `sig`; corpus `comptime-sig/taint`; E7 (0 `api` changes) |
| INV-RES-15 | **Dependencies are signature-local.** `DepSpec`, `WriteBack` and `Passing` are a function of the signature text and the resolved types it mentions; E4 is always `Missing`, never a silent union. | Table test of every row in 04 §4.3 and H1–H24; fuzzing the default function against a brute-force reference |
| INV-RES-16 | **A rejected `.zki` is never used.** Version, key or hash mismatch makes the file absent. | Corruption test: flip one byte per section; the build must rebuild or fail cleanly |
| INV-RES-17 | **One producer.** Only `sig` constructs `Signature` and `ConstDef`, only `props` constructs `TypeProps`, only `coherence` constructs `ConformanceIndex`, only `zki` writes containers. | Rust privacy; architecture test |
| INV-RES-18 | **No post-body chain (D-150).** Every section an importer's S3 or S4 reads (`api`, `layout`, `collect`) is an S3 product; a body edit changes no entry of them. A signature position never reads a body-graded value. | Query-dependency instrumentation: no edge from an `api`, `layout` or `collect` producer to S4–S7 of the same module; the R8-1 trace test (01 §7.12): a private body edit changes 0 `api` hashes in every module |
| INV-RES-19 | **Shapes are complete.** `shape_hash` and the `H` entry cover every field and case, private ones included, with names, types and attributes; a reflection read records it, never the `api` hash. | E5a stale-derive scenario (01 REQ-DRV-E5a): adding or renaming a private field re-runs the derive |
| INV-RES-20 | **Collectors read only their scope.** A `meta.Collect[R]` evaluation reads `collect` rows only of the modules in the dependency closure of the demanding package (D-177), and records the closure's package-set hash and each (module, registry) sub-hash it read, present or absent; a signature-demanded collection that would read a module depending on the demanding module is ZK0660. | E13, E13b scenarios; query instrumentation |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-RES-1 | Index every declaration form of 03 §3.3–§3.11, merge `extend` blocks, reserve derive heads, record registrations | Corpus `index/` passes; every declaration form in 03 appears in at least one case |
| REQ-RES-2 | Resolve qualified imports, aliases, prelude, `internal/`, unused imports, bracket groups, cycles per (target, configuration), test modules | Corpus `resolve/` with one negative case per rule |
| REQ-RES-3 | Record E1–E4, G, `from`, `like`, Borrow/Inherit modes, W1 write-backs and passing exactly as 06 R5–R11 | A table test with one row per rule and one per H-case; the M1 prototype uses the same function |
| REQ-RES-4 | Flatten, deduplicate and sort error sets; reject non-owned members | Corpus `sig/errors` |
| REQ-RES-5 | Compute `TypeProps` and check declarations; compute `instance_props` | Corpus `props/`; a property test: `instance_props` is monotone in its arguments, and `AnyArg`/`AllArgs` match a brute-force reference |
| REQ-RES-6 | Conformance index with visibility, orphan and overlap rules | Corpus `coherence/` |
| REQ-RES-7 | S3 evaluations restricted to upstream; constant grades; taint enforced | Corpus `comptime-sig/` and `const/grades` |
| REQ-RES-8 | `.zki` writer and reader as specified in §4.7 | Round-trip and corruption tests; INV-RES-6, -16; a collision test: every pair of distinct `TypeEnc` table rows over generated types encodes differently |
| REQ-RES-9 (perf) | **S2 throughput** ≥ 1M source lines/s per core (headers only) | Benchmark suite, five shapes at 100K lines. **E**: S2 is ≤ 5% of the T1 front-end budget (50K lines/s/core) |
| REQ-RES-10 (perf) | **S3 cost** ≤ 10% of front-end CPU time on the generated shapes; S3 wall time on the critical path ≤ 5 ms per module-graph wave at 100K lines | `--timings` stage breakdown. **E** from T3 (0.5 s cold check of 100K lines) |
| REQ-RES-11 (perf) | **Signature edit** (E6): S3 re-runs only for the edited module and for downstream modules whose S3 read the item; early cutoff stops at unchanged entries | Work counters: `sig.items_resolved`; contributes to T9 (≤ 0.3 s + 20 ms·k) |
| REQ-RES-12 (perf) | **Std import** (T14 ≤ 20 ms): opening all of Std's `.zki` files costs O(rows), ≤ 0.1 ms per module; decoding an entry ≤ 2 µs at the median | Benchmark `std-open`; counters `zki.rows_scanned`, `zki.entries_decoded`. **E**: 0.1 ms is one `mmap` plus a header and directory check (512 bytes) and a binary search; 2 µs is a 200-byte payload decoded at ≈ 100 MB/s, a conservative rate for ULEB128 decoding |
| REQ-RES-13 (perf) | **Allocation**: S2 and S3 allocate from per-module arenas; heap allocations per module ≤ 32 plus arena chunk growths | Allocation counter per stage (00 §7); 10% regression gate. **U**: no measured reference; the M2 baseline replaces it |
| REQ-RES-14 (perf) | **Multi-target cost** is paid only by modules with target-suffix files | Counter `sig.target_variants` = number of (suffix module × supported target) |
| REQ-RES-15 | Determinism under any thread count | INV-X-1 double-run and randomized-thread tests |

## 7. Algorithms

1. **Indexing.** One linear walk over each file's top-level syntax nodes; a
   sort of names by bytes per module. O(n log n) in declarations. *Rejected:*
   a global name table across modules (forces global invalidation).
2. **Module graphs.** Tarjan SCC over import edges, O(V + E), once per (target,
   configuration); the configurations share the edges of files without a
   suffix, so the extra cost is proportional to suffix-file edges. Waves by
   longest path. *Rejected:* allowing cycles and checking SCCs together
   (Buk's package-wide SCC); one union graph (§4.2 rule 8).
3. **Signature resolution.** A memoized query per item; within a module, items
   are resolved on demand, so declaration order is irrelevant. Alias cycles
   are detected by an on-stack mark and reported (ZK0210). O(size of headers).
4. **Identical interface across targets.** For each module with suffix files,
   run S2/S3 once per supported target (the `[package] targets` list,
   default the four 1.0 targets, D-46) and compare `api` section hashes
   (excluding `V` entries and target-tainted entries, INV-RES-5); on a
   mismatch, diff the sorted rows and report each differing entry with the
   targets involved (ZK0250). Std ships its platform modules' interfaces for
   all supported targets, so no foreign toolchain is needed (D-Q11). Cost:
   (#targets − 1) extra S2/S3 runs for those modules only.
5. **Type properties.** Tarjan SCC over the type-definition graph of the
   module, then a monotone fixpoint on a lattice of height ≤ 3 per property:
   O(fields × 3). *Rejected:* inferring kind or `local` from use (Buk's
   body-derived facts; B-F1).
6. **Dependency defaults.** A pure function over `(params, receiver, alloc,
   result, explicit from, like)`: O(params). *Rejected:* a union default for E4
   (04 §4.3); body-inferred dependencies (P3).
7. **Coherence.** Bucket heads by (interface, type head constructor), plus one
   wildcard bucket per interface; unify within buckets and the wildcard bucket
   against all: O(h + Σ bucket² + w·h). Lookup is a binary search in the bucket
   followed by one-way matching. *Rejected:* storing negative conformances
   (unbounded); a trait solver with search (no overlap and no specialization
   make it unnecessary).
8. **Hashing and encoding.** One canonical encoder writes both the file bytes
   and the hash input, so they cannot diverge. BLAKE3 with per-section
   derive-key contexts. *Rejected:* a global string table in the file
   (inserting a string shifts indices and changes unrelated entries' hashes);
   a textual interface format (slow to read, ambiguous canonical form);
   folding mentioned items' hashes into every entry (transitive invalidation
   chains).
9. **Reading.** `mmap` plus binary search over fixed-size key rows; lazy decode
   with hash check on first decode.
10. **Constant grades.** One pass over each `const` header's resolved names:
    O(initializer size). *Rejected:* grading by attempting an evaluation (it
    would make S3 depend on a failure); putting body-graded values in `api`
    (the post-body chain of NEW-R03-13 and R8-1).

## 8. Failure modes

| ID | Failure | Class | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-RES-1 | An alias entry omits its target's hash; a reader of the alias keeps stale results after the target changes | wrong code | E6b counter test; key-completeness test | Fix the encoder; regression test in the same change |
| FAIL-RES-2 | A type-definition property is missing from the `T` entry; E5b leaves stale accepted code | wrong code | E5b test; INV-RES-10 | Same |
| FAIL-RES-3 | Sorting by interner ID or hash-map order; files differ across runs | internal error (non-determinism, cache misses) | Double-run test | Fix; add the field to the canonical-order test |
| FAIL-RES-4 | A dependency default picks the wrong source (E3 with two sources, mode Inherit where Borrow is required, a G entry replacing an E1 borrow) | wrong code (unsound borrow acceptance) | Table test; M1 lattice and oracle; fuzzing against the reference function | Soundness-core review; design amendment if the rule text is at fault |
| FAIL-RES-5 | An S3 evaluation reaches a body of its own module | false rejection (with a clear diagnostic) or a query cycle (internal error) | `forbidden_module` guard; cycle detector in the driver | ZK0630 names the call path and the rule (08 §8.2) |
| FAIL-RES-6 | Private details leak into `api` (field order, private names), so the cross-target check fails spuriously or E5a invalidates importers | false rejection / performance cliff | E5a counter; `resolve/targets` corpus | Move the datum to `layout` or `tooling` |
| FAIL-RES-7 | A corrupted cache `.zki` | internal error | Hash verification (INV-RES-16) | Discard and rebuild; Std corruption is a hard error |
| FAIL-RES-8 | Many blanket conformances make overlap checking quadratic | performance cliff | `coherence.unify_pairs` counter on the benchmark suite | Finer buckets (by first argument head) |
| FAIL-RES-9 | A pathological finite obligation chain in lookup | performance cliff | Step budget (§4.5 item 6) | ZK0223 naming the chain |
| FAIL-RES-10 | Too many S3 evaluations (module splices calling expensive generators) | performance cliff | `sig.evals` counter and evaluation step budgets (08 §8.2) | Budget error naming the evaluation |
| FAIL-RES-11 | Missing read record on an absent lookup (inherent member, conformance, member name) | wrong code (stale resolution after E6c) | E6c test; key-completeness test | Fix the recorder call site |
| FAIL-RES-12 | Taint not propagated through a constant chain | wrong code (target-dependent public interface) | `comptime-sig/taint` corpus; cross-target check catches the visible part | Fix propagation in `EvalResult` handling |
| FAIL-RES-13 | A constant is graded signature while its initializer reaches its own module (a missed name kind) | internal error (an S3 evaluation hits the `forbidden_module` guard) | The guard (ZK0630 would name a compiler bug); grade table test | Fix the grade pass; regression test |
| FAIL-RES-14 | Two distinct types share a `TypeEnc` (a missing tag) | wrong code (one instance or one cache entry for two types) | REQ-RES-8 collision test | New tag; `encoding_version` bump |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance |
| --- | --- | --- | --- |
| DEL-RES-M0-1 | M0 | `zaken_sema` module skeleton (`index`, `resolve`, `sig`, `props`, `coherence`, `zki`) with private fact constructors registered in the architecture test | Architecture test passes; file and function budgets hold |
| DEL-RES-M1-1 | M1 | `sig::deps`, the W1 write-back function and `Passing` as standalone pure functions over a toy type representation, used by the borrow prototype | Table test of every 06 R5–R11 rule and H1–H24 signature; the prototype links the same code |
| DEL-RES-M2-1 | M2 | S2 `index` with target file selection, derive heads, registrations, naming check | REQ-RES-1; REQ-RES-9 measured on the benchmark suite |
| DEL-RES-M2-2 | M2 | `resolve`, bracket groups and `module_graph` per (target, configuration), test modules | REQ-RES-2; INV-RES-4 |
| DEL-RES-M2-3 | M2 | S3 `sig` (signatures, generics with defaults, bounds, deps, write-backs, passing, error sets, constant grades) and `props` (`TypeProps`, `instance_props`) | REQ-RES-3/4/5/7; INV-RES-9/10/11/15/18 |
| DEL-RES-M2-4 | M2 | `coherence` with visibility, orphan and overlap checks | REQ-RES-6; INV-RES-12/13 |
| DEL-RES-M2-5 | M2 | `.zki` container (six sections), `api` and `tooling` sections, the `layout`/`inline`/`comptime`/`collect` slots, reader and verification | REQ-RES-8; INV-RES-6/7/16; E1, E2, E3, E5a, E5b, E6, E6b, E6c invariants pass on the benchmark suite |
| DEL-RES-M2-6 | M2 | S3 evaluation of scalar constants in types via `zaken_interp`, with the upstream guard | `comptime-sig/` scalar cases; INV-RES-2 |
| DEL-RES-M2-7 | M2 | `layout`: the pure, target-parametrized layout function implementing [09-codegen](09-codegen.md) §7.3 items 1–6, 8, 9, and the `.zki` `layout` payload with `H` and `P` rows (D-56) | `TypeQuery` folds agree with C `sizeof`/`alignof` for `@repr(C)` types on all targets; one implementation (grep-checked) |
| DEL-RES-M3-1 | M3 | Write-backs and `DepSpec` consumed by the borrow analysis on real MIR; any mismatch found by the lattice is fixed here or by amendment | Lattice axes "route" and "holder: change parameter written by the callee" pass with the oracle |
| DEL-RES-M4-1 | M4 | Std precompiled `.zki` shipped with the toolchain; Std file verification; cross-target identical-interface check on Std's `os` modules | T14 ≤ 20 ms (gate); INV-RES-5 on all four 1.0 targets |
| DEL-RES-M4-2 | M4 | Basic derive: reserved heads for `Eq`, `Hash`, `Copy`, `Debug`; generic derive heads with the fieldwise bound | Corpus `derive/heads`; E5a/E5b with derived conformances, including the stale-derive case (INV-RES-19) |
| DEL-RES-M5-1 | M5 | Module splices (module-local registry splices over `meta.Module().Decls().WithAttribute`), constructed declarations, `GenOutput`/`GenDecls` (D-178), type construction entering `api`, type functions in field types, `requires` predicates, taint, collectors with the `collect` section and their reads (D-177) | REQ-RES-7; INV-RES-14/20; E7, E11, E12, E13, E13b invariants; T9 (gate) |
| DEL-RES-M6-1 | M6 | `zaken api diff` over two `.zki` sets (per-entry diff by key, with the resolution class of §4.7 and witnesses) and the `tooling` section for LSP hover and go-to-definition | `api diff` reports exactly the changed entries on a scripted history, including the `Area` case of §4.7; T12 support |
| DEL-RES-M7-1 | M7 | `.zki` format v2 frozen and documented as an appendix to this document; edition policy for `api`-visible changes | Review against the edition policy (14-process) |

## 10. Tests

**Corpus families** (`tests/corpus/`): `index/`, `resolve/` (imports, aliases,
`internal/`, unused imports, bracket groups, `cycles/`, `cycles-config/`,
`test-modules/`, `targets/` with suffix files), `sig/` (defaults E1–E4, G,
`from`, `like`, write-backs, passing, error sets, named parameters, generic
defaults, the `Stack` case of §4.3), `props/` (kind, Copy, `local`,
conditional `@shareable`, needs-drop, must-finish, associated bounds, ZK0110),
`coherence/` (orphan, overlap, blanket, wildcard bucket, visibility),
`comptime-sig/` (upstream rule, taint, splices), `const/grades` (§4.6),
`zki/` (round trip, collisions, corruption, determinism; driven by the test
runner, not by source headers), `api-diff/` (the `Area` case).

**Lattice axes** (13-testing) that depend on this subsystem: *route* (direct,
helper, interface, generic: the signature facts each route reads), *holder:
`change` parameter written by the callee* (write-backs), *view producer:
generic instance* (rule G, `instance_props`).

**Benchmark scenarios** (12 §12.6) owned or co-owned here, with the invariant
checked:
- E3b: only the evaluations that called the item re-run (`comptime` entry key).
- E4 / E4b: only instances whose `inline` closure contains the edited item
  re-instantiate; no `api` entry changes.
- E5a: only the `layout` `T` entry changes; 0 bodies re-checked; evaluations
  that recorded the `H` entry or a `Layout` read re-run (01 REQ-DRV-E5a).
- E5b: the `T` entry changes; re-checked bodies ≤ the bodies whose read set or
  props digest contains the type.
- E6: re-checked bodies ≤ readers of the item. E6b: alias readers included.
- E6c: only bodies that recorded the (type, interface) lookup re-check.
- E7: 0 `api` entries change (taint rule).
- E10: 0 changes for a file rename without a suffix change.
- E13: a registration added to an upstream module changes only that module's
  `collect` section; only collectors that recorded that (module, registry)
  sub-hash re-run. E13b (01 REQ-DRV-E13b): only collections of `R` whose
  scope contains the registration re-run, and an unchanged output stops
  invalidation.
- R8-1: a private body edit behind a body-graded constant changes 0 `api`
  hashes (01 §7.12).
- Wall-time targets: T9 (gate M5), T14 (gate M4); REQ-RES-9/10 as warnings.

## 11. Review checklist

1. Does the change name its DEL, INV and REQ IDs?
2. Does any new datum in a non-`tooling` section contain a position, path,
   interner ID or hash-map order? (INV-RES-7)
3. Does every new lookup record its answer, including `Absent`? (INV-RES-13)
4. Does any S3 code path demand a body or an evaluation that could reach the
   own module? Does any new `api` datum come from after S3? (INV-RES-2, -18)
5. If `DepSpec`, write-backs or `instance_props` changed: is the 06 R5–R11
   table test updated, and has the change had soundness-core review?
6. Does a new type property enter the `T` entry and `PropsScheme`? (INV-RES-10)
7. Is every match over `DeclKind`, `MemberKind`, `TypeEnc` tags or
   `DepRule` exhaustive? (INV-X-4)
8. Are new encodings covered by the round-trip and collision tests and
   versioned (`encoding_version` bumped)?
9. Do file and function budgets still hold (≤ 1,500 / ≤ 200 lines)?
10. Are allocation counters for S2/S3 within 10% of the previous baseline?

### 11.1 Diagnostics allocated here (block ZK0200–ZK0299)

| Code | Meaning | Section |
| --- | --- | --- |
| ZK0201 | Unresolved name | §4.2 |
| ZK0202 | Item not exported by, or absent from, the imported module | §4.2 rule 2 |
| ZK0203 | `internal/` visibility violation | §4.2 rule 4 |
| ZK0204 | Unused import | §4.2 rule 5 |
| ZK0205 | Import cycle, naming its (target, configuration) set | §4.2 rule 8 |
| ZK0206 | An in-module test imports a module that imports its own module | §4.2 rule 9 |
| ZK0207 | Import qualifier clashes with a module declaration | §4.2 rule 1 |
| ZK0208 | Naming convention (machine-applicable rename) | §4.1 rule 5 |
| ZK0209 | Duplicate declaration or member | §4.1 rule 2 |
| ZK0210 | Alias cycle | §7 item 3 |
| ZK0211 | Bracket-group error (argument count, dimension on a non-type, non-constant length) | §4.2 rule 7 |
| ZK0212 | Default type argument not trailing, or unavailable on this target | §4.3 |
| ZK0213 | Too many generic parameters (> 16) or value parameters (> 64) | §4.3 |
| ZK0220 | Orphan rule | §4.5 |
| ZK0221 | Overlapping conformances | §4.5 |
| ZK0222 | An associated type binding violates its declared bound | §4.3 |
| ZK0223 | Obligation step budget exceeded | §4.5 |
| ZK0230 | Exported type computes `local` without declaring `@local` | §4.4 |
| ZK0231 | A type with a must-finish field is not `@must_finish` | §4.4 |
| ZK0250 | Interface differs across supported targets | §7 item 4 |
| ZK0251 | A body-graded constant's value in a signature position | §4.6 |
| ZK0252 | A body-graded constant without an explicit type | §4.6 |
| ZK0262 | Error-set member is not `Owned` | §4.3 |
| ZK0263 | A `noalloc` function declares an `in` parameter | §4.3 |
| ZK0264 | Two members of an error set written in a signature share a tag (D-207) | §4.3 |

ZK0240 and ZK0241 (foreign idioms, AF-L7) stay as 11 §4.4 lists them. That is
27 codes against the block's budget of 30. Codes in other blocks that S3
emits: ZK0110, ZK0111, ZK0114 (bodiless items only), ZK0115, ZK0116 (BCK
block, SIG checks); ZK0630, ZK0631, ZK0640, ZK0651, ZK0654, ZK0660, ZK0661
(INT block).

## 12. Resolved contradictions

Each item was a contradiction found in 00, the chapters or a review, with the
resolution this document applies. All are closed (D-89).

1. **00 §5.** Instance-property function home: `zaken_sema::props::instance_props`;
   `mono` caches its results.
2. **D-56, 00 §2 and §5.** `.zki` assembly: `zaken_sema::zki` owns the container,
   `api`, `collect`, `tooling` and hashing; the `layout` payload comes from
   `zaken_sema::layout`, the `inline`/`comptime` payloads from
   `zaken_mir::zki_body`; the driver assembles.
3. **Exported constant values (09 §9.4 vs 00 §3).** Superseded by D-150: `V`
   entries exist only for signature-grade constants and are produced at S3;
   body-graded values are content-keyed evaluations, never in `api` (§4.6).
4. **09 §9.4.** Parameter names are in `api`, because named arguments make them
   API (D-40).
5. **D-46.** Supported target list: `[package] targets = [...]`, default the
   four 1.0 targets of 00 §1 (09 §9.5).
6. **D-46, NEW-R03-12.** Options taint: forbidden in every exported signature,
   constant and layout; target taint only outside platform modules, with
   layout reads counted as target reads; two bits per evaluation (§4.6).
7. **00 §5, 09 §9.4.** Only present conformance entries are stored; absence is
   recorded in the reader's read set (§4.5).
8. **D-39–D-45.** Deriver interfaces have defaulted associated items only (D-42,
   §4.6); conformance visibility, per-package coherence and prelude shadowing
   (D-43, §4.5). D-39, D-40, D-41, D-44 and D-45 are body checking rules
   ([04-types-hir](04-types-hir.md)).
9. **NEW-R03-1, -2, -10 (06 R6, R7, R9, R10).** E1–E3 apply only to `View`
   results; G entries are independent of E1–E3 entries; the contract types are
   06's names, defined here; ZK0114 is reported by BCK with the fix (S3 for
   bodiless members only).
10. **NEW-R03-17.** Import roots use the importing package's manifest.
