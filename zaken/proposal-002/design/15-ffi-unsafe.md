# Zaken engineering design: C interop and unsafe code (FFI)

ID prefix: **FFI**. Status: design for review. Nothing here is implemented, and
no number in this document is a measurement. Budgets are labelled **D**
(derived), **E** (extrapolated) or **U** (unanchored), as in
[../12-performance.md](../12-performance.md). Decisions D-77 to D-85 in
[../17-open-questions.md](../17-open-questions.md) are binding here. The
proposal chapter is [../20-ffi-unsafe.md](../20-ffi-unsafe.md).

The headline is the **safe layer**. Zaken imports a C header twice. The raw
module is exact and verified against clang. The safe module is generated from
written ownership facts. It has views, owned handles, `?T` and error sets, and
it never guesses. Its rule "a missing fact blocks safe generation and leaves the
raw layer available" comes from Buk's FFI treaties (`F:\Buk\language\ffi-treaties.md`).
`bind.toml` is a flat, reviewable descendant of those treaties.

## 1. Purpose and scope

In scope:
1. **The bundled clang** (D-77):
   - `zaken cc` for `[native]` C and assembly sources;
   - the clang AST bridge used by header import;
   - the version pinning policy.
2. **Raw import** (D-78, D-79):
   - the complete mapping from C to Zaken types;
   - macros, `static inline` shims and variadic shims;
   - layout and ABI verification;
   - names, platform variance, caching and the generated output.
3. **Safe generation**: the `bind.toml` schema, facts read from annotations
   (nullability, `malloc`, `returns_nonnull`, `counted_by`, SAL), the
   generated wrappers, and three worked examples.
4. **Win32 metadata bindings** for `std/os/windows` (D-84), including COM as
   plain vtable structs.
5. **Exporting to C** (D-82):
   - `export extern "C"`;
   - `@repr(C)`, `@repr(packed)`, `@repr(union)`, `@repr(transparent)` and `@align`;
   - `zaken c-header`;
   - `staticlib` and `dylib` outputs, and symbol visibility;
   - aborting at the boundary.
6. **Callbacks and threads** (D-83): `ffi.Callback`, `task.Enter`, and how
   both interact with the stackful runtime (contracts C1–C9 of
   [10-runtime](10-runtime.md), plus a new C10).
7. **Linking**:
   - static and dynamic libraries, and library search;
   - Windows import libraries (MSVC ABI only), rpath and install names;
   - link order, LTO between C and Zaken, and locked native inputs.
8. **Unsafe code** (D-80, D-81):
   - the closed operation list U1–U7 and the obligations of each;
   - `unsafe func` with its `/// Requires:` block, and reasons (ZK0030);
   - debug precondition checks;
   - oracle mode for unsafe code, with the libc shim;
   - sanitizers, `zaken audit`, and auditing `@shareable` and `@may_dangle`.

**Non-goals for 1.0 (D-85, and 09 §1):**
- Inline assembly. Use `.s` or `.asm` files in `[native]` with `extern` declarations.
- Direct C++ import. Use C shims.
- Cross-compiling C. C uses the host target's SDK.
- Defining variadic functions in Zaken, and calling variadic C functions
  directly. Calls go through fixed-arity C shims (§7.4); codegen keeps no
  variadic convention.
- MinGW/GNU ABI on Windows (§7.11).
- Safe COM projections. COM is raw vtable structs plus `com.Ptr[I]` (§7.9).
- An ABI for Zaken-to-Zaken dynamic linking. The C ABI is the only stable one
  (DEL-CG-M7-1).
- Inferring ownership facts from names. Names produce suggestions, never
  facts (INV-FFI-6).

## 2. Owner

| Module | Contents | Review tier |
| --- | --- | --- |
| `zaken_driver::cc` | Locating and running the bundled clang, `llvm-ml` and the AST bridge as sandboxed build actions (08 §7.12); `zaken cc`; flag policy; depfile and include-closure capture; SDK detection (MSVC, macOS SDK, Linux sysroot) | 1 |
| `tools/zaken-clang-bridge` (C++, ≈ 3K lines, built with the toolchain against the bundled clang) | Walks clang's AST and preprocessing record. Writes the **C declaration table** (CDT, §4.1): declarations, clang layouts, clang ABI records from `CodeGenABITypes.h`, attributes, macro definitions and expansions | **3** (its records are the ground truth for layout) |
| `zaken_sema::cimport` | **Pure** functions: CDT plus target plus `bind.toml` → raw module text, safe module text, C shim sources and the import report. No process, no file system (INV-DRV-5) | **3** |
| `zaken_codegen::abi` (owned by [09-codegen](09-codegen.md) §7.3) | Extended here: `abi::c::check_record`, which compares the C classifier against the clang ABI record; variadic and callback classification is not added | **3** (as 09) |
| `zaken_sema::check::unsafe_ops` | The single table of unsafe operations U1–U7 used by S4's check, `audit` and `query unsafe` | **3** |
| `zaken_driver::audit` | `zaken audit` over compiler facts | 1 |
| `tools/winmd-gen` (Rust, run at Std build) | win32metadata `.winmd` → CDT | 1; its output in Std is 3 |
| `std/ffi` | C scalar helpers, `CStr`, `CString`, `WStr`, `Void`, `Volatile[T]`, `Callback`, the handle ledger, `com` | **3** (unsafe Std) |
| `std/os/windows`, `std/os/posix`, `std/os/linux`, `std/os/macos` (generated parts) | Generated raw and safe modules | **3** |

`zaken_sema` gains no dependency on `zaken_codegen`. The driver runs the ABI
check, because it is the crate that sees both (§7.3).

## 3. Interfaces

### 3.1 Rust contracts

```rust
// zaken_driver::cc — native actions (all are build-graph actions, keyed, sandboxed)
pub struct ToolIdentity { pub llvm_release: &'static str, pub bridge_version: u32, pub hash: Hash128 } // one per toolchain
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
pub fn detect_sdk(target: Target) -> Result<SdkIdentity, CcError>;                   // MSVC+WinSDK, xcrun SDK, Linux sysroot

// zaken_sema::cimport — pure
pub fn raw(cdt: &Cdt, target: Target, cfg: &ImportCfg) -> RawOutput;                // text + shims + report
pub fn safe(raws: &[(Target, &Cdt)], bind: &BindFile, cfg: &ImportCfg) -> Result<SafeOutput, Vec<BindError>>;
pub fn parse_bind(bytes: &[u8]) -> Result<BindFile, Vec<BindError>>;                // schema zaken.bind.v1
pub fn header(api: &ExportApi, target_set: &[Target]) -> String;                   // zaken c-header

pub struct RawOutput  { pub files: Vec<GenFile>, pub shims: Option<String>, pub report: ImportReport, pub abi_records: Vec<AbiRecord> }
pub struct SafeOutput { pub files: Vec<GenFile>, pub report: ImportReport }
pub struct GenFile    { pub rel_path: String, pub text: String }                     // deterministic bytes

// zaken_codegen::abi (extension of 09 §7.3)
pub fn check_record(sig: &CSig, rec: &AbiRecord, target: Target) -> Result<(), AbiMismatch>; // → ZK0706
```

### 3.2 Facts produced and read

| Fact | Role | Notes |
| --- | --- | --- |
| CDT per (headers, target) | **Produced** by the bridge action | Content-addressed blob; the only input of `cimport::raw` |
| Raw and safe module text, shim C source, report | **Produced** by `cimport` | Written to `.zaken/gen/cimport/<key>/`. Parsed as source (the INV-INT-9 exception) |
| `@c_layout` attributes | Produced by `cimport`, **checked** by `zaken_sema::layout` | A mismatch is ZK0706 (§7.3) |
| Unsafe-operation sites (U1–U7) per body | **Produced** by S4 `check::unsafe_ops` into the HIR tooling side table | Read by `audit`, `query unsafe`, `query effects` (D-88) |
| `TypeProps.local` and `@shareable` | Read (S3) | `@shareable` reasons listed by `audit` |
| `Layout` | Read (`zaken_sema::layout`, D-56) | Never recomputed here (INV-X-3) |
| Native input hashes | Produced by `cc`; recorded in `zaken.lock` | INV-FFI-15 |

The FFI subsystem adds **no intrinsic and no lang item** (INV-FFI-21). Raw
dereference, offset and casts are MIR operations (05 §4.8.4). `mem.Bits` is Std
code over I12 `RawMove`. Trampolines are Std and generated `extern "C"`
functions. `task.Enter` is Std code over I21. Layout checks read
`zaken_sema::layout` directly, so no new `MetaQuery` selector is needed.

## 4. Data structures

### 4.1 The C declaration table (CDT)

The CDT is a flat, versioned binary file (`zaken.cdt.v1`). It uses `u32` IDs and
interned strings, and it is sorted by (file, offset) of the declaration, so the
order is clang's source order and does not depend on hash maps.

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
    Void, Bool, Char { signed: bool }, Int { kind: CIntKind, signed: bool },   // short..long long, exact clang kind
    Fixed { bits: u8, signed: bool },          // when the typedef chain ends in <stdint.h>'s exact-width names
    Float(CFloat /* F32 | F64 | LongDouble */), Pointer { pointee: CTypeId, quals: Quals, null: Nullability, bounds: Option<Bounds> },
    Array { elem: CTypeId, len: Option<u64> }, Func { ret: CTypeId, params: Range<u32>, variadic: bool, abi: AbiRecordId, noreturn: bool },
    Record(DeclId), Enum(DeclId), Typedef(DeclId), Vector { elem: CTypeId, lanes: u32 },
}
pub struct Quals { pub konst: bool, pub volatile: bool, pub restrict: bool }
pub enum Nullability { Unspecified, NonNull, Nullable }
pub enum Bounds { CountedBy(ParamOrField), SizedBy(ParamOrField), NullTerminated }
pub enum CDecl {
    Record { name: Option<Sym>, union: bool, fields: Range<u32> /* CField */, size: u64, align: u32, complete: bool, packed: bool },
    Enum { name: Option<Sym>, underlying: CTypeId, cases: Range<u32>, flag: bool, closed: bool },
    Typedef { name: Sym, ty: CTypeId },
    Func { name: Sym, ty: CTypeId, params: Range<u32> /* names, attrs */, attrs: FnAttrs, inline_static: bool },
    Var { name: Sym, ty: CTypeId, thread_local: bool },
}
pub struct CField { pub name: Option<Sym>, pub ty: CTypeId, pub offset_bits: u64, pub bit_width: Option<u8> }
pub struct FnAttrs { pub malloc: Option<Option<Sym>>, pub returns_nonnull: bool, pub nonnull: BitSet, pub cf_retained: bool, pub deprecated: bool }
pub struct CMacro { pub name: Sym, pub params: Option<Range<u32>>, pub tokens: Range<u32>, pub value: Option<CConst>, pub typed_expr: Option<CExprId> }
pub struct AbiRecord { pub ret: ArgClass, pub args: Range<u32> /* ArgClass */, pub sret: bool }   // clang's ABIArgInfo, encoded
```

### 4.2 `bind.toml` (schema `zaken.bind.v1`)

The file is a flat list of tables, one per C entity. Every key is a fact or a
naming choice. Unknown keys are errors.

```toml
schema = "zaken.bind.v1"

