# 20. C interop and unsafe code

**Status: Zaken proposal.** Nothing here is implemented, and no claim is a measurement. The engineering specification
is [design/15-ffi-unsafe](design/15-ffi-unsafe.md). The binding decisions are D-77 to D-85, D-91, D-98 and D-230 to
D-243 in [17-open-questions](17-open-questions.md).

The owner's goal: binding a C library should be easy, the result should be safe to call, and unsafe code should be
easier to audit than in Rust or Zig. Zaken puts three ideas together:
1. **The toolchain is the C compiler.** Clang from the same LLVM release compiles `[native]` C and reads headers, so
   nothing needs to be installed on Linux or macOS beyond the SDK headers.
2. **Two generated modules per header.** The **raw** module is exact: every struct layout and every call's ABI
   classification is checked against clang on each build. The **safe** module is generated from written facts in
   `bind.toml` and from annotations in the header. It contains views, owned handles, `?T` and error sets. Its safety
   is conditional, and §20.7 says on what.
3. **Unsafe code is a closed list of seven operations**, each with a stated reason, checked by audit, targeted debug
   checks, the oracle and sanitizers together (§20.4).

`bind.toml` descends from Buk's FFI *treaties* (`F:\Buk\language\ffi-treaties.md`). It keeps Buk's central rule: a
missing fact blocks the safe wrapper and leaves the raw binding available, and names produce suggestions, never
facts. It drops the treaty's signed authority receipts and its general relation vocabulary, but keeps every protocol
fact a sound wrapper needs: ownership on every outcome, borrowed results, parents, threading, and callback retention,
concurrency, reentrancy and teardown. An earlier draft dropped those, and the review showed it generating
memory-unsafe wrappers (MW-1 to MW-3); design/15 §4.3 maps every treaty fact to its Zaken counterpart.

## 20.1 What it is like to use

Binding sqlite takes one manifest entry and one fact file:

```toml
# zaken.toml
[[native.cimport]]
headers = ["vendor/sqlite3.h"]
bind    = "bind/sqlite3.toml"
```

```toml
# bind/sqlite3.toml (excerpt; the full file is in design/15 §4.2)
[link]
sources = ["vendor/sqlite3.c"]                 # compiled by the bundled clang
c_flags = ["-DSQLITE_THREADSAFE=2"]
[type.sqlite3_stmt]
name    = "Statement"
handle  = { free = "sqlite3_finalize", free_result = "ignore" }
threads = "movable"                            # any thread, one at a time
[fn.sqlite3_prepare_v2]
name      = "Database.Prepare"
preserves = true                               # preparing invalidates nothing borrowed
params.ppStmt = { out = true, owned = true, nullable = true, parent = "self" }
[fn.sqlite3_column_text]
preserves = true
returns   = { cstr = true, utf8 = true, borrows = "self", len = "sqlite3_column_bytes(self, iCol)", nullable = true }
[fn.sqlite3_column_int64]                      # no `preserves`: sqlite may convert the value and invalidate text
name = "Statement.ColumnInt"
```

```zaken
// corpus: accept
// user code against the generated safe module
func ListUsers(path: ffi.CStr) fails sqlite.SqliteError {
    let db = try sqlite.Database.Open(path, .ReadWrite)
    var s = (try db.Prepare("select name from users"))!
    for try s.Step() {
        let name = s.ColumnText(0) ?? ""
        io.Print($"{name}\n")
    }
}
```

What the facts bought:
- **Ownership on every outcome.** `Open` closes the handle that sqlite returns even on failure (`on_failure = "owned"`).
- **Invalidation, conservatively.** A type that lends views of itself takes `change self` in every method that lacks
  `preserves`. So `Step` and `ColumnInt` take `change self` and `ColumnText` takes `look self`. Keeping `name` across
  the next `Step` is a borrow error, and so is this program, because sqlite allows `column_int64` to convert the value
  and invalidate the text (MW-1):

  ```zaken
  // corpus: reject ZK0120
  func FirstUser(db: sqlite.Database) fails sqlite.SqliteError {
      var s = (try db.Prepare("select name, age from users"))!
      if try s.Step() {
          let name = s.ColumnText(0)!
          let n = s.ColumnInt(1)            // change self while name borrows s
          io.Print($"{name} {n}\n")
      }
  }
  ```

  Reading the integer first, or copying the text into a `String`, is accepted. No lifetime syntax is involved.
