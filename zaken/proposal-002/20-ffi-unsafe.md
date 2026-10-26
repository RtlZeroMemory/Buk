# 20. C interop and unsafe code

**Status: Zaken proposal.** Nothing here is implemented, and no claim is a
measurement. The engineering specification is
[design/15-ffi-unsafe](design/15-ffi-unsafe.md). The binding decisions are
D-77 to D-85 in [17-open-questions](17-open-questions.md).

The owner's goal: binding a C library should be easy and the result should be
safe, and unsafe code should be easier to audit than in Rust or Zig. Zaken
puts three ideas together:
1. **The toolchain is the C compiler.** Clang from the same LLVM release
   compiles `[native]` C and reads headers, so nothing needs to be installed
   on Linux or macOS beyond the SDK headers.
2. **Two generated modules per header.** The **raw** module is exact, and every
   struct layout and every call's ABI classification is checked against clang
   on each build. The **safe** module is generated from ownership facts in
   `bind.toml` and from annotations already in the header. It contains views,
   owned handles, `?T` and error sets.
3. **Unsafe code is a closed list of seven operations.** Each carries a stated
   reason. Debug builds check what they can, and `zaken test --oracle` is a
   built-in Miri that also checks how Zaken code hands memory to C.

`bind.toml` descends from Buk's FFI *treaties* (`language/ffi-treaties.md`). We
keep Buk's central rule: a missing fact blocks the safe wrapper and leaves the
raw binding available. Names produce suggestions, never facts. We drop the
treaty's large relation vocabulary and its signed authority receipts.

## 20.1 What it is like to use

Binding sqlite takes one manifest entry and one fact file:

```toml
# zaken.toml
[[native.cimport]]
headers = ["vendor/sqlite3.h"]
bind    = "bind/sqlite3.toml"
[native]
c_sources = ["vendor/sqlite3.c"]          # compiled by the bundled clang
```

```toml
# bind/sqlite3.toml (excerpt; the full file is in design/15 §4.2)
[type.sqlite3_stmt]
name   = "Statement"
handle = { free = "sqlite3_finalize", free_result = "ignore" }
[fn.sqlite3_step]
errors  = "Code"
returns = { map = { SQLITE_ROW = "true", SQLITE_DONE = "false" } }
[fn.sqlite3_column_text]
returns = { cstr = true, borrows = "self", nullable = true }
invalidated_by = ["sqlite3_step", "sqlite3_reset"]
```

```zaken
// Zaken proposal — user code against the generated safe module
let db = try sqlite.Database.Open("app.db", .ReadWrite)
var (stmt, _) = try db.Prepare("select name from users")
var s = stmt!
for try s.Step() {
    let name = s.ColumnText(0) ?? ""
    io.Print($"{name}\n")
}
```

What the facts bought:
- **Ownership on every outcome.** `Open` closes the handle that sqlite returns
  even on failure (`on_failure = "owned"`).
- **Invalidation.** `ColumnText` returns a view of the statement. `Step` takes
  `change self`, so keeping `name` across the next `Step` is a borrow error.
  This is sqlite's real rule ("valid until the next step"), enforced with no
  lifetime syntax.
- **Error sets.** `SqliteError` is an enum generated from the `SQLITE_*`
  codes, with an `Other(code)` case for codes the header does not list.
- **Drop.** Statements finalize on drop.

Both generated modules are readable files under `.zaken/gen`. Each declaration
has an origin comment, and each `unsafe` block names the fact it relies on.

## 20.2 Side by side: the raw boundary

**C header (libc):** `ssize_t read(int fd, void *buf, size_t n);`

| Rust (`libc` + hand wrapper) | Zig | Zaken |
| --- | --- | --- |
| `extern "C" { fn read(fd: c_int, buf: *mut c_void, n: size_t) -> ssize_t; }` | `const c = @cImport(@cInclude("unistd.h"));` | `extern "C" func read(fd: c_int, buf: ?*change ffi.Void, n: usize): isize captures errno` (generated) |
| `let n = unsafe { read(fd, buf.as_mut_ptr().cast(), buf.len()) }; if n < 0 { return Err(io::Error::last_os_error()) }` | `const n = c.read(fd, buf.ptr, buf.len); if (n < 0) return error.ReadFailed;` (errno read separately) | `let n = try f.Read(change buf[..])` (generated wrapper, `fails io.IoError`) |

