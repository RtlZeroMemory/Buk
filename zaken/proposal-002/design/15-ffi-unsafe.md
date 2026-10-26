# Zaken engineering design: C interop and unsafe code (FFI)

ID prefix: **FFI**. Status: design for review. Nothing here is implemented, and no number in this document is a
measurement. Budgets are labelled **D** (derived), **E** (estimated) or **U** (unanchored), as in
[../12-performance.md](../12-performance.md). Decisions D-77 to D-85, D-91, D-98 and D-230 to D-243 in
[../17-open-questions.md](../17-open-questions.md) are binding here. The proposal chapter is
[../20-ffi-unsafe.md](../20-ffi-unsafe.md).

Zaken imports a C header twice. The **raw** module is exact and verified against clang. The **safe** module is
generated from written facts (`bind.toml`) and header annotations. It never guesses: a missing fact blocks safe
generation and leaves the raw layer available. That rule is Buk's (`F:\Buk\language\ffi-treaties.md:29-30, 39-42`);
§4.3 maps every treaty fact to a Zaken fact or argues its omission.

**What is guaranteed, and what is not** (stated exactly in §7.7.6). Every fact becomes an ordinary Zaken signature,
checked by the rules of [06-borrowck](06-borrowck.md); the FFI adds no view rule. If the facts are true of the C
library, safe code cannot cause a use-after-free, a double free, an out-of-bounds access or a data race through a
generated module. A false fact gives wrong code; the debug ledger, the traps of §7.7.5, the sanitizers and the
protocol fixtures catch false facts, and nothing prevents them. The generator itself makes no soundness claim before
its M4 gate (DEL-FFI-M4-3, D-98).

## 1. Purpose and scope

In scope:
1. **The bundled clang** (D-77): `zaken cc` for `[native]` C and assembly, the clang AST bridge, version pinning.
2. **Raw import** (D-78, D-79): the C-to-Zaken type mapping, unimportable types and their cascade, macros,
   `static inline` and variadic shims, layout and ABI verification, names, platform variance, caching.
3. **Safe generation**: the `bind.toml` schema and its closed fact list, facts from header annotations, the receiver
   mode rule, parent and child handles, callbacks and their teardown, worked examples.
4. **Win32 metadata bindings** for `std/os/windows` (D-84), with COM as plain vtable structs.
5. **Exporting to C** (D-82): `export extern "C"`, representation attributes, `zaken c-header`, exported handles,
   foreign-thread entry, `staticlib` and `dylib` outputs.
6. **Callbacks and threads** (D-83): `ffi.Callback`, `task.Enter`, contract C10 of [10-runtime](10-runtime.md).
7. **Linking**: library search, `pkg-config`, the copied library closure and rpath, link order, LTO, locked inputs.
8. **Unsafe code** (D-80, D-81): operations U1–U7, `unsafe func` and `/// Requires:`, the checking model (audit,
   targeted runtime checks, the oracle, sanitizers).

**Non-goals for 1.0** (D-85, D-240). Each requested item is a ZK0704 or ZK0705 that names it; the raw layer stays.
- Inline assembly (use `.s`/`.asm` in `[native]`), direct C++ import (use C shims), cross-compiling C (D-85).
- Variadic functions defined in Zaken. Calling a variadic C function goes through a declared fixed-arity shim
  (§7.4). **Format-string variadics** (`printf`, `scanf` and every function clang records with `format(...)`) are
  raw-only in 1.0 (D-240).