- **Parents.** `parent = "self"` makes a `Statement` a view of its `Database`, so a statement that outlives its
  database is rejected (MW-3, ZK0121), and the statement is always finalized first. The cost: a statement cannot live
  in an owned struct, as in Rust, where `rusqlite::Statement` borrows its connection.
- **Threads.** `movable` means any thread, one at a time. The handle is `local`, which moves between OS threads with
  its task; `ffi.Transfer` hands it to another task.
- **Error sets.** `SqliteError` is an enum generated from the `SQLITE_*` codes, with an `Other(code)` case.

Both generated modules are readable files under `.zaken/gen`. Each declaration has an origin comment, each `unsafe`
block names the facts it relies on, and `zaken audit` lists every fact with the number of blocks that depend on it.

## 20.2 Side by side: the raw boundary

**C header (libc):** `ssize_t read(int fd, void *buf, size_t n);`

| Rust (`libc` + hand wrapper) | Zig | Zaken |
| --- | --- | --- |
| `extern "C" { fn read(fd: c_int, buf: *mut c_void, n: size_t) -> ssize_t; }` | `const c = @cImport(@cInclude("unistd.h"));` | `extern "C" func read(fd: c_int, buf: ?*change ffi.Void, n: usize): isize captures errno` (generated) |
| `let n = unsafe { read(fd, buf.as_mut_ptr().cast(), buf.len()) }; if n < 0 { return Err(io::Error::last_os_error()) }` | `const n = c.read(fd, buf.ptr, buf.len); if (n < 0) return error.ReadFailed;` (errno read separately) | `let n = try f.Read(change buf[..])` (generated wrapper, `fails io.IoError`) |

In Zaken, `errno` is read inside the call, before the task can move to another OS thread. Rust's `last_os_error()`
has the same need; Zig leaves it to the caller. The descriptor is a `[handle.File]` named on each parameter by
`type = "File"`; the binding never guesses from a parameter called `fd`.

**Win32 with SAL:**

```c
BOOL ReadFile(_In_ HANDLE h, _Out_writes_bytes_to_(n, *read) LPVOID buf, _In_ DWORD n,
              _Out_opt_ LPDWORD read, _Inout_opt_ LPOVERLAPPED ov);
```

| windows-rs | Zaken |
| --- | --- |
| `unsafe { ReadFile(h, Some(&mut buf), Some(&mut read), None) }?` | `let n = try h.ReadFile(change buf[..])` |

SAL gave the view and the returned count. The error convention and the threading contract are the facts `bind.toml`
adds. In `std/os/windows` the annotations come from Microsoft's win32metadata, as in windows-rs.

Nothing on the boundary needs a heap: views accept slices of stack arrays (`u8[4096]{}`), string literals are encoded
as `ffi.CStr` at compile time, `s.ToCStrIn(change buf)` writes a C string into a caller buffer, and a callback used
only during a call allocates nothing (D-96).

## 20.3 Side by side: callbacks

```zaken
// corpus: accept
func CountRows(db: sqlite.Database, zk: zkcb.Loop, in alloc) fails sqlite.SqliteError {
    var hits = 0
    try db.Exec("select * from t", (row) => { hits += 1; .Continue })   // used only during the call: nothing allocated
    io.Print($"{hits} rows\n")
    let reg = zk.Watch(take (e) => task.Enter(() => io.Print($"event {e}\n")), in alloc)   // retained, on C threads
    zk.Fire(1)
}   // reg is dropped here: unregister, then free when no thread is inside the callback
```

Rust needs an `extern "C" fn` trampoline written by hand, a `Box::into_raw` context and a manual `from_raw` in the
unregister path. Zig needs a context pointer and an `@ptrCast` in the callback. Zaken generates the trampoline from
the callback's C typedef, and the facts decide what the lambda may be:
- **Retention and cardinality.** `retain = "call"` borrows the lambda for the call; `once` boxes it until its one
  invocation; an unregister function boxes it until the registration is dropped.
- **Thread and concurrency.** `thread = "any"` requires a non-`local` lambda; `concurrent = true` requires a
  non-mutating one.
- **Reentrancy.** Without `reentrant = true`, the registering method takes `change self`, so the lambda cannot reach
  the receiver.
- **Teardown** (`quiescence`). With `waits`, the unregister function returns only after every running invocation has
  returned, and the box is freed then. With `none`, C may still be inside, or about to enter, the callback when it
  returns, so the context is a lease on a slot in a table whose memory is never freed. The last thread out frees the
  box, and a late entry finds the slot retired and touches nothing. An earlier draft freed the box straight after
  unregistering, which is a use after free when a C thread is inside the trampoline (MW-2); design/15 §7.10.4 walks
  the case through both modes.