[import]                          # what to import (also accepted in zaken.toml [[native.cimport]])
headers = ["vendor/sqlite3.h"]
include = ["vendor"]
defines = ["SQLITE_OMIT_DEPRECATED"]
module  = "sqlite"                # safe module; the raw module is "sqlite/raw"
strip   = ["sqlite3_", "SQLITE_"] # prefixes removed when naming safe items
only    = ["sqlite3_*", "SQLITE_*"]   # raw filter by name glob; default: declarations in the named headers

[link]
libs = [{ name = "sqlite3", kind = "dynamic" }]   # or sources = ["vendor/sqlite3.c"]

[error.Code]                      # an error convention, reusable by name
convention = "status"             # status | errno | negative_errno | hresult | last_error | null | custom
type       = "c_int"
ok         = ["SQLITE_OK"]
enum       = { name = "SqliteError", cases = "SQLITE_*", exclude = ["SQLITE_OK", "SQLITE_ROW", "SQLITE_DONE"], unknown = "Other" }
message    = "sqlite3_errstr"     # static text for Display: `const char *(int)`, lifetime static

[type.sqlite3]
name    = "Database"
handle  = { free = "sqlite3_close_v2" }           # owned handle; Drop calls free
threads = "movable"                               # shareable | movable | local (default local)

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
params.zVfs     = { value = "null" }                                   # fixed argument, hidden

[fn.sqlite3_prepare_v2]
name   = "Database.Prepare"
errors = "Code"
params.zSql   = { view = "nByte" }        # (pointer, length) → str / []T
params.ppStmt = { out = true, owned = true, nullable = true }   # empty SQL gives no statement
params.pzTail = { out = true, borrows = "zSql" }                # rest of the input

[fn.sqlite3_step]
errors  = "Code"
returns = { map = { SQLITE_ROW = "true", SQLITE_DONE = "false" } }

[fn.sqlite3_column_text]
returns = { cstr = true, borrows = "self", len = "sqlite3_column_bytes(self, iCol)", nullable = true }
invalidated_by = ["sqlite3_step", "sqlite3_reset"]                    # these become `change self`

[fn.sqlite3_errmsg]
returns = { cstr = true, borrows = "self" }

[macro.SQLITE_OPEN_READONLY]       # flags group
group = "OpenFlags"
```

**The fact kinds (closed list; each maps to one generation rule, §7.7):**

| Key | Meaning |
| --- | --- |
| `view = "<len>"` | This pointer and the named length parameter form `[]T`, or `change []T` for a non-`const` pointee. `str` when the element is `char` and `utf8 = true` (otherwise `[]u8`) |
| `cstr = true` / `wstr = true` | A NUL-terminated narrow or UTF-16 string: `ffi.CStr` / `ffi.WStr` in parameters; `str` (UTF-8 checked, `str.FromCStr`) in results |
| `nullable = bool` | Overrides annotations: `?T` or `T` |
| `out = true` | An out-parameter written by the callee becomes a return value (tuples for several, in parameter order) |
| `owned = true` | The value is a handle that the caller now owns; its type must have `handle` |
| `on_failure = "owned" \| "none"` | Ownership of an out value when the call fails (Buk treaty rule: ownership on every outcome) |
| `borrows = "<param>" \| "self"` | The result is a view of that argument (`from(param)`, or E1 for methods) |
| `lifetime = "static"` | The result is valid forever (`from()`) |
| `value = "<expr>"` | The parameter is fixed and hidden (for example `SQLITE_TRANSIENT`) |
| `callback = { fn = "<p>", context = "<p>", retain = "call" \| "<free fn>" }` | A function pointer plus `void*` becomes a lambda (§7.10) |
| `type = "<Name>"` | A flags group or newtype used for this parameter |
| `errors = "<convention>"`, `fail_when = "<expr>"` | The error convention, and the sentinel when it is not the convention's default |
| `returns.map` | Maps success codes to values |
| `invalidated_by` | Functions whose call invalidates borrowed results: they take `change self` |
| `handle = { free, free_result, finish }` | An owned handle: `Drop` calls `free`. `finish = "Close"` with a fallible `free` makes the type `@must_finish`, with `Close(take self) fails E` |
| `threads` | `shareable` (non-`local`, look methods allowed), `movable` (non-`local`, every method `change self`), `local` (default) |
| `affinity = "thread"` | The handle is `local`; creating it requires a pinned task (§7.10) |
| `blocking = true` | The wrapper documents it; `pool = true` routes the call through `task.Blocking` |
| `override = "<reason>"` | Allows a fact that contradicts a header annotation. The reason is audited |

Every fact keeps its evidence: the `bind.toml` line, or the header location of
the annotation it came from. That evidence appears in the generated `unsafe`
reason and in `zaken audit`.

### 4.3 The C to Zaken type mapping (raw layer)

| C | Zaken raw | Notes |
| --- | --- | --- |
| `char` (as a value or field) | `c_char` | A distinct builtin. Signed on x86_64, unsigned on aarch64 Linux; clang decides |
| `char` as an array element or pointee | `u8` | Bytes have one meaning; the layout is identical |
| `signed char`, `unsigned char` | `c_schar`, `c_uchar` | |
| `short` … `unsigned long long` | `c_short c_ushort c_int c_uint c_long c_ulong c_longlong c_ulonglong` | **Distinct builtin scalar types** with per-target layout, like `usize` (decision below) |
| `int8_t` … `uint64_t`, `size_t`, `ptrdiff_t`, `intptr_t`, `uintptr_t` | `i8` … `u64`, `usize`, `isize`, `isize`, `usize` | Recognized by typedef chains ending in `<stdint.h>`/`<stddef.h>` |
| `_Bool`/`bool` | `bool` | One byte, 0 or 1 |
| `float`, `double` | `f32`, `f64` | |
| `long double` | not imported: report entry | Its layout differs on every target (80-bit, 128-bit, = double on Win64) |
| `wchar_t`, `char16_t`, `char32_t` | `c_wchar` (u16 on Windows, i32 elsewhere), `u16`, `u32` | |
| `void` result | `void` | |
| `T *` (unannotated, pointee is a record or opaque) | `?*change T` (`?*T` if `const`) | Unannotated pointers are nullable (Buk rule kept) |
| `T *` (unannotated, pointee is a scalar or `void`) | `?[*]change T` / `?[*]T` | Many-item, because C arrays decay |
| `const char *` (unannotated) | `?[*:0]u8` | Sentinel form for C strings |
| `void *` / `const void *` | `?*change ffi.Void` / `?*ffi.Void` | `ffi.Void` is `@repr(opaque)` |
| `_Nonnull`, `nonnull(i)`, `returns_nonnull`, `_In_`, `assume_nonnull` regions | drop the `?` | |
| `__counted_by(n)` on a pointer | `[*]T` plus an audited `view` suggestion | The safe layer turns it into a view with no `bind.toml` entry |
| `T a[N]` (field) | `[N]T` | |
| `T a[]` (flexible member) | omitted field; generated `Tail(self): [*]T`; `counted_by` gives `Tail(self): []T` in the safe layer | |
| array parameter `T a[N]` | as clang adjusts it: `[*]T` | No decay in Zaken source |
| `struct S` (complete) | `@repr(C) export struct S` plus `@c_layout(...)` | |
| `struct S` (incomplete) | `@repr(opaque) export struct S {}` | Only behind pointers (S4 check, ZK0703) |
| `union U` | `@repr(union) export struct U` | Reading a field is U4 |
| bitfields | private storage `bitsK: [n]u8` plus `GetF(self)`/`SetF(change self, v)` | `SetF` traps when the value does not fit (§7.5) |
| anonymous struct or union member | a field named `anonK` of generated type `S_anonK` | Report entry; C11 flattening is not reproduced |
| `enum E` | `@repr(transparent) export struct E { export value: <underlying> }` plus `extend E { export const A = E{value: …} }` | Open: unknown values are legal. `bind.toml` `closed = true` or `enum_extensibility(closed)` gives a real Zaken enum in the safe layer, with `FromRaw(v): ?E` |
| flag enum (`flag_enum`, or all cases powers of two) | the same newtype plus `With`, `Without`, `Has`, `Bits` methods | No operator overloading (12-std §7.7) |
| `R (*)(A…)` | `extern "C" (A…) => R`, nullable: `?extern "C" (A…) => R` | A null niche |
| variadic `R f(A, ...)` | not callable; report entry; fixed-arity shims on request (§7.4) | |
| `typedef T N` | `export type N = T` | Kept for documentation and greppability |
| `volatile T` (pointee or field) | `ffi.Volatile[T]` (`@repr(transparent)`, `Read`/`Write` only, over I11) | Volatility is enforced by the type |
| `restrict` | dropped (no Zaken meaning) | |
| `extern T g` | `extern "C" var g: T` | Access is U5 |
| `_Thread_local` variable | not imported: report entry | Task migration makes C TLS unreliable (10 §7.10) |
| SIMD vector types | not imported: report entry | |

**Decision (C scalars).** `c_int` and the others are **language-builtin
distinct scalar types**, like `usize`/`isize`. Their layout is chosen per target
by `zaken_sema::layout`. They are not aliases. There are two reasons:
- **D-46 and INV-RES-5.** `std/ffi` is not a platform-named module, so a
  target-dependent alias would give it a different interface on each target.
  A builtin name is spelled the same on every target, and only its layout
  varies. Layout is not part of the `api` hash.
- **Portability.** With an alias, passing an `i64` where `c_long` is expected
  compiles on Linux and fails on Windows (the familiar Rust `c_long` trap). A
  distinct type fails on every target, and `c_long(x)` is the checked
  conversion everywhere.

The cost is about a dozen predeclared names and no keyword. This is amendment A1.

**Pointer spellings (D-79)** are `*T`, `*change T`, `[*]T`, `[*]change T`,
`[*:0]T` and `?*T` (a null niche). Raw pointers are Copy and `local`.

Conversions:
- Between pointer forms, safe: `p.Many()`, `p.One()`, `p.Const()`, `p.Cast[U]()`,
  `p.Addr()` and `ptr.FromAddr[T](a)`. They are MIR `PtrCast`, `PtrToInt` and
  `IntToPtr`. They are safe because nothing is accessed (D-80's list is closed;
  amendment A6).
- Access (U1): `p.Read()`, `p.Write(v)` (no drop of the old value), and field
  places `p.f`, which S4 lowers to `Proj::DerefRaw`.
- Arithmetic (U2): `p.Offset(n)` and `p.At(i)` on `[*]` forms.

Grammar amendment A2 adds `[*]` and `[*:0]` to `PrefixType`.

### 4.4 Generated output layout

```
.zaken/gen/cimport/<key>/
    raw/<module>.zk                 # one file per source header; target files raw/<h>.<os>.zk where declarations differ
    raw/shim.c                      # static inline and variadic shims, if any
    safe/<module>.zk                # one file per handle type plus one for free functions and errors
    report.json                     # zaken.cimport.report.v1: skipped declarations, missing facts, suggestions
    origin.json                     # tool identity, target set, include closures, bind.toml hash