- MinGW/GNU ABI on Windows (§7.12); safe COM projections (§7.9); a Zaken-to-Zaken dynamic ABI (DEL-CG-M7-1).
- Facts inferred from names or from C bodies (INV-FFI-6).
- Safe wrappers for protocols the facts cannot express soundly in 1.0:
  - callbacks that may not call into the library at all, and retained callbacks that may not call their receiver
    (only a `call` callback's receiver is protected statically, §7.10.3);
  - teardown by a final callback (`uv_close`, sqlite's `xDestroy`) (NEW-ffi-6);
  - retention that ends at a call other than a dedicated release function (sqlite `SQLITE_STATIC` bindings; use
    `SQLITE_TRANSIENT`, which copies) (NEW-ffi-3);
  - a child that keeps its parent alive by a count, so it can live in an owned struct (NEW-ffi-4);
  - handles callable from many threads but freed only on their creating thread (bind them `affine`).

## 2. Owner

| Module | Contents | Review tier |
| --- | --- | --- |
| `zaken_driver::cc` | Locating and running the bundled clang, `llvm-ml` and the bridge as sandboxed build actions (08 §7.12); `zaken cc`; flag policy; depfiles and include closures; SDK detection; the `.pc` reader (§7.12) | 1 |
| `tools/zaken-clang-bridge` (C++, ≈ 3K lines (E), built against the bundled clang) | Walks clang's AST and preprocessing record; writes the C declaration table (CDT, §4.1): declarations, layouts, ABI records, attributes, macros | **3** (ground truth for layout) |
| `zaken_sema::cimport` | **Pure**: CDT plus target plus `bind.toml` → raw text, safe text, shim C source, report (INV-DRV-5). Contains the **safe generator** | **3** (R14-2: the safe generator is Tier C) |
| `zaken_codegen::abi` (owned by [09-codegen](09-codegen.md) §7.3) | Extended here: `abi::c::check_record` against clang's ABI record | **3** (as 09) |
| `zaken_sema::check::unsafe_ops` | The single table of U1–U7 read by S4, `audit` and `query unsafe` | **3** |
| `zaken_driver::audit` | `zaken audit` over compiler facts | 1 |
| `tools/winmd-gen` (Rust, at Std build) | win32metadata `.winmd` → CDT | 1; its output in Std is 3 |
| `std/ffi` | §4.6: C scalar helpers, C strings, `Handle`, `Transfer`, callbacks and the lease table, registrations, `Exported`, the ledger, `com` | **3** (unsafe Std) |
| `std/os/{windows,posix,linux,macos}` (generated parts) | Generated raw and safe modules | **3** |

`zaken_sema` gains no dependency on `zaken_codegen`; the driver runs the ABI check (§7.3). The rows above are requested
for [14-process](14-process.md) §4.4 (request ffi-1), so no FFI path defaults to Tier 1.

## 3. Interfaces

### 3.1 Rust contracts

```rust
// zaken_driver::cc — native actions (all are build-graph actions, keyed, sandboxed)
pub struct ToolIdentity { pub llvm_release: &'static str, pub bridge_version: u32, pub hash: Hash128 }
pub enum CcAction {
    Compile { src: InputPath, lang: SrcLang /* C | Asm | Masm */, flags: FlagSet, target: Target, mode: BuildMode },
    Shim    { cdt: Hash128, shim_src: BlobRef, target: Target, mode: BuildMode },   // static inline + variadic shims
    Dump    { req: ImportRequest },                                                  // runs the bridge → CDT
}
pub struct ImportRequest {
    pub headers: Vec<InputPath>, pub defines: Vec<(String, Option<String>)>, pub include: Vec<InputPath>,
    pub target: Target, pub sdk: SdkIdentity,
}
pub struct IncludeClosure { pub files: Vec<(PathKey, Hash128)>, pub misses: Vec<PathKey> } // misses: probed, absent
pub fn run(action: &CcAction, sandbox: &Sandbox) -> Result<CcOutput, CcError>;      // CcError → ZK0705 / ZK0903
pub fn detect_sdk(target: Target) -> Result<SdkIdentity, CcError>;
pub fn read_pc(name: &str, search: &[PathKey]) -> Result<PcResolution, CcError>;    // §7.12; hashed into the lock

// zaken_sema::cimport — pure
pub fn raw(cdt: &Cdt, target: Target, cfg: &ImportCfg) -> RawOutput;                // text + shims + report
pub fn safe(raws: &[(Target, &Cdt)], bind: &BindFile, cfg: &ImportCfg) -> Result<SafeOutput, Vec<BindError>>;
pub fn parse_bind(bytes: &[u8]) -> Result<BindFile, Vec<BindError>>;                // schema zaken.bind.v1
pub fn header(api: &ExportApi, target_set: &[Target]) -> String;                   // zaken c-header

pub struct RawOutput  { pub files: Vec<GenFile>, pub shims: Option<String>, pub report: ImportReport, pub abi_records: Vec<AbiRecord> }
pub struct SafeOutput { pub files: Vec<GenFile>, pub report: ImportReport }
pub struct GenFile    { pub rel_path: String, pub text: String }                     // deterministic bytes
pub struct Skipped    { pub decl: Sym, pub root: RootCause, pub via: Vec<Sym> }      // §4.4.2: one entry per skipped declaration

// zaken_codegen::abi (extension of 09 §7.3)
pub fn check_record(sig: &CSig, rec: &AbiRecord, target: Target) -> Result<(), AbiMismatch>; // → ZK0706
```

### 3.2 Facts produced and read

| Fact | Role | Notes |
| --- | --- | --- |
| CDT per (headers, target) | **Produced** by the bridge action | Content-addressed; the only input of `cimport::raw` |
| Raw and safe text, shim C source, report | **Produced** by `cimport` | Written to `.zaken/gen/cimport/<key>/`; parsed as source (the INV-INT-9 exception) |
| `@c_layout` attributes | Produced by `cimport`, **checked** by `zaken_sema::layout` | A mismatch is ZK0706 (§7.3) |
| Skipped declarations with root causes | Produced by `cimport::raw` | Read by the resolver for ZK0705 (§4.4.2) |
| Unsafe-operation sites (U1–U7) per body | **Produced** by S4 `check::unsafe_ops` | Read by `audit`, `query unsafe`, `query effects` (D-88) |
| `TypeProps.local` and `@shareable` | Read (S3) | Generated `@shareable` assertions cite their `threads` fact |
| `Layout` | Read (`zaken_sema::layout`, D-56) | Never recomputed here (INV-X-3) |
| Native input hashes | Produced by `cc`; recorded in `zaken.lock` | INV-FFI-15 |

The FFI adds **no intrinsic, lang item or keyword** (INV-FFI-21). Raw dereference, offset and casts are MIR operations
(05 §4.8.4). `mem.Bits` is Std code over I12 `RawMove`. Trampolines are generated `extern "C"` functions over
`std/ffi`. `task.Enter` is Std code over I21. Every key of `bind.toml` is data, not syntax.

## 4. Data structures

### 4.1 The C declaration table (CDT)

The CDT is a flat, versioned binary file (`zaken.cdt.v1`) with `u32` IDs and interned strings, sorted by (file, offset),
so its order is clang's source order and never a hash order.

```rust
pub struct Cdt {
    pub target: Target, pub tool: ToolIdentity,
    pub files: Vec<CFile>,                    // path key, content hash, is_system
    pub types: Vec<CType>,                    // hash-consed
    pub decls: Vec<CDecl>,                    // source order
    pub macros: Vec<CMacro>,
    pub expansions: Vec<CExpansion>,          // macro expansions with source ranges (SAL recovery, §7.6)
    pub abi: Vec<AbiRecord>,                  // one per function type, from clang CodeGen
}
pub enum CType {
    Void, Bool, Char { signed: bool }, Int { kind: CIntKind, signed: bool },
    Fixed { bits: u8, signed: bool },          // typedef chain ends in <stdint.h>'s exact-width names
    Float(CFloat /* F32 | F64 */),
    Pointer { pointee: CTypeId, quals: Quals, null: Nullability, bounds: Option<Bounds> },
    Array { elem: CTypeId, len: Option<u64> },
    Func { ret: CTypeId, params: Range<u32>, variadic: bool, format: Option<FormatAttr>, abi: AbiRecordId, noreturn: bool },
    Record(DeclId), Enum(DeclId), Typedef(DeclId),
    Root(RootKind),                            // recorded but never imported: §4.4.2
}
pub enum RootKind { LongDouble, Vector { lanes: u32 }, Atomic(CTypeId), Complex, BitInt(u32), Int128, Float16, Block }
pub struct Quals { pub konst: bool, pub volatile: bool, pub restrict: bool }
pub enum Nullability { Unspecified, NonNull, Nullable }
pub enum Bounds { CountedBy(ParamOrField), SizedBy(ParamOrField), NullTerminated }
pub enum CDecl {
    Record { name: Option<Sym>, union: bool, fields: Range<u32>, size: u64, align: u32, complete: bool, packed: bool },
    Enum { name: Option<Sym>, underlying: CTypeId, cases: Range<u32>, flag: bool, closed: bool },
    Typedef { name: Sym, ty: CTypeId },
    Func { name: Sym, ty: CTypeId, params: Range<u32>, attrs: FnAttrs, inline_static: bool },
    Var { name: Sym, ty: CTypeId, thread_local: bool },
}
pub struct CField { pub name: Option<Sym>, pub ty: CTypeId, pub offset_bits: u64, pub bit_width: Option<u8> }
pub struct FnAttrs { pub malloc: Option<Option<Sym>>, pub returns_nonnull: bool, pub nonnull: BitSet, pub cf_retained: bool, pub deprecated: bool }
pub struct CMacro { pub name: Sym, pub params: Option<Range<u32>>, pub tokens: Range<u32>, pub value: Option<CConst>, pub typed_expr: Option<CExprId> }
pub struct AbiRecord { pub ret: ArgClass, pub args: Range<u32>, pub sret: bool }   // clang's ABIArgInfo, encoded
```

### 4.2 `bind.toml` (schema `zaken.bind.v1`)

A flat list of tables, one per C entity. Every key is a fact or a naming choice; unknown keys are errors. Every fact
keeps its evidence (its `bind.toml` line, or the header location of the annotation it came from), which appears in
the generated `unsafe` reason and in `zaken audit`. The example is the complete binding of the sqlite fixture (F1, §10).

```toml
schema = "zaken.bind.v1"

[import]                          # what to import (also accepted in zaken.toml [[native.cimport]])
headers = ["vendor/sqlite3.h"]
include = ["vendor"]
module  = "sqlite"                # safe module; the raw module is "sqlite/raw"
strip   = ["sqlite3_", "SQLITE_"] # prefixes removed when naming safe items
only    = ["sqlite3_*", "SQLITE_*"]

[link]
sources = ["vendor/sqlite3.c"]
c_flags = ["-DSQLITE_THREADSAFE=2"]          # multi-thread mode: a connection is used by one thread at a time

[error.Code]                      # an error convention, reusable by name
convention = "status"
type       = "c_int"
ok         = ["SQLITE_OK"]
enum       = { name = "SqliteError", cases = "SQLITE_*", exclude = ["SQLITE_OK", "SQLITE_ROW", "SQLITE_DONE"], unknown = "Other" }
message    = "sqlite3_errstr"     # static text for Display

[type.sqlite3]
name    = "Database"
handle  = { free = "sqlite3_close_v2" }
threads = "movable"               # any thread, one at a time (SQLITE_THREADSAFE=2)

[type.sqlite3_stmt]
name    = "Statement"
handle  = { free = "sqlite3_finalize", free_result = "ignore" }
threads = "movable"

[fn.sqlite3_open_v2]
name   = "Database.Open"
errors = "Code"
params.filename = { cstr = true }
params.ppDb     = { out = true, owned = true, on_failure = "owned" }   # sqlite returns a handle even on error
params.flags    = { type = "OpenFlags" }
params.zVfs     = { value = "null" }

[fn.sqlite3_prepare_v2]
name      = "Database.Prepare"
errors    = "Code"
preserves = true                  # preparing touches no other statement's values
params.zSql   = { view = "nByte", utf8 = true }
params.ppStmt = { out = true, owned = true, nullable = true, parent = "self" }   # empty SQL gives no statement
params.pzTail = { value = "null" }

[fn.sqlite3_exec]
name      = "Database.Exec"
errors    = "Code"
preserves = true
params.sql      = { cstr = true }
params.callback = { callback = { context = "arg", retain = "call", thread = "caller", reentrant = true, returns = { map = { Continue = "0", Stop = "1" } } } }
params.errmsg   = { value = "null" }

[fn.sqlite3_errmsg]
name    = "Database.ErrorMessage"
returns = { cstr = true, utf8 = true, borrows = "self" }   # a lender of a parent: always change self (RM-3)

[fn.sqlite3_step]
errors  = "Code"
returns = { map = { SQLITE_ROW = "true", SQLITE_DONE = "false" } }

[fn.sqlite3_column_text]          # only UTF-8 accessors are bound, so no later column_text invalidates earlier text
preserves = true
returns   = { cstr = true, utf8 = true, borrows = "self", len = "sqlite3_column_bytes(self, iCol)", nullable = true }

[fn.sqlite3_column_int64]         # no `preserves`: sqlite allows a type conversion to invalidate earlier text
name = "Statement.ColumnInt"

[macro.SQLITE_OPEN_READONLY]
group = "OpenFlags"
```

**The closed fact list** (D-230). Each key maps to one generation rule of §7.7. "Required" means a missing value is a
ZK0704 naming the key whenever the entity is requested for safe generation.

| Key | On | Meaning | Required |
| --- | --- | --- | --- |
| `name` | any | The safe name (`Type.Method` makes a method) | no |
| `handle = { free, free_result, finish }` | `[type.T]` | An owned handle: `Drop` calls `free`. `finish = "Close"` with a fallible `free` makes the type `@must_finish` with `Close(take self) fails E`; it asserts that `free` releases the resource on every outcome. `free_result = "ignore"` makes it plainly droppable | for a handle |
| `[handle.N] int, invalid, free, finish, threads` | own table | A handle with no C type: a newtype over an integer (`c_int` file descriptors). It reaches a function only through a per-parameter `type = "N"`; no parameter name is read | — |
| `threads = "affine" \| "movable" \| "concurrent"` | handle | The C library's threading truth (§7.7.2, D-232): `affine` = calls only on the creating OS thread; `movable` = **movable across threads**: any thread, one at a time; `concurrent` = **callable from many** threads at once | yes, on every handle |
| `self = "<param>"` | `[fn.f]` | The receiver when it is not the first handle-typed parameter | no |
| `preserves = true` | `[fn.f]` | The call invalidates no result borrowed from its receiver or from any of the receiver's descendants, and frees or resets no descendant. Makes a method `look self` (RM-3) | for `look self` on a lending type |
| `parent = "self" \| "<param>" \| "none"` | owned handle result or out | The handle depends on that argument, which must outlive it (§7.7.2, D-231). Without `exclusive`, it also asserts that one child's calls invalidate nothing borrowed from a sibling. `none` asserts independence | yes, on an owned handle produced by a function with a handle parameter |
| `exclusive = true` | with `parent` | Siblings are not independent: one child at a time. The creating method takes `change self` and the child holds an exclusive loan | no |
| `view = "<len>"`, `utf8` | pointer param | The pointer and the named length form `T[]`, `change T[]` for a non-`const` pointee, `str` with `utf8 = true` over `char` | — |
| `len = "<expr>"` | borrowed result | The length of a borrowed pointer result (provenance plus bounds) | for a non-NUL-terminated view result |
| `cstr = true`, `wstr = true`, `utf8` | pointer param or result | NUL-terminated narrow or UTF-16 text. Parameters are `ffi.CStr`/`ffi.WStr`. Results need `utf8`: `true` gives `str` and traps on invalid UTF-8 in every build (D-236); `false` gives `u8[]` | `utf8`, on a `char` result |
| `nullable = bool` | any pointer | Overrides annotations: `?T` or `T` | no |
| `out = true` | pointer param | Written by the callee on success; returned (a tuple for several, in parameter order). The slot is zeroed before the call | — |
| `owned = true` | result, out or param | On a result or out: a handle the caller now owns (its type has `handle`). On a parameter: the callee takes ownership; the parameter is `take` | — |
| `owned = "<free fn>"` | pointer result | C-allocated memory freed by that C function, never by a Zaken allocator: `ffi.CText` or `ffi.CBytes` (§4.6) | — |
| `on_failure = "owned" \| "none" \| "caller"` | owned out or param | Ownership when the call fails: out values the callee still produced are freed after the error is read (`owned`); a consumed parameter stays with the caller and the wrapper frees it (`caller`) | yes, with `owned` on an out or param of a fallible function |
| `borrows = "<param>" \| "self"` | pointer result | The result is a view of that argument (`from(param)`, or E1). A function returning several views returns a generated `view struct` (D-91) | — |
| `lifetime = "static"` | pointer result | Valid forever (`from()`) | — |
| `retain = "<release fn>"` | view or handle param | The callee keeps the pointer until the release function runs. The wrapper returns a registration that holds the argument's loan; its `Drop` calls the release function (§7.7.2) | — |
| `value = "<expr>"` | param | Fixed and hidden (`SQLITE_TRANSIENT`, `null`) | — |
| `type = "<Name>"` | param or result | A flags group, newtype or `[handle.N]` used at this position | — |
| `errors`, `fail_when` | `[fn.f]` | The error convention (§7.7.4) and its sentinel | for a fallible function |
| `returns.map` | result | Maps C result codes to values | — |
| `callback = { context, retain, thread, concurrent, reentrant, quiescence, gone, returns }` | function-pointer param | §7.10: `retain = "call" \| "once" \| "<unregister fn>"` (retention and cardinality); `thread = "caller" \| "any"`; `concurrent` (overlapping invocations); `reentrant` (the callback may call its receiver); `quiescence = "waits" \| "none"` (teardown); `gone` (the result of a late invocation under `none`) | `retain`, `thread`; `concurrent` with `thread = "any"`; `quiescence` with a retained `any` callback; `gone` with `none` and a non-`void` result |
| `blocking = true`, `pool = true` | `[fn.f]` | Documents a blocking call; `pool` routes it through `task.Blocking` | no (§4.3 row 13) |
| `variadic = [[...]]` | `[fn.f]` | Fixed-arity shims for these argument lists (§7.4) | for a variadic function |
| `override = "<reason>"` | any fact | Allows a fact that contradicts a header annotation; audited | — |

Removed from the earlier draft: `invalidated_by`, because RM-2 makes every method without `preserves` an invalidator
(the complement is now the default); the `threads` values `shareable` and `local`, and `affinity`, replaced by the
three-valued `threads`. A condition that blocks generation is reported as ZK0704 with a `facts.missing` field naming
the key; ZK0704 has one class and several renderings, as 06 does for ZK0180.

### 4.3 Buk treaty facts and their Zaken counterparts (R12-1)

Every fact of `F:\Buk\language\ffi-treaties.md` (cited by line) has a Zaken fact or an argued omission.

| # | Buk treaty fact (line) | Zaken | Note |
| --- | --- | --- | --- |
| 1 | nullability (8, 22, 39) | `nullable`; clang and SAL annotations (§7.6) | Unannotated pointers are nullable |
| 2 | ownership on every outcome; fallible-Take disposition (9, 22, 58-61) | `owned`, `on_failure` | Required on fallible functions |
| 3 | consumption (9, 23) | `owned = true` on a parameter: `take` | |
| 4 | retention, retention owner (9, 25, 93-99) | `retain = "<release fn>"` → registration holding the loan | Retention ended by any other call: raw-only (NEW-ffi-3) |
| 5 | borrowed-return backing (10, 24, 102-104) | `borrows`, `lifetime = "static"`, `len` | |
| 6 | invalidators (10, 24, 103) | RM-2: every method without `preserves` invalidates; `parent` covers other handles | `invalidated_by` deleted |
| 7 | out initialization (10, 23, 59) | `out = true`: zeroed slot, read on success only | |
| 8 | buffer and length relations (10, 24) | `view`, `len`, `__counted_by`, SAL | |
| 9 | result-pointer-provenance (44-53) | `borrows = "<param>"` with `len`; a mutable result from a `change` parameter is E2 | Buk kept mutable transport raw; E2 gives it an exclusive borrow |
| 10 | error conventions; typed failure (11, 58-60) | `errors` (closed list), `fail_when`, `returns.map` | |
| 11 | errno and GetLastError; immediate capture as one boundary operation (11, 25, 60-63) | `captures errno`/`LastError` (contract C4: same basic block) | |
| 12 | foreign allocator/free pairing; cleanup pairing (11, 25) | `handle.free`; `owned = "<free fn>"` | C memory never reaches a Zaken allocator |
| 13 | blocking: nonblocking, blocking, unknown (11, 25, 166-168) | `blocking`, `pool`; unknown is the default | Not a soundness fact: the C3 monitor hands off a blocked slot (FAIL-FFI-12) |
| 14 | native-thread affinity (11, 25, 141) | `threads = "affine"` | Pinned task required |
| 15 | Send/Share/ThreadLocal from ownership, cleanup affinity, invocation thread, concurrency (181-185) | `threads`: `movable` (Send), `concurrent` (Sync); cleanup affinity folds into `movable` (used **and freed** on any thread) | §7.7.2 |
| 16 | abandonment cleanup (12, 66-67) | `handle.free` run by `Drop` | |
| 17 | semantic (fallible consuming) finalization (12, 67-68) | `handle.finish` → `@must_finish` and `Close(take self) fails E` | |
| 18 | close may fail with ownership unresolved → custom lifecycle (69-70) | `finish` asserts release on every outcome; otherwise `errors = "custom"` | |
| 19 | domain owners; generic `FfiHandle` internal (70-72) | One generated type per handle; `ffi.Handle[T]` is an internal field type | |
| 20 | callback retention (11, 117-132) | `callback.retain` | |
| 21 | callback cardinality: once or many (25, 121, 142) | `retain = "once"` (exactly once if the call succeeds, never if it fails) versus every other value (any number) | |
| 22 | callback concurrency: serialized or concurrent (25, 121, 142-144) | `callback.concurrent` | `true` needs a non-mutating lambda with non-`local` captures |
| 23 | callback reentrancy (25, 121, 142) | `callback.reentrant` (the callback may call its receiver); default: it may not, enforced by `change self` | Library-wide non-reentrancy: raw-only (§1) |
| 24 | callback thread policy: registering context, any foreign thread, named affinity (141) | `callback.thread = "caller" \| "any"` | Named affinity is `caller` on a pinned task |
| 25 | unregister and quiescence (26, 132) | `retain = "<unregister fn>"` plus `quiescence = "waits" \| "none"` | Fallible unregister: §7.10.4 |
| 26 | Panic containment (26, 148) | Omitted: panics abort (D-Q7, INV-FFI-10) | No containment domain exists |
| 27 | trap terminates the domain, never resumes C (149-150) | Same: a trap aborts the process | |
| 28 | callback cancellation only if the protocol defines it (147) | Callbacks are `fails Never`; a callback parks only inside a task and handles `Cancelled` itself | |
| 29 | exceptional control never crosses C (146) | INV-FFI-10; failure crosses only through mapped values | |
| 30 | one-shot completion → `Operation[T]` (153-162) | `retain = "once"`; an awaitable completion type is post-1.0 | Stackful tasks block in `task.Blocking` instead (D-Q4) |
| 31 | retained loans live until terminal drain (161-162, 184-185) | A registration holds its loans until its `Drop` returns, after quiescence | |
| 32 | text types distinct; C-string conversion rejects embedded NUL; names storage (107-115) | `str`, `ffi.CStr`, `ffi.CString`, `ffi.WStr`, `ffi.CText`; `ToCString(in alloc)` and `ToCStrIn(change buf)` fail `ffi.CStrError` on an interior NUL (D-243) | Paths: Std's path type produces `CStr`/`WStr`; there is no path fact |
| 33 | evidence: value, kind, anchor (14-16) | Every fact keeps its `bind.toml` line or header location | |
| 34 | author and package authority; signed assertions (16, 27) | Omitted: no authority grants; `[unsafe] allow` and `zaken audit --since` replace them | 09 §9.6 |
| 35 | applicability; stable identity (16) | Per-target raw modules; a fact giving different safe signatures per target is ZK0704 (INV-FFI-8); audit IDs are (`bind.toml` hash, table, key) | |
| 36 | naming conventions produce suggestions only (17-18) | INV-FFI-6 | |
| 37 | symbol and target identity (21) | `[fn.<symbol>]`, per-target raw modules, `@link_name` | |
| 38 | order: exact interop, ABI, export and raw before treaties; retained callbacks after (27-29) | Raw layer at M3; safe generator and callbacks at M4; export at M5 (§9, D-242) | |
| 39 | missing truth leaves raw and blocks safe (29-30, 39-42) | INV-FFI-7 | |
| 40 | debug checks: outputs, leaks, double free, free after detach, callback after unregister, wrong thread, backing invalidation, affine misuse (170-173) | The ledger (§7.7.5): double, unknown and late free; leaks at test exit; tombstoned callback contexts; thread checks for `affine` and `caller`; backing invalidation is static | |
| 41 | `explain ffi` (175-179) | `zaken audit` and `zaken query` on a wrapper | |
| 42 | raw pointer representation proves no crossing (184) | Raw pointers are `local` (07 §7.6) | |
| 43 | any-thread callbacks need compatible captured context (143, 183) | `thread = "any"` needs a non-`local` function type (R24, ZK0132) | |

### 4.4 The C-to-Zaken type mapping (raw layer)

| C | Zaken raw | Notes |
| --- | --- | --- |
| `char` (value or field) | `c_char` | A distinct builtin; signedness by target |
| `char` as array element or pointee | `u8` | |
| `signed char`, `unsigned char` | `c_schar`, `c_uchar` | |
| `short` … `unsigned long long` | `c_short c_ushort c_int c_uint c_long c_ulong c_longlong c_ulonglong` | **Distinct builtin scalars** with per-target layout (decision below) |
| `int8_t` … `uint64_t`, `size_t`, `ptrdiff_t`, `intptr_t`, `uintptr_t` | `i8` … `u64`, `usize`, `isize`, `isize`, `usize` | By typedef chains ending in `<stdint.h>`/`<stddef.h>` |
| `_Bool` | `bool` | |
| `float`, `double` | `f32`, `f64` | |
| `wchar_t`, `char16_t`, `char32_t` | `c_wchar`, `u16`, `u32` | |
| `T *` (record or opaque pointee) | `?*change T` (`?*T` if `const`) | Unannotated pointers are nullable |
| `T *` (scalar or `void` pointee) | `?change T[*]` / `?T[*]` | Many-item, because C arrays decay |
| `const char *` | `?u8[*:0]` | Sentinel form for C strings; a non-`const` `char *` is `?change u8[*]` (it may be a buffer) |
| `void *` / `const void *` | `?*change ffi.Void` / `?*ffi.Void` | `ffi.Void` is `@repr(opaque)` |
| `_Nonnull`, `nonnull(i)`, `returns_nonnull`, `_In_`, `assume_nonnull` | drop the `?` | |
| `__counted_by(n)` pointer | `T[*]` plus a `view` suggestion | The safe layer makes it a view without a `bind.toml` entry |
| `T a[N]` (field) | `T[N]` | |
| `T a[]` (flexible member) | omitted; `Tail(self): T[*]`; with `counted_by`, `Tail(self): T[]` in the safe layer | |
| array parameter `T a[N]` | `T[*]` | As clang adjusts it |
| `struct S` (complete) | `@repr(C) export struct S` with `@c_layout(...)` | |
| `struct S` (incomplete) | `@repr(opaque) export struct S {}` | Only behind pointers (ZK0703) |
| `union U` | `@repr(union) export struct U` | Reading a field is U4 |
| bitfields | storage `bitsK: u8[n]` plus `GetF(self)`/`SetF(change self, v)` | `SetF` traps when the value does not fit |
| anonymous member | field `anonK` of type `S_anonK` | C11 flattening is not reproduced |
| `enum E` | `@repr(transparent) export struct E { export value: <underlying> }` plus constants | Open: unknown values are legal. `closed = true` or `enum_extensibility(closed)` gives a Zaken enum in the safe layer with `FromRaw(v): ?E`. The underlying type is clang's; no value is truncated |
| flag enum | the newtype plus `With`, `Without`, `Has`, `Bits` | |
| `R (*)(A…)` | `extern "C" (A…) => R`; nullable: `?extern "C" (A…) => R` | |
| variadic `R f(A, ...)` | not callable; shims on request (§7.4) | Format-string variadics: raw shims only (D-240) |
| `typedef T N` | `export type N = T` | |
| `volatile T` | `ffi.Volatile[T]` | `Read`/`Write` only, over I11 |
| `restrict` | dropped | |
| `extern T g` | `extern "C" var g: T` | Access is U5 |
| `long double`, SIMD vectors, `_Atomic T`, `_Complex`, `_BitInt(N)`, `__int128`, `_Float16`, blocks | **unimportable roots** (§4.4.2) | No Zaken type has their layout or ABI class on every target |
| `_Thread_local` variable | not imported (a root) | Task migration makes C TLS unreliable (10 §7.10) |

**Decision (C scalars, D-91).** `c_int` and the others are distinct builtin scalars like `usize`, laid out per target by
`zaken_sema::layout`. With an alias, `std/ffi` would have a different interface on each target (D-46, INV-RES-5), and
passing an `i64` where `c_long` is expected would compile on Linux and fail on Windows. `c_long(x)` is the checked
conversion everywhere. The cost is about a dozen predeclared names and no keyword.

#### 4.4.1 Pointer spellings

The spellings are those of D-79 as respelled by D-103 and D-241: `*T`, `*change T`, `T[*]`, `change T[*]`, `T[*:0]`,
`change T[*:0]`, and `?` before any of them (the null niche). `change T[*:0]` (a writable NUL-terminated pointer, as in
`char *strtok(char *, …)`) composes under D-103's rule that a postfix suffix binds tighter than `change`; it needs no
grammar change. Raw pointers are Copy and `local`.

Conversions are safe because nothing is accessed (D-80's list is closed; amendment A6): `p.Many()`, `p.One()`,
`p.Const()`, `p.Cast[U]()`, `p.Sentinel()` (asserts nothing; reading through it is U1), `p.Addr()`,
`ptr.FromAddr[T](a)`, which returns `?*T` because an integer may be zero (D-204), and `ptr.Of(change x)`, `ptr.Of(x)`
(a pointer to a place). Access is U1 (`p.Read()`,
`p.Write(v)`, field places `p.f`); arithmetic is U2 (`p.Offset(n)`, `p.At(i)`).

#### 4.4.2 Unimportable types and their cascade (R12-5, D-235)

A **root** is a C type that no Zaken type reproduces in both layout and ABI class on every target: the last-but-one
row of the table, and `_Thread_local` variables. The importer never approximates a root. It computes, in source order:
1. A **by-value dependent** of a root is unimportable: a field, array element, typedef, by-value parameter or result,
   and every record or function that contains one, transitively. Such a declaration is not generated at all.
2. A **pointer** to a root or to an unimportable record keeps its layout, which never depends on the pointee: it maps
   to a pointer to a generated opaque stand-in `@repr(opaque) export struct zk_root_<n> {}`, so no access can use a
   wrong type.
3. Every skipped declaration gets **one** report entry naming its root and the path to it
   (`struct timing skipped: field t has type long double (root) at vendor/x.h:12`).
4. A use of a skipped declaration (a `bind.toml` entry, or a name in the raw module) is **one** ZK0705 per use site,
   naming the root through the `Skipped` table, never a cascade of unresolved names.

So a root never yields a wrong layout: either the declaration is absent with its reason, or it sits behind a pointer.

**Macros (the rule).** An object-like macro with a constant value becomes a `const` (§7.4). A function-like macro is
translated only when every parameter type is known, from `[macro.NAME] params = [...]` or because the expansion fixes
it; clang type-checks it with typed placeholders. Otherwise it is a report entry carrying its tokens, the types tried
and a proposed `bind.toml` snippet. It is never translated generically, never guessed from a name, and never emitted
as an untyped function.

### 4.5 Generated output layout

```text
.zaken/gen/cimport/<key>/
    raw/<module>.zk         # one file per header; raw/<h>.<os>.zk where declarations differ by target
    raw/shim.c              # static inline and variadic shims, if any
    safe/<module>.zk        # one file per handle type plus one for free functions and errors
    report.json             # zaken.cimport.report.v1: skipped declarations with roots, missing facts, suggestions
    origin.json             # tool identity, target set, include closures, bind.toml hash
```

Every generated file starts with `// generated by zaken cimport (zaken.cdt.v1, LLVM <release>); do not edit` and its
input key. Every declaration is preceded by an origin comment (`// sqlite3.h:4891 sqlite3_prepare_v2; bind.toml:31`),
so a diagnostic points at both sites (08 §8.8).

### 4.6 The `std/ffi` surface used by generated code

| Item | Role |
| --- | --- |
| `CStr`, `WStr` | Borrowed NUL-terminated text; a literal in a `CStr`/`WStr` position is encoded at compile time (A3) |
| `CString` | Zaken-allocated C string: `s.ToCString(in alloc): CString fails CStrError` (interior NUL); `s.ToCStrIn(change buf: u8[]): CStr from(buf) fails CStrError` writes into a caller buffer, such as a stack array (D-96, D-243) |
| `CText`, `CBytes` | C-allocated text or bytes with their C deallocator; `AsStr`/`AsBytes` borrow them; `Drop` calls the deallocator |
| `Handle[T]` | A move-only owner of `*change T` with `Get(self)`; the field type of every generated handle, so look-method results borrow the handle (R9, D-47) |
| `Movable` and `Transfer[T: Owned + Movable]` | §7.7.2: carries a `movable` root handle to another task; a child is a view kind and never transfers |
| `CallbackBox[F]`, `Lease[F]` | Callback storage: a stable box (`call`, `once`, `waits`) or a lease slot (`none`), §7.10 |
| `BytesIn(p, n, owner)` (`unsafe`), `Utf8OrTrap(bytes)` | Views over C memory tied to an owner; the UTF-8 check that traps on a false `utf8` fact |
| `Exported` | Exported handles (§7.11) |
| `Ledger` | The debug handle ledger (§7.7.5) |
| `Void`, `Volatile[T]`, `VaList`, `com` | As named in §4.4 and §7.9 |

These are Std types; they add no lang item. [12-std](12-std.md) §4.4 mirrors this table.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-FFI-1 | **Raw is exact.** Every raw declaration is the §4.4 mapping of its CDT entry. No fact, rename or conversion is applied in the raw layer. | Goldens over `ffi/import/` per target; round trip raw → `c-header` → bridge gives the same CDT types |
| INV-FFI-2 | **Layout cannot drift.** Every imported complete record carries `@c_layout(target:, size:, align:, offsets:)` per target with clang's values; `zaken_sema::layout` compares them whenever it lays the type out, and a difference fails the build (ZK0706). | ZK0706 corpus with a corrupted literal; the ABI conformance suite (INV-CG-14) |
| INV-FFI-3 | **ABI cannot drift.** For every imported function that is called or whose address is taken, the driver runs `abi::check_record` against clang's record; a difference fails the build (ZK0706). | Seeded classifier mutations; conformance suite |
| INV-FFI-4 | **Determinism.** CDT, generated text, shims and report are byte-identical for equal keys; source order, relative paths, no timestamps. | Double-run and randomized-thread tests over `ffi/import/` and `std/os/*` |
| INV-FFI-5 | **Complete keys.** Raw key: (tool identity, target, headers, defines, include roots, include closure including probed-but-absent paths, SDK identity). Safe key: (raw CDT hashes, `bind.toml` hash, `cimport` version). Native compile key: (tool identity, target, mode, flags, source hash, closure). | Key-completeness mutation test (INV-X-2) |
| INV-FFI-6 | **Facts are never guessed.** Every safe wrapper's `unsafe` block cites at least one fact and its evidence. A name pattern produces only a report suggestion; a C body is never read. | Generator unit tests; lint over generated reasons |
| INV-FFI-7 | **A missing fact blocks safe generation, never raw.** A requested entity whose required facts (§4.2) are incomplete is ZK0704 naming the key. Unrequested functions stay raw. | `ffi/bind/` negative cases, one per required key |
| INV-FFI-8 | **The safe interface is target-independent.** Raw modules are platform modules (A7); the safe module obeys INV-RES-5. | INV-RES-5 check on every generated safe module |
| INV-FFI-9 | **One unsafe table.** U1–U7 are defined once (`check::unsafe_ops`); S4, `audit`, `query unsafe` and `query effects` read its output. | Architecture test; audit counts equal S4 counts on the corpus |
| INV-FFI-10 | **No unwinding crosses C.** Every `extern "C"` Zaken function is `nounwind`; a panic aborts (D-Q7). | IR attribute test; a panic-in-callback corpus case exits with the panic code |
| INV-FFI-11 | **The bracket stays balanced** (extends C3): the FFI counter is odd during a foreign call and even while Zaken code runs, including inside a callback (its prologue and epilogue each increment it). | Disassembly test; `runtime/ffi-monitor` callback cases |
| INV-FFI-12 | **No migration with foreign frames.** A task whose stack holds C frames resumes after a park on the same OS thread (C10). | `ffi/callback/park-in-callback` with a thread-id check, under `--sched-seed` |
| INV-FFI-13 | **Callback storage outlives every invocation.** A `call` context lives in the caller's frame for the call; a `once` box is freed by its one invocation or by the wrapper on failure; a `waits` box is freed after the unregister call returns; a `none` callback is reached through a lease slot whose memory is never freed and whose box is freed by the last lease holder (§7.10). | Fixture F2 with hold hooks under ASan; the ledger's tombstones; TEST-LF callback cells |
| INV-FFI-14 | **Exported headers agree.** For each `export extern "C"` item, `c-header` output re-imported by the bridge gives the layout and ABI records Zaken computes; every exported constant keeps its exact type and value. | `ffi/export/` round trip on every target, including a 64-bit constant |
| INV-FFI-15 | **Native inputs are locked.** C sources, header closures, prebuilt libraries and their copied closure, `.pc` files, SDK identity and tool identity are hashed in `zaken.lock`; `--locked` fails on a difference (ZK0750 block). | Lock mutation tests |
| INV-FFI-16 | **One LLVM release.** clang, the bridge, lld, `llvm-ml`, compiler-rt and the backend come from one release, whose identity is in every native action key. | Toolchain build check; `zaken version --native` |
| INV-FFI-17 | **Debug and release FFI agree.** A debug check either passes or aborts and never changes a value. Every trap that answers a false fact (UTF-8 in `utf8 = true` text, a length that does not fit its C type) is in every build. Shims have one definition in every mode (INV-FFI-25). | Differential debug/release runs on `unsafe/` and `ffi/` with seeded invalid UTF-8 |
| INV-FFI-18 | **The oracle never skips a foreign call.** Each `extern` call in oracle mode runs a built-in shim, a user `@oracle_shim`, or reports `Unsupported(symbol)`. | Oracle harness count |
| INV-FFI-19 | **Audit is complete.** `zaken audit` lists every U1–U7 site with its reason, every `unsafe func` with its requirements, every `extern`, `@shareable`, `@may_dangle`, `@trusted` allocator conformance, `bind.toml` fact and native input. | Count equality against compiler facts on the corpus |
| INV-FFI-20 | **Generated reasons are valid.** Every generated `unsafe` reason passes ZK0030 and names its fact. | ZK0030 over all generated modules |
| INV-FFI-21 | **Budgets are untouched.** FFI adds 0 intrinsics, 0 lang items, 0 keywords and 0 view rules; diagnostics stay within ZK0700–ZK0707 and ZK0802. | Repository check (INV-X-9) |
| INV-FFI-22 | **Receiver modes come from facts only.** Each generated method's receiver mode is the RM table's function of its facts (§7.7.3); no name and no body is read. | Golden signatures for every RM cell in TEST-LF; generator unit tests |
| INV-FFI-23 | **A child never outlives its parent.** Every owned handle produced by a function with a handle parameter carries `parent`; a child type is a view kind that depends on its parent, so R18 and R23 order its uses and drop before the parent's. | MW-3 corpus (ZK0121); fixture F3 records free order and aborts on a parent freed first |
| INV-FFI-24 | **Unimportable types never yield a wrong layout.** No generated declaration depends by value on a root; each skipped declaration names its root once. | `ffi/import/roots/` goldens: each root in a field, array, typedef, parameter and pointer position |
| INV-FFI-25 | **Shims are never duplicated.** Each shim symbol has one definition, in the shim object, in every mode. Release copies linked into partitions are `available_externally`; a shim whose bitcode references an internal-linkage global is never copied. | IR check over release partitions; a fixture header whose `static inline` function keeps a `static` counter returns the same sequence in debug and release |
| INV-FFI-26 | **Exported handles are owned once.** An exported handle's type is non-`local` and `Owned` (ZK0707 otherwise); it is reached only through `ffi.Exported`, and the debug ledger aborts on an unknown, freed or mistyped pointer. | `ffi/export/handles` seeded double free and type confusion |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-FFI-1 | Cold import of full `windows.h` for one target ≤ 3 s on one core; warm, unchanged, ≤ 30 ms. **E** | `ffi/bench/windows-h`; counter `cimport.clang_runs` |
| REQ-FFI-2 | `sqlite3.h` cold ≤ 250 ms; a `bind.toml` edit regenerates the safe module in ≤ 50 ms with 0 clang runs. **E** | `ffi/bench/sqlite` |
| REQ-FFI-3 | A raw module of 60K declarations costs ≤ 200 ms of S2+S3 once; editing an unused declaration re-checks 0 bodies (E6). **E** | E6 scenario over a generated module |
| REQ-FFI-4 | Native action overhead above clang's own time ≤ 15 ms per file on Windows, ≤ 5 ms on Linux and macOS; cached: 0 spawns. **E** | `--timings`; E0 with `[native]` |
| REQ-FFI-5 | An `extern` call ≤ 5 ns including the bracket (REQ-RT-5); a generated wrapper adds ≤ 1 ns in release. **E** | Microbenchmarks, M6 |
| REQ-FFI-6 | A `call`, `once` or `waits` trampoline ≤ 10 ns per invocation and 0 allocations; a `none` trampoline ≤ 40 ns uncontended (an acquire load, a CAS and a release decrement on the slot). **E** | Microbenchmark over `qsort` with 10⁶ elements; F2 lease benchmark |
| REQ-FFI-7 | Debug unsafe checks ≤ 3 ns each and ≤ 15% on Std's unsafe-heavy benchmarks in debug. **U** | Std benchmarks with and without `--no-unsafe-checks` |
| REQ-FFI-8 | 0 `Unsupported` results for Std's tests and the lattice under the oracle | Oracle report |
| REQ-FFI-9 | The clang component adds ≤ 120 MB installed per host; a Zaken-only build never loads it. **U** | Release packaging |
| REQ-FFI-10 | The protocol fixtures F1–F3 (§10) pass natively, under ASan and with the ledger on all hosts | `ffi/fixtures/`; the D-98 gate |
| REQ-FFI-11 | A `staticlib` and a `dylib` with their `c-header` are consumed by a C program built with the bundled clang, and with system `cc`/MSVC `cl` when present | `ffi/export/consume/` |
| REQ-FFI-12 | The debug ledger detects double free, unknown free, use after free (`--ffi-check`), callback after teardown and wrong-thread use | `ffi/ledger/` seeded cases |
| REQ-FFI-13 | `zaken audit` on a 100K-line program ≤ 1 s warm. **E** | Benchmark |
| REQ-FFI-14 | `std/os/windows` regeneration ≤ 60 s, deterministic; importers stay within T14 | Std build timings |
| REQ-FFI-15 | The lease table costs 16 bytes per live `none` registration and never shrinks below its peak. **D** | F2 memory counter |

## 7. Algorithms

### 7.1 The bundled clang and version pinning

The toolchain ships one LLVM release: the backend (09 §7.6), `lld`, `lld-link`, `ld64.lld`, clang as `zaken-clang`,
`llvm-ml`, compiler-rt and the bridge. One release per toolchain release, never clang alone (D-77). An upgrade is one
change that reruns the conformance suite, the `ffi/import/` goldens, the CDT compatibility test and the Std
regeneration diff; it changes `ToolIdentity`, which re-keys every native action. One release is why data layouts,
ABI lowering and bitcode agree between C and Zaken, and why LTO (§7.12) and shim inlining (§7.4) are possible.

`zaken cc [args]` is a drop-in clang for the host target (`CC="zaken cc"`), never for cross targets (D-85). Flags for
`[native]` sources: debug `-O0 -gline-tables-only`, release `-O2`, small `-Os`; always `-fstack-clash-protection`
(C5), `-fno-omit-frame-pointer` on ELF and Mach-O, `-ffile-prefix-map=<root>=.`, `-fno-ident`, and `-fPIC` for
`dylib`; `-fsanitize=<list>` under `--sanitize`; `-flto=thin` under `--lto-native`. Package `c_flags` are appended; every
path-taking flag must name a declared input root (ZK0750 block). `.s` files use the integrated assembler, `.asm`
files `llvm-ml`. Each file is one action keyed by INV-FFI-5; the include closure comes from the `-MD` depfile plus the
listing hash of each include root.

### 7.2 Header import pipeline

1. **Request.** `[[native.cimport]]` in `zaken.toml` (keys `bind`, `module`, `headers`; A9) or `b.CImport(header,
   defines:, bind:)` in `build.zk` (08 §8.7, M5). One `ImportRequest` per target in the package's `targets` (D-46).
2. **Dump (action).** The bridge parses with `-fsyntax-only`, the preprocessing record on, and MS extensions on
   Windows. It walks the requested declarations and every type they mention, and writes layouts
   (`getASTRecordLayout`), ABI records (`arrangeFreeFunctionType`), constant macro values (through a synthetic
   `static const __auto_type __zk_M = (M);`), typed expressions for function-like macros, `format` attributes and the
   include closure with its misses.
3. **Raw generation (pure).** `cimport::raw` maps with §4.4, computes the root cascade (§4.4.2), names (§7.5), and emits
   `@c_layout`, origin comments, shims and the ABI records for the driver.
4. **Per-target merge.** Identical declarations go to `raw/<h>.zk`, differing ones to `raw/<h>.<os>.zk`; layout literals
   are always per target. The raw module is a platform module (A7).
5. **Safe generation (pure).** `cimport::safe` reads the merged raw outputs and `bind.toml` and produces one
   target-independent module (INV-FFI-8).
6. **Cache.** Outputs are blobs addressed by key and materialized under `.zaken/gen`; an unchanged key does no work.
7. **Targets the host cannot import.** Self-contained headers (`sqlite3.h`, `zstd.h`) import for every target on any
   host. Others need `zaken cimport --vendor` (generated raw files under `bindings/<target>/`, checked in with their
   key) or a restricted `targets`. Missing output for a declared target is ZK0705 naming it.

### 7.3 Layout and ABI verification

- **Layout.** `@c_layout(target: "x86_64-linux-gnu", size: 144, align: 8, offsets: [0, 8, 16])` is allowed on any
  `@repr(C)` or `@repr(union)` type. When `zaken_sema::layout` lays such a type out for a target, it compares size,
  alignment and each offset, bitfield storage included, in O(fields). A mismatch is ZK0706 naming the field.
- **ABI.** At S9 key time the driver calls `abi::check_record` for each used imported extern. A mismatch means
  `abi::c` is wrong (FAIL-FFI-1); the build stops before emitting a call.
- **Manual `extern` declarations** have no clang record; the conformance suite covers them, and the report suggests
  importing the header.

### 7.4 Macros, `static inline` and variadic shims

1. **Object-like macros** with a constant value become `const`: an unsuffixed integer literal is an untyped constant;
   a cast or suffix gives a typed constant; a string literal gives `const N: static str` and, if needed, a `u8[*:0]`
   form; an alias stays an alias; anything else is a report entry with its tokens.
2. **Function-like macros** follow the rule of §4.4.2. A translated macro follows C semantics: unsigned arithmetic
   uses the wrapping `+%` forms, signed arithmetic traps (C makes overflow undefined, so trapping is the strict
   reading), promotions and narrowing become explicit `.Truncate[…]()`, comparisons yield `c_int`. Statement
   expressions, token pasting that produces declarations, and partial syntax are report entries.
3. **`static inline` functions** get a shim in `raw/shim.c` (`T zk_<keyhash>_f(A a) { return f(a); }`) and a raw
   `extern "C" func f(...)` with `@link_name("zk_<keyhash>_f")`. The `Shim` action compiles it **once per (key,
   target, mode) into one shim object, in every mode**, so each shim has exactly one definition and its `static`
   state exists once (INV-FFI-25). In release builds, its bitcode is also linked into each calling partition's LLVM
   module with every function marked `available_externally`: LLVM may inline the body but never emits a second
   definition, and an address taken anywhere resolves to the one symbol. A shim whose bitcode references an
   internal-linkage global (a `static` local or file-scope variable, mutable or not) is never linked into partitions;
   it is called. Debug and release therefore run the same C state machine.
4. **Variadic functions** are declared in `[fn.open] variadic = [["mode_t"]]`; each listed argument list becomes one
   shim (`int zk_<h>_open_1(const char *p, int f, mode_t m) { return open(p, f, m); }`). clang handles the variadic
   convention, so codegen needs none (09 §1). `errno` survives the shim, which makes no other call. A function that
   clang records with a `format(printf|scanf|strftime, …)` attribute gets raw shims only: its safe wrapper is ZK0704,
   because no fact can check a format string against its arguments (D-240). `va_list` functions take the opaque
   `ffi.VaList` and are raw-only.

### 7.5 Names and collisions

- **Raw names keep the C spelling** (`sqlite3_open_v2`, `SQLITE_OK`), exempt from the naming-convention check by
  their generated origin (A8).
- **Tags.** A tag that collides with an ordinary name (`struct stat` and `stat()`) becomes `struct_stat` (likewise
  `union_…`, `enum_…`); `typedef struct X X` merges.
- **Keywords.** A C name equal to a Zaken keyword or contextual word gets a `_` suffix; `@link_name` keeps the symbol.
- **Safe names.** `strip` prefixes are removed; PascalCase for types and functions, camelCase for parameters. A
  function whose first handle-typed parameter (by type: a `[type.T]` with `handle`, or a `type = "N"` fact) is its
  receiver becomes a method; `self = "<param>"` names another receiver. The type-name prefix is removed
  (`sqlite3_column_int64(stmt, …)` → `Statement.ColumnInt64`). A collision after mapping is ZK0704 naming both C
  names; `name =` resolves it.
- **Bitfields** are `GetFlags`/`SetFlags` over the storage bytes; all four 1.0 targets are little-endian, clang
  supplies the offsets (MSVC layout included), and signed fields are sign-extended.

### 7.6 Facts from headers

| Source | Fact |
| --- | --- |
| `_Nonnull`/`_Nullable`/`_Null_unspecified`, `#pragma clang assume_nonnull` | nullability |
| `nonnull(i…)`, `returns_nonnull` | non-null parameters and result |
| `__attribute__((malloc))`; `malloc(dealloc)` | fresh result; with a deallocator: `owned` with that free function |
| `cf_returns_retained` / `ns_returns_retained` | `owned` with `free = CFRelease` |
| `__counted_by(n)` / `__sized_by(n)` | `view` |
| `noreturn` | result `Never` |
| `enum_extensibility(closed)`, `flag_enum` | closed enum, flags |
| SAL `_In_`, `_In_opt_`, `_Out_`, `_Out_opt_`, `_Inout_`, `_In_reads_(n)`, `_Out_writes_(n)`, `_Out_writes_to_(n, m)`, `_Outptr_`, `_Outptr_result_maybenull_`, `_Ret_maybenull_`, `_Ret_notnull_`, `_Success_(expr)` | nullability, direction, views with lengths, out parameters (written count `m` is the returned count), success sentinel |

SAL usually expands to nothing, so the bridge reads it from the preprocessing record: the expansions inside a
parameter's declarator, with their argument tokens. Annotations never state ownership, threading, `preserves`,
`parent` or callback facts; those come only from `bind.toml`.

**The allocation fact for the zero-heap audit (D-216).** `cimport::raw` records `FnAttrs.malloc` on each imported
function's generated `extern` declaration, so the raw module's `.zki` `api` entry carries it per function. `zaken audit
memory` ([16-memory-control](16-memory-control.md) §7.7) reads that flag, plus a fixed name list for platform allocators
whose headers do not carry the attribute (`malloc`, `calloc`, `realloc`, `HeapAlloc`, `operator new`). A `bind.toml`
`free = "<fn>"` fact also marks its producing function as allocating. No new `bind.toml` key is needed.

### 7.7 Safe-layer generation rules

#### 7.7.1 Parameters and results

- `view` pairs become one `T[]`/`str`/`change T[]` parameter; the length is the view's `Len()` through the checked
  conversion to the C type, which traps in every build when it does not fit.
- `cstr`/`wstr` parameters are `ffi.CStr`/`ffi.WStr`; a string literal there is encoded at compile time (A3); a runtime
  value converts with `ToCString(in alloc)` or, without allocation, `ToCStrIn(change buf)` (D-243).
- `value` parameters disappear; `out` parameters become results; `owned` parameters are `take`.
- Integer parameters other than lengths keep their C type unless `type = "int"` is given.
- **One `unsafe` block per C call**, whose reason cites the facts it relies on.
- A nullable result is `?T`; a `borrows` result is a view with `from(param)` or E1; several views come back as a
  generated `view struct` (D-91). A `cstr` result is `str` (`utf8 = true`, checked by `ffi.Utf8OrTrap`) or `u8[]`.

#### 7.7.2 Handles: representation, parents, threads, registrations

- **A root handle** is `export struct Name { raw: ffi.Handle[raw.T] }` with a `Drop` that calls `free`.
  `ffi.Handle[T]` is move-only, so `Name` is move-only and every view a look method returns borrows the handle (R9).
- **A child handle** (a type created with `parent`, D-231) is `export view struct Name { parent: view P; raw:
  ffi.Handle[raw.T] }`: a view kind that depends on its parent through a shared loan (one pointer per child, D). It owns
  a non-Copy field, so its own look-method results borrow it rather than inheriting (D-47, OI-12), and they carry the
  parent's loan too (R15). Its `Drop` calls `free` and **uses the parent's loan** (R23), so the parent outlives it.
  With `exclusive = true` the field is `change P`, the creating method takes `change self`, and only one child exists
  at a time. The cost, from R4: a child cannot live in an owned struct. A server that keeps prepared statements across
  requests keeps them in a `view struct` beside a borrowed database, or uses raw bindings until counted parents
  (NEW-ffi-4).
- **Every function with a handle parameter that produces an owned handle** must state `parent`; without it, safe
  generation is blocked (ZK0704). `parent = "none"` asserts that the result does not need the argument alive, and is
  audited like any fact. All functions that create one handle type must agree on its parent type.
- **Threads** (D-232). Zaken has one crossing property, `local` (07 §7.6), and a non-`local` value may be shared by
  look across tasks. So the three C contracts map as follows:
  - `affine` → `local`; the constructor panics unless the task is pinned (`PinToThread`), and debug builds check the
    OS thread on every call.
  - `movable` → `local`, conforming to the marker interface `ffi.Movable`. A `local` value already moves between OS
    threads with its task, one at a time, which is exactly the `movable` contract. To hand one to another task,
    `ffi.Transfer.New(take h)` wraps it in a non-`local` `Transfer[T: Owned + Movable]` whose only operation is
    `Into(take self): T`;
    it exposes no access to share, so look-sharing it is harmless. Moving the handle out conflicts with any live
    child's loan (R18). A conformance to `ffi.Movable` is an assertion like U7, legal only in generated modules (citing
    the `threads` fact) and in Std; elsewhere it is ZK0702.
  - `concurrent` → non-`local` through a generated `@shareable("bind.toml:<line> threads = concurrent")` (U7, audited).
  - A child's `threads` may not exceed its parent's (ZK0704). Receiver modes are not decided by `threads`.
- **Registrations** (D-234). A function with a `retain` parameter (data or callback) returns a generated `view
  struct` registration, named `<Receiver><Method>` (`Loop.Watch` returns `LoopWatch`), that depends on the receiver
  and on each retained borrowed argument and owns the callback storage. Its `Drop` calls the release function and then
  frees the storage under the rules of §7.10. A registration with loans is a view kind, so it cannot enter a `Shared`
  cycle (R4) and, with no safe `Forget`, its `Drop` runs before its loans end (INV-ANL-2).
- `Raw(self): *change raw.T` and the `unsafe func Detach(take self): *change raw.T` are always generated. They make
  no C call, so RM does not apply; using the pointer is U1 or U3, and the reason states what keeps it valid.

#### 7.7.3 Receiver modes (RM, R12-2, D-230)

| Rule | Statement |
| --- | --- |
| RM-1 | A handle type **has dependents** when it is the `parent` of a type or a registration depends on it. It **lends** when one of its functions returns a `borrows = "self"` result, or when it has dependents. |
| RM-2 | A method of a lending type takes `change self`. A method of a non-lending type takes `look self`. |
| RM-3 | `preserves = true` makes a method of a lending type `look self`. A method that returns a `borrows = "self"` view of a type with dependents cannot take `preserves` (ZK0704): a call on a dependent could invalidate that view, and only an exclusive loan excludes every dependent. |
| RM-4 | A method takes `change self` whatever RM-2 and RM-3 say when it takes a `call` callback without `reentrant = true` (the lambda then cannot capture the receiver: R18), or when it creates an `exclusive` child. |
| RM-5 | A method takes `take self` when its receiver is `owned` (consumed) or it is the `finish` function. |
| RM-6 | The modes above are the only inputs: no name, no C body, no annotation decides a receiver mode (INV-FFI-22). |

Why this is sound given true facts: a view borrowed from a handle `h` is a loan on `h` (shared if its method is look,
exclusive otherwise). A C call that can invalidate it is a call on `h` without `preserves` (a `change` access: R18
conflict), a call on a dependent of `h` (if the view's method is look, `h` has no dependents by RM-3; otherwise the
view's exclusive loan conflicts with every live dependent's shared loan on `h`), or the free of `h` (a drop: R18,
R23). A call on a descendant that `h`'s own methods could invalidate is excluded the same way: `h`'s methods without
`preserves` are `change`, which conflicts with every live child's loan. Handles not related by `parent` are
independent: that is what `parent = "none"`, and the absence of a handle parameter, assert.

#### 7.7.4 Error conventions (closed list)

| Convention | Fails when | Error value |
| --- | --- | --- |
| `status` | result ∉ `ok` | the generated enum, `unknown = "Other"` carrying the raw code; `Display` from `message` |
| `errno` | result == `-1` (or `fail_when`) | `io.IoError.FromErrno(errno)` (D-31) |
| `negative_errno` | result < 0 | `io.IoError.FromErrno(-result)` |
| `hresult` | result < 0 | `windows.HResultError` |
| `last_error` | result == `fail_when` | `windows.Win32Error` from `GetLastError` |
| `null` | result is null | a unit error named in `bind.toml` |
| `custom` | — | a hand-written function in a companion `bind/<module>.zk`, spliced into the safe module |

`captures errno`/`LastError` come from the convention (C4). On failure, `on_failure = "owned"` out values are freed after
the error has been read, and `on_failure = "caller"` parameters are freed by the wrapper.

#### 7.7.5 Run-time answers to a false fact

| Check | Builds | Catches |
| --- | --- | --- |
| `ffi.Utf8OrTrap` on `utf8 = true` text | **all** (D-236) | text that is not UTF-8; the fact was false. Untrusted text is bound `utf8 = false` and checked by `str.FromBytes`, which fails `Utf8Error` |
| Checked length conversion to the C type | **all** | a view longer than the C length type holds |
| The ledger (`ffi.Ledger`): pointer → type, creation site, state | debug, test | double free, free of an unknown pointer, a call on a freed handle (`--ffi-check`), leaks at test exit, an exported pointer of the wrong type |
| Callback tombstones in the ledger | debug, test | an invocation after teardown (a false `quiescence`, `once` or `waits` fact) |
| OS thread checks | debug, test | an `affine` handle off its thread; a `thread = "caller"` callback entered from another task |
| Non-null checks on non-null results | debug, test | a false `nullable = false` |

Debug checks only abort and never change a value (INV-FFI-17).

#### 7.7.6 The guarantee, stated exactly

**Holds**, for safe Zaken code calling a generated safe module, when every `bind.toml` fact and header annotation it
uses is true of the C library, and the C library has no undefined behaviour for calls within its documented contract:
no use-after-free, double free, out-of-bounds access through a generated view, invalid UTF-8 in a `str`, or data race
through a generated handle or callback. The argument is §7.7.3 plus the ordinary rules: every fact becomes a
signature, kind or `local` property, and design/06's rules (R1–R27, unchanged) do the checking.

**Rests on the facts**: every key of §4.2 is an assertion, among them `preserves`, `parent` (including `none`, and
sibling independence without `exclusive`), `threads`, `owned`, `on_failure`, `retain`, `borrows`, `len` and the callback keys. A false fact is FAIL-FFI-5 or
FAIL-FFI-14; §7.7.5 lists what catches it.

**Not claimed**: no proof, and no evidence before DEL-FFI-M4-3's fixtures pass (D-98). The generator is Tier 3 code.
C-side undefined behaviour, C-side retention not stated in `bind.toml`, and library-wide non-reentrancy are outside it.

### 7.8 Worked examples

Corpus cases for user programs run against the module generated from the binding they name (`ffi/examples/`).

**(a) libc file descriptors (Linux and macOS).** A descriptor has no C type, so it is a `[handle.File]` reached only
through per-parameter `type = "File"` facts. No parameter name is read (INV-FFI-6).

```toml
[import]
headers = ["<fcntl.h>", "<unistd.h>"]
module  = "posixfile"

[handle.File]
int     = "c_int"
invalid = "-1"
free    = "close"
finish  = "Close"               # close releases the descriptor on every outcome on Linux and macOS
threads = "movable"

[fn.open]
name     = "File.Open"
variadic = [["mode_t"]]
errors   = "errno"
params.path = { cstr = true }
returns  = { type = "File", owned = true }

[fn.read]
errors = "errno"
params.fd  = { type = "File" }  # the receiver, by type
params.buf = { view = "n" }
```

```zaken
// corpus: parse
// safe (excerpt, generated from posixfile.toml)
@must_finish
export struct File {
    fd: c_int

    export func Open(path: ffi.CStr, flags: OpenFlags, mode: c_uint): File fails io.IoError {
        let fd = unsafe "bind.toml:16 fn.open: path is NUL-terminated (CStr); variadic shim open_1 (mode_t)" {
            raw.open_1(path.Ptr(), flags.Bits(), mode)
        }
        if fd == -1 { fail io.IoError.FromErrno(errno) }
        return File{fd: fd}
    }

    export func Read(self, change buf: u8[]): int fails io.IoError {
        let n = unsafe "bind.toml:22 view(buf, n): buf is exclusively borrowed for buf.Len() bytes, not retained" {
            raw.read(self.fd, buf.Ptr(), usize(buf.Len()))
        }
        if n == -1 { fail io.IoError.FromErrno(errno) }
        return int(n)
    }

    export func Close(take self) fails io.IoError {
        let rc = unsafe "bind.toml:8 free = close: the descriptor is released on every outcome" { raw.close(self.fd) }
        if rc == -1 { fail io.IoError.FromErrno(errno) }
    }
}
```

`File` neither lends nor parents, so `Read` is `look self` (RM-2).

```zaken
// corpus: accept
func ReadHeader() fails io.IoError {
    let f = try posixfile.File.Open("data.bin", .ReadOnly, 0)    // the literal is typed ffi.CStr (A3)
    var buf = u8[4096]{}                                          // a stack buffer: no allocation (D-96)
    let n = try f.Read(change buf[..])
    io.Print($"{n} bytes\n")
    try f.Close()
}
```

**(b) sqlite3: borrowed text, parent and child, MW-1 and MW-3.** The binding is §4.2's. The facts give these
signatures:

| Generated signature | Facts | Rule |
| --- | --- | --- |
| `Database.Open(filename: ffi.CStr, flags: OpenFlags): Database fails SqliteError` | `owned`, `on_failure = "owned"` | closes `*ppDb` on failure |
| `Database.Prepare(self, sql: str): ?Statement fails SqliteError` | `preserves`; `parent = "self"` | RM-3; the statement borrows the database (shared) |
| `Database.Exec(self, sql: ffi.CStr, f: change (Row) => ExecStep) fails SqliteError` | `preserves`, `reentrant` | RM-3; RM-4 does not apply |
| `Database.ErrorMessage(change self): str` | `borrows = "self"`; `Database` is a parent | RM-3 forbids `preserves`; RM-2 |
| `Statement.Step(change self): bool fails SqliteError` | no `preserves` | RM-2 (`Statement` lends) |
| `Statement.ColumnText(self, col: c_int): ?str` | `preserves`, `borrows = "self"`, `utf8` | RM-3; the text borrows the statement (shared) |
| `Statement.ColumnInt(change self, col: c_int): i64` | no `preserves` | RM-2 |

```zaken
// corpus: parse
// safe (excerpt, generated from bind/sqlite3.toml)
export view struct Statement {
    parent: view Database                       // parent = "self" on Prepare (D-231)
    raw: ffi.Handle[raw.sqlite3_stmt]           // move-only: look results borrow the statement (D-47)

    // sqlite3.h:4683 sqlite3_step; bind.toml:59. change self: Statement lends and step has no `preserves` (RM-2)
    export func Step(change self): bool fails SqliteError {
        let rc = unsafe "bind.toml:28 handle(sqlite3_stmt): self.raw is live and owned by this statement" {
            raw.sqlite3_step(self.raw.Get())
        }
        if rc == raw.SQLITE_ROW { return true }
        if rc == raw.SQLITE_DONE { return false }
        fail SqliteError.FromCode(rc)
    }

    // sqlite3.h:5012 sqlite3_column_text; bind.toml:63. look self: `preserves` (RM-3)
    export func ColumnText(self, col: c_int): ?str {
        let p = unsafe "bind.toml:28 handle(sqlite3_stmt): self.raw is live" {
            raw.sqlite3_column_text(self.raw.Get(), col)
        }
        if p == none { return none }
        let bytes = unsafe "bind.toml:65 borrows = self, len: the bytes live in the statement until a non-preserving call" {
            ffi.BytesIn(p!, int(raw.sqlite3_column_bytes(self.raw.Get(), col)), self)
        }
        return ffi.Utf8OrTrap(bytes)               // utf8 = true: invalid UTF-8 traps in every build (D-236)
    }

    // sqlite3.h:4987 sqlite3_column_int64; bind.toml:67. change self: no `preserves` (RM-2)
    export func ColumnInt(change self, col: c_int): i64 {
        return unsafe "bind.toml:28 handle(sqlite3_stmt): self.raw is live" { raw.sqlite3_column_int64(self.raw.Get(), col) }
    }
}

extend Statement: Drop {
    func Drop(take self) {
        let _ = unsafe "bind.toml:28 free = sqlite3_finalize; the parent is live, because this drop uses its loan (R23)" {
            raw.sqlite3_finalize(self.raw.Get())
        }
    }
}
```

**MW-1** (a borrowed result invalidated by another call):

```zaken
// corpus: reject ZK0120
func Mw1(db: sqlite.Database) fails sqlite.SqliteError {
    var s = (try db.Prepare("select name, age from users"))!
    if try s.Step() {
        let name = s.ColumnText(0)!        // a shared loan on s
        let n = s.ColumnInt(1)             // change self: conflicts with name's live loan (R18)
        io.Print($"{name} {n}\n")
    }
}
```

The verdict follows sqlite's own contract: a typed accessor may convert a value and invalidate earlier text, so
`column_int64` has no `preserves`. The accepted form reads the integer first, or copies the text into a `String`
before the typed call:

```zaken
// corpus: accept
func Mw1Fixed(db: sqlite.Database) fails sqlite.SqliteError {
    var s = (try db.Prepare("select name, age, city from users"))!
    for try s.Step() {
        let n = s.ColumnInt(1)                                    // read the integer first
        let name = s.ColumnText(0)!                               // both are preserving look calls,
        let city = s.ColumnText(2) ?? ""                          // so their views coexist
        io.Print($"{name} {city} {n}\n")
    }                                                             // keeping name across Step is ZK0120
}
```

**MW-3** (a statement outliving its database):

```zaken
// corpus: reject ZK0121
func Mw3(path: ffi.CStr): bool fails sqlite.SqliteError {
    var s: ?sqlite.Statement = none
    {
        let db = try sqlite.Database.Open(path, .ReadOnly)
        s = try db.Prepare("select 1")      // s borrows db (parent = "self")
    }                                       // db is dropped while s still borrows it
    var t = s!
    return try t.Step()
}
```

Moving the database while a statement lives (`ffi.Transfer.New(take db)`, or `Close` on a `finish` handle) is the same
conflict. Calling `db.ErrorMessage()` while any statement lives is ZK0120: its exclusive loan conflicts with the
statements' shared loans, which is right, because `sqlite3_step` rewrites the message. Code that needs the text after
a failure reads it from the error value (`SqliteError`'s `Display`) or after the statements are dropped.

**(c) Win32 with SAL** (`std/os/windows` gets the same facts from metadata, §7.9):

```c
BOOL ReadFile(_In_ HANDLE h, _Out_writes_bytes_to_(n, *read) LPVOID buf, _In_ DWORD n,
              _Out_opt_ LPDWORD read, _Inout_opt_ LPOVERLAPPED ov);
```

```toml
[type.HANDLE]
name    = "Handle"
handle  = { free = "CloseHandle", free_result = "ignore" }
threads = "concurrent"          # kernel handles may be used from many threads at once
[fn.ReadFile]
errors    = "last_error"
fail_when = "0"
params.ov = { value = "null" }  # the synchronous form
```

SAL gives the view `change buf: u8[]` with length `n` and the returned count `read`; `Handle` does not lend, so the
wrapper is `Handle.ReadFile(self, change buf: u8[]): int fails windows.Win32Error`.

### 7.9 Win32 metadata (`std/os/windows`, D-84)

`tools/winmd-gen` reads `Windows.Win32.winmd` (version and hash pinned) and writes a CDT, so one back end serves both.
Attribute mapping: `[NativeTypedef]` → typedef or handle; `[RAIIFree]` → `handle.free`; `[InvalidHandleValue]` →
`fail_when`; `[NativeArrayInfo]`/`[MemorySize]` → `view`; `[In]`, `[Out]`, `[Optional]`, `[Const]` → direction,
nullability, constness; `[RetVal]`/`[ComOutPtr]` → `out`; `SetLastError=true` → `last_error`; an `HRESULT` return →
`hresult`; `[DoesNotReturn]` → `Never`. Metadata states no threading, `preserves` or `parent`: those come from a
checked-in `bind.toml` per namespace, and a handle without them stays raw. Layout literals are cross-checked against
clang on the SDK headers in the Std tests. Each namespace is a directory module; raw keeps `A` and `W` functions, safe
wraps `W` only. COM in 1.0 is `@repr(C)` interface structs with vtable structs of `extern "C"` function fields, plus
`com.Ptr[I]` (`Release` on drop, `AddRef` on clone), `com.Query[J]` and GUID constants; safe projections are post-1.0.
`winmd-gen` writes a `.def` per DLL, turned into import libraries shipped with Std, so a pure Zaken program links
without the Windows SDK. Generated source is checked in; `zaken dev regen-windows` regenerates it. Linux and macOS
bindings come from pinned sysroots (glibc 2.28 and kernel 4.18 UAPI; macOS SDK with target 11.0) through checked-in
`bind.toml` files.

### 7.10 Callbacks, teardown and the runtime

#### 7.10.1 Function pointers and trampolines

C function pointers are `extern "C" (A…) => R` (A2); values are Zaken `extern "C" func` definitions or C pointers, and
calling one is U3. For a `(fn, void* ctx)` pair the generator emits one trampoline per callback typedef; it knows the
exact C signature, so no variadic generics are needed (D-Q12). Context-free C callbacks (`atexit`) accept only Zaken
`extern "C" func` definitions, which capture nothing.

#### 7.10.2 Callback facts and the lambda type

| `retain` | Storage | Lambda parameter | Freed |
| --- | --- | --- | --- |
| `call` | the lambda value in the caller's frame (0 allocations) | `(A) => R`, or `change (A) => R` unless `concurrent` | when the call returns |
| `once` (C calls it exactly once if the call succeeds, never if it fails) | `CallbackBox`, `in alloc` | `take (A) => R` | by the trampoline after its one invocation, or by the wrapper when the call fails |
| `"<unregister fn>"` | `CallbackBox` (`waits`, `caller`) or `Lease` (`none`), `in alloc` | `take (A) => R` | by the registration (§7.10.4) |

- `thread = "caller"`: invocations happen only inside a foreign call made by the registering task (during the call,
  or nested in a later call such as an event loop's `Run`), so they run on that task's thread, with its captures.
- `thread = "any"`: invocations may happen on any OS thread. The lambda must have a non-`local` function type (R24,
  ZK0132); the storage's allocator must be `Shareable` (D-104 static or atomic counted) when a foreign thread may free
  it (`once`, `none`).
- `concurrent = true`: invocations may overlap, so the lambda must be non-mutating; `change` lambdas need `concurrent
  = false`.
- `reentrant = true`: the callback may call methods of its receiver. Otherwise RM-4 makes the registering method
  `change self` for `call` callbacks, and the lambda cannot capture the receiver. A retained lambda owns its captures
  and can reach a handle through an owned container, which no rule prevents, so a retained callback requires
  `reentrant = true`; a library that forbids it gets no safe wrapper (ZK0704).
- `returns.map` maps the lambda's result to the C return value (`ExecStep.Continue` → `0`).

#### 7.10.3 What a reentrancy fact cannot do

Only the receiver is protected statically. A library that forbids every call into itself from a callback (on any
handle) is raw-only in 1.0, because a lambda can capture another handle of the same library and nothing short of a
per-thread guard in every wrapper could stop it.

#### 7.10.4 Teardown of retained callbacks (R12-3, D-233)

`quiescence` states what the unregister function guarantees when it returns:
- **`waits`**: every invocation that started has returned, and none will start. The registration's `Drop` calls it and
  then frees the box.
- **`none`**: it promises nothing about invocations in flight, or about to enter. The context passed to C is then not
  a box pointer but a **lease reference** `(slot, generation)` into the process-wide `ffi.Lease` table, whose chunks are
  allocated once and **never freed**. A slot holds one atomic word (generation: 32 bits, retired: 1 bit, in-flight
  count: 31 bits) and the box pointer: 16 bytes (D).
  - **Entry:** the trampoline loads the slot; if the generation differs or the slot is retired, it returns at once
    (`gone`, or nothing for `void`); otherwise it increments the in-flight count by CAS and runs the lambda.
  - **Exit:** it decrements the count; the thread that brings a retired slot to zero frees the box (inside
    `task.Enter` when it is a foreign thread, so capture drops run in a task), bumps the generation and returns the
    slot to the free list.
  - **`Drop`:** calls the unregister function, sets retired, and frees the box only if the count is zero.
  - A context loaded before teardown and used after the slot is reused sees a new generation and touches nothing. The
    one stale case left is a 2³² wrap of one slot's generation between a C thread's load and its entry, which is
    accepted (D).
- For `thread = "caller"`, invocations run inside the registering task, so none can overlap `Drop` from another task,
  and `quiescence` is not required. `Drop` could overlap only by running inside the callback itself, which is
  impossible for a registration that borrows its receiver: a `take` lambda captures no views (R24) and `Shared` holds
  none (R4). A receiver-less registration is owned and could be reached through a `Shared[RefCell[?R]]` capture; its
  box keeps a plain running count, and a `Drop` inside the callback (an unregister call from inside, which `reentrant
  = true` already allows) leaves the free to the trampoline's exit. For `thread = "any"` it cannot happen: the
  registration holds raw pointers and is `local`, and the lambda's captures are non-`local`.
- **A fallible unregister** (it returns a status) makes the registration `@must_finish` with `Unregister(take self)
  fails E`. Its abandonment `Drop` calls it and, on failure, **leaks** the box and keeps the slot live: the callback may
  still run, so freeing would be wrong (Buk line 132: "honestly infallible unregister").
- A retained `thread = "any"` callback without `quiescence` is ZK0704; `none` with a non-`void` result needs `gone`.

**MW-2, walked through.** The fixture F2 (`zkcb`) has `zkcb_watch_add(loop, fn, ctx)`, a waiting
`zkcb_watch_remove_wait(w)` and a non-waiting `zkcb_watch_remove(w)`; its worker threads deliver events.

```toml
[type.zkcb_loop]
name    = "Loop"
handle  = { free = "zkcb_loop_free" }
threads = "concurrent"

[fn.zkcb_watch_add]
name      = "Loop.Watch"
preserves = true
params.fn = { callback = { context = "ctx", retain = "zkcb_watch_remove_wait", thread = "any", concurrent = true, reentrant = true, quiescence = "waits" } }

[fn.zkcb_fire]
preserves = true
```

```zaken
// corpus: accept
func Mw2(loop: zkcb.Loop, in alloc) {
    let reg = loop.Watch(take (e) => task.Enter(() => io.Print($"event {e}\n")), in alloc)
    loop.Fire(1)
}   // reg is dropped before the caller's loop: unregister, then free (or retire the lease)
```

A worker thread W is inside the trampoline, reading the lambda's environment, when the owner task drops `reg`:
1. **The earlier draft** (`Drop` = unregister, then free, with no quiescence fact): with the non-waiting
   `zkcb_watch_remove`, the box is freed while W reads it. Use after free. This is MW-2.
2. **`waits`** with `zkcb_watch_remove_wait`: `Drop` blocks in the unregister call until W returns; no worker enters
   later; then the box is freed. Sound if the fact is true. If the binding wrongly names `zkcb_watch_remove` with
   `waits`, F2's hold hook keeps W inside the trampoline across the unregister call, and ASan or the debug tombstone
   reports the late access (FAIL-FFI-15).
3. **`none`** with `zkcb_watch_remove`: W took a lease on entry (count 1). `Drop` unregisters, retires the slot, sees
   count 1 and returns. W finishes, brings the count to 0, frees the box and recycles the slot. A worker W2 that loaded
   the context before teardown and enters afterwards sees the retired slot or a new generation and returns without
   touching any box.

The registration also borrows `loop` (it is a view kind), so dropping the loop first is ZK0129:

```zaken
// corpus: reject ZK0129
func Mw2Escape(in alloc) fails zkcb.Error {
    var r: ?zkcb.LoopWatch = none
    {
        let loop = try zkcb.Loop.New(2)
        r = loop.Watch(take (e) => task.Enter(() => io.Print($"event {e}\n")), in alloc)
    }                                       // the loop dies while r's later drop still needs it (R23)
}
```

#### 7.10.5 Contract C10 ([10-runtime](10-runtime.md) §3.3, Tier 3, D-145)

C10 is defined in 10-runtime; this is the FFI-side explanation. A call from C into a Zaken `extern "C"` function has
two cases:
1. **On a runtime worker, inside a foreign call** (a nested callback): the prologue, which CG emits
   ([09-codegen](09-codegen.md) §7.16), increments the FFI counter (it becomes even) and the task's `callbackDepth`; the epilogue decrements the depth and increments the counter again
   (INV-FFI-11). A park while the depth is above zero hands the slot to a spare and resumes the task on this OS thread
   (a pinned park), so C frames, locks and TLS stay on their thread (INV-FFI-12, INV-RT-1). If the monitor already
   took the slot, the worker is in exactly this state.
2. **On a foreign thread** (the worker word is null): code may compute, allocate through an explicit allocator and
   call non-blocking Std. A park, `scope`, `task.Local` or `CurrentTask` aborts with "blocking operation outside a
   task: wrap the callback body in task.Enter". `task.Enter[T](f: () => T): T` starts the runtime once if needed (the
   `staticlib`/`dylib` case) and builds a slotless task (10 §7.9, C11): a `TaskHeader` and `TaskRecord` **in `Enter`'s
   own frame on the foreign thread's stack**, whose guard is the OS's. They give the trace ring (C9), the cancellation
   flag and the frame stack. Nothing is allocated from `mem.Heap`, which D-93 makes unreachable from here (D-96). It
   runs `f` (parks block the thread on its futex), then joins and detaches. `Enter` on a thread that already has a task calls `f` directly. Its cost is
   one registration and one deregistration per call (U); a thread that enters often amortizes it by entering once
   around its loop.

`errno` across callbacks: a callback's own extern calls capture `errno` in its own frame (C4); the outer capture
happens after the outer call returns, so they do not interfere.

### 7.11 Exporting to C and library outputs (R12-8)

- **`export extern "C" func Name(…): R { … }`** emits `Name` unmangled with the C convention; `@link_name` overrides.
  The signature must be C-representable (ZK0707): C scalars, fixed-width integers, `f32`/`f64`, `bool`, raw pointers,
  `extern "C"` function types, and `@repr(C)`/`@repr(union)`/`@repr(transparent)` types of such fields. Not allowed:
  views, `?T` other than pointers, `fails`, `in alloc`, generics, Zaken enums, lambdas and `any I`.
- **Exported handles.** A Zaken value handed to C as an opaque pointer is moved into a box by
  `ffi.Exported.New(take v, in alloc): *change T`. `T` must be `Owned` and non-`local`, because C may pass the pointer
  to any thread (ZK0707). An export that receives it reaches the value only through `unsafe "<header contract>" {
  ffi.Exported.With(p, (change v) => …) }`, so no view of it escapes the call; the paired free export calls
  `ffi.Exported.Free(p)`, which drops the value and frees the box. The allocator is explicit: an export library has
  no ambient heap (D-93), so it uses an allocator built in its init export or one the C caller passes in. C's
  obligations (free exactly once, no use after free, one thread at a time unless `T` is `Shareable`) are written into
  the generated header's comment; the debug ledger checks them (INV-FFI-26).
- **Foreign threads calling exports** have no task; they follow C10 case 2 and use `task.Enter` for anything that
  blocks. The FFI never asserts `@shareable` or `@may_dangle` for an exported type; its crossing property is its own.
- **Representation.** `@repr(packed)`/`@repr(packed(n))` put fields at `min(natural, n)`; a view of a field whose
  alignment exceeds the pack is ZK0703 (such fields are read and written by value). `@align(n)` (a power of two,
  ≤ 4096) raises alignment. `@repr(transparent)` needs exactly one non-zero-sized field.
- **`zaken c-header [--out include/pkg.h]`** emits `#pragma once`, `<stdint.h>`, `<stddef.h>`, `<stdbool.h>`, a C++
  guard, types in topological order (ties by name), opaque `typedef struct X X;` for exported handles, prototypes
  with docs and lifecycle comments, nullability macros, and per-target `static_assert(sizeof(T) == n)`. Mapping:
  `int` → `int64_t`, `usize` → `size_t`, `isize` → `ptrdiff_t`, `rune` → `uint32_t`, `u8[*:0]` → `const char *`,
  `change u8[*:0]` → `char *`, `*change T` → `T *`, `*T` → `const T *`. **Exported integer constants are typed
  macros with their exact type** (`#define PKG_LIMIT ((uint64_t)1099511627776ULL)`), never `enum { … }` members, which C
  limits to `int` (D-238). A transparent newtype over a C enum's underlying type keeps that type.
- **`kind = "staticlib"`** gives `lib<name>.a` with one relocatable object (`ld.lld -r`, `llvm-objcopy
  --localize-hidden`), so only exports stay global and two Zaken staticlibs link into one C program; on Windows two
  can collide on Std symbols (use `dylib`; FAIL-FFI-13).
- **`kind = "dylib"`** hides every symbol except the exports (an ELF version script and soname `lib<name>.so.<major>`;
  a Mach-O exported-symbols list and install name `@rpath/lib<name>.dylib`; Windows `/EXPORT`, a `.def` and an import
  library). Each Zaken image has its own Std and runtime, started lazily by the first `task.Enter`.
- **Panics at the boundary abort** (INV-FFI-10). Errors cross only as explicit status codes (ZK0707 forbids `fails`).

### 7.12 Linking (R12-8, D-239)

- **Requests:** `[native] link = [{ name, kind = "dynamic" | "static", path? }]`, `{ pkg = "<name>" }`,
  `frameworks = [...]`, and `[link] libs` in `bind.toml`.
- **`pkg-config`.** `{ pkg = "libcurl" }` is resolved by the driver's own `.pc` reader (variables, `Cflags`, `Libs`,
  `Requires`, `--static` when `kind = "static"`), searching the target's `pkg-config` directories plus declared
  `pc_paths`; no `pkg-config` binary runs. Accepted flags are `-I`, `-D`, `-L`, `-l`, `-framework` and `-pthread`;
  any other is ZK0750-block, naming the `.pc` file. The `.pc` files read and the resolved flags are hashed into
  `zaken.lock` (INV-FFI-15). Host targets only (D-85).
- **Search order:** package paths (`native/lib/<target>/`), then `link_paths` of the root manifest (absolute paths only
  there, hashed into the lock), then system paths (Linux multiarch plus `/etc/ld.so.conf`; the macOS SDK `usr/lib`
  `.tbd` files; the Windows `LIB` set from the detected MSVC and SDK). Not found is ZK0802, listing the paths.
- **Windows is MSVC ABI only.** Import libraries are linked by `lld-link`. MinGW is rejected for 1.0 (prebuilt SDKs
  ship MSVC import libraries; mixed CRTs break `FILE*` and `malloc` ownership; a second ABI doubles the classifier
  matrix). C sources need the MSVC build tools and Windows SDK (ZK0903 names a missing one); pure Zaken does not (§7.9).
- **The copied library closure and rpath.** `RUNPATH` is not transitive: it serves only the object that carries it.
  So `zaken build` computes the **closure** of non-system shared libraries (each linked library's `DT_NEEDED` or
  `LC_LOAD_DYLIB` entries, recursively) and copies all of them next to the output. Then:
  - Linux: the executable gets `RUNPATH $ORIGIN` and every library of the closure as a direct `DT_NEEDED` (with
    `--no-as-needed`), in dependency order, so the loader finds each by soname before any library looks for it.
  - macOS: copies whose install names or dependency names are absolute are rewritten to `@rpath/<name>` with the
    bundled `llvm-install-name-tool`, given `@loader_path` rpaths, and ad-hoc re-signed (`/usr/bin/codesign -s -`),
    which arm64 requires for modified Mach-O files; the executable gets `@executable_path` as its rpath.
  - Windows: DLLs in the executable's directory are found first, closure included.

  System libraries (Linux system paths, `/usr/lib` and `/System` on macOS, `System32` and API sets on Windows) are
  never copied. The closure is hashed into the lock. `zaken run` therefore works without `LD_LIBRARY_PATH`.
- **Link order** is deterministic: Zaken objects (09 §7.9), then each package's native objects in reverse-topological
  order (ties by package name), then libraries in the same order, then platform libraries. Two strong definitions are
  ZK0802.
- **LTO between C and Zaken** is an opt-in in 1.0 (D-91, 09 §7.6): `--lto-native` compiles `[native]` C to ThinLTO
  bitcode and adds it to the thin link (one release, INV-FFI-16). The `release` profile's ThinLTO (D-192) covers
  Zaken code; shims are inlined in every release build without it (§7.4).
- **Reproducibility.** `zaken.lock` records INV-FFI-15's hashes; `zaken lock --update-native` accepts an SDK change.

### 7.13 Unsafe operations and how they are checked (D-80, D-237)

| ID | Operation | Obligations (stated by the reason) | Debug check |
| --- | --- | --- | --- |
| U1 | Dereference a raw pointer: `p.Read()`, `p.Write(v)`, `p.f` | Non-null, aligned, inside a live allocation holding a valid `T`; no live exclusive view of the bytes; the old value needs no drop | null, alignment |
| U2 | Pointer arithmetic: `p.Offset(n)`, `p.At(i)` | Stays within the allocation or one past it; no overflow | `n·size` overflow; within the block when the debug heap knows it |
| U3 | Call an `unsafe func` or an `extern` function | The callee's `/// Requires:` or the C contract | per callee: `FromRawParts` (length, non-null, alignment, block), `FromCStr` (sentinel within the block) |
| U4 | Read a `@repr(union)` field | The bytes are a valid value of the field's type | `bool`/`rune` validity |
| U5 | Access an `extern "C" var` | No data race (Zaken cannot see C's synchronization) | **none**; TSan only |
| U6 | `mem.Bits[T, U](x)` | Same size; the bits are a valid `U` | size; validity for `bool`, `rune`, enums |
| U7 | Assert `@shareable("reason")`, `@may_dangle` (Std only), or a conformance to `mem.Allocator`, written `@trusted("reason") extend T: mem.Allocator` (D-212) | The type is safe to share across tasks; the `Drop` reads no views; the allocator keeps the contract of [16-memory-control](16-memory-control.md) §3.1 (blocks fresh, sized, aligned and non-overlapping) | **none**; the oracle's race detector and drop-order runs in tests; `Debug[A]` over the allocator in tests (16 §7.5) |

**The checking model, stated honestly.** Zaken's unsafe code is checked by four things together, and none of them
alone is "checkable unsafe":
1. **Audit:** every site, its reason, its operation ID and every fact it relies on, from one table (INV-FFI-9, -19).
2. **Targeted runtime checks** in debug and test builds: the column above, plus §7.7.5. U5 and U7 have none, because
   their obligations (no race with C, safe to share, a drop that reads no views) cannot be checked at one site.
3. **The oracle** (§7.14) for Zaken-side undefined behaviour in tests, U7 races included.
4. **Sanitizers** (§7.15) for C code, for U5 races and for everything that runs natively.

D-80 lists "accessing a `static var`"; Zaken has no mutable `static` (D-37), and U5 is the access of an
`extern "C" var` (D-237).

**Rules.** Everything else unsafe is an `unsafe func` in Std reached through U3 (`MemCopy`, `RawMove`, `HeapOp`,
`mem.Uninit[T].AssumeInit`, `str.FromRawParts`, `FromCStr`, the slice `FromRawParts`, `std/core/unchecked`). Creating
and casting pointers is safe. `unsafe "reason" { … }` is an expression; an empty or filler reason is ZK0030 (D-66; the
filler list and the 12-character minimum are Buk's). An `unsafe func` puts its obligations on every caller, its body is
not implicitly unsafe, and it must have a `/// Requires:` doc section (ZK0700; D-91 replaces D-80's "`requires`
block"):

```zaken
// corpus: accept
/// Reads element `i` without a bounds check.
/// Requires:
/// - `0 <= i < xs.Len()`
export unsafe func GetUnchecked(xs: i32[], i: int): i32 {
    return unsafe "the caller's Requires: i is within xs, so the element is live and initialized" {
        xs.Ptr().At(i).Read()
    }
}
```

The same function without its `Requires:` section is ZK0700, and its `Read` outside the block is ZK0701.

A U1–U7 operation outside an `unsafe` block is ZK0701; `const` code cannot contain one (08 §7.3). Views from raw
memory state their owner: generated code always uses the `In` forms (`FromRawPartsIn`, `FromCStrIn`, `ffi.BytesIn`),
which return `from(owner)`.

### 7.14 Oracle mode for unsafe code (D-81)

`zaken test --oracle` runs tests in `zaken_interp` with the Tree Borrows provenance of 08 §4.2. It checks Zaken code
for out-of-bounds arithmetic, use after free, double free, uninitialized reads, invalid values, aliasing violations of
views made from raw pointers, protector violations, data races on raw memory (FastTrack) and misaligned access.

**Foreign calls** (INV-FFI-18) run a built-in shim (the libc and Win32 subset: memory and string functions, the heap
functions on the emulated heap, `qsort`/`bsearch` calling interpreted trampolines, `errno`, file I/O on an in-memory
file system, the fixed clock, `pthread_mutex_*`, `pthread_once`, and their Windows counterparts), then a user model
(`@oracle_shim("sqlite3_step") func Step(…)`, test-only Zaken code that models the C function), and otherwise report
`Unsupported(symbol)`, which is information, not a pass. Shims access memory through the passed pointer's tag, with
the access the prototype's constness implies, so passing a look view's pointer to a C function that writes is an
`Aliasing` violation.

**Compared with Miri.** Miri works the same way: it emulates a set of libc and Windows functions with its own shims,
and those shims check provenance, so it catches the same write through a shared pointer for the functions it
emulates. It also has an experimental mode that calls real native libraries, without provenance checks inside them.
Zaken's differences are small: users write models in Zaken (`@oracle_shim`), and the shims are chosen for Std's
needs. The oracle cannot check C code itself, C-side retention (except through user models), ABI mismatches
(INV-FFI-2, -3 cover those), shims compiled from C, weak-memory effects (FAIL-INT-1) or timing-dependent behaviour;
sanitizers and the ledger cover them.

### 7.15 Sanitizers

`zaken build|test --sanitize=address,thread,undefined` implies the LLVM backend at O1, compiles `[native]` sources with
the same `-fsanitize`, and links compiler-rt from the same release. The runtime announces stack switches
(`__sanitizer_start_switch_fiber`/`__sanitizer_finish_switch_fiber`; `__tsan_create_fiber`/`__tsan_switch_to_fiber`/
`__tsan_destroy_fiber`); otherwise both report false positives on task stacks. ASan doubles the default task stack
reservation. Support: ASan on all four targets; TSan on Linux and macOS (`thread` on Windows is ZK0903); UBSan mainly
for C, since Zaken traps overflow and bounds.

### 7.16 `zaken audit`

`zaken audit [--json] [--since <rev>] [pkg]` reads compiler facts (INV-FFI-9, -19) and lists per package: U1–U7 sites
with reason, location and operation ID; `unsafe func` declarations with their `Requires:` lines; `extern`
declarations; `@shareable` assertions and `@may_dangle` sites (Std only, ZK0702 elsewhere); each `bind.toml` fact with
its evidence and the number of generated `unsafe` blocks that depend on it; `[native]` inputs with hashes; and whether
the root's `[unsafe] allow` admits the package. The review point for a binding is its `bind.toml` and report, not the
generated blocks. `--since` gives the lock-review diff; the schema is `zaken.audit.v1`. Every `@shareable` needs U7's
reason and is listed; the oracle's race detector runs over the type's tests, and Std uses need a Tier 3 review.

### 7.17 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| libclang only | No CodeGen ABI records, no `counted_by` on pointers, no parameter-scoped expansions for SAL |
| A hand-written C parser | MSVC extensions, macros and layouts would be second implementations that drift from clang |
| `const assert` layout tests | Thousands of evaluations; bindgen's tests run only when someone runs `cargo test` |
| Guessing ownership, threads or invalidation from names | Wrong guesses are wrong code (Buk's treaty rule) |
| `look self` by default with an `invalidated_by` list | MW-1: an unlisted invalidating call was accepted. The default must be the conservative mode (RM-2) |
| A box refcount for `none` teardown | A C thread that loaded the context before teardown would increment freed memory; the lease table's memory is never freed |
| Lazy runtime attach in trampolines | Hidden cost and behaviour; D-83 makes `task.Enter` explicit |
| A variadic convention in codegen | Four classifiers for a feature shims cover |
| Per-partition shim copies with their own definitions | Duplicated `static` state; debug and release would differ (INV-FFI-25) |
| Lossy UTF-8 replacement in release | Different results in debug and release (INV-FFI-17) |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-FFI-1 | wrong code (prevented) | ABI mismatch between `abi::c` and clang | INV-FFI-3; conformance suite | Fix the classifier (Tier 3); the build fails until then |
| FAIL-FFI-2 | wrong code (prevented) | Layout mismatch | INV-FFI-2 (ZK0706) | Fix `zaken_sema::layout` |
| FAIL-FFI-3 | wrong code | The bridge misreads clang, so layouts agree with a wrong record | Generated `offsetof` probes compiled by clang against the CDT; goldens | Bridge fix and regression |
| FAIL-FFI-4 | false rejection | A header the bridge cannot map | Report entries with roots (§4.4.2); ZK0705 only on use | Skip; never abort the import |
| FAIL-FFI-5 | wrong code | A false ownership, length or nullability fact: borrowed marked owned, wrong length parameter, nullable marked non-null | Ledger (double and unknown free); ASan with C from source; oracle with user models; non-null checks; TEST-LF | Fix the fact; `audit` shows who asserted it |
| FAIL-FFI-6 | false rejection | A macro the importer cannot express | Report entry with tokens and a proposed snippet | Hand-written `const` or function in the companion file |
| FAIL-FFI-7 | performance cliff | Huge headers re-imported every build | `cimport.clang_runs`; REQ-FFI-1 | Closure-hash cache; a changing closure is reported |
| FAIL-FFI-8 | wrong code | A callback parks and resumes on another thread with C frames | INV-FFI-12 test | C10 pinned-nested rule |
| FAIL-FFI-9 | internal error | A foreign thread calls blocking Zaken code without `task.Enter` | Runtime abort with a message | By design |
| FAIL-FFI-10 | wrong code | Stale cache after a shadowing header is added | INV-FFI-5 misses in the key | Fix the recorded lookups |
| FAIL-FFI-11 | false rejection | The host cannot import a declared target's headers | ZK0705 naming the target | `--vendor` or restrict `targets` |
| FAIL-FFI-12 | performance | A foreign call blocks a slot | Monitor (10 §7.9) | `blocking`/`pool`; `task.Blocking` |
| FAIL-FFI-13 | false rejection | Two Zaken staticlibs collide on Windows | ZK0802 | Use `dylib` |
| FAIL-FFI-14 | wrong code | A false `preserves`, `parent = "none"`, `threads` or `reentrant` fact: an invalidated view, a child outliving its parent, a race | F1–F3 protocol recording (the C side asserts call order, threads and frees); TSan; ledger | Fix the fact; the fixture lattice gains the cell |
| FAIL-FFI-15 | wrong code | A false `quiescence` or `once` fact: the box is freed while a thread is in the trampoline | F2 hold hooks under ASan; debug tombstones | Fix the fact (`none` is always available where `gone` can be stated) |
| FAIL-FFI-16 | wrong code | A generator bug: a signature that does not follow RM, or a child without its parent loan | INV-FFI-22, -23 goldens; TEST-LF | Generator fix (Tier 3) |
| FAIL-FFI-17 | false rejection | A copied closure misses a dependency, so a program fails to load | `zaken run` of the F1–F3 programs on every host from a clean directory | Fix the closure walk |

## 9. Deliverables (R12-9, D-242)

| ID | Milestone | Deliverable | Acceptance criteria |
| --- | --- | --- | --- |
| DEL-FFI-M2-1 | M2 | Parsing and typing of raw pointer types (D-103 spellings, `change T[*:0]`), `extern "C"` function types, `unsafe` blocks and `unsafe func`, `extern "C" var`, the C scalar builtins; `check::unsafe_ops` with U1–U7, ZK0030, ZK0700–ZK0702 | `unsafe/` corpus: each operation inside and outside a block; the interpreter refuses `extern` in `const` |
| DEL-FFI-M3-1 | M3 | **The raw layer.** The toolchain bundles clang, the bridge, lld and compiler-rt from the backend's LLVM release (moved from M0 by R14-1); the CDT; `cimport::raw` with the full §4.4 mapping, the root cascade, macros, shim text, names, per-target merge and cache; `@repr`, `@align`, `@c_layout` (ZK0703, ZK0706); ABI records checked against the C classifiers of CG's M3 | INV-FFI-1..5, -24; `ffi/import/` goldens on all hosts; generated raw modules type-check; `offsetof` probes agree; REQ-FFI-1..3. No native call yet |
| DEL-FFI-M4-1 | M4 | Native `extern` calls, `captures`, the C3 bracket and C10, `CStr`/`CString`, `zaken cc` and `[native]` actions, shims (INV-FFI-25), static and dynamic linking with the closure, rpath and `.pc` reader, lock hashes | REQ-FFI-4; a `[native]` program with a shared library and one transitive dependency runs through `zaken run` on all three hosts; INV-FFI-15 |
| DEL-FFI-M4-2 | M4 | Debug unsafe checks (§7.13) and the all-build traps (§7.7.5) | `unsafe/debug-checks` abort with the obligation; INV-FFI-17 differential run; REQ-FFI-7 reported |
| DEL-FFI-M4-3 | M4 | **The safe generator**: `bind.toml` v1 with the closed fact list, RM, parents, threads and `Transfer`, registrations, callbacks with `call`, `once`, `waits` and `none`, the lease table, the ledger, `report.json`. **Tier 3** | **The D-98 gate:** fixtures F1–F3 (§10) pass natively, under ASan and with the ledger on all hosts (REQ-FFI-10); MW-1, MW-2 and MW-3 give their verdicts; INV-FFI-6..8, -13, -22, -23. F2's foreign-thread cells need C10 (DEL-RT-M5-3): they gate at M4 only if the runtime delivers C10 there (request ffi-2), else at M5. If the gate fails, 1.0 ships the raw layer only and the generator moves post-1.0 |
| DEL-FFI-M5-1 | M5 | Export side: `export extern "C"`, `c-header`, `ffi.Exported`; `b.CImport` in `build.zk` | INV-FFI-14, -26; a C program calls the exports and frees an exported handle |
| DEL-FFI-M6-1 | M6 | `winmd-gen`, `std/os/windows`, generated import libraries; Linux and macOS SDK bindings | REQ-FFI-14; pure Zaken links without the Windows SDK |
| DEL-FFI-M6-2 | M6 | Sanitizers with fiber annotations | `--sanitize=address` runs the corpus clean on all hosts; `thread` on Linux and macOS |
| DEL-FFI-M6-3 | M6 | Oracle libc shim, `@oracle_shim`, tagged foreign accesses | INV-FFI-18; REQ-FFI-8; seeded `oracle/seeded/ffi-*` cases detected |
| DEL-FFI-M6-4 | M6 | `staticlib` and `dylib` outputs, visibility, soname and install names; ThinLTO across C and Zaken | REQ-FFI-11; a release `--lto-native` build inlines a C function into Zaken code |
| DEL-FFI-M6-5 | M6 | `zaken audit` v1 | INV-FFI-19; REQ-FFI-13 |
| DEL-FFI-M7-1 | M7 | Frozen schemas: `zaken.bind.v1`, `zaken.cdt.v1`, `zaken.audit.v1`, the report; the C ABI statement (DEL-CG-M7-1) | Schema check; generated documentation |

## 10. Tests

- **Protocol fixtures (the D-98 gate, DEL-FFI-M4-3).** Each is vendored C built by `zaken cc`, with a `bind.toml` and
  Zaken tests; each C side records the protocol it observes (call order, threads, frees, callback entries) and asserts
  it.
  - **F1 sqlite3** (amalgamation): borrowed text and `preserves`, `Database` → `Statement` parents, `status` errors,
    `on_failure = "owned"`, a `call` callback with `reentrant`; MW-1 and MW-3.
  - **F2 `zkcb`** (callback-heavy, all hosts): `call`, `once` and retained callbacks on its own worker threads,
    `concurrent` and serial delivery, a waiting and a non-waiting unregister, a fallible unregister, and hold hooks
    that keep a worker inside the trampoline while the owner unregisters; MW-2 in both modes. On Windows the same tests
    also run against the thread-pool wait API (`RegisterWaitForSingleObject`; `UnregisterWaitEx` with
    `INVALID_HANDLE_VALUE`, which waits, and with `NULL`, which does not).
  - **F3 `zkodbc`** (parent/child, shaped like ODBC): environment → connection → statement, one active statement per
    connection (`exclusive`), a parent method that frees its children (no `preserves`), and a free-order recorder that
    aborts when a parent is freed before a child.
- **Corpus families** (A10): `ffi/` (CG, RT); `ffi/import/<header>/<target>/` (goldens for about 40 headers: every
  §4.4 row, roots in every position, macros, bitfields, anonymous members, flags, variadics, `static inline` with
  `static` state, SAL, nullability, `counted_by`, collisions); `ffi/bind/` (each fact kind, and one ZK0704 negative
  case per required key and per RM-3/RM-4 condition); `ffi/callback/`, `ffi/export/`, `ffi/link/` (a transitive
  closure; a `.pc` file); `ffi/ledger/`; `ffi/examples/`; `unsafe/`; `oracle/seeded/ffi-*` (at least 12 seeds).
- **Generated-fixture lattice (TEST-LF).** Axes: pointer shape × nullability × direction × ownership × error
  convention × `preserves` × `parent` (none, shared, exclusive) × `threads` × callback (`retain` × `thread` ×
  `concurrent` × `reentrant` × `quiescence`). For each cell the generator writes a C fixture function that records
  what it observes, its header, `bind.toml` and a Zaken test, and golden-checks the generated signature (INV-FFI-22).
- **Round trips:** raw → `c-header` → bridge (INV-FFI-1, -14); `offsetof` probes against the CDT (FAIL-FFI-3).
- **ABI conformance** (09 §10) with the record check, plus a seeded classifier mutation (INV-FFI-3).
- **Benchmarks:** E0 with `[native]` and cimport; E7; E8; E6 for raw modules; REQ-FFI-1, -2, -5, -6, -15.
- **Oracle:** Std's `std/ffi` and `std/os` tests under `--oracle`.

## 11. Review checklist

1. Does the change name its `DEL`, `INV` and `REQ` IDs?
2. Does any raw mapping apply a fact or rename (INV-FFI-1)? Can a root reach a by-value position (INV-FFI-24)?
3. Does every generated `unsafe` block cite a fact with evidence (INV-FFI-6, -20)?
4. Can any new fact be inferred from a name or a body? Then it may only be a suggestion.
5. Does every receiver mode follow RM, and does every owned handle from a handle-taking function have `parent`
   (INV-FFI-22, -23)?
6. Are callback storage lifetimes those of INV-FFI-13 for every `retain` and `quiescence` value?
7. Are all new inputs of the bridge, `cc` or the `.pc` reader in the action key, including negative lookups
   (INV-FFI-5)?
8. Is output order source order or sorted, and free of paths and times (INV-FFI-4)?
9. Does a change near callbacks keep the counter balanced and the no-migration rule (INV-FFI-11, -12)? Is it signed
   off as a C10 change (Tier 3)?
10. Does a new unsafe operation fit U1–U7? Otherwise it is an amendment of D-80, or an `unsafe func` with `Requires:`.
11. Are intrinsic, lang item, keyword, view-rule and diagnostic budgets untouched (INV-FFI-21)?
12. Do debug and release behave identically (INV-FFI-17, -25)?

## 12. Open items

None open (D-89). Closed here: variadics (raw report entries plus declared shims; format-string variadics raw-only,
D-240); header import ownership (a bridge action plus the pure `cimport`, A11); pointer casts are safe (A6); the
ZK0700–ZK0707 block (A12: ZK0700 `unsafe func` without `Requires:`; ZK0701 an unsafe operation outside `unsafe`;
ZK0702 `@may_dangle` outside Std, or an `ffi.Movable` conformance outside Std and generated modules; ZK0703 an invalid `@repr` or packed-field view; ZK0704 a `bind.toml` fact error, a
missing fact, an RM-3/RM-4 condition or a collision; ZK0705 a header import failure or a use of a skipped
declaration; ZK0706 a layout or ABI mismatch; ZK0707 a non-C-representable extern or export, or an exported handle
type that is `local` or a view). Library-not-found and duplicate symbols use ZK0802. Deferred items have rows
NEW-ffi-3, NEW-ffi-4 and NEW-ffi-6 in the cycle's disposition matrix, each with its gate.