A callback that arrives on a C thread wraps anything that blocks in `task.Enter`, which puts its task record on that
thread's stack. A callback that parks inside a nested foreign call stays on its OS thread, so C locks and TLS stay
valid.

## 20.4 Unsafe code

The seven unsafe operations are:
- U1: dereferencing a raw pointer;
- U2: pointer arithmetic;
- U3: calling an `unsafe func` or `extern` function;
- U4: reading a union field;
- U5: accessing an `extern "C" var` (D-80's "static var"; Zaken has no mutable `static`, D-237);
- U6: `mem.Bits`;
- U7: `@shareable`, `@may_dangle` and `@trusted("reason") extend T: mem.Allocator` (D-212).

Everything else (unchecked arithmetic, `FromRawParts`, `AssumeInit`) is an `unsafe func` in Std with a `/// Requires:`
section. Creating and casting pointers is safe.

```zaken
// corpus: accept
export func CStrView(p: u8[*:0], owner: ffi.CBytes): str from(owner) {
    return unsafe "p points into owner's NUL-terminated C allocation, which lives as long as owner" {
        str.FromCStrIn(p, owner)          // debug: null, alignment, sentinel inside the known block
    }
}
```

**How unsafe code is checked.** No single mechanism makes Zaken's unsafe code "checkable"; four do it together:
1. **Audit.** `zaken audit` lists every site with its reason and operation, from the one table the compiler uses.
2. **Targeted runtime checks** in debug and test builds: null, alignment, bounds within known heap blocks, sentinels,
   `bool` and `rune` validity. **U5 and U7 have none**: "no data race with C" and "safe to share" cannot be checked at
   one site.
3. **The oracle** (`zaken test --oracle`) for undefined behaviour in Zaken code, races on U7 types included.
4. **Sanitizers** for C code and for U5.

| | Rust | Zig | Zaken |
| --- | --- | --- | --- |
| Marking | `unsafe {}`; `// SAFETY:` by convention | none (no unsafe) | `unsafe "reason" {}`; an empty or filler reason is an error (ZK0030) |
| Unsafe function bodies | not implicitly unsafe in edition 2024 | — | not implicitly unsafe; `Requires:` mandatory (ZK0700) |
| Runtime checks | `ub_checks` in debug (some preconditions) | safety checks in Debug/ReleaseSafe | debug checks for U1–U4 and U6; none for U5 and U7 |
| UB finder | Miri: emulates a set of libc and Windows functions with provenance-checking shims; an experimental mode calls native libraries unchecked | none | the oracle: the same model (Tree Borrows, emulated libc and Win32 shims that check provenance), plus models users write in Zaken (`@oracle_shim`) |
| Audit | `cargo-geiger`, `cargo-vet` (external) | — | `zaken audit` from compiler facts, including every `bind.toml` fact and native input hash |

## 20.5 Rust and Zig, row by row

| Feature | Rust | Zig | Zaken | Verdict |
| --- | --- | --- | --- | --- |
| Header import | bindgen (build.rs, libclang, separate tool) | `@cImport`/translate-c, built in | built in, two modules, cached by include closure | Zaken ≈ Zig on convenience, ahead on output quality |
| Safe wrappers | hand-written (`*-sys` plus a wrapper crate) | hand-written | generated from protocol facts; safe when the facts are true (§20.7) | **Zaken**, once the M4 fixtures pass |
| Layout verification | bindgen layout tests, only if someone runs `cargo test` | none | `@c_layout` checked on every build | **Zaken** |
| ABI verification | none | none | clang's ABI record checked against the classifier for every used function | **Zaken** |
| Unimportable types | skipped or approximated | approximated | dependents skipped with one diagnostic naming the root; pointers kept opaque | Zaken stricter |
| Macros | constants; function-like macros dropped | best-effort `inline fn` with `anytype` | constants; typed function-like macros when types are known; a report entry otherwise | Zig wider, Zaken stricter |
| `static inline` | needs `bindgen --wrap-static-fns` | translated to Zig | C shim, one definition, inlined in release | tie |
| Variadic calls | direct | direct | fixed-arity shims; `printf`-family raw-only | **Rust, Zig** |
| C compiler | `cc` crate drives the system compiler | `zig cc`, cross-capable | `zaken cc`, host only | **Zig** |
| Cross-compiling C | via toolchains | built in (bundled libc) | not in 1.0 (D-85) | **Zig** |
| Windows without Visual Studio | GNU target needs MinGW | bundled MinGW | pure Zaken: yes; C sources: MSVC needed | **Zig** |
| Pointer types | `*const`/`*mut`, `NonNull` | `*T`, `[*]T`, `[*:0]T`, `?*T`, `[*c]T` | `*T`, `T[*]`, `T[*:0]`, `?*T` with `change` for mutability; no C pointer | Zaken ≈ Zig |
| `c_long` portability | type alias: compiles on Linux, fails on Windows | distinct type | distinct builtin type | Zig = Zaken |
| Export to C | `extern "C"` plus cbindgen (external) | `export` plus emitted header | `export extern "C"`, exported handles, typed constants, `zaken c-header` round-trip verified | Zaken ≈ Zig |
| Panics at the boundary | abort since 1.81, `C-unwind` opt-in | no unwinding | no unwinding anywhere | tie with Zig |
| Callbacks | manual trampolines | manual context casts | generated trampolines; declared thread, concurrency, reentrancy and teardown | **Zaken** |
| Threads and runtime | OS threads; async runtimes need care | OS threads | stackful tasks; C10 pins tasks with C frames; `task.Enter` | Zaken (more machinery, fewer foot-guns) |
| Native libraries at run time | manual | manual | the copied dependency closure with rpath; a built-in `pkg-config` reader | **Zaken** |
| UB detection | Miri plus sanitizers | safety modes plus sanitizers | the oracle plus sanitizers aware of task stacks | ≈ Rust |
| C++ | cxx and autocxx | via C | via C (D-85) | **Rust** |
| Inline asm | `asm!` | `asm` | `.s`/`.asm` files only (D-85) | **Rust, Zig** |
| COM and WinRT | windows-rs, full projections | manual | vtable structs plus `com.Ptr` in 1.0 | **Rust** |

## 20.6 What Rust or Zig still do better

- **Zig cross-compiles C to any target** with bundled libcs, and builds C on Windows with no Visual Studio.
- **Variadic C functions** are called directly in Rust and Zig. Zaken needs a declared arity per call shape, and
  binds format-string functions only in the raw layer.
- **Zig translates more macros**, using `anytype`. Zaken refuses untyped function-like macros rather than guess.
- **Rust has inline assembly, C++ bridges (cxx) and COM projections** (windows-rs). Zaken 1.0 has none.
- **Some protocols stay raw in Zaken 1.0**: a statement kept alive with its connection in one owned struct (Rust has
  crates for that), teardown by a final callback (`uv_close`), and libraries that forbid any call from a callback.
- **Toolchain size.** Bundling clang costs about 100 MB (U). Rust uses the system compiler.
- **Maturity.** bindgen and translate-c have years of edge cases behind them.
- **Facts can be wrong.** A wrong fact produces wrong code. The ledger, the traps, sanitizers, the oracle with user
  models and the fixture lattice catch it; nothing prevents it.

## 20.7 What the safe layer guarantees

**Guaranteed, given true facts.** If every `bind.toml` fact and header annotation that a generated module uses is true
of the C library, and the library has no undefined behaviour within its documented contract, then safe Zaken code
calling that module causes no use-after-free, double free, out-of-bounds access through a view, invalid UTF-8 in a
`str`, or data race through a handle or callback. Each fact becomes an ordinary signature, kind or `local` property,
and the borrow rules of [design/06](design/06-borrowck.md) do the checking; the FFI adds no view rule.

**Resting on the facts.** Every fact is an assertion: ownership and `on_failure`, `borrows` and `len`, `preserves`,
`parent` (including `parent = "none"`, which asserts independence), `threads`, `retain`, and the callback facts. A
false one is caught, not prevented: by the debug ledger (double, unknown and late frees, late callbacks, wrong
threads), by traps in every build (invalid UTF-8 under `utf8 = true`, a length that does not fit its C type), by
sanitizers, and by the protocol fixtures. Debug and release builds behave identically: there is no lossy fallback in
release.

**Not claimed.** There is no proof, and no evidence before the M4 gate. The schedule (D-242) puts the raw layer at M3
and the safe generator at M4, where it must pass three executable protocol fixtures: sqlite (borrowed text, parent and
child), a callback-heavy library (both teardown modes, with threads held inside the trampoline), and an ODBC-shaped
parent and child library. If they fail, 1.0 ships the raw layer and header import only, as D-98 provides. Undefined
behaviour inside C, retention by C that no fact states, and library-wide non-reentrancy are outside the guarantee.