```

Every generated file starts with this header:

```zaken
// generated by zaken cimport (zaken.cdt.v1, LLVM <release>); do not edit
// inputs: <key>; bind.toml <hash>
```

Every declaration is preceded by an origin comment
(`// sqlite3.h:4891 sqlite3_prepare_v2`), so a diagnostic points at both sites
(08 §8.8). Paths are relative to the package root, or to `<sdk>`.

## 5. Invariants

| ID | Invariant | Checked by |
| --- | --- | --- |
| INV-FFI-1 | **Raw is exact.** Every raw declaration is the §4.3 mapping of its CDT entry. No ownership fact, rename or conversion is applied in the raw layer. | Golden tests over `ffi/import/` per target; a round-trip test: raw → `c-header` → bridge gives the same CDT types |
| INV-FFI-2 | **Layout cannot drift.** Every imported complete record carries one `@c_layout(target:, size:, align:, offsets:)` per imported target. The literals are clang's computed values. `zaken_sema::layout` compares its `@repr(C)` result with them whenever it lays out the type, and a difference fails the build (ZK0706) at the importing build, before any code runs. | ZK0706 corpus with a deliberately corrupted layout literal; the ABI conformance suite (INV-CG-14) |
| INV-FFI-3 | **ABI cannot drift.** For every imported function that a program calls or takes the address of, the driver runs `abi::check_record` against clang's ABI record. A difference fails the build (ZK0706), reported as a toolchain defect. | Seeded classifier mutations in the test build make the check fire; conformance suite |
| INV-FFI-4 | **Determinism.** The CDT, the generated text, shims and report are byte-identical for equal keys. Source order is used, never hash order. Paths are relativized and nothing has a timestamp. | Double-run and randomized-thread tests over `ffi/import/` and `std/os/*` regeneration |
| INV-FFI-5 | **Complete keys.** The raw key is (tool identity, target, headers, defines, include roots, include closure **including probed-but-absent paths**, SDK identity). The safe key is (raw CDT hashes, `bind.toml` hash, `cimport` version). Native compile keys are (tool identity, target, mode, flags, source hash, closure). | Key-completeness mutation test (INV-X-2): adding a shadowing header in an earlier include root changes the key |
| INV-FFI-6 | **Facts are never guessed.** Every safe wrapper's `unsafe` block cites at least one fact and its evidence. A name pattern (`*_free`, `*_destroy`) produces only a `report.json` suggestion. | Generator unit tests; lint over generated reasons |
| INV-FFI-7 | **A missing fact blocks safe generation, never raw.** A function named in `bind.toml` whose required facts are incomplete is a ZK0704 naming the missing fact. Unnamed functions stay raw only. | `ffi/bind/` negative cases |
| INV-FFI-8 | **The safe interface is target-independent.** Raw modules are platform modules and may differ per target. The safe module obeys INV-RES-5. | INV-RES-5 check on every generated safe module |
| INV-FFI-9 | **One unsafe table.** Operations U1–U7 are defined once (`check::unsafe_ops`). S4's check, `audit`, `query unsafe` and `query effects` read its output, and none rescans source. | Architecture test; audit counts equal S4 counts on the corpus |
| INV-FFI-10 | **No unwinding crosses C.** Every `extern "C"` Zaken function is `nounwind`. A panic anywhere aborts (D-Q7), so a C frame is never unwound. | IR attribute test; a panic-in-callback corpus case exits with the panic code |
| INV-FFI-11 | **The bracket stays balanced** (extends C3). The FFI counter is odd during a foreign call and even while Zaken code runs, including Zaken code inside a callback: the callback prologue and epilogue each increment it once. | Disassembly test; `runtime/ffi-monitor` callback cases |
| INV-FFI-12 | **No migration with foreign frames.** A task whose stack holds C frames (callback depth > 0) resumes after a park on the same OS thread (C10). | `ffi/callback/park-in-callback` with a thread-id check, under `--sched-seed` |
| INV-FFI-13 | **Callback contexts outlive registration.** An `ffi.Callback` frees its context only after the registration's unregister or free call has returned. | Handle ledger (debug) and ASan cases |
| INV-FFI-14 | **Exported headers agree.** For each `export extern "C"` item, `c-header` output imported by the bridge yields the layout and ABI records that `zaken_sema::layout` and `abi` compute for the Zaken declaration. | `ffi/export/` round trip on every target |
| INV-FFI-15 | **Native inputs are locked.** Every C source, header closure, prebuilt library, the SDK identity and the tool identity are hashed in `zaken.lock`. `--locked` fails on any difference (ZK0750 block). | Lock mutation tests |
| INV-FFI-16 | **One LLVM release.** clang, the bridge, lld, `llvm-ml`, compiler-rt and the LLVM backend come from one release. Its identity is in every native action key. | Toolchain build check; `zaken version --native` |
| INV-FFI-17 | **Debug checks only abort.** A debug precondition check either passes or aborts with the violated obligation. It never changes a value of a correct program, and release builds contain none (unless `--unsafe-checks`). | Differential test debug vs release on `unsafe/` |
| INV-FFI-18 | **The oracle never skips a foreign call.** In oracle mode every `extern` call runs a built-in shim (§7.14), a user `@oracle_shim`, or reports `Unsupported(symbol)`. | Oracle harness count |
| INV-FFI-19 | **Audit is complete.** `zaken audit` lists every U1–U7 site with its reason, every `unsafe func` with its requirements, every `extern`, `@shareable`, `@may_dangle`, `bind.toml` fact and native input. | Count equality against compiler facts on the corpus |
| INV-FFI-20 | **Generated reasons are valid.** Every generated `unsafe` reason passes ZK0030 and names its fact. | ZK0030 run over all generated modules |
| INV-FFI-21 | **Budgets are untouched.** FFI adds 0 intrinsics, 0 lang items and 0 keywords; diagnostics stay within ZK0700–ZK0707. | Repository check (INV-X-9) |

## 6. Requirements

| ID | Requirement | Measure |
| --- | --- | --- |
| REQ-FFI-1 | Cold import of full `windows.h` (no `WIN32_LEAN_AND_MEAN`) for one target ≤ 3 s on one core: clang parse ≈ 0.5 s, bridge walk ≤ 0.8 s, `cimport::raw` ≥ 100K declarations/s. Warm, unchanged, ≤ 30 ms (closure re-hash of ≈ 15 MB at BLAKE3 speed plus stats). **E** | Benchmark `ffi/bench/windows-h`; counter `cimport.clang_runs` |
| REQ-FFI-2 | `sqlite3.h` cold ≤ 250 ms. A `bind.toml` edit regenerates the safe module in ≤ 50 ms with 0 clang runs. **E** | `ffi/bench/sqlite`; counter equals 0 |
| REQ-FFI-3 | A raw module of 60K declarations costs ≤ 200 ms of S2+S3 once, and importers' bodies record per-item read sets, so editing an unused declaration's header line re-checks 0 bodies (E6 rule). **E** | E6 scenario over a generated module |
| REQ-FFI-4 | Native action overhead above clang's own time: ≤ 15 ms per file on Windows, ≤ 5 ms on Linux and macOS. Cached: 0 spawns (T6 holds with C sources). **E** | `--timings`; E0 with `[native]` |
| REQ-FFI-5 | An `extern` call costs ≤ 5 ns including the bracket (REQ-RT-5). A generated safe wrapper adds ≤ 1 ns in release over the raw call, because wrappers stay within pass 1's 16-statement inline limit. **E** | Microbenchmarks, M6 |
| REQ-FFI-6 | A callback trampoline costs ≤ 10 ns per call and allocates nothing per call. **E** | Microbenchmark over `qsort` with 10⁶ elements |
| REQ-FFI-7 | Debug unsafe checks cost ≤ 3 ns each, and ≤ 15% on Std's unsafe-heavy benchmarks in debug. **U** | Std benchmark suite, debug, with and without `--no-unsafe-checks` |
| REQ-FFI-8 | 0 `Unsupported` results for Std's tests and the lattice under the oracle | Oracle report |
| REQ-FFI-9 | The clang component adds ≤ 120 MB installed per host. It is a separate toolchain component installed by default; a Zaken-only build never loads it. **U** | Release packaging |
| REQ-FFI-10 | The three worked examples (§7.8) build and pass their tests on their targets | `ffi/examples/` |
| REQ-FFI-11 | A `staticlib` and a `dylib` with their `c-header` are consumed by a C program built with the bundled clang, and with system `cc`/MSVC `cl` when present | `ffi/export/consume/` |
| REQ-FFI-12 | The debug handle ledger detects double free, use after free and wrong-thread use of generated handles | `ffi/ledger/` seeded cases |
| REQ-FFI-13 | `zaken audit` on a 100K-line program ≤ 1 s warm (it reads facts) | Benchmark |
| REQ-FFI-14 | `std/os/windows` regeneration from win32metadata ≤ 60 s, deterministic; Std precompilation of it stays within T14 for importers (per-namespace modules) | Std build timings; T14 |

## 7. Algorithms

### 7.1 The bundled clang and version pinning

The toolchain ships one LLVM release. Its pieces are:
- the LLVM backend (09 §7.6);
- `lld`, `lld-link` and `ld64.lld`;
- `clang`, as `zaken-clang`;
- `llvm-ml`, for `.asm` files;
- compiler-rt, with its sanitizer runtimes;
- the bridge.

**Policy:**
1. One release (major.minor.patch) per toolchain release. clang is never
   upgraded alone.
2. An upgrade is one change. It reruns:
   - the ABI conformance suite (INV-CG-14);
   - the `ffi/import/` goldens on every target;
   - the CDT compatibility test;
   - the Std regeneration diff.

   It changes the `ToolIdentity`, so every native action and import is
   re-keyed. Programs are never silently mixed across versions.
3. The C side and the release backend therefore agree on:
   - data layouts;
   - target ABI lowering, because the bridge's ABI records come from the same
     CodeGen;
   - bitcode format, which is why LTO (§7.12) and shim inlining (§7.4) are
     possible at all.

   This is the reason D-77 requires clang from the same LLVM release.
4. Upgrades follow LLVM's release cadence at most once per toolchain minor
   release. A security patch release may be adopted between them under the
   same procedure.