In Zaken, `errno` is read inside the call, before the task can move to another
OS thread. Rust's `last_os_error()` has the same need. Zig leaves it to the
caller.

**Win32 with SAL:**

```c
BOOL ReadFile(_In_ HANDLE h, _Out_writes_bytes_to_(n, *read) LPVOID buf, _In_ DWORD n,
              _Out_opt_ LPDWORD read, _Inout_opt_ LPOVERLAPPED ov);
```

| windows-rs | Zaken |
| --- | --- |
| `unsafe { ReadFile(h, Some(&mut buf), Some(&mut read), None) }?` | `let n = try h.ReadFile(change buf[..])` |

SAL alone gave the view and the returned count. One fact, the error
convention, made the wrapper safe to call. In `std/os/windows` the same facts
come from Microsoft's win32metadata, as in windows-rs.

## 20.3 Side by side: callbacks

```zaken
// Zaken proposal: a callback used only during the call borrows; nothing is allocated
var hits = 0
try db.Exec("select * from t", (row) => { hits += 1; .Continue })     // a change (A) => R lambda
// a retained callback is owned and returns a registration whose Drop unregisters
let reg = watcher.OnEvent(take (e) => log.Info($"{e}"), in alloc)
```

Rust needs an `extern "C" fn` trampoline written by hand, a `Box::into_raw`
context and a manual `from_raw` in the unregister path. Zig needs a context
pointer and an `@ptrCast` in the callback. Zaken generates the trampoline from
the callback's C typedef. A borrowed lambda costs nothing, and a retained one
is tied to a handle that unregisters it.

A callback that arrives on a C thread wraps its body in `task.Enter`. A callback
that blocks inside a nested call stays on its OS thread, so C locks and TLS
stay valid.

## 20.4 Unsafe code

The seven unsafe operations are:
- U1: dereferencing a raw pointer;
- U2: pointer arithmetic;
- U3: calling an `unsafe func` or `extern` function;
- U4: reading a union field;
- U5: accessing an `extern var`;
- U6: `mem.Bits`;
- U7: `@shareable` and `@may_dangle`.

Everything else (unchecked arithmetic, `FromRawParts`, `AssumeInit`) is an
`unsafe func` in Std with a `/// Requires:` block. Creating and casting
pointers is safe.

```zaken
export func CStrView(p: [*:0]u8, owner: CBuffer): str from(owner) {
    return unsafe "p points into owner's NUL-terminated allocation, valid while owner lives" {
        str.FromCStrIn(p, owner)          // debug: null, alignment, sentinel inside the known block
    }
}
```

| | Rust | Zig | Zaken |
| --- | --- | --- | --- |
| Marking | `unsafe {}`; `// SAFETY:` by convention | none (no unsafe) | `unsafe "reason" {}`; an empty or filler reason is an error (ZK0030) |
| Unsafe function bodies | not implicitly unsafe in edition 2024 | — | not implicitly unsafe; `Requires:` mandatory (ZK0700) |
| Runtime checks | `ub_checks` in debug (some preconditions) | safety checks in Debug/ReleaseSafe | debug checks on null, alignment, sentinel, slice length within known heap blocks |
| UB finder | Miri: no FFI at all | none | oracle: Tree Borrows plus a libc shim, user `@oracle_shim` models, and tagged foreign accesses (a write through a look pointer is caught) |
| Audit | `cargo-geiger`, `cargo-vet` (external) | — | `zaken audit` from compiler facts, including every `bind.toml` fact and native input hash |

## 20.5 Rust and Zig, row by row