**`zaken cc [args]`** is a drop-in clang for the host target. It sets the
target, sysroot and SDK paths, and gives external build systems the same
compiler (`CC="zaken cc"`). It is not used for cross targets (D-85).

**Flag policy for `[native]` sources** (`cc::FlagSet`):
- by mode:
  - debug: `-O0 -gline-tables-only`;
  - release: `-O2`;
  - small: `-Os`;
- always:
  - `-fstack-clash-protection` (C5);
  - `-fno-omit-frame-pointer` on ELF and Mach-O;
  - `-ffile-prefix-map=<root>=.`;
  - `-fno-ident`;
  - `-fPIC` for `dylib`;
- under `--sanitize`: `-fsanitize=<list>`;
- under `--lto thin` (release): `-flto=thin`;
- package flags (`c_flags`) are appended. An `-I` must name a declared input
  root, and so must every other path-taking flag (ZK0750 block).

`.s` files use GNU syntax through the integrated assembler. `.asm` files use
`llvm-ml` (MASM syntax, Windows only).

Each file is one action. Its key is INV-FFI-5's compile key. The include
closure comes from clang's `-MD` depfile, plus the listing hash of each
declared include root, which catches new shadowing files. Actions run in
parallel on the pool.

### 7.2 Header import pipeline

1. **Request.** There are two ways in:
   - declarative `[[native.cimport]]` in `zaken.toml`, with keys `bind`,
     `module` and `headers` (amendment A9);
   - `b.CImport(header, defines:, bind:)` in `build.zk` (08 §8.7).

   Both produce one `ImportRequest` per target in the package's `targets`
   list (D-46).
2. **Dump (action).** The bridge parses the headers with `-fsyntax-only`, the
   preprocessing record enabled and MS extensions on Windows. It walks the
   declarations whose location is in the requested headers (or matches `only`)
   and, transitively, every type they mention. It writes the CDT:
   - layouts from `ASTContext::getASTRecordLayout`, including bit offsets;
   - ABI records from `clang::CodeGen::arrangeFreeFunctionType`;
   - object-like macro values, evaluated through a synthetic declaration
     `static const __auto_type __zk_M = (M);` when they are constant;
   - typed expressions for function-like macros (§7.4).
   It also records the include closure with its misses (from the FileManager's
   lookups).
3. **Raw generation (pure).** `cimport::raw` maps the CDT with the §4.3 table
   and names the result (§7.5). It emits `@c_layout`, origin comments and
   shims, and collects the ABI records the driver later checks.
4. **Per-target merge.** The raw outputs of all targets are compared one
   declaration at a time:
   - identical declarations go to `raw/<h>.zk`;
   - declarations that differ go to target files `raw/<h>.<os>.zk`;
   - layout literals are always per target.

   The raw module is a **platform module** (amendment A7 extends D-46's
   "platform-named" rule to generated `cimport` raw modules).
5. **Safe generation (pure).** `cimport::safe` reads the merged raw outputs and
   `bind.toml`. It produces one target-independent module (INV-FFI-8). A fact
   that would yield different safe signatures on different targets is a
   ZK0704.
6. **Cache.** Generated files are cache blobs addressed by key and
   materialized under `.zaken/gen`. An unchanged key does no work (E0: 0 clang
   runs).
7. **Targets the host cannot import.** C uses the host's SDK (D-85), so a
   Windows host cannot read glibc headers:
   - **Self-contained headers** (those using only clang's builtin `stddef.h`,
     `stdint.h`, `stdarg.h`, `limits.h` and the like, as `sqlite3.h` and
     `zstd.h` do) import for every target on any host.
   - **Other headers** need the package to choose one of two options:
     - `zaken cimport --vendor`: run on each target host, it writes the
       generated raw files into `bindings/<target>/`, checked in, with their
       key. A host that can regenerate them verifies the key.
     - Restrict `targets`.

   Missing output for a declared target is a ZK0705 naming the target.

### 7.3 Layout and ABI verification

- **Layout.** `@c_layout(target: "x86_64-linux-gnu", size: 144, align: 8,
  offsets: [0, 8, 16, …])` is a language attribute, allowed on any `@repr(C)`
  or `@repr(union)` type (hand-written bindings may use it too). When
  `zaken_sema::layout` computes the layout of such a type for the current
  target, it compares size, alignment and every field offset, in O(fields).
  Bitfield storage offsets are included. This is cheaper than `const assert`:
  100K fields cost microseconds, not evaluations. A mismatch is ZK0706 and
  names the field and both values.
- **ABI.** The driver, at S9 key time, calls `abi::check_record` for each
  imported extern that is used. The CDT holds clang's classification of the
  same C prototype. A mismatch means `abi::c` is wrong (FAIL-FFI-1), and the
  build stops before emitting a call.
- **Manual `extern` declarations** (M4) have no clang record. The conformance
  suite covers them, and the importer's report suggests importing the header
  instead.

### 7.4 Macros, `static inline` and variadic shims

1. **Object-like macros** with a constant value become `const`:
   - an integer literal without suffix or cast becomes an untyped constant
     (`const SQLITE_OK = 0`);
   - a cast or suffix becomes a typed constant
     (`const INVALID_FILE_SIZE: u32 = 4294967295`);
   - a string literal becomes `const N: static str` plus, if needed, a
     `[*:0]u8` form;
   - an alias of another macro or declaration becomes an alias;
   - anything else is a report entry carrying the macro's tokens.
2. **Function-like macros** are translated when their parameter types are
   known. Types come from `[macro.NAME] params = [...]` or are fixed by the
   expansion (a parameter used as a pointer to a known record).
   - The bridge type-checks `NAME(p0, …)` with typed placeholders and returns
     clang's typed expression tree. `cimport` translates it to one Zaken
     function in the raw module.
   - Translation follows C semantics:
     - unsigned arithmetic becomes the wrapping `+%` forms;
     - signed arithmetic becomes trapping operators. C calls signed overflow
       undefined, so trapping is the strict reading;
     - integer promotions and implicit narrowing become explicit
       `.Truncate[…]()`;
     - comparisons produce `c_int` where C does.
   - Statement expressions, `#`/`##` token pasting producing declarations, and
     macros that expand to declarations or partial syntax are report entries.
   - Without types, the report proposes a `bind.toml` snippet, and the
     candidates it tried are listed.
3. **`static inline` functions** cannot be linked against, so `cimport` emits
   `raw/shim.c`:

   ```c
   #include "<header>"
   T zk_<keyhash>_f(A a) { return f(a); }
   ```

   It also emits the raw `extern "C" func f(...)` with
   `@link_name("zk_<keyhash>_f")`. The shim is compiled by a `Shim` action:
   - debug builds use an object;
   - release builds use bitcode, which is linked into each calling
     partition's LLVM module (`LLVMLinkModules2`, keyed in
     `ObjectKeyInputs.inlined`), so shims inline without LTO.
4. **Variadic functions.** These are declared in `[fn.open] variadic = [["mode_t"]]`.
   Each listed arity becomes one shim
   `int zk_<h>_open_1(const char *p, int f, mode_t m) { return open(p, f, m); }`.
   The variadic convention is handled by clang, so codegen needs none (09 §1
   non-goal kept). `errno` survives the shim, because the shim makes no other
   call, and capture works unchanged. Unlisted variadics are report entries,
   and `va_list` functions (`vprintf`) import as ordinary functions taking
   `ffi.VaList`, which is opaque.

### 7.5 Names and collisions

- **Raw names keep the C spelling** (`sqlite3_open_v2`, `SQLITE_OK`,
  `struct_stat`). This makes the raw layer greppable against C documentation.
  Generated raw modules are exempt from the naming-convention check: the
  exemption is keyed on the generated origin (amendment A8).
- **Tag namespace.** A tag that collides with an ordinary identifier (`struct
  stat` and `stat()`) is renamed `struct_stat` (likewise `union_…` and
  `enum_…`). A `typedef struct X X` merges into one name.
- **Keywords and reserved words.** A C name equal to a Zaken keyword or
  contextual word gets a `_` suffix (`type_`, `in_`, `match_`). The origin
  comment keeps the C name, and `@link_name` keeps the symbol.
- **Safe names.** The `strip` prefixes are removed and the rest converted to
  PascalCase for types and functions and camelCase for parameters and fields.
  A function whose first parameter is a handle type becomes a method of that
  type, and the type-name prefix is also removed
  (`sqlite3_column_int64(stmt, …)` → `Statement.ColumnInt64`). A collision
  after mapping is ZK0704, with the two C names. `name =` resolves it.
- **Bitfields.** Getters and setters are `GetFlags`/`SetFlags`, loading and
  storing through the storage bytes. All four 1.0 targets are little-endian,
  and clang supplies the bit offsets, including the MSVC bitfield layout on
  Windows. Signed fields are sign-extended.

### 7.6 Facts from headers

| Source | Fact |
| --- | --- |
| `_Nonnull`/`_Nullable`/`_Null_unspecified`, `#pragma clang assume_nonnull` | nullability |
| `nonnull(i…)`, `returns_nonnull` | non-null parameters and result |
| `__attribute__((malloc))`; `malloc(dealloc)` where the clang release records it | fresh result; with a deallocator: `owned` plus `handle.free` |
| `cf_returns_retained` / `ns_returns_retained` (macOS SDK) | `owned` with `free = CFRelease` |
| `__counted_by(n)` / `__sized_by(n)` on pointers and flexible members | `view` |
| `noreturn` | result `Never` |
| `enum_extensibility(closed)`, `flag_enum` | closed enum, flags |
| SAL `_In_`, `_In_opt_`, `_Out_`, `_Out_opt_`, `_Inout_`, `_In_reads_(n)`, `_In_reads_bytes_(n)`, `_Out_writes_(n)`, `_Out_writes_to_(n, m)`, `_Outptr_`, `_Outptr_result_maybenull_`, `_Ret_maybenull_`, `_Ret_notnull_`, `_Success_(expr)` | nullability, direction, view with length, out parameters (written count `m` becomes the returned count), success sentinel |

SAL macros usually expand to nothing outside `/analyze`. The bridge therefore
reads SAL **from the preprocessing record**: the expansions whose range lies
inside a parameter's declarator, with their argument tokens. That works
whatever `sal.h` defines. An annotation is a fact with evidence (its header
location). Ownership (`owned`, `handle.free`) never comes from SAL, because SAL
does not state it. Out parameters are returned only when the function has an
error convention or returns `void`, so the shape of the result is decided by a
rule, not by heuristics.

### 7.7 Safe-layer generation rules

For each `[fn]` with complete facts:
1. **Parameters.**
   - `view` pairs become one `[]T`/`str`/`change []T` parameter. The length is
     passed as the view's `Len()`, converted with the checked conversion to
     the C type: a length that does not fit traps, as a bug.
   - `cstr`/`wstr` parameters become `ffi.CStr`/`ffi.WStr`. A string literal
     in such a position is typed as `CStr`/`WStr`, NUL-terminated and encoded
     at compile time (an extension of D-39 literal typing, amendment A3). A
     runtime value converts with `s.ToCString(in alloc)`.
   - `value` parameters disappear.
   - `out` parameters become results.
   - Handles become `self` (look or `change`, from `threads` and
     `invalidated_by`).
   - Integer parameters other than lengths keep their C type unless
     `type = "int"` is given.
2. **Call.** One `unsafe` block, whose reason cites the facts, calls the raw
   function. `captures errno`/`LastError` come from the convention.
3. **Results.**
   - A nullable result becomes `?T`.
   - A `borrows` result becomes a view with `from(param)` (or E1).
   - A `cstr` result becomes `str` through `str.FromCStrIn(p, owner)`, which
     checks UTF-8 and ties the dependency to the owner. A failed check aborts
     in debug. In release it gives `none` for a `?str` result and fails
     `ffi.Utf8Error` otherwise. Byte results use `[]u8`.
4. **Error conventions** (closed list):

   | Convention | Fails when | Error value |
   | --- | --- | --- |
   | `status` | result ∉ `ok` | the generated enum, with `unknown = "Other"` carrying the raw code; `Display` from `message` |
   | `errno` | result == `-1` (or `fail_when`) | `io.IoError.FromErrno(errno)` (D-31) |
   | `negative_errno` | result < 0 | `io.IoError.FromErrno(-result)` |
   | `hresult` | result < 0 | `windows.HResultError` |
   | `last_error` | result == `fail_when` (0, `FALSE`, null, `INVALID_HANDLE_VALUE`) | `windows.Win32Error` from `GetLastError` |
   | `null` | result is null | a unit error named in `bind.toml` |
   | `custom` | — | a hand-written function in a companion `bind/<module>.zk` file, spliced into the safe module |

   On failure, `on_failure = "owned"` out values are freed after the error has
   been read.
5. **Handles.**
   - A handle type is `export struct Name { raw: *raw.T }`. Its `Drop` calls
     `free`.
   - `finish` with a fallible `free` makes it `@must_finish` with
     `Close(take self) fails E`. Its `Drop` (the abandonment path) calls `free`
     and ignores the result.
   - `free_result = "ignore"` makes the type plainly droppable.
   - `threads` sets `local`: `shareable` and `movable` produce a non-`local`
     type with an `@shareable("bind.toml:<line> threads=…")` assertion, which
     is audited. `local` is the default.
   - `Raw(self): *raw.T` and the `unsafe func Detach(take self): *raw.T` are
     always generated.
6. **Flags and closed enums** become the types of §4.3, with `FromRaw`.
7. **Debug ledger.** In debug and test builds, every owned handle created or
   freed by a generated wrapper registers with `ffi.Ledger` (pointer → type,
   creation site). A double free, a free of an unknown pointer, or (with
   `--ffi-check`) a call on a freed pointer aborts and names the fact
   (REQ-FFI-12). Release builds do not have the ledger.

### 7.8 Worked examples

**(a) libc: `open`/`read`/`write`/`close` (Linux and macOS).**

```c
int open(const char *path, int flags, ...);
ssize_t read(int fd, void *buf, size_t n);
ssize_t write(int fd, const void *buf, size_t n);
int close(int fd);
```

```zaken
// raw (excerpt, generated)
extern "C" func read(fd: c_int, buf: ?*change ffi.Void, n: usize): isize captures errno
extern "C" func close(fd: c_int): c_int captures errno
@link_name("zk_3f1a_open_1") extern "C" func open_1(path: ?[*:0]u8, flags: c_int, mode: c_uint): c_int captures errno
```

```toml
[import]
headers = ["<fcntl.h>", "<unistd.h>"]
module = "posixfile"
[type.fd]                        # a C int used as a handle: newtype via `handle_int`
name = "File"
handle = { int = "c_int", invalid = "-1", free = "close", finish = "Close" }
threads = "movable"
[fn.open]
name = "File.Open"
variadic = [["mode_t"]]
errors = "errno"
params.path = { cstr = true }
[fn.read]
errors = "errno"
params.buf = { view = "n" }
[fn.write]
errors = "errno"
params.buf = { view = "n" }
```

```zaken
// safe (excerpt, generated)
@must_finish
export struct File {
    fd: c_int
    export func Open(path: ffi.CStr, flags: OpenFlags, mode: c_uint): File fails io.IoError {
        let fd = unsafe "bind.toml:9 fn.open: path is NUL-terminated (CStr), variadic shim open_1" {
            raw.open_1(path.Ptr(), flags.Bits(), mode)
        }
        if fd == -1 { fail io.IoError.FromErrno(errno) }
        return File{fd: fd}
    }
    export func Read(change self, change buf: []u8): int fails io.IoError {
        let n = unsafe "bind.toml:13 view(buf, n): buf is exclusively borrowed for buf.Len() bytes" {
            raw.read(self.fd, buf.Ptr(), usize(buf.Len()))
        }
        if n == -1 { fail io.IoError.FromErrno(errno) }
        return int(n)
    }
    export func Close(take self) fails io.IoError { … }          // close == -1 → errno
}
```

```zaken
// user code
let f = try posixfile.File.Open("data.bin", .ReadOnly, 0)     // literal typed as ffi.CStr (A3)
var buf = [4096]u8{}
let n = try f.Read(change buf[..])
try f.Close()                                                // forgetting it is ZK0420
```

The `errno` convention adds `captures errno` to the raw declarations it uses; `errno`
in the wrapper reads the capture slot (05-mir §7.11). Handle
facts on an integer (`handle.int`) are the one fact kind that wraps a non-pointer.

**(b) sqlite3 (handles, status codes, borrowed results).** The header
declarations are those named in the §4.2 `bind.toml`, which is that example's
complete binding file. The generated safe module (excerpt):

```zaken
export struct Database {
    raw: *raw.sqlite3
    export func Open(filename: ffi.CStr, flags: OpenFlags): Database fails SqliteError { … }  // closes *ppDb on failure
    export func Prepare(self, sql: str): (?Statement, str from(sql)) fails SqliteError { … }
    export func ErrorMessage(self): str { … }                  // borrows self (E1)
}
export struct Statement {
    raw: *raw.sqlite3_stmt
    export func Step(change self): bool fails SqliteError {
        let rc = unsafe "bind.toml:44 handle(sqlite3_stmt): self.raw is live and owned" { raw.sqlite3_step(self.raw) }
        if rc == raw.SQLITE_ROW { return true }
        if rc == raw.SQLITE_DONE { return false }
        fail SqliteError.FromCode(rc)
    }
    export func ColumnText(self, col: int): ?str { … }          // from(self); Step needs change self
}
extend Statement: Drop { func Drop(take self) { unsafe "bind.toml:24 free = sqlite3_finalize" { raw.sqlite3_finalize(self.raw) } } }
```

```zaken
let db = try sqlite.Database.Open("app.db", .ReadWrite)
var (stmt, _) = try db.Prepare("select name from users")
var s = stmt!
for try s.Step() {
    let name = s.ColumnText(0) ?? ""
    io.Print($"{name}\n")                       // keeping `name` across the next Step is rejected (ZK0120)
}
```

The tuple result `(?Statement, str from(sql))` uses a per-element dependency;
if 06-borrowck's rule table has no per-element form, the generator instead
emits a `view struct PrepareResult` (it must use whichever form R5–R9 accept).

**(c) Win32 with SAL: `CreateFileW` and `ReadFile`** (header import of a user
header that uses SAL; `std/os/windows` gets the same facts from metadata, §7.9):

```c
HANDLE CreateFileW(_In_ LPCWSTR name, _In_ DWORD access, _In_ DWORD share, _In_opt_ LPSECURITY_ATTRIBUTES sa,
                   _In_ DWORD disp, _In_ DWORD flags, _In_opt_ HANDLE tmpl);
BOOL ReadFile(_In_ HANDLE h, _Out_writes_bytes_to_(n, *read) LPVOID buf, _In_ DWORD n,
              _Out_opt_ LPDWORD read, _Inout_opt_ LPOVERLAPPED ov);
```

```toml
[type.HANDLE]
name = "Handle"
handle = { free = "CloseHandle", free_result = "ignore" }
threads = "shareable"
[fn.CreateFileW]
name = "Handle.Create"
errors = "last_error"
fail_when = "INVALID_HANDLE_VALUE"
params.name = { wstr = true }                  # SAL gives _In_ (non-null); wstr is the encoding fact
params.sa = { value = "null" }
params.tmpl = { value = "null" }
returns = { owned = true }
[fn.ReadFile]
errors = "last_error"
fail_when = "0"
params.ov = { value = "null" }                 # synchronous form
```

`ReadFile` needs no view fact: SAL `_Out_writes_bytes_to_(n, *read)` gives the
view `change buf: []u8` with length `n`, and the returned count `read`.

```zaken
extend Handle {
    export func Create(name: ffi.WStr, access: u32, share: u32, disp: u32, flags: u32): Handle fails windows.Win32Error { … }
    export func ReadFile(self, change buf: []u8): int fails windows.Win32Error { … }   // returns *read
}
let h = try win.Handle.Create("C:\\data\\log.txt", GenericRead, FileShareRead, OpenExisting, 0)   // literal typed WStr
var buf = [8192]u8{}
let n = try h.ReadFile(change buf[..])
```

### 7.9 Win32 metadata (`std/os/windows`, D-84)

1. **Input.** `Windows.Win32.winmd` (ECMA-335). Its version and hash are
   pinned in the toolchain repository's lock.
2. **Front end.** `tools/winmd-gen` reads the metadata tables and writes a
   **CDT** (the same format as the bridge, §4.1), so one back end
   (`cimport::raw` and `safe`) serves both. Attribute mapping:
   - `[NativeTypedef]` → typedef or handle;
   - `[RAIIFree("CloseHandle")]` → `handle.free`;
   - `[InvalidHandleValue(-1)]` → `fail_when`;
   - `[NativeArrayInfo(CountParamIndex)]` / `[MemorySize(BytesParamIndex)]` →
     `view`;
   - `[In]`, `[Out]`, `[Optional]`, `[Const]` → direction, nullability and
     constness;
   - `[RetVal]`/`[ComOutPtr]` → `out`;
   - `SetLastError=true` → `last_error`;
   - an `HRESULT` return → `hresult`;
   - `[DoesNotReturn]` → `Never`;
   - `[SupportedArchitecture]` → filters for x86_64;
   - `[Documentation]` → a doc link.

   Layout literals come from metadata: the struct layout in metadata, with
   `@c_layout` computed by the layout function at generation time and then
   cross-checked against clang on the Windows SDK headers in the Std test
   suite. The ABI record is derived by the same CodeGen through a synthetic
   prototype, compiled by the bridge.