| Feature | Rust | Zig | Zaken | Verdict |
| --- | --- | --- | --- | --- |
| Header import | bindgen (build.rs, libclang, separate tool) | `@cImport`/translate-c, built in | built in, two modules, cached by include closure | Zaken ≈ Zig on convenience, ahead on output quality |
| Safe wrappers | hand-written (`*-sys` plus a wrapper crate) | hand-written | generated from facts and annotations | **Zaken** |
| Layout verification | bindgen layout tests, only if someone runs `cargo test` | none | `@c_layout` checked on every build | **Zaken** |
| ABI verification | none | none | clang's ABI record checked against the classifier for every used function | **Zaken** |
| Macros | constants; function-like macros dropped | best-effort `inline fn` with `anytype` | constants; typed function-like macros when types are known; a report entry otherwise | Zig wider, Zaken stricter |
| `static inline` | needs `bindgen --wrap-static-fns` | translated to Zig | C shim, inlined in release | tie |
| Variadic calls | direct | direct | fixed-arity shims declared in `bind.toml` | **Rust, Zig** |
| C compiler | `cc` crate drives the system compiler | `zig cc`, cross-capable | `zaken cc`, host only | **Zig** |
| Cross-compiling C | via toolchains | built in (bundled libc) | not in 1.0 (D-85) | **Zig** |
| Windows without Visual Studio | GNU target needs MinGW | bundled MinGW | pure Zaken: yes; C sources: MSVC needed | **Zig** |
| Pointer types | `*const`/`*mut`, `NonNull` | `*T`, `[*]T`, `[*:0]T`, `?*T`, `[*c]T` | Zig's set (no `[*c]`), mutability explicit | Zaken ≈ Zig |
| `c_long` portability | type alias: compiles on Linux, fails on Windows | distinct type | distinct builtin type | Zig = Zaken |
| Export to C | `extern "C"` plus cbindgen (external) | `export` plus emitted header | `export extern "C"` plus `zaken c-header`, round-trip verified | Zaken ≈ Zig |
| Panics at the boundary | abort since 1.81, `C-unwind` opt-in | no unwinding | no unwinding anywhere | tie with Zig |
| Callbacks | manual trampolines | manual context casts | generated trampolines, borrowed or owned lambdas | **Zaken** |
| Threads and runtime | OS threads; async runtimes need care | OS threads | stackful tasks; C10 pins tasks with C frames; `task.Enter` | Zaken (more machinery, fewer foot-guns) |
| UB detection | Miri (no FFI) plus sanitizers | safety modes plus sanitizers | oracle with FFI shims plus sanitizers aware of task stacks | **Zaken** |
| C++ | cxx and autocxx | via C | via C (D-85) | **Rust** |
| Inline asm | `asm!` | `asm` | `.s`/`.asm` files only (D-85) | **Rust, Zig** |
| COM and WinRT | windows-rs, full projections | manual | vtable structs plus `com.Ptr` in 1.0 | **Rust** |

## 20.6 What Rust or Zig still do better

- **Zig cross-compiles C to any target** with bundled libcs, and builds C on
  Windows with no Visual Studio. Zaken uses the host SDK, needs MSVC for C on
  Windows, and asks for vendored generated bindings when a host cannot read a
  target's system headers.
- **Variadic C functions** are called directly in Rust and Zig. Zaken needs a
  declared arity per call shape.
- **Zig translates more macros**, using `anytype`. Zaken refuses untyped
  function-like macros rather than guess.
- **Rust has inline assembly, C++ bridges (cxx) and COM projections**
  (windows-rs). Zaken 1.0 has none.
- **Toolchain size.** Bundling clang costs about 100 MB (U). Rust does not
  pay this, because it uses the system compiler.
- **Maturity.** bindgen and translate-c have years of edge cases behind them.
  Zaken's importer will meet exotic headers that it reports as skipped.
- **Facts can be wrong.** A wrong `bind.toml` fact produces wrong code. These
  are caught, not prevented, by the debug handle ledger, sanitizers, the
  oracle with user models, and the generated-fixture lattice. `zaken audit`
  makes every fact reviewable.