3. **Modules.** Each metadata namespace becomes a directory module
   (`Windows.Win32.Storage.FileSystem` → `std/os/windows/storage/filesystem`).
   There are no feature flags: module granularity and precompiled `.zki` keep
   T14 (the windows-rs feature problem does not arise).
   - Raw keeps `A` and `W` functions.
   - Safe wraps only `W`, without the suffix.
4. **COM in 1.0.** An interface is `@repr(C) export struct IFoo { lpVtbl:
   *IFooVtbl }`. The vtable is a `@repr(C)` struct of
   `extern "C" (this: *IFoo, …) => HRESULT` fields, with inherited methods
   first. x86_64 Windows has one C convention, so `extern "C"` is exact.
   - Std adds `com.Ptr[I: com.Interface]`, whose `Drop` calls `Release` and
     whose `Clone` calls `AddRef`; `com.Query[J](p)`; and GUID constants.
   - Methods are called through the vtable in `unsafe`.
   - Safe COM projections are post-1.0.
5. **Import libraries.** `winmd-gen` also writes a `.def` per DLL from
   `[DllImport]`. The toolchain build turns them into import libraries
   (`lld-link /def`) shipped with Std, so a pure Zaken program links on
   Windows without the Windows SDK. C sources still need MSVC (§7.11).
6. **Generated source is checked in** under `std/os/windows/`.
   `zaken dev regen-windows` regenerates it. The repository check verifies
   that the input hashes in each file header match the lock (INV-FFI-4).
7. **Linux and macOS.** `std/os/posix`, `linux` and `macos` are imported from
   pinned sysroots in the toolchain build:
   - Linux: glibc 2.28 headers and kernel 4.18 UAPI, the baseline;
   - macOS: SDK with deployment target 11.0.

   They are bound through checked-in `bind.toml` files, and checked in as
   generated source.

### 7.10 Callbacks, `task.Enter` and the runtime

**Function-pointer types** are `extern "C" (A…) => R` (grammar amendment A2).
Values are:
- Zaken `extern "C" func` definitions, which have bodies (amendment A2);
- C function pointers.

Calling one is U3.

**`ffi.Callback`.** C APIs that take `(fn, void* ctx)` get trampolines, which
the safe generator emits per callback typedef. It knows the exact C signature,
so no variadic generics are needed (D-Q12):

```zaken
// generated per callback typedef: int (*)(void* ctx, int argc, char** argv, char** cols)
extern "C" func zkTrampExec(ctx: ?*change ffi.Void, argc: c_int, argv: ?[*]?[*:0]u8, cols: ?[*]?[*:0]u8): c_int {
    return unsafe "ffi.Callback context: ctx is the env of the live lambda passed with it" {
        ffi.Callback.Invoke[ExecFn](ctx, (f) => f(Row.FromRaw(argc, argv, cols)))
    }
}
```

There are two retention kinds:
- **`retain = "call"`**: C calls the callback only during the call (`qsort`,
  `sqlite3_exec`). The wrapper takes a borrowing `(A) => R` lambda. The
  context points at the lambda value in the caller's frame, so nothing is
  allocated (REQ-FFI-6).
- **Retained** (`retain = "<unregister fn>"`): the wrapper takes `take (A) => R`
  plus `in alloc`. The lambda is boxed so that its address is stable (Zaken
  values move), and an owned `Registration` is returned. Its `Drop` calls the
  unregister function and then frees the box (INV-FFI-13). A callback that may
  run on another thread (`threads = "any"` on the callback fact) requires the
  lambda type to be `Shareable`.

Plain C callbacks with no context argument (`atexit`) accept only Zaken
`extern "C" func` definitions, which capture nothing.

**Contract C10 (amendment A5 to 10-runtime §3.3, Tier 3).** A call from C into
a Zaken `extern "C"` function has two cases:

1. **On a runtime worker, inside a foreign call** (nested callback). The thread
   slot's worker word is set, and the FFI counter is odd.
   - The prologue increments the counter (it becomes even), and the epilogue
     increments it again (INV-FFI-11). This keeps the monitor from taking the
     slot while Zaken code runs.
   - The task's callback depth (a `TaskHeader` field) goes up by one.
   - A park while the depth is above zero behaves like `PinToThread` for the
     rest of that callback. The slot is handed to a spare, and the task resumes
     on this OS thread (INV-FFI-12). C frames, locks and TLS therefore stay on
     their thread.
   - If the monitor already took the slot during the foreign call, the worker
     has no slot and is in exactly this pinned state.
2. **On a foreign thread** (the worker word is null).
   - Code may compute, allocate, and call non-blocking Std.
   - A park, `scope`, `task.Local` or `CurrentTask` outside a task aborts with
     "blocking operation outside a task: wrap the callback body in
     task.Enter".
   - `task.Enter[T](f: () => T): T` handles this case:
     - it starts the runtime once if needed (the `staticlib`/`dylib` case);
     - it allocates a `TaskHeader` and `TaskRecord` from `mem.Heap`. They give
       the trace ring (C9), the cancellation flag and the scope stack, and they
       live on the foreign thread's own stack, whose guard is the OS's;
     - it registers the thread as a pinned worker without a slot, and runs `f`.
       Parks block the thread on its futex, and the task is never stolen;
     - on return, it joins and detaches.
   - `Enter` on a thread that already has a task calls `f` directly.
   - Panics abort.

**Thread-affine handles** (`affinity = "thread"`) are `local`. Their
constructor panics unless the current task is pinned (`PinToThread`, 10 §7.10).
In debug builds, every call checks the OS thread id.

**`errno` across callbacks.** A callback that makes its own extern calls
captures `errno` in its own frame (C4). The outer capture happens after the
outer foreign call returns, so the two do not interfere.

### 7.11 Exporting to C and library outputs

- **`export extern "C" func Name(…): R { … }`** emits `Name` unmangled with the
  C convention. `@link_name("…")` overrides the name.
- **The signature must be C-representable** (ZK0707). Allowed:
  - C scalars, the fixed-width integers, `f32`/`f64` and `bool`;
  - raw pointers and `?*T`;
  - `extern "C"` function types;
  - `@repr(C)`/`@repr(union)`/`@repr(transparent)` types whose fields are
    C-representable.

  Not allowed: views, `?T` other than pointers, `fails`, `in alloc`,
  generics, Zaken enums, lambdas and `any I`.
- **Representation attributes.**
  - `@repr(packed)` and `@repr(packed(n))` put fields at alignment
    `min(natural, n)`. A view of a field whose alignment exceeds the pack is
    rejected (ZK0703). Such fields are read and written by value, with
    unaligned loads and stores.
  - `@align(n)` (a power of two, ≤ 4096) raises the alignment of a type or a
    field.
  - `@repr(transparent)` requires exactly one non-zero-sized field.
- **`zaken c-header [--out include/pkg.h]`** emits:
  - `#pragma once`, `<stdint.h>`, `<stddef.h>` and `<stdbool.h>`;
  - an `extern "C"` guard for C++;
  - the types in topological order, ties broken by name;
  - opaque `typedef struct X X;` for exported non-C types used behind
    pointers;
  - prototypes with `///` docs;
  - nullability macros (`ZK_NULLABLE` → `_Nullable` under clang);
  - `static_assert(sizeof(T) == n)` per target under `#if` on the target
    macros.

  Mapping: `int`→`int64_t`, `usize`→`size_t`, `isize`→`ptrdiff_t`,
  `rune`→`uint32_t`, `[*:0]u8`→`const char *`, `*change T`→`T *`,
  `*T`→`const T *`. Exported integer constants become `enum { … }`. The output
  is deterministic and verified by INV-FFI-14.
- **`kind = "staticlib"`.** On ELF and Mach-O this produces `lib<name>.a`
  holding one relocatable object (`ld.lld -r`, then `llvm-objcopy
  --localize-hidden`). Only `export extern "C"` symbols stay global, so two
  Zaken staticlibs link into one C program. On Windows it produces
  `<name>.lib`, and two Zaken staticlibs in one image can collide on Std
  symbols (a documented limit; use `dylib`).
- **`kind = "dylib"`.** Every Zaken symbol is hidden except the exports:
  - ELF uses a version script, and the soname is `lib<name>.so.<major>`;
  - Mach-O uses an exported-symbols list, and the install name is
    `@rpath/lib<name>.dylib`;
  - Windows uses `/EXPORT` per symbol, plus a generated `.def` and an import
    library.

  Each Zaken image has its own copy of Std and its own runtime, which starts
  lazily on the first `task.Enter`.
- **Panics at the boundary abort** (INV-FFI-10). Zaken has no unwinding (D-Q7),
  so there is nothing to stop at the boundary. Unwinding through C frames is
  undefined behaviour in C, and C frames lack the cleanup a Zaken unwinder
  would need. Rust needed `extern "C-unwind"` and an abort shim to reach the
  same rule. Errors cross only as explicit status codes, by construction
  (ZK0707 forbids `fails`).

### 7.12 Linking

- **Requests.** `[native] link = [{ name, kind = "dynamic" | "static",
  path? }]`, `frameworks = [...]` (macOS) and `[link] libs` in `bind.toml`.
- **Search order:**
  1. declared package paths (`native/lib/<target>/`);
  2. `link_paths` from the root manifest. Absolute paths are allowed only
     there, and are hashed into the lock;
  3. system paths:
     - Linux: the multiarch directories, plus `/etc/ld.so.conf` parsed;
     - macOS: the SDK `usr/lib` (`.tbd`);
     - Windows: the `LIB` set derived from the detected MSVC and Windows SDK.

  A library that is not found is ZK0802 (the CG block). Its message lists the
  paths searched.
- **Windows is MSVC ABI only.**
  - Import libraries (`.lib`) for DLLs are linked by `lld-link`, and DLLs are
    loaded at run time.
  - **MinGW is rejected for 1.0.** Prebuilt Windows SDKs and libraries ship
    MSVC import libraries, and PDB/SEH tooling assumes MSVC. Mixing CRTs
    (msvcrt and ucrt) across a DLL boundary breaks `FILE*` and `malloc`
    ownership. A second ABI would also double the classifier and conformance
    matrix.
  - Pure Zaken programs need no SDK (§7.9).
  - C sources need the MSVC build tools and the Windows SDK, because UCRT
    headers include `vcruntime.h`. They are found through `vswhere` and the
    registry. A missing SDK is ZK0903, naming the component.
- **rpath and install names.** `zaken build` copies each non-system shared
  library it links into the output directory, next to the executable. It then
  sets:
  - `RUNPATH $ORIGIN` on Linux;
  - `@executable_path`/`@loader_path` with `@rpath` install names on macOS.

  Windows finds DLLs in the executable's directory. System libraries are never
  copied. So `zaken run` works with native libraries without
  `LD_LIBRARY_PATH`.
- **Link order** is deterministic:
  1. Zaken objects (09 §7.9);
  2. each package's native objects in reverse-topological dependency order,
     ties broken by package name;
  3. libraries in the same order;
  4. platform libraries.

  lld, mold and ld64.lld resolve archives without `--start-group`, so order
  matters only to choose between duplicate archive definitions. Two strong
  definitions are ZK0802.
- **LTO between C and Zaken.** In 1.0, release builds with `--lto thin`
  compile `[native]` C to ThinLTO bitcode with the bundled clang. Zaken
  partitions are emitted as bitcode too, and lld performs ThinLTO across
  both. This works because there is one LLVM release (INV-FFI-16). It is off
  by default (09 §7.6). Shim bitcode is inlined in every release build
  (§7.4).
- **Reproducibility.** `zaken.lock` records the hashes from INV-FFI-15. An SDK
  or system header update shows as a lock diff. `zaken lock --update-native`
  accepts it.

### 7.13 Unsafe operations and their obligations (D-80)

| ID | Operation | Obligations (stated by the reason) | Debug check (D-81) |
| --- | --- | --- | --- |
| U1 | Dereference a raw pointer: `p.Read()`, `p.Write(v)`, `p.f` | Non-null, aligned, points into a live allocation holding an initialized valid `T` (for reads); no live exclusive view of those bytes; the write's old value needs no drop or is dropped by hand | null, alignment |
| U2 | Pointer arithmetic: `p.Offset(n)`, `p.At(i)` | The result stays within the same allocation or one past its end; no overflow | `n·size` overflow; within the block when the debug heap knows it |
| U3 | Call an `unsafe func` or an `extern` function, directly or through an `extern "C"` function value | The callee's `/// Requires:` block or the C contract | per callee: `FromRawParts` (length ≥ 0, non-null when > 0, aligned, within the known heap block), `FromCStr` (sentinel found within the known block) |
| U4 | Read a `@repr(union)` field | The bytes form a valid value of that field's type | `bool`/`rune` validity |
| U5 | Access an `extern "C" var` | No data race (Zaken cannot see C's synchronization) | — |
| U6 | Bit reinterpretation `mem.Bits[T, U](x)` | Same size; the bits are a valid `U` | size, validity for `bool`, `rune`, enums |
| U7 | Assert `@shareable("reason")` on a type, or `@may_dangle` (Std only) | The type is safe to share across tasks / the `Drop` reads no views | — (the oracle's race detector and drop checks in tests) |

**Rules:**
- Everything else unsafe is an `unsafe func` in Std, reached through U3:
  - `MemCopy`, `RawMove` and `HeapOp`;
  - `mem.Uninit[T].AssumeInit`;
  - `str.FromRawParts`, `FromCStr` and `[]T.FromRawParts`;
  - `std/core/unchecked`.
- Pointer creation and casts are safe (§4.3).
- **`unsafe "reason" { … }`** is an expression (02 `UnsafeExpr`). An empty or
  filler reason is ZK0030 (SYN, D-66). The filler list is `unsafe`, `needed`,
  `ffi`, `fast`, `todo`, `trust me`, `safe` and `ok`, plus reasons under 12
  characters (kept from Buk).
- **`unsafe func`** (grammar amendment A2: `[ "unsafe" ]` before `func`) puts
  its obligations on every caller. Its body is **not** implicitly unsafe:
  each operation still needs a block. It must have a doc section:

  ```zaken
  /// Builds a slice from a pointer and a length.
  /// Requires:
  /// - `p` points to `n` initialized `T` values inside one live allocation
  /// - nothing writes them while the result lives
  export unsafe func FromRawParts[T](p: [*]T, n: int): []T from() { … }
  ```

  A missing or empty `Requires:` section is ZK0700. This is a doc section, not
  the `requires` clause, which stays for compile-time predicates (amendment
  A4 to D-80's wording).
- **S4 check.** A U1–U7 operation outside an `Unsafe` scope is ZK0701, naming
  the operation ID. `const` code cannot contain them (08 §7.3).
- **Views from raw memory** must state their owner. `FromRawPartsIn(p, n,
  owner)` and `FromCStrIn(p, owner)` return `from(owner)`, and generated code
  always uses the `In` forms. The bare forms give a view with no source, which
  can still be returned only through a declared `from(…)` (04 §4.10).

### 7.14 Oracle mode for unsafe code (D-81)

`zaken test --oracle` runs tests in `zaken_interp` with the Tree Borrows
provenance of 08 §4.2. Unsafe Zaken code is checked in full:
- out-of-bounds pointer arithmetic, use after free and double free;
- uninitialized reads and invalid values;
- aliasing violations of views made from raw pointers;
- protector violations;
- data races on raw memory (FastTrack);
- misaligned access.

**Foreign calls** (INV-FFI-18) run in this order:
1. **The built-in libc shim**: `memcpy`, `memmove`, `memset`, `memcmp`,
   `strlen`, `strnlen`, `strcmp`, `strncmp`, `strchr`, `strrchr`, `memchr`,
   `malloc`, `calloc`, `realloc`, `free` and `aligned_alloc` (all four on the
   emulated heap, with provenance), `qsort` and `bsearch` (calling back into
   interpreted trampolines), `abs`, `labs`, `getenv` (a fixed environment),
   `errno` access, `read`, `write`, `open`, `close`, `lseek`, `fstat`,
   `unlink` (the in-memory file system), `clock_gettime` and `nanosleep` (the
   fixed clock), `pthread_mutex_*` and `pthread_once`. On Windows:
   `ReadFile`, `WriteFile`, `CreateFileW`, `CloseHandle`, `GetLastError`,
   `SetLastError`, `HeapAlloc`, `HeapFree`, `GetProcessHeap`,
   `VirtualAlloc`, `VirtualFree`, `QueryPerformanceCounter`.
2. **User models.** A test file may declare
   `@oracle_shim("sqlite3_step") func Step(…) { … }`: Zaken code that models the
   C function for oracle runs only. It is excluded from native builds.
3. Otherwise the result is `Unsupported(symbol)`, and the test is reported as
   not oracle-checkable. That is information, not a pass.

Shims access memory **through the passed pointer's tag**, with the access the C
prototype implies: a write for a non-`const` pointee. Passing the pointer of a
look view to a C function that writes is therefore an `Aliasing` violation.
This is the common unsafe-FFI bug, and Miri cannot see it either, because Miri
cannot call C at all.

**What the oracle cannot check:**
- C code itself, or UB inside C;
- C-side aliasing or retention (C keeping a pointer after the call), except
  through user models;
- ABI mismatches, because the interpreter does not use the C ABI. Those are
  covered by INV-FFI-2 and INV-FFI-3;
- `static inline` shims and variadic shims, which are C;
- weak-memory effects (FAIL-INT-1);
- timing-dependent C behaviour.

These gaps are what the sanitizers (§7.15) and the debug ledger cover.

### 7.15 Sanitizers

`zaken build|test --sanitize=address,thread,undefined`:
- implies the LLVM backend at O1, because Cranelift cannot instrument;
- compiles `[native]` sources with the same `-fsanitize`;
- links the compiler-rt runtimes of the same release.

The runtime announces stack switches:
- under ASan, `__sanitizer_start_switch_fiber` and
  `__sanitizer_finish_switch_fiber`;
- under TSan, `__tsan_create_fiber`, `__tsan_switch_to_fiber` and
  `__tsan_destroy_fiber`.

Otherwise both report false positives on task stacks. ASan doubles the default
task stack reservation.

Support:
- ASan: all four targets;
- TSan: Linux and macOS (`thread` on Windows is ZK0903);
- UBSan: mostly useful for C code, because Zaken already traps overflow and
  bounds.

### 7.16 `zaken audit`

`zaken audit [--json] [--since <rev>] [pkg]` reads compiler facts (INV-FFI-9,
INV-FFI-19) and lists, per package:
- U1–U7 sites, with the reason, location, enclosing item and operation IDs;
- `unsafe func` declarations with their `Requires:` lines;
- `extern` declarations, with symbol and library;
- `@shareable` assertions with reasons, and `@may_dangle` sites (Std only;
  S3 rejects them elsewhere);
- `bind.toml` facts, each with its evidence, plus the number of generated
  `unsafe` blocks that depend on each fact;
- `[native]` inputs with hashes;
- whether the package is allowed by the root's `[unsafe] allow`.

The review point for a generated binding is therefore its `bind.toml` and
report, not hundreds of generated blocks. `--since` gives the diff that goes
into lock review. The JSON schema is `zaken.audit.v1`.

**`@shareable` auditing.** Every assertion needs U7's reason (ZK0030 applies),
and `audit` lists it. The oracle's race detector runs over the type's tests,
and a Tier 3 review is required in Std. **`@may_dangle`** is legal only in
toolchain Std packages (ZK0702 elsewhere). Each use is checked by the oracle's
drop-order runs (06 R23).

### 7.17 Rejected alternatives

| Alternative | Why rejected |
| --- | --- |
| libclang only | It lacks the CodeGen ABI records, `counted_by` on pointers, and parameter-scoped macro expansion for SAL. The C++ bridge is small and keeps Rust independent of clang's C++ API through the CDT |
| A hand-written C parser (old Zig) | MSVC extensions, macros and layouts would all be second implementations that drift from clang |
| Emitting Zaken from clang as text in the bridge | Mapping logic in C++ cannot be unit-tested in the Rust workspace; the pure `cimport` can be |
| `const assert` layout tests (bindgen's `#[test]` layout tests) | Thousands of evaluations; bindgen's tests run only when someone runs `cargo test` |
| Guessing ownership from names | Wrong guesses are wrong code (the Buk treaty rule) |
| Lazy, implicit runtime attach for callbacks | Hidden cost and behaviour; D-83 makes `task.Enter` explicit |
| Variadic calling convention in codegen | Four classifiers (AArch64 Apple puts variadic arguments on the stack) for a feature shims cover |
| MinGW on Windows | §7.12 |
| Aliases for `c_long` | §4.3 decision |

## 8. Failure modes

| ID | Class | What goes wrong | Detection | Response |
| --- | --- | --- | --- | --- |
| FAIL-FFI-1 | wrong code (prevented) | ABI mismatch between `abi::c` and clang | INV-FFI-3 at build; conformance suite | Fix the classifier (3 reviewers); the build fails until then, so no binary ships |
| FAIL-FFI-2 | wrong code (prevented) | Layout mismatch | INV-FFI-2 (ZK0706) | Fix `zaken_sema::layout` |
| FAIL-FFI-3 | wrong code | The bridge misreads clang (a wrong offset recorded, a bitfield misgrouped), so layouts agree with a wrong record | Round-trip INV-FFI-1 (generated C `offsetof` probes compiled by clang and compared with the CDT, on the `ffi/import/` corpus); golden tests | Bridge fix and regression; a second defect triggers a design amendment (00 §10) |
| FAIL-FFI-4 | false rejection | A header clang accepts but the bridge cannot map (exotic attributes, `_Atomic`, vector types) | Report entries; ZK0705 only for requested items | Skip with a report entry; never abort the whole import |
| FAIL-FFI-5 | wrong code | A wrong `bind.toml` fact: borrowed marked owned (double free), wrong length parameter, nullable marked non-null | Debug ledger (double free, unknown free); ASan with C built from source; oracle with user models; null debug checks on non-null results; the generated-fixture lattice (§10) for generator bugs | The fact is fixed in `bind.toml`; `audit` shows who asserted it |
| FAIL-FFI-6 | false rejection | A macro the importer cannot express | Report entry with its tokens and a proposed `bind.toml` type snippet | Hand-written `const` or function in the companion file |
| FAIL-FFI-7 | performance cliff | Huge headers re-imported on every build | `cimport.clang_runs` counter; REQ-FFI-1 | Closure-hash cache; a closure that changes on every build (generated headers) is reported |
| FAIL-FFI-8 | wrong code | Callback parks and resumes on another thread with C frames | INV-FFI-12 test | C10 pinned-nested rule |
| FAIL-FFI-9 | internal error | A foreign thread calls blocking Zaken code without `task.Enter` | Runtime abort with a message | By design; documented |
| FAIL-FFI-10 | wrong code | Stale cache: a shadowing header added | INV-FFI-5 misses in the key | Fix the recorded lookups |
| FAIL-FFI-11 | false rejection | Host cannot import a declared target's headers | ZK0705 naming the target | `--vendor` or restrict `targets` |
| FAIL-FFI-12 | wrong code | A foreign call blocks a slot | Monitor (10 §7.9) | `blocking`/`pool` facts; `task.Blocking` |
| FAIL-FFI-13 | internal error | Two Zaken staticlibs collide on Windows | Link error ZK0802 | Documented; use `dylib` |

## 9. Deliverables

| ID | Milestone | Deliverable | Acceptance criteria |
| --- | --- | --- | --- |
| DEL-FFI-M0-1 | M0 | Toolchain build bundles one LLVM release (clang, lld, compiler-rt); `ToolIdentity` | DEL-CG-M0-1's C hello world is compiled by the bundled clang |
| DEL-FFI-M2-1 | M2 | Parsing and typing of raw pointer types, `extern "C"` function types, `unsafe` blocks and `unsafe func`, `extern "C" var`, the C scalar builtins; `check::unsafe_ops` with U1–U7, ZK0700, ZK0701 | `unsafe/` corpus: each operation inside and outside a block; the interpreter refuses `extern` in `const` |
| DEL-FFI-M3-1 | M3 | `@repr(C/packed/union/transparent/opaque)`, `@align`, `@c_layout` checks in the layout function; ZK0703, ZK0706 | `codegen/layout` agrees with clang `sizeof`/`offsetof` probes on all targets |
| DEL-FFI-M4-1 | M4 | `extern` calls, raw pointers, `CStr`/`CString`/`FromCStr`/`ToCString`, manual `extern` declarations, `captures`, the C10 bracket half (INV-FFI-11) | `ffi/` corpus natively; INV-CG-9 |
| DEL-FFI-M4-2 | M4 | `zaken cc` and `[native]` C/`.s`/`.asm` actions; flag policy; lock hashes; dynamic and static linking with search, rpath and copies | REQ-FFI-4; a `[native]` C program with a shared library runs through `zaken run` on all three hosts; INV-FFI-15 |
| DEL-FFI-M4-3 | M4 | Debug unsafe checks (§7.13) | `unsafe/debug-checks` cases abort with the obligation; REQ-FFI-7 reported |
| DEL-FFI-M5-1 | M5 | Bridge and CDT; `cimport::raw`: the full §4.3 mapping, macros, `static inline` and variadic shims, names, per-target merge, cache; ABI record check | INV-FFI-1..5; REQ-FFI-1, -2, -3; `ffi/import/` goldens on all hosts |
| DEL-FFI-M5-2 | M5 | `bind.toml` v1, header-annotation facts including SAL, `cimport::safe`, the debug ledger, `report.json` suggestions | The three examples (REQ-FFI-10); INV-FFI-6..8; REQ-FFI-12 |
| DEL-FFI-M5-3 | M5 | Callbacks: `extern "C"` function types and definitions, `ffi.Callback`, both retention kinds, `task.Enter`, contract C10 | INV-FFI-11..13; REQ-FFI-6; `ffi/callback/` including park-in-callback and foreign-thread entry |
| DEL-FFI-M5-4 | M5 | `export extern "C"`, `c-header` | INV-FFI-14; a C program calls the exports |
| DEL-FFI-M6-1 | M6 | `winmd-gen`, `std/os/windows` (raw, safe, COM vtables, `com.Ptr`), generated import libraries; Linux and macOS SDK bindings | REQ-FFI-14; Std's Windows layer uses only generated bindings; pure Zaken links without the Windows SDK |
| DEL-FFI-M6-2 | M6 | Sanitizers with fiber annotations | `--sanitize=address` runs the corpus clean on all hosts; `thread` on Linux and macOS |
| DEL-FFI-M6-3 | M6 | Oracle libc shim, `@oracle_shim`, tagged foreign accesses | INV-FFI-18; REQ-FFI-8; seeded `oracle/seeded/ffi-*` cases detected |
| DEL-FFI-M6-4 | M6 | `staticlib` and `dylib` outputs, visibility, soname and install names; ThinLTO across C and Zaken | REQ-FFI-11; a release `--lto thin` build inlines a C function into Zaken code (IR check) |
| DEL-FFI-M6-5 | M6 | `zaken audit` v1 | INV-FFI-19; REQ-FFI-13 |
| DEL-FFI-M7-1 | M7 | Frozen schemas: `zaken.bind.v1`, `zaken.cdt.v1`, `zaken.audit.v1`, the cimport report; the C ABI statement (DEL-CG-M7-1) | `api diff`-style schema check; documentation generated |

## 10. Tests

- **Corpus families** (amendment A10 to 13-testing §7.2):
  - `ffi/` (CG, RT): existing;
  - `ffi/import/<header>/<target>/` (golden raw, safe and report output for
    about 40 fixture headers: every §4.3 row, macros, bitfields, anonymous
    members, flags, variadics, `static inline`, SAL, nullability,
    `counted_by`, name collisions);
  - `ffi/bind/` (each fact kind, plus negative cases for ZK0704);
  - `ffi/callback/`, `ffi/export/`, `ffi/link/` and `ffi/ledger/`;
  - `ffi/examples/` (the three examples, plus zstd);
  - `unsafe/` (U1–U7 inside and outside blocks, ZK0030, ZK0700–ZK0702, and
    the debug checks);
  - `oracle/seeded/ffi-*` (at least 12 seeds: a write through a look
    pointer, use after free through a CString, out-of-bounds `Offset`, an
    invalid union read, an invalid `mem.Bits`, and a race through
    `extern var`).
- **Generated-fixture lattice (TEST-LF).** Axes:
  - pointer shape × nullability × direction × ownership × error convention;
  - × callback retention × thread policy.

  For each cell, the generator writes a C fixture function that **records the
  protocol it observes**: buffer lengths, frees, the thread, callback counts.
  It also writes its header, `bind.toml` and a Zaken test. The C side asserts
  the protocol (free called once, length equals the view's length). This
  catches generator bugs that the oracle cannot see.
- **Round trips:**
  - raw → `c-header` → bridge (INV-FFI-1, INV-FFI-14);
  - clang `offsetof` probes against the CDT (FAIL-FFI-3).
- **ABI conformance** (09 §10), with the record check enabled, plus a test
  that seeds a classifier mutation and expects the INV-FFI-3 failure.
- **Benchmarks:**
  - E0 with `[native]` and cimport (0 clang runs);
  - E7 (an option not read by native actions reruns none);
  - E8 (a dependency bump re-imports only changed closures);
  - E6 for raw modules (REQ-FFI-3);
  - REQ-FFI-1, -2, -5, -6.
- **Oracle:** Std's `std/ffi` and `std/os` tests under `--oracle` with the libc
  shim.

## 11. Review checklist

1. Does the change name its `DEL`, `INV` and `REQ` IDs?
2. Does any raw mapping apply a fact or rename (INV-FFI-1)?
3. Does every new generated `unsafe` block cite a fact with evidence (INV-FFI-6,
   -20)?
4. Can any new fact be inferred from a name? Then it may only be a suggestion.
5. Are all new inputs of the bridge or `cc` in the action key, including
   negative lookups (INV-FFI-5)?
6. Is output order source order or sorted, and free of paths and times
   (INV-FFI-4)?
7. Does a change near callbacks keep the counter balanced and the no-migration
   rule (INV-FFI-11, -12)? Is it signed off as a C10 change (Tier 3)?
8. Does a new unsafe operation fit U1–U7? If not, it is an amendment of D-80.
   Otherwise it is an `unsafe func` with `Requires:`.
9. Are intrinsic, lang item, keyword and diagnostic budgets untouched
   (INV-FFI-21)?
10. Do the safe modules have identical interfaces on every target (INV-FFI-8)?
11. Are the oracle shims' access modes the prototype's constness (§7.14)?

## 12. Open items

None open (D-89). Items closed here, recorded for the amendments:
1. **Closed: variadics.** The assignment listed variadic functions in the
   mapping, but 09 §1 and 02 §4.4 exclude variadic `extern` declarations.
   Resolved without reopening either: raw variadics are report entries, and
   calls go through declared fixed-arity C shims (§7.4). Codegen gains no
   variadic convention.
2. **Closed: header import ownership.** 08 §7.12 describes `zaken-cimport` as
   one libclang tool producing text. Here it is split:
   - the clang work is a bridge action owned by `zaken_driver::cc`;
   - the mapping is the pure `zaken_sema::cimport`.

   The output is still text and still the INV-INT-9 exception (amendment A11).
3. **Closed: unsafe pointer casts.** 05 §4.8.3 marks `PtrCast`, `PtrToInt`,
   `IntToPtr` and `RawAddr` as unsafe-scope only. D-80's closed list does not
   include them, so they are safe operations (amendment A6).
4. **Closed: diagnostics.** The ZK0700–ZK0749 block (budget 8) is owned by FFI
   (amendment A12):
   - ZK0700: `unsafe func` without `Requires:`;
   - ZK0701: unsafe operation outside `unsafe`;
   - ZK0702: `@may_dangle` outside Std;
   - ZK0703: an invalid `@repr` or packed-field view;
   - ZK0704: a `bind.toml` fact error, a missing fact or a collision;
   - ZK0705: a header import failure;
   - ZK0706: a layout or ABI mismatch;
   - ZK0707: a non-C-representable extern or export signature.

   Library-not-found and duplicate symbols use ZK0802 in the CG block.
